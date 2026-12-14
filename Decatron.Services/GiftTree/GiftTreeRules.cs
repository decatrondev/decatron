using System;
using System.Collections.Generic;
using System.Linq;
using Decatron.Core.Models;

namespace Decatron.Services.GiftTree
{
    public enum GiftSize { Small, Medium, Large, Giant }

    /// <summary>Lo que ve cada quien de un regalo, calculado con el reloj (no se guarda).</summary>
    public enum GiftView { Draft, PendingPayment, Locked, Unlocked, Opened, Hidden, Refunded, Cancelled }

    public static class GiftZones
    {
        public const string Tree = "tree";
        public const string Under = "under";
        public const string Room = "room";
        public const string Sack = "sack";
        public static bool IsRequestable(string? z) => z is Tree or Under or Room;
        public static bool HasSlots(string? z) => z is Tree or Under;
    }

    public static class GiftStatus
    {
        public const string Draft = "draft";
        public const string PendingPayment = "pending_payment";
        public const string Paid = "paid";
        public const string Opened = "opened";
        public const string Refunded = "refunded";
        public const string Cancelled = "cancelled";
        /// <summary>Cuenta para rankings, metas, estrella y contadores: el dinero entró y no se devolvió.</summary>
        public static bool Counts(string s) => s is Paid or Opened;
    }

    public sealed record RankingRow(int Position, string Key, string Display, string? Avatar, bool Anonymous, int Gifts, decimal TotalUsd);
    public sealed record GoalProgress(int PaidGifts, IReadOnlyList<GiftTreeGoal> Reached, GiftTreeGoal? Next, int Remaining);
    public sealed record Placement(string Zone, short? Slot);

    /// <summary>
    /// Reglas puras del Árbol de regalos (sin red, sin base de datos, con el reloj por parámetro).
    /// Decisiones en .dev/plans/arbol-regalos/PLAN.md.
    /// </summary>
    public static class GiftTreeRules
    {
        /// <summary>Lo que dura apartado un lugar mientras se paga.</summary>
        public static readonly TimeSpan HoldTime = TimeSpan.FromMinutes(20);
        /// <summary>Piso de la plataforma: ningún regalo baja de 1 US$.</summary>
        public const decimal PlatformMinUsd = 1m;
        public const int MaxMessageText = 500;

        // ---------- Días y desbloqueo ----------

        public static bool IsValidDay(GiftTreeEvent ev, int day) => day >= ev.FirstDay && day <= ev.LastDay;

