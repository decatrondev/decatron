using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Core.Models;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Decatron.Services.GiftTree
{
    /// <summary>Lo que manda quien regala desde el modal (ya validado en forma por el controlador).</summary>
    public sealed record NewGift(
        int Day, string Zone, short? Slot, string OrnamentKey,
        string DonorPlatform, string DonorUserId, string DonorLogin, string DonorDisplay, string? DonorAvatar,
        bool Anonymous, string? NotifyEmail, string? Message,
        decimal Amount, decimal AmountUsd, string PaymentProvider);

    public sealed record GiftResult(GiftTreeGift? Gift, string? Error);
    public sealed record PaidResult(GiftTreeGift Gift, bool AlreadyPaid, bool StoleStar, long? PreviousStarGiftId);

    /// <summary>
    /// Entrada y salida del Árbol de regalos sobre la base (las reglas están en <see cref="GiftTreeRules"/>).
    /// Todas las tablas son por tenant (RLS): se usa el contexto del request.
    /// </summary>
    public static class GiftTreeStore
    {
        public static Task<GiftTreeEvent?> GetEventAsync(DecatronDbContext db, long ownerId, int year, string occasion = "christmas", CancellationToken ct = default)
            => db.GiftTreeEvents.FirstOrDefaultAsync(e => e.ChannelOwnerId == ownerId && e.Year == year && e.Occasion == occasion, ct);

        /// <summary>
        /// A8d: el árbol vigente de un canal es el más reciente, no el del año del calendario: el de 2026 sigue en modo
        /// recuerdo después del 1 de enero hasta que el streamer empiece el siguiente. Un borrador solo cuenta para quien
        /// lo prepara (<paramref name="includeDraft"/>); para el resto queda el último que no está en borrador.
        /// </summary>
        public static GiftTreeEvent? PickCurrent(IEnumerable<GiftTreeEvent> events, bool includeDraft)
            => events.Where(e => e.Occasion == "christmas" && (includeDraft || e.Status != "draft"))
                .OrderByDescending(e => e.Year).FirstOrDefault();

        /// <summary>Árbol vigente del panel: el más reciente del canal, esté como esté.</summary>
        public static async Task<GiftTreeEvent?> CurrentEventAsync(DecatronDbContext db, long ownerId, CancellationToken ct = default)
            => PickCurrent(await db.GiftTreeEvents.Where(e => e.ChannelOwnerId == ownerId && e.Occasion == "christmas").ToListAsync(ct), true);

        /// <summary>Árbol vigente para una página por nombre de canal. <paramref name="viewerId"/> = quien mira (0 sin sesión): el dueño ve su borrador.</summary>
        public static async Task<GiftTreeEvent?> CurrentByChannelAsync(DecatronDbContext db, string login, long viewerId, bool allowDraft, bool tracking, CancellationToken ct = default)
        {
            var q = db.GiftTreeEvents.Where(e => e.ChannelName.ToLower() == login && e.Occasion == "christmas");
            var list = await (tracking ? q : q.AsNoTracking()).ToListAsync(ct);
            var owner = viewerId != 0 && list.Any(e => e.ChannelOwnerId == viewerId);
            return PickCurrent(list, allowDraft && owner);
        }

        /// <summary>
        /// A8d: árbol del año siguiente copiando la configuración del vigente (ajustes, árbol, escena, montos, metas; sin regalos).
        /// Queda en borrador. Null si ya existe ese año.
        /// </summary>
        public static async Task<GiftTreeEvent?> StartNextYearAsync(DecatronDbContext db, GiftTreeEvent from, int year, string currency, DateTime nowUtc, CancellationToken ct = default)
        {
            if (year <= from.Year || await GetEventAsync(db, from.ChannelOwnerId, year, from.Occasion, ct) != null) return null;
            var ev = GiftTreeRules.CopyForYear(from, year, currency, nowUtc);
            db.GiftTreeEvents.Add(ev);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException ex) when (IsUnique(ex)) { db.Entry(ev).State = EntityState.Detached; return null; }
            var goals = await db.GiftTreeGoals.AsNoTracking().Where(g => g.EventId == from.Id).OrderBy(g => g.Threshold).ToListAsync(ct);
            foreach (var g in goals)
                db.GiftTreeGoals.Add(new GiftTreeGoal { EventId = ev.Id, Threshold = g.Threshold, DecorationKey = g.DecorationKey, Label = g.Label, CreatedAt = nowUtc });
            await db.SaveChangesAsync(ct);
            return ev;
        }

        /// <summary>Crea el evento del año (borrador) o devuelve el que ya existe.</summary>
        public static async Task<GiftTreeEvent> GetOrCreateEventAsync(DecatronDbContext db, long ownerId, string channelName, int year,
            string timeZone, string currency, DateTime nowUtc, CancellationToken ct = default)
        {
            var ev = await GetEventAsync(db, ownerId, year, "christmas", ct);
            if (ev != null) return ev;
            ev = new GiftTreeEvent
            {
                ChannelOwnerId = ownerId, ChannelName = channelName, Year = year,
                TimeZone = GiftTreeRules.IsValidTimeZone(timeZone) ? timeZone : "UTC",
                Currency = string.IsNullOrWhiteSpace(currency) ? "USD" : currency.ToUpperInvariant(),
                CreatedAt = nowUtc, UpdatedAt = nowUtc,
            };
            db.GiftTreeEvents.Add(ev);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException ex) when (IsUnique(ex))
            {
                db.Entry(ev).State = EntityState.Detached;
                return (await GetEventAsync(db, ownerId, year, "christmas", ct))!;
            }
            return ev;
        }

        /// <summary>Suelta los lugares apartados de pagos que no se completaron a tiempo.</summary>
        public static Task<int> ReleaseExpiredHoldsAsync(DecatronDbContext db, long eventId, DateTime nowUtc, CancellationToken ct = default)
            => db.GiftTreeGifts
                .Where(g => g.EventId == eventId && g.Slot != null && g.HoldUntil != null && g.HoldUntil <= nowUtc
                            && (g.Status == GiftStatus.Draft || g.Status == GiftStatus.PendingPayment))
                .ExecuteUpdateAsync(s => s.SetProperty(g => g.Zone, (string?)null).SetProperty(g => g.Slot, (short?)null)
                    .SetProperty(g => g.HoldUntil, (DateTime?)null).SetProperty(g => g.UpdatedAt, nowUtc), ct);

        public static async Task<HashSet<short>> OccupiedAsync(DecatronDbContext db, long eventId, string zone, CancellationToken ct = default)
            => (await db.GiftTreeGifts.Where(g => g.EventId == eventId && g.Zone == zone && g.Slot != null)
                .Select(g => g.Slot!.Value).ToListAsync(ct)).ToHashSet();

        /// <summary>
        /// Crea el regalo con el pago pendiente y le aparta el lugar pedido por <see cref="GiftTreeRules.HoldTime"/>.
        /// Si el lugar ya está tomado devuelve "slot_taken" para que elija otro.
        /// </summary>
        public static async Task<GiftResult> CreatePendingAsync(DecatronDbContext db, GiftTreeEvent ev, NewGift n, DateTime nowUtc, CancellationToken ct = default)
        {
            if (ev.Status != "active") return new(null, "event_closed");
            if (!GiftTreeRules.IsValidDay(ev, n.Day)) return new(null, "invalid_day");
            if (!GiftZones.IsRequestable(n.Zone)) return new(null, "invalid_zone");
            if (!GiftTreeRules.IsValidSlot(ev, n.Zone, n.Slot)) return new(null, "invalid_slot");
            if (n.Amount <= 0 || !GiftTreeRules.MeetsMinimum(ev, n.AmountUsd)) return new(null, "below_minimum");
            if (n.PaymentProvider is not ("paypal" or "mercadopago")) return new(null, "invalid_provider");

            await ReleaseExpiredHoldsAsync(db, ev.Id, nowUtc, ct);
            if (GiftZones.HasSlots(n.Zone) && (await OccupiedAsync(db, ev.Id, n.Zone, ct)).Contains(n.Slot!.Value))
                return new(null, "slot_taken");

            var g = new GiftTreeGift
            {
                EventId = ev.Id, Day = (short)n.Day, RequestedZone = n.Zone, RequestedSlot = n.Slot,
                Zone = GiftZones.HasSlots(n.Zone) ? n.Zone : null, Slot = GiftZones.HasSlots(n.Zone) ? n.Slot : null,
                HoldUntil = GiftZones.HasSlots(n.Zone) ? nowUtc + GiftTreeRules.HoldTime : null,
                OrnamentKey = n.OrnamentKey, DonorPlatform = n.DonorPlatform, DonorUserId = n.DonorUserId,
                DonorLogin = n.DonorLogin, DonorDisplay = n.DonorDisplay, DonorAvatar = n.DonorAvatar,
                Anonymous = n.Anonymous, NotifyEmail = n.NotifyEmail, Message = n.Message,
                Amount = n.Amount, Currency = ev.Currency, AmountUsd = n.AmountUsd,
                PaymentProvider = n.PaymentProvider, Status = GiftStatus.PendingPayment,
                CreatedAt = nowUtc, UpdatedAt = nowUtc,
            };
            db.GiftTreeGifts.Add(g);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException ex) when (IsUnique(ex))
            {
                db.Entry(g).State = EntityState.Detached;
                return new(null, "slot_taken"); // otra persona lo apartó en el mismo instante
            }
            return new(g, null);
        }

        /// <summary>Guarda la referencia del cobro (orden de PayPal o external_reference de Mercado Pago).</summary>
        public static Task<int> SetPaymentRefAsync(DecatronDbContext db, long giftId, string provider, string paymentRef, DateTime nowUtc, CancellationToken ct = default)
            => db.GiftTreeGifts.Where(g => g.Id == giftId && g.Status == GiftStatus.PendingPayment)
                .ExecuteUpdateAsync(s => s.SetProperty(g => g.PaymentProvider, provider).SetProperty(g => g.PaymentRef, paymentRef)
                    .SetProperty(g => g.UpdatedAt, nowUtc), ct);

        /// <summary>
        /// El pago se aprobó: pasa a «pagado» una sola vez (aunque lleguen el aviso y la vuelta a la vez), conserva su lugar si lo
        /// tenía apartado; si se le venció, toma el pedido u otro libre de la zona, y si no hay, va al saco. Devuelve si robó la estrella.
        /// </summary>
        public static async Task<PaidResult?> MarkPaidAsync(DecatronDbContext db, long giftId, DateTime nowUtc, CancellationToken ct = default)
        {
            var flipped = await db.GiftTreeGifts
                .Where(g => g.Id == giftId && (g.Status == GiftStatus.PendingPayment || g.Status == GiftStatus.Draft))
                .ExecuteUpdateAsync(s => s.SetProperty(g => g.Status, GiftStatus.Paid).SetProperty(g => g.PaidAt, nowUtc)
                    .SetProperty(g => g.UpdatedAt, nowUtc), ct);
            var gift = await db.GiftTreeGifts.AsNoTracking().FirstOrDefaultAsync(g => g.Id == giftId, ct);
            if (gift == null) return null;
            if (flipped == 0) return new PaidResult(gift, true, false, null);

            var ev = await db.GiftTreeEvents.AsNoTracking().FirstAsync(e => e.Id == gift.EventId, ct);
            var previousStar = GiftTreeRules.Star(ev, await db.GiftTreeGifts.AsNoTracking()
                .Where(g => g.EventId == ev.Id && g.Id != giftId && (g.Status == GiftStatus.Paid || g.Status == GiftStatus.Opened)).ToListAsync(ct));

            // Lugar: si todavía tiene el apartado, se queda; si no, se busca con las reglas (con reintento por choques).
            if (!(gift.Slot != null && gift.Zone == gift.RequestedZone))
            {
                for (var attempt = 0; attempt < 5; attempt++)
                {
                    var occupied = GiftZones.HasSlots(gift.RequestedZone) ? await OccupiedAsync(db, ev.Id, gift.RequestedZone, ct) : new HashSet<short>();
                    var place = GiftTreeRules.Place(ev, gift.RequestedZone, gift.RequestedSlot, occupied);
                    try
                    {
                        await db.GiftTreeGifts.Where(g => g.Id == giftId)
                            .ExecuteUpdateAsync(s => s.SetProperty(g => g.Zone, place.Zone).SetProperty(g => g.Slot, place.Slot), ct);
                        gift.Zone = place.Zone; gift.Slot = place.Slot;
                        break;
                    }
                    catch (Exception ex) when (IsUnique(ex) && attempt < 4) { }
                }
            }
            await db.GiftTreeGifts.Where(g => g.Id == giftId).ExecuteUpdateAsync(s => s.SetProperty(g => g.HoldUntil, (DateTime?)null), ct);
            gift.HoldUntil = null; gift.Status = GiftStatus.Paid; gift.PaidAt = nowUtc;

            var stole = previousStar != null && GiftTreeRules.StealsStar(ev, previousStar, gift);

            // Con «Se abren solos», un regalo para un día ya desbloqueado se abre en el momento del pago.
            if (GiftTreeModeration.AutoOpens(GiftTreeSettingsRules.Parse(ev.Settings), gift, ev, nowUtc)
                && await OpenAsync(db, ev, giftId, nowUtc, ct))
            {
                gift.Status = GiftStatus.Opened; gift.OpenedAt = nowUtc;
            }
            return new PaidResult(gift, false, stole, stole ? previousStar!.Id : null);
        }

        /// <summary>Devolución o contracargo: deja de contar y suelta su lugar.</summary>
        public static Task<int> MarkRefundedAsync(DecatronDbContext db, long giftId, DateTime nowUtc, CancellationToken ct = default)
            => db.GiftTreeGifts.Where(g => g.Id == giftId && g.Status != GiftStatus.Refunded)
                .ExecuteUpdateAsync(s => s.SetProperty(g => g.Status, GiftStatus.Refunded).SetProperty(g => g.Zone, (string?)null)
                    .SetProperty(g => g.Slot, (short?)null).SetProperty(g => g.UpdatedAt, nowUtc), ct);

        /// <summary>El streamer abre un regalo (solo pagado y con el día desbloqueado).</summary>
        public static async Task<bool> OpenAsync(DecatronDbContext db, GiftTreeEvent ev, long giftId, DateTime nowUtc, CancellationToken ct = default)
        {
            var g = await db.GiftTreeGifts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == giftId && x.EventId == ev.Id, ct);
            if (g == null || !GiftTreeRules.CanOpen(g, ev, nowUtc)) return false;
            return await db.GiftTreeGifts.Where(x => x.Id == giftId && x.Status == GiftStatus.Paid)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, GiftStatus.Opened).SetProperty(x => x.OpenedAt, nowUtc)
                    .SetProperty(x => x.UpdatedAt, nowUtc), ct) == 1;
        }

        /// <summary>Un reporte por persona y regalo; devuelve false si ya lo había reportado.</summary>
        public static async Task<bool> ReportAsync(DecatronDbContext db, long giftId, string platform, string userId, string reason, DateTime nowUtc, CancellationToken ct = default)
        {
            if (await db.GiftTreeReports.AnyAsync(x => x.GiftId == giftId && x.ReporterPlatform == platform && x.ReporterUserId == userId, ct)) return false;
            var r = new GiftTreeReport { GiftId = giftId, ReporterPlatform = platform, ReporterUserId = userId, Reason = reason, CreatedAt = nowUtc };
            db.GiftTreeReports.Add(r);
            try { await db.SaveChangesAsync(ct); return true; }
            catch (DbUpdateException ex) when (IsUnique(ex)) { db.Entry(r).State = EntityState.Detached; return false; }
        }

        // ------------------------------------------------------------------ Moderación (A5)

        /// <summary>Aprueba o rechaza el dibujo de un regalo del evento. Devuelve false si no hay dibujo que revisar.</summary>
        public static async Task<bool> ReviewDrawingAsync(DecatronDbContext db, GiftTreeEvent ev, long giftId, bool approve, long byUserId, DateTime nowUtc, CancellationToken ct = default)
        {
            var g = await db.GiftTreeGifts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == giftId && x.EventId == ev.Id, ct);
            if (g == null || !GiftTreeModeration.CanReviewDrawing(g)) return false;
            var status = approve ? "approved" : "rejected";
            // Condición sobre la ruta: si quien regaló cambió el dibujo en el mismo instante, no se aprueba el nuevo sin verlo.
            return await db.GiftTreeGifts.Where(x => x.Id == giftId && x.DrawingPath == g.DrawingPath && x.UpdatedAt == g.UpdatedAt)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.DrawingStatus, status).SetProperty(x => x.DrawingReviewedBy, byUserId)
                    .SetProperty(x => x.DrawingReviewedAt, nowUtc), ct) == 1;
        }

        /// <summary>Oculta o vuelve a mostrar un regalo. Al ocultarlo, sus reportes abiertos quedan atendidos.</summary>
        public static async Task<bool> SetHiddenAsync(DecatronDbContext db, GiftTreeEvent ev, long giftId, bool hidden, long byUserId, DateTime nowUtc, CancellationToken ct = default)
        {
            var g = await db.GiftTreeGifts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == giftId && x.EventId == ev.Id, ct);
            if (g == null || !GiftTreeModeration.CanHide(g)) return false;
            await db.GiftTreeGifts.Where(x => x.Id == giftId).ExecuteUpdateAsync(u => u
                .SetProperty(x => x.Hidden, hidden)
                .SetProperty(x => x.HiddenBy, hidden ? byUserId : (long?)null)
                .SetProperty(x => x.HiddenAt, hidden ? nowUtc : (DateTime?)null), ct);
            if (hidden) await CloseReportsAsync(db, new[] { giftId }, "actioned", byUserId, nowUtc, ct);
            return true;
        }

        /// <summary>Cierra los reportes abiertos de esos regalos (actioned = se actuó, dismissed = descartado).</summary>
        public static Task<int> CloseReportsAsync(DecatronDbContext db, IReadOnlyCollection<long> giftIds, string status, long byUserId, DateTime nowUtc, CancellationToken ct = default)
            => db.GiftTreeReports.Where(r => giftIds.Contains(r.GiftId) && r.Status == "open")
                .ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, status).SetProperty(r => r.ReviewedBy, byUserId)
                    .SetProperty(r => r.ReviewedAt, nowUtc), ct);

        /// <summary>Descarta un reporte abierto de un regalo del evento.</summary>
        public static Task<int> DismissReportAsync(DecatronDbContext db, GiftTreeEvent ev, long reportId, long byUserId, DateTime nowUtc, CancellationToken ct = default)
            => db.GiftTreeReports.Where(r => r.Id == reportId && r.Status == "open" && db.GiftTreeGifts.Any(g => g.Id == r.GiftId && g.EventId == ev.Id))
                .ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, "dismissed").SetProperty(r => r.ReviewedBy, byUserId)
                    .SetProperty(r => r.ReviewedAt, nowUtc), ct);

        public static Task<bool> IsBlockedAsync(DecatronDbContext db, long ownerId, string platform, string userId, CancellationToken ct = default)
            => db.GiftTreeBlocks.AnyAsync(b => b.ChannelOwnerId == ownerId && b.DonorPlatform == platform && b.DonorUserId == userId, ct);

        /// <summary>
        /// Bloquea a quien dejó el regalo (en el canal, para todos los años). Con <paramref name="hideExisting"/> oculta además todos
        /// sus regalos del evento. Sus reportes abiertos quedan atendidos. Devuelve el bloqueo (el que ya existía si lo había).
        /// </summary>
        public static async Task<GiftTreeBlock?> BlockDonorAsync(DecatronDbContext db, GiftTreeEvent ev, long giftId, string? reason, bool hideExisting,
            long byUserId, DateTime nowUtc, CancellationToken ct = default)
        {
            var g = await db.GiftTreeGifts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == giftId && x.EventId == ev.Id, ct);
            if (g == null) return null;
            var block = await db.GiftTreeBlocks.FirstOrDefaultAsync(b => b.ChannelOwnerId == ev.ChannelOwnerId
                && b.DonorPlatform == g.DonorPlatform && b.DonorUserId == g.DonorUserId, ct);
            if (block == null)
            {
                block = new GiftTreeBlock
                {
                    ChannelOwnerId = ev.ChannelOwnerId, DonorPlatform = g.DonorPlatform, DonorUserId = g.DonorUserId,
                    DonorDisplay = g.DonorDisplay, Reason = GiftTreeModeration.CleanBlockReason(reason), CreatedBy = byUserId, CreatedAt = nowUtc,
                };
                db.GiftTreeBlocks.Add(block);
                try { await db.SaveChangesAsync(ct); }
                catch (DbUpdateException ex) when (IsUnique(ex))
                {
                    db.Entry(block).State = EntityState.Detached;
                    block = await db.GiftTreeBlocks.AsNoTracking().FirstAsync(b => b.ChannelOwnerId == ev.ChannelOwnerId
                        && b.DonorPlatform == g.DonorPlatform && b.DonorUserId == g.DonorUserId, ct);
                }
            }
            var theirs = await db.GiftTreeGifts.Where(x => x.EventId == ev.Id && x.DonorPlatform == g.DonorPlatform && x.DonorUserId == g.DonorUserId)
                .Select(x => x.Id).ToListAsync(ct);
            if (hideExisting)
                await db.GiftTreeGifts.Where(x => theirs.Contains(x.Id) && !x.Hidden && (x.Status == GiftStatus.Paid || x.Status == GiftStatus.Opened))
                    .ExecuteUpdateAsync(u => u.SetProperty(x => x.Hidden, true).SetProperty(x => x.HiddenBy, byUserId).SetProperty(x => x.HiddenAt, nowUtc), ct);
            await CloseReportsAsync(db, theirs, "actioned", byUserId, nowUtc, ct);
            return block;
        }

        /// <summary>Quita un bloqueo del canal (no vuelve a mostrar los regalos ocultos: eso se hace uno por uno).</summary>
        public static Task<int> UnblockAsync(DecatronDbContext db, long ownerId, long blockId, CancellationToken ct = default)
            => db.GiftTreeBlocks.Where(b => b.Id == blockId && b.ChannelOwnerId == ownerId).ExecuteDeleteAsync(ct);

        /// <summary>
        /// Apertura automática: en los eventos con «Se abren solos», abre los regalos pagados de los días ya desbloqueados.
        /// Devuelve los ids abiertos (para el correo y el overlay).
        /// </summary>
        public static async Task<List<long>> AutoOpenDueAsync(DecatronDbContext db, DateTime nowUtc, CancellationToken ct = default)
        {
            var opened = new List<long>();
            var events = await db.GiftTreeEvents.AsNoTracking().Where(e => e.Status != "draft").ToListAsync(ct);
            foreach (var ev in events)
            {
                if (GiftTreeSettingsRules.Parse(ev.Settings).OpenMode != "auto") continue;
                var last = GiftTreeModeration.LastUnlockedDay(ev, nowUtc);
                if (last == 0) continue;
                var ids = await db.GiftTreeGifts.Where(g => g.EventId == ev.Id && g.Status == GiftStatus.Paid && g.Day <= last)
                    .Select(g => g.Id).ToListAsync(ct);
                foreach (var id in ids)
                    if (await OpenAsync(db, ev, id, nowUtc, ct)) opened.Add(id);
            }
            return opened;
        }

        private static bool IsUnique(Exception ex)
        {
            for (var e = ex; e != null; e = e.InnerException)
                if (e is PostgresException pg && pg.SqlState == PostgresErrorCodes.UniqueViolation) return true;
            return false;
        }
    }
}
