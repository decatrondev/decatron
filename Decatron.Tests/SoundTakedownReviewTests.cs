using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.SoundLibrary;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Decatron.Tests;

/// <summary>
/// Biblioteca de sonidos F5.2: cola de admins, apelación del autor y retiro firme por plazo. Antes de los 14 días el admin solo
/// rechaza; con apelación decide el admin; sin apelación al vencer, firme (el sonido deja de sonar y cuenta 12 meses, uno por sonido).
/// </summary>
public class SoundTakedownReviewTests
{
    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
    private static readonly DateTime T0 = new(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);

    [Fact(DisplayName = "Retiros F5.2: estado del sonido para el autor, texto de la apelación y aviso sin menciones")]
    public void Rules()
    {
        Assert.Equal("in_review", SoundTakedownReview.OwnerState(new[] { "rejected", "open", "appealed" }));
        Assert.Equal("appealed", SoundTakedownReview.OwnerState(new[] { "rejected", "appealed" }));
        Assert.Equal("removed", SoundTakedownReview.OwnerState(new[] { "rejected", "accepted" }));
        Assert.Equal("removed", SoundTakedownReview.OwnerState(new[] { "appeal_rejected" }));
        Assert.Equal("restored", SoundTakedownReview.OwnerState(new[] { "rejected", "appeal_accepted" }));
        Assert.Null(SoundTakedownReview.CleanAppeal("corto"));
        Assert.Null(SoundTakedownReview.CleanAppeal(new string('x', 2001)));
        Assert.Equal(new string('x', 20), SoundTakedownReview.CleanAppeal("  " + new string('x', 20) + " "));
        Assert.DoesNotContain("@everyone", SoundTakedownNotifier.Plain("hola @everyone **ya**"), StringComparison.Ordinal);
        Assert.Equal(121, SoundTakedownNotifier.Plain(new string('a', 300)).Length);
    }

    [Fact(DisplayName = "Retiros F5.2: rechazar, apelar, decidir y firme por plazo; el disparo salta lo retirado y el botón se sigue guardando")]
    public async Task Flow()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        var tag = "tr" + Guid.NewGuid().ToString("N")[..10];
        var owner = 900_000_000L + Random.Shared.Next(1, 90_000_000);
        SoundLibrarySound S(string name) => new()
        {
            Origin = "user", OwnerUserId = owner, FilePath = "/uploads/" + tag + name + ".mp3", MediaType = "sound", Name = name + " " + tag,
            Visibility = "public", Status = "hidden", CreatedAt = T0, UpdatedAt = T0,
        };
        var a = S("Uno"); var b = S("Dos"); var d = S("Tres"); var e = S("Cuatro");
        db.SoundLibrarySounds.AddRange(a, b, d, e);
        await db.SaveChangesAsync();
        SoundLibraryReport Rep(long soundId, string status = "open", DateTime? confirmed = null) => new()
        {
            SoundId = soundId, Kind = "takedown", Reason = "copyright", ClaimantName = "Ana", ClaimantEmail = "ana@example.org",
            OriginalUrl = "https://example.org/obra", Status = status, ConfirmedAt = confirmed ?? T0,
            AppealDeadline = status == "pending_email" ? null : (confirmed ?? T0) + SoundLibraryRules.AppealWindow, CreatedAt = T0, UpdatedAt = T0,
        };
        var ra = Rep(a.Id); var rb1 = Rep(b.Id); var rb2 = Rep(b.Id, confirmed: T0.AddDays(2)); var rd = Rep(d.Id); var re1 = Rep(e.Id); var re2 = Rep(e.Id);
        var pending = Rep(e.Id, "pending_email");
        db.SoundLibraryReports.AddRange(ra, rb1, rb2, rd, re1, re2, pending);
        await db.SaveChangesAsync();
        async Task<string> St(long soundId) => (await db.SoundLibrarySounds.AsNoTracking().SingleAsync(s => s.Id == soundId)).Status;
        async Task<SoundLibraryReport> R(long id) => await db.SoundLibraryReports.AsNoTracking().SingleAsync(r => r.Id == id);

        // Cola del admin: los vivos; el pedido sin confirmar va aparte
        var live = await SoundTakedownReview.AdminListAsync(db, null, T0);
        Assert.Contains(live, r => r.Id == rb1.Id && r.OtherLive == 1 && r.SoundName == b.Name);
        Assert.DoesNotContain(live, r => r.Id == pending.Id);
        Assert.Contains(await SoundTakedownReview.AdminListAsync(db, "pending", T0), r => r.Id == pending.Id);

        // Rechazar: solo abiertos; el sonido vuelve si no le queda otro pedido vivo
        Assert.Null((await SoundTakedownReview.RejectAsync(db, ra.Id, 7, T0.AddDays(1))).Code);
        Assert.Equal(("rejected", 7L), ((await R(ra.Id)).Status, (await R(ra.Id)).DecidedBy!.Value));
        Assert.Equal("active", await St(a.Id));
        Assert.Equal("not_open", (await SoundTakedownReview.RejectAsync(db, ra.Id, 7, T0)).Code);
        Assert.Null((await SoundTakedownReview.RejectAsync(db, rb1.Id, 7, T0.AddDays(1))).Code);
        Assert.Equal("hidden", await St(b.Id)); // le queda rb2

