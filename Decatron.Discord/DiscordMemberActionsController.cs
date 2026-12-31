using Decatron.Data;
using Decatron.Discord.Models;
using Decatron.Services.DiscordServer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Discord;

/// <summary>Acciones sobre miembros de un servidor (.dev/plans/DISCORD_SERVIDORES_PLAN.md, parte 7): se piden aquí, las hace DiscordMemberActionWorker y quedan en el historial.</summary>
[ApiController]
[Route("api/discord/server/{guildId}/members/actions")]
[Authorize]
[Decatron.Core.Interfaces.RequiresModule("module.discord")]
[RequireGuildManager]
[DiscordErrors]
public class DiscordMemberActionsController : ControllerBase
{
    private const int PageSize = 20;
    private static readonly Dictionary<string, string> Undoes = new() { ["role_add"] = "role_remove", ["role_remove"] = "role_add", ["timeout"] = "untimeout", ["ban"] = "unban" };

    private readonly IDiscordGuildReader _reader;
    private readonly DecatronDbContext _db;
    private readonly DiscordMemberActionQueue _queue;
    private readonly IDiscordMemberWriter _writer;

    public DiscordMemberActionsController(IDiscordGuildReader reader, DecatronDbContext db, DiscordMemberActionQueue queue, IDiscordMemberWriter writer) { _reader = reader; _db = db; _queue = queue; _writer = writer; }

    /// <summary>Historial, de lo más reciente a lo más antiguo. before: id desde el que seguir.</summary>
    [HttpGet("")]
    public async Task<IActionResult> History(string guildId, [FromQuery] long? before = null)
    {
        var rows = await _db.DiscordMemberActions.AsNoTracking().Where(a => a.GuildId == guildId && (before == null || a.Id < before)).OrderByDescending(a => a.Id).Take(PageSize + 1).ToListAsync();
        var page = rows.Take(PageSize).ToList();
        var undone = await UndoneAsync(page.Select(a => a.Id).ToList());
        return Ok(new { success = true, more = rows.Count > PageSize, items = page.Select(a => View(a, undone.Contains(a.Id), 3)) });
    }

    /// <summary>Canal donde se publican las acciones; sin channelId, está apagado.</summary>
    [HttpGet("log")]
    public async Task<IActionResult> Log(string guildId)
    {
        var log = await _db.DiscordMemberLogs.AsNoTracking().FirstOrDefaultAsync(l => l.GuildId == guildId);
        return Ok(new { success = true, log?.ChannelId, everything = log?.Everything == true });
    }

    /// <summary>Elige el canal (o lo apaga, sin channelId). Al cambiarlo se publica un mensaje: así se comprueba que el bot puede escribir ahí.</summary>
    [HttpPut("log")]
    public async Task<IActionResult> SetLog(string guildId, [FromBody] MemberLogRequest r)
    {
        var rows = _db.DiscordMemberLogs.Where(l => l.GuildId == guildId);
        if (string.IsNullOrEmpty(r?.ChannelId)) { await rows.ExecuteDeleteAsync(); return Ok(new { success = true }); }
        var channel = (await _reader.GetChannelsAsync(guildId, true)).FirstOrDefault(c => c.Id == r.ChannelId && c.Type is (0 or 5));
        if (channel == null) return Bad("log_channel");
        if (!channel.Private && !r.ConfirmPublic) return Bad("log_public");

        var user = DiscordGuildAccess.UserId(User)!.Value;
        var lang = r.Lang == "en" ? "en" : "es";
        var log = await rows.FirstOrDefaultAsync();
        if (log?.ChannelId != channel.Id)
        {
            try { await _writer.PostAsync(channel.Id, DiscordMemberLogText.Welcome(await NameAsync(user), lang == "en")); }
            catch (DiscordApiException ex) when (ex.Status is 403 or 404) { return Conflict(new { success = false, code = "log_no_access" }); }
        }
        if (log == null) _db.DiscordMemberLogs.Add(log = new DiscordMemberLog { GuildId = guildId });
        (log.ChannelId, log.Everything, log.Lang, log.UpdatedByUserId, log.UpdatedAt) = (channel.Id, r.Everything, lang, user, DateTime.UtcNow);
        await _db.SaveChangesAsync();
        return Ok(new { success = true });
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> One(string guildId, long id)
    {
        var a = await _db.DiscordMemberActions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.GuildId == guildId);
        return a == null ? NotFound(new { success = false, code = "not_found" }) : Ok(new { success = true, item = View(a, (await UndoneAsync(new() { id })).Contains(id), int.MaxValue) });
    }

