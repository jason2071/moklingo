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
    public int LlmCalls;
    public int Missing;
    public long LlmMs;
    public string ProviderName = "";
    public string Model = "";
}

/// <summary>
/// Translates OCR lines through the configured provider: cache lookup -> batched LLM requests (with glossary terms
/// injected only for the lines that contain them) -> retry of missing ids -> cache store. Also runs Vision requests.
/// </summary>
public sealed class TranslationService
{
    private readonly AppSettings _s;
    private readonly string _gameKey;
    private readonly Func<string, string> _secret;
    private readonly TranslationCache _cache;
    private readonly Action<string> _log;

    public TranslationService(AppSettings settings, string gameKey, Func<string, string> secretLookup, TranslationCache cache, Action<string> log)
    {
        _s = settings;
        _gameKey = gameKey;
        _secret = secretLookup;
        _cache = cache;
        _log = log;
    }

    public async Task<(List<TranslatedLine> Lines, TranslationStats Stats)> TranslateLinesAsync(IReadOnlyList<TextLine> lines, CancellationToken ct)
    {
        var stats = new TranslationStats { Total = lines.Count };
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

        var translations = new string[lines.Count];
        var fromCache = new bool[lines.Count];

        Dictionary<string, string> cached;
        try
        {
            cached = _cache.GetMany(provider.BaseUrl, provider.Model, src, dst, glossaryHash, lines.Select(l => l.Text));
        }
        catch (Exception ex)
        {
            _log("[cache] get failed: " + ex.Message);
            cached = new Dictionary<string, string>();
        }

        var pending = new List<int>();
        for (int i = 0; i < lines.Count; i++)
        {
            if (cached.TryGetValue(TranslationCache.SourceHash(lines[i].Text), out var tr) && !string.IsNullOrWhiteSpace(tr))
            {
                translations[i] = tr;
                fromCache[i] = true;
                stats.FromCache++;
            }
            else
            {
                pending.Add(i);
            }
        }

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

        for (int round = 0; round < 2 && pending.Count > 0; round++)
        {
            var stillMissing = new List<int>();
            int size = round == 0 ? batchSize : Math.Max(1, batchSize / 2);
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
                    _log($"[llm] round={round + 1} items={chunk.Count} ok=False err={res.Error}");
                    stillMissing.AddRange(chunk);
                    continue;
                }

                _log($"[llm] round={round + 1} items={chunk.Count} latency={res.LatencyMs}ms finish={res.FinishReason} glossary={matched.Count} usage={OneLine(res.Usage)}");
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
        stats.Missing = pending.Count;

        var toStore = new List<(string Source, string Translation)>();
        for (int i = 0; i < lines.Count; i++)
            if (!fromCache[i] && !string.IsNullOrWhiteSpace(translations[i]))
                toStore.Add((lines[i].Text, translations[i]));
        if (toStore.Count > 0)
        {
            try { _cache.PutMany(provider.BaseUrl, provider.Model, src, dst, glossaryHash, toStore); }
            catch (Exception ex) { _log("[cache] put failed: " + ex.Message); }
        }

        var result = new List<TranslatedLine>(lines.Count);
        for (int i = 0; i < lines.Count; i++)
            result.Add(new TranslatedLine(lines[i], translations[i] ?? "", fromCache[i]));
        return (result, stats);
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

    private static IEnumerable<List<int>> Chunk(List<int> source, int size)
    {
        for (int i = 0; i < source.Count; i += size)
            yield return source.GetRange(i, Math.Min(size, source.Count - i));
    }

    private static string OneLine(string s) => (s ?? "").Replace("\r", " ").Replace("\n", " ");
}
