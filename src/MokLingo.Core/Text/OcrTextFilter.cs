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