    [HttpPost("")]
    public async Task<IActionResult> Start(string guildId, [FromBody] MemberActionRequest r)
    {
        var ids = (r?.Members ?? new()).Where(x => ulong.TryParse(x, out _)).Distinct().ToList();
        if (r == null || !DiscordMemberRules.Needs.ContainsKey(r.Action ?? "") || ids.Count == 0) return Bad("invalid");
        if (ids.Count > DiscordMemberRules.MaxTargets) return Bad("too_many");
        var reason = string.IsNullOrWhiteSpace(r.Reason) ? null : r.Reason.Trim();
        if (reason?.Length > DiscordMemberRules.MaxReason) return Bad("reason_long");

        var p = new MemberActionParams();
        switch (r.Action)
        {
            case "role_add" or "role_remove": p.RoleId = r.RoleId; break;
            case "nick":
                p.Nick = string.IsNullOrWhiteSpace(r.Nick) ? null : r.Nick.Trim();
                if (ids.Count > 1) return Bad("nick_one");
                if (p.Nick?.Length > DiscordMemberRules.MaxNick) return Bad("nick_long");
                break;
            case "timeout":
                if (r.Minutes is not (>= 1 and <= DiscordMemberRules.MaxMinutes)) return Bad("minutes");
                // Unos segundos menos en el máximo: Discord rechaza lo que pase de 28 días según su reloj.
                p.Minutes = r.Minutes.Value;
                p.Until = DateTimeOffset.UtcNow.AddMinutes(r.Minutes.Value).AddSeconds(r.Minutes == DiscordMemberRules.MaxMinutes ? -30 : 0);
                break;
            case "kick" or "ban":
                if (ids.Count > 1 && r.Confirm != ids.Count) return Bad("confirm_count"); // con varias personas se escribe cuántas son
                if (r.Action == "ban" && r.DeleteDays is not (0 or 1 or 7)) return Bad("delete_days");
                p.DeleteDays = r.Action == "ban" ? r.DeleteDays : 0;
                break;
        }
        if (r.Action is "timeout" or "kick" or "ban") (p.Notify, p.Lang) = (r.Notify, r.Lang == "en" ? "en" : "es");
        var known = r.Action == "unban" ? new() : (await _reader.GetMembersAsync(guildId)).Items.Where(m => ids.Contains(m.Id)).ToDictionary(m => m.Id, m => m.DisplayName);
        if (r.Action == "unban")
        {
            try { known = (await _reader.GetBansAsync(guildId)).Items.Where(b => ids.Contains(b.Id)).ToDictionary(b => b.Id, b => b.Name); }
            catch (DiscordApiException ex) when (ex.Status == 403) { return Conflict(new { success = false, code = "bot_permission" }); }
        }
        return await CreateAsync(guildId, r.Action!, p, reason, ids.Select(x => new MemberActionTarget { Id = x, Name = known.GetValueOrDefault(x, x) }).ToList(), null);
    }

