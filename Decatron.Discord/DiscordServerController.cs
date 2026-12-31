using Decatron.Data;
using Decatron.Services.DiscordServer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Decatron.Discord;

/// <summary>
/// Administración de un servidor de Discord desde el panel (.dev/plans/DISCORD_SERVIDORES_PLAN.md). Parte 1: ver canales, roles, miembros y
/// permisos del bot; el único cambio posible es qué canal vinculado es el principal, y no toca Discord.
/// </summary>
[ApiController]
[Route("api/discord/server")]
[Authorize]
[Decatron.Core.Interfaces.RequiresModule("module.discord")]
[DiscordErrors]
public class DiscordServerController : ControllerBase
{
    /// <summary>Lo que el bot necesita para administrar un servidor entero.</summary>
    public static readonly string[] BotNeeds =
    {
        "VIEW_CHANNEL", "MANAGE_CHANNELS", "MANAGE_ROLES", "MANAGE_GUILD", "KICK_MEMBERS", "BAN_MEMBERS", "MODERATE_MEMBERS", "MANAGE_NICKNAMES"
    };

    private readonly DiscordServerAccess _access;
    private readonly IDiscordGuildReader _reader;
    private readonly DecatronDbContext _db;
    private readonly ILogger<DiscordServerController> _logger;

    public DiscordServerController(DiscordServerAccess access, IDiscordGuildReader reader, DecatronDbContext db, ILogger<DiscordServerController> logger)
    {
        _access = access; _reader = reader; _db = db; _logger = logger;
    }

    /// <summary>Servidores que la persona puede abrir y, en los que no, el motivo.</summary>
    [HttpGet("")]
    public async Task<IActionResult> List()
    {
        var userId = DiscordGuildAccess.UserId(User);
        var channelId = Decatron.Attributes.ActiveChannel.OwnerId(HttpContext);
        if (userId == null || channelId == null) return Unauthorized();
        var (hasDiscord, servers) = await _access.ListAsync(userId.Value, channelId.Value); // comprueba control total o que sea la dueña
        return Ok(new
        {
            success = true, hasDiscord,
            servers = servers.Select(s => new
            {
                guildId = s.Config.GuildId, name = s.Config.GuildName, icon = s.Config.GuildIcon, channel = s.Config.ChannelName, isPrimary = s.Config.IsDefault,
                isOwner = s.Access.Person?.IsOwner == true, error = s.Access.Error
            })
        });
    }

    [HttpGet("{guildId}")]
    [RequireGuildManager]
    public async Task<IActionResult> Overview(string guildId)
    {
        var access = Access;
        var guild = await _reader.GetGuildAsync(guildId);
        var roles = await _reader.GetRolesAsync(guildId);
        var channels = await _reader.GetChannelsAsync(guildId);
        var bot = await _reader.GetBotAsync(guildId);
        Dictionary<string, int>? counts = null;
        try { counts = await _reader.GetRoleCountsAsync(guildId); }
        catch (DiscordApiException ex) { _logger.LogWarning("[Discord] Sin recuento por rol en {Guild}: {Status}/{Code}", guildId, ex.Status, ex.Code); }

        var botPerson = GuildPerson.From(guild, roles, bot);
        var links = await _db.DiscordGuildConfigs.AsNoTracking().Where(g => g.GuildId == guildId && g.IsActive).OrderBy(g => g.CreatedAt)
            .Select(g => new { name = g.ChannelName, isPrimary = g.IsDefault }).ToListAsync();

        return Ok(new
        {
            success = true,
            guild = new { id = guild.Id, name = guild.Name, icon = guild.IconUrl, members = guild.MemberCount, community = guild.Community },
            you = new { isOwner = access.Person!.IsOwner, canEdit = access.CanEdit },
            links,
            categories = GuildChannelTree.Build(channels),
            roles = roles.OrderByDescending(r => r.Position).ThenBy(r => r.Id, StringComparer.Ordinal).Select(r => new
            {
                id = r.Id, name = r.Name, color = r.Color == 0 ? null : $"#{r.Color:x6}", everyone = r.Id == guild.Id, managed = r.Managed, hoist = r.Hoist,
                mentionable = r.Mentionable, admin = (r.Permissions & DiscordPermissionBits.Administrator) != 0,
                aboveBot = r.Id != guild.Id && r.Position >= botPerson.TopPosition, aboveYou = r.Id != guild.Id && r.Position >= access.Person!.TopPosition, members = r.Id == guild.Id ? guild.MemberCount : counts == null ? (int?)null : counts.GetValueOrDefault(r.Id),
                permissions = DiscordPermissionBits.Names(r.Permissions)
            }),
            bot = new
            {
                name = bot.DisplayName, isAdmin = botPerson.IsAdmin,
                topRole = roles.Where(r => bot.RoleIds.Contains(r.Id)).OrderByDescending(r => r.Position).Select(r => r.Name).FirstOrDefault(),
                permissions = BotNeeds.Select(p => new { name = p, ok = botPerson.IsAdmin || (botPerson.Permissions & DiscordPermissionBits.Bit(p)) != 0 })
            }
        });
    }

