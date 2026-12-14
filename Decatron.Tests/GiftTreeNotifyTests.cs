using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.GiftTree;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Decatron.Tests;

/// <summary>Árbol de regalos A5e: aviso por correo al abrirse un regalo. Reglas, texto del correo y envío sobre la base (decatron_schema, revierte).</summary>
public class GiftTreeNotifyTests
{
    private static readonly DateTime Now = new(2026, 12, 20, 15, 0, 0, DateTimeKind.Utc);

    private static GiftTreeGift Opened(string? email = "ana@correo.pe", bool hidden = false, double hoursAgo = 1)
        => new() { Id = 7, Day = 20, Status = GiftStatus.Opened, NotifyEmail = email, Hidden = hidden, OpenedAt = Now.AddHours(-hoursAgo) };

    [Fact(DisplayName = "Árbol A5e: se avisa solo con correo, aviso permitido, regalo visible y dentro de 3 días")]
    public void SkipReason()
    {
        var on = new GiftTreeSettings { AllowEmailNotify = true };
        Assert.Null(GiftTreeNotify.SkipReason(Opened(), on, Now));
        Assert.Equal("no_email", GiftTreeNotify.SkipReason(Opened(email: " "), on, Now));
        Assert.Equal("disabled", GiftTreeNotify.SkipReason(Opened(), new GiftTreeSettings { AllowEmailNotify = false }, Now));
        Assert.Equal("hidden", GiftTreeNotify.SkipReason(Opened(hidden: true), on, Now));
        Assert.Equal("too_late", GiftTreeNotify.SkipReason(Opened(hoursAgo: 24 * 3 + 1), on, Now));
    }

    [Fact(DisplayName = "Árbol A5e: el correo escapa el nombre del streamer y enlaza al regalo")]
    public void Email()
    {
        var (subject, html) = GiftTreeNotify.Build("<b>Canal</b>", "MiCanal", Opened(), "https://decatron.net/");
        Assert.Contains("abrió tu regalo", subject);
        Assert.DoesNotContain("<b>Canal</b>", html);
        Assert.Contains("&lt;b&gt;Canal&lt;/b&gt;", html);
        Assert.Contains("https://decatron.net/tree/micanal?gift=7", html);
        Assert.Contains("día 20", html);
    }

    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");

    private static NewGift Gift(string user, string? email)
        => new(20, "room", null, "wrap-red", "twitch", user, user, user, null, false, email, "Hola", 5m, 5m, "mercadopago");

    [Fact(DisplayName = "Árbol A5e en la base: un solo correo por regalo, tope diario, ocultos y sin aviso quedan saltados")]
    public async Task Db()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        var ev = await GiftTreeStore.GetOrCreateEventAsync(db, -780, "test-arbol-a5e", 2026, "UTC", "USD", Now);
        ev.Status = "active";
        await db.SaveChangesAsync();

        async Task<GiftTreeGift> PaidOpened(string user, string? email)
        {
            var g = (await GiftTreeStore.CreatePendingAsync(db, ev, Gift(user, email), Now.AddDays(-2))).Gift!;
            await GiftTreeStore.MarkPaidAsync(db, g.Id, Now.AddDays(-2));
            Assert.True(await GiftTreeStore.OpenAsync(db, ev, g.Id, Now.AddMinutes(-5)));
            return g;
        }
        var ana = await PaidOpened("ana", "ana@correo.pe");
        var beto = await PaidOpened("beto", "beto@correo.pe");
        var caro = await PaidOpened("caro", "caro@correo.pe");
        var dani = await PaidOpened("dani", null);
        await GiftTreeStore.SetHiddenAsync(db, ev, caro.Id, true, 5, Now);

        var sent = new List<(string to, string subject)>();
        Task<bool> Send(string to, string subject, string html) { sent.Add((to, subject)); return Task.FromResult(true); }

        // Tope de 1 por día: sale uno, el oculto queda saltado, el otro espera
        Assert.Equal(1, await GiftTreeNotify.SendDueAsync(db, Send, "https://decatron.net", 1, Now));
        Assert.Single(sent);
        string? Status(long id) => db.GiftTreeGifts.AsNoTracking().First(g => g.Id == id).NotifyStatus;
        Assert.Equal(GiftTreeNotify.Skipped, Status(caro.Id));
        Assert.Null(Status(dani.Id)); // sin correo: nunca entra en la cola
        Assert.Equal(1, new[] { Status(ana.Id), Status(beto.Id) }.Count(s => s == GiftTreeNotify.Sent));

        // Con más cupo sale el que faltaba; una segunda vuelta no repite nada
        Assert.Equal(1, await GiftTreeNotify.SendDueAsync(db, Send, "https://decatron.net", 10, Now));
        Assert.Equal(0, await GiftTreeNotify.SendDueAsync(db, Send, "https://decatron.net", 10, Now));
        Assert.Equal(new[] { "ana@correo.pe", "beto@correo.pe" }, sent.Select(s => s.to).OrderBy(x => x));

        // Si el envío falla queda «failed» y no se reintenta
        var eli = await PaidOpened("eli", "eli@correo.pe");
        Assert.Equal(0, await GiftTreeNotify.SendDueAsync(db, (_, _, _) => Task.FromResult(false), "https://decatron.net", 10, Now));
        Assert.Equal(GiftTreeNotify.Failed, Status(eli.Id));
        Assert.Equal(0, await GiftTreeNotify.SendDueAsync(db, Send, "https://decatron.net", 10, Now));
        Assert.Equal(2, sent.Count);

        await tx.RollbackAsync();
    }
}
