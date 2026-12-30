using System.Net.Http.Headers;
using System.Text.Json;
using Decatron.Attributes;
using Decatron.Core.Helpers;
using Decatron.Core.Interfaces;
using Decatron.Data;
using Decatron.Discord.Models;
using Decatron.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Decatron.Discord;

[ApiController]
[Route("api/discord")]
public class DiscordOAuthController : ControllerBase
{
    private readonly DiscordSettings _settings;
    private readonly DecatronDbContext _dbContext;
    private readonly ILogger<DiscordOAuthController> _logger;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IMemoryCache _cache;
    private readonly IPermissionService _permissions;

    private const string DiscordApiBase = "https://discord.com/api/v10";

    public DiscordOAuthController(
        IOptions<DiscordSettings> settings,
        DecatronDbContext dbContext,
        ILogger<DiscordOAuthController> logger,
        IHttpClientFactory httpClientFactory,
        IMemoryCache cache,
        IPermissionService permissions)
    {
        _settings = settings.Value;
        _dbContext = dbContext;
        _logger = logger;
        _httpClientFactory = httpClientFactory;
        _cache = cache;
        _permissions = permissions;
    }

    /// <summary>
    /// Returns the Discord OAuth URL for the frontend to redirect to.
    /// El callback llega por otro dominio (sin cookies del panel): todo lo necesario viaja en el state guardado en memoria.
    /// </summary>
    [HttpGet("auth")]
    [Authorize]
    [RequirePermission("settings", "control_total")]
    [RequireLinkedGuild]
    public IActionResult GetAuthUrl()
    {
        // La aplicación de Discord es la del tenant #1; los demás tienen su propio bot y nunca deben enlazar con este.
        if ((TenantAmbient.Current ?? 1) != 1)
            return Ok(new { success = false, code = "tenant_unsupported" });

        var state = Guid.NewGuid().ToString("N");
        var origin = LoginReturn.Create($"https://{Request.Host.Value}", "/discord")?.Origin ?? _settings.FrontendUrl;
        _cache.Set(StateKey(state), new LinkState(DiscordGuildAccess.UserId(User)!.Value, GetChannelOwnerId(), origin), TimeSpan.FromMinutes(15));

        var url = $"https://discord.com/api/oauth2/authorize" +
                  $"?client_id={_settings.AppId}" +
                  $"&redirect_uri={Uri.EscapeDataString(_settings.RedirectUri)}" +
                  $"&response_type=code" +
                  $"&scope=identify%20guilds%20bot%20applications.commands" +
                  $"&permissions=8" +
                  $"&state={state}";

        return Ok(new { success = true, url });
    }

    /// <summary>
    /// Discord OAuth callback. Comprueba en Discord que quien autorizó administra el servidor y devuelve al panel con un código de un solo uso;
    /// el enlace no se crea hasta que la misma persona lo confirma con su sesión (<see cref="CompleteLink"/>).
    /// </summary>
    [HttpGet("callback")]
    public async Task<IActionResult> Callback([FromQuery] string? code = null, [FromQuery] string? state = null,
        [FromQuery(Name = "guild_id")] string? guildId = null, [FromQuery] string? error = null)
    {
        LinkState? link = null;
        if (!string.IsNullOrEmpty(state) && _cache.TryGetValue(StateKey(state), out link)) _cache.Remove(StateKey(state));
        if (link == null) return Back(_settings.FrontendUrl, "expired");
        if (!string.IsNullOrEmpty(error) || string.IsNullOrEmpty(code))
            return Back(link.Origin, error == "access_denied" ? "cancelled" : "discord_error");

        try
        {
            var client = _httpClientFactory.CreateClient();
            using var tokenResponse = await client.PostAsync($"{DiscordApiBase}/oauth2/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = _settings.AppId,
                ["client_secret"] = _settings.ClientSecret,
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["redirect_uri"] = _settings.RedirectUri
            }));
            if (!tokenResponse.IsSuccessStatusCode)
            {
                _logger.LogError("Discord OAuth token exchange failed: {Status}", tokenResponse.StatusCode);
                return Back(link.Origin, "discord_error");
            }
            var tokenData = JsonSerializer.Deserialize<JsonElement>(await tokenResponse.Content.ReadAsStringAsync());

