using Decatron.Data;
using Decatron.Discord.Models;
using Decatron.Services.DiscordServer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Discord;

/// <summary>Pasar el borrador a Discord (.dev/plans/DISCORD_SERVIDORES_PLAN.md, parte 3): revisar, traer lo que cambió, aplicar, progreso e historial.</summary>
[ApiController]
[Route("api/discord/server/{guildId}")]
[Authorize]
[Decatron.Core.Interfaces.RequiresModule("module.discord")]
[RequireGuildManager]
[DiscordErrors]
public class DiscordServerApplyController : ControllerBase
{
    private const int HistorySize = 30;
    private readonly IDiscordGuildReader _reader;
    private readonly DecatronDbContext _db;
    private readonly DiscordApplyQueue _queue;

    public DiscordServerApplyController(IDiscordGuildReader reader, DecatronDbContext db, DiscordApplyQueue queue) { _reader = reader; _db = db; _queue = queue; }

    /// <summary>Qué se haría en Discord. Si el servidor cambió desde que se empezó, qué chocaría al traer esos cambios.</summary>
    [HttpPost("draft/review")]
    public async Task<IActionResult> Review(string guildId, [FromBody] ReviewRequest request)
    {
        var (draft, error) = await DraftAsync(guildId, request?.Revision ?? 0);
        if (error != null) return error;
        var now = await DiscordServerDrafts.CurrentAsync(_reader, guildId, true);
        var (was, design) = (ServerDesign.Parse(draft!.Base), ServerDesign.Parse(draft.Design));
        if (now.ToJson() != was.ToJson())
        {
            var merge = ServerDesignMerge.Run(was, design, now, await LockedAsync(guildId));
            return Ok(new { success = true, outdated = true, conflicts = merge.Conflicts, gone = merge.Gone });
        }
        var invalid = ServerDesignRules.Validate(was, design, await LockedAsync(guildId), await DiscordServerDrafts.RequiredAsync(_reader, guildId));
        if (invalid != null) return BadRequest(new { success = false, code = invalid.Code, key = invalid.Key });
        var steps = ServerDesignPlan.Steps(was, design);
        return Ok(new { success = true, outdated = false, revision = draft.Revision, steps, warnings = await WarningsAsync(guildId, was, design, steps), blocked = await BlockedAsync(guildId, steps), confirm = steps.Any(s => s.Op == "delete") ? (await _reader.GetGuildAsync(guildId)).Name : null });
    }

    /// <summary>Incorpora al borrador lo que cambió en Discord. Discord: conflictos («clave:campo») en los que gana lo de allí.</summary>
    [HttpPost("draft/rebase")]
    public async Task<IActionResult> Rebase(string guildId, [FromBody] RebaseRequest request)
    {
        var (draft, error) = await DraftAsync(guildId, request?.Revision ?? 0);
        if (error != null) return error;
        var now = await DiscordServerDrafts.CurrentAsync(_reader, guildId, true);
        var locked = await LockedAsync(guildId);
        var merge = ServerDesignMerge.Run(ServerDesign.Parse(draft!.Base), ServerDesign.Parse(draft.Design), now, locked, (request!.Discord ?? new()).ToHashSet());
        if (ServerDesignRules.Validate(now, merge.Design, locked, await DiscordServerDrafts.RequiredAsync(_reader, guildId)) is { } invalid) return BadRequest(new { success = false, code = invalid.Code, key = invalid.Key });

        var (start, json, user, at) = (now.ToJson(), merge.Design.ToJson(), UserId, DateTime.UtcNow);
        var saved = await _db.DiscordServerDrafts.Where(d => d.Id == draft.Id && d.Revision == draft.Revision).ExecuteUpdateAsync(s => s
            .SetProperty(d => d.Base, start).SetProperty(d => d.Design, json).SetProperty(d => d.Revision, d => d.Revision + 1).SetProperty(d => d.UpdatedByUserId, user).SetProperty(d => d.UpdatedAt, at));
        return saved == 1 ? Ok(new { success = true }) : Changed();
    }

