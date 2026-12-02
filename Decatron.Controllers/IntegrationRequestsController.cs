using System.Security.Claims;
using Decatron.Attributes;
using Decatron.Core.Models.Integrations;
using Decatron.Data;
using Decatron.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Controllers
{
    /// <summary>
    /// Pedidos y votos de /integraciones (.dev/plans/TWITCH_API_PUBLICO_PLAN.md, F4). Ver es público; pedir y votar exige sesión
    /// (Twitch o Kick). Antispam: límite diario por cuenta, un voto por pedido, sin enlaces, título repetido bloqueado y
    /// freno por IP. El dueño modera desde /admin/integraciones.
    /// </summary>
    [ApiController]
    public class IntegrationRequestsController : ControllerBase
    {
        private const int PageSize = 20;
        private readonly DecatronDbContext _db;
        private readonly IConfiguration _config;

        public IntegrationRequestsController(DecatronDbContext db, IConfiguration config) { _db = db; _config = config; }

        private int MaxRequestsPerDay => Math.Clamp(_config.GetValue<int?>("Integrations:MaxRequestsPerDay") ?? 3, 1, 50);
        private int MaxVotesPerDay => Math.Clamp(_config.GetValue<int?>("Integrations:MaxVotesPerDay") ?? 40, 1, 500);

        private long CurrentUserId() => long.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : 0;

        // ───────────── Público ─────────────

        /// <summary>Lista de pedidos visibles. hasVoted solo viene con sesión.</summary>
        [HttpGet("api/integrations/requests")]
        [AllowAnonymous]
        public async Task<IActionResult> List([FromQuery] string? status, [FromQuery] string? platform, [FromQuery] string? catalogId,
            [FromQuery] string sort = "votes", [FromQuery] int page = 1)
        {
            var q = _db.IntegrationRequests.AsNoTracking().Where(r => !r.Hidden && r.MergedInto == null);
            if (!string.IsNullOrEmpty(status) && IntegrationRequest.Statuses.Contains(status)) q = q.Where(r => r.Status == status);
            if (!string.IsNullOrEmpty(platform) && IntegrationRequest.Platforms.Contains(platform)) q = q.Where(r => r.Platform == platform);
            if (!string.IsNullOrEmpty(catalogId)) q = q.Where(r => r.CatalogId == catalogId);

            var total = await q.CountAsync();
            var rows = q.Select(r => new { r, Votes = _db.IntegrationRequestVotes.Count(v => v.RequestId == r.Id) });
            rows = sort == "new"
                ? rows.OrderByDescending(x => x.r.CreatedAt)
                : rows.OrderByDescending(x => x.Votes).ThenByDescending(x => x.r.CreatedAt);
            var items = await rows.Skip((Math.Max(page, 1) - 1) * PageSize).Take(PageSize).ToListAsync();

            var ids = items.Select(x => x.r.Id).ToList();
            var supporters = await _db.IntegrationRequestVotes.AsNoTracking()
                .Where(v => ids.Contains(v.RequestId)).OrderBy(v => v.CreatedAt)
                .Select(v => new { v.RequestId, v.VoterName, v.VoterAvatar }).ToListAsync();
            var me = CurrentUserId();
            var mine = me == 0 ? new HashSet<long>()
                : (await _db.IntegrationRequestVotes.AsNoTracking().Where(v => v.UserId == me && ids.Contains(v.RequestId)).Select(v => v.RequestId).ToListAsync()).ToHashSet();

            Response.Headers["Cache-Control"] = "no-store";
            return Ok(new
            {
                total, page, pageSize = PageSize, limits = new { requestsPerDay = MaxRequestsPerDay },
                items = items.Select(x => new
                {
                    id = x.r.Id, title = x.r.Title, body = x.r.Body, platform = x.r.Platform, catalogId = x.r.CatalogId,
                    status = x.r.Status, adminNote = x.r.AdminNote, createdAt = x.r.CreatedAt, votes = x.Votes,
                    author = new { name = x.r.AuthorName, avatar = x.r.AuthorAvatar },
                    supporters = supporters.Where(s => s.RequestId == x.r.Id).Take(6).Select(s => new { name = s.VoterName, avatar = s.VoterAvatar }),
                    hasVoted = mine.Contains(x.r.Id), mine = me != 0 && x.r.UserId == me,
                }),
            });
        }

        // ───────────── Con sesión ─────────────

        public record CreateRequestDto(string? Title, string? Body, string? Platform, string? CatalogId);

        [HttpPost("api/integrations/requests")]
        [Authorize]
        [EnableRateLimiting("integration-requests")]
        public async Task<IActionResult> Create([FromBody] CreateRequestDto dto)
        {
            var uid = CurrentUserId();
            if (uid == 0) return Unauthorized();
            var title = IntegrationRequestRules.CleanLine(dto.Title);
            var body = IntegrationRequestRules.CleanBody(dto.Body);
            var platform = (dto.Platform ?? "other").Trim().ToLowerInvariant();
            var catalogId = string.IsNullOrWhiteSpace(dto.CatalogId) ? null : dto.CatalogId.Trim();

            var err = IntegrationRequestRules.Validate(title, body, platform, catalogId);
            if (err != null) return BadRequest(new { success = false, code = err });

            var since = DateTime.UtcNow.AddHours(-24);
            if (await _db.IntegrationRequests.CountAsync(r => r.UserId == uid && r.CreatedAt >= since) >= MaxRequestsPerDay)
                return StatusCode(429, new { success = false, code = "daily_limit", limit = MaxRequestsPerDay });

            var key = IntegrationRequestRules.TitleKey(title);
            var mineTitles = await _db.IntegrationRequests.AsNoTracking().Where(r => r.UserId == uid && r.MergedInto == null).Select(r => r.Title).ToListAsync();
            if (mineTitles.Any(t => IntegrationRequestRules.TitleKey(t) == key))
                return Conflict(new { success = false, code = "duplicate_title" });

            var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == uid);
            if (user == null) return Unauthorized();
            var name = (string.IsNullOrWhiteSpace(user.DisplayName) ? user.Login : user.DisplayName) ?? "";
            var avatar = user.ProfileImageUrl ?? "";

            var req = new IntegrationRequest
            {
                UserId = uid, AuthorName = Trunc(name, 100), AuthorAvatar = Trunc(avatar, 500),
                Platform = platform, CatalogId = catalogId, Title = title, Body = body,
            };
            _db.IntegrationRequests.Add(req);
            await _db.SaveChangesAsync();
            // El autor cuenta como primer voto
            _db.IntegrationRequestVotes.Add(new IntegrationRequestVote { RequestId = req.Id, UserId = uid, VoterName = req.AuthorName, VoterAvatar = req.AuthorAvatar });
            await _db.SaveChangesAsync();
            return Ok(new { success = true, id = req.Id });
        }

        [HttpPost("api/integrations/requests/{id:long}/vote")]
        [Authorize]
        [EnableRateLimiting("integration-requests")]
        public async Task<IActionResult> Vote(long id)
        {
            var uid = CurrentUserId();
            if (uid == 0) return Unauthorized();
            var req = await _db.IntegrationRequests.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id && !r.Hidden && r.MergedInto == null);
            if (req == null) return NotFound(new { success = false, code = "not_found" });
            if (req.Status == IntegrationRequest.StatusDone || req.Status == IntegrationRequest.StatusDeclined)
                return Conflict(new { success = false, code = "closed" });
            if (await _db.IntegrationRequestVotes.AnyAsync(v => v.RequestId == id && v.UserId == uid))
                return Ok(new { success = true, already = true });

            var since = DateTime.UtcNow.AddHours(-24);
            if (await _db.IntegrationRequestVotes.CountAsync(v => v.UserId == uid && v.CreatedAt >= since) >= MaxVotesPerDay)
                return StatusCode(429, new { success = false, code = "daily_limit", limit = MaxVotesPerDay });

            var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == uid);
            if (user == null) return Unauthorized();
            _db.IntegrationRequestVotes.Add(new IntegrationRequestVote
            {
                RequestId = id, UserId = uid,
                VoterName = Trunc((string.IsNullOrWhiteSpace(user.DisplayName) ? user.Login : user.DisplayName) ?? "", 100),
                VoterAvatar = Trunc(user.ProfileImageUrl ?? "", 500),
            });
            try { await _db.SaveChangesAsync(); }
            catch (DbUpdateException) { /* doble clic: la clave (pedido, usuario) ya existe */ }
            return Ok(new { success = true });
        }

        [HttpDelete("api/integrations/requests/{id:long}/vote")]
        [Authorize]
        [EnableRateLimiting("integration-requests")]
        public async Task<IActionResult> Unvote(long id)
        {
            var uid = CurrentUserId();
            if (uid == 0) return Unauthorized();
            var req = await _db.IntegrationRequests.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id);
            if (req == null) return NotFound(new { success = false, code = "not_found" });
            if (req.UserId == uid) return Conflict(new { success = false, code = "author_vote" }); // el autor no retira su voto: borra el pedido
            var v = await _db.IntegrationRequestVotes.FirstOrDefaultAsync(x => x.RequestId == id && x.UserId == uid);
            if (v != null) { _db.IntegrationRequestVotes.Remove(v); await _db.SaveChangesAsync(); }
            return Ok(new { success = true });
        }

        /// <summary>El autor borra su pedido mientras nadie más lo haya apoyado y siga en «recibido».</summary>
        [HttpDelete("api/integrations/requests/{id:long}")]
        [Authorize]
        [EnableRateLimiting("integration-requests")]
        public async Task<IActionResult> DeleteOwn(long id)
        {
            var uid = CurrentUserId();
            if (uid == 0) return Unauthorized();
            var req = await _db.IntegrationRequests.FirstOrDefaultAsync(r => r.Id == id && r.UserId == uid);
            if (req == null) return NotFound(new { success = false, code = "not_found" });
            var others = await _db.IntegrationRequestVotes.CountAsync(v => v.RequestId == id && v.UserId != uid);
            if (req.Status != IntegrationRequest.StatusReceived || others > 0) return Conflict(new { success = false, code = "has_support" });
            _db.IntegrationRequests.Remove(req);
            await _db.SaveChangesAsync();
            return Ok(new { success = true });
        }

        // ───────────── Admin (dueño) ─────────────

        [HttpGet("api/admin/integration-requests")]
        [Authorize, RequireSystemOwner]
        public async Task<IActionResult> AdminList()
        {
            var rows = await _db.IntegrationRequests.AsNoTracking().OrderByDescending(r => r.CreatedAt).Take(300)
                .Select(r => new
                {
                    r.Id, r.Title, r.Body, r.Platform, r.CatalogId, r.Status, r.AdminNote, r.Hidden, r.MergedInto, r.CreatedAt,
                    r.UserId, authorName = r.AuthorName,
                    votes = _db.IntegrationRequestVotes.Count(v => v.RequestId == r.Id),
                }).ToListAsync();
            return Ok(new { success = true, items = rows });
        }

        public record ModerateDto(string? Status, string? AdminNote, bool? Hidden);

        [HttpPatch("api/admin/integration-requests/{id:long}")]
        [Authorize, RequireSystemOwner]
        public async Task<IActionResult> Moderate(long id, [FromBody] ModerateDto dto)
        {
            var req = await _db.IntegrationRequests.FirstOrDefaultAsync(r => r.Id == id);
            if (req == null) return NotFound();
            if (dto.Status != null)
            {
                if (!IntegrationRequest.Statuses.Contains(dto.Status)) return BadRequest(new { success = false, code = "status_invalid" });
                req.Status = dto.Status;
            }
            if (dto.AdminNote != null)
            {
                var note = IntegrationRequestRules.CleanBody(dto.AdminNote);
                if (note.Length > IntegrationRequestRules.NoteMax) return BadRequest(new { success = false, code = "note_long" });
                req.AdminNote = note;
            }
            if (dto.Hidden != null) req.Hidden = dto.Hidden.Value;
            req.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            return Ok(new { success = true });
        }

        public record MergeDto(long IntoId);

        /// <summary>Duplicado: mueve los votos al pedido principal y oculta este.</summary>
        [HttpPost("api/admin/integration-requests/{id:long}/merge")]
        [Authorize, RequireSystemOwner]
        public async Task<IActionResult> Merge(long id, [FromBody] MergeDto dto)
        {
            if (id == dto.IntoId) return BadRequest(new { success = false, code = "same" });
            var src = await _db.IntegrationRequests.FirstOrDefaultAsync(r => r.Id == id);
            var dst = await _db.IntegrationRequests.FirstOrDefaultAsync(r => r.Id == dto.IntoId && r.MergedInto == null);
            if (src == null || dst == null) return NotFound();
            var have = (await _db.IntegrationRequestVotes.Where(v => v.RequestId == dst.Id).Select(v => v.UserId).ToListAsync()).ToHashSet();
            var votes = await _db.IntegrationRequestVotes.Where(v => v.RequestId == src.Id).ToListAsync();
            foreach (var v in votes)
            {
                if (!have.Contains(v.UserId))
                    _db.IntegrationRequestVotes.Add(new IntegrationRequestVote { RequestId = dst.Id, UserId = v.UserId, VoterName = v.VoterName, VoterAvatar = v.VoterAvatar, CreatedAt = v.CreatedAt });
                _db.IntegrationRequestVotes.Remove(v);
            }
            src.MergedInto = dst.Id; src.Hidden = true; src.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            return Ok(new { success = true });
        }

        private static string Trunc(string s, int max) => s.Length <= max ? s : s[..max];
    }
}
