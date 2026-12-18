using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace MokLingo.Core.Text;

/// <summary>One OCR line in frame pixel coordinates.</summary>
public sealed record TextLine(string Text, double X, double Y, double W, double H)
{
    public double Right => X + W;
    public double Bottom => Y + H;
}

/// <summary>Normalization + stable hashing used for text-change detection and cache keys.</summary>
public static class TextNormalizer
{
    /// <summary>Collapses all whitespace runs to a single space and trims.</summary>
    public static string Normalize(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        bool prevSpace = false;
        foreach (var ch in s)
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!prevSpace && sb.Length > 0) sb.Append(' ');
                prevSpace = true;
            }
            else
            {
                sb.Append(ch);
                prevSpace = false;
            }
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>Short stable hash (lower-case hex) of a normalized string.</summary>
    public static string Sha(string s) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)), 0, 12).ToLowerInvariant();

    /// <summary>
    /// Aggressive key for cache lookups and text-change detection: lower-case letters, digits and combining marks
    /// (spaces and punctuation are dropped). Unifies OCR jitter like "Horoy; Waifus>." / "Horoy Waifus"
    /// or "Settings." / "Settings" / "settings", while keeping vowel/tone marks of languages that need them.
    /// </summary>
    public static string CacheKey(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (var rune in s.EnumerateRunes())
        {
            var cat = Rune.GetUnicodeCategory(rune);
            bool keep = cat is UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter
                or UnicodeCategory.TitlecaseLetter or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter
                or UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark
                or UnicodeCategory.DecimalDigitNumber or UnicodeCategory.LetterNumber or UnicodeCategory.OtherNumber;
            if (!keep) continue;
            if (rune.IsBmp) sb.Append(char.ToLowerInvariant((char)rune.Value));
            else sb.Append(rune.ToString().ToLowerInvariant());
        }
        return sb.ToString();
    }

    /// <summary>Normalized Levenshtein similarity (1 = identical, 0 = nothing in common).</summary>
    public static double Similarity(string? a, string? b)
    {
        a ??= "";
        b ??= "";
        if (a.Length == 0 && b.Length == 0) return 1;
        if (a.Length == 0 || b.Length == 0) return 0;
        if (a == b) return 1;

        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }
            (prev, cur) = (cur, prev);
        }
        return 1.0 - (double)prev[b.Length] / Math.Max(a.Length, b.Length);
    }

    public const double FuzzyThreshold = 0.84;
    public const int FuzzyMinLength = 6;

    /// <summary>
    /// True when two cache keys differ only by a small OCR error (1-2 characters for typical labels).
    /// Short keys, big length differences and trailing word extensions (plural / suffix forms like
    /// "newgame"/"newgames", "setting"/"settings") are never fuzzy-matched.
    /// </summary>
    public static bool IsFuzzyMatch(string? keyA, string? keyB)
    {
        if (string.IsNullOrEmpty(keyA) || string.IsNullOrEmpty(keyB)) return false;
        if (keyA.Length < FuzzyMinLength || keyB.Length < FuzzyMinLength) return false;
        if (keyA == keyB) return true;
        int maxLen = Math.Max(keyA.Length, keyB.Length);
        if (Math.Abs(keyA.Length - keyB.Length) > Math.Max(2, maxLen / 5)) return false;
        if (IsTrailingExtension(keyA, keyB) || IsTrailingExtension(keyB, keyA)) return false;
        return Similarity(keyA, keyB) >= FuzzyThreshold;
    }

    /// <summary>True when <paramref name="longer"/> is <paramref name="shorter"/> plus 1-2 trailing letters (plural/suffix).</summary>
    private static bool IsTrailingExtension(string longer, string shorter)
    {
        if (longer.Length <= shorter.Length || longer.Length - shorter.Length > 2) return false;
        if (!longer.StartsWith(shorter, StringComparison.Ordinal)) return false;
        for (int i = shorter.Length; i < longer.Length; i++)
        {
            char c = longer[i];
            if (c is < 'a' or > 'z') return false;
        }
        return true;
    }
}

/// <summary>
/// Cleans and filters OCR lines before they are sent to the LLM (findings from the P0 spike):
/// - drops empty / too short lines and pure numbers / version strings ("100%", "2.00×", "v1.0.5");
/// - English source: keeps only lines that are >= 2 ASCII letters and contain no non-ASCII letters (CJK / Cyrillic /
///   Hangul buttons OCR'd as garbage by the en-US engine, e.g. "Русский", "日本語");
/// - "auto" source: keeps pure-ASCII and pure non-ASCII lines, drops mixed-script garbage.
/// </summary>
public static class OcrTextFilter
{
    private const int MinAsciiLetters = 2;

    public static List<TextLine> Clean(IEnumerable<TextLine> lines, string? sourceLanguage = "en")
    {
        var lang = (sourceLanguage ?? "en").Trim();
        bool autoDetect = lang.Equals("auto", StringComparison.OrdinalIgnoreCase);
        bool englishSource = autoDetect || lang.StartsWith("en", StringComparison.OrdinalIgnoreCase);

        var result = new List<TextLine>();
        foreach (var line in lines)
        {
            var text = TextNormalizer.Normalize(line.Text);
            if (text.Length < 2) continue;
            if (IsNumberLike(text)) continue;

            if (englishSource)
            {
                int asciiLetters = 0, nonAsciiLetters = 0;
                foreach (var ch in text)
                {
                    if (ch < 128)
                    {
                        if (char.IsAsciiLetter(ch)) asciiLetters++;
                    }
                    else if (char.IsLetter(ch))
                    {
                        nonAsciiLetters++;
                    }
                }

                if (autoDetect)
                {
                    if (asciiLetters + nonAsciiLetters == 0) continue;
                    if (nonAsciiLetters > 0 && asciiLetters > 0) continue; // mixed scripts = OCR garbage
                    result.Add(line with { Text = text });
                    continue;
                }

                if (asciiLetters < MinAsciiLetters) continue;
                if (nonAsciiLetters > 0) continue;
            }

            result.Add(line with { Text = text });
        }
        return result;
    }

    /// <summary>True for "100%", "2.00×", "v1.0.5", "1.00x"-like tokens that are not worth translating.</summary>
    public static bool IsNumberLike(string text)
    {
        var t = text.Trim();
        if (t.Length == 0) return true;
        int digits = 0, letters = 0;
        foreach (var ch in t)
        {
            if (char.IsDigit(ch)) digits++;
            else if (char.IsLetter(ch))
            {
                // a single leading 'v'/'V' or trailing 'x'/'X' unit marker is tolerated ("v1.0.5", "1.00x")
                if (ch is 'v' or 'V') continue;
                if (ch is 'x' or 'X' && !t.StartsWith("x", StringComparison.OrdinalIgnoreCase)) continue;
                letters++;
            }
        }
        return digits > 0 && letters == 0;
    }
}
