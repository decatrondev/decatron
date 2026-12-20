using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.SoundLibrary;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Decatron.Tests;

/// <summary>
/// Biblioteca de sonidos F5.4: avisos al autor y a cada cuenta con el sonido en su tablero, texto del mensaje directo agrupado,
/// leídos, limpieza a 90 días y correo de la decisión a quien reclama.
/// </summary>
public class SoundNoticesTests
{
    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
    private static readonly DateTime T0 = new(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);

    [Fact(DisplayName = "Avisos F5.4: texto del mensaje directo (es/en, agrupado, sin menciones) y correo de la decisión")]
    public void Texts()
    {
        SoundLibraryNotice N(string kind, string detail = "{}") => new() { Kind = kind, SoundName = "Bocina @everyone", Detail = detail, CreatedAt = T0 };
        var es = SoundNotices.DmText(new[]
        {
            N(SoundNotices.TakedownReceived, "{\"deadline\":\"2027-01-03T12:00:00\"}"),
            N(SoundNotices.BoardSoundRemoved, "{\"buttons\":[\"Risa\",\"Aplausos\"]}"),
        }, null, "https://decatron.net/x");
        Assert.Contains("puedes apelar hasta el 3 de enero", es);
        Assert.Contains("botones: Risa, Aplausos", es);
        Assert.Contains("https://decatron.net/x", es);
        Assert.DoesNotContain("@everyone", es, StringComparison.Ordinal);
        Assert.Equal(2, es.Split('\n').Count(l => l.StartsWith("• ")));
        var en = SoundNotices.DmText(new[] { N(SoundNotices.AppealRejected) }, "en", "u");
        Assert.Contains("Your appeal for", en);
        foreach (var k in new[] { SoundNotices.TakedownRejected, SoundNotices.TakedownFirm, SoundNotices.AppealAccepted, SoundNotices.ReportRemoved, SoundNotices.ReportAdult })
            Assert.DoesNotContain("@everyone", SoundNotices.Line(N(k), false), StringComparison.Ordinal);

        var (subject, html) = SoundNoticeDeliveryService.DecisionEmail("es", "<b>x</b>", true);
        Assert.Contains("se retiró", html);
        Assert.DoesNotContain("<b>x</b>", html);
        Assert.Contains("se mantiene", SoundNoticeDeliveryService.DecisionEmail("es", "x", false).Html);
        Assert.Contains("stays", SoundNoticeDeliveryService.DecisionEmail("en", "x", false).Html);
        Assert.StartsWith("Tu pedido", subject);
    }

    [Fact(DisplayName = "Avisos F5.4: pedido confirmado, retiro firme con los tableros afectados, reporte, leídos y limpieza")]
    public async Task Flow()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        var tag = "nt" + Guid.NewGuid().ToString("N")[..10];
        var author = 900_000_000L + Random.Shared.Next(1, 90_000_000);
        long chanA = author + 1, chanB = author + 2;
        SoundLibrarySound S(string name) => new()
        {
            Origin = "user", OwnerUserId = author, FilePath = "/uploads/" + tag + name + ".mp3", MediaType = "sound", Name = name + " " + tag,
            Visibility = "public", Status = "active", CreatedAt = T0, UpdatedAt = T0,
        };
        var snd = S("Bocina"); var other = S("Risa");
        db.SoundLibrarySounds.AddRange(snd, other);
        await db.SaveChangesAsync();

        // Dos cuentas con el sonido: A en dos botones, B en uno
        var boardA = new SoundBoard { ChannelOwnerId = chanA, Name = "Principal", CreatedAt = T0, UpdatedAt = T0 };
        var boardB = new SoundBoard { ChannelOwnerId = chanB, Name = "Principal", CreatedAt = T0, UpdatedAt = T0 };
        db.SoundBoards.AddRange(boardA, boardB);
        await db.SaveChangesAsync();
        SoundBoardButton B(long owner, long board, string n) => new() { ChannelOwnerId = owner, BoardId = board, Name = n, Enabled = true, AllowedRole = "everyone", CreatedAt = T0, UpdatedAt = T0 };
        var a1 = B(chanA, boardA.Id, "Bocina grande"); var a2 = B(chanA, boardA.Id, "Alarma"); var b1 = B(chanB, boardB.Id, "Pito");
        db.SoundBoardButtons.AddRange(a1, a2, b1);
        await db.SaveChangesAsync();
        foreach (var b in new[] { a1, a2, b1 }) db.SoundBoardButtonMedia.Add(new SoundBoardButtonMedia { ButtonId = b.Id, SoundId = snd.Id, Volume = 100 });
        await db.SaveChangesAsync();

