using System;
using System.Collections.Generic;
using System.Linq;
using Decatron.Core.Models;
using Decatron.Services.GiftTree;
using Xunit;

namespace Decatron.Tests;

/// <summary>Árbol de regalos A1: reglas puras (días, desbloqueo, montos, tamaños, lugares, estrella, rankings, metas).</summary>
public class GiftTreeRulesTests
{
    private static GiftTreeEvent Ev(string tz = "America/Lima", short unlockMinute = 0) => new()
    {
        Id = 1, Year = 2026, Month = 12, FirstDay = 1, LastDay = 25, TimeZone = tz, UnlockMinute = unlockMinute,
        MinAmountUsd = 1m, SizeMediumUsd = 5m, SizeLargeUsd = 10m, SizeGiantUsd = 50m, StarEnabled = true, TreeSlots = 4, UnderSlots = 2, Status = "active",
    };

    private static long _id;
    private static GiftTreeGift G(string user, decimal usd, string status = GiftStatus.Paid, bool anon = false, int day = 10, int minute = 0, string zone = GiftZones.Tree)
        => new()
        {
            Id = ++_id, EventId = 1, Day = (short)day, DonorPlatform = "twitch", DonorUserId = user, DonorLogin = user, DonorDisplay = user.ToUpper(),
            Anonymous = anon, AmountUsd = usd, Amount = usd, Status = status, Zone = zone,
            PaidAt = new DateTime(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc).AddMinutes(minute), CreatedAt = new DateTime(2026, 12, 5, 11, 0, 0, DateTimeKind.Utc),
        };

    [Fact(DisplayName = "Árbol: el día se desbloquea a la medianoche local del streamer")]
    public void Unlock_Local_Midnight()
    {
        var lima = Ev("America/Lima");                 // UTC-5
        Assert.Equal(new DateTime(2026, 12, 24, 5, 0, 0), RoundTrip(GiftTreeRules.UnlockAtUtc(lima, 24)));
        var santiago = Ev("America/Santiago");         // UTC-3 en diciembre (horario de verano)
        Assert.Equal(new DateTime(2026, 12, 25, 3, 0, 0), RoundTrip(GiftTreeRules.UnlockAtUtc(santiago, 25)));
        var conHora = Ev("America/Lima", 20 * 60);     // a las 20:00
        Assert.Equal(new DateTime(2026, 12, 25, 1, 0, 0), RoundTrip(GiftTreeRules.UnlockAtUtc(conHora, 24)));

        Assert.False(GiftTreeRules.IsUnlocked(lima, 24, new DateTime(2026, 12, 24, 4, 59, 59, DateTimeKind.Utc)));
        Assert.True(GiftTreeRules.IsUnlocked(lima, 24, new DateTime(2026, 12, 24, 5, 0, 0, DateTimeKind.Utc)));
    }

    private static DateTime RoundTrip(DateTime d) => new(d.Year, d.Month, d.Day, d.Hour, d.Minute, d.Second);

