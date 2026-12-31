using Decatron.Core.Helpers;
using Decatron.Core.Interfaces;
using Decatron.Data;
using Decatron.Discord.Models;
using Decatron.Services.DiscordServer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Discord;

/// <summary>
/// Plantillas propias del diseñador (.dev/plans/DISCORD_SERVIDORES_PLAN.md, parte 8). Son de la persona, no del canal ni del servidor: las ve desde
/// cualquiera de sus cuentas unidas y en todos sus servidores. Usarlas solo devuelve qué añadir: ni guarda el borrador ni escribe en Discord.
/// </summary>
[ApiController]
[Route("api/discord")]
[Authorize]
[RequiresModule("module.discord")]
[DiscordErrors]
public class DiscordTemplatesController : ControllerBase
{
    private readonly IDiscordGuildReader _reader;
    private readonly DecatronDbContext _db;

    public DiscordTemplatesController(IDiscordGuildReader reader, DecatronDbContext db) { _reader = reader; _db = db; }

    [HttpGet("templates")]
    public async Task<IActionResult> List()
    {
        var items = await (await MineAsync()).AsNoTracking().OrderByDescending(t => t.UpdatedAt)
            .Select(t => new { t.Id, t.Name, t.Description, t.Categories, t.Channels, t.Roles, code = t.LinkCode }).ToListAsync();
        return Ok(new { success = true, items, limit = await LimitAsync() });
    }

    [HttpPut("templates/{id:long}")]
    public async Task<IActionResult> Rename(long id, [FromBody] TemplateTextRequest request)
    {
        if (Clean(request) is not { } text) return BadRequest(new { success = false, code = "template_name" });
        var now = DateTime.UtcNow;
        return Done(await (await MineAsync()).Where(t => t.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(t => t.Name, text.Name).SetProperty(t => t.Description, text.Description).SetProperty(t => t.UpdatedAt, now)));
    }

    [HttpDelete("templates/{id:long}")]
    public async Task<IActionResult> Delete(long id) => Done(await (await MineAsync()).Where(t => t.Id == id).ExecuteDeleteAsync());

    /// <summary>Crea el enlace o lo cambia por otro: el anterior deja de servir.</summary>
    [HttpPost("templates/{id:long}/link")]
    public async Task<IActionResult> Share(long id)
    {
        var code = DesignTemplates.NewCode();
        return await (await MineAsync()).Where(t => t.Id == id).ExecuteUpdateAsync(s => s.SetProperty(t => t.LinkCode, code)) == 1 ? Ok(new { success = true, code }) : Gone();
    }

    [HttpDelete("templates/{id:long}/link")]
    public async Task<IActionResult> Unshare(long id) => Done(await (await MineAsync()).Where(t => t.Id == id).ExecuteUpdateAsync(s => s.SetProperty(t => t.LinkCode, (string?)null)));

    /// <summary>El servidor como está ahora, para elegir qué entra en la plantilla.</summary>
    [HttpGet("server/{guildId}/templates/source")]
    [RequireGuildManager]
    public async Task<IActionResult> Source(string guildId) => Ok(new { success = true, design = await DiscordServerDrafts.CurrentAsync(_reader, guildId, true) });

    /// <summary>Guarda lo elegido del borrador (con su revisión) o del servidor. El contenido se lee aquí: de la página solo llegan las claves.</summary>
    [HttpPost("server/{guildId}/templates")]
    [RequireGuildManager]
    [RequestSizeLimit(100_000)]
    public async Task<IActionResult> Save(string guildId, [FromBody] SaveTemplateRequest request)
    {
        if (Clean(request) is not { } text) return BadRequest(new { success = false, code = "template_name" });
        ServerDesign from;
        if (request.Revision is { } revision)
        {
            var draft = await _db.DiscordServerDrafts.AsNoTracking().FirstOrDefaultAsync(d => d.GuildId == guildId);
            if (draft == null) return Refuse("no_draft");
            if (draft.Revision != revision) return Refuse("draft_changed");
            from = ServerDesign.Parse(draft.Design);
        }
        else from = await DiscordServerDrafts.CurrentAsync(_reader, guildId, true);
        if (DesignTemplates.Extract(from, (request.Keys ?? new()).ToHashSet(), out var error) is not { } design) return Refuse(error!);

        var mine = await MineAsync();
        DiscordDesignTemplate? row;
        if (request.Replace is { } id)
        {
            row = await mine.FirstOrDefaultAsync(t => t.Id == id);
            if (row == null) return Gone();
        }
        else
        {
            if (await mine.CountAsync() >= await LimitAsync()) return Refuse("template_limit");
            _db.DiscordDesignTemplates.Add(row = new DiscordDesignTemplate { UserId = UserId });
        }
        (row.Name, row.Description, row.Design, row.UpdatedAt) = (text.Name, text.Description, design.ToJson(), DateTime.UtcNow);
        (row.Categories, row.Channels, row.Roles) = (design.Categories.Count(c => c.Key != ServerDesign.Loose), design.Categories.Sum(c => c.Channels.Count), design.Roles.Count - 1);
        await _db.SaveChangesAsync();
        return Ok(new { success = true, id = row.Id });
    }

