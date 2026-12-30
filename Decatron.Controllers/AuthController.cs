using Decatron.Core.Helpers;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Core.Settings;
using Decatron.Data;
using Decatron.Services;
using Decatron.Services.Accounts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;

namespace Decatron.Controllers
{
    [Route("api/auth")]
    [ApiController]
    public class AuthController : ControllerBase
    {
        private readonly IAuthService _authService;
        private readonly TwitchChannelStarter _channelStarter;
        private readonly ILogger<AuthController> _logger;
        private readonly JwtSettings _jwtSettings;
        private readonly TwitchSettings _twitchSettings;
        private readonly Microsoft.Extensions.Configuration.IConfiguration _configuration;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly IMemoryCache _memoryCache;
        private readonly DecatronDbContext _dbContext;
        private readonly ITenantCredentialStore _tenantStore;
        private readonly Decatron.Services.Tenancy.TenantMembership _membership;
        private readonly Decatron.Core.Interfaces.ICredentialProvider _credProvider;
        private readonly Decatron.Services.Tenancy.TenantEventSubHub _eventSubHub;

        public AuthController(
            IAuthService authService,
            TwitchChannelStarter channelStarter,
            ILogger<AuthController> logger,
            IOptions<JwtSettings> jwtSettings,
            IOptions<TwitchSettings> twitchSettings,
            Microsoft.Extensions.Configuration.IConfiguration configuration,
            IHttpClientFactory httpClientFactory,
            IMemoryCache memoryCache,
            DecatronDbContext dbContext,
            ITenantCredentialStore tenantStore,
            Decatron.Services.Tenancy.TenantEventSubHub eventSubHub,
            Decatron.Services.Tenancy.TenantMembership membership,
            Decatron.Core.Interfaces.ICredentialProvider credProvider)
        {
            _credProvider = credProvider;
            _membership = membership;
            _eventSubHub = eventSubHub;
            _tenantStore = tenantStore;
            _authService = authService;
            _channelStarter = channelStarter;
            _logger = logger;
            _jwtSettings = jwtSettings.Value;
            _twitchSettings = twitchSettings.Value;
            _configuration = configuration;
            _httpClientFactory = httpClientFactory;
            _memoryCache = memoryCache;
            _dbContext = dbContext;
        }

        /// <summary>
        /// Adonde vuelve el navegador tras el login. Para un tenant es SU subdominio (el callback llega ahi, asi la sesion queda guardada en ese Host);
        /// para el #1, el sitio de siempre (FrontendUrl).
        /// </summary>
        private string Front => (Decatron.Core.Interfaces.TenantAmbient.Current ?? 1) != 1 && Request.Host.HasValue
            ? $"https://{Request.Host.Value}" : _twitchSettings.FrontendUrl;

        [HttpGet("login")]
        public async Task<IActionResult> Login([FromQuery] string? redirect = null, [FromQuery] string? mod = null, [FromQuery] string? tenant = null, [FromQuery] string? bot = null, [FromQuery] string? k = null)
        {
            try
            {
                // Plataforma (Fase 4, paso 5): ?tenant=<slug> inicia sesion con la app de Twitch de ese tenant. Slug desconocido = error, nunca cae al #1.
                long? tenantId = null;
                // En slug.decatron.top el tenant sale del Host (no hace falta ?tenant=): el login es siempre con la app de ESE tenant.
                var hostCtx = HttpContext.RequestServices.GetService<Decatron.Core.Interfaces.ITenantContext>();
                if (string.IsNullOrWhiteSpace(tenant) && hostCtx is { Source: Decatron.Core.Interfaces.TenantSource.Host, IsResolved: true } && hostCtx.TenantId != 1)
                    tenantId = hostCtx.TenantId;
                if (!string.IsNullOrWhiteSpace(tenant))
                {
                    tenantId = await _tenantStore.FindActiveTenantIdAsync(tenant.Trim().ToLowerInvariant());
                    if (tenantId is null) return Redirect($"{Front}/login?error={Uri.EscapeDataString("Unknown tenant")}");
                }
                // bot=1: autorizar la CUENTA DE BOT del tenant. Solo con el enlace firmado que genera el dueño (k): sin el, cualquiera podria fijar el bot.
                var isBot = bot is "1" or "true";
                if (isBot)
                {
                    var (okLink, linkWhat, linkTenant) = AuthService.ValidateOAuthStateWithTenant(k ?? "", _jwtSettings.SecretKey, maxAgeMinutes: 30);
                    if (tenantId is null || !okLink || linkWhat != "botlink" || linkTenant != tenantId)
                        return Redirect($"{Front}/login?error={Uri.EscapeDataString("Invalid or expired link")}");
                }
                // mod=1: además de los permisos de siempre, los de moderar el chat (Multi-view).
                var loginReturn = !isBot && (tenantId ?? 1) == 1
                    ? LoginReturn.Create($"https://{Request.Host.Value}", redirect) : null;
                var loginUrl = _authService.GetLoginUrl(loginReturn?.Encode() ?? redirect, withModeration: mod is "1" or "true", tenantId: tenantId, bot: isBot);
                _logger.LogInformation("Redirecting to Twitch login (redirect: {Redirect})", redirect ?? "none");
                return Redirect(loginUrl);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error during login");
                return Redirect($"{Front}/login?error={Uri.EscapeDataString("Error initiating login")}");
            }
        }

