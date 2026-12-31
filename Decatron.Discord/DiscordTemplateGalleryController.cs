using Decatron.Core.Interfaces;
using Decatron.Data;
using Decatron.Discord.Models;
using Decatron.Services.DiscordServer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Discord;

/// <summary>Galería de plantillas de Discord (.dev/plans/DISCORD_SERVIDORES_PLAN.md, parte 8B): ver las aprobadas, enviar la propia a revisión, retirarla y reportar.</summary>
[ApiController]
[Route("api/discord/templates")]
[Authorize]
[RequiresModule("module.discord")]
public class DiscordTemplateGalleryController : ControllerBase
{
    public const int PageSize = 12, MaxDetail = 500;
    private static readonly HashSet<string> Reasons = new() { "offensive", "misleading", "copied", "other" };
    private readonly DecatronDbContext _db;
    private readonly TemplateGalleryNotifier _gallery;

    public DiscordTemplateGalleryController(DecatronDbContext db, TemplateGalleryNotifier gallery) { _db = db; _gallery = gallery; }

    [HttpGet("gallery")]
    public async Task<IActionResult> List([FromQuery] string? q = null, [FromQuery] string? sort = null, [FromQuery] int page = 1)
    {
        var mine = await DiscordTemplateOwner.IdsAsync(_db, UserId);
        var rows = from p in _db.DiscordTemplatePublications.AsNoTracking()
                   where p.Status == DiscordTemplatePublication.Approved
                   join u in _db.Users on p.UserId equals u.Id
                   select new { p, Author = u.DisplayName ?? u.Login, Uses = _db.DiscordTemplateUses.Count(x => x.TemplateId == p.TemplateId) };
        q = q?.Trim();
        if (!string.IsNullOrEmpty(q))
        {
            var like = "%" + (q.Length > 60 ? q[..60] : q).Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            rows = rows.Where(x => EF.Functions.ILike(x.p.Name, like, "\\") || EF.Functions.ILike(x.p.Description ?? "", like, "\\") || EF.Functions.ILike(x.Author, like, "\\"));
        }
        rows = sort == "recent" ? rows.OrderByDescending(x => x.p.ReviewedAt).ThenByDescending(x => x.p.Id) : rows.OrderByDescending(x => x.Uses).ThenByDescending(x => x.p.ReviewedAt).ThenByDescending(x => x.p.Id);
        var items = await rows.Skip((Math.Clamp(page, 1, 1000) - 1) * PageSize).Take(PageSize + 1)
            .Select(x => new { id = x.p.TemplateId, x.p.Name, x.p.Description, x.p.Categories, x.p.Channels, x.p.Roles, x.Author, x.Uses, mine = mine.Contains(x.p.UserId) }).ToListAsync();
        return Ok(new { success = true, items = items.Take(PageSize), more = items.Count > PageSize });
    }

    /// <summary>Se añadió a un borrador. Cuenta una vez por persona y no cuenta al autor.</summary>
    [HttpPost("gallery/{id:long}/use")]
    public async Task<IActionResult> Use(long id)
    {
        if (await LiveAsync(id) is not { } live) return Gone();
        var me = await DiscordTemplateOwner.IdsAsync(_db, UserId);
        if (!me.Contains(live.UserId) && !await _db.DiscordTemplateUses.AnyAsync(x => x.TemplateId == id && me.Contains(x.UserId)))
        {
            _db.DiscordTemplateUses.Add(new DiscordTemplateUse { TemplateId = id, UserId = UserId });
            await SaveOnceAsync();
        }
        return Ok(new { success = true });
    }

    [HttpPost("gallery/{id:long}/report")]
    public async Task<IActionResult> Report(long id, [FromBody] TemplateReportRequest request)
    {
        var detail = request?.Detail?.Trim() ?? "";
        if (request?.Reason == null || !Reasons.Contains(request.Reason) || detail.Length > MaxDetail || (request.Reason == "other" && detail.Length == 0)) return BadRequest(new { success = false, code = "report_reason" });
        if (await LiveAsync(id) is not { } live) return Gone();
        var me = await DiscordTemplateOwner.IdsAsync(_db, UserId);
        if (me.Contains(live.UserId)) return Conflict(new { success = false, code = "report_own" });
        if (await _db.DiscordTemplateReports.AnyAsync(x => x.TemplateId == id && me.Contains(x.UserId))) return Ok(new { success = true });
        var first = !await _db.DiscordTemplateReports.AnyAsync(x => x.TemplateId == id);
        _db.DiscordTemplateReports.Add(new DiscordTemplateReport { TemplateId = id, UserId = UserId, Reason = request.Reason, Detail = detail.Length == 0 ? null : detail });
        if (await SaveOnceAsync() && first) _gallery.Reported(live.Name);
        return Ok(new { success = true });
    }

    /// <summary>Envía la plantilla a revisión para que salga en la galería.</summary>
    [HttpPost("{id:long}/public")]
    public async Task<IActionResult> Publish(long id)
    {
        if (!await (await DiscordTemplateOwner.MineAsync(_db, UserId)).AnyAsync(t => t.Id == id)) return Gone();
        try { await _gallery.SubmitAsync(_db, id); }
        catch (DbUpdateException) { _db.ChangeTracker.Clear(); } // doble pulsación: ya hay un envío
        return Ok(new { success = true });
    }

    /// <summary>La quita de la galería y anula lo que esté en revisión.</summary>
    [HttpDelete("{id:long}/public")]
    public async Task<IActionResult> Withdraw(long id)
    {
        if (!await (await DiscordTemplateOwner.MineAsync(_db, UserId)).AnyAsync(t => t.Id == id)) return Gone();
        await _db.DiscordTemplatePublications.Where(p => p.TemplateId == id).ExecuteDeleteAsync();
        await _db.DiscordTemplateReports.Where(r => r.TemplateId == id).ExecuteDeleteAsync();
        return Ok(new { success = true });
    }

    private Task<DiscordTemplatePublication?> LiveAsync(long id) => _db.DiscordTemplatePublications.AsNoTracking().FirstOrDefaultAsync(p => p.TemplateId == id && p.Status == DiscordTemplatePublication.Approved);
    private async Task<bool> SaveOnceAsync()
    {
        try { await _db.SaveChangesAsync(); return true; }
        catch (DbUpdateException) { _db.ChangeTracker.Clear(); return false; } // la misma persona lo hizo a la vez, o la plantilla se borró
    }
    private IActionResult Gone() => NotFound(new { success = false, code = "template_gone" });
    private long UserId => DiscordGuildAccess.UserId(User)!.Value;
}

public class TemplateReportRequest
{
    public string? Reason { get; set; }
    public string? Detail { get; set; }
}