    /// <summary>Lo que añadiría una plantilla propia (id) o recibida (code) al borrador guardado o, si no hay, al servidor. problem: por qué no se podría añadir.</summary>
    [HttpGet("server/{guildId}/templates/preview")]
    [RequireGuildManager]
    public async Task<IActionResult> Preview(string guildId, [FromQuery] long? id, [FromQuery] string? code)
    {
        var mine = await MineAsync();
        var row = id != null ? await mine.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id)
            : string.IsNullOrEmpty(code) ? null : await _db.DiscordDesignTemplates.AsNoTracking().FirstOrDefaultAsync(t => t.LinkCode == code);
        if (row == null) return Gone();
        var own = id != null || await mine.AnyAsync(t => t.Id == row.Id);

        var draft = await _db.DiscordServerDrafts.AsNoTracking().FirstOrDefaultAsync(d => d.GuildId == guildId);
        var start = draft != null ? ServerDesign.Parse(draft.Base) : await DiscordServerDrafts.CurrentAsync(_reader, guildId, false);
        var design = draft != null ? ServerDesign.Parse(draft.Design) : start;
        var plan = DesignTemplates.For(ServerDesign.Parse(row.Design), design, own);
        var problem = ServerDesignRules.Validate(start, plan.AddTo(design), await DiscordServerDrafts.LockedAsync(_reader, guildId, HttpContext), await DiscordServerDrafts.RequiredAsync(_reader, guildId));
        return Ok(new
        {
            success = true, name = row.Name, description = row.Description, own, problem = problem?.Code,
            categories = plan.Categories, loose = plan.Loose, roles = plan.Roles, reused = plan.Reused, delicate = plan.Delicate, adminRemoved = plan.AdminRemoved
        });
    }

    /// <summary>Las de la persona, desde cualquiera de sus cuentas unidas.</summary>
    private async Task<IQueryable<DiscordDesignTemplate>> MineAsync()
    {
        var user = UserId;
        var account = await _db.Users.Where(u => u.Id == user).Select(u => u.AccountId).FirstOrDefaultAsync();
        var ids = account == null ? new List<long>() : await _db.Users.Where(u => u.AccountId == account).Select(u => u.Id).ToListAsync();
        if (!ids.Contains(user)) ids.Add(user);
        return _db.DiscordDesignTemplates.Where(t => ids.Contains(t.UserId));
    }

    private async Task<int> LimitAsync() => DesignTemplateTierLimits.ForTier(await TierResolver.GetEffectiveTierAsync(_db, UserId));

    private static (string Name, string? Description)? Clean(TemplateTextRequest? r)
    {
        string name = r?.Name?.Trim() ?? "", description = r?.Description?.Trim() ?? "";
        return name.Length is 0 or > DesignTemplates.MaxName || description.Length > DesignTemplates.MaxDescription ? null : (name, description.Length == 0 ? null : description);
    }

    private IActionResult Done(int rows) => rows == 1 ? Ok(new { success = true }) : Gone();
    private IActionResult Gone() => NotFound(new { success = false, code = "template_gone" });
    private IActionResult Refuse(string code) => Conflict(new { success = false, code });
    private long UserId => DiscordGuildAccess.UserId(User)!.Value;
}

public class TemplateTextRequest
{
    public string? Name { get; set; }
    public string? Description { get; set; }
}

public class SaveTemplateRequest : TemplateTextRequest
{
    /// <summary>Revisión del borrador del que se guarda; sin ella, se guarda del servidor.</summary>
    public int? Revision { get; set; }
    public List<string>? Keys { get; set; }
    /// <summary>Plantilla propia que se sustituye, conservando su enlace.</summary>
    public long? Replace { get; set; }
}