        private const string ConnectPrefix = "connect:";

        /// <summary>
        /// POST /api/auth/link-twitch-start: empieza a conectar Twitch a la cuenta con sesión iniciada. La unión se confirma en el panel (AccountConnectionsController).
        /// </summary>
        [Authorize]
        [HttpPost("link-twitch-start")]
        public IActionResult LinkTwitchStart()
        {
            if (!long.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var userId)) return Unauthorized();
            if ((TenantAmbient.Current ?? 1) != 1) return BadRequest(new { code = "not_available" });
            return Ok(new { url = _authService.GetLoginUrl(ConnectPrefix + ConnectFlow.Start(_memoryCache, userId)) });
        }

        [HttpGet("callback")]
        public async Task<IActionResult> Callback(
            [FromQuery] string? code = null,
            [FromQuery] string? error = null,
            [FromQuery] string? state = null)
        {
            LoginReturn? loginReturn = null;
            var connecting = false;
            long? connectUserId = null;
            if (!string.IsNullOrEmpty(state))
            {
                var (validReturn, signedReturn, signedTenant) = AuthService.ValidateOAuthStateWithTenant(state, _jwtSettings.SecretKey);
                if (validReturn && (signedTenant ?? 1) == 1) loginReturn = LoginReturn.Decode(signedReturn);
                if (validReturn && signedReturn?.StartsWith(ConnectPrefix) == true)
                {
                    connecting = true;
                    connectUserId = ConnectFlow.TakeStart(_memoryCache, signedReturn[ConnectPrefix.Length..]);
                }
            }
            if (connecting && connectUserId == null) return Redirect(ConnectFlow.ErrorUrl(Front, "expired"));
            if (connecting && !string.IsNullOrEmpty(error)) return Redirect(ConnectFlow.ErrorUrl(Front, "cancelled"));
            var returnQuery = loginReturn?.Query ?? "";
            try
            {
                _logger.LogInformation("Auth callback received - Error: {Error}", error);

                // Plataforma (Fase 4, paso 5): el tenant firmado en el state fija el contexto de todo el callback (intercambio de codigo con la
                // app de ese tenant incluido). Un state invalido o sin tenant sigue el camino de siempre (#1).
                IDisposable? tenantScope = null;
                if (!string.IsNullOrEmpty(state))
                {
                    var (okState, _, stateTenant) = AuthService.ValidateOAuthStateWithTenant(state, _jwtSettings.SecretKey);
                    if (okState && stateTenant is long stn) tenantScope = TenantAmbient.Push(stn);
                }
                using var _tenantScope = tenantScope;

                if (!string.IsNullOrEmpty(error))
                {
                    _logger.LogWarning($"Authentication error: {error}");
                    return Redirect($"{loginReturn?.Origin ?? Front}/login?error={Uri.EscapeDataString(error)}{returnQuery}");
                }

                if (string.IsNullOrEmpty(code))
                {
                    _logger.LogWarning("Authorization code not received");
                    return Redirect($"{loginReturn?.Origin ?? Front}/login?error=Authorization+code+not+received{returnQuery}");
                }

                // Exchange code for token
                _logger.LogInformation("Exchanging code for token...");
                var tokenResponse = await _authService.ExchangeCodeForTokenAsync(code);

                // Get user info
                _logger.LogInformation("Fetching user information...");
                var twitchUser = await _authService.GetUserInfoAsync(tokenResponse.AccessToken);

                // Autorizacion de la cuenta de bot de un tenant: se guarda en su almacen y NO se crea sesion ni usuario.
                if (!string.IsNullOrEmpty(state))
                {
                    var (okBot, _, botTenant, isBotState) = AuthService.ValidateOAuthStateFull(state, _jwtSettings.SecretKey);
                    if (okBot && isBotState && botTenant is long botTenantId)
                    {
                        if (tokenResponse.Scope is null || !tokenResponse.Scope.Contains("user:bot"))
                            return Content("<!doctype html><meta charset=utf-8><body style='font-family:system-ui;padding:2rem'>Falta el permiso user:bot. Vuelve a abrir el enlace y acepta todos los permisos.<br>The user:bot permission is missing. Open the link again and accept every permission.", "text/html; charset=utf-8");
                        await _tenantStore.SaveTwitchBotAsync(botTenantId, new TwitchBotInput(
                            twitchUser.Login, twitchUser.Id, tokenResponse.AccessToken, tokenResponse.RefreshToken,
                            DateTimeOffset.UtcNow.AddSeconds(tokenResponse.ExpiresIn)), "bot-oauth");
                        _logger.LogInformation("Plataforma: cuenta de bot {Bot} autorizada para el tenant {Tenant}", twitchUser.Login, botTenantId);
                        _credProvider.Invalidate(botTenantId);
                        _ = Task.Run(() => _eventSubHub.StartAsync(botTenantId)); // con app y bot listos se abre su conduit
                        return Content("<!doctype html><meta charset=utf-8><meta name=viewport content='width=device-width,initial-scale=1'><title>OK</title>"
                            + "<body style='font-family:system-ui;background:#0f1115;color:#e8eaf0;display:grid;place-items:center;min-height:100vh;margin:0'>"
                            + $"<p style='text-align:center;padding:1rem'>✓ {System.Net.WebUtility.HtmlEncode(twitchUser.DisplayName ?? twitchUser.Login)}<br>Bot autorizado. Ya puedes cerrar esta ventana.<br>Bot authorized. You can close this window.</p>", "text/html; charset=utf-8");
                    }
                }

                // Normal login flow
                // Una cuenta pertenece a un solo tenant (users guarda un unico juego de tokens): entrar por otro sobrescribiria los de su app.
                // Fase A2: con Platform:IdentityPerTenant la persona tiene una fila de users por tenant (tokens propios), asi que la regla ya no aplica.
                if (!_configuration.GetValue<bool>("Platform:IdentityPerTenant")
                    && await _membership.BelongsElsewhereAsync(twitchUser.Id, TenantAmbient.Current ?? 1))
                {
                    _logger.LogWarning("Login rechazado: {Login} pertenece a otro tenant (entro por el {Tenant})", twitchUser.Login, TenantAmbient.Current ?? 1);
                    if (connecting) return Redirect(ConnectFlow.ErrorUrl(Front, "account_other_tenant"));
                    return Redirect($"{loginReturn?.Origin ?? Front}/login?error={Uri.EscapeDataString("account_other_tenant")}{returnQuery}");
                }
                var channelQuota = await _membership.ChannelQuotaAsync(twitchUser.Id, TenantAmbient.Current ?? 1);
                if (!channelQuota.IsAllowed)
                {
                    _logger.LogWarning("Login rechazado: {Login} no cabe en el plan del tenant {Tenant} ({Used}/{Limit} canales, {Reason})", twitchUser.Login, TenantAmbient.Current ?? 1, channelQuota.Used, channelQuota.Limit, channelQuota.Reason);
                    if (connecting) return Redirect(ConnectFlow.ErrorUrl(Front, "channel_quota_reached"));
                    return Redirect($"{loginReturn?.Origin ?? Front}/login?error={Uri.EscapeDataString("channel_quota_reached")}{returnQuery}");
                }
                if (connecting)
                {
                    // No se crea ni se une nada aquí: lo confirma desde el panel quien lo empezó (AccountConnectionsController).
                    var ready = ConnectFlow.Save(_memoryCache, connectUserId!.Value, new ExternalIdentity("twitch", twitchUser.Id, twitchUser.Login,
                        twitchUser.ProfileImageUrl, twitchUser.Email, tokenResponse.AccessToken, tokenResponse.RefreshToken, tokenResponse.ExpiresIn, twitchUser, tokenResponse));
                    return Redirect(ConnectFlow.ReadyUrl(Front, ready));
                }
                var acceptLanguage = Request.Headers["Accept-Language"].ToString();
                _logger.LogInformation("Authenticating user: {Login}", twitchUser.Login);
                var user = await _authService.AuthenticateUserAsync(twitchUser, tokenResponse, acceptLanguage);

                // Generate JWT
                var jwt = SessionTokens.Create(user, _jwtSettings);

                _channelStarter.Start(user);

                // Validate HMAC-signed state and extract redirect
                string redirectPath = "/dashboard";
                if (!string.IsNullOrEmpty(state))
                {
                    var (isValid, redirect) = AuthService.ValidateOAuthState(state, _jwtSettings.SecretKey);
                    if (!isValid)
                    {
                        _logger.LogWarning("Invalid or expired OAuth state parameter");
                        return Redirect($"{loginReturn?.Origin ?? Front}/login?error={Uri.EscapeDataString("Invalid or expired login session. Please try again.")}{returnQuery}");
                    }
                    if (!string.IsNullOrEmpty(redirect))
                    {
                        redirectPath = loginReturn?.Path ?? LoginReturn.LocalPath(redirect) ?? "/dashboard";
                        _logger.LogInformation("Custom redirect detected: {RedirectPath}", redirectPath);
                    }
                }

                _logger.LogInformation("User {Login} authenticated successfully", user.Login);

                // Store JWT behind a short-lived exchange code to avoid leaking it in the URL
                var exchangeCode = Guid.NewGuid().ToString("N");
                _memoryCache.Set($"auth_exchange:{exchangeCode}", jwt, TimeSpan.FromSeconds(60));

                // Always redirect to /login for code exchange, with redirect param to navigate after
                var redirectParam = redirectPath != "/dashboard" ? $"&redirect={Uri.EscapeDataString(redirectPath)}" : "";
                _logger.LogInformation("Redirecting to login with exchange code, then to {RedirectPath}", redirectPath);
                return Redirect($"{loginReturn?.Origin ?? Front}/login?code={exchangeCode}{redirectParam}");
            }
            catch (Exception ex)
            {
                var fullError = ex.InnerException?.Message ?? ex.Message;
                _logger.LogError(ex, "Error during authentication callback: {Error}", fullError);
                if (connecting) return Redirect(ConnectFlow.ErrorUrl(Front, "failed"));
                return Redirect($"{loginReturn?.Origin ?? Front}/login?error={Uri.EscapeDataString(fullError)}{returnQuery}");
            }
        }

