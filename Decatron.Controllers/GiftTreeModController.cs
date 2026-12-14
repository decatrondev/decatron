using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.GiftTree;
using Decatron.Services.Payments.MercadoPago;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Decatron.Controllers
{
    /// <summary>
    /// Árbol de regalos — moderación y apertura (A5, .dev/plans/arbol-regalos). La usan el streamer, los editores de su dashboard y
    /// los mods que deje el panel (Twitch y Lead Moderator) desde la página pública /tree/{canal}. Abrir: solo streamer y editores.
    /// Las reglas están en GiftTreeModeration; quién es quién lo resuelve GiftTreeModerators.
    /// </summary>
    [ApiController]
    [Authorize]
    [Route("api/gift-tree/mod/{channel}")]
    public class GiftTreeModController : ControllerBase
    {
        private const long MainTenant = 1;
        private readonly DecatronDbContext _db;
        private readonly ITenantContext _tenant;
        private readonly IConfiguration _config;
        private readonly GiftTreeModerators _moderators;
        private readonly MercadoPagoService _mp;
        private readonly ILogger<GiftTreeModController> _logger;
        private readonly GiftTreeOverlayService _giftOverlay;

        public GiftTreeModController(DecatronDbContext db, ITenantContext tenant, IConfiguration config, GiftTreeModerators moderators,
            MercadoPagoService mp, ILogger<GiftTreeModController> logger, GiftTreeOverlayService giftOverlay)
        {
            _db = db; _tenant = tenant; _config = config; _moderators = moderators; _mp = mp; _logger = logger; _giftOverlay = giftOverlay;
        }

        private long UserId => long.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : 0;
        private IActionResult Fail(string error, int status = 400) => StatusCode(status, new { error });

        private bool ChannelAvailable(long ownerId)
        {
            if (_tenant.TenantId != MainTenant) return false;
            var s = _config.GetSection("GiftTree");
            if (s.GetValue<bool>("Enabled")) return true;
            return s.GetSection("PreviewUserIds").GetChildren().Any(c => long.TryParse(c.Value, out var id) && id == ownerId);
        }

        /// <summary>El evento del canal y lo que puede hacer la persona con sesión. Error si no modera.</summary>
        private async Task<(GiftTreeEvent? Ev, ModAccess Access, IActionResult? Error)> ContextAsync(string channel, CancellationToken ct)
        {
            var login = (channel ?? "").Trim().TrimStart('@').ToLowerInvariant();
            if (login.Length == 0 || login.Length > 50) return (null, ModAccess.None, Fail("not_found", 404));
            var ev = await GiftTreeStore.CurrentByChannelAsync(_db, login, UserId, allowDraft: true, tracking: false, ct);
            if (ev == null || !ChannelAvailable(ev.ChannelOwnerId)) return (null, ModAccess.None, Fail("not_found", 404));
            var me = UserId == 0 ? null : await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == UserId, ct);
            var access = await _moderators.ResolveAsync(ev, me, ct);
            if (!access.CanModerate) return (ev, access, Fail("forbidden", 403));
            return (ev, access, null);
        }

        private object Item(GiftTreeGift g, GiftTreeEvent ev, DateTime now, int reports) => new
        {
            g.Id, g.Day, g.Zone, g.Slot, ornament = g.OrnamentKey, size = GiftTreePublic.SizeKey(ev, g.AmountUsd),
            view = GiftTreeRules.View(g, ev, now).ToString().ToLowerInvariant(),
            g.Status, g.Anonymous, g.Hidden,
            donor = new { display = g.DonorDisplay, login = g.DonorLogin, platform = g.DonorPlatform, avatar = g.DonorAvatar },
            g.Message, g.Amount, g.Currency, g.AmountUsd,
            hasDrawing = g.DrawingPath != null, drawingStatus = g.DrawingPath != null ? g.DrawingStatus : null,
            drawingVersion = g.DrawingPath != null ? g.UpdatedAt.Ticks : 0,
            paidAt = Utc(g.PaidAt), openedAt = Utc(g.OpenedAt), hiddenAt = Utc(g.HiddenAt),
            unlocked = GiftTreeRules.IsUnlocked(ev, g.Day, now),
            canOpen = GiftTreeRules.CanOpen(g, ev, now),
            reports,
        };

        private static DateTime? Utc(DateTime? d) => d == null ? null : DateTime.SpecifyKind(d.Value, DateTimeKind.Utc);

        /// <summary>Lo que hay que revisar: dibujos pendientes, reportes abiertos, ocultos, bloqueados y (si puede abrir) por abrir.</summary>
        [HttpGet]
        public async Task<IActionResult> Get(string channel, CancellationToken ct)
        {
            var (ev, access, err) = await ContextAsync(channel, ct);
            if (err != null) return err;
            var now = DateTime.UtcNow;
            var test = await _mp.IsTestChannelAsync(ev!.ChannelOwnerId, ct);
            var gifts = await _db.GiftTreeGifts.AsNoTracking()
                .Where(g => g.EventId == ev.Id && g.TestMode == test && (g.Status == GiftStatus.Paid || g.Status == GiftStatus.Opened)).ToListAsync(ct);
            var ids = gifts.Select(g => g.Id).ToList();
            var reports = await _db.GiftTreeReports.AsNoTracking().Where(r => ids.Contains(r.GiftId) && r.Status == "open")
                .OrderBy(r => r.CreatedAt).ToListAsync(ct);
            var reportCount = reports.GroupBy(r => r.GiftId).ToDictionary(x => x.Key, x => x.Count());
            int Rc(long id) => reportCount.TryGetValue(id, out var n) ? n : 0;
            var byId = gifts.ToDictionary(g => g.Id);
            var blocks = await _db.GiftTreeBlocks.AsNoTracking().Where(b => b.ChannelOwnerId == ev.ChannelOwnerId)
                .OrderByDescending(b => b.CreatedAt).ToListAsync(ct);

            return Ok(new
            {
                access = new { access.CanModerate, access.CanOpen, access.IsOwner },
                openMode = GiftTreeSettingsRules.Parse(ev.Settings).OpenMode,
                drawings = gifts.Where(g => g.DrawingPath != null && g.DrawingStatus == "pending")
                    .OrderBy(g => g.PaidAt ?? g.CreatedAt).Select(g => Item(g, ev, now, Rc(g.Id))),
                reports = reports.Where(r => byId.ContainsKey(r.GiftId)).Select(r => new
                {
                    r.Id, r.Reason, createdAt = Utc(r.CreatedAt), gift = Item(byId[r.GiftId], ev, now, Rc(r.GiftId)),
                }),
                hidden = gifts.Where(g => g.Hidden).OrderByDescending(g => g.HiddenAt).Select(g => Item(g, ev, now, Rc(g.Id))),
                blocked = blocks.Select(b => new { b.Id, b.DonorPlatform, b.DonorDisplay, b.Reason, createdAt = Utc(b.CreatedAt) }),
                toOpen = access.CanOpen ? GiftTreeModeration.ToOpen(gifts, ev, now).Select(g => Item(g, ev, now, Rc(g.Id))) : null,
            });
        }

        public sealed class ReviewInput { public bool Approve { get; set; } }

        /// <summary>Aprueba o rechaza el dibujo de un regalo.</summary>
        [HttpPost("gifts/{id:long}/drawing")]
        public async Task<IActionResult> ReviewDrawing(string channel, long id, [FromBody] ReviewInput body, CancellationToken ct)
        {
            var (ev, _, err) = await ContextAsync(channel, ct);
            if (err != null) return err;
            if (!await GiftTreeStore.ReviewDrawingAsync(_db, ev!, id, body.Approve, UserId, DateTime.UtcNow, ct)) return Fail("not_reviewable", 409);
            _logger.LogInformation("[GiftTree] Dibujo del regalo {Gift} {Decision} por {User}", id, body.Approve ? "aprobado" : "rechazado", UserId);
            return Ok(new { success = true, drawingStatus = body.Approve ? "approved" : "rejected" });
        }

        public sealed class HideInput { public bool Hidden { get; set; } }

        /// <summary>Oculta o vuelve a mostrar un regalo (sigue en el árbol y cuenta en rankings).</summary>
        [HttpPost("gifts/{id:long}/hide")]
        public async Task<IActionResult> Hide(string channel, long id, [FromBody] HideInput body, CancellationToken ct)
        {
            var (ev, _, err) = await ContextAsync(channel, ct);
            if (err != null) return err;
            if (!await GiftTreeStore.SetHiddenAsync(_db, ev!, id, body.Hidden, UserId, DateTime.UtcNow, ct)) return Fail("not_found", 404);
            _logger.LogInformation("[GiftTree] Regalo {Gift} {Action} por {User}", id, body.Hidden ? "ocultado" : "mostrado", UserId);
            _giftOverlay.GiftChanged(id);
            return Ok(new { success = true, hidden = body.Hidden });
        }

        /// <summary>Abre un regalo de un día desbloqueado. Solo el streamer y los editores de su dashboard.</summary>
        [HttpPost("gifts/{id:long}/open")]
        public async Task<IActionResult> Open(string channel, long id, CancellationToken ct)
        {
            var (ev, access, err) = await ContextAsync(channel, ct);
            if (err != null) return err;
            if (!access.CanOpen) return Fail("forbidden", 403);
            if (!await GiftTreeStore.OpenAsync(_db, ev!, id, DateTime.UtcNow, ct)) return Fail("not_openable", 409);
            _giftOverlay.Opened(new[] { id }, auto: false); // overlay de OBS (A6): apertura con voz
            return Ok(new { success = true });
        }

        public sealed class BlockInput
        {
            public long GiftId { get; set; }
            public string? Reason { get; set; }
            public bool HideExisting { get; set; }
        }

        /// <summary>Bloquea a quien dejó un regalo (en el canal, todos los años). No devuelve dinero: eso se hace en PayPal o Mercado Pago.</summary>
        [HttpPost("blocks")]
        public async Task<IActionResult> Block(string channel, [FromBody] BlockInput body, CancellationToken ct)
        {
            var (ev, _, err) = await ContextAsync(channel, ct);
            if (err != null) return err;
            var owner = await _db.Users.AsNoTracking().Where(u => u.Id == ev!.ChannelOwnerId).Select(u => new { u.TwitchId, u.KickId }).FirstOrDefaultAsync(ct);
            var gift = await _db.GiftTreeGifts.AsNoTracking().FirstOrDefaultAsync(g => g.Id == body.GiftId && g.EventId == ev!.Id, ct);
            if (gift == null) return Fail("not_found", 404);
            // El streamer no se bloquea a sí mismo (por ejemplo, un regalo de prueba propio)
            if ((gift.DonorPlatform == "twitch" && gift.DonorUserId == owner?.TwitchId) || (gift.DonorPlatform == "kick" && gift.DonorUserId == owner?.KickId))
                return Fail("cannot_block_owner");
            var block = await GiftTreeStore.BlockDonorAsync(_db, ev!, body.GiftId, body.Reason, body.HideExisting, UserId, DateTime.UtcNow, ct);
            if (block != null && body.HideExisting) _giftOverlay.StateChanged(ev!.Id);
            if (block == null) return Fail("not_found", 404);
            _logger.LogInformation("[GiftTree] Donador bloqueado en el canal {Owner} por {User} (regalo {Gift})", ev!.ChannelOwnerId, UserId, body.GiftId);
            return Ok(new { success = true, blockId = block.Id });
        }

        [HttpDelete("blocks/{blockId:long}")]
        public async Task<IActionResult> Unblock(string channel, long blockId, CancellationToken ct)
        {
            var (ev, _, err) = await ContextAsync(channel, ct);
            if (err != null) return err;
            if (await GiftTreeStore.UnblockAsync(_db, ev!.ChannelOwnerId, blockId, ct) == 0) return Fail("not_found", 404);
            return Ok(new { success = true });
        }

        /// <summary>Descarta un reporte (el regalo queda como está).</summary>
        [HttpPost("reports/{reportId:long}/dismiss")]
        public async Task<IActionResult> Dismiss(string channel, long reportId, CancellationToken ct)
        {
            var (ev, _, err) = await ContextAsync(channel, ct);
            if (err != null) return err;
            if (await GiftTreeStore.DismissReportAsync(_db, ev!, reportId, UserId, DateTime.UtcNow, ct) == 0) return Fail("not_found", 404);
            return Ok(new { success = true });
        }
    }
}
