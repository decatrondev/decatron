using Decatron.Core.Helpers;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Core.Settings;
using Decatron.Data;
using Decatron.Services.Accounts;
using Decatron.Services.Platforms.Kick;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Decatron.Controllers
{
    /// <summary>
    /// Inicio de sesión con Kick. Cada canal de Kick es su propia fila en "users" (KickAccounts), con su propia configuración. El JWT se entrega
    /// con el /api/auth/exchange genérico de AuthController.
    /// </summary>
    [Route("api/auth/kick")]
    [ApiController]
    public class KickAuthController : ControllerBase
    {
        private const string KickAuthUrl = "https://id.kick.com/oauth/authorize";
        private const string KickApiUrl = "https://api.kick.com/public/v1/users";

        private readonly DecatronDbContext _db;
        private readonly KickSettings _kickSettings;
        private readonly JwtSettings _jwtSettings;
        private readonly TwitchSettings _twitchSettings;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly IMemoryCache _memoryCache;
        private readonly KickOAuthClient _kickOAuthClient;
        private readonly IKickEventSubService _kickEventSubService;
        private readonly AccountChannelResolver _accounts;
        private readonly KickAccounts _kickAccounts;
        private readonly Decatron.Services.Platforms.Kick.KickEventSubscriptionStatus _eventStatus;
        private readonly ILogger<KickAuthController> _logger;

        public KickAuthController(
            DecatronDbContext db,
            IOptions<KickSettings> kickSettings,
            IOptions<JwtSettings> jwtSettings,
            IOptions<TwitchSettings> twitchSettings,
            IHttpClientFactory httpClientFactory,
            IMemoryCache memoryCache,
            KickOAuthClient kickOAuthClient,
            IKickEventSubService kickEventSubService,
            AccountChannelResolver accounts,
            KickAccounts kickAccounts,
            Decatron.Services.Platforms.Kick.KickEventSubscriptionStatus eventStatus,
            ILogger<KickAuthController> logger)
        {
            _accounts = accounts;
            _kickAccounts = kickAccounts;
            _eventStatus = eventStatus;
            _db = db;
            _kickSettings = kickSettings.Value;
            _jwtSettings = jwtSettings.Value;
            _twitchSettings = twitchSettings.Value;
            _httpClientFactory = httpClientFactory;
            _memoryCache = memoryCache;
            _kickOAuthClient = kickOAuthClient;
            _kickEventSubService = kickEventSubService;
            _logger = logger;
        }

        [HttpGet("login")]
        public IActionResult Login([FromQuery] string? redirect = null)
        {
            if (string.IsNullOrEmpty(_kickSettings.ClientId))
                return BadRequest("Kick no esta configurado (falta ClientId)");

            return Redirect(BuildAuthorizeUrl(LoginReturn.Create($"https://{Request.Host.Value}", redirect)));
        }

        /// <summary>
        /// POST /api/auth/kick/link-start: empieza a conectar Kick a la cuenta con sesión iniciada. A quién pertenece el intento lo guarda el
        /// servidor junto al state (nunca una cookie, que cualquiera puede cambiar) y la unión se confirma en el panel (AccountConnectionsController).
        /// </summary>
        [Authorize]
        [HttpPost("link-start")]
        public IActionResult LinkStart()
        {
            if (!long.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var userId)) return Unauthorized();
            if (string.IsNullOrEmpty(_kickSettings.ClientId) || (TenantAmbient.Current ?? 1) != 1) return BadRequest(new { code = "not_available" });
            return Ok(new { url = BuildAuthorizeUrl(connectUserId: userId) });
        }

        private string BuildAuthorizeUrl(LoginReturn? loginReturn = null, long? connectUserId = null)
        {
            var codeVerifier = GenerateCodeVerifier();
            var codeChallenge = GenerateCodeChallenge(codeVerifier);
            var state = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            if (loginReturn is not null)
                _memoryCache.Set($"kick_auth_return:{state}", loginReturn, TimeSpan.FromMinutes(5));
            if (connectUserId != null)
                _memoryCache.Set($"kick_connect:{state}", connectUserId.Value, TimeSpan.FromMinutes(5));

            // Domain con punto inicial: el /login (o /link-start) se pide desde
            // decatron.net (o twitch.decatron.net), pero Kick redirige el callback
            // a kick.decatron.net. Sin el dominio compartido, la cookie no viaja.
            var cookieOptions = new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.None,
                Path = "/",
                Domain = ".decatron.net",
                Expires = DateTimeOffset.UtcNow.AddMinutes(5)
            };

            Response.Cookies.Append("kick_pkce_verifier", codeVerifier, cookieOptions);
            Response.Cookies.Append("kick_oauth_state", state, cookieOptions);

            return $"{KickAuthUrl}?" +
                   $"client_id={Uri.EscapeDataString(_kickSettings.ClientId)}" +
                   $"&redirect_uri={Uri.EscapeDataString(_kickSettings.RedirectUri)}" +
                   "&response_type=code" +
                   $"&scope={Uri.EscapeDataString(_kickSettings.Scopes)}" +
                   // Uri.EscapeDataString acá es obligatorio, no cosmético: state es
                   // base64 estándar y puede contener "+". Sin escapar, un "+" crudo
                   // en la URL se interpreta como espacio al volver — el state nunca
                   // vuelve a coincidir con la cookie. Encontrado el 6 ago 2026
                   // reproduciendo el invalid_state en producción.
                   $"&state={Uri.EscapeDataString(state)}" +
                   $"&code_challenge={codeChallenge}" +
                   "&code_challenge_method=S256";
        }

        [HttpGet("callback")]
        public async Task<IActionResult> Callback([FromQuery] string? code, [FromQuery] string? state, [FromQuery] string? error)
        {
            _memoryCache.TryGetValue($"kick_auth_return:{state}", out LoginReturn? loginReturn);
            var frontendUrl = loginReturn?.Origin ?? _twitchSettings.FrontendUrl;
            var returnQuery = loginReturn?.Query ?? "";
            // Quien está conectando una cuenta vuelve a Ajustes, no al inicio de sesión.
            long? connectUserId = !string.IsNullOrEmpty(state) && _memoryCache.TryGetValue($"kick_connect:{state}", out long started) ? started : null;
            IActionResult Fail(string loginError, string connectError) => Redirect(connectUserId != null
                ? ConnectFlow.ErrorUrl(frontendUrl, connectError) : $"{frontendUrl}/login?error={Uri.EscapeDataString(loginError)}&provider=kick{returnQuery}");
            if (!string.IsNullOrEmpty(error))
            {
                _logger.LogWarning("[Kick OAuth] Error de Kick: {Error}", error);
                return Fail(error, "cancelled");
            }

            if (string.IsNullOrEmpty(code))
                return Fail("no_code", "failed");

            if (!Request.Cookies.TryGetValue("kick_oauth_state", out var savedState) || state != savedState)
            {
                _logger.LogWarning("[Kick OAuth] State invalido o cookie ausente");
                return Fail("invalid_state", "expired");
            }

            if (!Request.Cookies.TryGetValue("kick_pkce_verifier", out var codeVerifier) || string.IsNullOrEmpty(codeVerifier))
            {
                _logger.LogWarning("[Kick OAuth] Falta el verifier de PKCE (cookie expirada?)");
                return Fail("session_expired", "expired");
            }

            // Delete necesita el mismo Domain/Path con el que se creo la cookie, si
            // no, el navegador no la reconoce como la misma y no la borra de verdad
            // — queda viva hasta que expira sola y contamina el intento siguiente.
            // Bug real encontrado el 6 ago 2026 con un Vincular Kick que quedaba
            // "pegado" en intentos de login posteriores.
            _memoryCache.Remove($"kick_auth_return:{state}");
            var deleteCookieOptions = new CookieOptions { Domain = ".decatron.net", Path = "/" };
            Response.Cookies.Delete("kick_pkce_verifier", deleteCookieOptions);
            Response.Cookies.Delete("kick_oauth_state", deleteCookieOptions);

            _memoryCache.Remove($"kick_connect:{state}");

            try
            {
                var client = _httpClientFactory.CreateClient();

                KickTokenResponse tokenData;
                try
                {
                    // Antes esta llamada estaba inline aca, duplicando a mano lo que ahora
                    // tambien necesita el refresh en background — un solo cliente para las
                    // dos rutas evita que diverjan con el tiempo.
                    tokenData = await _kickOAuthClient.ExchangeCodeAsync(code, codeVerifier);
                }
                catch (KickTokenException ex)
                {
                    _logger.LogError(ex, "[Kick OAuth] Intercambio de token fallo");
                    return Fail("token_exchange_failed", "failed");
                }

                var userRequest = new HttpRequestMessage(HttpMethod.Get, KickApiUrl);
                userRequest.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", tokenData?.AccessToken);
                var userResponse = await client.SendAsync(userRequest);
                var userContent = await userResponse.Content.ReadAsStringAsync();

                if (!userResponse.IsSuccessStatusCode)
                {
                    _logger.LogError("[Kick OAuth] No se pudo obtener el perfil: {Content}", userContent);
                    return Fail("user_info_failed", "failed");
                }

                var kickUser = JsonSerializer.Deserialize<KickUserResponse>(userContent)?.Data?.FirstOrDefault();
                if (kickUser == null || kickUser.UserId == 0)
                    return Fail("invalid_user_data", "failed");

                var kickId = kickUser.UserId.ToString();
                var identity = new ExternalIdentity("kick", kickId, kickUser.Name ?? $"kick_{kickId}", kickUser.ProfilePicture, kickUser.Email,
                    tokenData.AccessToken ?? "", tokenData.RefreshToken, tokenData.ExpiresIn);
                if (connectUserId != null)
                {
                    // No se crea ni se une nada aquí: lo confirma desde el panel quien lo empezó.
                    return Redirect(ConnectFlow.ReadyUrl(frontendUrl, ConnectFlow.Save(_memoryCache, connectUserId.Value, identity)));
                }

                var user = await _kickAccounts.SignInAsync(identity);

                var jwt = SessionTokens.Create(user, _jwtSettings);
                var exchangeCode = Guid.NewGuid().ToString("N");
                _memoryCache.Set($"auth_exchange:{exchangeCode}", jwt, TimeSpan.FromSeconds(60));

                return Redirect($"{frontendUrl}/login?code={exchangeCode}&provider=kick{returnQuery}");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[Kick OAuth] Excepcion en el callback");
                return Fail("server_exception", "failed");
            }
        }

        /// <summary>
        /// Suscribe al canal a channel.reward.redemption.updated — paso de
        /// verificacion antes de construir Sound Alerts para Kick (plan seccion
        /// 8, item 3). Devuelve la respuesta cruda de Kick para poder confirmar
        /// desde el propio endpoint si la suscripcion prendio.
        /// </summary>
        [Authorize]
        [HttpPost("subscribe-rewards")]
        public async Task<IActionResult> SubscribeRewards()
        {
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (!long.TryParse(userIdClaim, out var userId))
                return Unauthorized();

            var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId);
            if (user?.KickId == null || string.IsNullOrEmpty(user.KickAccessToken))
                return BadRequest(new { error = "La sesion actual no es un canal de Kick con token valido. Cambia a tu canal de Kick desde 'Tus Canales' primero." });

            var result = await _kickEventSubService.SubscribeAsync(user.KickId, user.KickAccessToken, "channel.reward.redemption.updated");
            return Ok(new { result.Success, result.StatusCode, result.Body });
        }

        /// <summary>
        /// Estado de los eventos de Kick (follows, subs, regalos, Kicks, directo) del canal de Kick de la cuenta.
        /// "ok" y "unknown" no muestran nada en la interfaz; "problem" muestra el aviso con «Reintentar».
        /// </summary>
        [Authorize]
        [HttpGet("events-status")]
        public async Task<IActionResult> EventsStatus()
        {
            var kickId = await OwnKickIdAsync();
            if (kickId == null) return Ok(new { linked = false, state = "unknown", missing = 0 });
            return Ok(StatusBody(kickId));
        }

        /// <summary>Pide a Kick que complete las suscripciones que falten (máximo una vez cada 30 s por canal).</summary>
        [Authorize]
        [HttpPost("events-retry")]
        public async Task<IActionResult> EventsRetry()
        {
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (!long.TryParse(userIdClaim, out var sessionUserId)) return Unauthorized();

            var account = await _accounts.ResolveByUserIdAsync(sessionUserId);
            var member = account?.Members.FirstOrDefault(m => !string.IsNullOrEmpty(m.KickId));
            if (member == null) return Ok(new { linked = false, state = "unknown", missing = 0 });

            var throttleKey = "kick-events-retry:" + member.KickId;
            if (_memoryCache.TryGetValue(throttleKey, out _))
                return StatusCode(429, new { error = "wait" });
            _memoryCache.Set(throttleKey, true, TimeSpan.FromSeconds(30));

            var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == member.UserId);
            if (user?.KickId == null)
                return Ok(new { linked = false, state = "unknown", missing = 0 });

            var wanted = Decatron.Services.Platforms.Kick.KickEventSubscriptionService.WantedEvents;
            var token = await Decatron.Services.Platforms.Kick.KickChannelTokens.GetValidAsync(HttpContext.RequestServices, user, _logger);
            if (string.IsNullOrEmpty(token))
            {
                _eventStatus.Set(user.KickId, new Decatron.Services.Platforms.Kick.KickEventSubscriptionState(DateTime.UtcNow, false, wanted, "sin token valido"));
                return Ok(StatusBody(user.KickId));
            }

            var result = await _kickEventSubService.EnsureSubscriptionsAsync(user.KickId, token, wanted);
            _eventStatus.Set(user.KickId, new Decatron.Services.Platforms.Kick.KickEventSubscriptionState(DateTime.UtcNow, result.Success, result.Missing, result.Error));
            return Ok(StatusBody(user.KickId));
        }

        private async Task<string?> OwnKickIdAsync()
        {
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (!long.TryParse(userIdClaim, out var sessionUserId)) return null;
            var account = await _accounts.ResolveByUserIdAsync(sessionUserId);
            return account?.Members.FirstOrDefault(m => !string.IsNullOrEmpty(m.KickId))?.KickId;
        }

        private object StatusBody(string kickId)
        {
            var st = _eventStatus.Get(kickId);
            var state = st == null ? "unknown" : st.Ok ? "ok" : "problem";
            return new { linked = true, state, missing = st?.Missing.Count ?? 0 };
        }

        private static string GenerateCodeVerifier()
        {
            const string chars = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._~";
            var bytes = RandomNumberGenerator.GetBytes(128);
            var result = new StringBuilder(128);
            foreach (var b in bytes)
                result.Append(chars[b % chars.Length]);
            return result.ToString();
        }

        private static string GenerateCodeChallenge(string codeVerifier)
        {
            var challengeBytes = SHA256.HashData(Encoding.UTF8.GetBytes(codeVerifier));
            return Convert.ToBase64String(challengeBytes)
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');
        }
    }

    public class KickUserResponse
    {
        [System.Text.Json.Serialization.JsonPropertyName("data")]
        public List<KickUserData>? Data { get; set; }
    }

    public class KickUserData
    {
        [System.Text.Json.Serialization.JsonPropertyName("user_id")]
        public int UserId { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("name")]
        public string? Name { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("email")]
        public string? Email { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("profile_picture")]
        public string? ProfilePicture { get; set; }
    }
}
