using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using MokLingo.Core.Settings;

namespace MokLingo.App.Services;

public sealed record ConnectionTestResult(bool Ok, IReadOnlyList<ModelInfo> Models, string Message, long LatencyMs);

/// <summary>Tests an OpenAI-compatible provider by calling GET {baseUrl}/models (also lists the text-output models, sorted by name).</summary>
public static class ProviderTester
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    public static async Task<ConnectionTestResult> FetchModelsAsync(ProviderConfig provider, string apiKey, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var baseUrl = (provider.BaseUrl ?? "").Trim().TrimEnd('/');
            if (string.IsNullOrWhiteSpace(baseUrl))
                return new ConnectionTestResult(false, Array.Empty<ModelInfo>(), "ยังไม่ได้ใส่ Base URL", 0);
            if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                return new ConnectionTestResult(false, Array.Empty<ModelInfo>(), "Base URL ไม่ถูกต้อง (ต้องขึ้นต้นด้วย http:// หรือ https://)", 0);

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
                return new ConnectionTestResult(false, Array.Empty<ModelInfo>(), msg, sw.ElapsedMilliseconds);
            }

            List<ModelInfo> models;
            try
            {
                models = ModelCatalog.ParseOpenAiModels(raw);
            }
            catch (JsonException)
            {
                return new ConnectionTestResult(false, Array.Empty<ModelInfo>(), "ตอบกลับไม่ใช่ JSON ของ OpenAI-compatible /models", sw.ElapsedMilliseconds);
            }

            var message = models.Count > 0
                ? $"เชื่อมต่อสำเร็จ • {models.Count} โมเดลข้อความ (เรียงตามชื่อ)"
                : "เชื่อมต่อสำเร็จ แต่ไม่พบโมเดลที่ใช้แปลข้อความ";
            return new ConnectionTestResult(true, models, message, sw.ElapsedMilliseconds);
        }
        catch (TaskCanceledException)
        {
            sw.Stop();
            return new ConnectionTestResult(false, Array.Empty<ModelInfo>(), "หมดเวลารอ (timeout 15 วิ) — ตรวจว่าเซิร์ฟเวอร์ทำงานอยู่", sw.ElapsedMilliseconds);
        }
        catch (HttpRequestException ex)
        {
            sw.Stop();
            return new ConnectionTestResult(false, Array.Empty<ModelInfo>(), "เชื่อมต่อไม่ได้: " + ex.Message, sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new ConnectionTestResult(false, Array.Empty<ModelInfo>(), ex.Message, sw.ElapsedMilliseconds);
        }
    }

    private static string Trunc(string s, int max) => s.Length <= max ? s : s[..max] + "…";
}
