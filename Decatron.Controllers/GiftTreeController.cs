using System;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Attributes;
using Decatron.Controllers.Extensions;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.GiftTree;
using Decatron.Core.Helpers;
using Decatron.Services.Payments.MercadoPago;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Decatron.Controllers
{
    /// <summary>
    /// Árbol de regalos — panel del streamer (A3, .dev/plans/arbol-regalos). Solo en decatron.net (tenant 1) por ahora,
    /// igual que Mercado Pago. Reglas en GiftTreeRules / GiftTreeSettingsRules.
    /// </summary>
    [ApiController]
    [Authorize]
    [RequiresModule("module.tips")]
    public class GiftTreeController : ControllerBase
    {
        private const long MainTenant = 1;
        private readonly DecatronDbContext _db;
        private readonly ITenantContext _tenant;
        private readonly MercadoPagoService _mp;
        private readonly IConfiguration _config;
        private readonly GiftTreeModerators _moderators;

        private readonly GiftTreeOverlayService _giftOverlay;
        private readonly GiftTreeChatService _chat;
        private readonly IWebHostEnvironment _env;

        public GiftTreeController(DecatronDbContext db, ITenantContext tenant, MercadoPagoService mp, IConfiguration config, GiftTreeModerators moderators,
            GiftTreeOverlayService giftOverlay, GiftTreeChatService chat, IWebHostEnvironment env)
        {
            _db = db; _tenant = tenant; _mp = mp; _config = config; _moderators = moderators; _giftOverlay = giftOverlay; _chat = chat; _env = env;
        }

        private long UserId => long.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : 0;

        /// <summary>Lanzamiento por etapas (GiftTree:Enabled / GiftTree:PreviewUserIds en appsettings): mientras no esté la página pública, solo lo ven las cuentas de prueba.</summary>
        private bool Available
        {
            get
            {
                if (_tenant.TenantId != MainTenant) return false;
                var s = _config.GetSection("GiftTree");
                if (s.GetValue<bool>("Enabled")) return true;
                return s.GetSection("PreviewUserIds").GetChildren().Any(c => long.TryParse(c.Value, out var id) && id == UserId);
            }
        }

        /// <summary>Si la cuenta ve el Árbol de regalos (tarjeta de /features).</summary>
        [HttpGet("api/gift-tree/available")]
        public IActionResult GetAvailable() => Ok(new { available = Available });

        /// <summary>Datos del panel. Crea el evento del año en borrador la primera vez (zona horaria: la del Timer o la del navegador).</summary>
        [HttpGet("api/gift-tree/config")]
        [RequirePermission("overlays")]
        public async Task<IActionResult> GetConfig([FromQuery] string? tz, CancellationToken ct)
        {
            if (!Available) return Ok(new { available = false });
            var ownerId = this.GetChannelOwnerId();
            var channel = await ChannelResolver.ResolveChannelInfoByIdAsync(_db, ownerId);
            if (channel == null) return NotFound(new { error = "channel_not_found" });

            var now = DateTime.UtcNow;
            var ev = await GiftTreeStore.CurrentEventAsync(_db, ownerId, ct);
            if (ev == null)
            {
                var timerTz = await _db.TimerConfigs.AsNoTracking().Where(t => t.UserId == ownerId).Select(t => t.TimeZone).FirstOrDefaultAsync(ct);
                var zone = !string.IsNullOrEmpty(timerTz) && timerTz != "UTC" && GiftTreeRules.IsValidTimeZone(timerTz) ? timerTz
                    : GiftTreeRules.IsValidTimeZone(tz) ? tz! : "UTC";
                var currency = await TipsCurrencyAsync(ownerId, ct);
                // El primer árbol del canal: el año es el de la zona del streamer (en Lima el 31 a las 19:00 todavía es su año)
                ev = await GiftTreeStore.GetOrCreateEventAsync(_db, ownerId, channel.Login, GiftTreeRules.LocalYear(zone, now), zone, currency, now, ct);
                if (!await _db.GiftTreeGoals.AnyAsync(g => g.EventId == ev.Id, ct))
                {
                    foreach (var g in GiftTreeSettingsRules.DefaultGoals())
                        _db.GiftTreeGoals.Add(new GiftTreeGoal { EventId = ev.Id, Threshold = g.Threshold, DecorationKey = g.DecorationKey, CreatedAt = now });
                    await _db.SaveChangesAsync(ct);
                }
            }
            return Ok(await BuildDto(ev, channel.Login, ownerId, now, ct));
        }

        /// <summary>Chat (A7): por plataforma, si está conectada, si el bot está habilitado y si está en vivo ahora.</summary>
        [HttpGet("api/gift-tree/chat-status")]
        [RequirePermission("overlays")]
        public async Task<IActionResult> ChatStatus(CancellationToken ct)
        {
            if (!Available) return NotFound(new { error = "not_available" });
            var ev = await GiftTreeStore.CurrentEventAsync(_db, this.GetChannelOwnerId(), ct);
            if (ev == null) return NotFound(new { error = "event_not_found" });
            var targets = await _chat.StatusAsync(ev);
            object Row(string platform)
            {
                var t = targets.FirstOrDefault(x => x.Platform == platform);
                return new { connected = t != null, botEnabled = t?.BotEnabled ?? false, live = t?.Live };
            }
            return Ok(new { success = true, twitch = Row("twitch"), kick = Row("kick") });
        }

        public sealed class ChatTestInput
        {
            public string Kind { get; set; } = "";
            /// <summary>Ajustes del panel sin guardar (para probar el texto que se está escribiendo); null = los guardados.</summary>
            public GiftTreeSettings? Settings { get; set; }
        }

        /// <summary>«Probar en el chat»: manda un ejemplo del mensaje a cada plataforma encendida, aunque no esté en vivo.</summary>
        [HttpPost("api/gift-tree/chat-test")]
        [RequirePermission("overlays")]
        public async Task<IActionResult> ChatTest([FromBody] ChatTestInput body, CancellationToken ct)
        {
            if (!Available) return NotFound(new { error = "not_available" });
            var kind = body?.Kind ?? "";
            if (!GiftTreeChatKinds.All.Contains(kind)) return BadRequest(new { error = "invalid_kind" });
            var ev = await GiftTreeStore.CurrentEventAsync(_db, this.GetChannelOwnerId(), ct);
            if (ev == null) return NotFound(new { error = "event_not_found" });
            var settings = body!.Settings;
            if (settings != null)
            {
                var error = GiftTreeSettingsRules.Validate(new GiftTreeEventInput { Settings = settings }, ev);
                if (error != null) return BadRequest(new { error });
                settings = GiftTreeSettingsRules.Normalize(settings);
            }
            var results = await _chat.TestAsync(_db, ev, settings ?? GiftTreeSettingsRules.Parse(ev.Settings), kind, ct);
            return Ok(new { success = true, results = results.Select(r => new { platform = r.Platform, sent = r.Sent, reason = r.Reason, live = r.Live }) });
        }

        [HttpPut("api/gift-tree/config")]
        [RequirePermission("overlays")]
        public async Task<IActionResult> SaveConfig([FromBody] GiftTreeEventInput body, CancellationToken ct)
        {
            if (!Available) return NotFound(new { error = "not_available" });
            var ownerId = this.GetChannelOwnerId();
            var channel = await ChannelResolver.ResolveChannelInfoByIdAsync(_db, ownerId);
            if (channel == null) return NotFound(new { error = "channel_not_found" });
            var now = DateTime.UtcNow;
            var ev = await GiftTreeStore.CurrentEventAsync(_db, ownerId, ct);
            if (ev == null) return NotFound(new { error = "event_not_found" });

            var error = GiftTreeSettingsRules.Validate(body, ev);
            if (error != null) return BadRequest(new { error });

            if (body.Status == "active" && ev.Status != "active")
            {
                var (paypal, mp) = await PaymentStatusAsync(ownerId, ct);
                if (!GiftTreeSettingsRules.CanActivate(paypal, mp)) return BadRequest(new { error = "payment_required" });
            }

            if (body.Status != null) ev.Status = body.Status;
            if (body.TimeZone != null) ev.TimeZone = body.TimeZone;
            if (body.UnlockMinute is int m) ev.UnlockMinute = (short)m;
            if (body.MinAmountUsd is decimal min) ev.MinAmountUsd = min;
            if (body.SizeMediumUsd is decimal med) ev.SizeMediumUsd = med;
            if (body.SizeLargeUsd is decimal large) ev.SizeLargeUsd = large;
            if (body.SizeGiantUsd is decimal giant) ev.SizeGiantUsd = giant;
            if (body.StarEnabled is bool star) ev.StarEnabled = star;
            if (body.TreeVariant != null) ev.TreeVariant = body.TreeVariant;
            if (body.Scene != null) ev.Scene = body.Scene;
            if (body.Settings != null) ev.Settings = GiftTreeSettingsRules.Serialize(GiftTreeSettingsRules.Normalize(body.Settings));
            ev.ChannelName = channel.Login;

            // La moneda sigue a la de Tips mientras no haya regalos cobrados (los montos guardados están en esa moneda).
            if (!await _db.GiftTreeGifts.AnyAsync(g => g.EventId == ev.Id && g.Status != GiftStatus.Draft, ct))
                ev.Currency = await TipsCurrencyAsync(ownerId, ct);
            ev.UpdatedAt = now;

            if (body.Goals != null)
            {
                var old = await _db.GiftTreeGoals.Where(g => g.EventId == ev.Id).ToListAsync(ct);
                _db.GiftTreeGoals.RemoveRange(old);
                foreach (var g in body.Goals.OrderBy(g => g.Threshold))
                    _db.GiftTreeGoals.Add(new GiftTreeGoal { EventId = ev.Id, Threshold = g.Threshold, DecorationKey = g.DecorationKey, Label = string.IsNullOrWhiteSpace(g.Label) ? null : g.Label.Trim(), CreatedAt = now });
            }
            await _db.SaveChangesAsync(ct);
            _giftOverlay.StateChanged(ev.Id); // el overlay de OBS toma los cambios al momento
            return Ok(await BuildDto(ev, channel.Login, ownerId, now, ct));
        }

        /// <summary>
        /// Descarga de mensajes (A8c): ZIP con mensajes.csv y los dibujos aprobados. Solo el dueño del canal (no editores):
        /// trae los nombres reales de los anónimos y los regalos ocultos.
        /// </summary>
        [HttpGet("api/gift-tree/export")]
        [RequirePermission("overlays")]
        public async Task<IActionResult> Export([FromQuery] int? year, [FromQuery] string? lang, CancellationToken ct)
        {
            if (!Available) return NotFound(new { error = "not_available" });
            var ownerId = this.GetChannelOwnerId();
            if (ownerId != UserId) return StatusCode(403, new { error = "owner_only" });
            var ev = year is int y ? await GiftTreeStore.GetEventAsync(_db, ownerId, y, "christmas", ct) : await GiftTreeStore.CurrentEventAsync(_db, ownerId, ct);
            if (ev == null) return NotFound(new { error = "event_not_found" });
            var test = await _mp.IsTestChannelAsync(ownerId, ct);
            var gifts = GiftTreeExport.Select(await _db.GiftTreeGifts.AsNoTracking().Where(g => g.EventId == ev.Id).ToListAsync(ct), test);
            var en = GiftTreeExport.IsEnglish(lang);
            var root = Path.GetFullPath(Path.Combine(_env.ContentRootPath, "gift-tree-files")) + Path.DirectorySeparatorChar;
            var zip = GiftTreeExport.Zip(gifts, ev, en, g =>
            {
                var file = Path.GetFullPath(Path.Combine(_env.ContentRootPath, g.DrawingPath!));
                return file.StartsWith(root, StringComparison.Ordinal) && System.IO.File.Exists(file) ? System.IO.File.ReadAllBytes(file) : null;
            });
            Response.Headers["Cache-Control"] = "private, no-store";
            return File(zip, "application/zip", GiftTreeExport.FileName(ev.ChannelName, ev.Year, en));
        }

        /// <summary>
        /// A8d: «Empezar el árbol de YYYY». Solo cuando en la zona del streamer ya es otro año. Copia la configuración del
        /// vigente (ajustes, árbol, escena, montos, metas) en borrador y sin regalos; el anterior sigue en modo recuerdo
        /// hasta que se active el nuevo.
        /// </summary>
        [HttpPost("api/gift-tree/next-year")]
        [RequirePermission("overlays")]
        public async Task<IActionResult> StartNextYear(CancellationToken ct)
        {
            if (!Available) return NotFound(new { error = "not_available" });
            var ownerId = this.GetChannelOwnerId();
            var channel = await ChannelResolver.ResolveChannelInfoByIdAsync(_db, ownerId);
            if (channel == null) return NotFound(new { error = "channel_not_found" });
            var now = DateTime.UtcNow;
            var current = await GiftTreeStore.CurrentEventAsync(_db, ownerId, ct);
            if (current == null) return NotFound(new { error = "event_not_found" });
            if (GiftTreeRules.NextYear(current, now) is not int year) return Conflict(new { error = "not_yet" });
            var ev = await GiftTreeStore.StartNextYearAsync(_db, current, year, await TipsCurrencyAsync(ownerId, ct), now, ct);
            if (ev == null) return Conflict(new { error = "already_exists" });
            ev.ChannelName = channel.Login;
            await _db.SaveChangesAsync(ct);
            return Ok(await BuildDto(ev, channel.Login, ownerId, now, ct));
        }

        private async Task<object> BuildDto(GiftTreeEvent ev, string login, long ownerId, DateTime now, CancellationToken ct)
        {
            var goals = await _db.GiftTreeGoals.AsNoTracking().Where(g => g.EventId == ev.Id).OrderBy(g => g.Threshold).ToListAsync(ct);
            var test = await _mp.IsTestChannelAsync(ownerId, ct); // en modo prueba el panel cuenta solo los regalos de prueba
            var gifts = await _db.GiftTreeGifts.AsNoTracking()
                .Where(g => g.EventId == ev.Id && g.TestMode == test && (g.Status == GiftStatus.Paid || g.Status == GiftStatus.Opened)).ToListAsync(ct);
            var openReports = await _db.GiftTreeReports.AsNoTracking()
                .CountAsync(r => r.Status == "open" && _db.GiftTreeGifts.Any(g => g.Id == r.GiftId && g.EventId == ev.Id), ct);
            var pendingDrawings = gifts.Count(g => g.DrawingPath != null && g.DrawingStatus == "pending");
            var hiddenGifts = gifts.Count(g => g.Hidden);
            var blockedDonors = await _db.GiftTreeBlocks.AsNoTracking().CountAsync(b => b.ChannelOwnerId == ownerId, ct);
            var settings = GiftTreeSettingsRules.Parse(ev.Settings);
            // Solo importa si el panel deja moderar a los mods de Twitch: sin el permiso del token no se puede saber quién es mod
            var modCheckUnavailable = settings.ModeratorRoles.Contains("moderator") && await _moderators.ModCheckUnavailableAsync(ownerId);
            var (paypal, mp) = await PaymentStatusAsync(ownerId, ct);
            var currentDay = GiftTreeRules.CurrentDay(ev, now);
            var nextDay = Enumerable.Range(ev.FirstDay, ev.LastDay - ev.FirstDay + 1).FirstOrDefault(d => !GiftTreeRules.IsUnlocked(ev, d, now));
            var progress = GiftTreeRules.Goals(goals, gifts);
            var years = await _db.GiftTreeEvents.AsNoTracking().Where(e => e.ChannelOwnerId == ownerId && e.Occasion == ev.Occasion)
                .Select(e => e.Year).OrderByDescending(y => y).ToListAsync(ct);
            var previousYear = years.Where(y => y < ev.Year).Select(y => (int?)y).FirstOrDefault();
            return new
            {
                // A8d: años del canal (para descargar los de antes), si ya se puede empezar el siguiente y de qué año vino la copia
                years,
                nextYear = GiftTreeRules.NextYear(ev, now),
                copiedFrom = ev.Status == "draft" && gifts.Count == 0 ? previousYear : null,
                available = true,
                channel = login,
                isOwner = ownerId == UserId,
                testMode = test,
                publicUrl = $"https://decatron.net/tree/{login}",
                payments = new { paypal, mercadoPago = mp, mercadoPagoAvailable = _mp.IsAvailableFor(ownerId) },
                @event = new
                {
                    ev.Id, ev.Year, ev.Month, ev.FirstDay, ev.LastDay, ev.Status, ev.TimeZone, ev.UnlockMinute, ev.Currency,
                    ev.MinAmountUsd, ev.SizeMediumUsd, ev.SizeLargeUsd, ev.SizeGiantUsd, ev.StarEnabled, ev.TreeVariant, ev.Scene,
                    ev.TreeSlots, ev.UnderSlots,
                },
                settings,
                goals = goals.Select(g => new { g.Threshold, g.DecorationKey, g.Label }),
                summary = new
                {
                    paidGifts = gifts.Count,
                    totalUsd = gifts.Sum(g => g.AmountUsd),
                    sack = GiftTreeRules.SackCount(gifts),
                    openReports,
                    pendingDrawings,
                    hiddenGifts,
                    blockedDonors,
                    modCheckUnavailable,
                    currentDay,
                    nextUnlockDay = nextDay == 0 ? (int?)null : nextDay,
                    nextUnlockAt = nextDay == 0 ? (DateTime?)null : DateTime.SpecifyKind(GiftTreeRules.UnlockAtUtc(ev, nextDay), DateTimeKind.Utc),
                    goalsReached = progress.Reached.Count,
                },
                catalog = new { trees = GiftTreeCatalog.Trees, scenes = GiftTreeCatalog.Scenes, decorations = GiftTreeCatalog.Decorations, ornaments = GiftTreeCatalog.Ornaments, wraps = GiftTreeCatalog.Wraps },
                limits = new { platformMinUsd = GiftTreeRules.PlatformMinUsd, maxGoals = GiftTreeSettingsRules.MaxGoals, maxReminderMessage = GiftTreeSettingsRules.MaxReminderMessage,
                    chat = new
                    {
                        maxMessage = GiftTreeChatRules.MaxMessage, maxCooldownSeconds = GiftTreeChatRules.MaxCooldownSeconds, maxGraceMinutes = GiftTreeChatRules.MaxGraceMinutes,
                        minStartDelay = GiftTreeChatRules.MinStartDelay, maxStartDelay = GiftTreeChatRules.MaxStartDelay,
                        minSummaryFrom = GiftTreeChatRules.MinSummaryFrom, maxSummaryFrom = GiftTreeChatRules.MaxSummaryFrom,
                    } },
            };
        }

        private async Task<string> TipsCurrencyAsync(long ownerId, CancellationToken ct)
            => await _db.TipsConfigs.AsNoTracking().Where(t => t.UserId == ownerId).Select(t => t.Currency).FirstOrDefaultAsync(ct) ?? "USD";

        /// <summary>PayPal: correo conectado en Tips. Mercado Pago: cuenta conectada y disponible para el canal.</summary>
        private async Task<(bool paypal, bool mp)> PaymentStatusAsync(long ownerId, CancellationToken ct)
        {
            var paypalEmail = await _db.TipsConfigs.AsNoTracking().Where(t => t.UserId == ownerId).Select(t => t.PayPalEmail).FirstOrDefaultAsync(ct);
            var mp = false;
            if (_mp.IsAvailableFor(ownerId))
            {
                var c = await _mp.GetConnectionAsync(ownerId, ct);
                mp = c != null && c.Status != "revoked";
            }
            return (!string.IsNullOrWhiteSpace(paypalEmail), mp);
        }
    }
}
