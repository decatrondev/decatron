using System;
using System.Linq;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.GiftTree;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Decatron.Tests;

/// <summary>Árbol de regalos A4a: reglas de la página pública y modo prueba sobre la base (decatron_schema, revierte).</summary>
public class GiftTreePublicTests
{
    private static GiftTreeEvent Ev() => new()
    {
        Id = 1, Year = 2026, Month = 12, FirstDay = 1, LastDay = 25, Status = "active", TimeZone = "America/Lima",
        Currency = "USD", MinAmountUsd = 2m, TreeSlots = 40, UnderSlots = 16, StarEnabled = true,
        SizeMediumUsd = 5, SizeLargeUsd = 10, SizeGiantUsd = 50,
    };

    private static GiftTreeGiftInput Input(Action<GiftTreeGiftInput>? f = null)
    {
        var i = new GiftTreeGiftInput { Day = 12, Zone = "tree", Slot = 3, OrnamentKey = "ball-red", Amount = 5m, Provider = "mercadopago" };
        f?.Invoke(i);
        return i;
    }

    [Fact(DisplayName = "Árbol A4a: validación del regalo (día, zona, lugar, adorno, anónimo, correo, mensaje, medio)")]
    public void Validate()
    {
        var ev = Ev();
        var s = new GiftTreeSettings();
        Assert.Null(GiftTreePublic.Validate(Input(), ev, s, "hola"));
        Assert.Equal("invalid_day", GiftTreePublic.Validate(Input(i => i.Day = 26), ev, s, null));
        Assert.Equal("invalid_zone", GiftTreePublic.Validate(Input(i => i.Zone = "sack"), ev, s, null));
        Assert.Equal("invalid_slot", GiftTreePublic.Validate(Input(i => i.Slot = 40), ev, s, null));
        Assert.Equal("invalid_slot", GiftTreePublic.Validate(Input(i => { i.Zone = "room"; i.OrnamentKey = "wrap-red"; }), ev, s, null)); // el salón no lleva lugar
        Assert.Null(GiftTreePublic.Validate(Input(i => { i.Zone = "room"; i.Slot = null; i.OrnamentKey = "wrap-red"; }), ev, s, null));
        Assert.Equal("invalid_ornament", GiftTreePublic.Validate(Input(i => i.OrnamentKey = "wrap-red"), ev, s, null));
        Assert.Equal("invalid_ornament", GiftTreePublic.Validate(Input(i => { i.Zone = "under"; i.OrnamentKey = "bell"; }), ev, s, null));
        Assert.Equal("anonymous_disabled", GiftTreePublic.Validate(Input(i => i.Anonymous = true), ev, new GiftTreeSettings { AllowAnonymous = false }, null));
        Assert.Equal("invalid_email", GiftTreePublic.Validate(Input(i => i.Email = "no-es-correo"), ev, s, null));
        Assert.Equal("email_disabled", GiftTreePublic.Validate(Input(i => i.Email = "a@b.cl"), ev, new GiftTreeSettings { AllowEmailNotify = false }, null));
        Assert.Equal("message_too_long", GiftTreePublic.Validate(Input(), ev, s, new string('a', 501)));
        Assert.Equal("amount", GiftTreePublic.Validate(Input(i => i.Amount = 0), ev, s, null));
        Assert.Equal("invalid_provider", GiftTreePublic.Validate(Input(i => i.Provider = "culqi"), ev, s, null));
    }

    [Fact(DisplayName = "Árbol A4a: mensaje limpio, identidad por plataforma, mínimo en moneda local, motivo del reporte")]
    public void Helpers()
    {
        Assert.Null(GiftTreePublic.CleanMessage("   \n "));
        Assert.Equal("hola\n\n\nchau", GiftTreePublic.CleanMessage("hola\r\n\n\n\n\n\nchau\u0007"));
        Assert.Equal("a b", GiftTreePublic.CleanMessage("a\tb"));
        Assert.Equal(("kick", "55"), GiftTreePublic.DonorIdentity("kick", "1", "55"));
        Assert.Equal(("twitch", "1"), GiftTreePublic.DonorIdentity("twitch", "1", null));
        Assert.Null(GiftTreePublic.DonorIdentity("kick", "1", null));
        Assert.Null(GiftTreePublic.DonorIdentity("email", null, null));
        // 2 US$ con 1 CLP = 0,00105 USD → 1905 CLP (sin decimales, hacia arriba); en USD queda 2.
        Assert.Equal(1905m, GiftTreePublic.MinInCurrency(Ev(), 0.00105m, true));
        Assert.Equal(2m, GiftTreePublic.MinInCurrency(Ev(), 1m, false));
        Assert.Equal("uno dos", GiftTreePublic.CleanReason(" uno \n dos "));
        Assert.Equal(GiftTreePublic.MaxReportReason, GiftTreePublic.CleanReason(new string('x', 400))!.Length);
    }

