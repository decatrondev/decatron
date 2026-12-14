using System.IO;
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
using Decatron.Services.Payments;
using Decatron.Services.Payments.MercadoPago;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using SixLabors.ImageSharp;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Decatron.Controllers
{
    /// <summary>
    /// Árbol de regalos — página pública /tree/{canal} y modal del regalo (A4a, .dev/plans/arbol-regalos).
    /// Ver es libre; regalar, editar, cancelar y reportar piden sesión de Twitch o Kick. El dinero va directo al streamer
    /// (Mercado Pago con su cuenta conectada, PayPal con su correo). Solo decatron.net (tenant 1) por ahora.
    /// </summary>
    [ApiController]
    [Route("api/gift-tree/public/{channel}")]
    public class GiftTreePublicController : ControllerBase
    {
        private const long MainTenant = 1;
        private readonly DecatronDbContext _db;
        private readonly ITenantContext _tenant;
        private readonly IConfiguration _config;
        private readonly MercadoPagoService _mp;
        private readonly MercadoPagoCheckoutService _checkout;
        private readonly PayPalOrders _paypal;
        private readonly FxRates _fx;
        private readonly TipsRequestGuard _guard;
        private readonly ILogger<GiftTreePublicController> _logger;
        private readonly IWebHostEnvironment _env;
        private readonly GiftTreeModerators _moderators;
        private readonly GiftTreeOverlayService _giftOverlay;

        public GiftTreePublicController(DecatronDbContext db, ITenantContext tenant, IConfiguration config, MercadoPagoService mp,
            MercadoPagoCheckoutService checkout, PayPalOrders paypal, FxRates fx, TipsRequestGuard guard, ILogger<GiftTreePublicController> logger,
            IWebHostEnvironment env, GiftTreeModerators moderators, GiftTreeOverlayService giftOverlay)
        {
            _moderators = moderators; _giftOverlay = giftOverlay;
            _db = db; _tenant = tenant; _config = config; _mp = mp; _checkout = checkout; _paypal = paypal; _fx = fx; _guard = guard; _logger = logger; _env = env;
        }

        private long UserId => long.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : 0;

        /// <summary>Lanzamiento por etapas: con GiftTree:Enabled en false solo funcionan los canales de PreviewUserIds.</summary>
        private bool ChannelAvailable(long ownerId)
        {
            if (_tenant.TenantId != MainTenant) return false;
            var s = _config.GetSection("GiftTree");
            if (s.GetValue<bool>("Enabled")) return true;
            return s.GetSection("PreviewUserIds").GetChildren().Any(c => long.TryParse(c.Value, out var id) && id == ownerId);
        }

        private async Task<GiftTreeEvent?> FindEventAsync(string channel, CancellationToken ct)
        {
            var login = (channel ?? "").Trim().TrimStart('@').ToLowerInvariant();
            if (login.Length == 0 || login.Length > 50) return null;
            // El vigente (A8d): el más reciente que no está en borrador; el dueño ve también su borrador (vista previa)
            return await GiftTreeStore.CurrentByChannelAsync(_db, login, UserId, allowDraft: true, tracking: true, ct);
        }

        private async Task<User?> CurrentUserAsync(CancellationToken ct)
            => UserId == 0 ? null : await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == UserId, ct);

        private static string? DonorKeyOf(User? u)
        {
            var id = u == null ? null : GiftTreePublic.DonorIdentity(u.AuthProvider, u.TwitchId, u.KickId);
            return id == null ? null : $"{id.Value.Platform}:{id.Value.UserId}";
        }

        /// <summary>Error para el cliente: clave corta, nunca el texto interno.</summary>
        private IActionResult Fail(string error, int status = 400) => StatusCode(status, new { error });

        // ------------------------------------------------------------------ Ver

        [AllowAnonymous]
        [HttpGet]
        public async Task<IActionResult> Get(string channel, CancellationToken ct)
        {
            var ev = await FindEventAsync(channel, ct);
            if (ev == null || !ChannelAvailable(ev.ChannelOwnerId)) return Fail("not_found", 404);
            var me = await CurrentUserAsync(ct);
            var access = await _moderators.ResolveAsync(ev, me, ct);
            var viewer = new GiftViewer(me != null && me.Id == ev.ChannelOwnerId, DonorKeyOf(me), access.CanModerate);
            // En borrador solo lo ve el dueño (vista previa); cerrado se sigue viendo (modo recuerdo).
            if (ev.Status == "draft" && !viewer.IsOwner) return Fail("not_active", 404);
            var donorId = me == null ? null : GiftTreePublic.DonorIdentity(me.AuthProvider, me.TwitchId, me.KickId);
            var blocked = donorId != null && await GiftTreeStore.IsBlockedAsync(_db, ev.ChannelOwnerId, donorId.Value.Platform, donorId.Value.UserId, ct);

            var now = DateTime.UtcNow;
            var test = await _mp.IsTestChannelAsync(ev.ChannelOwnerId, ct);
            var settings = GiftTreeSettingsRules.Parse(ev.Settings);
            var all = await _db.GiftTreeGifts.AsNoTracking().Where(g => g.EventId == ev.Id && g.TestMode == test).ToListAsync(ct);
            var counted = all.Where(g => GiftStatus.Counts(g.Status)).ToList();
            var goals = await _db.GiftTreeGoals.AsNoTracking().Where(g => g.EventId == ev.Id).OrderBy(g => g.Threshold).ToListAsync(ct);
            var progress = GiftTreeRules.Goals(goals, counted);
            var star = GiftTreeRules.Star(ev, counted);
            var byDay = GiftTreeRules.CountByDay(ev, counted);

            var rateToUsd = await _fx.RateAsync(ev.Currency, "USD", ct);
            var payments = await PaymentsAsync(ev, ct);
            var owner = await _db.Users.AsNoTracking().Where(u => u.Id == ev.ChannelOwnerId)
                .Select(u => new { u.DisplayName, u.Login, u.ProfileImageUrl }).FirstOrDefaultAsync(ct);

            object Ranking(bool byUsd) => GiftTreeRules.Ranking(counted, byUsd).Select(r => new
            {
                r.Position, display = r.Anonymous ? null : r.Display, avatar = r.Anonymous ? null : r.Avatar, r.Anonymous, r.Gifts,
                totalUsd = r.TotalUsd, mine = viewer.DonorKey != null && r.Key == viewer.DonorKey,
            });

            return Ok(new
            {
                channel = ev.ChannelName,
                channelDisplay = owner?.DisplayName ?? owner?.Login ?? ev.ChannelName,
                channelAvatar = string.IsNullOrWhiteSpace(owner?.ProfileImageUrl) ? null : owner!.ProfileImageUrl,
                isOwner = viewer.IsOwner,
                access = new { canModerate = access.CanModerate, canOpen = access.CanOpen, openMode = settings.OpenMode },
                testMode = test,
                @event = new
                {
                    ev.Year, ev.Month, ev.FirstDay, ev.LastDay, ev.Status, ev.TimeZone, ev.Currency, ev.StarEnabled, ev.TreeVariant, ev.Scene,
                    ev.TreeSlots, ev.UnderSlots, minAmountUsd = GiftTreeRules.MinUsd(ev), ev.SizeMediumUsd, ev.SizeLargeUsd, ev.SizeGiantUsd,
                    minAmount = rateToUsd is decimal r ? GiftTreePublic.MinInCurrency(ev, r, MercadoPagoRules.IsZeroDecimal(ev.Currency)) : (decimal?)null,
                    rateToUsd,
                    currentDay = GiftTreeRules.CurrentDay(ev, now),
                },
                settings = new { settings.AllowAnonymous, settings.AllowDrawings, settings.AllowEmailNotify },
                days = Enumerable.Range(ev.FirstDay, ev.LastDay - ev.FirstDay + 1).Select(d => new
                {
                    day = d, count = byDay[d], unlocked = GiftTreeRules.IsUnlocked(ev, d, now),
                    unlockAt = DateTime.SpecifyKind(GiftTreeRules.UnlockAtUtc(ev, d), DateTimeKind.Utc),
                }),
                gifts = counted.Where(g => g.Zone != GiftZones.Sack).Select(g => GiftDto(g, ev, viewer, now, false)),
                sack = new { count = GiftTreeRules.SackCount(counted) },
                mine = viewer.DonorKey == null ? null : all.Where(g => GiftTreePublic.IsMine(g, viewer)
                        && g.Status is GiftStatus.Paid or GiftStatus.Opened or GiftStatus.PendingPayment)
                    .OrderByDescending(g => g.CreatedAt).Select(g => GiftDto(g, ev, viewer, now, true)),
                occupied = new
                {
                    tree = all.Where(g => g.Zone == GiftZones.Tree && GiftTreePublic.BlocksSlot(g, now)).Select(g => g.Slot!.Value).Distinct(),
                    under = all.Where(g => g.Zone == GiftZones.Under && GiftTreePublic.BlocksSlot(g, now)).Select(g => g.Slot!.Value).Distinct(),
                },
                star = star == null ? null : new
                {
                    giftId = star.Id, anonymous = (star.Anonymous || star.Hidden) && !viewer.IsStaff && !GiftTreePublic.IsMine(star, viewer),
                    display = GiftTreePublic.PublicDonor(star, viewer).Display, avatar = GiftTreePublic.PublicDonor(star, viewer).Avatar,
                    amountUsd = star.AmountUsd,
                    // Lo que puede salir en una imagen para compartir (A8a): igual para todos, aunque mire el streamer o un mod.
                    shared = GiftTreePublic.SharedDonor(star),
                },
                goals = new
                {
                    paidGifts = progress.PaidGifts,
                    list = goals.Select(g => new { g.Threshold, g.DecorationKey, g.Label, reached = g.Threshold <= progress.PaidGifts }),
                    next = progress.Next == null ? null : new { progress.Next.Threshold, progress.Next.DecorationKey, progress.Next.Label, progress.Remaining },
                },
                rankings = new { byGifts = Ranking(false), byUsd = Ranking(true) },
                // Modo recuerdo e imagen resumen (A8b)
                summary = new { people = GiftTreeRules.People(counted), over = GiftTreeRules.IsOver(ev, now) },
                payments,
                me = me == null ? null : new
                {
                    loggedIn = true,
                    canGift = viewer.DonorKey != null && !blocked,
                    blocked,
                    platform = me.AuthProvider,
                    display = me.DisplayName ?? me.Login,
                    avatar = me.ProfileImageUrl,
                    email = me.Email,
                },
            });
        }

        private object GiftDto(GiftTreeGift g, GiftTreeEvent ev, GiftViewer viewer, DateTime now, bool full)
        {
            var (display, avatar) = GiftTreePublic.PublicDonor(g, viewer);
            var see = GiftTreePublic.CanSeeContent(g, viewer);
            var mine = GiftTreePublic.IsMine(g, viewer);
            return new
            {
                g.Id, g.Day, g.Zone, g.Slot, ornament = g.OrnamentKey, size = GiftTreePublic.SizeKey(ev, g.AmountUsd),
                view = GiftTreeRules.View(g, ev, now).ToString().ToLowerInvariant(),
                anonymous = g.Anonymous, display, avatar, mine,
                message = see ? g.Message : null,
                hidden = g.Hidden,
                amount = mine || viewer.IsStaff ? g.Amount : (decimal?)null,
                currency = mine || viewer.IsStaff ? g.Currency : null,
                canEdit = mine && GiftTreeRules.CanEdit(g, ev, now),
                canCancel = mine && GiftTreeRules.CanDelete(g),
                status = full ? g.Status : null,
                holdUntil = full && g.HoldUntil != null ? DateTime.SpecifyKind(g.HoldUntil.Value, DateTimeKind.Utc) : (DateTime?)null,
                zoneRequested = full ? g.RequestedZone : null,
                notifyEmail = full && mine ? g.NotifyEmail : null,
                hasDrawing = GiftTreeDrawing.CanSee(g, viewer),
                drawingStatus = (mine || viewer.IsStaff) && g.DrawingPath != null ? g.DrawingStatus : null,
                drawingVersion = g.DrawingPath != null ? g.UpdatedAt.Ticks : 0,
            };
        }

        /// <summary>Medios de pago del canal para el modal. PayPal necesita una moneda que PayPal acepte.</summary>
        private async Task<object> PaymentsAsync(GiftTreeEvent ev, CancellationToken ct)
        {
            var tips = await _db.TipsConfigs.AsNoTracking().FirstOrDefaultAsync(t => t.UserId == ev.ChannelOwnerId, ct);
            var paypal = tips != null && !string.IsNullOrWhiteSpace(tips.PayPalEmail) && PayPalOrders.SupportsCurrency(ev.Currency);
            var quote = await _checkout.QuoteAsync(ev.ChannelOwnerId, ev.Currency, ct);
            return new
            {
                paypal = paypal ? new { clientId = _paypal.Credentials.ClientId, currency = ev.Currency, merchantId = tips!.PayPalEmail } : null,
                mercadoPago = quote == null ? null : new { currency = quote.Value.Currency, rate = quote.Value.Rate },
            };
        }

        // ------------------------------------------------------------------ Regalar

        /// <summary>Crea el regalo (pago pendiente, lugar apartado 20 min) y abre el cobro con el medio elegido.</summary>
        [Authorize]
        [HttpPost("gifts")]
        public async Task<IActionResult> Create(string channel, [FromBody] GiftTreeGiftInput body, CancellationToken ct)
        {
            var ev = await FindEventAsync(channel, ct);
            if (ev == null || !ChannelAvailable(ev.ChannelOwnerId)) return Fail("not_found", 404);
            if (ev.Status != "active" || GiftTreeRules.IsOver(ev, DateTime.UtcNow)) return Fail("event_closed");
            var me = await CurrentUserAsync(ct);
            var donor = me == null ? null : GiftTreePublic.DonorIdentity(me.AuthProvider, me.TwitchId, me.KickId);
            if (me == null || donor == null) return Fail("login_required", 401);
            if (await GiftTreeStore.IsBlockedAsync(_db, ev.ChannelOwnerId, donor.Value.Platform, donor.Value.UserId, ct)) return Fail("blocked", 403);

            var settings = GiftTreeSettingsRules.Parse(ev.Settings);
            var message = GiftTreePublic.CleanMessage(body.Message);
            var error = GiftTreePublic.Validate(body, ev, settings, message);
            if (error != null) return Fail(error);

            // Filtro de palabras de la moderación (el mismo de Tips), si el streamer lo dejó activo.
            if (settings.UseWordFilter && message != null)
            {
                var blocked = await _guard.CheckAsync(new TipsConfig { ChannelName = ev.ChannelName, BadWordsFilter = true, CooldownSeconds = 0 }, "", message, "");
                if (blocked != null) return Fail(blocked);
            }

            var rateToUsd = await _fx.RateAsync(ev.Currency, "USD", ct);
            if (rateToUsd == null) return Fail("fx_unavailable", 503);
            var amount = MercadoPagoRules.IsZeroDecimal(ev.Currency) ? Math.Round(body.Amount, 0) : Math.Round(body.Amount, 2);
            var usd = GiftTreeRules.ToUsd(amount, rateToUsd.Value);
            if (!GiftTreeRules.MeetsMinimum(ev, usd)) return Fail("below_minimum");
            if (usd > GiftTreeSettingsRules.MaxUsd) return Fail("amount");

            string? payeeEmail = null;
            if (body.Provider == "paypal")
            {
                payeeEmail = await _db.TipsConfigs.AsNoTracking().Where(t => t.UserId == ev.ChannelOwnerId).Select(t => t.PayPalEmail).FirstOrDefaultAsync(ct);
                if (string.IsNullOrWhiteSpace(payeeEmail) || !PayPalOrders.SupportsCurrency(ev.Currency)) return Fail("paypal_unavailable");
            }
            else if (await _checkout.QuoteAsync(ev.ChannelOwnerId, ev.Currency, ct) == null) return Fail("mp_unavailable");

            var test = await _mp.IsTestChannelAsync(ev.ChannelOwnerId, ct);
            var now = DateTime.UtcNow;
            // Reintento: si esta persona ya tiene apartado este mismo lugar sin pagar (la ventana de pago falló o se cerró),
            // ese apartado se cancela y se le vuelve a dar, en vez de responder «ocupado» por su propio regalo.
            if (body.Zone != GiftZones.Room && body.Slot != null)
                await _db.GiftTreeGifts.Where(g => g.EventId == ev.Id && g.DonorPlatform == donor.Value.Platform && g.DonorUserId == donor.Value.UserId
                        && g.Status == GiftStatus.PendingPayment && g.Zone == body.Zone && g.Slot == body.Slot)
                    .ExecuteUpdateAsync(u => u.SetProperty(g => g.Status, GiftStatus.Cancelled).SetProperty(g => g.Zone, (string?)null)
                        .SetProperty(g => g.Slot, (short?)null).SetProperty(g => g.HoldUntil, (DateTime?)null).SetProperty(g => g.UpdatedAt, now), ct);
            // Nadie aparta lugares en masa: como mucho MaxPendingPerDonor pagos abiertos a la vez por cuenta.
            var pending = await _db.GiftTreeGifts.CountAsync(g => g.EventId == ev.Id && g.DonorPlatform == donor.Value.Platform
                && g.DonorUserId == donor.Value.UserId && g.Status == GiftStatus.PendingPayment && g.HoldUntil != null && g.HoldUntil > now, ct);
            if (pending >= GiftTreePublic.MaxPendingPerDonor) return Fail("too_many_pending", 429);
            var created = await GiftTreeStore.CreatePendingAsync(_db, ev, new NewGift(
                body.Day, body.Zone, body.Slot, body.OrnamentKey, donor.Value.Platform, donor.Value.UserId, me.Login,
                me.DisplayName ?? me.Login, string.IsNullOrWhiteSpace(me.ProfileImageUrl) ? null : me.ProfileImageUrl,
                body.Anonymous, string.IsNullOrWhiteSpace(body.Email) ? null : body.Email.Trim(), message,
                amount, usd, body.Provider), now, ct);
            if (created.Gift == null) return Fail(created.Error ?? "error", created.Error == "slot_taken" ? 409 : 400);
            var gift = created.Gift;
            if (test)
            {
                await _db.GiftTreeGifts.Where(g => g.Id == gift.Id).ExecuteUpdateAsync(u => u.SetProperty(g => g.TestMode, true), ct);
                gift.TestMode = true;
            }

            if (body.Provider == "mercadopago")
            {
                var r = await _checkout.CreateGiftAsync(ev, gift, ct);
                if (!r.Ok) { await CancelAsync(gift.Id, now, ct); return Fail(r.Error ?? "mp_error"); }
                await GiftTreeStore.SetPaymentRefAsync(_db, gift.Id, "mercadopago", r.Reference!, now, ct);
                return Ok(new { giftId = gift.Id, provider = "mercadopago", initPoint = r.InitPoint, reference = r.Reference, holdUntil = Utc(gift.HoldUntil), testMode = test });
            }

            var orderId = await _paypal.CreateOrderAsync(payeeEmail!, ev.Currency, amount, $"Regalo para {ev.ChannelName}", $"gift:{gift.Id}", ct);
            if (orderId == null) { await CancelAsync(gift.Id, now, ct); return Fail("paypal_error"); }
            await GiftTreeStore.SetPaymentRefAsync(_db, gift.Id, "paypal", orderId, now, ct);
            return Ok(new { giftId = gift.Id, provider = "paypal", orderId, holdUntil = Utc(gift.HoldUntil), testMode = test });
        }

        private static DateTime? Utc(DateTime? d) => d == null ? null : DateTime.SpecifyKind(d.Value, DateTimeKind.Utc);

        /// <summary>El cobro no se pudo abrir: el regalo se cancela y suelta su lugar.</summary>
        private Task<int> CancelAsync(long giftId, DateTime now, CancellationToken ct)
            => _db.GiftTreeGifts.Where(g => g.Id == giftId && (g.Status == GiftStatus.PendingPayment || g.Status == GiftStatus.Draft))
                .ExecuteUpdateAsync(u => u.SetProperty(g => g.Status, GiftStatus.Cancelled).SetProperty(g => g.Zone, (string?)null)
                    .SetProperty(g => g.Slot, (short?)null).SetProperty(g => g.HoldUntil, (DateTime?)null).SetProperty(g => g.UpdatedAt, now), ct);

        public sealed class CaptureInput { public string OrderId { get; set; } = ""; }

        /// <summary>PayPal: el espectador aprobó en la ventana de PayPal; se captura y, si el cobro coincide, el regalo queda pagado.</summary>
        [Authorize]
        [HttpPost("gifts/{id:long}/paypal-capture")]
        public async Task<IActionResult> CapturePayPal(string channel, long id, [FromBody] CaptureInput body, CancellationToken ct)
        {
            var (ev, gift, me, err) = await OwnGiftAsync(channel, id, ct);
            if (err != null) return err;
            if (GiftStatus.Counts(gift!.Status)) return Ok(new { status = gift.Status, alreadyPaid = true });
            if (gift.PaymentProvider != "paypal" || gift.PaymentRef != body.OrderId || gift.Status != GiftStatus.PendingPayment) return Fail("invalid_order");

            var cap = await _paypal.CaptureAsync(body.OrderId, ct);
            if (cap == null) return Fail("paypal_error", 502);
            if (!cap.Completed) return Fail("payment_not_completed");
            if (cap.CustomId != $"gift:{gift.Id}" || !string.Equals(cap.Currency, gift.Currency, StringComparison.OrdinalIgnoreCase) || cap.Amount < gift.Amount)
            {
                _logger.LogWarning("[GiftTree] Captura de PayPal que no coincide con el regalo {Gift}", gift.Id);
                return Fail("payment_mismatch");
            }
            var paid = await GiftTreeStore.MarkPaidAsync(_db, gift.Id, DateTime.UtcNow, ct);
            if (paid != null) _giftOverlay.GiftPaid(paid); // overlay de OBS (A6)
            _logger.LogInformation("[GiftTree] Regalo {Gift} pagado con PayPal ({Amount} {Cur}) en {Channel}{Test}", gift.Id, gift.Amount, gift.Currency, ev!.ChannelName, gift.TestMode ? " [prueba]" : "");
            return Ok(new { status = GiftStatus.Paid, zone = paid?.Gift.Zone, slot = paid?.Gift.Slot, stoleStar = paid?.StoleStar == true });
        }

        /// <summary>Estado de uno de mis regalos (al volver de Mercado Pago, después de sincronizar el pago).</summary>
        [Authorize]
        [HttpGet("gifts/{id:long}")]
        public async Task<IActionResult> GetMine(string channel, long id, CancellationToken ct)
        {
            var (ev, gift, me, err) = await OwnGiftAsync(channel, id, ct);
            if (err != null) return err;
            return Ok(GiftDto(gift!, ev!, new GiftViewer(me!.Id == ev!.ChannelOwnerId, DonorKeyOf(me)), DateTime.UtcNow, true));
        }

        public sealed class EditInput
        {
            public string? Message { get; set; }
            public bool? Anonymous { get; set; }
            public string? OrnamentKey { get; set; }
            public string? Email { get; set; }
        }

        /// <summary>Quien regaló edita mensaje, anónimo, adorno y correo hasta que se desbloquea el día.</summary>
        [Authorize]
        [HttpPut("gifts/{id:long}")]
        public async Task<IActionResult> Edit(string channel, long id, [FromBody] EditInput body, CancellationToken ct)
        {
            var (ev, gift, me, err) = await OwnGiftAsync(channel, id, ct);
            if (err != null) return err;
            var now = DateTime.UtcNow;
            if (!GiftTreeRules.CanEdit(gift!, ev!, now)) return Fail("not_editable");
            var settings = GiftTreeSettingsRules.Parse(ev!.Settings);
            var message = body.Message != null ? GiftTreePublic.CleanMessage(body.Message) : gift!.Message;
            var check = new GiftTreeGiftInput
            {
                Day = gift!.Day, Zone = gift.RequestedZone, Slot = gift.RequestedSlot, OrnamentKey = body.OrnamentKey ?? gift.OrnamentKey,
                Anonymous = body.Anonymous ?? gift.Anonymous, Email = body.Email ?? gift.NotifyEmail, Amount = gift.Amount, Provider = gift.PaymentProvider ?? "paypal",
            };
            var error = GiftTreePublic.Validate(check, ev, settings, message);
            if (error != null) return Fail(error);
            if (settings.UseWordFilter && message != null && body.Message != null)
            {
                var blocked = await _guard.CheckAsync(new TipsConfig { ChannelName = ev.ChannelName, BadWordsFilter = true, CooldownSeconds = 0 }, "", message, "");
                if (blocked != null) return Fail(blocked);
            }
            var email = string.IsNullOrWhiteSpace(check.Email) ? null : check.Email.Trim();
            await _db.GiftTreeGifts.Where(g => g.Id == gift.Id).ExecuteUpdateAsync(u => u
                .SetProperty(g => g.Message, message).SetProperty(g => g.Anonymous, check.Anonymous)
                .SetProperty(g => g.OrnamentKey, check.OrnamentKey).SetProperty(g => g.NotifyEmail, email)
                .SetProperty(g => g.UpdatedAt, now), ct);
            return Ok(new { success = true });
        }

        /// <summary>Cancela un regalo sin pagar (suelta el lugar). Lo pagado no se borra.</summary>
        [Authorize]
        [HttpDelete("gifts/{id:long}")]
        public async Task<IActionResult> Cancel(string channel, long id, CancellationToken ct)
        {
            var (_, gift, _, err) = await OwnGiftAsync(channel, id, ct);
            if (err != null) return err;
            if (!GiftTreeRules.CanDelete(gift!)) return Fail("not_cancellable");
            await CancelAsync(gift!.Id, DateTime.UtcNow, ct);
            return Ok(new { success = true });
        }

        public sealed class PaymentFailedInput { public string? Detail { get; set; } }

        /// <summary>
        /// La ventana de pago falló (PayPal la cerró con un error): se anota el motivo que dio PayPal en el navegador,
        /// que el servidor no ve de otro modo, y el regalo sin pagar se cancela para soltar el lugar.
        /// </summary>
        [Authorize]
        [HttpPost("gifts/{id:long}/payment-failed")]
        public async Task<IActionResult> PaymentFailed(string channel, long id, [FromBody] PaymentFailedInput body, CancellationToken ct)
        {
            var (_, gift, _, err) = await OwnGiftAsync(channel, id, ct);
            if (err != null) return err;
            var detail = (body?.Detail ?? "").Replace('\n', ' ').Replace('\r', ' ');
            if (detail.Length > 500) detail = detail[..500];
            _logger.LogWarning("[GiftTree] Falló la ventana de pago del regalo {Gift} ({Provider}) en {Channel}: {Detail}",
                gift!.Id, gift.PaymentProvider, channel, detail);
            if (GiftTreeRules.CanDelete(gift)) await CancelAsync(gift.Id, DateTime.UtcNow, ct);
            return Ok(new { success = true });
        }

        public sealed class ReportInput { public string? Reason { get; set; } }

        /// <summary>Reportar un regalo (una vez por cuenta). Lo revisan el streamer y sus mods (A5).</summary>
        [Authorize]
        [HttpPost("gifts/{id:long}/report")]
        public async Task<IActionResult> Report(string channel, long id, [FromBody] ReportInput body, CancellationToken ct)
        {
            var ev = await FindEventAsync(channel, ct);
            if (ev == null || !ChannelAvailable(ev.ChannelOwnerId)) return Fail("not_found", 404);
            var me = await CurrentUserAsync(ct);
            var donor = me == null ? null : GiftTreePublic.DonorIdentity(me.AuthProvider, me.TwitchId, me.KickId);
            if (donor == null) return Fail("login_required", 401);
            var reason = GiftTreePublic.CleanReason(body.Reason);
            if (reason == null) return Fail("reason_required");
            if (!await _db.GiftTreeGifts.AnyAsync(g => g.Id == id && g.EventId == ev.Id && (g.Status == GiftStatus.Paid || g.Status == GiftStatus.Opened), ct))
                return Fail("not_found", 404);
            var ok = await GiftTreeStore.ReportAsync(_db, id, donor.Value.Platform, donor.Value.UserId, reason, DateTime.UtcNow, ct);
            return ok ? Ok(new { success = true }) : Fail("already_reported", 409);
        }

        /// <summary>Un regalo que es de quien tiene la sesión.</summary>
        // ------------------------------------------------------------------ Dibujo (A4d)

        public sealed class DrawingInput { public string? Image { get; set; } }

        private string DrawingFile(long eventId, long giftId) => Path.Combine(_env.ContentRootPath, "gift-tree-files", eventId.ToString(), $"{giftId}.webp");

        /// <summary>Guarda (o cambia) el dibujo de uno de mis regalos. Se vuelve a codificar a WebP y queda pendiente de revisión.</summary>
        [Authorize]
        [HttpPut("gifts/{id:long}/drawing")]
        [RequestSizeLimit(2_200_000)]
        public async Task<IActionResult> PutDrawing(string channel, long id, [FromBody] DrawingInput body, CancellationToken ct)
        {
            var (ev, gift, _, err) = await OwnGiftAsync(channel, id, ct);
            if (err != null) return err;
            var now = DateTime.UtcNow;
            if (!GiftTreeSettingsRules.Parse(ev!.Settings).AllowDrawings) return Fail("drawings_disabled");
            if (!GiftTreeDrawing.CanChange(gift!, ev, now)) return Fail("not_editable");
            var error = GiftTreeDrawing.Decode(body.Image, out var bytes);
            if (error != null) return Fail(error);

            byte[] webp;
            try
            {
                var info = SixLabors.ImageSharp.Image.Identify(bytes);
                if (info == null || !GiftTreeDrawing.SizeOk(info.Width, info.Height)) return Fail("drawing_size");
                using var img = SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgba32>(bytes);
                img.Metadata.ExifProfile = null; img.Metadata.XmpProfile = null; img.Metadata.IccProfile = null;
                using var ms = new MemoryStream();
                await img.SaveAsWebpAsync(ms, new SixLabors.ImageSharp.Formats.Webp.WebpEncoder { Quality = 82 }, ct);
                webp = ms.ToArray();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogInformation("[GiftTree] Dibujo ilegible del regalo {Gift}: {Error}", id, ex.GetType().Name);
                return Fail("drawing_format");
            }
            if (webp.Length > GiftTreeDrawing.MaxStoredBytes) return Fail("drawing_too_big");

            var file = DrawingFile(ev.Id, gift!.Id);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var tmp = file + ".tmp";
            await System.IO.File.WriteAllBytesAsync(tmp, webp, ct);
            System.IO.File.Move(tmp, file, true);
            var rel = Path.GetRelativePath(_env.ContentRootPath, file);
            await _db.GiftTreeGifts.Where(g => g.Id == gift.Id).ExecuteUpdateAsync(u => u
                .SetProperty(g => g.DrawingPath, rel).SetProperty(g => g.DrawingStatus, "pending").SetProperty(g => g.UpdatedAt, now), ct);
            return Ok(new { success = true, drawingStatus = "pending" });
        }

        /// <summary>Quita el dibujo de uno de mis regalos.</summary>
        [Authorize]
        [HttpDelete("gifts/{id:long}/drawing")]
        public async Task<IActionResult> DeleteDrawing(string channel, long id, CancellationToken ct)
        {
            var (ev, gift, _, err) = await OwnGiftAsync(channel, id, ct);
            if (err != null) return err;
            var now = DateTime.UtcNow;
            if (!GiftTreeDrawing.CanChange(gift!, ev!, now)) return Fail("not_editable");
            var file = DrawingFile(ev!.Id, gift!.Id);
            if (System.IO.File.Exists(file)) System.IO.File.Delete(file);
            await _db.GiftTreeGifts.Where(g => g.Id == gift.Id).ExecuteUpdateAsync(u => u
                .SetProperty(g => g.DrawingPath, (string?)null).SetProperty(g => g.DrawingStatus, "none").SetProperty(g => g.UpdatedAt, now), ct);
            return Ok(new { success = true });
        }

        /// <summary>La imagen del dibujo: quien lo hizo y el streamer siempre; el resto cuando está aprobado y el regalo ya se ve.</summary>
        [AllowAnonymous]
        [HttpGet("gifts/{id:long}/drawing")]
        public async Task<IActionResult> GetDrawing(string channel, long id, CancellationToken ct)
        {
            var ev = await FindEventAsync(channel, ct);
            if (ev == null || !ChannelAvailable(ev.ChannelOwnerId)) return NotFound();
            var gift = await _db.GiftTreeGifts.AsNoTracking().FirstOrDefaultAsync(g => g.Id == id && g.EventId == ev.Id, ct);
            if (gift == null) return NotFound();
            var me = await CurrentUserAsync(ct);
            var mod = me != null && me.Id != ev.ChannelOwnerId && (await _moderators.ResolveAsync(ev, me, ct)).CanModerate;
            var viewer = new GiftViewer(me != null && me.Id == ev.ChannelOwnerId, DonorKeyOf(me), mod);
            if (!GiftTreeDrawing.CanSee(gift, viewer)) return NotFound();
            var file = DrawingFile(ev.Id, gift.Id);
            if (!System.IO.File.Exists(file)) return NotFound();
            Response.Headers["Cache-Control"] = gift.DrawingStatus == "approved" && viewer.DonorKey == null && !viewer.IsStaff ? "public, max-age=300" : "private, no-store";
            return PhysicalFile(file, "image/webp");
        }

        private async Task<(GiftTreeEvent? Ev, GiftTreeGift? Gift, User? Me, IActionResult? Error)> OwnGiftAsync(string channel, long id, CancellationToken ct)
        {
            var ev = await FindEventAsync(channel, ct);
            if (ev == null || !ChannelAvailable(ev.ChannelOwnerId)) return (null, null, null, Fail("not_found", 404));
            var me = await CurrentUserAsync(ct);
            var key = DonorKeyOf(me);
            if (key == null) return (null, null, null, Fail("login_required", 401));
            var gift = await _db.GiftTreeGifts.AsNoTracking().FirstOrDefaultAsync(g => g.Id == id && g.EventId == ev.Id, ct);
            if (gift == null || GiftTreeRules.DonorKey(gift) != key) return (null, null, null, Fail("not_found", 404));
            return (ev, gift, me, null);
        }
    }
}
