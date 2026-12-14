using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.GiftTree;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Decatron.Tests;

/// <summary>Árbol de regalos A5: quién modera y abre, qué ve el público de un regalo oculto, y moderación sobre la base (decatron_schema, revierte).</summary>
public class GiftTreeModerationTests
{
    private static readonly DateTime Now = new(2026, 12, 12, 15, 0, 0, DateTimeKind.Utc);
    private static GiftTreeSettings Roles(params string[] r) => new() { ModeratorRoles = r.ToList() };

    [Fact(DisplayName = "Árbol A5: dueño y editores moderan y abren; mods y Lead Moderator según el panel, solo moderan")]
    public void Access()
    {
        var both = Roles("moderator", "lead_moderator");
        Assert.Equal(new ModAccess(true, true, true), GiftTreeModeration.Access(new ModFacts(true, false, false, null), Roles(), Now));
        Assert.Equal(new ModAccess(true, true, false), GiftTreeModeration.Access(new ModFacts(false, true, false, null), Roles(), Now));
        Assert.Equal(new ModAccess(true, false, false), GiftTreeModeration.Access(new ModFacts(false, false, true, null), both, Now));
        Assert.Equal(ModAccess.None, GiftTreeModeration.Access(new ModFacts(false, false, false, null), both, Now));

        // Mods apagados: un mod de Twitch no modera, un Lead visto sí (si su casilla está prendida)
        Assert.Equal(ModAccess.None, GiftTreeModeration.Access(new ModFacts(false, false, true, null), Roles("lead_moderator"), Now));
        Assert.True(GiftTreeModeration.Access(new ModFacts(false, false, true, Now.AddDays(-3)), Roles("lead_moderator"), Now).CanModerate);
        // Lead visto hace más de 30 días ya no cuenta
        Assert.False(GiftTreeModeration.Access(new ModFacts(false, false, false, Now.AddDays(-31)), Roles("lead_moderator"), Now).CanModerate);
        // Con solo «Moderadores», un Lead visto también entra (es mod)
        Assert.True(GiftTreeModeration.Access(new ModFacts(false, false, false, Now.AddDays(-1)), Roles("moderator"), Now).CanModerate);
        Assert.Equal(ModAccess.None, GiftTreeModeration.Access(new ModFacts(false, false, true, Now), Roles(), Now));

        Assert.True(GiftTreeModeration.NeedsTwitchModCheck(false, false, Roles("moderator")));
        Assert.False(GiftTreeModeration.NeedsTwitchModCheck(false, true, Roles("moderator")));
        Assert.False(GiftTreeModeration.NeedsTwitchModCheck(false, false, Roles("lead_moderator")));
    }

    [Fact(DisplayName = "Árbol A5: oculto esconde nombre y contenido al público, no al staff ni a quien lo dejó; dibujos y apertura")]
    public void Visibility()
    {
        var g = new GiftTreeGift { DonorPlatform = "twitch", DonorUserId = "9", DonorDisplay = "Ana", Status = GiftStatus.Opened, Hidden = true, DrawingPath = "x", DrawingStatus = "approved" };
        var publico = new GiftViewer(false, "twitch:1");
        var mod = new GiftViewer(false, "twitch:2", IsModerator: true);
        var autora = new GiftViewer(false, "twitch:9");
        Assert.Equal((null, null), GiftTreePublic.PublicDonor(g, publico));
        Assert.False(GiftTreePublic.CanSeeContent(g, publico));
        Assert.False(GiftTreeDrawing.CanSee(g, publico));
        Assert.Equal("Ana", GiftTreePublic.PublicDonor(g, mod).Display);
        Assert.True(GiftTreeDrawing.CanSee(g, mod));
        Assert.Equal("Ana", GiftTreePublic.PublicDonor(g, autora).Display);

        // Dibujo pendiente: lo ve el mod, no el público aunque el regalo esté abierto
        g.Hidden = false; g.DrawingStatus = "pending";
        Assert.True(GiftTreeDrawing.CanSee(g, mod));
        Assert.False(GiftTreeDrawing.CanSee(g, publico));
        Assert.True(GiftTreeModeration.CanReviewDrawing(g));
        Assert.False(GiftTreeModeration.CanReviewDrawing(new GiftTreeGift { Status = GiftStatus.Paid }));
        Assert.False(GiftTreeModeration.CanHide(new GiftTreeGift { Status = GiftStatus.PendingPayment }));

        // Por abrir: días desbloqueados, en orden de día y pago; «auto» abre solo eso
        var ev = new GiftTreeEvent { Year = 2026, TimeZone = "UTC", Status = "active" };
        var gifts = new[]
        {
            new GiftTreeGift { Id = 1, Day = 12, Status = GiftStatus.Paid, PaidAt = Now.AddHours(-1) },
            new GiftTreeGift { Id = 2, Day = 3, Status = GiftStatus.Paid, PaidAt = Now },
            new GiftTreeGift { Id = 3, Day = 13, Status = GiftStatus.Paid },
            new GiftTreeGift { Id = 4, Day = 1, Status = GiftStatus.Opened },
        };
        Assert.Equal(new long[] { 2, 1 }, GiftTreeModeration.ToOpen(gifts, ev, Now).Select(x => x.Id));
        Assert.Equal(12, GiftTreeModeration.LastUnlockedDay(ev, Now));
        Assert.True(GiftTreeModeration.AutoOpens(new GiftTreeSettings { OpenMode = "auto" }, gifts[0], ev, Now));
        Assert.False(GiftTreeModeration.AutoOpens(new GiftTreeSettings { OpenMode = "manual" }, gifts[0], ev, Now));
        Assert.False(GiftTreeModeration.AutoOpens(new GiftTreeSettings { OpenMode = "auto" }, gifts[2], ev, Now));
    }

    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");

