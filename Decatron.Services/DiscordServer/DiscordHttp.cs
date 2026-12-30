using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.DiscordServer;

/// <summary>Peticiones a la API de Discord con el token del bot. Respeta los límites de Discord (429) y reintenta unas pocas veces.</summary>
public sealed class DiscordHttp
{
    private const string Base = "https://discord.com/api/v10";
    private readonly IHttpClientFactory _http;
    private readonly string _token;
    private readonly ILogger _logger;

    public DiscordHttp(IHttpClientFactory http, string token, ILogger logger) { _http = http; _token = token; _logger = logger; }

    public async Task<JsonDocument> SendAsync(HttpMethod method, string path, object? body = null)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var client = _http.CreateClient();
            var req = new HttpRequestMessage(method, Base + path);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bot", _token);
            req.Headers.UserAgent.ParseAdd("DiscordBot (https://decatron.net, 1.0)");
            if (body != null) req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

            var resp = await client.SendAsync(req);
            var text = await resp.Content.ReadAsStringAsync();

            if (resp.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var wait = 1.0;
                try { wait = JsonDocument.Parse(text).RootElement.GetProperty("retry_after").GetDouble(); } catch { /* 1 s */ }
                _logger.LogWarning("[Discord] Límite de ritmo en {Path}: se espera {Wait:F1} s", path, wait);
                await Task.Delay(TimeSpan.FromSeconds(Math.Min(wait, 30) + 0.2));
                continue;
            }
            if (!resp.IsSuccessStatusCode)
            {
                int code = 0; var msg = text;
                try { var j = JsonDocument.Parse(text).RootElement; code = j.TryGetProperty("code", out var c) ? c.GetInt32() : 0; msg = j.TryGetProperty("message", out var m) ? m.GetString() ?? text : text; } catch { /* texto crudo */ }
                throw new DiscordApiException((int)resp.StatusCode, code, msg);
            }
            return string.IsNullOrWhiteSpace(text) ? JsonDocument.Parse("{}") : JsonDocument.Parse(text);
        }
        throw new DiscordApiException(429, 0, "Demasiados reintentos por límite de ritmo");
    }
}
