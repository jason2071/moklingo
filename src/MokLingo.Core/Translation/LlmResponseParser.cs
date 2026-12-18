using System.Text;
using System.Text.Json;

namespace MokLingo.Core.Translation;

public sealed record LlmItemResult(int Id, string Translation);

public sealed record VisionBox(string Text, string Translation, double X, double Y, double W, double H, double Confidence);

/// <summary>
/// Lenient parsers for OpenAI-compatible chat responses (hardened during the P0 spike):
/// - content may be a string or an array of content parts;
/// - model JSON may be wrapped in ``` fences / prose around it;
/// - duplicate keys / duplicate ids / numeric ids as strings / object-shaped "items" are all accepted;
/// - duplicate id -> keep the last translation.
/// </summary>
public static class LlmResponseParser
{
    private static readonly JsonDocumentOptions DocOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    /// <summary>Extracts choices[0].message.content (and usage) from an OpenAI-compatible response body.</summary>
    public static string GetChatContent(string raw, out string usage)
    {
        usage = "";
        using var doc = JsonDocument.Parse(raw, DocOptions);
        var root = doc.RootElement;
        if (root.TryGetProperty("usage", out var u)) usage = u.GetRawText();
        if (!root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0)
            return "";
        var c0 = choices[0];
        if (!c0.TryGetProperty("message", out var msg) || !msg.TryGetProperty("content", out var content))
            return "";
        if (content.ValueKind == JsonValueKind.String) return content.GetString() ?? "";
        if (content.ValueKind == JsonValueKind.Array)
        {
            var sb = new StringBuilder();
            foreach (var part in content.EnumerateArray())
            {
                if (part.ValueKind == JsonValueKind.Object && part.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String)
                    sb.Append(t.GetString());
                else if (part.ValueKind == JsonValueKind.String)
                    sb.Append(part.GetString());
            }
            return sb.ToString();
        }
        return "";
    }

    /// <summary>Returns the model's finish_reason ("stop", "length", ...) when present in the raw response.</summary>
    public static string GetFinishReason(string raw)
    {
        try
        {
            using var doc = JsonDocument.Parse(raw, DocOptions);
            if (doc.RootElement.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0)
            {
                var c0 = choices[0];
                if (c0.TryGetProperty("finish_reason", out var fr) && fr.ValueKind == JsonValueKind.String) return fr.GetString() ?? "";
            }
        }
        catch
        {
            // ignore malformed responses here; the content parser reports the real error
        }
        return "";
    }

    public static List<LlmItemResult> ParseItems(string content)
    {
        var list = new List<LlmItemResult>();
        var json = ExtractJson(content);
        using var doc = JsonDocument.Parse(json, DocOptions);
        if (!doc.RootElement.TryGetProperty("items", out var items)) return list;

        if (items.ValueKind == JsonValueKind.Array)
        {
            foreach (var it in items.EnumerateArray())
            {
                if (it.ValueKind != JsonValueKind.Object) continue;
                if (!it.TryGetProperty("id", out var idEl)) continue;
                if (!it.TryGetProperty("translation", out var trEl) || trEl.ValueKind != JsonValueKind.String) continue;

                int id = idEl.ValueKind == JsonValueKind.Number
                    ? (idEl.TryGetInt32(out var n) ? n : -1)
                    : (idEl.ValueKind == JsonValueKind.String && int.TryParse(idEl.GetString(), out var p) ? p : -1);
                string? tr = trEl.GetString();
                if (id < 0 || string.IsNullOrWhiteSpace(tr)) continue;

                list.RemoveAll(x => x.Id == id);
                list.Add(new LlmItemResult(id, tr));
            }
        }
        else if (items.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in items.EnumerateObject())
            {
                if (p.Value.ValueKind == JsonValueKind.String && int.TryParse(p.Name, out var id) && !string.IsNullOrWhiteSpace(p.Value.GetString()))
                {
                    list.RemoveAll(x => x.Id == id);
                    list.Add(new LlmItemResult(id, p.Value.GetString()!));
                }
            }
        }
        return list;
    }

    /// <summary>Strips markdown fences / prose around the JSON object.</summary>
    public static string ExtractJson(string content)
    {
        var s = (content ?? "").Trim();
        if (s.StartsWith("```", StringComparison.Ordinal))
        {
            int firstNl = s.IndexOf('\n');
            if (firstNl >= 0) s = s[(firstNl + 1)..];
            int lastFence = s.LastIndexOf("```", StringComparison.Ordinal);
            if (lastFence >= 0) s = s[..lastFence];
        }
        int a = s.IndexOf('{'), b = s.LastIndexOf('}');
        if (a >= 0 && b > a) s = s[a..(b + 1)];
        return s.Trim();
    }

    public static List<VisionBox> ParseVisionBoxes(string content, int frameW, int frameH)
    {
        var list = new List<VisionBox>();
        var json = ExtractJson(content);
        using var doc = JsonDocument.Parse(json, DocOptions);
        if (!doc.RootElement.TryGetProperty("boxes", out var arr) || arr.ValueKind != JsonValueKind.Array) return list;

        foreach (var b in arr.EnumerateArray())
        {
            try
            {
                if (b.ValueKind != JsonValueKind.Object) continue;
                string text = b.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? "" : "";
                string tr = b.TryGetProperty("translation", out var trEl) && trEl.ValueKind == JsonValueKind.String ? trEl.GetString() ?? "" : "";
                if (!b.TryGetProperty("box", out var box) || box.ValueKind != JsonValueKind.Array || box.GetArrayLength() < 4) continue;

                double[] c = new double[4];
                bool ok = true;
                for (int i = 0; i < 4; i++)
                {
                    var el = box[i];
                    if (el.ValueKind != JsonValueKind.Number || !el.TryGetDouble(out c[i])) { ok = false; break; }
                }
                if (!ok) continue;

                double conf = 0;
                if (b.TryGetProperty("confidence", out var confEl) && confEl.ValueKind == JsonValueKind.Number) confEl.TryGetDouble(out conf);

                double x1 = c[0], y1 = c[1], x2 = c[2], y2 = c[3];
                // Accept normalized 0-1000 (as prompted) and 0-1 fractions (what some models return).
                if (x2 <= 1.0 && y2 <= 1.0 && x1 <= 1.0 && y1 <= 1.0)
                {
                    x1 *= 1000; y1 *= 1000; x2 *= 1000; y2 *= 1000;
                }

                double px = x1 / 1000.0 * frameW, py = y1 / 1000.0 * frameH;
                double pw = (x2 - x1) / 1000.0 * frameW, ph = (y2 - y1) / 1000.0 * frameH;
                if (pw <= 1 || ph <= 1) continue;
                list.Add(new VisionBox(text, tr, px, py, pw, ph, conf));
            }
            catch
            {
                // skip malformed box
            }
        }
        return list;
    }
}