    /// <summary>Empieza a aplicar exactamente la revisión que la persona revisó. Si borra algo, confirm debe ser el nombre del servidor. Los pasos se hacen en segundo plano.</summary>
    [HttpPost("apply")]
    public async Task<IActionResult> Apply(string guildId, [FromBody] ApplyRequest request)
    {
        var (draft, error) = await DraftAsync(guildId, request?.Revision ?? 0);
        if (error != null) return error;
        var now = await DiscordServerDrafts.CurrentAsync(_reader, guildId, true);
        var (was, design) = (ServerDesign.Parse(draft!.Base), ServerDesign.Parse(draft.Design));
        if (now.ToJson() != was.ToJson()) return Conflict(new { success = false, code = "server_changed" });
        var locked = await LockedAsync(guildId);
        if (ServerDesignRules.Validate(was, design, locked, await DiscordServerDrafts.RequiredAsync(_reader, guildId)) is { } invalid) return BadRequest(new { success = false, code = invalid.Code, key = invalid.Key });
        var steps = ServerDesignPlan.Steps(was, design);
        if (steps.Count == 0) return BadRequest(new { success = false, code = "nothing_to_apply" });
        if (steps.Any(s => s.Op == "delete") && !SameName(request!.Confirm, (await _reader.GetGuildAsync(guildId)).Name)) return BadRequest(new { success = false, code = "confirm_name" });
        if ((await BlockedAsync(guildId, steps)).Count > 0) return Conflict(new { success = false, code = "bot_permissions" });

        var user = UserId;
        var name = await _db.Users.Where(u => u.Id == user).Select(u => u.DisplayName ?? u.Login).FirstOrDefaultAsync() ?? user.ToString();
        var job = new DiscordServerApply
        {
            GuildId = guildId, UserId = user, ChannelOwnerId = DiscordGuildAccess.ChannelOwnerId(HttpContext) ?? user, UserName = name.Length > 100 ? name[..100] : name,
            Before = draft.Base, Design = draft.Design, State = new ApplyState { Steps = steps, Locked = locked.ToList() }.ToJson()
        };
        _db.DiscordServerApplies.Add(job);
        try { await _db.SaveChangesAsync(); }
        catch (DbUpdateException) { return Conflict(new { success = false, code = "applying" }); } // otra persona lo empezó en el mismo momento

        // Si alguien guardó el borrador justo entre medias, no se aplica algo distinto de lo revisado.
        if (!await _db.DiscordServerDrafts.AnyAsync(d => d.GuildId == guildId && d.Revision == draft.Revision))
        {
            await _db.DiscordServerApplies.Where(a => a.Id == job.Id).ExecuteDeleteAsync();
            return Changed();
        }
        _queue.Add(job.Id);
        return Ok(new { success = true, id = job.Id });
    }

    [HttpGet("apply")]
    public async Task<IActionResult> History(string guildId)
    {
        var rows = await _db.DiscordServerApplies.AsNoTracking().Where(a => a.GuildId == guildId).OrderByDescending(a => a.Id).Take(HistorySize)
            .Select(a => new { a.Id, a.UserName, a.Status, a.CreatedAt, a.FinishedAt, a.State }).ToListAsync();
        return Ok(new { success = true, items = rows.Select(a => { var s = ApplyState.Parse(a.State).Steps; return new { a.Id, a.UserName, a.Status, createdAt = Utc(a.CreatedAt), finishedAt = Utc(a.FinishedAt), total = s.Count, done = s.Count(x => x.Status == "ok") }; }) });
    }

