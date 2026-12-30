using Decatron.Data;
using Decatron.Discord.Models;
using Decatron.Services.DiscordServer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Discord;

/// <summary>Borrador del diseñador de servidores (.dev/plans/DISCORD_SERVIDORES_PLAN.md, parte 2). Se guarda en Decatron; no escribe en Discord.</summary>
[ApiController]
[Route("api/discord/server/{guildId}/draft")]
[Authorize]
[Decatron.Core.Interfaces.RequiresModule("module.discord")]
[RequireGuildManager]
[DiscordErrors]
public class DiscordServerDraftController : ControllerBase
{
    private readonly IDiscordGuildReader _reader;
    private readonly DecatronDbContext _db;

    public DiscordServerDraftController(IDiscordGuildReader reader, DecatronDbContext db) { _reader = reader; _db = db; }

    [HttpGet("")]
    public async Task<IActionResult> Get(string guildId)
    {
        var draft = await _db.DiscordServerDrafts.AsNoTracking().FirstOrDefaultAsync(d => d.GuildId == guildId);
        return draft == null ? Ok(new { success = true, exists = false }) : await ViewAsync(draft);
    }

    /// <summary>Empieza un borrador con el servidor tal como está ahora. Si ya hay uno, lo devuelve sin tocarlo.</summary>
    [HttpPost("")]
    public async Task<IActionResult> Start(string guildId)
    {
        var draft = await _db.DiscordServerDrafts.AsNoTracking().FirstOrDefaultAsync(d => d.GuildId == guildId);
        if (draft != null) return await ViewAsync(draft);

        var now = await CurrentAsync(guildId, true);
        draft = new DiscordServerDraft { GuildId = guildId, Base = now.ToJson(), Design = now.ToJson(), UpdatedByUserId = UserId };
        _db.DiscordServerDrafts.Add(draft);
        try { await _db.SaveChangesAsync(); }
        catch (DbUpdateException) // otra persona lo empezó en el mismo momento
        {
            _db.ChangeTracker.Clear();
            draft = await _db.DiscordServerDrafts.AsNoTracking().FirstAsync(d => d.GuildId == guildId);
        }
        return await ViewAsync(draft);
    }

    /// <summary>Guarda el diseño. revision es la que se estaba editando: si otra persona guardó después, no se pisa su trabajo.</summary>
    [HttpPut("")]
    [RequestSizeLimit(ServerDesignRules.MaxBytes)]
    public async Task<IActionResult> Save(string guildId, [FromBody] SaveDraftRequest request)
    {
        if (request?.Design == null) return BadRequest(new { success = false, code = "invalid" });
        var draft = await _db.DiscordServerDrafts.AsNoTracking().FirstOrDefaultAsync(d => d.GuildId == guildId);
        if (draft == null) return NotFound(new { success = false, code = "no_draft" });
        if (draft.Revision != request.Revision) return Conflict(new { success = false, code = "draft_changed" });

        if (ServerDesignRules.Validate(ServerDesign.Parse(draft.Base), request.Design, await LockedAsync(guildId)) is { } error)
            return BadRequest(new { success = false, code = error.Code, key = error.Key });

        var json = request.Design.ToJson();
        var (user, now) = (UserId, DateTime.UtcNow);
        var saved = await _db.DiscordServerDrafts.Where(d => d.Id == draft.Id && d.Revision == request.Revision).ExecuteUpdateAsync(s => s
            .SetProperty(d => d.Design, json).SetProperty(d => d.Revision, d => d.Revision + 1).SetProperty(d => d.UpdatedByUserId, user).SetProperty(d => d.UpdatedAt, now));
        return saved == 1 ? Ok(new { success = true, revision = request.Revision + 1 }) : Conflict(new { success = false, code = "draft_changed" });
    }

    [HttpDelete("")]
    public async Task<IActionResult> Discard(string guildId)
    {
        await _db.DiscordServerDrafts.Where(d => d.GuildId == guildId).ExecuteDeleteAsync();
        return Ok(new { success = true });
    }

    private async Task<IActionResult> ViewAsync(DiscordServerDraft draft)
    {
        var start = ServerDesign.Parse(draft.Base);
        var by = await _db.Users.Where(u => u.Id == draft.UpdatedByUserId).Select(u => u.DisplayName ?? u.Login).FirstOrDefaultAsync();
        return Ok(new
        {
            success = true, exists = true, revision = draft.Revision, @base = start, design = ServerDesign.Parse(draft.Design), locked = await LockedAsync(draft.GuildId),
            outdated = (await CurrentAsync(draft.GuildId, false)).ToJson() != start.ToJson(), // alguien cambió el servidor en Discord después de empezar
            updatedBy = by, updatedAt = DateTime.SpecifyKind(draft.UpdatedAt, DateTimeKind.Utc)
        });
    }

    private async Task<ServerDesign> CurrentAsync(string guildId, bool fresh)
        => ServerDesignRules.FromGuild(await _reader.GetGuildAsync(guildId, fresh), await _reader.GetRolesAsync(guildId, fresh), await _reader.GetChannelsAsync(guildId, fresh));

    private async Task<HashSet<string>> LockedAsync(string guildId)
    {
        var guild = await _reader.GetGuildAsync(guildId);
        var roles = await _reader.GetRolesAsync(guildId);
        var bot = GuildPerson.From(guild, roles, await _reader.GetBotAsync(guildId));
        var person = ((GuildAccessResult)HttpContext.Items[RequireGuildManagerAttribute.ItemKey]!).Person!;
        return ServerDesignRules.LockedRoles(guild, roles, person.TopPosition, person.IsOwner, bot.TopPosition);
    }

    private long UserId => DiscordGuildAccess.UserId(User)!.Value;
}

public class SaveDraftRequest
{
    public int Revision { get; set; }
    public ServerDesign? Design { get; set; }
}
