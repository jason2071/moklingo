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
            var root = JsonNode.Parse(raw)!;
            result.Usage = root["usage"]?.ToJsonString() ?? "";
            var content = root["choices"]?[0]?["message"]?["content"]?.GetValue<string>() ?? "";
            result.Content = content;

            var json = ExtractJson(content);
            var arr = JsonNode.Parse(json)?["items"]?.AsArray();
            if (arr != null)
            {
                foreach (var it in arr)
                {
                    int id = it?["id"]?.GetValue<int>() ?? -1;
                    string tr = it?["translation"]?.GetValue<string>() ?? "";
                    if (id >= 0) result.Items.Add(new LlmResult(id, tr));
                }
            }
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
            var root = JsonNode.Parse(raw)!;
            result.Usage = root["usage"]?.ToJsonString() ?? "";
            result.Content = root["choices"]?[0]?["message"]?["content"]?.GetValue<string>() ?? "";
        }
        catch (Exception ex)
        {
            result.Ok = false;
            result.Error = "parse: " + ex.Message;
        }
        return result;
    }

    public static string ExtractJson(string content)
    {
        var s = content.Trim();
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
        var arr = JsonNode.Parse(json)?["boxes"]?.AsArray();
        if (arr == null) return list;

        foreach (var b in arr)
        {
            try
            {
                var text = b?["text"]?.GetValue<string>() ?? "";
                var tr = b?["translation"]?.GetValue<string>() ?? "";
                var box = b?["box"]?.AsArray();
                if (box == null || box.Count < 4) continue;

                double x1 = box[0]!.GetValue<double>(), y1 = box[1]!.GetValue<double>();
                double x2 = box[2]!.GetValue<double>(), y2 = box[3]!.GetValue<double>();
                double conf = 0;
                try { conf = b?["confidence"]?.GetValue<double>() ?? 0; } catch { }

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