            using var guildsRequest = new HttpRequestMessage(HttpMethod.Get, $"{DiscordApiBase}/users/@me/guilds");
            guildsRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenData.GetProperty("access_token").GetString());
            using var guildsResponse = await client.SendAsync(guildsRequest);
            if (!guildsResponse.IsSuccessStatusCode)
            {
                _logger.LogError("Discord guild list failed: {Status}", guildsResponse.StatusCode);
                return Back(link.Origin, "discord_error");
            }
            var guilds = JsonSerializer.Deserialize<List<DiscordGuildDto>>(await guildsResponse.Content.ReadAsStringAsync()) ?? new();

            // guild_id viene en la URL y se puede alterar: solo vale si Discord dice que esta persona administra ese servidor.
            var guild = guilds.FirstOrDefault(g => g.id == guildId);
            if (guild == null) return Back(link.Origin, "no_guild");
            if (!DiscordGuildAccess.IsGuildAdmin(guild)) return Back(link.Origin, "not_admin");

            var icon = guild.icon != null ? $"https://cdn.discordapp.com/icons/{guild.id}/{guild.icon}.png" : null;
            var linkCode = Guid.NewGuid().ToString("N");
            _cache.Set(PendingKey(linkCode), new PendingGuildLink(link.UserId, link.ChannelOwnerId, guild.id, guild.name, icon), TimeSpan.FromMinutes(10));
            return Redirect($"{link.Origin}/discord?link={linkCode}");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException)
        {
            _logger.LogError(ex, "Error en el callback de vinculación de Discord");
            return Back(link.Origin, "discord_error");
        }
    }

    /// <summary>Confirma la vinculación con la sesión del panel. Solo vale para la persona que la inició.</summary>
    [HttpPost("link/complete")]
    [Authorize]
    public async Task<IActionResult> CompleteLink([FromBody] CompleteLinkRequest request)
    {
        if (string.IsNullOrEmpty(request?.Code) || !_cache.TryGetValue(PendingKey(request.Code), out PendingGuildLink? pending) || pending == null)
            return Ok(new { success = false, code = "expired" });

        var userId = DiscordGuildAccess.UserId(User);
        if (userId != pending.UserId)
        {
            _logger.LogWarning("Vinculación de Discord rechazada: la inició el usuario {Starter} y la confirma {User}", pending.UserId, userId);
            return Ok(new { success = false, code = "other_user" });
        }
        _cache.Remove(PendingKey(request.Code));

        if (!await _permissions.HasPermissionLevelAsync(pending.UserId, pending.ChannelOwnerId, "control_total"))
            return Ok(new { success = false, code = "no_control" });

        var owner = await _dbContext.Users.FindAsync(pending.ChannelOwnerId);
        if (owner == null) return Ok(new { success = false, code = "expired" });

        var config = await DiscordGuildAccess.LinkAsync(_dbContext, pending, owner.Login.ToLower(), owner.TwitchId);
        await _dbContext.SaveChangesAsync();
        _logger.LogInformation("Discord guild {Guild} linked to channel {Channel} by user {User} (primary: {Primary})",
            config.GuildName, config.ChannelName, pending.UserId, config.IsDefault);

        return Ok(new { success = true, guildName = config.GuildName, isPrimary = config.IsDefault });
    }

    private RedirectResult Back(string origin, string reason) => Redirect($"{origin}/discord?discord=error&reason={reason}");
    private static string StateKey(string state) => $"discord_link_state:{state}";
    private static string PendingKey(string code) => $"discord_link_pending:{code}";
    private sealed record LinkState(long UserId, long ChannelOwnerId, string Origin);

    /// <summary>
    /// Gets the linked Discord guilds for the channel owner.
    /// </summary>
    [HttpGet("linked")]
    [Authorize]
    [RequirePermission("settings", "control_total")]
    [RequireLinkedGuild]
    public async Task<IActionResult> GetLinkedGuilds()
    {
        var channelOwnerId = GetChannelOwnerId();
        var owner = await _dbContext.Users.FindAsync(channelOwnerId);
        if (owner == null)
            return Unauthorized(new { success = false });

        var guilds = await _dbContext.DiscordGuildConfigs
            .Where(g => g.ChannelName == owner.Login.ToLower() && g.IsActive)
            .Select(g => new
            {
                g.Id,
                g.GuildId,
                g.GuildName,
                g.GuildIcon,
                g.LiveAlertsEnabled,
                g.LiveAlertChannelId,
                g.CreatedAt,
                IsPrimary = g.IsDefault,
                PrimaryChannel = _dbContext.DiscordGuildConfigs
                    .Where(o => o.GuildId == g.GuildId && o.IsActive && o.IsDefault).Select(o => o.ChannelName).FirstOrDefault()
            })
            .ToListAsync();

        return Ok(new { success = true, guilds, hasTwitch = !string.IsNullOrEmpty(owner.TwitchId) });
    }

    /// <summary>
    /// Unlinks a Discord guild from the channel owner's channel.
    /// </summary>
    [HttpDelete("unlink/{guildId}")]
    [Authorize]
    [RequirePermission("settings", "control_total")]
    [RequireLinkedGuild]
    public async Task<IActionResult> UnlinkGuild(string guildId)
    {
        var channelOwnerId = GetChannelOwnerId();
        var owner = await _dbContext.Users.FindAsync(channelOwnerId);
        if (owner == null)
            return Unauthorized(new { success = false });

        if (await DiscordGuildAccess.UnlinkAsync(_dbContext, guildId, owner.Login.ToLower()))
            await _dbContext.SaveChangesAsync();

        return Ok(new { success = true });
    }

    /// <summary>
    /// Gets text channels from a linked Discord guild (via bot).
    /// </summary>
    [HttpGet("channels/{guildId}")]
    [Authorize]
    [RequirePermission("settings", "control_total")]
    [RequireLinkedGuild]
    public async Task<IActionResult> GetGuildChannels(string guildId)
    {
        try
        {
            var clientProvider = HttpContext.RequestServices.GetRequiredService<DiscordClientProvider>();
            var client = clientProvider.Client;

            if (!client.Guilds.TryGetValue(ulong.Parse(guildId), out var guild))
            {
                return Ok(new { success = false, error = "Bot no esta en este servidor" });
            }

            var textChannels = guild.Channels.Values
                .Where(c => c.Type == DSharpPlus.ChannelType.Text)
                .OrderBy(c => c.Position)
                .Select(c => new { id = c.Id.ToString(), name = c.Name })
                .ToList();

            return Ok(new { success = true, channels = textChannels });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error fetching guild channels for {GuildId}", guildId);
            return Ok(new { success = false, error = "Error al obtener canales" });
        }
    }

    /// <summary>
    /// Updates alert configuration for a linked guild.
    /// </summary>
    [HttpPut("config/{guildId}")]
    [Authorize]
    [RequirePermission("settings", "control_total")]
    [RequireLinkedGuild]
    public async Task<IActionResult> UpdateGuildConfig(string guildId, [FromBody] UpdateGuildConfigRequest request)
    {
        var channelOwnerId = GetChannelOwnerId();
        var owner = await _dbContext.Users.FindAsync(channelOwnerId);
        if (owner == null)
            return Unauthorized(new { success = false });

        var config = await _dbContext.DiscordGuildConfigs
            .FirstOrDefaultAsync(g => g.GuildId == guildId && g.ChannelName == owner.Login.ToLower() && g.IsActive);

        if (config == null)
            return NotFound(new { success = false, error = "Servidor no vinculado" });

        config.LiveAlertsEnabled = request.LiveAlertsEnabled;
        config.LiveAlertChannelId = request.LiveAlertChannelId;
        config.UpdatedAt = DateTime.UtcNow;

        await _dbContext.SaveChangesAsync();
        _logger.LogInformation("Discord config updated for guild {Guild}: alerts={Enabled}, channel={Channel}",
            config.GuildName, request.LiveAlertsEnabled, request.LiveAlertChannelId);

        return Ok(new { success = true });
    }

    /// <summary>
    /// Gets bot connection status and linked guild count for the channel owner.
    /// </summary>
    [HttpGet("status")]
    [Authorize]
    public async Task<IActionResult> GetBotStatus()
    {
        try
        {
            var clientProvider = HttpContext.RequestServices.GetRequiredService<DiscordClientProvider>();
            var client = clientProvider.Client;
            var botConnected = client.Guilds.Count > 0;

            // Count linked guilds for this channel owner
            var channelOwnerId = GetChannelOwnerId();
            var owner = await _dbContext.Users.FindAsync(channelOwnerId);
            var linkedCount = 0;
            if (owner != null)
            {
                linkedCount = await _dbContext.DiscordGuildConfigs
                    .CountAsync(g => g.ChannelName == owner.Login.ToLower() && g.IsActive);
            }

            return Ok(new
            {
                success = true,
                connected = botConnected,
                linkedCount,
                botUser = client.CurrentUser?.Username ?? "Decatron"
            });
        }
        catch
        {
            return Ok(new { success = true, connected = false, linkedCount = 0, botUser = "Decatron" });
        }
    }

    // --- Helpers ---

    private long GetChannelOwnerId()
        => DiscordGuildAccess.ChannelOwnerId(HttpContext) ?? throw new UnauthorizedAccessException("User not found");
}

public class CompleteLinkRequest
{
    public string? Code { get; set; }
}

public class UpdateGuildConfigRequest
{
    public bool LiveAlertsEnabled { get; set; }
    public string? LiveAlertChannelId { get; set; }
}

public class DiscordGuildDto
{
    public string id { get; set; } = string.Empty;
    public string name { get; set; } = string.Empty;
    public string? icon { get; set; }
    public bool owner { get; set; }
    public string? permissions { get; set; }
}