    private static NewGift Gift(string user, decimal usd, int day)
        => new(day, "room", null, "wrap-red", "twitch", user, user, user, null, false, null, "Hola", usd, usd, "mercadopago");

    [Fact(DisplayName = "Árbol A5 en la base: revisar dibujo, ocultar cierra reportes, bloquear oculta y aísla, apertura automática y al pagar")]
    public async Task Db()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        var ev = await GiftTreeStore.GetOrCreateEventAsync(db, -778, "test-arbol-a5", 2026, "UTC", "USD", Now);
        ev.Status = "active";
        await db.SaveChangesAsync();

        var ana = (await GiftTreeStore.CreatePendingAsync(db, ev, Gift("ana", 5m, 20), Now)).Gift!;
        await GiftTreeStore.MarkPaidAsync(db, ana.Id, Now);
        var ana2 = (await GiftTreeStore.CreatePendingAsync(db, ev, Gift("ana", 2m, 21), Now)).Gift!;
        await GiftTreeStore.MarkPaidAsync(db, ana2.Id, Now);

        // Dibujo: sin dibujo no se revisa; con dibujo se aprueba y queda quién lo revisó
        Assert.False(await GiftTreeStore.ReviewDrawingAsync(db, ev, ana.Id, true, 5, Now));
        await db.GiftTreeGifts.Where(g => g.Id == ana.Id).ExecuteUpdateAsync(u => u.SetProperty(g => g.DrawingPath, "gift-tree-files/x.webp").SetProperty(g => g.DrawingStatus, "pending"));
        Assert.True(await GiftTreeStore.ReviewDrawingAsync(db, ev, ana.Id, false, 5, Now));
        var reviewed = await db.GiftTreeGifts.AsNoTracking().FirstAsync(g => g.Id == ana.Id);
        Assert.Equal(("rejected", (long?)5), (reviewed.DrawingStatus, reviewed.DrawingReviewedBy));

        // Reporte largo (antes la columna era de 30) y ocultar lo da por atendido
        Assert.True(await GiftTreeStore.ReportAsync(db, ana.Id, "twitch", "r1", new string('x', 250), Now));
        Assert.True(await GiftTreeStore.SetHiddenAsync(db, ev, ana.Id, true, 5, Now));
        Assert.Equal("actioned", (await db.GiftTreeReports.AsNoTracking().FirstAsync(r => r.GiftId == ana.Id)).Status);
        Assert.True(await GiftTreeStore.SetHiddenAsync(db, ev, ana.Id, false, 5, Now));
        Assert.False((await db.GiftTreeGifts.AsNoTracking().FirstAsync(g => g.Id == ana.Id)).Hidden);

        // Descartar un reporte
        Assert.True(await GiftTreeStore.ReportAsync(db, ana2.Id, "twitch", "r2", "spam", Now));
        var rep = await db.GiftTreeReports.AsNoTracking().FirstAsync(r => r.GiftId == ana2.Id);
        Assert.Equal(1, await GiftTreeStore.DismissReportAsync(db, ev, rep.Id, 5, Now));
        Assert.Equal(0, await GiftTreeStore.DismissReportAsync(db, ev, rep.Id, 5, Now));

        // Bloquear con «ocultar sus regalos»: oculta los dos, una sola fila aunque se repita, y queda bloqueada
        var b1 = await GiftTreeStore.BlockDonorAsync(db, ev, ana.Id, "  spam  ", true, 5, Now);
        var b2 = await GiftTreeStore.BlockDonorAsync(db, ev, ana2.Id, null, false, 5, Now);
        Assert.Equal(b1!.Id, b2!.Id);
        Assert.Equal("spam", b1.Reason);
        Assert.Equal(2, await db.GiftTreeGifts.CountAsync(g => g.EventId == ev.Id && g.Hidden));
        Assert.True(await GiftTreeStore.IsBlockedAsync(db, -778, "twitch", "ana"));
        Assert.False(await GiftTreeStore.IsBlockedAsync(db, -779, "twitch", "ana")); // por canal
        Assert.Equal(1, await GiftTreeStore.UnblockAsync(db, -778, b1.Id));
        Assert.False(await GiftTreeStore.IsBlockedAsync(db, -778, "twitch", "ana"));

        // Apertura automática: con «auto», pagar un día ya desbloqueado lo abre al instante; el cron abre los que quedan
        ev.Settings = GiftTreeSettingsRules.Serialize(new GiftTreeSettings { OpenMode = "auto" });
        await db.SaveChangesAsync();
        var luis = (await GiftTreeStore.CreatePendingAsync(db, ev, Gift("luis", 3m, 5), Now)).Gift!;
        Assert.Equal(GiftStatus.Opened, (await GiftTreeStore.MarkPaidAsync(db, luis.Id, Now))!.Gift.Status);
        var opened = await GiftTreeStore.AutoOpenDueAsync(db, new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc));
        Assert.Contains(ana.Id, opened);
        Assert.DoesNotContain(ana2.Id, opened); // el día 21 sigue cerrado

        // Aislado por tenant
        await using var c2 = TenantNpgsql.Create(Conn!, 2);
        await c2.OpenAsync();
        await using var tx2 = await c2.BeginTransactionAsync();
        await using var db2 = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c2).Options);
        await db2.Database.UseTransactionAsync(tx2);
        Assert.Equal(0, await db2.GiftTreeBlocks.CountAsync(b => b.ChannelOwnerId == -778));
        await tx2.RollbackAsync();
        await tx.RollbackAsync();
    }
}