        // Apelar: solo el dueño, texto de 20+ y dentro del plazo; pasa a apelado todo lo abierto del sonido
        var text = "Lo grabé yo en mi casa, tengo el archivo original.";
        Assert.Equal("invalid_text", (await SoundTakedownReview.AppealAsync(db, owner, e.Id, "no", T0)).Code);
        Assert.Equal("not_found", (await SoundTakedownReview.AppealAsync(db, owner + 1, e.Id, text, T0)).Code);
        Assert.Equal("nothing_to_appeal", (await SoundTakedownReview.AppealAsync(db, owner, e.Id, text, T0.AddDays(15))).Code);
        Assert.Null((await SoundTakedownReview.AppealAsync(db, owner, e.Id, text, T0.AddDays(3))).Code);
        Assert.Equal(("appealed", "appealed", "pending_email"), ((await R(re1.Id)).Status, (await R(re2.Id)).Status, (await R(pending.Id)).Status));
        Assert.Equal("nothing_to_appeal", (await SoundTakedownReview.AppealAsync(db, owner, e.Id, text, T0.AddDays(3))).Code);
        Assert.Equal("not_appealed", (await SoundTakedownReview.DecideAppealAsync(db, rb2.Id, true, 7, T0)).Code);

        // El autor ve un caso por sonido; el pendiente de correo no
        var cases = await SoundTakedownReview.OwnerCasesAsync(db, owner);
        Assert.Equal(new[] { "in_review", "in_review", "appealed", "restored" },
            new[] { cases.Single(x => x.SoundId == b.Id).State, cases.Single(x => x.SoundId == d.Id).State, cases.Single(x => x.SoundId == e.Id).State, cases.Single(x => x.SoundId == a.Id).State });
        Assert.Equal(2, cases.Single(x => x.SoundId == e.Id).Reports);
        Assert.Equal(text, cases.Single(x => x.SoundId == e.Id).AppealText);

        // Al vencer el plazo: firme lo abierto sin apelar (d y la b de rb2 recién al día 16); lo apelado espera al admin
        var firmed = await SoundTakedownReview.FirmExpiredAsync(db, T0.AddDays(14).AddMinutes(1));
        Assert.Contains(firmed, f => f.SoundId == d.Id);
        Assert.DoesNotContain(firmed, f => f.SoundId == b.Id || f.SoundId == e.Id);
        Assert.Equal(("accepted", "removed"), ((await R(rd.Id)).Status, await St(d.Id)));
        Assert.Equal(T0.AddDays(14).AddMinutes(1) + SoundLibraryRules.StrikeLifetime, (await R(rd.Id)).StrikeExpiresAt);
        Assert.Equal("appealed", (await R(re1.Id)).Status);
        Assert.Equal(1, await SoundLibraryStore.ActiveStrikesAsync(db, owner, T0.AddDays(15)));

        // Apelación rechazada: firme para los dos pedidos del sonido, pero cuenta como uno
        Assert.Null((await SoundTakedownReview.DecideAppealAsync(db, re1.Id, false, 7, T0.AddDays(15))).Code);
        Assert.Equal(("appeal_rejected", "appeal_rejected", "removed"), ((await R(re1.Id)).Status, (await R(re2.Id)).Status, await St(e.Id)));
        Assert.Equal(2, await SoundLibraryStore.ActiveStrikesAsync(db, owner, T0.AddDays(15)));
        // Y vencen a los 12 meses
        Assert.Equal(0, await SoundLibraryStore.ActiveStrikesAsync(db, owner, T0.AddDays(15 + 366)));

        // Apelación aceptada: vuelve
        var f = S("Cinco"); db.SoundLibrarySounds.Add(f); await db.SaveChangesAsync();
        var rf = Rep(f.Id, confirmed: T0.AddDays(20)); db.SoundLibraryReports.Add(rf); await db.SaveChangesAsync();
        Assert.Null((await SoundTakedownReview.AppealAsync(db, owner, f.Id, text, T0.AddDays(21))).Code);
        Assert.Null((await SoundTakedownReview.DecideAppealAsync(db, rf.Id, true, 7, T0.AddDays(22))).Code);
        Assert.Equal(("appeal_accepted", "active"), ((await R(rf.Id)).Status, await St(f.Id)));
        Assert.Null((await R(rf.Id)).StrikeExpiresAt);

        // Un retirado ya en un botón se conserva al guardar (la fila queda), pero no se puede agregar de nuevo
        var usable = await SoundBoardStore.UsableSoundIdsAsync(db, owner, new[] { d.Id }, new[] { d.Id });
        Assert.Contains(d.Id, usable);
        Assert.Empty(await SoundBoardStore.UsableSoundIdsAsync(db, owner, new[] { d.Id }, Array.Empty<long>()));
    }
}
