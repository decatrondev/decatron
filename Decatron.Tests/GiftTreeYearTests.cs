using System;
using System.Linq;
using System.Threading.Tasks;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.GiftTree;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Decatron.Tests;

/// <summary>Árbol de regalos A8d: árbol vigente por canal (no por año del calendario) y copia al año siguiente.</summary>
public class GiftTreeYearTests
{
    private static GiftTreeEvent Ev(int year, string status, long owner = 1) => new() { Id = year, ChannelOwnerId = owner, Year = year, Status = status, TimeZone = "America/Lima" };

    [Fact(DisplayName = "Árbol A8d: el vigente es el más reciente; el borrador solo para quien lo prepara")]
    public void PickCurrent()
    {
        var evs = new[] { Ev(2026, "active"), Ev(2027, "draft"), Ev(2025, "closed") };
        Assert.Equal(2027, GiftTreeStore.PickCurrent(evs, true)!.Year);
        Assert.Equal(2026, GiftTreeStore.PickCurrent(evs, false)!.Year); // el público sigue viendo 2026 en modo recuerdo
        Assert.Equal(2027, GiftTreeStore.PickCurrent(new[] { Ev(2026, "closed"), Ev(2027, "active") }, false)!.Year);
        Assert.Null(GiftTreeStore.PickCurrent(new[] { Ev(2026, "draft") }, false));
        Assert.Null(GiftTreeStore.PickCurrent(Array.Empty<GiftTreeEvent>(), true));
    }

    [Fact(DisplayName = "Árbol A8d: el año cambia a la medianoche del streamer y recién ahí se puede empezar el siguiente")]
    public void LocalYearAndNext()
    {
        // 1 de enero 04:59 UTC = 31 de diciembre 23:59 en Lima
        var before = new DateTime(2027, 1, 1, 4, 59, 0, DateTimeKind.Utc);
        var after = new DateTime(2027, 1, 1, 5, 0, 0, DateTimeKind.Utc);
        Assert.Equal(2026, GiftTreeRules.LocalYear("America/Lima", before));
        Assert.Equal(2027, GiftTreeRules.LocalYear("America/Lima", after));
        Assert.Equal(2027, GiftTreeRules.LocalYear("no/existe", before)); // zona inválida: UTC
        Assert.Null(GiftTreeRules.NextYear(Ev(2026, "active"), before));
        Assert.Equal(2027, GiftTreeRules.NextYear(Ev(2026, "active"), after));
        Assert.Null(GiftTreeRules.NextYear(Ev(2027, "draft"), after));
    }

    [Fact(DisplayName = "Árbol A8d: la copia lleva la configuración y queda en borrador")]
    public void Copy()
    {
        var from = new GiftTreeEvent
        {
            Id = 9, ChannelOwnerId = 5, ChannelName = "canal", Year = 2026, Month = 12, FirstDay = 1, LastDay = 24, Status = "closed",
            TimeZone = "America/Bogota", UnlockMinute = 600, Currency = "PEN", MinAmountUsd = 2, SizeMediumUsd = 6, SizeLargeUsd = 12, SizeGiantUsd = 60,
            StarEnabled = false, TreeVariant = "pink", Scene = "space", TreeSlots = 30, UnderSlots = 12, Settings = "{\"openMode\":\"auto\"}",
        };
        var now = new DateTime(2027, 11, 1, 0, 0, 0, DateTimeKind.Utc);
        var c = GiftTreeRules.CopyForYear(from, 2027, "usd", now);
        Assert.Equal((0L, 5L, "canal", 2027, "draft", "USD"), (c.Id, c.ChannelOwnerId, c.ChannelName, c.Year, c.Status, c.Currency));
        Assert.Equal((12, 1, 24, "America/Bogota", 600), ((int)c.Month, (int)c.FirstDay, (int)c.LastDay, c.TimeZone, (int)c.UnlockMinute));
        Assert.Equal((2m, 6m, 12m, 60m, false), (c.MinAmountUsd, c.SizeMediumUsd, c.SizeLargeUsd, c.SizeGiantUsd, c.StarEnabled));
        Assert.Equal(("pink", "space", 30, 12, from.Settings), (c.TreeVariant, c.Scene, (int)c.TreeSlots, (int)c.UnderSlots, c.Settings));
        Assert.Equal((now, now), (c.CreatedAt, c.UpdatedAt));
        Assert.Equal("PEN", GiftTreeRules.CopyForYear(from, 2027, "", now).Currency);
    }

    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");

    [Fact(DisplayName = "Árbol A8d en la base: empezar el año siguiente copia metas sin regalos, una sola vez, y pasa a ser el vigente")]
    public async Task Db()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        var now = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        var ev = await GiftTreeStore.GetOrCreateEventAsync(db, -781, "test-arbol-a8d", 2026, "America/Lima", "USD", now);
        ev.Status = "active"; ev.Scene = "space";
        db.GiftTreeGoals.Add(new GiftTreeGoal { EventId = ev.Id, Threshold = 5, DecorationKey = "garland", CreatedAt = now });
        db.GiftTreeGoals.Add(new GiftTreeGoal { EventId = ev.Id, Threshold = 15, DecorationKey = "snowman", Label = "Gigante", CreatedAt = now });
        await db.SaveChangesAsync();
        var gift = (await GiftTreeStore.CreatePendingAsync(db, ev,
            new NewGift(3, "room", null, "wrap-red", "twitch", "u1", "ana", "Ana", null, false, null, "Hola", 5m, 5m, "mercadopago"), now)).Gift!;
        await GiftTreeStore.MarkPaidAsync(db, gift.Id, now);

        var later = new DateTime(2027, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        var next = await GiftTreeStore.StartNextYearAsync(db, ev, 2027, "PEN", later);
        Assert.NotNull(next);
        Assert.Equal((2027, "draft", "space", "PEN"), (next!.Year, next.Status, next.Scene, next.Currency));
        var goals = await db.GiftTreeGoals.AsNoTracking().Where(g => g.EventId == next.Id).OrderBy(g => g.Threshold).ToListAsync();
        Assert.Equal(new[] { (5, "garland", (string?)null), (15, "snowman", "Gigante") }, goals.Select(g => (g.Threshold, g.DecorationKey, g.Label)));
        Assert.Equal(0, await db.GiftTreeGifts.CountAsync(g => g.EventId == next.Id));
        Assert.Equal(1, await db.GiftTreeGifts.CountAsync(g => g.EventId == ev.Id)); // el de 2026 queda intacto

        // Una sola vez
        Assert.Null(await GiftTreeStore.StartNextYearAsync(db, ev, 2027, "PEN", later));
        // El panel ve el nuevo; el público sigue con 2026 hasta que se active el de 2027
        Assert.Equal(2027, (await GiftTreeStore.CurrentEventAsync(db, -781))!.Year);
        Assert.Equal(2026, (await GiftTreeStore.CurrentByChannelAsync(db, "test-arbol-a8d", 0, true, false))!.Year);
        Assert.Equal(2027, (await GiftTreeStore.CurrentByChannelAsync(db, "test-arbol-a8d", -781, true, false))!.Year);

        await tx.RollbackAsync();
    }
}
