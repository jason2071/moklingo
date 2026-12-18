using System.Text.Json;

namespace MokLingo.Core.Settings;

/// <summary>One model offered by an OpenAI-compatible provider.</summary>
public sealed record ModelInfo(string Id, string Name = "", int? ContextLength = null, long? Created = null)
{
    /// <summary>Human friendly name when the provider supplies one (OpenRouter: "Anthropic: Claude …"), otherwise the id.</summary>
    public string DisplayName =>
        string.IsNullOrWhiteSpace(Name) || string.Equals(Name, Id, StringComparison.OrdinalIgnoreCase) ? Id : Name!;

    /// <summary>Compact context-length label for the model list ("1M ctx", "128K ctx"); empty when unknown.</summary>
    public string ContextText => ContextLength switch
    {
        int n when n >= 1_000_000 => $"{n / 1_000_000.0:0.#}M ctx",
        int n when n >= 1000 => $"{n / 1000.0:0.#}K ctx",
        int n when n > 0 => $"{n} ctx",
        _ => "",
    };
}

/// <summary>Model list helpers shared by every provider: parse GET /models, keep text-output models, sort by name, token search.</summary>
public static class ModelCatalog
{
    // Providers without modality metadata (LM Studio, Ollama) list embedding / speech models in the same /models response.
    private static readonly string[] NonChatIdHints = { "embed", "whisper", "tts" };

    /// <summary>Deduplicates by id and sorts alphabetically by display name (OpenRouter names start with the provider,
    /// so providers group naturally), then by id.</summary>
    public static List<ModelInfo> SortForDisplay(IEnumerable<ModelInfo> models) =>
        models
            .Where(m => !string.IsNullOrWhiteSpace(m.Id))
            .GroupBy(m => m.Id.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First() with { Id = g.Key })
            .OrderBy(m => m.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(m => m.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>Token search: every whitespace-separated token must appear in the display name or the id (case-insensitive).
    /// An empty query returns the input unchanged. Order is preserved (filtered lists stay sorted).</summary>
    public static List<ModelInfo> Filter(IEnumerable<ModelInfo> sortedModels, string? query)
    {
        var tokens = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0) return sortedModels.ToList();

        var result = new List<ModelInfo>();
        foreach (var m in sortedModels)
        {
            var haystack = m.DisplayName + "\n" + m.Id;
            bool ok = true;
            foreach (var t in tokens)
            {
                if (haystack.IndexOf(t, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    ok = false;
                    break;
                }
            }
            if (ok) result.Add(m);
        }
        return result;
    }

    /// <summary>
    /// Parses an OpenAI-compatible GET /models body. Understands OpenRouter extras (name, context_length,
    /// architecture.output_modalities): models whose outputs contain no "text" are dropped. When no modality info is
    /// present, ids that look like embedding / speech models are skipped. Result is deduplicated and sorted.
    /// </summary>
    public static List<ModelInfo> ParseOpenAiModels(string rawJson)
    {
        var list = new List<ModelInfo>();
        using var doc = JsonDocument.Parse(rawJson);
        if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) return list;

        foreach (var m in data.EnumerateArray())
        {
            if (m.ValueKind != JsonValueKind.Object) continue;
            if (!m.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.String) continue;
            var id = (idEl.GetString() ?? "").Trim();
            if (id.Length == 0) continue;

            var name = m.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String ? nameEl.GetString() ?? "" : "";

            int? ctx = null;
            if (m.TryGetProperty("context_length", out var ctxEl) && ctxEl.ValueKind == JsonValueKind.Number
                && ctxEl.TryGetInt32(out var cv) && cv > 0)
                ctx = cv;

            long? created = null;
            if (m.TryGetProperty("created", out var crEl) && crEl.ValueKind == JsonValueKind.Number && crEl.TryGetInt64(out var crv))
                created = crv;

            bool? outputsText = null;
            if (m.TryGetProperty("architecture", out var arch) && arch.ValueKind == JsonValueKind.Object
                && arch.TryGetProperty("output_modalities", out var outs) && outs.ValueKind == JsonValueKind.Array)
            {
                bool any = false, foundText = false;
                foreach (var o in outs.EnumerateArray())
                {
                    if (o.ValueKind != JsonValueKind.String) continue;
                    any = true;
                    if (string.Equals(o.GetString(), "text", StringComparison.OrdinalIgnoreCase))
                    {
                        foundText = true;
                        break;
                    }
                }
                if (any) outputsText = foundText;
            }

            if (outputsText == false) continue; // image / audio-only model
            if (outputsText is null && NonChatIdHints.Any(h => id.Contains(h, StringComparison.OrdinalIgnoreCase))) continue;

            list.Add(new ModelInfo(id, name, ctx, created));
        }

        return SortForDisplay(list);
    }
}
