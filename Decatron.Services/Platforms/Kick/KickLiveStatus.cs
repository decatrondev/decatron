using System;
using System.Collections.Concurrent;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.Platforms.Kick
{
    /// <summary>
    /// Si un canal de Kick está en directo y desde cuándo. Se alimenta del aviso <c>livestream.status.updated</c> del webhook
    /// (al instante) y, si no hay dato reciente (p. ej. tras reiniciar el backend), consulta <c>users/livestreams</c> con el token
    /// de aplicación (sin scopes). Todo en memoria. Nunca lanza: si Kick no responde, devuelve null («no se sabe»).
    /// Lo usa el Árbol de regalos (A7) para escribir en el chat solo con el directo en vivo.
    /// </summary>
    public sealed class KickLiveStatus
    {
        public sealed record Info(bool Live, DateTime? StartedAtUtc, DateTime CheckedAtUtc);

        /// <summary>Un dato más viejo que esto se vuelve a consultar.</summary>
        public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(3);

        private readonly ConcurrentDictionary<string, Info> _status = new();
        private readonly KickOAuthClient _kickOAuth;
        private readonly IHttpClientFactory _http;
        private readonly ILogger<KickLiveStatus> _logger;
        private string? _token;
        private DateTime _tokenUntil;

        public KickLiveStatus(KickOAuthClient kickOAuth, IHttpClientFactory http, ILogger<KickLiveStatus> logger)
        {
            _kickOAuth = kickOAuth; _http = http; _logger = logger;
        }

        /// <summary>Lo llama el webhook de Kick al llegar livestream.status.updated.</summary>
        public void Set(string kickUserId, bool live, DateTime? atUtc)
        {
            if (string.IsNullOrEmpty(kickUserId)) return;
            var now = DateTime.UtcNow;
            _status[kickUserId] = new Info(live, live ? (atUtc ?? now) : null, now);
        }

        public async Task<Info?> GetAsync(string kickUserId)
        {
            if (string.IsNullOrEmpty(kickUserId)) return null;
            var now = DateTime.UtcNow;
            if (_status.TryGetValue(kickUserId, out var hit) && now - hit.CheckedAtUtc <= MaxAge) return hit;
            var fresh = await QueryAsync(kickUserId);
            if (fresh == null) return null;
            _status[kickUserId] = fresh;
            return fresh;
        }

        private async Task<Info?> QueryAsync(string kickUserId)
        {
            try
            {
                var token = await TokenAsync();
                if (token == null) return null;
                var client = _http.CreateClient();
                client.Timeout = TimeSpan.FromSeconds(8);
                using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.kick.com/public/v1/users/livestreams?user_id={Uri.EscapeDataString(kickUserId)}");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using var res = await client.SendAsync(req);
                if (res.StatusCode == System.Net.HttpStatusCode.Unauthorized) { _token = null; return null; }
                if (!res.IsSuccessStatusCode) return null;
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
                if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) return null;
                var now = DateTime.UtcNow;
                if (data.GetArrayLength() == 0) return new Info(false, null, now);
                DateTime? started = data[0].TryGetProperty("started_at", out var s) && s.ValueKind == JsonValueKind.String
                    && DateTime.TryParse(s.GetString(), System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var st) ? st : null;
                return new Info(true, started, now);
            }
            catch (Exception ex)
            {
                // Sin token de cancelación: un OperationCanceledException acá es el tiempo agotado del HttpClient (8 s), no un apagado.
                // Dejarlo escapar tumbó todo el bot el 2026-12-20 00:17 (BackgroundServiceExceptionBehavior = StopHost).
                _logger.LogWarning(ex, "No se pudo consultar el directo de Kick");
                return null;
            }
        }

        private async Task<string?> TokenAsync()
        {
            if (_token != null && DateTime.UtcNow < _tokenUntil) return _token;
            try
            {
                var t = await _kickOAuth.GetAppTokenAsync();
                _token = t.AccessToken;
                _tokenUntil = DateTime.UtcNow.AddSeconds(Math.Max(60, t.ExpiresIn - 120));
                return _token;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "No se pudo obtener el token de aplicación de Kick");
                return null;
            }
        }
    }
}