        /// <summary>
        /// Exchanges a short-lived code for the actual JWT token.
        /// This prevents the JWT from being exposed in URLs, browser history, and Referer headers.
        /// </summary>
        [AllowAnonymous]
        [HttpPost("exchange")]
        public IActionResult Exchange([FromBody] ExchangeCodeRequest request)
        {
            if (string.IsNullOrEmpty(request?.Code))
            {
                return BadRequest(new { error = "Code is required" });
            }

            var cacheKey = $"auth_exchange:{request.Code}";
            if (_memoryCache.TryGetValue(cacheKey, out string? jwt) && jwt != null)
            {
                // Remove the code so it cannot be reused
                _memoryCache.Remove(cacheKey);
                return Ok(new { token = jwt });
            }

            return Unauthorized(new { error = "Invalid or expired code" });
        }

        public class ExchangeCodeRequest
        {
            public string? Code { get; set; }
        }

        [Authorize]
        [HttpGet("validate-scopes/{twitchId}")]
        public async Task<IActionResult> ValidateScopes(string twitchId)
        {
            try
            {
                var user = await _dbContext.Users
                    .Where(u => u.TwitchId == twitchId && u.IsActive)
                    .Select(u => new { u.AccessToken, u.Login })
                    .FirstOrDefaultAsync();

                if (user == null)
                {
                    return NotFound(new { error = "Usuario no encontrado" });
                }

                // Validar el token con Twitch para obtener los scopes
                var httpClient = _httpClientFactory.CreateClient();
                httpClient.DefaultRequestHeaders.Add("Authorization", $"OAuth {user.AccessToken}");

                var response = await Core.Helpers.TwitchAuthHelper.GetWithFallbackAsync(httpClient, "/oauth2/validate", _logger);
                var responseBody = await response.Content.ReadAsStringAsync();

                if (response.IsSuccessStatusCode)
                {
                    _logger.LogInformation($"Token de {user.Login} validado - Scopes: {responseBody}");
                    return Ok(new { user = user.Login, validation = System.Text.Json.JsonSerializer.Deserialize<object>(responseBody) });
                }
                else
                {
                    _logger.LogError($"Error validando token de {user.Login}: {responseBody}");
                    return BadRequest(new { error = "Error validando token", details = responseBody });
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error validando scopes");
                return StatusCode(500, new { error = ex.Message });
            }
        }

        private long GetChannelOwnerId()
        {
            // PRIORIDAD 1: Obtener canal activo desde la sesion (despues de switch)
            var sessionChannelId = HttpContext.Session.GetString("ActiveChannelId");
            if (!string.IsNullOrEmpty(sessionChannelId) && long.TryParse(sessionChannelId, out var sessionId))
            {
                return sessionId;
            }

            // PRIORIDAD 2: Usar el claim del JWT si existe
            var channelOwnerIdClaim = User.FindFirst("ChannelOwnerId")?.Value;
            if (long.TryParse(channelOwnerIdClaim, out var channelOwnerId))
            {
                return channelOwnerId;
            }

            // PRIORIDAD 3: Por defecto, usar el propio canal del usuario
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            return long.TryParse(userIdClaim, out var userId) ? userId : 0;
        }

        /// <summary>
        /// Lista los canales vinculados a la misma cuenta que el usuario actual —
        /// cada fila de "users" (Twitch o Kick) que comparte account_id. El JWT
        /// solo describe la sesion actual, no el resto de canales vinculados.
        /// Ver .dev/plans/UNIFICACION_MULTIPLATAFORMA_PLAN.md seccion 8.6.
        /// </summary>
        [Authorize]
        [HttpGet("account-channels")]
        public async Task<IActionResult> AccountChannels()
        {
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (!long.TryParse(userIdClaim, out var userId))
                return Unauthorized();

            var currentUser = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == userId);
            if (currentUser?.AccountId == null)
                return Ok(new { channels = Array.Empty<object>() });

            var channels = await _dbContext.Users
                .Where(u => u.AccountId == currentUser.AccountId && (u.TwitchId != null || u.KickId != null || u.Id == userId))
                .Select(u => new
                {
                    id = u.Id,
                    isCurrent = u.Id == userId,
                    hasTwitch = u.TwitchId != null,
                    twitchLogin = u.TwitchId != null ? u.Login : null,
                    hasKick = u.KickId != null,
                    kickUsername = u.KickUsername
                })
                .ToListAsync();

            return Ok(new { channels });
        }

