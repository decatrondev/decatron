using Decatron.Core.Helpers;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Core.Settings;
using Decatron.Data;
using Decatron.Discord.Models;
using Decatron.Services.Accounts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Security.Claims;
using System.Text.Json;

namespace Decatron.Discord;

[Route("api/auth/discord")]
[ApiController]
public class DiscordAuthController : ControllerBase
{
    private readonly DiscordSettings _discordSettings;
    private readonly JwtSettings _jwtSettings;
    private readonly DecatronDbContext _db;
    private readonly ILogger<DiscordAuthController> _logger;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IMemoryCache _memoryCache;

    private const string DiscordApiBase = "https://discord.com/api/v10";
    private const string DiscordOAuthScopes = "identify email guilds";

    public DiscordAuthController(
        IOptions<DiscordSettings> discordSettings,
        IOptions<JwtSettings> jwtSettings,
        DecatronDbContext db,
        ILogger<DiscordAuthController> logger,
        IHttpClientFactory httpClientFactory,
        IMemoryCache memoryCache)
    {
        _discordSettings = discordSettings.Value;
        _jwtSettings = jwtSettings.Value;
        _db = db;
        _logger = logger;
        _httpClientFactory = httpClientFactory;
        _memoryCache = memoryCache;
    }

    /// <summary>
    /// GET /api/auth/discord/login — Redirects to Discord OAuth (for new login)
    /// </summary>
    [HttpGet("login")]
    public IActionResult Login([FromQuery] string? redirect = null)
    {
        var state = Guid.NewGuid().ToString("N");
        _memoryCache.Set($"discord_auth_state:{state}", "login", TimeSpan.FromMinutes(10));
        var loginReturn = Decatron.Core.Helpers.LoginReturn.Create($"https://{Request.Host.Value}", redirect);
        if (loginReturn is not null)
            _memoryCache.Set($"discord_auth_return:{state}", loginReturn, TimeSpan.FromMinutes(10));

        _logger.LogInformation("Redirecting to Discord login OAuth");
        return Redirect(AuthorizeUrl(state));
    }

    private string AuthorizeUrl(string state) => "https://discord.com/api/oauth2/authorize" +
        $"?client_id={_discordSettings.AppId}" +
        $"&redirect_uri={Uri.EscapeDataString(_discordSettings.LoginRedirectUri)}" +
        "&response_type=code" +
        $"&scope={Uri.EscapeDataString(DiscordOAuthScopes)}" +
        $"&state={state}" +
        "&prompt=consent";

