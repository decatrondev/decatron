using System.Security.Claims;
using Decatron.Core.Interfaces;
using Decatron.Data;
using Decatron.Discord.Models;
using Decatron.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Decatron.Discord;

/// <summary>Reglas de quién puede tocar un servidor de Discord desde el panel (.dev/plans/DISCORD_GESTION_PLAN.md).</summary>
public static class DiscordGuildAccess
{
    private const ulong Administrator = 0x8;

    /// <summary>Dueño o administrador del servidor según lo que responde Discord en /users/@me/guilds.</summary>
    public static bool IsGuildAdmin(DiscordGuildDto guild)
        => guild.owner || (ulong.TryParse(guild.permissions, out var bits) && (bits & Administrator) != 0);

    /// <summary>El canal sobre el que trabaja la petición: el activo en la sesión, el del token o el propio.</summary>
    public static long? ChannelOwnerId(HttpContext http) => Decatron.Attributes.ActiveChannel.OwnerId(http);

    public static long? UserId(ClaimsPrincipal user) => Decatron.Attributes.ActiveChannel.UserId(user);

    /// <summary>
    /// Enlaza el servidor al canal o reactiva el enlace que ya había. Es el principal solo si ningún otro canal activo lo es.
    /// No guarda: lo hace quien llama.
    /// </summary>
    public static async Task<DiscordGuildConfig> LinkAsync(DecatronDbContext db, PendingGuildLink link, string channelName, string? twitchId)
    {
        var rows = await db.DiscordGuildConfigs.Where(g => g.GuildId == link.GuildId).ToListAsync();
        var row = rows.FirstOrDefault(g => g.ChannelName == channelName);
        if (row == null)
        {
            row = new DiscordGuildConfig { GuildId = link.GuildId, ChannelName = channelName };
            db.DiscordGuildConfigs.Add(row);
        }
        row.GuildName = link.GuildName;
        row.GuildIcon = link.GuildIcon;
        // Vacío = canal sin Twitch (cuenta de Kick o de Discord); quien consulta directos ya contempla ese caso.
        row.TwitchUserId = twitchId ?? "";
        row.IsActive = true;
        row.IsDefault = !rows.Any(g => g != row && g.IsActive && g.IsDefault);
        row.UpdatedAt = DateTime.UtcNow;
        return row;
    }

    /// <summary>Pone un canal ya vinculado como principal. false si ese canal no está vinculado. No guarda.</summary>
    public static async Task<bool> SetPrimaryAsync(DecatronDbContext db, string guildId, string channelName)
    {
        var rows = await db.DiscordGuildConfigs.Where(g => g.GuildId == guildId && g.IsActive).ToListAsync();
        if (!rows.Any(g => g.ChannelName == channelName)) return false;
        foreach (var g in rows.Where(g => g.IsDefault != (g.ChannelName == channelName)))
        {
            g.IsDefault = !g.IsDefault;
            g.UpdatedAt = DateTime.UtcNow;
        }
        return true;
    }

    /// <summary>Desactiva el enlace; si era el principal, pasa a serlo el canal activo más antiguo. No guarda.</summary>
    public static async Task<bool> UnlinkAsync(DecatronDbContext db, string guildId, string channelName)
    {
        var rows = await db.DiscordGuildConfigs.Where(g => g.GuildId == guildId && g.IsActive).ToListAsync();
        var row = rows.FirstOrDefault(g => g.ChannelName == channelName);
        if (row == null) return false;

        var wasDefault = row.IsDefault;
        row.IsActive = false;
        row.IsDefault = false;
        row.UpdatedAt = DateTime.UtcNow;

        var others = rows.Where(g => g != row).OrderBy(g => g.CreatedAt).ToList();
        if (wasDefault && others.Count > 0 && !others.Any(g => g.IsDefault))
        {
            others[0].IsDefault = true;
            others[0].UpdatedAt = DateTime.UtcNow;
        }
        return true;
    }
}

/// <summary>Servidor ya autorizado y comprobado en Discord, a la espera de que la misma persona lo confirme desde el panel.</summary>
public sealed record PendingGuildLink(long UserId, long ChannelOwnerId, string GuildId, string GuildName, string? GuildIcon);

/// <summary>
/// Exige control total sobre el canal en el que se está trabajando y, si la ruta lleva {guildId}, que ese servidor esté vinculado a ese canal.
/// Va aparte de RequirePermission porque también comprueba el servidor y devuelve códigos que la página traduce.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequireLinkedGuildAttribute : Attribute, IAsyncAuthorizationFilter
{
    public const string ItemKey = "discord.guildConfig";

    /// <summary>Los cambios (todo lo que no sea GET) quedan reservados al canal principal del servidor.</summary>
    public bool PrimaryForChanges { get; set; }

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        if (context.Result != null) return;
        var http = context.HttpContext;
        var userId = DiscordGuildAccess.UserId(http.User);
        var ownerId = DiscordGuildAccess.ChannelOwnerId(http);
        if (userId == null || ownerId == null) { context.Result = new UnauthorizedResult(); return; }

        var permissions = http.RequestServices.GetRequiredService<IPermissionService>();
        if (!await permissions.HasPermissionLevelAsync(userId.Value, ownerId.Value, "control_total"))
        {
            context.Result = Denied(StatusCodes.Status403Forbidden, "no_control", "Necesitas control total en este canal");
            return;
        }

        if (context.RouteData.Values["guildId"] is not string guildId) return;

        var db = http.RequestServices.GetRequiredService<DecatronDbContext>();
        var login = await db.Users.Where(u => u.Id == ownerId.Value).Select(u => u.Login).FirstOrDefaultAsync();
        var channel = login?.ToLower();
        var config = channel == null ? null : await db.DiscordGuildConfigs.AsNoTracking()
            .FirstOrDefaultAsync(g => g.GuildId == guildId && g.ChannelName == channel && g.IsActive);
        if (config == null)
        {
            context.Result = Denied(StatusCodes.Status404NotFound, "not_linked", "Servidor no vinculado");
            return;
        }
        if (PrimaryForChanges && !config.IsDefault && !HttpMethods.IsGet(http.Request.Method))
        {
            context.Result = Denied(StatusCodes.Status403Forbidden, "not_primary", "Solo el canal principal del servidor puede cambiar esto");
            return;
        }
        http.Items[ItemKey] = config;
    }

    private static ObjectResult Denied(int status, string code, string error)
        => new(new { success = false, code, error }) { StatusCode = status };
}