    /// <summary>before: la copia de cómo estaba el servidor; solo se manda si se pide.</summary>
    [HttpGet("apply/{id:long}")]
    public async Task<IActionResult> One(string guildId, long id, [FromQuery] bool before = false)
    {
        var a = await _db.DiscordServerApplies.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.GuildId == guildId);
        if (a == null) return NotFound(new { success = false, code = "not_found" });
        var state = ApplyState.Parse(a.State);
        return Ok(new { success = true, a.Id, a.UserName, a.Status, createdAt = Utc(a.CreatedAt), finishedAt = Utc(a.FinishedAt), steps = state.Steps, left = state.Left, before = before ? ServerDesign.Parse(a.Before) : null });
    }

    private async Task<(DiscordServerDraft? Draft, IActionResult? Error)> DraftAsync(string guildId, int revision)
    {
        if (await DiscordServerDrafts.ApplyingAsync(_db, guildId)) return (null, Conflict(new { success = false, code = "applying" }));
        var draft = await _db.DiscordServerDrafts.AsNoTracking().FirstOrDefaultAsync(d => d.GuildId == guildId);
        if (draft == null) return (null, NotFound(new { success = false, code = "no_draft" }));
        return draft.Revision == revision ? (draft, null) : (null, Changed());
    }

    private IActionResult Changed() => Conflict(new { success = false, code = "draft_changed" });

    private async Task<List<ApplyWarning>> WarningsAsync(string guildId, ServerDesign was, ServerDesign design, List<ApplyStep> steps)
    {
        var list = ServerDesignPlan.Warnings(was, design);
        list.AddRange(await DeletionsAsync(guildId, steps.Where(s => s.Op == "delete").ToList()));
        if (((await BotAsync(guildId)).Permissions & DiscordPermissionBits.Administrator) == 0) list.Add(new("bot_not_admin"));
        return list;
    }

    /// <summary>Qué deja de funcionar en Decatron al borrar esto y cuántas personas pierden cada rol.</summary>
    private async Task<List<ApplyWarning>> DeletionsAsync(string guildId, List<ApplyStep> gone)
    {
        var list = new List<ApplyWarning>();
        var names = gone.ToDictionary(s => s.Key, s => s.Name);
        if (names.Count == 0) return list;
        void Uses(string code, params string?[] ids) { foreach (var id in ids.OfType<string>().Distinct()) if (names.TryGetValue(id, out var name)) list.Add(new("uses_" + code, name)); }

        foreach (var w in await _db.DiscordWelcomeConfigs.AsNoTracking().Where(w => w.GuildId == guildId).ToListAsync())
        {
            // Sin el canal de bienvenida tampoco se da el rol automático (WelcomeHandler).
            if (w.WelcomeEnabled) { Uses(string.IsNullOrEmpty(w.WelcomeAutoRoleId) ? "welcome" : "welcome_role", w.WelcomeChannelId); Uses("autorole", w.WelcomeAutoRoleId); }
            if (w.GoodbyeEnabled) Uses("goodbye", w.GoodbyeChannelId);
        }
        Uses("member_log", (await _db.DiscordMemberLogs.AsNoTracking().Where(l => l.GuildId == guildId).Select(l => l.ChannelId).ToListAsync()).ToArray());
        Uses("live", (await _db.DiscordLiveAlerts.AsNoTracking().Where(a => a.GuildId == guildId && a.Enabled).Select(a => a.DiscordChannelId).ToListAsync()).ToArray());
        foreach (var x in await _db.XpConfigs.AsNoTracking().Where(x => x.GuildId == guildId && x.Enabled).ToListAsync()) Uses("levels", x.LevelupChannelId, x.AchievementChannelId);
        Uses("level_role", (await _db.XpRoles.AsNoTracking().Where(r => r.GuildId == guildId).Select(r => r.DiscordRoleId).ToListAsync()).ToArray());
        var store = await _db.XpStoreItems.AsNoTracking().Where(i => i.GuildId == guildId && i.Enabled).Select(i => new { i.RoleId, i.ChannelId, i.AnnouncementChannelId }).ToListAsync();
        Uses("store", store.SelectMany(i => new[] { i.RoleId, i.ChannelId, i.AnnouncementChannelId }).ToArray());

        if (gone.Any(s => s.Kind == "role"))
            try
            {
                var counts = await _reader.GetRoleCountsAsync(guildId);
                foreach (var s in gone.Where(s => s.Kind == "role")) if (counts.GetValueOrDefault(s.Key) is > 0 and var n) list.Add(new("role_members", s.Name, n));
            }
            catch (DiscordApiException) { /* sin el recuento, la página avisa igual de que el rol se pierde */ }
        return list;
    }

    /// <summary>Sin distinguir mayúsculas ni espacios de más: se pide para pararse a pensar, no para acertar una tecla.</summary>
    private static bool SameName(string? typed, string name)
    {
        static string Plain(string s) => string.Join(' ', s.Normalize().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return string.Equals(Plain(typed ?? ""), Plain(name), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Permisos que le faltan al bot para estos pasos.</summary>
    private async Task<List<string>> BlockedAsync(string guildId, List<ApplyStep> steps)
    {
        var bot = await BotAsync(guildId);
        if (bot.IsAdmin) return new();
        var need = new List<string>();
        if (steps.Any(s => s.Kind == "role" || s.Op == "create" || s.Fields.Any(f => f is "permissions" or "inherits" or "parent")) && (bot.Permissions & DiscordPermissionBits.ManageRoles) == 0) need.Add("MANAGE_ROLES");
        if (steps.Any(s => s.Kind != "role") && (bot.Permissions & DiscordPermissionBits.ManageChannels) == 0) need.Add("MANAGE_CHANNELS");
        return need;
    }

    private async Task<GuildPerson> BotAsync(string guildId) => GuildPerson.From(await _reader.GetGuildAsync(guildId), await _reader.GetRolesAsync(guildId), await _reader.GetBotAsync(guildId));
    private Task<HashSet<string>> LockedAsync(string guildId) => DiscordServerDrafts.LockedAsync(_reader, guildId, HttpContext);
    private static DateTime Utc(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc);
    private static DateTime? Utc(DateTime? d) => d == null ? null : Utc(d.Value);
    private long UserId => DiscordGuildAccess.UserId(User)!.Value;
}

public class ReviewRequest { public int Revision { get; set; } }
public class ApplyRequest : ReviewRequest { public string? Confirm { get; set; } }
public class RebaseRequest : ReviewRequest { public List<string>? Discord { get; set; } }

/// <summary>Lo que comparten el borrador y su aplicación.</summary>
public static class DiscordServerDrafts
{
    public static Task<bool> ApplyingAsync(DecatronDbContext db, string guildId) => db.DiscordServerApplies.AnyAsync(a => a.GuildId == guildId && a.Status == "running");

    public static async Task<ServerDesign> CurrentAsync(IDiscordGuildReader reader, string guildId, bool fresh)
        => ServerDesignRules.FromGuild(await reader.GetGuildAsync(guildId, fresh), await reader.GetRolesAsync(guildId, fresh), await reader.GetChannelsAsync(guildId, fresh));

    public static async Task<HashSet<string>> RequiredAsync(IDiscordGuildReader reader, string guildId) => (await reader.GetGuildAsync(guildId)).RequiredChannels;

    public static async Task<HashSet<string>> LockedAsync(IDiscordGuildReader reader, string guildId, Microsoft.AspNetCore.Http.HttpContext http)
    {
        var guild = await reader.GetGuildAsync(guildId);
        var roles = await reader.GetRolesAsync(guildId);
        var bot = GuildPerson.From(guild, roles, await reader.GetBotAsync(guildId));
        var person = ((GuildAccessResult)http.Items[RequireGuildManagerAttribute.ItemKey]!).Person!;
        return ServerDesignRules.LockedRoles(guild, roles, person.TopPosition, person.IsOwner, bot.TopPosition);
    }
}