    /// <summary>Deshace un cambio de rol, un silencio o un veto, solo en las personas en las que cambió algo.</summary>
    [HttpPost("{id:long}/undo")]
    public async Task<IActionResult> Undo(string guildId, long id)
    {
        var a = await _db.DiscordMemberActions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.GuildId == guildId);
        if (a == null) return NotFound(new { success = false, code = "not_found" });
        if (!CanUndo(a, (await UndoneAsync(new() { id })).Contains(id))) return Conflict(new { success = false, code = "cannot_undo" });
        var was = DiscordMemberRules.Parse<MemberActionParams>(a.Params);
        var targets = DiscordMemberRules.Parse<List<MemberActionTarget>>(a.Targets).Where(t => t.Status == "ok").Select(t => new MemberActionTarget { Id = t.Id, Name = t.Name }).ToList();
        return await CreateAsync(guildId, Undoes[a.Action], new MemberActionParams { RoleId = was.RoleId, Until = was.Until }, null, targets, a.Id);
    }

    private async Task<IActionResult> CreateAsync(string guildId, string action, MemberActionParams p, string? reason, List<MemberActionTarget> targets, long? undoOf)
    {
        // Lo que ya se sabe que no se puede se dice ahora; persona por persona lo comprueba quien lo hace.
        var person = ((GuildAccessResult)HttpContext.Items[RequireGuildManagerAttribute.ItemKey]!).Person!;
        var guild = await _reader.GetGuildAsync(guildId);
        var roles = await _reader.GetRolesAsync(guildId, true);
        var bot = GuildPerson.From(guild, roles, await _reader.GetBotAsync(guildId, true));
        var need = DiscordMemberRules.Needs[action];
        if (!DiscordMemberRules.Can(person, need)) return Conflict(new { success = false, code = "your_permission" });
        if (!DiscordMemberRules.Can(bot, need)) return Conflict(new { success = false, code = "bot_permission" });
        if (action is "role_add" or "role_remove")
        {
            var role = roles.FirstOrDefault(x => x.Id == p.RoleId);
            if (DiscordMemberRules.RoleError(guild, role, person, bot, action == "role_add") is { } no) return Conflict(new { success = false, code = no });
            p.RoleName = role!.Name;
        }

        var user = DiscordGuildAccess.UserId(User)!.Value;
        var name = await NameAsync(user);
        var job = new DiscordMemberAction
        {
            GuildId = guildId, UserId = user, ChannelOwnerId = DiscordGuildAccess.ChannelOwnerId(HttpContext) ?? user, UserName = name.Length > 100 ? name[..100] : name,
            Action = action, Params = DiscordMemberRules.ToJson(p), Reason = reason, Targets = DiscordMemberRules.ToJson(targets), UndoOf = undoOf
        };
        if (await _db.DiscordMemberActions.AnyAsync(a => a.GuildId == guildId && a.Status == "running")) return Conflict(new { success = false, code = "action_running" });
        _db.DiscordMemberActions.Add(job);
        try { await _db.SaveChangesAsync(); }
        catch (DbUpdateException) { return Conflict(new { success = false, code = "action_running" }); } // otra persona empezó una, o deshizo esta, en el mismo momento
        _queue.Add(job.Id);
        return Ok(new { success = true, id = job.Id });
    }

    private async Task<string> NameAsync(long user) => await _db.Users.Where(u => u.Id == user).Select(u => u.DisplayName ?? u.Login).FirstOrDefaultAsync() ?? user.ToString();

    private async Task<HashSet<long>> UndoneAsync(List<long> ids) => (await _db.DiscordMemberActions.Where(a => a.UndoOf != null && ids.Contains(a.UndoOf.Value)).Select(a => a.UndoOf!.Value).ToListAsync()).ToHashSet();

    private static bool CanUndo(DiscordMemberAction a, bool undone)
        => !undone && a.UndoOf == null && a.Status != "running" && Undoes.ContainsKey(a.Action) && DiscordMemberRules.Parse<List<MemberActionTarget>>(a.Targets).Any(t => t.Status == "ok")
            && !(a.Action == "timeout" && DiscordMemberRules.Parse<MemberActionParams>(a.Params).Until <= DateTimeOffset.UtcNow); // ya terminó solo

    private object View(DiscordMemberAction a, bool undone, int show)
    {
        var p = DiscordMemberRules.Parse<MemberActionParams>(a.Params);
        var targets = DiscordMemberRules.Parse<List<MemberActionTarget>>(a.Targets);
        var edit = ((GuildAccessResult)HttpContext.Items[RequireGuildManagerAttribute.ItemKey]!).CanEdit;
        return new
        {
            a.Id, a.Action, a.UserName, a.Reason, a.Status, a.UndoOf, undone, canUndo = edit && CanUndo(a, undone), role = p.RoleName, p.Nick, p.Until, p.DeleteDays, p.LogFailed, createdAt = Utc(a.CreatedAt), finishedAt = Utc(a.FinishedAt),
            total = targets.Count, done = targets.Count(t => t.Status is "ok" or "same"), left = targets.Count(t => t.Status == "pending"), targets = targets.Take(show)
        };
    }

    private IActionResult Bad(string code) => BadRequest(new { success = false, code });
    private static DateTime? Utc(DateTime? d) => d == null ? null : DateTime.SpecifyKind(d.Value, DateTimeKind.Utc);
}

public class MemberLogRequest
{
    public string? ChannelId { get; set; }
    /// <summary>También roles y apodos.</summary>
    public bool Everything { get; set; }
    /// <summary>La persona sabe que ese canal lo ve todo el mundo.</summary>
    public bool ConfirmPublic { get; set; }
    public string? Lang { get; set; }
}

public class MemberActionRequest
{
    public string? Action { get; set; }
    public List<string>? Members { get; set; }
    public string? RoleId { get; set; }
    public string? Nick { get; set; }
    public int? Minutes { get; set; }
    public string? Reason { get; set; }
    /// <summary>Al vetar: 0, 1 o 7.</summary>
    public int DeleteDays { get; set; }
    /// <summary>Al expulsar o vetar a varias personas: cuántas son.</summary>
    public int? Confirm { get; set; }
    /// <summary>Avisar por mensaje directo (al silenciar, expulsar o vetar).</summary>
    public bool Notify { get; set; }
    public string? Lang { get; set; }
}
