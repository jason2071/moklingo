using MokLingo.App.Capture;
using MokLingo.App.Rendering;
using MokLingo.Core.Settings;
using MokLingo.Core.Text;
using MokLingo.Core.Translation;

namespace MokLingo.App.Translation;

public sealed record TranslatedLine(TextLine Line, string Translation, bool FromCache);

public sealed class TranslationStats
{
    public int Total;
    public int FromCache;
    public int FuzzyHits;
    public int LlmCalls;
    public int Missing;
    public long LlmMs;
    public string ProviderName = "";
    public string Model = "";
}

public sealed class TranslationRoundResult
{
    public List<TranslatedLine> Lines = new();
    public TranslationStats Stats = new();
    /// <summary>Cache keys of lines that are not translated yet because they were not seen in two consecutive OCR passes.</summary>
    public List<string> UnconfirmedKeys = new();
    public int UnconfirmedLines;

    public int ExactHits => Stats.FromCache - Stats.FuzzyHits;
}

/// <summary>
/// Translates OCR lines through the configured provider.
/// Cache lookup is OCR-noise tolerant: keys are lower-case letters+digits only, so punctuation/spacing/case jitter
/// hits the same entry; near-identical OCR variants (1-2 wrong characters) reuse a cached translation through fuzzy
/// matching. Lines that are neither cached nor fuzzy-matched are only sent to the LLM when the caller confirms them
/// (i.e. the same key was already present in the previous OCR pass) — flickering misreads never reach the LLM.
/// </summary>
public sealed class TranslationService
{
    private readonly AppSettings _s;
    private readonly string _gameKey;
    private readonly Func<string, string> _secret;
    private readonly TranslationCache _cache;
    private readonly Action<string> _log;
    private readonly Dictionary<string, List<(string Key, string Translation)>> _scopeMemory = new(StringComparer.Ordinal);

    public TranslationService(AppSettings settings, string gameKey, Func<string, string> secretLookup, TranslationCache cache, Action<string> log)
    {
        _s = settings;
        _gameKey = gameKey;
        _secret = secretLookup;
        _cache = cache;
        _log = log;
    }