        /// <summary>
        /// Cambia de canal propio DE VERDAD — no una nota invisible en la sesion
        /// (asi funcionaba antes, via /api/channel/switch, y resultaba en que el
        /// header/sidebar/dashboard seguian mostrando el canal viejo). Esto genera
        /// un JWT nuevo, como si te loguearas de cero con el otro canal, y el
        /// frontend lo reemplaza — todo lo que lee el token cambia junto.
        ///
        /// Solo para canales propios vinculados por cuenta (Twitch <-> Kick) — el
        /// selector de permisos delegados del header sigue con su propio mecanismo,
        /// sin tocar. Ver .dev/plans/UNIFICACION_MULTIPLATAFORMA_PLAN.md seccion 8.14.
        /// </summary>
        [Authorize]
        [HttpPost("switch-channel")]
        public async Task<IActionResult> SwitchChannel([FromBody] SwitchChannelRequest request)
        {
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (!long.TryParse(userIdClaim, out var userId))
                return Unauthorized();

            var currentUser = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == userId);
            if (currentUser?.AccountId == null)
                return BadRequest(new { error = "Cuenta no encontrada" });

            var targetUser = await _dbContext.Users
                .FirstOrDefaultAsync(u => u.Id == request.ChannelId && u.AccountId == currentUser.AccountId && u.IsActive);

