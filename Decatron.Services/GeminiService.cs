using System;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Decatron.Core.Models;
using Decatron.Services.AI;

namespace Decatron.Services
{
    public class GeminiService
    {
        private readonly HttpClient _httpClient;
        private readonly IConfiguration _configuration;
        private readonly ILogger<GeminiService> _logger;
        private readonly AiUsageRecorder _usage;
        private readonly string _apiKey;

        public GeminiService(
            HttpClient httpClient,
            IConfiguration configuration,
            AiUsageRecorder usage,
            ILogger<GeminiService> logger)
        {
            _httpClient = httpClient;
            _configuration = configuration;
            _usage = usage;
            _logger = logger;
            _apiKey = configuration["GeminiSettings:ApiKey"] ?? "";
        }

        /// <summary>
        /// Genera una respuesta usando la API de Gemini
        /// </summary>
        public async Task<AIResponse> GenerateResponseAsync(
            string prompt,
            string systemPrompt,
            string model = "gemini-3.5-flash-lite",
            int maxTokens = 60,
            bool truncateForTwitch = true,
            AiCallContext? ctx = null)
        {
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();

            try
            {
                if (string.IsNullOrEmpty(_apiKey) || (Decatron.Core.Interfaces.TenantAmbient.Current ?? 1) != 1) // Fase 5.8: la llave es del #1
                {
                    _logger.LogError("❌ API Key de Gemini no configurada");
                    return new AIResponse
                    {
                        Success = false,
                        ErrorMessage = "API Key no configurada",
                        Provider = "gemini"
                    };
                }

                var url = $"https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent?key={_apiKey}";

                var requestBody = new
                {
                    contents = new[]
                    {
                        new
                        {
                            parts = new[]
                            {
                                new { text = prompt }
                            }
                        }
                    },
                    systemInstruction = new
                    {
                        parts = new[]
                        {
                            new { text = systemPrompt }
                        }
                    },
                    generationConfig = new
                    {
                        maxOutputTokens = maxTokens,
                        temperature = 0.7,
                        topP = 0.95,
                        topK = 40
                    },
                    safetySettings = new[]
                    {
                        new { category = "HARM_CATEGORY_HARASSMENT", threshold = "BLOCK_MEDIUM_AND_ABOVE" },
                        new { category = "HARM_CATEGORY_HATE_SPEECH", threshold = "BLOCK_MEDIUM_AND_ABOVE" },
                        new { category = "HARM_CATEGORY_SEXUALLY_EXPLICIT", threshold = "BLOCK_MEDIUM_AND_ABOVE" },
                        new { category = "HARM_CATEGORY_DANGEROUS_CONTENT", threshold = "BLOCK_MEDIUM_AND_ABOVE" }
                    }
                };

                var jsonContent = JsonSerializer.Serialize(requestBody);
                var content = new StringContent(jsonContent, Encoding.UTF8, "application/json");

                _logger.LogInformation($"🤖 [GEMINI] Enviando prompt: '{prompt.Substring(0, Math.Min(50, prompt.Length))}...'");

                var response = await _httpClient.PostAsync(url, content);
                var responseBody = await response.Content.ReadAsStringAsync();

                stopwatch.Stop();

                if (response.IsSuccessStatusCode)
                {
                    var geminiResponse = JsonSerializer.Deserialize<JsonElement>(responseBody);

                    // Extraer el texto de la respuesta
                    if (geminiResponse.TryGetProperty("candidates", out var candidates) &&
                        candidates.GetArrayLength() > 0)
                    {
                        var candidate = candidates[0];
                        if (candidate.TryGetProperty("content", out var contentProp) &&
                            contentProp.TryGetProperty("parts", out var parts) &&
                            parts.GetArrayLength() > 0)
                        {
                            var text = parts[0].GetProperty("text").GetString() ?? "";

                            // Truncar si es muy largo para Twitch (máx ~450 chars para dejar espacio al prefix)
                            if (truncateForTwitch && text.Length > 400)
                            {
                                text = text.Substring(0, 397) + "...";
                            }

                            // Obtener tokens usados si está disponible
                            int tokensUsed = 0, promptTokens = 0;
                            if (geminiResponse.TryGetProperty("usageMetadata", out var usage))
                            {
                                if (usage.TryGetProperty("totalTokenCount", out var tokenCount)) tokensUsed = tokenCount.GetInt32();
                                if (usage.TryGetProperty("promptTokenCount", out var pc)) promptTokens = pc.GetInt32();
                            }
                            _ = _usage.Record(ctx, "gemini", model, promptTokens, Math.Max(0, tokensUsed - promptTokens), (int)stopwatch.ElapsedMilliseconds, true);

                            _logger.LogInformation($"✅ [GEMINI] Respuesta recibida ({stopwatch.ElapsedMilliseconds}ms, {tokensUsed} tokens)");

                            return new AIResponse
                            {
                                Success = true,
                                Text = text,
                                TokensUsed = tokensUsed,
                                ResponseTimeMs = (int)stopwatch.ElapsedMilliseconds,
                                Provider = "gemini"
                            };
                        }
                    }

                    _logger.LogWarning($"⚠️ [GEMINI] Respuesta sin contenido válido: {responseBody}");
                    return new AIResponse
                    {
                        Success = false,
                        ErrorMessage = "Respuesta sin contenido válido",
                        ResponseTimeMs = (int)stopwatch.ElapsedMilliseconds,
                        Provider = "gemini"
                    };
                }
                else
                {
                    _logger.LogError($"❌ [GEMINI] Error API: {response.StatusCode} - {responseBody}");
                    _ = _usage.Record(ctx, "gemini", model, 0, 0, (int)stopwatch.ElapsedMilliseconds, false, $"Gemini {(int)response.StatusCode}");
                    return new AIResponse
                    {
                        Success = false,
                        ErrorMessage = $"Error API: {response.StatusCode}",
                        ResponseTimeMs = (int)stopwatch.ElapsedMilliseconds,
                        Provider = "gemini"
                    };
                }
            }
            catch (Exception ex)
            {
                stopwatch.Stop();
                _logger.LogError(ex, "❌ [GEMINI] Excepción al llamar API");
                _ = _usage.Record(ctx, "gemini", model, 0, 0, (int)stopwatch.ElapsedMilliseconds, false, ex.Message);
                return new AIResponse
                {
                    Success = false,
                    ErrorMessage = ex.Message,
                    ResponseTimeMs = (int)stopwatch.ElapsedMilliseconds,
                    Provider = "gemini"
                };
            }
        }
    }
}