    /// <summary>
    /// One OCR pass. <paramref name="confirmedKeys"/> = cache keys that already appeared in the previous OCR pass
    /// (null = allow every line, used for manual "translate now"). Lines not in cache / not fuzzy / not confirmed are
    /// returned untranslated and listed in <see cref="TranslationRoundResult.UnconfirmedKeys"/>.
    /// </summary>
    public async Task<TranslationRoundResult> TranslateRoundAsync(IReadOnlyList<TextLine> lines, IReadOnlySet<string>? confirmedKeys, CancellationToken ct)
    {
        var round = new TranslationRoundResult();
        var stats = round.Stats;
        stats.Total = lines.Count;

        var provider = _s.Providers.FirstOrDefault(p => p.IsDefaultText && p.Enabled)
            ?? throw new InvalidOperationException("ยังไม่ได้ตั้งค่าผู้ให้บริการเริ่มต้นสำหรับการแปลข้อความ (ต้องมีผู้ให้บริการที่เปิดใช้)");
        if (string.IsNullOrWhiteSpace(provider.Model))
            throw new InvalidOperationException($"ยังไม่ได้เลือกโมเดลของผู้ให้บริการเริ่มต้น \"{provider.Name}\"");
        stats.ProviderName = provider.Name;
        stats.Model = provider.Model;

        var src = _s.General.SourceLanguage;
        var dst = _s.General.TargetLanguage;
        var terms = PromptBuilder.ActiveTerms(_s.Glossary, _gameKey);
        var glossaryHash = PromptBuilder.GlossaryHash(terms);
        // Cache format version v2: earlier cache files contain many OCR-garbage variants of the same label with
        // different translations (which made overlay cards flicker). Ignore them and rebuild one canonical entry
        // per label. Changing the custom prompt also changes the translation style, so it is part of the hash.
        var customPrompt = (_s.Engine.CustomPrompt ?? "").Trim();
        var cacheHash = TextNormalizer.Sha("v2|" + glossaryHash
            + (customPrompt.Length == 0 ? "" : "|prompt|" + TextNormalizer.Normalize(customPrompt)));
        var scopeId = $"{provider.BaseUrl.Trim().TrimEnd('/')}|{provider.Model.Trim()}|{src}|{dst}|{cacheHash}";

        var keys = lines.Select(l => TextNormalizer.CacheKey(l.Text)).ToList();
        var translations = new string[lines.Count];
        var fromCache = new bool[lines.Count];
        var toRekey = new List<(string Source, string Translation)>();

        Dictionary<string, string> cached;
        try
        {
            cached = _cache.GetMany(provider.BaseUrl, provider.Model, src, dst, cacheHash, lines.Select(l => l.Text));
        }
        catch (Exception ex)
        {
            _log("[cache] get failed: " + ex.Message);
            cached = new Dictionary<string, string>();
        }

        // 1) exact (normalized-key) cache hits
        var missing = new List<int>();
        for (int i = 0; i < lines.Count; i++)
        {
            var key = keys[i];
            if (key.Length > 0 && cached.TryGetValue(TextNormalizer.Sha(key), out var tr) && !string.IsNullOrWhiteSpace(tr))
            {
                translations[i] = tr;
                fromCache[i] = true;
                stats.FromCache++;
            }
            else
            {
                missing.Add(i);
            }
        }

        // 2) fuzzy hits (OCR variants) + 3) confirmation gate for the remaining misses
        var eligible = new List<int>();
        var unconfirmed = new List<string>();
        if (missing.Count > 0)
        {
            var memory = EnsureScopeMemory(scopeId, provider, src, dst, cacheHash);
            foreach (var i in missing)
            {
                var key = keys[i];
                if (key.Length == 0) continue;

                (string Key, string Translation)? best = null;
                double bestSim = 0;
                bool bestSameKey = false;
                foreach (var entry in memory)
                {
                    if (entry.Key == key) { best = entry; bestSim = 1; bestSameKey = true; break; }
                    if (!TextNormalizer.IsFuzzyMatch(key, entry.Key)) continue;
                    double sim = TextNormalizer.Similarity(key, entry.Key);
                    if (sim > bestSim && !string.IsNullOrWhiteSpace(entry.Translation))
                    {
                        bestSim = sim;
                        best = entry;
                    }
                }

                if (best is not null)
                {
                    translations[i] = best.Value.Translation;
                    fromCache[i] = true;
                    stats.FromCache++;
                    stats.FuzzyHits++;
                    // Same normalized key but no exact DB hit means the row was stored under an older hash
                    // (pre-normalized-key cache). Re-store it under the current key so the next lookup is exact.
                    if (bestSameKey) toRekey.Add((lines[i].Text, best.Value.Translation));
                    continue;
                }

                if (confirmedKeys is null || confirmedKeys.Contains(key))
                {
                    eligible.Add(i);
                }
                else
                {
                    unconfirmed.Add(key);
                    round.UnconfirmedLines++;
                }
            }
        }

        // 4) batched LLM for confirmed misses (retry missing ids once as half-size batches)
        if (eligible.Count > 0)
        {
            var options = new LlmClientOptions
            {
                BaseUrl = provider.BaseUrl,
                ApiKey = _secret(provider.SecretKey),
                Model = provider.Model,
                Temperature = _s.Engine.Temperature,
                MaxTokens = _s.Engine.MaxTokens,
                TimeoutSec = _s.Engine.RequestTimeoutSec,
            };
            int batchSize = Math.Clamp(_s.Engine.TextBatchSize, 1, 30);
            var pending = eligible;

            for (int roundNo = 0; roundNo < 2 && pending.Count > 0; roundNo++)
            {
                var stillMissing = new List<int>();
                int size = roundNo == 0 ? batchSize : Math.Max(1, batchSize / 2);
                foreach (var chunk in Chunk(pending, size))
                {
                    ct.ThrowIfCancellationRequested();
                    var ids = Enumerable.Range(0, chunk.Count).ToList();
                    var texts = chunk.Select(i => lines[i].Text).ToList();
                    var matched = PromptBuilder.MatchForBatch(terms, texts);
                    var system = PromptBuilder.BuildSystemPrompt(src, dst, _s.Engine.CustomPrompt, matched);
                    var user = PromptBuilder.BuildUserContent(ids.Select(k => (k, texts[k])).ToList());

                    var res = await LlmClient.ChatAsync(options, system, user, ct);
                    stats.LlmCalls++;
                    stats.LlmMs += res.LatencyMs;
                    if (!res.Ok)
                    {
                        _log($"[llm] round={roundNo + 1} items={chunk.Count} ok=False err={res.Error}");
                        stillMissing.AddRange(chunk);
                        continue;
                    }

                    _log($"[llm] round={roundNo + 1} items={chunk.Count} latency={res.LatencyMs}ms finish={res.FinishReason} glossary={matched.Count} usage={OneLine(res.Usage)}");
                    List<LlmItemResult> items;
                    try
                    {
                        items = LlmResponseParser.ParseItems(res.Content);
                    }
                    catch (Exception ex)
                    {
                        _log("[llm] parse error: " + ex.Message + " content=" + OneLine(LlmClient.Trunc(res.Content, 300)));
                        items = new List<LlmItemResult>();
                    }

                    var map = new Dictionary<int, string>();
                    foreach (var it in items) map[it.Id] = it.Translation;
                    for (int k = 0; k < chunk.Count; k++)
                    {
                        if (map.TryGetValue(k, out var tr) && !string.IsNullOrWhiteSpace(tr)) translations[chunk[k]] = tr.Trim();
                        else stillMissing.Add(chunk[k]);
                    }
                }
                pending = stillMissing;
            }
        }

        // 5) store new translations (normalized cache keys) + update the in-memory fuzzy candidates
        var toStore = new List<(string Source, string Translation)>();
        for (int i = 0; i < lines.Count; i++)
            if (!fromCache[i] && !string.IsNullOrWhiteSpace(translations[i]))
                toStore.Add((lines[i].Text, translations[i]));

        if (toStore.Count > 0 || toRekey.Count > 0)
        {
            try { _cache.PutMany(provider.BaseUrl, provider.Model, src, dst, cacheHash, toStore.Concat(toRekey)); }
            catch (Exception ex) { _log("[cache] put failed: " + ex.Message); }
            var memory = EnsureScopeMemory(scopeId, provider, src, dst, cacheHash);
            foreach (var (source, translation) in toStore)
            {
                var key = TextNormalizer.CacheKey(source);
                if (key.Length == 0) continue;
                int existing = memory.FindIndex(e => e.Key == key);
                if (existing >= 0) memory[existing] = (key, translation);
                else memory.Add((key, translation));
            }
        }

        int stillMissingCount = 0;
        for (int i = 0; i < lines.Count; i++)
        {
            bool has = !string.IsNullOrWhiteSpace(translations[i]);
            if (!has) stillMissingCount++;
            round.Lines.Add(new TranslatedLine(lines[i], translations[i] ?? "", fromCache[i]));
        }
        stats.Missing = stillMissingCount;
        round.UnconfirmedKeys = unconfirmed.Distinct(StringComparer.Ordinal).ToList();
        return round;
    }