    /// <summary>Personas vetadas, por páginas. q busca en nombre, usuario, id y motivo.</summary>
    [HttpGet("{guildId}/bans")]
    [RequireGuildManager]
    public async Task<IActionResult> Bans(string guildId, [FromQuery] string? q = null, [FromQuery] int page = 1)
    {
        const int size = 25;
        var bot = GuildPerson.From(await _reader.GetGuildAsync(guildId), await _reader.GetRolesAsync(guildId), await _reader.GetBotAsync(guildId));
        if (!DiscordMemberRules.Can(bot, "BAN_MEMBERS")) return Conflict(new { success = false, code = "bot_permission" });
        var list = await _reader.GetBansAsync(guildId);
        var text = q?.Trim() ?? "";
        var found = list.Items.Where(b => text == "" || b.Id == text || new[] { b.Name, b.Username, b.Reason }.Any(x => x?.Contains(text, StringComparison.OrdinalIgnoreCase) == true))
            .OrderBy(b => b.Name, StringComparer.OrdinalIgnoreCase).ThenBy(b => b.Id, StringComparer.Ordinal).ToList();
        var pages = Math.Max(1, (found.Count + size - 1) / size);
        page = Math.Clamp(page, 1, pages);
        return Ok(new { success = true, total = found.Count, page, pages, partial = list.Partial, items = found.Skip((page - 1) * size).Take(size).Select(b => new { b.Id, b.Name, b.Username, avatar = b.AvatarUrl, b.Reason }) });
    }

    /// <summary>Miembros por páginas. role filtra por rol; q busca en nombre, apodo e id.</summary>
    [HttpGet("{guildId}/members")]
    [RequireGuildManager]
    public async Task<IActionResult> Members(string guildId, [FromQuery] string? q = null, [FromQuery] string? role = null, [FromQuery] string? sort = null,
        [FromQuery] int page = 1, [FromQuery] int size = 50)
    {
        q = q?.Trim();
        if (q?.Length > 100) q = q[..100];
        size = Math.Clamp(size, 1, 100);
        var guild = await _reader.GetGuildAsync(guildId);
        var list = await _reader.GetMembersAsync(guildId);

        IEnumerable<GuildMember> found = list.Items;
        if (!string.IsNullOrEmpty(q))
        {
            found = found.Where(m => Has(m.Username, q) || Has(m.GlobalName, q) || Has(m.Nick, q) || m.Id == q);
            // La lista leída no llega a todos: se completa con la búsqueda de Discord, que solo mira el comienzo del nombre.
            if (list.Partial) found = found.Concat(await _reader.SearchMembersAsync(guildId, q)).DistinctBy(m => m.Id);
        }
        if (!string.IsNullOrEmpty(role)) found = found.Where(m => m.RoleIds.Contains(role));
        var all = (sort switch
        {
            "newest" => found.OrderByDescending(m => m.JoinedAt),
            "oldest" => found.OrderBy(m => m.JoinedAt ?? DateTimeOffset.MaxValue),
            _ => found.OrderBy(m => m.DisplayName, StringComparer.OrdinalIgnoreCase)
        }).ThenBy(m => m.Id, StringComparer.Ordinal).ToList();

        // Por qué no se puede actuar sobre alguien; al hacerlo se vuelve a comprobar en Discord.
        var roles = await _reader.GetRolesAsync(guildId);
        var bot = GuildPerson.From(guild, roles, await _reader.GetBotAsync(guildId));
        var self = await _access.DiscordIdsAsync(DiscordGuildAccess.UserId(User)!.Value);
        var pages = Math.Max(1, (all.Count + size - 1) / size);
        page = Math.Clamp(page, 1, pages);
        var now = DateTimeOffset.UtcNow;
        return Ok(new
        {
            success = true, total = all.Count, page, pages, partial = list.Partial, read = list.Items.Count,
            items = all.Skip((page - 1) * size).Take(size).Select(m => new
            {
                id = m.Id, name = m.DisplayName, username = m.Username, nick = m.Nick, avatar = m.AvatarUrl, roles = m.RoleIds, joinedAt = m.JoinedAt,
                bot = m.Bot, isOwner = m.Id == guild.OwnerId, timeoutUntil = m.TimeoutUntil > now ? m.TimeoutUntil : null,
                locked = Access.CanEdit ? DiscordMemberRules.Locked(guild, roles, m, Access.Person!, bot, self) : "read_only"
            })
        });
    }

    /// <summary>Elige qué canal vinculado manda en la configuración. Solo el dueño del servidor en Discord.</summary>
    [HttpPut("{guildId}/primary")]
    [RequireGuildManager]
    public async Task<IActionResult> SetPrimary(string guildId, [FromBody] SetPrimaryRequest request)
    {
        if (!Access.Person!.IsOwner) return StatusCode(StatusCodes.Status403Forbidden, new { success = false, code = "only_owner" });
        if (!await DiscordGuildAccess.SetPrimaryAsync(_db, guildId, request?.Channel ?? "")) return BadRequest(new { success = false, code = "not_linked" });
        await _db.SaveChangesAsync();
        _logger.LogInformation("Discord guild {Guild}: canal principal cambiado a {Channel} por el usuario {User}", guildId, request!.Channel, DiscordGuildAccess.UserId(User));
        return Ok(new { success = true });
    }

    private GuildAccessResult Access => (GuildAccessResult)HttpContext.Items[RequireGuildManagerAttribute.ItemKey]!;
    private static bool Has(string? value, string q) => value != null && value.Contains(q, StringComparison.OrdinalIgnoreCase);
}

public class SetPrimaryRequest
{
    public string? Channel { get; set; }
}

/// <summary>Un fallo de Discord llega a la página como un código, no como un error 500.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class DiscordErrorsAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext context)
    {
        if (context.Exception is not (DiscordApiException or HttpRequestException or TaskCanceledException)) return;
        var missing = context.Exception is DiscordApiException { Status: 403 or 404 };
        context.HttpContext.RequestServices.GetService<ILogger<DiscordServerController>>()?.LogWarning(context.Exception, "[Discord] Fallo leyendo el servidor");
        context.Result = new ObjectResult(new { success = false, code = missing ? "bot_missing" : "discord_error" }) { StatusCode = missing ? 409 : 502 };
        context.ExceptionHandled = true;
    }
}