            if (targetUser == null)
                return StatusCode(403, new { error = "Ese canal no pertenece a tu cuenta" });

            var jwt = SessionTokens.Create(targetUser, _jwtSettings);
            return Ok(new { token = jwt });
        }

        public class SwitchChannelRequest
        {
            public long ChannelId { get; set; }
        }

        [Authorize]
        [HttpGet("account-tier")]
        public async Task<IActionResult> GetAccountTier()
        {
            try
            {
                var targetUserId = GetChannelOwnerId();
                if (targetUserId == 0)
                    return Unauthorized();

                // Antes: consulta SQL directa contra este solo user_id, ignoraba
                // canales vinculados. TierResolver ya resuelve "mejor tier entre
                // todos los canales de la cuenta" — se delega ahi en vez de repetir
                // la logica. Ver .dev/plans/UNIFICACION_MULTIPLATAFORMA_PLAN.md
                // seccion 8.11.
                var details = await Core.Helpers.TierResolver.GetEffectiveTierDetailsAsync(_dbContext, targetUserId);

                return Ok(new
                {
                    tier = details.Tier,
                    tierStartedAt = details.TierStartedAt?.UtcDateTime,
                    tierExpiresAt = details.TierExpiresAt?.UtcDateTime,
                    source = details.Source
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error obteniendo tier de cuenta");
                return StatusCode(500, new { error = ex.Message });
            }
        }
    }
}