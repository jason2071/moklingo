using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using MokLingo.Core.Translation;

namespace MokLingo.App.Translation;

public sealed class LlmClientOptions
{
    public string BaseUrl { get; init; } = "";
    public string ApiKey { get; init; } = "";
    public string Model { get; init; } = "";
    public double Temperature { get; init; } = 0.2;
    public int MaxTokens { get; init; } = 1024;
    public int TimeoutSec { get; init; } = 60;
}

public sealed class LlmCallResult
{
    public bool Ok;
    public string Content = "";
    public string Usage = "";
    public string Raw = "";
    public long LatencyMs;
    public string? Error;
    public string FinishReason = "";
}

/// <summary>OpenAI-compatible chat client (LM Studio / OpenRouter / Ollama / OpenAI ...).</summary>
public static class LlmClient
{
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    public static Task<LlmCallResult> ChatAsync(LlmClientOptions o, string systemPrompt, string userContent, CancellationToken ct = default)
    {
        var messages = new JsonArray
        {
            new JsonObject { ["role"] = "system", ["content"] = systemPrompt },
            new JsonObject { ["role"] = "user", ["content"] = userContent },
        };
        var payload = new JsonObject
        {
            ["model"] = o.Model,
            ["temperature"] = o.Temperature,
            ["max_tokens"] = Math.Max(16, o.MaxTokens),
            ["messages"] = messages,
        };
        return PostAsync(o, payload, ct);
    }

    public static Task<LlmCallResult> VisionAsync(LlmClientOptions o, byte[] jpeg, string prompt, CancellationToken ct = default)
    {
        var dataUrl = "data:image/jpeg;base64," + Convert.ToBase64String(jpeg);
        var payload = new JsonObject
        {
            ["model"] = o.Model,
            ["temperature"] = o.Temperature,
            ["max_tokens"] = Math.Max(512, o.MaxTokens),
            ["messages"] = new JsonArray
            {
                new JsonObject
                {
                    ["role"] = "user",
                    ["content"] = new JsonArray
                    {
                        new JsonObject { ["type"] = "text", ["text"] = prompt },
                        new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = dataUrl } },
                    },
                },
            },
        };
        return PostAsync(o, payload, ct);
    }

    private static async Task<LlmCallResult> PostAsync(LlmClientOptions o, JsonObject payload, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var result = new LlmCallResult();
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(o.TimeoutSec, 5, 300)));

            using var req = new HttpRequestMessage(HttpMethod.Post, o.BaseUrl.Trim().TrimEnd('/') + "/chat/completions");
            if (!string.IsNullOrWhiteSpace(o.ApiKey)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", o.ApiKey);
            req.Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json");

            using var resp = await Http.SendAsync(req, timeoutCts.Token);
            var raw = await resp.Content.ReadAsStringAsync(timeoutCts.Token);
            sw.Stop();
            result.Raw = raw;
            result.LatencyMs = sw.ElapsedMilliseconds;

            if (!resp.IsSuccessStatusCode)
            {
                result.Error = resp.StatusCode == System.Net.HttpStatusCode.Unauthorized
                    ? "คีย์ API ไม่ถูกต้องหรือยังไม่ได้ใส่ (HTTP 401)"
                    : $"HTTP {(int)resp.StatusCode}: {Trunc(raw, 300)}";
                return result;
            }

            result.Content = LlmResponseParser.GetChatContent(raw, out var usage);
            result.Usage = usage;
            result.FinishReason = LlmResponseParser.GetFinishReason(raw);
            result.Ok = true;
            return result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            sw.Stop();
            result.LatencyMs = sw.ElapsedMilliseconds;
            result.Error = "ยกเลิก";
            throw;
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            result.LatencyMs = sw.ElapsedMilliseconds;
            result.Error = $"หมดเวลารอคำตอบ ({o.TimeoutSec} วิ)";
            return result;
        }
        catch (Exception ex)
        {
            sw.Stop();
            result.LatencyMs = sw.ElapsedMilliseconds;
            result.Error = ex.Message;
            return result;
        }
    }

    public static string Trunc(string s, int max) => s.Length <= max ? s : s[..max] + "…";
}
