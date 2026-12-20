using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.SoundLibrary;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Decatron.Tests;

/// <summary>
/// Biblioteca de sonidos F5.3: reporte de contenido ofensivo. Solo sonidos públicos de otra cuenta, uno abierto por persona y sonido,
/// tope diario por persona; el sonido sigue visible hasta que decide un admin (descartar, quitar sin strike o marcar +18).
/// </summary>
public class SoundReportsTests
{
    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
    private static readonly DateTime T0 = new(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);

    [Fact(DisplayName = "Reportes F5.3: reportar, topes, decidir por sonido y lo que ve el autor")]
    public async Task Flow()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        var tag = "rp" + Guid.NewGuid().ToString("N")[..10];
        var author = 900_000_000L + Random.Shared.Next(1, 90_000_000);
        long u1 = author + 1, u2 = author + 2;
        SoundLibrarySound S(string name, string visibility = "public", string status = "active") => new()
        {
            Origin = "user", OwnerUserId = author, FilePath = "/uploads/" + tag + name + ".mp3", MediaType = "sound", Name = name + " " + tag,
            Visibility = visibility, Status = status, CreatedAt = T0, UpdatedAt = T0,
        };
        var a = S("Uno"); var b = S("Dos"); var d = S("Tres"); var priv = S("Privado", "private"); var hidden = S("Oculto", "public", "hidden");
        db.SoundLibrarySounds.AddRange(a, b, d, priv, hidden);
        await db.SaveChangesAsync();
        Task<SoundReports.CreateResult> Rep(long user, long sound, string? reason = "hate", string? detail = null, DateTime? at = null)
            => SoundReports.CreateAsync(db, user, user, sound, reason, detail, at ?? T0);

        // Validaciones
        Assert.Equal("invalid_reason", (await Rep(u1, a.Id, "otra")).Code);
        Assert.Equal("invalid_detail", (await Rep(u1, a.Id, detail: new string('x', 1001))).Code);
        Assert.Equal("not_found", (await Rep(u1, priv.Id)).Code);
        Assert.Equal("not_found", (await Rep(u1, hidden.Id)).Code);
        Assert.Equal("own", (await SoundReports.CreateAsync(db, u1, author, a.Id, "hate", null, T0)).Code);

        // El primero avisa; el mismo de la misma persona no repite; otra persona suma sin volver a avisar
        var first = await Rep(u1, a.Id, "violence", "  grita insultos  ");
        Assert.Equal((null, true), (first.Code, first.FirstForSound));
        Assert.Equal("duplicate", (await Rep(u1, a.Id)).Code);
        var second = await Rep(u2, a.Id, "hate");
        Assert.Equal((null, false), (second.Code, second.FirstForSound));
        Assert.Equal("active", (await db.SoundLibrarySounds.AsNoTracking().SingleAsync(s => s.Id == a.Id)).Status); // sigue visible
        Assert.Equal("grita insultos", (await db.SoundLibraryReports.AsNoTracking().FirstAsync(r => r.SoundId == a.Id && r.ReporterUserId == u1)).Detail);

        // Tope diario por persona (2 para la prueba)
        Assert.Null(await SoundLibrarySettingsStore.SaveAsync(db, new(null, null, null, null, 2), 1, T0));
        Assert.Equal("bad_limit", await SoundLibrarySettingsStore.SaveAsync(db, new(null, null, null, null, 0), 1, T0));
        Assert.Null((await Rep(u1, b.Id, "spam")).Code);
        Assert.Equal("limit", (await Rep(u1, d.Id)).Code);
        Assert.Null((await Rep(u1, d.Id, "sexual", at: T0.AddDays(1).AddMinutes(1))).Code);

        // Cola: por sonido, el más reportado primero
        var live = (await SoundReports.AdminListAsync(db, null)).Where(x => x.Name.Contains(tag)).ToList();
        Assert.Equal(a.Id, live[0].SoundId);
        Assert.Equal(2, live[0].OpenCount);

        // Decidir: descartar, quitar (sin strike) y marcar +18
        Assert.Equal("invalid_action", (await SoundReports.DecideAsync(db, a.Id, "borrar", 7, T0)).Code);
        Assert.Null((await SoundReports.DecideAsync(db, b.Id, "dismiss", 7, T0)).Code);
        Assert.Equal("active", (await db.SoundLibrarySounds.AsNoTracking().SingleAsync(s => s.Id == b.Id)).Status);
        Assert.Null((await SoundReports.DecideAsync(db, a.Id, "remove", 7, T0)).Code);
        Assert.Equal("removed", (await db.SoundLibrarySounds.AsNoTracking().SingleAsync(s => s.Id == a.Id)).Status);
        Assert.All(await db.SoundLibraryReports.AsNoTracking().Where(r => r.SoundId == a.Id).ToListAsync(), r => Assert.Equal(("accepted", 7L), (r.Status, r.DecidedBy!.Value)));
        Assert.Equal(0, await SoundLibraryStore.ActiveStrikesAsync(db, author, T0));
        Assert.Equal("nothing_open", (await SoundReports.DecideAsync(db, a.Id, "dismiss", 7, T0)).Code);
        Assert.Null((await SoundReports.DecideAsync(db, d.Id, "adult", 7, T0.AddDays(2))).Code);
        var dRow = await db.SoundLibrarySounds.AsNoTracking().SingleAsync(s => s.Id == d.Id);
        Assert.Equal(("active", true), (dRow.Status, dRow.Adult));

        // El autor ve solo lo decidido en su contra; lo descartado no
        var mine = await SoundReports.OwnerDecisionsAsync(db, author);
        Assert.Equal(new[] { (d.Id, "marked_adult"), (a.Id, "removed_offensive") }, mine.Select(x => (x.SoundId, x.State)));
        Assert.Contains((await SoundReports.AdminListAsync(db, "closed")), x => x.SoundId == b.Id && x.Reports.All(r => r.Status == "rejected"));
    }
}
