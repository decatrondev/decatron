using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Core.Models;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.Payments.MercadoPago
{
    /// <summary>Resultado de terminar la conexión. Error es una clave corta para la URL de vuelta, nunca el texto de Mercado Pago.</summary>
    public sealed record MercadoPagoConnectResult(bool Ok, string? Error = null);

    /// <summary>
    /// Conexión OAuth de la cuenta de Mercado Pago de cada canal y su token. Lee "MercadoPagoSettings" en cada llamada
    /// (recarga en caliente de appsettings.Secrets.json): ClientId, ClientSecret, WebhookSecret, RedirectUri,
    /// Enabled (visible para todos) y PreviewUserIds (solo esos usuarios lo ven mientras Enabled es false).
    /// </summary>
    public class MercadoPagoService
    {
        private readonly DecatronDbContext _db;
        private readonly IHttpClientFactory _http;
        private readonly IConfiguration _config;
        private readonly IMemoryCache _cache;
        private readonly ILogger<MercadoPagoService> _logger;

        public MercadoPagoService(DecatronDbContext db, IHttpClientFactory http, IConfiguration config, IMemoryCache cache, ILogger<MercadoPagoService> logger)
        {
            _db = db; _http = http; _config = config; _cache = cache; _logger = logger;
        }

        private IConfigurationSection S => _config.GetSection("MercadoPagoSettings");
        public string ClientId => S["ClientId"] ?? "";
        private string ClientSecret => S["ClientSecret"] ?? "";
        public string WebhookSecret => S["WebhookSecret"] ?? "";
        /// <summary>Países (site_id) de las cuentas que puede cobrar nuestra aplicación (MercadoPagoSettings:SiteIds).</summary>
        public bool SiteSupported(string? siteId)
            => MercadoPagoRules.SiteAllowed(SiteIds, siteId);
        private IEnumerable<string> SiteIds => S.GetSection("SiteIds").GetChildren().Select(c => c.Value ?? "");
        /// <summary>Si esta conexión puede cobrar: con credenciales propias siempre; con OAuth, solo cuentas de SiteIds.</summary>
        public bool CanCharge(MercadoPagoConnection c) => MercadoPagoRules.CanCharge(c.AuthMode, SiteIds, c.SiteId);
        private string RedirectUri => S["RedirectUri"] ?? "";

        public bool IsConfigured => !string.IsNullOrEmpty(ClientId) && !string.IsNullOrEmpty(ClientSecret) && !string.IsNullOrEmpty(RedirectUri);

        /// <summary>Si este usuario ve Mercado Pago (lanzamiento por etapas).</summary>
        public bool IsAvailableFor(long userId)
        {
            if (!IsConfigured) return false;
            if (S.GetValue<bool>("Enabled")) return true;
            return S.GetSection("PreviewUserIds").GetChildren().Any(c => long.TryParse(c.Value, out var id) && id == userId);
        }

        // ------------------------------------------------------------------ Modo prueba por canal

        /// <summary>
        /// Canal en modo prueba: conecta con el vendedor de prueba (TESTUSER…) y sus cobros quedan marcados como prueba.
        /// Sin test_token: con credenciales TEST- el checkout de prueba se quedaba con el botón Pagar sin responder (2026-12-12);
        /// las credenciales APP_USR de un usuario de prueba no mueven dinero real. Por eso solo se acepta un usuario de prueba.
        /// No es un interruptor global: los demás canales siguen en live.
        /// </summary>
        public Task<bool> IsTestChannelAsync(long channelOwnerId, CancellationToken ct = default)
            => _db.MercadoPagoTestChannels.AsNoTracking().AnyAsync(t => t.ChannelOwnerId == channelOwnerId, ct);

        // ------------------------------------------------------------------ Conectar

        private sealed record PendingConnect(long ChannelOwnerId, string Verifier);

        public string StartConnect(long channelOwnerId)
        {
            var state = MercadoPagoRules.CreateState();
            var verifier = MercadoPagoRules.CreateCodeVerifier();
            _cache.Set($"mp_oauth_{state}", new PendingConnect(channelOwnerId, verifier), TimeSpan.FromMinutes(10));
            return MercadoPagoRules.BuildAuthorizationUrl(ClientId, RedirectUri, state, MercadoPagoRules.CodeChallenge(verifier));
        }

        public async Task<MercadoPagoConnectResult> CompleteConnectAsync(string? code, string? state, CancellationToken ct = default)
        {
            if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(state)) return new(false, "missing_code");
            if (!_cache.TryGetValue($"mp_oauth_{state}", out PendingConnect? pending) || pending == null) return new(false, "expired");
            _cache.Remove($"mp_oauth_{state}");

            var test = await IsTestChannelAsync(pending.ChannelOwnerId, ct);
            var body = new Dictionary<string, object?>
            {
                ["client_id"] = ClientId,
                ["client_secret"] = ClientSecret,
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["redirect_uri"] = RedirectUri,
                ["code_verifier"] = pending.Verifier,
            };
            var token = await PostTokenAsync(body, ct);
            if (token == null) return new(false, "token");

            var (_, siteId, nickname) = await GetAccountAsync(token.AccessToken, ct);
            // Candado: en un canal en prueba solo entra un usuario de prueba; una cuenta real cobraría dinero de verdad.
            if (test && !MercadoPagoRules.LooksLikeTestUser(nickname))
            {
                _logger.LogWarning("[MercadoPago] Canal {Owner} en prueba intentó conectar una cuenta que no es de prueba ({User}): rechazada",
                    pending.ChannelOwnerId, token.UserId);
                return new(false, "not_test_user");
            }
            var now = DateTime.UtcNow;
            var row = await _db.MercadoPagoConnections.FirstOrDefaultAsync(c => c.ChannelOwnerId == pending.ChannelOwnerId, ct);
            if (row == null)
            {
                row = new MercadoPagoConnection { ChannelOwnerId = pending.ChannelOwnerId, ConnectedAt = now };
                _db.MercadoPagoConnections.Add(row);
            }
            else row.ConnectedAt = now;
            row.MpUserId = token.UserId;
            row.Nickname = nickname;
            row.SiteId = siteId ?? "";
            row.Currency = MercadoPagoRules.CurrencyForSite(siteId);
            row.AccessToken = token.AccessToken;
            row.RefreshToken = token.RefreshToken ?? "";
            row.PublicKey = token.PublicKey;
            row.LiveMode = token.LiveMode;
            row.TestMode = test;
            row.AuthMode = MercadoPagoRules.AuthOAuth;
            row.OwnClientId = null;
            row.OwnClientSecret = null;
            row.ExpiresAt = MercadoPagoRules.ExpiresAt(now, token.ExpiresIn);
            row.Status = "connected";
            row.LastError = null;
            row.UpdatedAt = now;
            await _db.SaveChangesAsync(ct);
            _logger.LogInformation("[MercadoPago] Canal {Owner} conectó su cuenta (sitio {Site}, live {Live}, prueba {Test})", pending.ChannelOwnerId, row.SiteId, row.LiveMode, test);
            return new(true);
        }

        /// <summary>
        /// Conectar con el Client ID y Client Secret de la aplicación propia del streamer (grant client_credentials).
        /// El cobro queda a nombre de su aplicación (marketplace NONE), así que no aplica la regla de país de la aplicación
        /// de Decatron. Las credenciales se comprueban pidiendo un token antes de guardarlas; el secreto se guarda cifrado.
        /// </summary>
        public async Task<MercadoPagoConnectResult> ConnectOwnAsync(long channelOwnerId, string? clientId, string? clientSecret, CancellationToken ct = default)
        {
            var id = (clientId ?? "").Trim();
            var secret = (clientSecret ?? "").Trim();
            if (!MercadoPagoRules.ValidClientId(id) || !MercadoPagoRules.ValidClientSecret(secret)) return new(false, "own_format");

            var token = await PostTokenAsync(new Dictionary<string, object?>
            {
                ["client_id"] = id,
                ["client_secret"] = secret,
                ["grant_type"] = "client_credentials",
            }, ct);
            if (token == null) return new(false, "own_rejected");

            var (accountId, siteId, nickname) = await GetAccountAsync(token.AccessToken, ct);
            var mpUserId = token.UserId > 0 ? token.UserId : accountId;
            if (mpUserId <= 0 || string.IsNullOrEmpty(siteId)) return new(false, "own_rejected");

            var test = await IsTestChannelAsync(channelOwnerId, ct);
            if (test && !MercadoPagoRules.LooksLikeTestUser(nickname))
            {
                _logger.LogWarning("[MercadoPago] Canal {Owner} en prueba intentó conectar credenciales de una cuenta que no es de prueba ({User}): rechazada",
                    channelOwnerId, mpUserId);
                return new(false, "not_test_user");
            }

            var now = DateTime.UtcNow;
            var row = await _db.MercadoPagoConnections.FirstOrDefaultAsync(c => c.ChannelOwnerId == channelOwnerId, ct);
            if (row == null)
            {
                row = new MercadoPagoConnection { ChannelOwnerId = channelOwnerId, ConnectedAt = now };
                _db.MercadoPagoConnections.Add(row);
            }
            else row.ConnectedAt = now;
            row.MpUserId = mpUserId;
            row.Nickname = nickname;
            row.SiteId = siteId;
            row.Currency = MercadoPagoRules.CurrencyForSite(siteId);
            row.AccessToken = token.AccessToken;
            row.RefreshToken = "";
            row.PublicKey = token.PublicKey;
            // client_credentials no siempre trae live_mode: con credenciales de producción es live salvo que diga lo contrario.
            row.LiveMode = token.LiveModeKnown ? token.LiveMode : true;
            row.TestMode = test;
            row.AuthMode = MercadoPagoRules.AuthOwn;
            row.OwnClientId = id;
            row.OwnClientSecret = secret;
            row.ExpiresAt = MercadoPagoRules.ExpiresAt(now, token.ExpiresIn > 0 ? token.ExpiresIn : 21600);
            row.Status = "connected";
            row.LastError = null;
            row.UpdatedAt = now;
            await _db.SaveChangesAsync(ct);
            _logger.LogInformation("[MercadoPago] Canal {Owner} conectó su cuenta con credenciales propias (sitio {Site}, prueba {Test})", channelOwnerId, row.SiteId, test);
            return new(true);
        }

        /// <summary>Si la cuenta de Mercado Pago está conectada con credenciales propias (sus avisos de pago no llevan nuestra firma).</summary>
        public Task<bool> IsOwnCredentialsUserAsync(long mpUserId, CancellationToken ct = default)
            => _db.MercadoPagoConnections.AsNoTracking().AnyAsync(c => c.MpUserId == mpUserId && c.AuthMode == MercadoPagoRules.AuthOwn, ct);

        public Task<MercadoPagoConnection?> GetConnectionAsync(long channelOwnerId, CancellationToken ct = default)
            => _db.MercadoPagoConnections.AsNoTracking().FirstOrDefaultAsync(c => c.ChannelOwnerId == channelOwnerId, ct);

        public async Task DisconnectAsync(long channelOwnerId, CancellationToken ct = default)
        {
            var row = await _db.MercadoPagoConnections.FirstOrDefaultAsync(c => c.ChannelOwnerId == channelOwnerId, ct);
            if (row == null) return;
            _db.MercadoPagoConnections.Remove(row);
            await _db.SaveChangesAsync(ct);
            _logger.LogInformation("[MercadoPago] Canal {Owner} desconectó su cuenta", channelOwnerId);
        }

        /// <summary>La cuenta quitó el permiso desde Mercado Pago (aviso mp-connect): se marca para avisar en el panel.</summary>
        public async Task MarkRevokedAsync(long mpUserId, CancellationToken ct = default)
        {
            var rows = await _db.MercadoPagoConnections.Where(c => c.MpUserId == mpUserId).ToListAsync(ct);
            foreach (var r in rows) { r.Status = "revoked"; r.UpdatedAt = DateTime.UtcNow; }
            if (rows.Count > 0)
            {
                await _db.SaveChangesAsync(ct);
                _logger.LogInformation("[MercadoPago] Cuenta {MpUser} quitó el permiso desde Mercado Pago ({Count} canal(es))", mpUserId, rows.Count);
            }
        }

        // ------------------------------------------------------------------ Token válido

        /// <summary>Token para cobrar a nombre del canal; lo renueva si está por vencer. Null si no hay conexión usable.</summary>
        public async Task<string?> GetValidAccessTokenAsync(long channelOwnerId, CancellationToken ct = default)
        {
            var row = await _db.MercadoPagoConnections.FirstOrDefaultAsync(c => c.ChannelOwnerId == channelOwnerId, ct);
            if (row == null || row.Status == "revoked") return null;
            if (MercadoPagoRules.NeedsRefresh(row.AuthMode, row.ExpiresAt, DateTime.UtcNow))
                await RefreshAsync(row, ct);
            return row.Status == "connected" || row.ExpiresAt > DateTime.UtcNow ? row.AccessToken : null;
        }

        /// <summary>Renueva las conexiones que vencen pronto (lo llama el servicio diario).</summary>
        public async Task<int> RefreshDueAsync(CancellationToken ct = default)
        {
            var limit = DateTime.UtcNow + MercadoPagoRules.RefreshWindow;
            var due = await _db.MercadoPagoConnections.Where(c => c.Status != "revoked" && c.ExpiresAt < limit).ToListAsync(ct);
            foreach (var row in due) await RefreshAsync(row, ct);
            return due.Count;
        }

        private async Task RefreshAsync(MercadoPagoConnection row, CancellationToken ct)
        {
            if (MercadoPagoRules.IsOwn(row.AuthMode)) { await RefreshOwnAsync(row, ct); return; }
            if (string.IsNullOrEmpty(row.RefreshToken)) { row.Status = "refresh_failed"; row.LastError = "no_refresh_token"; await _db.SaveChangesAsync(ct); return; }
            var body = new Dictionary<string, object?>
            {
                ["client_id"] = ClientId,
                ["client_secret"] = ClientSecret,
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = row.RefreshToken,
            };
            var token = await PostTokenAsync(body, ct);
            var now = DateTime.UtcNow;
            if (token == null)
            {
                row.Status = "refresh_failed";
                row.LastError = "refresh";
                row.UpdatedAt = now;
            }
            else
            {
                row.AccessToken = token.AccessToken;
                // Cada renovación entrega un refresh_token nuevo: se guarda siempre.
                if (!string.IsNullOrEmpty(token.RefreshToken)) row.RefreshToken = token.RefreshToken;
                row.ExpiresAt = MercadoPagoRules.ExpiresAt(now, token.ExpiresIn);
                row.Status = "connected";
                row.LastError = null;
                row.UpdatedAt = now;
            }
            await _db.SaveChangesAsync(ct);
        }

        /// <summary>Credenciales propias: se pide un token nuevo con client_credentials (no hay refresh_token).</summary>
        private async Task RefreshOwnAsync(MercadoPagoConnection row, CancellationToken ct)
        {
            var now = DateTime.UtcNow;
            TokenData? token = null;
            if (!string.IsNullOrEmpty(row.OwnClientId) && !string.IsNullOrEmpty(row.OwnClientSecret))
                token = await PostTokenAsync(new Dictionary<string, object?>
                {
                    ["client_id"] = row.OwnClientId,
                    ["client_secret"] = row.OwnClientSecret,
                    ["grant_type"] = "client_credentials",
                }, ct);
            if (token == null)
            {
                row.Status = "refresh_failed";
                row.LastError = "own_credentials";
            }
            else
            {
                row.AccessToken = token.AccessToken;
                row.ExpiresAt = MercadoPagoRules.ExpiresAt(now, token.ExpiresIn > 0 ? token.ExpiresIn : 21600);
                row.Status = "connected";
                row.LastError = null;
            }
            row.UpdatedAt = now;
            await _db.SaveChangesAsync(ct);
        }

        // ------------------------------------------------------------------ HTTP

        private sealed record TokenData(string AccessToken, string? RefreshToken, long ExpiresIn, long UserId, string? PublicKey, bool LiveMode, bool LiveModeKnown);

        private async Task<TokenData?> PostTokenAsync(Dictionary<string, object?> body, CancellationToken ct)
        {
            try
            {
                using var client = _http.CreateClient();
                client.Timeout = TimeSpan.FromSeconds(20);
                var json = JsonSerializer.Serialize(body);
                using var res = await client.PostAsync($"{MercadoPagoRules.ApiBase}/oauth/token", new StringContent(json, Encoding.UTF8, "application/json"), ct);
                var text = await res.Content.ReadAsStringAsync(ct);
                if (!res.IsSuccessStatusCode)
                {
                    // Sin el cuerpo completo: podría traer datos de la cuenta. Solo el código de error.
                    _logger.LogWarning("[MercadoPago] /oauth/token {Grant} respondió {Status}: {Error}", body["grant_type"], (int)res.StatusCode, ErrorCode(text));
                    return null;
                }
                using var doc = JsonDocument.Parse(text);
                var r = doc.RootElement;
                var access = r.TryGetProperty("access_token", out var a) ? a.GetString() : null;
                if (string.IsNullOrEmpty(access)) return null;
                return new TokenData(
                    access,
                    r.TryGetProperty("refresh_token", out var rt) ? rt.GetString() : null,
                    r.TryGetProperty("expires_in", out var e) && e.TryGetInt64(out var ei) ? ei : 0,
                    r.TryGetProperty("user_id", out var u) && u.TryGetInt64(out var ui) ? ui : 0,
                    r.TryGetProperty("public_key", out var pk) ? pk.GetString() : null,
                    r.TryGetProperty("live_mode", out var lm) && lm.ValueKind == JsonValueKind.True,
                    r.TryGetProperty("live_mode", out var lk) && (lk.ValueKind == JsonValueKind.True || lk.ValueKind == JsonValueKind.False));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[MercadoPago] Error al pedir el token ({Grant})", body["grant_type"]);
                return null;
            }
        }

        private async Task<(long Id, string? SiteId, string? Nickname)> GetAccountAsync(string accessToken, CancellationToken ct)
        {
            try
            {
                using var client = _http.CreateClient();
                client.Timeout = TimeSpan.FromSeconds(15);
                using var req = new HttpRequestMessage(HttpMethod.Get, $"{MercadoPagoRules.ApiBase}/users/me");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                using var res = await client.SendAsync(req, ct);
                if (!res.IsSuccessStatusCode) { _logger.LogWarning("[MercadoPago] /users/me respondió {Status}", (int)res.StatusCode); return (0, null, null); }
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
                var r = doc.RootElement;
                return (r.TryGetProperty("id", out var i) && i.TryGetInt64(out var iv) ? iv : 0,
                        r.TryGetProperty("site_id", out var s) ? s.GetString() : null,
                        r.TryGetProperty("nickname", out var n) ? n.GetString() : null);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[MercadoPago] Error al leer la cuenta");
                return (0, null, null);
            }
        }

        private static string ErrorCode(string text)
        {
            try
            {
                using var doc = JsonDocument.Parse(text);
                foreach (var k in new[] { "error", "message", "cause" })
                    if (doc.RootElement.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String)
                        return v.GetString()!.Length > 120 ? v.GetString()![..120] : v.GetString()!;
            }
            catch { }
            return "?";
        }
    }
}
