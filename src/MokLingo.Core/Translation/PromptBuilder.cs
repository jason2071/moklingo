using System.Text;
using System.Text.Json;
using MokLingo.Core.Settings;
using MokLingo.Core.Text;

namespace MokLingo.Core.Translation;

/// <summary>Builds the LLM prompts (system + user + Vision) and selects glossary terms for a batch.</summary>
public static class PromptBuilder
{
    public const string DefaultSystemPrompt =
        "You are a professional game localization translator. Translate each line of game text from {0} to {1}. " +
        "Keep the tone natural for games and keep character names consistent. " +
        "Reply with ONLY valid JSON (no markdown, no commentary) in this shape: {{\"items\":[{{\"id\":<int>,\"translation\":\"<translated text>\"}}]}}";

    public const string DefaultVisionPrompt =
        "You are a game screen translator. Look at this screenshot of a game. Find every readable piece of game text " +
        "(dialogue, menu items, buttons, HUD labels; ignore tiny decorative text). For each one, transcribe the original " +
        "text and translate it to {0}. Reply with ONLY valid JSON (no markdown, no commentary) in this shape: " +
        "{{\"boxes\":[{{\"text\":\"<original>\",\"translation\":\"<translated text>\",\"box\":[x1,y1,x2,y2],\"confidence\":0.0}}]}} " +
        "where box coordinates are normalized 0-1000 relative to the image (x1,y1 = top-left, x2,y2 = bottom-right).";

    private static readonly Dictionary<string, string> LanguageNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["en"] = "English",
        ["th"] = "Thai",
        ["ja"] = "Japanese",
        ["zh-Hans"] = "Simplified Chinese",
        ["zh-Hant"] = "Traditional Chinese",
        ["ko"] = "Korean",
    };

    public static string LanguageName(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return "English";
        return LanguageNames.TryGetValue(code.Trim(), out var name) ? name : code.Trim();
    }

    public static string BuildSystemPrompt(
        string? sourceLanguage,
        string? targetLanguage,
        string? customPrompt,
        IReadOnlyList<(string Source, string Target)>? glossaryTerms = null)
    {
        var sb = new StringBuilder();
        sb.Append(string.Format(DefaultSystemPrompt, LanguageName(sourceLanguage), LanguageName(targetLanguage)));
        if (!string.IsNullOrWhiteSpace(customPrompt))
            sb.Append("\nAdditional instructions from the user: ").Append(customPrompt.Trim());
        if (glossaryTerms is { Count: > 0 })
        {
            sb.Append("\nUse these glossary translations exactly whenever the term appears in the source text: ");
            sb.Append(string.Join("; ", glossaryTerms.Select(t => $"{t.Source} => {t.Target}")));
            sb.Append('.');
        }
        return sb.ToString();
    }

    public static string BuildUserContent(IReadOnlyList<(int Id, string Text)> items) =>
        "Translate these lines:\n" + JsonSerializer.Serialize(items.Select(i => new { id = i.Id, text = i.Text }));

    public static string BuildVisionPrompt(string? targetLanguage, string? customPrompt = null)
    {
        var sb = new StringBuilder(string.Format(DefaultVisionPrompt, LanguageName(targetLanguage)));
        if (!string.IsNullOrWhiteSpace(customPrompt))
            sb.Append("\nAdditional instructions from the user: ").Append(customPrompt.Trim());
        return sb.ToString();
    }

    /// <summary>All enabled glossary terms for a game ("*" applies to every game), longest source first.</summary>
    public static List<(string Source, string Target)> ActiveTerms(IEnumerable<GlossaryEntry>? glossary, string? gameKey)
    {
        if (glossary is null) return new List<(string, string)>();
        return glossary
            .Where(g => g.Enabled
                        && !string.IsNullOrWhiteSpace(g.Source) && !string.IsNullOrWhiteSpace(g.Target)
                        && (string.IsNullOrWhiteSpace(g.GameKey) || g.GameKey == AppSettings.AllGamesKey
                            || string.Equals(g.GameKey, gameKey, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(g => g.Source.Length)
            .ThenBy(g => g.Source, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.Source.Trim(), g.Target.Trim()))
            .ToList();
    }

    /// <summary>Stable hash of the active glossary (part of the cache key): changing a term invalidates the cache.</summary>
    public static string GlossaryHash(IEnumerable<(string Source, string Target)> terms)
    {
        var ordered = terms
            .Select(t => $"{t.Source.Trim().ToLowerInvariant()}={t.Target.Trim()}")
            .Distinct(StringComparer.Ordinal)
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToList();
        return TextNormalizer.Sha(string.Join("\n", ordered));
    }

    /// <summary>Terms whose source text appears in any of the batch lines (case-insensitive), capped.</summary>
    public static List<(string Source, string Target)> MatchForBatch(
        IReadOnlyList<(string Source, string Target)> activeTerms,
        IEnumerable<string> batchTexts,
        int max = 30)
    {
        var texts = batchTexts.ToList();
        var matched = new List<(string Source, string Target)>();
        foreach (var term in activeTerms)
        {
            if (matched.Count >= max) break;
            if (texts.Any(t => t.Contains(term.Source, StringComparison.OrdinalIgnoreCase)))
                matched.Add(term);
        }
        return matched;
    }
}
