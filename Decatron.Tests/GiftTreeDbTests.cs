using Decatron.Core.Interfaces;
using Decatron.Data;
using Decatron.Services.GiftTree;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Decatron.Tests;

/// <summary>Árbol de regalos A1 sobre la base: apartar lugar, pagar, saco, estrella, reportes y RLS. Corre sobre decatron_schema (DECATRON_APP_CONN) y revierte.</summary>
public class GiftTreeDbTests
{
    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");

    private static NewGift Gift(string user, string zone, short? slot, decimal usd, int day = 20)
        => new(day, zone, slot, "bola-roja", "twitch", user, user, user, null, false, null, "Feliz Navidad", usd, usd, "mercadopago");

    [Fact(DisplayName = "Árbol A1: lugar apartado del primero, vencido se suelta, pagado sin lugar va a otro o al saco, estrella, reporte único y aislado por tenant")]
    public async Task Flow()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        var t0 = new DateTime(2026, 12, 12, 15, 0, 0, DateTimeKind.Utc);
        var ev = await GiftTreeStore.GetOrCreateEventAsync(db, -777, "test-arbol", 2026, "America/Santiago", "clp", t0);
        Assert.Equal(("draft", "CLP", "America/Santiago"), (ev.Status, ev.Currency, ev.TimeZone));
        Assert.Equal(ev.Id, (await GiftTreeStore.GetOrCreateEventAsync(db, -777, "test-arbol", 2026, "UTC", "USD", t0)).Id); // uno por año

        Assert.Equal("event_closed", (await GiftTreeStore.CreatePendingAsync(db, ev, Gift("ana", "tree", 0, 5m), t0)).Error);
        ev.Status = "active"; ev.TreeSlots = 2; ev.UnderSlots = 1;
        await db.SaveChangesAsync();

        Assert.Equal("below_minimum", (await GiftTreeStore.CreatePendingAsync(db, ev, Gift("ana", "tree", 0, 0.5m), t0)).Error);
        Assert.Equal("invalid_day", (await GiftTreeStore.CreatePendingAsync(db, ev, Gift("ana", "tree", 0, 5m, day: 26), t0)).Error);
        Assert.Equal("invalid_slot", (await GiftTreeStore.CreatePendingAsync(db, ev, Gift("ana", "tree", 2, 5m), t0)).Error);

        // ana aparta el lugar 0; luis no puede tomarlo mientras dure el apartado.
        var ana = (await GiftTreeStore.CreatePendingAsync(db, ev, Gift("ana", "tree", 0, 5m), t0)).Gift!;
        Assert.Equal(("tree", (short?)0), (ana.Zone, ana.Slot));
        Assert.Equal("slot_taken", (await GiftTreeStore.CreatePendingAsync(db, ev, Gift("luis", "tree", 0, 5m), t0.AddMinutes(5))).Error);

        // Se le vence el apartado: luis toma el 0 y paga. ana paga tarde y queda en el otro lugar libre (1).
        var t1 = t0 + GiftTreeRules.HoldTime + TimeSpan.FromMinutes(1);
        var luis = (await GiftTreeStore.CreatePendingAsync(db, ev, Gift("luis", "tree", 0, 30m), t1)).Gift!;
        var luisPaid = (await GiftTreeStore.MarkPaidAsync(db, luis.Id, t1))!;
        Assert.Equal(("tree", (short?)0, false), (luisPaid.Gift.Zone, luisPaid.Gift.Slot, luisPaid.StoleStar)); // primera estrella: no es robo
        var anaPaid = (await GiftTreeStore.MarkPaidAsync(db, ana.Id, t1.AddMinutes(1)))!;
        Assert.Equal(("tree", (short?)1), (anaPaid.Gift.Zone, anaPaid.Gift.Slot));

        // Pagar dos veces (aviso + vuelta) no cambia nada.
        Assert.True((await GiftTreeStore.MarkPaidAsync(db, ana.Id, t1.AddMinutes(2)))!.AlreadyPaid);

        // Árbol lleno: el siguiente cae al saco; el salón siempre recibe. pia supera a luis y roba la estrella.
        var mar = (await GiftTreeStore.CreatePendingAsync(db, ev, Gift("mar", "under", 0, 2m), t1)).Gift!;
        var pia = (await GiftTreeStore.CreatePendingAsync(db, ev, Gift("pia", "room", null, 40m), t1)).Gift!;
        await db.GiftTreeGifts.Where(g => g.Id == mar.Id).ExecuteUpdateAsync(s => s.SetProperty(g => g.Slot, (short?)null).SetProperty(g => g.Zone, (string?)null));
        await db.Database.ExecuteSqlRawAsync($"insert into gift_tree_gifts (event_id, day, requested_zone, zone, slot, ornament_key, donor_platform, donor_user_id, donor_login, donor_display, amount, currency, amount_usd, status) values ({ev.Id}, 3, 'under', 'under', 0, 'caja', 'twitch', 'otro', 'otro', 'otro', 1, 'CLP', 1, 'paid')");
        Assert.Equal("sack", (await GiftTreeStore.MarkPaidAsync(db, mar.Id, t1.AddMinutes(3)))!.Gift.Zone);
        var piaPaid = (await GiftTreeStore.MarkPaidAsync(db, pia.Id, t1.AddMinutes(4)))!;
        Assert.Equal(("room", true, luis.Id), (piaPaid.Gift.Zone, piaPaid.StoleStar, piaPaid.PreviousStarGiftId));

        // Abrir: el día 20 en Santiago se desbloquea el 20-12 a las 03:00 UTC.
        Assert.False(await GiftTreeStore.OpenAsync(db, ev, luis.Id, new DateTime(2026, 12, 20, 2, 59, 0, DateTimeKind.Utc)));
        Assert.True(await GiftTreeStore.OpenAsync(db, ev, luis.Id, new DateTime(2026, 12, 20, 3, 0, 0, DateTimeKind.Utc)));

        // Reporte una vez por persona; devolución suelta el lugar.
        Assert.True(await GiftTreeStore.ReportAsync(db, ana.Id, "twitch", "x1", "spam", t1));
        Assert.False(await GiftTreeStore.ReportAsync(db, ana.Id, "twitch", "x1", "spam", t1));
        Assert.Equal(1, await GiftTreeStore.MarkRefundedAsync(db, ana.Id, t1));
        Assert.DoesNotContain((short)1, await GiftTreeStore.OccupiedAsync(db, ev.Id, "tree"));

        var all = await db.GiftTreeGifts.AsNoTracking().Where(g => g.EventId == ev.Id).ToListAsync();
        Assert.Equal(pia.Id, GiftTreeRules.Star(ev, all)!.Id);
        Assert.Equal(1, GiftTreeRules.SackCount(all));

        // Otro tenant no ve nada del evento.
        await db.Database.ExecuteSqlRawAsync("select set_config('app.tenant_id', '9101', true)");
        Assert.Equal(0, await db.GiftTreeGifts.CountAsync(g => g.EventId == ev.Id));
        Assert.Equal(0, await db.GiftTreeEvents.CountAsync(e => e.Id == ev.Id));

        await tx.RollbackAsync();
    }
}
