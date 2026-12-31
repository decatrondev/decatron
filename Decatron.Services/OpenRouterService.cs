using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Decatron.Core.Models;
using Decatron.Services.AI;

namespace Decatron.Services
{
    public class OpenRouterService
    {
        private readonly HttpClient _httpClient;
        private readonly OpenRouterClient _client;
        private readonly AiUsageRecorder _usage;
        private readonly ILogger<OpenRouterService> _logger;
        private readonly string _apiKey;

        public OpenRouterService(
            HttpClient httpClient,
            IConfiguration configuration,
            OpenRouterClient client,
            AiUsageRecorder usage,
            ILogger<OpenRouterService> logger)
        {
            _httpClient = httpClient;
            _client = client;
            _usage = usage;
            _logger = logger;
            _apiKey = configuration["OpenRouterSettings:ApiKey"] ?? "";
        }

        /// <summary>
        /// Genera una respuesta usando la API de OpenRouter. El uso queda registrado en ai_usage_logs.
        /// </summary>
        public async Task<AIResponse> GenerateResponseAsync(
            string prompt,
            string systemPrompt,
            string model = "qwen/qwen3.8-flash",
            int maxTokens = 60,
            bool truncateForTwitch = true,
            AiCallContext? ctx = null)
        {
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                _logger.LogInformation($"🤖 [OPENROUTER] Enviando prompt: '{prompt.Substring(0, Math.Min(50, prompt.Length))}...'");
                var r = await _client.ChatAsync(model, systemPrompt, prompt, ctx ?? AiCallContext.Unknown, maxTokens);

                var text = r.Text;
                // Truncar si es muy largo para Twitch
                if (truncateForTwitch && text.Length > 400)
                    text = text.Substring(0, 397) + "...";

                return new AIResponse
                {
                    Success = true,
                    Text = text,
                    TokensUsed = r.PromptTokens + r.CompletionTokens,
                    ResponseTimeMs = r.ResponseTimeMs,
                    Provider = "openrouter"
                };
            }
            catch (Exception ex)
            {
                stopwatch.Stop();
                _logger.LogError(ex, "❌ [OPENROUTER] Error al llamar API");
                return new AIResponse
                {
                    Success = false,
                    ErrorMessage = ex.Message,
                    ResponseTimeMs = (int)stopwatch.ElapsedMilliseconds,
                    Provider = "openrouter"
                };
            }
        }

        /// <summary>
        /// Genera una respuesta en streaming usando la API de OpenRouter (SSE)
        /// </summary>
        public async IAsyncEnumerable<string> GenerateStreamingResponseAsync(
            string prompt,
            string systemPrompt,
            string model = "qwen/qwen3.8-flash",
            int maxTokens = 2000,
            [EnumeratorCancellation] CancellationToken cancellationToken = default,
            AiCallContext? ctx = null)
        {
            ctx ??= AiCallContext.Unknown;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int promptTokens = 0, completionTokens = 0;
            decimal? cost = null;
            if (string.IsNullOrEmpty(_apiKey) || (Decatron.Core.Interfaces.TenantAmbient.Current ?? 1) != 1) // Fase 5.8: la llave es del #1
            {
                _logger.LogError("❌ [OPENROUTER-STREAM] API Key no configurada");
                throw new InvalidOperationException("API Key de OpenRouter no configurada");
            }

            var url = "https://openrouter.ai/api/v1/chat/completions";

            var requestBody = new
            {
                model = model,
                max_tokens = maxTokens,
                stream = true,
                usage = new { include = true },
                reasoning = new { enabled = false },
                messages = new object[]
                {
                    new { role = "system", content = systemPrompt },
                    new { role = "user", content = prompt }
                }
            };

            var jsonContent = JsonSerializer.Serialize(requestBody);
            var content = new StringContent(jsonContent, Encoding.UTF8, "application/json");

            using var request = new HttpRequestMessage(HttpMethod.Post, url);
            request.Content = content;
            request.Headers.Add("Authorization", $"Bearer {_apiKey}");
            request.Headers.Add("HTTP-Referer", "https://decatron.net");
            request.Headers.Add("X-Title", "Decatron Bot");

            _logger.LogInformation($"🤖 [OPENROUTER-STREAM] Iniciando stream: '{prompt.Substring(0, Math.Min(50, prompt.Length))}...'");

            using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var errorBody = await response.Content.ReadAsStringAsync(cancellationToken);
                _logger.LogError($"❌ [OPENROUTER-STREAM] Error API: {response.StatusCode} - {errorBody}");
                _ = _usage.Record(ctx, "openrouter", model, 0, 0, (int)sw.ElapsedMilliseconds, false, $"OpenRouter {(int)response.StatusCode}");
                throw new HttpRequestException($"OpenRouter API error: {response.StatusCode}");
            }

            using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var reader = new StreamReader(stream);

            while (!reader.EndOfStream && !cancellationToken.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(cancellationToken);

                if (string.IsNullOrEmpty(line)) continue;
                if (!line.StartsWith("data: ")) continue;

                var data = line.Substring(6);
                if (data == "[DONE]") break;

                string? parsedToken = null;
                try
                {
                    var json = JsonSerializer.Deserialize<JsonElement>(data);
                    if (json.TryGetProperty("usage", out var u) && u.ValueKind == JsonValueKind.Object)
                    {
                        if (u.TryGetProperty("prompt_tokens", out var pt)) promptTokens = pt.GetInt32();
                        if (u.TryGetProperty("completion_tokens", out var ctok)) completionTokens = ctok.GetInt32();
                        if (u.TryGetProperty("cost", out var costEl) && costEl.TryGetDecimal(out var costVal)) cost = costVal;
                    }
                    if (json.TryGetProperty("choices", out var choices) && choices.GetArrayLength() > 0)
                    {
                        var choice = choices[0];
                        if (choice.TryGetProperty("delta", out var delta) &&
                            delta.TryGetProperty("content", out var contentToken))
                        {
                            parsedToken = contentToken.GetString();
                        }
                    }
                }
                catch (JsonException)
                {
                    // Skip malformed chunks
                }

                if (!string.IsNullOrEmpty(parsedToken))
                {
                    yield return parsedToken;
                }
            }

            _ = _usage.Record(ctx, "openrouter", model, promptTokens, completionTokens, (int)sw.ElapsedMilliseconds, true, actualCostUsd: cost);
            _logger.LogInformation("✅ [OPENROUTER-STREAM] Stream completado ({Ms}ms, in={In} out={Out})", sw.ElapsedMilliseconds, promptTokens, completionTokens);
        }
    }

    /// <summary>
    /// Respuesta unificada para servicios de IA
    /// </summary>
    public class AIResponse
    {
        public bool Success { get; set; }
        public string? Text { get; set; }
        public string? ErrorMessage { get; set; }
        public int TokensUsed { get; set; }
        public int ResponseTimeMs { get; set; }
        public string Provider { get; set; } = "unknown";
    }
}
