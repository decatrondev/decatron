using Decatron.Core.Interfaces;
using Decatron.Data;
using Decatron.Discord.Models;
using Decatron.Services;
using Decatron.Services.DiscordServer;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Decatron.Discord;

/// <summary>Lo que una persona puede hacer hoy en un servidor según Discord. TopPosition: su rol más alto (el dueño está por encima de todos).</summary>
public sealed record GuildPerson(string DiscordId, bool IsOwner, ulong Permissions, int TopPosition)
{
    public bool IsAdmin => IsOwner || (Permissions & DiscordPermissionBits.Administrator) != 0;

    public static GuildPerson From(GuildSummary guild, List<GuildRole> roles, GuildMember member)
    {
        if (guild.OwnerId == member.Id) return new(member.Id, true, ulong.MaxValue, int.MaxValue);
        var own = roles.Where(r => r.Id == guild.Id || member.RoleIds.Contains(r.Id)).ToList(); // el rol @everyone lleva el id del servidor
        return new(member.Id, false, own.Aggregate(0UL, (v, r) => v | r.Permissions), own.Select(r => r.Position).DefaultIfEmpty(0).Max());
    }
}

/// <summary>Error: código que traduce la página (null = puede entrar). CanEdit: los cambios son del dueño o del canal principal.</summary>
public sealed record GuildAccessResult(string? Error, DiscordGuildConfig? Config = null, GuildPerson? Person = null, bool CanEdit = false);

/// <summary>Dueño de un servidor según la conexión del bot: permite encontrar los servidores de una persona sin preguntar uno a uno.</summary>
public interface IGuildOwnerLookup { string? OwnerOf(string guildId); }

public sealed class GatewayGuildOwnerLookup : IGuildOwnerLookup
{
    private readonly DiscordClientProvider _provider;
    public GatewayGuildOwnerLookup(DiscordClientProvider provider) => _provider = provider;
    public string? OwnerOf(string guildId)
        => ulong.TryParse(guildId, out var id) && _provider.TryGetClient()?.Guilds.TryGetValue(id, out var guild) == true ? guild.OwnerId.ToString() : null;
}

/// <summary>
/// Quién administra un servidor desde el panel: su dueño en Discord siempre; los demás, con control total en el canal activo
/// Y siendo administradores del servidor en Discord. Se mira en Discord, no lo que era cierto al vincular.
/// </summary>
public class DiscordServerAccess
{
    private readonly DecatronDbContext _db;
    private readonly IPermissionService _permissions;
    private readonly IDiscordGuildReader _reader;
    private readonly IGuildOwnerLookup _owners;
    private readonly ILogger<DiscordServerAccess> _logger;

    public DiscordServerAccess(DecatronDbContext db, IPermissionService permissions, IDiscordGuildReader reader, IGuildOwnerLookup owners, ILogger<DiscordServerAccess> logger)
    {
        _db = db; _permissions = permissions; _reader = reader; _owners = owners; _logger = logger;
    }

    /// <summary>Identidades de Discord de la persona, estén en la fila que estén de su cuenta.</summary>
    public async Task<List<string>> DiscordIdsAsync(long userId)
    {
        var account = await _db.Users.Where(u => u.Id == userId).Select(u => u.AccountId).FirstOrDefaultAsync();
        return await _db.Users.Where(u => (u.Id == userId || (account != null && u.AccountId == account)) && u.DiscordId != null && u.DiscordId != "")
            .Select(u => u.DiscordId!).Distinct().ToListAsync();
    }

    /// <summary>Servidores del canal activo (con control total) más los que la persona posee en Discord, cada uno con su resultado.</summary>
    public async Task<(bool HasDiscord, List<(DiscordGuildConfig Config, GuildAccessResult Access)> Servers)> ListAsync(long userId, long channelOwnerId)
    {
        var ids = await DiscordIdsAsync(userId);
        var list = new List<(DiscordGuildConfig, GuildAccessResult)>();
        if ((TenantAmbient.Current ?? 1) != 1) return (ids.Count > 0, list); // el bot es el del tenant #1

        var channel = await ChannelAsync(channelOwnerId);
        var control = await _permissions.HasPermissionLevelAsync(userId, channelOwnerId, "control_total");
        var rows = await _db.DiscordGuildConfigs.AsNoTracking().Where(g => g.IsActive).OrderBy(g => g.CreatedAt).ToListAsync();
        foreach (var guild in rows.GroupBy(g => g.GuildId))
        {
            var own = control ? guild.FirstOrDefault(g => g.ChannelName == channel) : null;
            if (own == null && !(_owners.OwnerOf(guild.Key) is string o && ids.Contains(o))) continue;
            var access = await CheckAsync(userId, channelOwnerId, guild.Key, false);
            list.Add((access.Config ?? own ?? Main(guild), access));
        }
        return (ids.Count > 0, list);
    }