        /// <summary>Zona horaria del evento; si el id no existe, UTC.</summary>
        public static TimeZoneInfo Zone(GiftTreeEvent ev)
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(string.IsNullOrWhiteSpace(ev.TimeZone) ? "UTC" : ev.TimeZone); }
            catch { return TimeZoneInfo.Utc; }
        }

        public static bool IsValidTimeZone(string? id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            try { TimeZoneInfo.FindSystemTimeZoneById(id); return true; } catch { return false; }
        }

        /// <summary>Momento (UTC) en que se desbloquea el día: fecha local del evento + minuto de desbloqueo.</summary>
        public static DateTime UnlockAtUtc(GiftTreeEvent ev, int day)
        {
            var minute = Math.Clamp((int)ev.UnlockMinute, 0, 24 * 60 - 1);
            var local = new DateTime(ev.Year, ev.Month, day, 0, 0, 0, DateTimeKind.Unspecified).AddMinutes(minute);
            var tz = Zone(ev);
            // Una hora local que no existe (cambio de horario) se corre hacia adelante.
            while (tz.IsInvalidTime(local)) local = local.AddMinutes(30);
            return TimeZoneInfo.ConvertTimeToUtc(local, tz);
        }

        public static bool IsUnlocked(GiftTreeEvent ev, int day, DateTime nowUtc) => nowUtc >= UnlockAtUtc(ev, day);

        /// <summary>
        /// El árbol terminó (modo recuerdo, A8b): el evento está cerrado o ya se abrió el último día.
        /// Desde ahí no se aceptan regalos nuevos y la página solo se mira.
        /// </summary>
        public static bool IsOver(GiftTreeEvent ev, DateTime nowUtc) => ev.Status == "closed" || IsUnlocked(ev, ev.LastDay, nowUtc);

        /// <summary>Personas distintas que dejaron al menos un regalo (cada cuenta una vez, anónima o no).</summary>
        /// <summary>Año en la zona horaria del streamer (el año cambia a su medianoche, no a la de UTC).</summary>
        public static int LocalYear(string? timeZone, DateTime nowUtc)
        {
            var zone = Zone(new GiftTreeEvent { TimeZone = IsValidTimeZone(timeZone) ? timeZone! : "UTC" });
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc), zone).Year;
        }

        /// <summary>A8d: se puede empezar el árbol del año siguiente cuando en la zona del streamer ya es otro año.</summary>
        public static int? NextYear(GiftTreeEvent current, DateTime nowUtc)
        {
            var y = LocalYear(current.TimeZone, nowUtc);
            return y > current.Year ? y : null;
        }

        /// <summary>A8d: copia de la configuración para otro año, en borrador y sin nada de lo que pasó (regalos, metas aparte).</summary>
        public static GiftTreeEvent CopyForYear(GiftTreeEvent from, int year, string currency, DateTime nowUtc) => new()
        {
            ChannelOwnerId = from.ChannelOwnerId, ChannelName = from.ChannelName, Occasion = from.Occasion, Year = year,
            Month = from.Month, FirstDay = from.FirstDay, LastDay = from.LastDay, Status = "draft",
            TimeZone = from.TimeZone, UnlockMinute = from.UnlockMinute,
            Currency = string.IsNullOrWhiteSpace(currency) ? from.Currency : currency.ToUpperInvariant(),
            MinAmountUsd = from.MinAmountUsd, SizeMediumUsd = from.SizeMediumUsd, SizeLargeUsd = from.SizeLargeUsd, SizeGiantUsd = from.SizeGiantUsd,
            StarEnabled = from.StarEnabled, TreeVariant = from.TreeVariant, Scene = from.Scene,
            TreeSlots = from.TreeSlots, UnderSlots = from.UnderSlots, Settings = from.Settings,
            CreatedAt = nowUtc, UpdatedAt = nowUtc,
        };

        public static int People(IEnumerable<GiftTreeGift> counted) => counted.Select(DonorKey).Distinct().Count();

        /// <summary>Día del calendario de hoy en la hora local del evento (0 si aún no empieza, LastDay+1 si ya pasó).</summary>
        public static int CurrentDay(GiftTreeEvent ev, DateTime nowUtc)
        {
            var open = Enumerable.Range(ev.FirstDay, ev.LastDay - ev.FirstDay + 1).Where(d => IsUnlocked(ev, d, nowUtc)).ToList();
            if (open.Count == 0) return 0;
            if (open.Count == ev.LastDay - ev.FirstDay + 1 && nowUtc >= UnlockAtUtc(ev, ev.LastDay).AddDays(1)) return ev.LastDay + 1;
            return open.Max();
        }

        // ---------- Montos y tamaños ----------

        /// <summary>Mínimo efectivo en USD: el del streamer, nunca por debajo de 1 US$.</summary>
        public static decimal MinUsd(GiftTreeEvent ev) => Math.Max(PlatformMinUsd, ev.MinAmountUsd);

        public static bool MeetsMinimum(GiftTreeEvent ev, decimal amountUsd) => amountUsd >= MinUsd(ev);

        /// <summary>Equivalente en USD redondeado a centavos. rateToUsd = USD por 1 unidad de la moneda.</summary>
        public static decimal ToUsd(decimal amount, decimal rateToUsd) => Math.Round(amount * rateToUsd, 2, MidpointRounding.AwayFromZero);

        public static GiftSize Size(GiftTreeEvent ev, decimal amountUsd)
        {
            if (amountUsd >= ev.SizeGiantUsd) return GiftSize.Giant;
            if (amountUsd >= ev.SizeLargeUsd) return GiftSize.Large;
            if (amountUsd >= ev.SizeMediumUsd) return GiftSize.Medium;
            return GiftSize.Small;
        }

        /// <summary>Los umbrales de tamaño tienen que subir: mínimo ≤ mediano &lt; grande &lt; gigante.</summary>
        public static bool ValidSizeThresholds(decimal minUsd, decimal medium, decimal large, decimal giant)
            => minUsd >= PlatformMinUsd && medium >= minUsd && large > medium && giant > large;

        // ---------- Estado visible ----------

        public static GiftView View(GiftTreeGift g, GiftTreeEvent ev, DateTime nowUtc) => g.Status switch
        {
            GiftStatus.Draft => GiftView.Draft,
            GiftStatus.PendingPayment => GiftView.PendingPayment,
            GiftStatus.Refunded => GiftView.Refunded,
            GiftStatus.Cancelled => GiftView.Cancelled,
            _ when g.Hidden => GiftView.Hidden,
            GiftStatus.Opened => GiftView.Opened,
            _ => IsUnlocked(ev, g.Day, nowUtc) ? GiftView.Unlocked : GiftView.Locked,
        };

        /// <summary>Quien regala edita su regalo hasta que el día se desbloquea (y nunca uno devuelto u oculto).</summary>
        public static bool CanEdit(GiftTreeGift g, GiftTreeEvent ev, DateTime nowUtc)
            => g.Status is GiftStatus.Draft or GiftStatus.PendingPayment or GiftStatus.Paid
               && !g.Hidden && !IsUnlocked(ev, g.Day, nowUtc);

        /// <summary>Solo se borra lo que no tiene propina cobrada (borrador o pago sin completar).</summary>
        public static bool CanDelete(GiftTreeGift g) => g.Status is GiftStatus.Draft or GiftStatus.PendingPayment;

        /// <summary>El streamer abre un regalo pagado de un día ya desbloqueado.</summary>
        public static bool CanOpen(GiftTreeGift g, GiftTreeEvent ev, DateTime nowUtc)
            => g.Status == GiftStatus.Paid && IsUnlocked(ev, g.Day, nowUtc);

        public static bool HoldExpired(GiftTreeGift g, DateTime nowUtc)
            => g.Status is GiftStatus.Draft or GiftStatus.PendingPayment && g.Slot != null && g.HoldUntil != null && g.HoldUntil <= nowUtc;

        // ---------- Lugares ----------

        public static int Capacity(GiftTreeEvent ev, string zone) => zone switch
        {
            GiftZones.Tree => ev.TreeSlots,
            GiftZones.Under => ev.UnderSlots,
            _ => 0,
        };

        public static bool IsValidSlot(GiftTreeEvent ev, string zone, int? slot)
            => GiftZones.HasSlots(zone) ? slot != null && slot >= 0 && slot < Capacity(ev, zone) : slot == null;

        /// <summary>
        /// Dónde queda un regalo al pagarse. El lugar es del primero que llega: el pedido si está libre; si no, otro libre de la
        /// misma zona; si la zona está llena, el saco. El salón no tiene lugares (los regalos se apilan).
        /// </summary>
        public static Placement Place(GiftTreeEvent ev, string requestedZone, short? requestedSlot, ISet<short> occupied)
        {
            if (requestedZone == GiftZones.Room) return new Placement(GiftZones.Room, null);
            if (!GiftZones.HasSlots(requestedZone)) return new Placement(GiftZones.Sack, null);
            var cap = Capacity(ev, requestedZone);
            if (requestedSlot is short s && s >= 0 && s < cap && !occupied.Contains(s)) return new Placement(requestedZone, s);
            for (short i = 0; i < cap; i++)
                if (!occupied.Contains(i)) return new Placement(requestedZone, i);
            return new Placement(GiftZones.Sack, null);
        }

        // ---------- Estrella ----------

        /// <summary>La propina más grande se queda la punta; en empate, la primera que llegó (robar exige superar).</summary>
        public static GiftTreeGift? Star(GiftTreeEvent ev, IEnumerable<GiftTreeGift> gifts)
        {
            if (!ev.StarEnabled) return null;
            return gifts.Where(g => GiftStatus.Counts(g.Status))
                .OrderByDescending(g => g.AmountUsd).ThenBy(g => g.PaidAt ?? DateTime.MaxValue).ThenBy(g => g.Id)
                .FirstOrDefault();
        }

        /// <summary>¿Este regalo recién pagado le roba la estrella al que la tenía?</summary>
        public static bool StealsStar(GiftTreeEvent ev, GiftTreeGift? currentStar, GiftTreeGift newGift)
            => ev.StarEnabled && GiftStatus.Counts(newGift.Status)
               && (currentStar == null || (newGift.AmountUsd > currentStar.AmountUsd && newGift.Id != currentStar.Id));

        // ---------- Rankings ----------

        public static string DonorKey(GiftTreeGift g) => $"{g.DonorPlatform}:{g.DonorUserId}";

        /// <summary>
        /// Top regalando (por cantidad) o Top tippers (por USD). Agrupa por cuenta; quien regaló siempre en anónimo sale como
        /// anónimo (el público no ve su nombre). Mismo puesto solo con cantidad y USD iguales.
        /// </summary>
        public static List<RankingRow> Ranking(IEnumerable<GiftTreeGift> gifts, bool byUsd, int take = 10)
        {
            var groups = gifts.Where(g => GiftStatus.Counts(g.Status))
                .GroupBy(DonorKey)
                .Select(grp =>
                {
                    var last = grp.OrderByDescending(x => x.PaidAt ?? x.CreatedAt).First();
                    var anon = grp.All(x => x.Anonymous);
                    var named = grp.Where(x => !x.Anonymous).OrderByDescending(x => x.PaidAt ?? x.CreatedAt).FirstOrDefault() ?? last;
                    return new { grp.Key, Display = anon ? "" : named.DonorDisplay, Avatar = anon ? null : named.DonorAvatar, Anon = anon, Gifts = grp.Count(), Usd = grp.Sum(x => x.AmountUsd), First = grp.Min(x => x.PaidAt ?? x.CreatedAt) };
                })
                .OrderByDescending(x => byUsd ? x.Usd : x.Gifts).ThenByDescending(x => byUsd ? x.Gifts : x.Usd).ThenBy(x => x.First)
                .ToList();

            var rows = new List<RankingRow>();
            for (int i = 0; i < groups.Count && rows.Count < take; i++)
            {
                var x = groups[i];
                var pos = i + 1;
                if (i > 0)
                {
                    var prev = groups[i - 1];
                    var same = prev.Usd == x.Usd && prev.Gifts == x.Gifts; // mismo puesto solo si empatan en las dos cifras
                    if (same) pos = rows[^1].Position;
                }
                rows.Add(new RankingRow(pos, x.Key, x.Display, x.Avatar, x.Anon, x.Gifts, x.Usd));
            }
            return rows;
        }

        /// <summary>Puesto que tendría alguien si sumara este monto (aviso en vivo del modal). 1 = primero.</summary>
        public static int PositionIfAdded(IEnumerable<GiftTreeGift> gifts, string donorKey, decimal addUsd, bool byUsd)
        {
            var totals = gifts.Where(g => GiftStatus.Counts(g.Status)).GroupBy(DonorKey)
                .ToDictionary(g => g.Key, g => byUsd ? g.Sum(x => x.AmountUsd) : g.Count());
            totals.TryGetValue(donorKey, out var mine);
            mine += byUsd ? addUsd : 1;
            return 1 + totals.Count(kv => kv.Key != donorKey && kv.Value > mine);
        }

        // ---------- Metas del salón ----------

        public static GoalProgress Goals(IEnumerable<GiftTreeGoal> goals, IEnumerable<GiftTreeGift> gifts)
        {
            var paid = gifts.Count(g => GiftStatus.Counts(g.Status));
            var ordered = goals.OrderBy(g => g.Threshold).ToList();
            var reached = ordered.Where(g => g.Threshold <= paid).ToList();
            var next = ordered.FirstOrDefault(g => g.Threshold > paid);
            return new GoalProgress(paid, reached, next, next == null ? 0 : next.Threshold - paid);
        }

        // ---------- Contadores ----------

        /// <summary>Regalos pagados por día (para el contador de cada adorno del calendario).</summary>
        public static Dictionary<int, int> CountByDay(GiftTreeEvent ev, IEnumerable<GiftTreeGift> gifts)
        {
            var counts = Enumerable.Range(ev.FirstDay, ev.LastDay - ev.FirstDay + 1).ToDictionary(d => d, _ => 0);
            foreach (var g in gifts.Where(g => GiftStatus.Counts(g.Status)))
                if (counts.ContainsKey(g.Day)) counts[g.Day]++;
            return counts;
        }

        public static int SackCount(IEnumerable<GiftTreeGift> gifts) => gifts.Count(g => GiftStatus.Counts(g.Status) && g.Zone == GiftZones.Sack);
    }
}