    public async Task<(List<VisionBox> Boxes, long Ms, string? Error, string ProviderName)> TranslateVisionAsync(FrameSnapshot snap, CancellationToken ct)
    {
        var provider = _s.Providers.FirstOrDefault(p => p.IsDefaultVision && p.Enabled)
            ?? _s.Providers.FirstOrDefault(p => p.IsDefaultText && p.Enabled);
        if (provider is null) throw new InvalidOperationException("ยังไม่ได้ตั้งค่าผู้ให้บริการสำหรับ Vision");
        var model = provider.EffectiveVisionModel;
        if (string.IsNullOrWhiteSpace(model)) throw new InvalidOperationException($"ยังไม่ได้เลือกโมเดล Vision ของ \"{provider.Name}\"");

        byte[] jpeg = ImageEncoder.EncodeJpeg(ImageEncoder.ToBitmap(snap), 85, 1600);
        var options = new LlmClientOptions
        {
            BaseUrl = provider.BaseUrl,
            ApiKey = _secret(provider.SecretKey),
            Model = model,
            Temperature = 0.1,
            MaxTokens = Math.Max(_s.Engine.MaxTokens, 1024),
            TimeoutSec = _s.Engine.RequestTimeoutSec,
        };
        var prompt = PromptBuilder.BuildVisionPrompt(_s.General.TargetLanguage, _s.Engine.CustomPrompt);
        var res = await LlmClient.VisionAsync(options, jpeg, prompt, ct);
        if (!res.Ok) return (new List<VisionBox>(), res.LatencyMs, res.Error ?? "ไม่ทราบสาเหตุ", provider.Name);
        try
        {
            return (LlmResponseParser.ParseVisionBoxes(res.Content, snap.Width, snap.Height), res.LatencyMs, null, provider.Name);
        }
        catch (Exception ex)
        {
            return (new List<VisionBox>(), res.LatencyMs, "parse: " + ex.Message, provider.Name);
        }
    }

    private List<(string Key, string Translation)> EnsureScopeMemory(string scopeId, ProviderConfig provider, string src, string dst, string glossaryHash)
    {
        if (_scopeMemory.TryGetValue(scopeId, out var memory)) return memory;
        memory = new List<(string, string)>();
        try
        {
            foreach (var (text, tr) in _cache.GetScope(provider.BaseUrl, provider.Model, src, dst, glossaryHash))
            {
                var key = TextNormalizer.CacheKey(text);
                if (key.Length > 0 && !string.IsNullOrWhiteSpace(tr)) memory.Add((key, tr));
            }
        }
        catch (Exception ex)
        {
            _log("[cache] scope load failed: " + ex.Message);
        }
        _scopeMemory[scopeId] = memory;
        return memory;
    }

    private static IEnumerable<List<int>> Chunk(List<int> source, int size)
    {
        for (int i = 0; i < source.Count; i += size)
            yield return source.GetRange(i, Math.Min(size, source.Count - i));
    }

    private static string OneLine(string s) => (s ?? "").Replace("\r", " ").Replace("\n", " ");
}