        // Pedido confirmado: aviso al autor con el plazo
        Assert.Null(await SoundLibrarySettingsStore.SaveAsync(db, new(true, 50, 50, 100), 1, T0));
        var req = await SoundTakedownStore.RequestAsync(db, SoundTakedownRules.Validate(new(snd.Id, "Ana", "ana@example.org", "https://example.org/o", "", true, "en")).Value!, "ip", T0);
        Assert.Null((await SoundTakedownStore.ConfirmAsync(db, req.Token!, T0.AddMinutes(5))).Code);
        var mine = await db.SoundLibraryNotices.AsNoTracking().Where(n => n.ChannelOwnerId == author).ToListAsync();
        Assert.Equal(SoundNotices.TakedownReceived, Assert.Single(mine).Kind);
        Assert.Contains("deadline", mine[0].Detail);
        Assert.Equal("pending", mine[0].DmStatus);

        // Firme por plazo: autor + cada cuenta con sus botones
        await SoundTakedownReview.FirmExpiredAsync(db, T0.AddDays(15));
        var all = await db.SoundLibraryNotices.AsNoTracking().Where(n => n.SoundId == snd.Id).ToListAsync();
        Assert.Contains(all, n => n.ChannelOwnerId == author && n.Kind == SoundNotices.TakedownFirm);
        var na = all.Single(n => n.ChannelOwnerId == chanA);
        Assert.Equal(SoundNotices.BoardSoundRemoved, na.Kind);
        Assert.Contains("Alarma", na.Detail); Assert.Contains("Bocina grande", na.Detail);
        Assert.Contains("Pito", all.Single(n => n.ChannelOwnerId == chanB).Detail);

        // El correo de la decisión queda pendiente para quien reclama
        var rep = await db.SoundLibraryReports.AsNoTracking().SingleAsync(r => r.Id == req.Report!.Id);
        Assert.Equal(("accepted", (DateTime?)null), (rep.Status, rep.DecisionEmailAt));

        // Reporte: marcar +18 avisa al autor; descartar no avisa
        Assert.Null((await SoundReports.CreateAsync(db, chanA, chanA, other.Id, "sexual", null, T0)).Code);
        Assert.Null((await SoundReports.DecideAsync(db, other.Id, "adult", 7, T0)).Code);
        Assert.Contains(await db.SoundLibraryNotices.AsNoTracking().Where(n => n.SoundId == other.Id).ToListAsync(), n => n.Kind == SoundNotices.ReportAdult && n.ChannelOwnerId == author);

        // Lista, leídos y limpieza a 90 días
        var (items, unseen) = await SoundNotices.ListAsync(db, author);
        Assert.Equal(3, unseen);
        Assert.Equal(SoundNotices.TakedownFirm, items[0].Kind); // lo más nuevo primero (el firme es del día 15)
        Assert.Equal(3, await SoundNotices.MarkSeenAsync(db, author, T0.AddDays(16)));
        Assert.Equal(0, await SoundNotices.UnseenAsync(db, author));
        Assert.True(await SoundNotices.CleanupAsync(db, T0.AddDays(16 + 91)) >= 3);
        Assert.Equal(0, await db.SoundLibraryNotices.CountAsync(n => n.ChannelOwnerId == author));
        Assert.Equal(1, await db.SoundLibraryNotices.CountAsync(n => n.ChannelOwnerId == chanA)); // no leído: no se borra
    }
}
