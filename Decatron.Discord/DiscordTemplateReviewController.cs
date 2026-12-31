using Decatron.Attributes;
using Decatron.Data;
using Decatron.Discord.Models;
using Decatron.Services.DiscordServer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Discord;

/// <summary>Revisión de la galería de plantillas de Discord: aprobar o rechazar envíos, atender reportes y retirar publicadas.</summary>
[ApiController]
[Route("api/admin/discord-templates")]
[Authorize]
[RequireSystemOwner]
public class DiscordTemplateReviewController : ControllerBase
{
    private const int Max = 100, MaxNote = 300;
    private readonly DecatronDbContext _db;
    public DiscordTemplateReviewController(DecatronDbContext db) => _db = db;

    /// <summary>view: pending (por revisar), reported (publicadas con reportes) o live (todas las publicadas).</summary>
    [HttpGet("")]
    public async Task<IActionResult> List([FromQuery] string view = "pending")
    {
        var status = view == "pending" ? DiscordTemplatePublication.Pending : DiscordTemplatePublication.Approved;
        var query = _db.DiscordTemplatePublications.AsNoTracking().Where(p => p.Status == status);
        if (view == "reported") query = query.Where(p => _db.DiscordTemplateReports.Any(r => r.TemplateId == p.TemplateId));
        var rows = await (view == "pending" ? query.OrderBy(p => p.CreatedAt) : query.OrderByDescending(p => p.ReviewedAt)).Take(Max).ToListAsync();
        List<long> templates = rows.Select(p => p.TemplateId).ToList(), users = rows.Select(p => p.UserId).ToList();
        var authors = await _db.Users.Where(u => users.Contains(u.Id)).Select(u => new { u.Id, Name = u.DisplayName ?? u.Login }).ToDictionaryAsync(u => u.Id, u => u.Name);
        var reports = (await (from r in _db.DiscordTemplateReports where templates.Contains(r.TemplateId) join u in _db.Users on r.UserId equals u.Id into us from u in us.DefaultIfEmpty()
                              orderby r.CreatedAt select new { r.TemplateId, r.Reason, r.Detail, r.CreatedAt, By = u == null ? null : u.DisplayName ?? u.Login }).ToListAsync()).ToLookup(r => r.TemplateId);
        var live = (await _db.DiscordTemplatePublications.Where(p => templates.Contains(p.TemplateId) && p.Status == DiscordTemplatePublication.Approved).Select(p => p.TemplateId).ToListAsync()).ToHashSet();
        var empty = new ServerDesign { Community = true, Roles = { new DesignRole { Key = DesignTemplates.Everyone, Name = "@everyone" } }, Categories = { new DesignCategory { Key = ServerDesign.Loose } } };
        return Ok(new
        {
            success = true, counts = new { pending = await _db.DiscordTemplatePublications.CountAsync(p => p.Status == DiscordTemplatePublication.Pending), reported = await _db.DiscordTemplateReports.Select(r => r.TemplateId).Distinct().CountAsync() },
            items = rows.Select(p =>
            {
                var plan = DesignTemplates.For(ServerDesign.Parse(p.Design), empty, false); // tal como le llegaría a otra persona
                return new
                {
                    p.Id, p.Name, p.Description, author = authors.GetValueOrDefault(p.UserId), createdAt = DateTime.SpecifyKind(p.CreatedAt, DateTimeKind.Utc), update = p.Status == DiscordTemplatePublication.Pending && live.Contains(p.TemplateId),
                    categories = plan.Categories, loose = plan.Loose, roles = plan.Roles, delicate = plan.Delicate, adminRemoved = plan.AdminRemoved,
                    reports = reports[p.TemplateId].Select(r => new { r.Reason, r.Detail, r.By, createdAt = DateTime.SpecifyKind(r.CreatedAt, DateTimeKind.Utc) })
                };
            })
        });
    }

    /// <summary>Aprueba exactamente la copia que se vio: si el autor la cambió entretanto, su id ya no existe.</summary>
    [HttpPost("{id:long}/approve")]
    public async Task<IActionResult> Approve(long id)
    {
        var next = await _db.DiscordTemplatePublications.FirstOrDefaultAsync(p => p.Id == id && p.Status == DiscordTemplatePublication.Pending);
        if (next == null) return Changed();
        var live = await _db.DiscordTemplatePublications.FirstOrDefaultAsync(p => p.TemplateId == next.TemplateId && p.Status == DiscordTemplatePublication.Approved);
        if (live == null) (next.Status, next.ReviewedAt) = (DiscordTemplatePublication.Approved, DateTime.UtcNow);
        else
        {
            (live.Name, live.Description, live.Design, live.Categories, live.Channels, live.Roles) = (next.Name, next.Description, next.Design, next.Categories, next.Channels, next.Roles);
            _db.DiscordTemplatePublications.Remove(next); // conserva su fecha: editar no la sube en «Recientes»
        }
        return await SaveAsync();
    }

    [HttpPost("{id:long}/reject")]
    public Task<IActionResult> Reject(long id, [FromBody] TemplateReviewRequest request) => CloseAsync(id, DiscordTemplatePublication.Pending, DiscordTemplatePublication.Rejected, request);

    /// <summary>La saca de la galería. Quien ya la usó no pierde nada.</summary>
    [HttpPost("{id:long}/remove")]
    public Task<IActionResult> Remove(long id, [FromBody] TemplateReviewRequest request) => CloseAsync(id, DiscordTemplatePublication.Approved, DiscordTemplatePublication.Removed, request);

    /// <summary>Descarta los reportes y la deja publicada.</summary>
    [HttpPost("{id:long}/dismiss")]
    public async Task<IActionResult> Dismiss(long id)
    {
        var template = await _db.DiscordTemplatePublications.Where(p => p.Id == id && p.Status == DiscordTemplatePublication.Approved).Select(p => (long?)p.TemplateId).FirstOrDefaultAsync();
        if (template == null) return Changed();
        await _db.DiscordTemplateReports.Where(r => r.TemplateId == template).ExecuteDeleteAsync();
        return Ok(new { success = true });
    }

    private async Task<IActionResult> CloseAsync(long id, string from, string to, TemplateReviewRequest? request)
    {
        var note = request?.Note?.Trim() ?? "";
        if (note.Length is 0 or > MaxNote) return BadRequest(new { success = false, code = "review_note" }); // el autor tiene que saber por qué
        var row = await _db.DiscordTemplatePublications.FirstOrDefaultAsync(p => p.Id == id && p.Status == from);
        if (row == null) return Changed();
        _db.DiscordTemplatePublications.RemoveRange(await _db.DiscordTemplatePublications.Where(p => p.TemplateId == row.TemplateId && p.Status == to).ToListAsync());
        if (to == DiscordTemplatePublication.Removed) _db.DiscordTemplateReports.RemoveRange(await _db.DiscordTemplateReports.Where(r => r.TemplateId == row.TemplateId).ToListAsync());
        (row.Status, row.Note, row.ReviewedAt) = (to, note, DateTime.UtcNow);
        return await SaveAsync();
    }

    private async Task<IActionResult> SaveAsync()
    {
        try { await _db.SaveChangesAsync(); return Ok(new { success = true }); }
        catch (DbUpdateException) { _db.ChangeTracker.Clear(); return Changed(); } // el autor la cambió, la retiró o la borró a la vez
    }
    private IActionResult Changed() => Conflict(new { success = false, code = "template_changed" });
}

public class TemplateReviewRequest { public string? Note { get; set; } }