    /// <summary>
    /// POST /api/auth/discord/link-start: empieza a conectar Discord a la cuenta con sesión iniciada. La unión se confirma en el panel (AccountConnectionsController).
    /// </summary>
    [Authorize]
    [HttpPost("link-start")]
    public IActionResult LinkStart()
    {
        if (!long.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var userId)) return Unauthorized();
        if ((TenantAmbient.Current ?? 1) != 1) return BadRequest(new { code = "not_available" });
        var state = Guid.NewGuid().ToString("N");
        _memoryCache.Set($"discord_auth_state:{state}", $"link:{userId}", TimeSpan.FromMinutes(10));
        return Ok(new { url = AuthorizeUrl(state) });
    }

    /// <summary>
    /// GET /api/auth/discord/callback — Discord OAuth callback
    /// </summary>
    [HttpGet("callback")]
    public async Task<IActionResult> Callback(
        [FromQuery] string? code = null,
        [FromQuery] string? error = null,
        [FromQuery] string? state = null)
    {
        _memoryCache.TryGetValue($"discord_auth_return:{state}", out Decatron.Core.Helpers.LoginReturn? loginReturn);
        var frontendUrl = loginReturn?.Origin ?? _discordSettings.FrontendUrl;
        var returnQuery = loginReturn?.Query ?? "";
        // Quien está conectando una cuenta vuelve a Ajustes, no al inicio de sesión.
        long? connectUserId = !string.IsNullOrEmpty(state) && _memoryCache.TryGetValue($"discord_auth_state:{state}", out string? started) && started!.StartsWith("link:")
            ? long.Parse(started["link:".Length..]) : null;
        IActionResult Fail(string loginError, string connectError) => Redirect(connectUserId != null
            ? ConnectFlow.ErrorUrl(frontendUrl, connectError) : $"{frontendUrl}/login?error={loginError}{returnQuery}");

        try
        {
            if (!string.IsNullOrEmpty(error))
            {
                _logger.LogWarning("Discord auth error: {Error}", error);
                return Fail(Uri.EscapeDataString(error), "cancelled");
            }

            if (string.IsNullOrEmpty(code))
            {
                return Fail("Authorization+code+not+received", "failed");
            }

            // Validate state and determine mode (login vs link)
            var stateKey = $"discord_auth_state:{state}";
            if (string.IsNullOrEmpty(state) || !_memoryCache.TryGetValue(stateKey, out string? stateValue) || stateValue == null)
            {
                _logger.LogWarning("Invalid or expired Discord OAuth state");
                return Redirect($"{frontendUrl}/login?error=Invalid+or+expired+login+session{returnQuery}");
            }
            _memoryCache.Remove(stateKey);
            _memoryCache.Remove($"discord_auth_return:{state}");

            // Exchange code for token
            var client = _httpClientFactory.CreateClient();
            var tokenResponse = await client.PostAsync($"{DiscordApiBase}/oauth2/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = _discordSettings.AppId,
                ["client_secret"] = _discordSettings.ClientSecret,
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["redirect_uri"] = _discordSettings.LoginRedirectUri
            }));

            if (!tokenResponse.IsSuccessStatusCode)
            {
                var errorBody = await tokenResponse.Content.ReadAsStringAsync();
                _logger.LogError("Discord token exchange failed: {Status} {Body}", tokenResponse.StatusCode, errorBody);
                return Fail("Discord+authentication+failed", "failed");
            }

            var tokenJson = await tokenResponse.Content.ReadAsStringAsync();
            var tokenData = JsonSerializer.Deserialize<JsonElement>(tokenJson);
            var accessToken = tokenData.GetProperty("access_token").GetString()!;
            var refreshToken = tokenData.TryGetProperty("refresh_token", out var rt) ? rt.GetString() : null;
            var expiresIn = tokenData.TryGetProperty("expires_in", out var ei) ? ei.GetInt32() : 604800;

            // Get Discord user info
            client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);

            var userResponse = await client.GetAsync($"{DiscordApiBase}/users/@me");
            if (!userResponse.IsSuccessStatusCode)
            {
                _logger.LogError("Failed to fetch Discord user info");
                return Fail("Failed+to+fetch+Discord+user+info", "failed");
            }

            var userJson = await userResponse.Content.ReadAsStringAsync();
            var discordUser = JsonSerializer.Deserialize<JsonElement>(userJson);

            var discordId = discordUser.GetProperty("id").GetString()!;
            var username = discordUser.GetProperty("username").GetString()!;
            var globalName = discordUser.TryGetProperty("global_name", out var gn) && gn.ValueKind != JsonValueKind.Null ? gn.GetString() : username;
            var avatar = discordUser.TryGetProperty("avatar", out var av) && av.ValueKind != JsonValueKind.Null ? av.GetString() : null;
            var email = discordUser.TryGetProperty("email", out var em) && em.ValueKind != JsonValueKind.Null ? em.GetString() : null;

            var avatarUrl = avatar != null
                ? $"https://cdn.discordapp.com/avatars/{discordId}/{avatar}.png?size=256"
                : $"https://cdn.discordapp.com/embed/avatars/{(long.Parse(discordId) >> 22) % 6}.png";

            _logger.LogInformation("Discord user authenticated: {Username} ({DiscordId}), mode: {Mode}", username, discordId, connectUserId != null ? "connect" : "login");

            if (connectUserId != null)
            {
                // No se une nada aquí: lo confirma desde el panel quien lo empezó.
                var ready = ConnectFlow.Save(_memoryCache, connectUserId.Value, new ExternalIdentity("discord", discordId, username, avatarUrl, email, accessToken, refreshToken, expiresIn));
                return Redirect(ConnectFlow.ReadyUrl(frontendUrl, ready));
            }

            User? user;
            // Entrar: buscar o crear la cuenta de Discord
            user = await _db.Users.FirstOrDefaultAsync(u => u.DiscordId == discordId);

            if (user == null)
            {
                var newAccount = new Account { CreatedAt = DateTime.UtcNow };
                _db.Accounts.Add(newAccount);
                await _db.SaveChangesAsync();

                user = new User
                {
                    AccountId = newAccount.Id,
                    // NULL, no "" — ver el mismo fix en KickAuthController.cs (6 ago 2026):
                    // "" es un valor real y choca con la primera fila que use "", NULL no.
                    TwitchId = null!,
                    Login = $"discord_{discordId}",
                    DisplayName = globalName ?? username,
                    Email = email ?? "",
                    ProfileImageUrl = avatarUrl,
                    OfflineImageUrl = "",
                    BroadcasterType = "",
                    ViewCount = 0,
                    Description = "",
                    AccessToken = "",
                    RefreshToken = "",
                    TokenExpiration = DateTime.UtcNow,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow,
                    IsActive = true,
                    UniqueId = UniqueIdGenerator.Generate(),
                    DiscordId = discordId,
                    DiscordUsername = username,
                    DiscordAvatar = avatarUrl,
                    DiscordEmail = email,
                    DiscordAccessToken = accessToken,
                    DiscordRefreshToken = refreshToken,
                    DiscordTokenExpiration = DateTime.UtcNow.AddSeconds(expiresIn),
                    AuthProvider = "discord"
                };

                _db.Users.Add(user);
                await _db.SaveChangesAsync();
                await AssignFreeTier(user.Id);

                _logger.LogInformation("New Discord user created: {Username} (ID: {Id})", username, user.Id);
            }
            else
            {
                user.DiscordUsername = username;
                user.DiscordAvatar = avatarUrl;
                user.DiscordEmail = email;
                user.DiscordAccessToken = accessToken;
                user.DiscordRefreshToken = refreshToken;
                user.DiscordTokenExpiration = DateTime.UtcNow.AddSeconds(expiresIn);
                user.UpdatedAt = DateTime.UtcNow;

                await _db.SaveChangesAsync();
                _logger.LogInformation("Discord user updated: {Username} (ID: {Id})", username, user.Id);
            }

            var jwt = SessionTokens.Create(user, _jwtSettings);
            var exchangeCode = Guid.NewGuid().ToString("N");
            _memoryCache.Set($"auth_exchange:{exchangeCode}", jwt, TimeSpan.FromSeconds(60));

            return Redirect($"{frontendUrl}/login?code={exchangeCode}&provider=discord{returnQuery}");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during Discord authentication callback");
            return Fail(Uri.EscapeDataString("Discord authentication error"), "failed");
        }
    }

    /// <summary>
    /// POST /api/auth/discord/exchange — Exchange code for JWT (same pattern as Twitch)
    /// </summary>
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
            _memoryCache.Remove(cacheKey);
            return Ok(new { token = jwt });
        }

        return Unauthorized(new { error = "Invalid or expired code" });
    }

    /// <summary>
    /// GET /api/auth/discord/me — Get current Discord user info
    /// </summary>
    [Authorize]
    [HttpGet("me")]
    public async Task<IActionResult> GetMe()
    {
        var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!long.TryParse(userIdClaim, out var userId))
            return Unauthorized();

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId);
        if (user == null) return NotFound();

        return Ok(new
        {
            uniqueId = user.UniqueId,
            displayName = user.DisplayName,
            discordUsername = user.DiscordUsername,
            discordAvatar = user.DiscordAvatar,
            discordId = user.DiscordId,
            authProvider = user.AuthProvider,
            createdAt = user.CreatedAt,
            updatedAt = user.UpdatedAt
        });
    }

    public class ExchangeCodeRequest
    {
        public string? Code { get; set; }
    }

    // ============================================
    // HELPERS
    // ============================================

    private async Task AssignFreeTier(long userId)
    {
        try
        {
            var conn = _db.Database.GetDbConnection();
            if (conn.State != System.Data.ConnectionState.Open)
                await conn.OpenAsync();

            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO user_subscription_tiers (user_id, tier, tier_started_at, source, notes)
                VALUES (@userId, 'free', NOW(), 'auto_register', 'Asignado automáticamente al registrarse via Discord')
                ON CONFLICT DO NOTHING";

            var param = cmd.CreateParameter();
            param.ParameterName = "@userId";
            param.Value = userId;
            cmd.Parameters.Add(param);

            await cmd.ExecuteNonQueryAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error assigning free tier to Discord user {UserId}", userId);
        }
    }
}