    [Fact(DisplayName = "Árbol: zona horaria inválida cae en UTC; días válidos 1 al 25; día actual")]
    public void Days_And_Zone()
    {
        var ev = Ev("Marte/Base");
        Assert.Equal(new DateTime(2026, 12, 3, 0, 0, 0), RoundTrip(GiftTreeRules.UnlockAtUtc(ev, 3)));
        Assert.False(GiftTreeRules.IsValidTimeZone("Marte/Base"));
        Assert.True(GiftTreeRules.IsValidTimeZone("America/Santiago"));
        Assert.True(GiftTreeRules.IsValidDay(ev, 1));
        Assert.True(GiftTreeRules.IsValidDay(ev, 25));
        Assert.False(GiftTreeRules.IsValidDay(ev, 0));
        Assert.False(GiftTreeRules.IsValidDay(ev, 26));

        var lima = Ev();
        Assert.Equal(0, GiftTreeRules.CurrentDay(lima, new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc)));
        Assert.Equal(11, GiftTreeRules.CurrentDay(lima, new DateTime(2026, 12, 11, 20, 0, 0, DateTimeKind.Utc)));
        Assert.Equal(10, GiftTreeRules.CurrentDay(lima, new DateTime(2026, 12, 11, 4, 0, 0, DateTimeKind.Utc))); // aún 10 en Lima
        Assert.Equal(26, GiftTreeRules.CurrentDay(lima, new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc)));
    }

    [Fact(DisplayName = "Árbol: mínimo nunca baja de 1 US$; tamaños por monto; umbrales que suben")]
    public void Amounts_And_Sizes()
    {
        var ev = Ev();
        ev.MinAmountUsd = 0.5m;
        Assert.Equal(1m, GiftTreeRules.MinUsd(ev));
        Assert.False(GiftTreeRules.MeetsMinimum(ev, 0.99m));
        Assert.True(GiftTreeRules.MeetsMinimum(ev, 1m));
        ev.MinAmountUsd = 3m;
        Assert.False(GiftTreeRules.MeetsMinimum(ev, 2.99m));

        Assert.Equal(GiftSize.Small, GiftTreeRules.Size(ev, 1m));
        Assert.Equal(GiftSize.Medium, GiftTreeRules.Size(ev, 5m));
        Assert.Equal(GiftSize.Large, GiftTreeRules.Size(ev, 10m));
        Assert.Equal(GiftSize.Giant, GiftTreeRules.Size(ev, 50m));
        Assert.Equal(1.07m, GiftTreeRules.ToUsd(1000m, 0.00107m)); // 1000 CLP

        Assert.True(GiftTreeRules.ValidSizeThresholds(1, 5, 10, 50));
        Assert.True(GiftTreeRules.ValidSizeThresholds(1, 1, 10, 50));
        Assert.False(GiftTreeRules.ValidSizeThresholds(0.5m, 5, 10, 50));
        Assert.False(GiftTreeRules.ValidSizeThresholds(1, 10, 10, 50));
        Assert.False(GiftTreeRules.ValidSizeThresholds(5, 3, 10, 50));
    }

    [Fact(DisplayName = "Árbol: estado visible, editar hasta el desbloqueo, borrar solo sin cobro, abrir solo desbloqueado")]
    public void States()
    {
        var ev = Ev();
        var antes = new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
        var despues = new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
        var g = G("ana", 3m, day: 10);

        Assert.Equal(GiftView.Locked, GiftTreeRules.View(g, ev, antes));
        Assert.Equal(GiftView.Unlocked, GiftTreeRules.View(g, ev, despues));
        Assert.True(GiftTreeRules.CanEdit(g, ev, antes));
        Assert.False(GiftTreeRules.CanEdit(g, ev, despues));
        Assert.False(GiftTreeRules.CanDelete(g));
        Assert.False(GiftTreeRules.CanOpen(g, ev, antes));
        Assert.True(GiftTreeRules.CanOpen(g, ev, despues));

        g.Hidden = true;
        Assert.Equal(GiftView.Hidden, GiftTreeRules.View(g, ev, despues));
        Assert.False(GiftTreeRules.CanEdit(g, ev, antes));

        var pend = G("luis", 3m, GiftStatus.PendingPayment);
        Assert.Equal(GiftView.PendingPayment, GiftTreeRules.View(pend, ev, despues));
        Assert.True(GiftTreeRules.CanDelete(pend));
        Assert.False(GiftTreeRules.CanOpen(pend, ev, despues));

        Assert.Equal(GiftView.Opened, GiftTreeRules.View(G("x", 1m, GiftStatus.Opened), ev, despues));
        Assert.Equal(GiftView.Refunded, GiftTreeRules.View(G("x", 1m, GiftStatus.Refunded), ev, despues));

        // Un día que ya pasó se desbloquea al instante.
        var pasado = G("mar", 2m, day: 3);
        Assert.Equal(GiftView.Unlocked, GiftTreeRules.View(pasado, ev, antes));
    }

    [Fact(DisplayName = "Árbol: lugar del primero que llega, otro libre de la zona, saco si está lleno; el salón se apila")]
    public void Placement()
    {
        var ev = Ev(); // 4 en el árbol, 2 bajo el árbol
        Assert.Equal(new Placement("tree", 2), GiftTreeRules.Place(ev, "tree", 2, new HashSet<short>()));
        Assert.Equal(new Placement("tree", 0), GiftTreeRules.Place(ev, "tree", 2, new HashSet<short> { 2 }));
        Assert.Equal(new Placement("tree", 3), GiftTreeRules.Place(ev, "tree", 2, new HashSet<short> { 0, 1, 2 }));
        Assert.Equal(new Placement("sack", null), GiftTreeRules.Place(ev, "tree", 1, new HashSet<short> { 0, 1, 2, 3 }));
        Assert.Equal(new Placement("sack", null), GiftTreeRules.Place(ev, "under", 0, new HashSet<short> { 0, 1 }));
        Assert.Equal(new Placement("room", null), GiftTreeRules.Place(ev, "room", null, new HashSet<short>()));

        Assert.True(GiftTreeRules.IsValidSlot(ev, "tree", 3));
        Assert.False(GiftTreeRules.IsValidSlot(ev, "tree", 4));
        Assert.False(GiftTreeRules.IsValidSlot(ev, "tree", null));
        Assert.True(GiftTreeRules.IsValidSlot(ev, "room", null));
        Assert.False(GiftTreeRules.IsValidSlot(ev, "room", 1));
        Assert.False(GiftZones.IsRequestable("sack")); // al saco no se pide, se cae
    }

    [Fact(DisplayName = "Árbol: la estrella es la propina más grande; empate = la primera; robar exige superar; apagable")]
    public void Star()
    {
        var ev = Ev();
        var a = G("ana", 20m, minute: 1);
        var b = G("luis", 20m, minute: 2);
        var c = G("mar", 30m, GiftStatus.Refunded);
        Assert.Same(a, GiftTreeRules.Star(ev, new[] { b, a, c }));

        Assert.False(GiftTreeRules.StealsStar(ev, a, b));
        Assert.True(GiftTreeRules.StealsStar(ev, a, G("pia", 20.01m)));
        Assert.True(GiftTreeRules.StealsStar(ev, null, G("pia", 1m)));

        ev.StarEnabled = false;
        Assert.Null(GiftTreeRules.Star(ev, new[] { a }));
        Assert.False(GiftTreeRules.StealsStar(ev, null, a));
    }

    [Fact(DisplayName = "Árbol: rankings por cantidad y por USD, anónimos sin nombre, empates, solo lo cobrado")]
    public void Rankings()
    {
        var gifts = new List<GiftTreeGift>
        {
            G("ana", 1m), G("ana", 1m), G("ana", 1m),      // 3 regalos, 3 US$
            G("luis", 50m),                                  // 1 regalo, 50 US$
            G("mar", 10m, anon: true), G("mar", 10m, anon: true), G("mar", 10m, anon: true), // 3, 30 US$, siempre anónimo
            G("pia", 99m, GiftStatus.PendingPayment),        // no cuenta
        };
        var byCount = GiftTreeRules.Ranking(gifts, byUsd: false);
        Assert.Equal(3, byCount.Count);
        Assert.Equal((1, "twitch:mar", true, ""), (byCount[0].Position, byCount[0].Key, byCount[0].Anonymous, byCount[0].Display)); // 3 regalos, más USD
        Assert.Equal((2, "ANA"), (byCount[1].Position, byCount[1].Display));
        Assert.Equal(3, byCount[2].Position);

        var byUsd = GiftTreeRules.Ranking(gifts, byUsd: true);
        Assert.Equal(new[] { "twitch:luis", "twitch:mar", "twitch:ana" }, byUsd.Select(r => r.Key));
        Assert.Equal(50m, byUsd[0].TotalUsd);

        // Empate en el mismo puesto.
        var tie = GiftTreeRules.Ranking(new[] { G("a", 5m), G("b", 5m), G("c", 1m) }, byUsd: true);
        Assert.Equal(new[] { 1, 1, 3 }, tie.Select(r => r.Position));

        // Quien regaló una vez con nombre se muestra con su nombre.
        var mixed = GiftTreeRules.Ranking(new[] { G("z", 1m, anon: true), G("z", 1m) }, byUsd: false);
        Assert.False(mixed[0].Anonymous);

        // Aviso en vivo: con 51 US$ ana pasa a ser primera en USD.
        Assert.Equal(1, GiftTreeRules.PositionIfAdded(gifts, "twitch:ana", 48m, byUsd: true));
        Assert.Equal(4, GiftTreeRules.PositionIfAdded(gifts, "twitch:nuevo", 1m, byUsd: true));
        Assert.Equal(1, GiftTreeRules.PositionIfAdded(gifts, "twitch:ana", 1m, byUsd: false));
    }

    [Fact(DisplayName = "Árbol: metas del salón con regalos cobrados; contador por día y saco")]
    public void Goals_And_Counters()
    {
        var ev = Ev();
        var goals = new[]
        {
            new GiftTreeGoal { Threshold = 10, DecorationKey = "elfo" },
            new GiftTreeGoal { Threshold = 3, DecorationKey = "guirnalda" },
            new GiftTreeGoal { Threshold = 5, DecorationKey = "reno" },
        };
        var gifts = new List<GiftTreeGift> { G("a", 1m, day: 1), G("b", 1m, day: 1), G("c", 1m, day: 24, zone: "sack"), G("d", 1m, GiftStatus.Opened, day: 25), G("e", 9m, GiftStatus.Refunded) };
        var p = GiftTreeRules.Goals(goals, gifts);
        Assert.Equal(4, p.PaidGifts);
        Assert.Equal(new[] { "guirnalda" }, p.Reached.Select(g => g.DecorationKey));
        Assert.Equal(("reno", 1), (p.Next!.DecorationKey, p.Remaining));

        var byDay = GiftTreeRules.CountByDay(ev, gifts);
        Assert.Equal(25, byDay.Count);
        Assert.Equal((2, 1, 1, 0), (byDay[1], byDay[24], byDay[25], byDay[10]));
        Assert.Equal(1, GiftTreeRules.SackCount(gifts));

        Assert.Null(GiftTreeRules.Goals(Array.Empty<GiftTreeGoal>(), gifts).Next);
    }

    [Fact(DisplayName = "Árbol A8b: el árbol termina al abrirse el último día o al cerrarse; personas distintas")]
    public void OverAndPeople()
    {
        var ev = Ev(); ev.Status = "active";
        // 25-dic 00:00 en Lima = 05:00 UTC
        Assert.False(GiftTreeRules.IsOver(ev, new DateTime(2026, 12, 25, 4, 59, 0, DateTimeKind.Utc)));
        Assert.True(GiftTreeRules.IsOver(ev, new DateTime(2026, 12, 25, 5, 0, 0, DateTimeKind.Utc)));
        ev.Status = "closed";
        Assert.True(GiftTreeRules.IsOver(ev, new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc)));

        var gifts = new[]
        {
            new GiftTreeGift { DonorPlatform = "twitch", DonorUserId = "1" },
            new GiftTreeGift { DonorPlatform = "twitch", DonorUserId = "1", Anonymous = true },
            new GiftTreeGift { DonorPlatform = "kick", DonorUserId = "1" },
            new GiftTreeGift { DonorPlatform = "twitch", DonorUserId = "2" },
        };
        Assert.Equal(3, GiftTreeRules.People(gifts));
        Assert.Equal(0, GiftTreeRules.People(Array.Empty<GiftTreeGift>()));
    }
}