    public async Task<GuildAccessResult> CheckAsync(long userId, long channelOwnerId, string guildId, bool fresh)
    {
        if ((TenantAmbient.Current ?? 1) != 1) return new("tenant_unsupported");
        var rows = await _db.DiscordGuildConfigs.AsNoTracking().Where(g => g.GuildId == guildId && g.IsActive).ToListAsync();
        if (rows.Count == 0) return new("not_linked");

        var channel = await ChannelAsync(channelOwnerId);
        var row = rows.FirstOrDefault(g => g.ChannelName == channel);
        var control = row != null && await _permissions.HasPermissionLevelAsync(userId, channelOwnerId, "control_total");
        var denied = row != null ? "no_control" : "not_linked"; // a quien no tiene nada que ver no se le confirma que el servidor existe
        var ids = await DiscordIdsAsync(userId);
        if (ids.Count == 0) return new(control ? "no_discord" : denied);

        try
        {
            var guild = await _reader.GetGuildAsync(guildId, fresh);
            if (ids.Contains(guild.OwnerId))
                return new(null, row ?? Main(rows), new GuildPerson(guild.OwnerId, true, ulong.MaxValue, int.MaxValue), true);
            if (!control) return new(denied);

            var roles = await _reader.GetRolesAsync(guildId, fresh);
            GuildPerson? person = null;
            foreach (var id in ids)
                if (await _reader.GetMemberAsync(guildId, id, fresh) is { } member && GuildPerson.From(guild, roles, member) is var p && (person == null || p.IsAdmin)) person = p;
            if (person == null) return new("not_member", row);
            return person.IsAdmin ? new(null, row, person, row!.IsDefault) : new("not_admin", row, person);
        }
        catch (Exception ex) when (ex is DiscordApiException or HttpRequestException or TaskCanceledException)
        {
            var missing = ex is DiscordApiException { Status: 403 or 404 };
            if (!missing) _logger.LogWarning(ex, "[Discord] No se pudo comprobar el acceso al servidor {Guild}", guildId);
            return new(control ? (missing ? "bot_missing" : "discord_error") : denied, control ? row : null);
        }
    }

    private Task<string?> ChannelAsync(long channelOwnerId) => _db.Users.Where(u => u.Id == channelOwnerId).Select(u => u.Login.ToLower()).FirstOrDefaultAsync();
    private static DiscordGuildConfig Main(IEnumerable<DiscordGuildConfig> rows) => rows.OrderByDescending(g => g.IsDefault).ThenBy(g => g.CreatedAt).First();
}

/// <summary>Exige <see cref="DiscordServerAccess"/> sobre {guildId}. Los cambios (todo lo que no sea GET) se comprueban en Discord en el momento.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequireGuildManagerAttribute : Attribute, IAsyncAuthorizationFilter
{
    public const string ItemKey = "discord.guildAccess";

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        if (context.Result != null) return;
        var http = context.HttpContext;
        var userId = DiscordGuildAccess.UserId(http.User);
        var channelId = DiscordGuildAccess.ChannelOwnerId(http);
        if (userId == null || channelId == null) { context.Result = new UnauthorizedResult(); return; }

        var change = !HttpMethods.IsGet(http.Request.Method);
        var guildId = context.RouteData.Values["guildId"] as string ?? "";
        var access = await http.RequestServices.GetRequiredService<DiscordServerAccess>().CheckAsync(userId.Value, channelId.Value, guildId, change);
        var error = access.Error ?? (change && !access.CanEdit ? "not_primary" : null);
        if (error != null)
        {
            var status = error switch { "not_linked" => 404, "bot_missing" => 409, "discord_error" => 502, _ => 403 };
            context.Result = new ObjectResult(new { success = false, code = error }) { StatusCode = status };
            return;
        }
        http.Items[ItemKey] = access;
    }
}