    [Fact(DisplayName = "Árbol A8a: la imagen para compartir nunca muestra a un anónimo u oculto, la genere quien la genere")]
    public void SharedDonor()
    {
        var g = new GiftTreeGift { DonorDisplay = "Ana", DonorAvatar = "a.png", Anonymous = true };
        Assert.Equal(new SharedDonorView(true, null, null), GiftTreePublic.SharedDonor(g));
        g.Anonymous = false;
        Assert.Equal(new SharedDonorView(false, "Ana", "a.png"), GiftTreePublic.SharedDonor(g));
        g.Hidden = true;
        Assert.Equal(new SharedDonorView(true, null, null), GiftTreePublic.SharedDonor(g));
    }

    [Fact(DisplayName = "Árbol A4a: qué ve cada quien (mensaje, anónimo) y qué lugares quedan bloqueados")]
    public void Visibility()
    {
        var now = new DateTime(2026, 12, 12, 12, 0, 0, DateTimeKind.Utc);
        var g = new GiftTreeGift { DonorPlatform = "twitch", DonorUserId = "9", DonorDisplay = "Ana", DonorAvatar = "a.png", Anonymous = true, Status = GiftStatus.Paid, Message = "secreto" };
        var publico = new GiftViewer(false, "twitch:1");
        var duena = new GiftViewer(true, null);
        var autora = new GiftViewer(false, "twitch:9");
        Assert.False(GiftTreePublic.CanSeeContent(g, publico));
        Assert.True(GiftTreePublic.CanSeeContent(g, duena));
        Assert.True(GiftTreePublic.CanSeeContent(g, autora));
        Assert.Equal((null, null), GiftTreePublic.PublicDonor(g, publico));
        Assert.Equal(("Ana", "a.png"), GiftTreePublic.PublicDonor(g, duena));
        g.Status = GiftStatus.Opened;
        Assert.True(GiftTreePublic.CanSeeContent(g, publico));
        g.Hidden = true;
        Assert.False(GiftTreePublic.CanSeeContent(g, publico)); // oculto por moderación

        Assert.True(GiftTreePublic.BlocksSlot(new GiftTreeGift { Slot = 1, Status = GiftStatus.Paid }, now));
        Assert.True(GiftTreePublic.BlocksSlot(new GiftTreeGift { Slot = 1, Status = GiftStatus.PendingPayment, HoldUntil = now.AddMinutes(5) }, now));
        Assert.False(GiftTreePublic.BlocksSlot(new GiftTreeGift { Slot = 1, Status = GiftStatus.PendingPayment, HoldUntil = now.AddMinutes(-1) }, now));
        Assert.False(GiftTreePublic.BlocksSlot(new GiftTreeGift { Slot = 1, Status = GiftStatus.Cancelled }, now));
        Assert.Equal("giant", GiftTreePublic.SizeKey(Ev(), 50m));
    }

    [Fact(DisplayName = "Árbol A4a: modo prueba en la base (canal de prueba, regalo marcado, borrado al salir)")]
    public async Task TestModeDb()
    {
        var conn = Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
        if (string.IsNullOrWhiteSpace(conn)) return;
        await using var c = TenantNpgsql.Create(conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        var t0 = new DateTime(2026, 12, 12, 15, 0, 0, DateTimeKind.Utc);
        db.MercadoPagoTestChannels.Add(new MercadoPagoTestChannel { ChannelOwnerId = -778, CreatedBy = 1, CreatedAt = t0 });
        await db.SaveChangesAsync();
        Assert.True(await db.MercadoPagoTestChannels.AnyAsync(t => t.ChannelOwnerId == -778));

        var ev = await GiftTreeStore.GetOrCreateEventAsync(db, -778, "test-arbol-prueba", 2026, "America/Lima", "USD", t0);
        ev.Status = "active"; await db.SaveChangesAsync();
        var gift = (await GiftTreeStore.CreatePendingAsync(db, ev, new NewGift(12, "tree", 0, "ball-red", "twitch", "u1", "u1", "U1", null, false, null, "hola", 5m, 5m, "mercadopago"), t0)).Gift!;
        await db.GiftTreeGifts.Where(g => g.Id == gift.Id).ExecuteUpdateAsync(u => u.SetProperty(g => g.TestMode, true));
        Assert.NotNull(await GiftTreeStore.MarkPaidAsync(db, gift.Id, t0));

        // La página en modo real no ve el regalo de prueba; en modo prueba sí.
        Assert.Equal(0, await db.GiftTreeGifts.CountAsync(g => g.EventId == ev.Id && !g.TestMode));
        Assert.Equal(1, await db.GiftTreeGifts.CountAsync(g => g.EventId == ev.Id && g.TestMode && g.Status == GiftStatus.Paid));

        // Salir del modo prueba: mismo borrado que MercadoPagoTestAdminController.Remove.
        var events = db.GiftTreeEvents.Where(e => e.ChannelOwnerId == -778).Select(e => e.Id);
        Assert.Equal(1, await db.GiftTreeGifts.Where(g => g.TestMode && events.Contains(g.EventId)).ExecuteDeleteAsync());
        Assert.Empty(await GiftTreeStore.OccupiedAsync(db, ev.Id, "tree"));
        await tx.RollbackAsync();
    }
}
