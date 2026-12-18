using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MokLingo.Spike;

internal sealed record LlmItem(int Id, string Text);
internal sealed record LlmResult(int Id, string Translation);

internal sealed class LlmCallResult
{
    public bool Ok;
    public string Content = "";
    public string Raw = "";
    public List<LlmResult> Items = new();
    public long LatencyMs;
    public string? Error;
    public string Usage = "";
}

/// <summary>OpenAI-compatible chat client (LM Studio / OpenRouter / OpenAI).</summary>
internal sealed class LlmClient
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(180) };
    private static readonly JsonDocumentOptions DocOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    public string Endpoint { get; set; } = "http://localhost:1235/v1";
    public string ApiKey { get; set; } = "";
    public string Model { get; set; } = "";

    public async Task<string> ResolveModelAsync(CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(Model)) return Model;

        using var req = new HttpRequestMessage(HttpMethod.Get, Endpoint.TrimEnd('/') + "/models");
        if (!string.IsNullOrWhiteSpace(ApiKey)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiKey);
        using var resp = await Http.SendAsync(req, ct);
        var raw = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode) throw new InvalidOperationException($"GET /models -> HTTP {(int)resp.StatusCode}: {Trunc(raw, 300)}");

        var root = JsonNode.Parse(raw);
        var id = root?["data"]?[0]?["id"]?.GetValue<string>();
        if (string.IsNullOrEmpty(id)) throw new InvalidOperationException("no model returned by " + Endpoint + "/models");
        Model = id;
        return id;
    }

    private async Task<(bool ok, string raw, long ms, string? err)> PostAsync(JsonObject payload, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, Endpoint.TrimEnd('/') + "/chat/completions");
            if (!string.IsNullOrWhiteSpace(ApiKey)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiKey);
            req.Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json");

            using var resp = await Http.SendAsync(req, ct);
            var raw = await resp.Content.ReadAsStringAsync(ct);
            sw.Stop();
            if (!resp.IsSuccessStatusCode)
                return (false, raw, sw.ElapsedMilliseconds, $"HTTP {(int)resp.StatusCode}: {Trunc(raw, 400)}");
            return (true, raw, sw.ElapsedMilliseconds, null);
        }
        catch (Exception ex)
        {
            sw.Stop();
            return (false, "", sw.ElapsedMilliseconds, ex.Message);
        }
    }

    public async Task<LlmCallResult> TranslateAsync(IReadOnlyList<LlmItem> items, CancellationToken ct = default)
    {
        var payload = new JsonObject
        {
            ["model"] = Model,
            ["temperature"] = 0.2,
            ["messages"] = new JsonArray(
                new JsonObject
                {
                    ["role"] = "system",
                    ["content"] = "You are a professional game localization translator. Translate each line of game text from English to Thai. Keep the tone natural for games and keep character names consistent. Reply with ONLY valid JSON (no markdown, no commentary) in this shape: {\"items\":[{\"id\":<int>,\"translation\":\"<Thai text>\"}]}",
                },
                new JsonObject
                {
                    ["role"] = "user",
                    ["content"] = "Translate these lines:\n" + JsonSerializer.Serialize(items.Select(i => new { id = i.Id, text = i.Text })),
                }),
        };

        var (ok, raw, ms, err) = await PostAsync(payload, ct);
        var result = new LlmCallResult { Ok = ok, Raw = raw, LatencyMs = ms, Error = err };
        if (!ok) return result;

        try
        {
            result.Content = GetChatContent(raw, out var usage);
            result.Usage = usage;
            result.Items = ParseItems(result.Content);
            if (result.Items.Count == 0)
            {
                result.Ok = false;
                result.Error = "no items parsed";
            }
        }
        catch (Exception ex)
        {
            result.Ok = false;
            result.Error = "parse: " + ex.Message;
        }
        return result;
    }

    public async Task<LlmCallResult> VisionAsync(byte[] jpeg, string prompt, CancellationToken ct = default)
    {
        var dataUrl = "data:image/jpeg;base64," + Convert.ToBase64String(jpeg);
        var payload = new JsonObject
        {
            ["model"] = Model,
            ["temperature"] = 0.1,
            ["messages"] = new JsonArray(
                new JsonObject
                {
                    ["role"] = "user",
                    ["content"] = new JsonArray(
                        new JsonObject { ["type"] = "text", ["text"] = prompt },
                        new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = dataUrl } }),
                }),
        };

        var (ok, raw, ms, err) = await PostAsync(payload, ct);
        var result = new LlmCallResult { Ok = ok, Raw = raw, LatencyMs = ms, Error = err };
        if (!ok) return result;

        try
        {
            result.Content = GetChatContent(raw, out var usage);
            result.Usage = usage;
        }
        catch (Exception ex)
        {
            result.Ok = false;
            result.Error = "parse: " + ex.Message;
        }
        return result;
    }

    /// <summary>Lenient extraction of choices[0].message.content from an OpenAI-compatible response.
    /// Handles content as a string or as an array of content parts.</summary>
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

    /// <summary>Tolerant {"items":[...]} parser: duplicate keys / duplicate ids / numeric ids as strings /
    /// object-shaped items are all accepted (duplicate id -> keep the last translation).</summary>
    public static List<LlmResult> ParseItems(string content)
    {
        var list = new List<LlmResult>();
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
                list.Add(new LlmResult(id, tr));
            }
        }
        else if (items.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in items.EnumerateObject())
            {
                if (p.Value.ValueKind == JsonValueKind.String && int.TryParse(p.Name, out var id) && !string.IsNullOrWhiteSpace(p.Value.GetString()))
                {
                    list.RemoveAll(x => x.Id == id);
                    list.Add(new LlmResult(id, p.Value.GetString()!));
                }
            }
        }
        return list;
    }

    public static string ExtractJson(string content)
    {
        var s = (content ?? "").Trim();
        if (s.StartsWith("```"))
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
                for (int i = 0; i < 4; i++)
                {
                    var el = box[i];
                    if (el.ValueKind != JsonValueKind.Number || !el.TryGetDouble(out c[i])) { c[i] = double.NaN; break; }
                }
                if (double.IsNaN(c[0]) || double.IsNaN(c[1]) || double.IsNaN(c[2]) || double.IsNaN(c[3])) continue;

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

    public static string Trunc(string s, int max) => s.Length <= max ? s : s[..max] + "...";
}
