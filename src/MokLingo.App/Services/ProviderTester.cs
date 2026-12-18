using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using MokLingo.Core.Settings;

namespace MokLingo.App.Services;

public sealed record ConnectionTestResult(bool Ok, IReadOnlyList<string> Models, string Message, long LatencyMs);

/// <summary>Tests an OpenAI-compatible provider by calling GET {baseUrl}/models (also lists the model ids).</summary>
public static class ProviderTester
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    public static async Task<ConnectionTestResult> FetchModelsAsync(ProviderConfig provider, string apiKey, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var baseUrl = (provider.BaseUrl ?? "").Trim().TrimEnd('/');
            if (string.IsNullOrWhiteSpace(baseUrl))
                return new ConnectionTestResult(false, Array.Empty<string>(), "ยังไม่ได้ใส่ Base URL", 0);
            if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                return new ConnectionTestResult(false, Array.Empty<string>(), "Base URL ไม่ถูกต้อง (ต้องขึ้นต้นด้วย http:// หรือ https://)", 0);

            using var req = new HttpRequestMessage(HttpMethod.Get, baseUrl + "/models");
            if (!string.IsNullOrWhiteSpace(apiKey)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

            using var resp = await Http.SendAsync(req, ct);
            var raw = await resp.Content.ReadAsStringAsync(ct);
            sw.Stop();

            if (!resp.IsSuccessStatusCode)
            {
                var msg = resp.StatusCode == System.Net.HttpStatusCode.Unauthorized
                    ? "คีย์ API ไม่ถูกต้องหรือยังไม่ได้ใส่ (HTTP 401)"
                    : $"HTTP {(int)resp.StatusCode}: {Trunc(raw, 200)}";
                return new ConnectionTestResult(false, Array.Empty<string>(), msg, sw.ElapsedMilliseconds);
            }

            var models = new List<string>();
            try
            {
                using var doc = JsonDocument.Parse(raw);
                if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
                {
                    foreach (var m in data.EnumerateArray())
                    {
                        if (m.ValueKind != JsonValueKind.Object) continue;
                        if (!m.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.String) continue;
                        var id = idEl.GetString();
                        if (!string.IsNullOrWhiteSpace(id) && !models.Contains(id)) models.Add(id);
                    }
                }
            }
            catch (JsonException)
            {
                return new ConnectionTestResult(false, Array.Empty<string>(), "ตอบกลับไม่ใช่ JSON ของ OpenAI-compatible /models", sw.ElapsedMilliseconds);
            }

            var message = models.Count > 0 ? $"เชื่อมต่อสำเร็จ • {models.Count} โมเดล" : "เชื่อมต่อสำเร็จ แต่ไม่พบรายการโมเดล";
            return new ConnectionTestResult(true, models, message, sw.ElapsedMilliseconds);
        }
        catch (TaskCanceledException)
        {
            sw.Stop();
            return new ConnectionTestResult(false, Array.Empty<string>(), "หมดเวลารอ (timeout 10 วิ) — ตรวจว่าเซิร์ฟเวอร์ทำงานอยู่", sw.ElapsedMilliseconds);
        }
        catch (HttpRequestException ex)
        {
            sw.Stop();
            return new ConnectionTestResult(false, Array.Empty<string>(), "เชื่อมต่อไม่ได้: " + ex.Message, sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new ConnectionTestResult(false, Array.Empty<string>(), ex.Message, sw.ElapsedMilliseconds);
        }
    }

    private static string Trunc(string s, int max) => s.Length <= max ? s : s[..max] + "…";
}
