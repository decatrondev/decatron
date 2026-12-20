using System.Diagnostics;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.SoundLibrary;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Decatron.Tests;

/// <summary>Biblioteca de sonidos F2: reglas puras, procesador de audio (ffmpeg real) y flujo sobre la base (decatron_schema, revierte).</summary>
public class SoundLibraryF2Tests
{
    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
    private static readonly DateTime T0 = new(2026, 12, 18, 20, 0, 0, DateTimeKind.Utc);

    private static PublishCheck Ok(string type = "sound", int? ms = 3000, long? size = 100_000) =>
        new(true, true, "active", 0, 0, "memes", type, ms, size);

    private static async Task<User> NewUser(DecatronDbContext db)
    {
        var name = "slqa" + Guid.NewGuid().ToString("N")[..12];
        var user = new User { Login = name, DisplayName = name, TwitchId = name, Email = "private@example.org", ProfileImageUrl = "",
            OfflineImageUrl = "", BroadcasterType = "", ViewCount = 0, Description = "", AccessToken = "", RefreshToken = "", TokenExpiration = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow, UniqueId = Guid.NewGuid().ToString("N") };
        db.Users.Add(user); await db.SaveChangesAsync(); return user;
    }

    [Fact(DisplayName = "Biblioteca F2: qué se puede publicar y qué no")]
    public void PublishRules()
    {
        Assert.Null(SoundLibraryRules.PublishBlock(Ok()));
        Assert.Equal("terms_required", SoundLibraryRules.PublishBlock(Ok() with { TermsAccepted = false }));
        Assert.Equal("rights_required", SoundLibraryRules.PublishBlock(Ok() with { RightsConfirmed = false }));
        Assert.Equal("not_active", SoundLibraryRules.PublishBlock(Ok() with { Status = "hidden" }));
        Assert.Equal("publish_blocked", SoundLibraryRules.PublishBlock(Ok() with { ActiveStrikes = 3 }));
        Assert.Null(SoundLibraryRules.PublishBlock(Ok() with { ActiveStrikes = 2 }));
        Assert.Equal("daily_limit", SoundLibraryRules.PublishBlock(Ok() with { PublishedToday = 30 }));
        Assert.Null(SoundLibraryRules.PublishBlock(Ok() with { PublishedToday = 29 }));
        Assert.Equal("category_required", SoundLibraryRules.PublishBlock(Ok() with { Category = null }));
        // 30 s y 5 MB para sonidos; 30 s y 50 MB para videos; 5 MB imágenes y GIF.
        Assert.Null(SoundLibraryRules.PublishBlock(Ok(ms: 30_000)));
        Assert.Equal("too_long", SoundLibraryRules.PublishBlock(Ok(ms: 30_001)));
        Assert.Equal("duration_unknown", SoundLibraryRules.PublishBlock(Ok(ms: null)));
        Assert.Equal("too_big", SoundLibraryRules.PublishBlock(Ok(size: 5L * 1024 * 1024 + 1)));
        Assert.Null(SoundLibraryRules.PublishBlock(Ok("video", 20_000, 24L * 1024 * 1024)));
        Assert.Equal("too_big", SoundLibraryRules.PublishBlock(Ok("video", 20_000, 50L * 1024 * 1024 + 1)));
        Assert.Null(SoundLibraryRules.PublishBlock(Ok("gif", null, 4L * 1024 * 1024)));
        Assert.Equal("too_big", SoundLibraryRules.PublishBlock(Ok("image", null, 6L * 1024 * 1024)));
    }

    [Fact(DisplayName = "Biblioteca F2: limpieza de nombre, etiquetas, ánimos, tipos y retiros que cuentan 12 meses")]
    public void Cleaning()
    {
        Assert.Equal("Hola mundo", SoundLibraryRules.CleanName("  Hola   mundo "));
        Assert.Equal(60, SoundLibraryRules.CleanName(new string('a', 90)).Length);
        Assert.Equal(new[] { "susto", "terror fuerte" }, SoundLibraryRules.CleanTags(new[] { " Susto", "susto", "", "TERROR   fuerte" }));
        Assert.Equal(10, SoundLibraryRules.CleanTags(Enumerable.Range(0, 20).Select(i => "t" + i)).Count);
        Assert.Equal(new[] { "happy", "party", "funny" }, SoundLibraryRules.CleanMoods(new[] { "HAPPY", "nope", "party", "funny", "calm" }, SoundLibraryStore.DefaultMoods));
        Assert.Equal("sound", SoundLibraryRules.NormalizeType("audio"));
        Assert.Null(SoundLibraryRules.NormalizeType("pdf"));
        Assert.True(SoundLibraryRules.HasValidExtension("gif", "x.GIF"));
        Assert.False(SoundLibraryRules.HasValidExtension("sound", "x.mp4"));
        Assert.True(SoundLibraryRules.NeedsAudioProcessing("sound"));
        Assert.False(SoundLibraryRules.NeedsAudioProcessing("video"));
        Assert.Equal(2, SoundLibraryRules.ActiveStrikes(new DateTime?[] { T0.AddDays(1), T0.AddDays(200), T0.AddDays(-1), null }, T0));
    }

    [Fact(DisplayName = "Biblioteca F2: el procesador mide la duración, recorta el silencio inicial e iguala el volumen")]
    public async Task Processor()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sl-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "tono.mp3");
            // 1 s de silencio + 2 s de tono bajito.
            var psi = new ProcessStartInfo("ffmpeg") { RedirectStandardError = true, RedirectStandardOutput = true };
            foreach (var a in new[] { "-hide_banner", "-nostdin", "-y", "-f", "lavfi", "-i", "anullsrc=r=48000:cl=mono:d=1", "-f", "lavfi", "-i", "sine=frequency=440:duration=2:sample_rate=48000",
                "-filter_complex", "[1]volume=0.05[t];[0][t]concat=n=2:v=0:a=1", "-c:a", "libmp3lame", file }) psi.ArgumentList.Add(a);
            using (var p = Process.Start(psi)!) { await p.StandardError.ReadToEndAsync(); await p.WaitForExitAsync(); Assert.Equal(0, p.ExitCode); }

            var proc = new SoundMediaProcessor(NullLogger<SoundMediaProcessor>.Instance);
            var before = await proc.ProbeDurationMsAsync(file);
            Assert.InRange(before!.Value, 2900, 3200);
            Assert.True(await proc.NormalizeSoundAsync(file));
            var after = await proc.ProbeDurationMsAsync(file);
            Assert.InRange(after!.Value, 1900, 2300); // sin el segundo de silencio
            Assert.Empty(Directory.GetFiles(dir, ".proc-*")); // no deja temporales

            // Un archivo que no es audio: falla sin tocar el original.
            var bad = Path.Combine(dir, "roto.mp3");
            await File.WriteAllTextAsync(bad, "no soy audio");
            Assert.False(await proc.NormalizeSoundAsync(bad));
            Assert.Equal("no soy audio", await File.ReadAllTextAsync(bad));
            Assert.Null(await proc.ProbeDurationMsAsync(bad));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact(DisplayName = "Biblioteca F2: términos, registrar, editar, publicar con sus frenos y despublicar sobre la base")]
    public async Task Flow()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        // La galería exige usuarios reales: tres filas cualquiera de la base de pruebas (dos «de la cuenta» y una ajena).
        var users = new List<long>();
        for (var i = 0; i < 3; i++) users.Add((await NewUser(db)).Id);
        long Owner = users[0];
        var members = new long[] { users[0], users[1] }; // fila de Twitch y de Kick de la misma cuenta
        TimerMediaFile Media(string type, long user, long size) => new()
        {
            ChannelName = "prueba", UserId = user, FileType = type, FilePath = "/tmp/x", FileName = "x", OriginalFileName = "Mi risa.mp3",
            Category = "sound-alerts", FileSize = size, UploadedAt = T0, CreatedAt = T0,
        };
        var m1 = Media("sound", users[0], 200_000); var m2 = Media("video", users[1], 60L * 1024 * 1024); var other = Media("sound", users[2], 1000);
        db.TimerMediaFiles.AddRange(m1, m2, other);
        db.SoundBoardChannels.Add(new SoundBoardChannel { ChannelOwnerId = Owner });
        await db.SaveChangesAsync();
        var input = new SoundInput(null, "memes", new() { "funny", "x" }, new() { "Risa", "risa" }, false);

        // Sin interruptor: apagado. Sin términos: no se registra.
        Assert.False(await SoundLibraryStore.IsEnabledAsync(db, Owner));
        Assert.Equal("terms_required", (await SoundLibraryStore.RegisterAsync(db, Owner, members, m1.Id, input, 3000, true, T0)).Error);
        await SoundLibraryStore.AcceptTermsAsync(db, Owner, Owner, "es", T0);
        await SoundLibraryStore.AcceptTermsAsync(db, Owner, Owner, "es", T0); // dos veces no duplica
        Assert.Equal(1, await db.SoundLibraryTermsAcceptances.CountAsync(a => a.ChannelOwnerId == Owner));

        // Archivo de otra cuenta: no existe para esta. Categoría inventada: no.
        Assert.Equal("not_found", (await SoundLibraryStore.RegisterAsync(db, Owner, members, other.Id, input, 3000, false, T0)).Error);
        Assert.Equal("bad_category", (await SoundLibraryStore.RegisterAsync(db, Owner, members, m1.Id, input with { Category = "inventada" }, 3000, false, T0)).Error);

        // Registrar: nace privado, nombre del archivo, etiquetas y ánimos limpios. Una sola vez por archivo.
        var r = await SoundLibraryStore.RegisterAsync(db, Owner, members, m1.Id, input, 3000, true, T0);
        Assert.Null(r.Error);
        var s1 = r.Sound!;
        Assert.Equal(("Mi risa", "private", "user", true), (s1.Name, s1.Visibility, s1.Origin, s1.Processed));
        Assert.Equal("[\"funny\"]", s1.Moods);
        Assert.Equal("[\"risa\"]", s1.Tags);
        Assert.Equal("already_registered", (await SoundLibraryStore.RegisterAsync(db, Owner, members, m1.Id, input, 3000, false, T0)).Error);
        // El video es de la fila de Kick de la misma cuenta: vale.
        var s2 = (await SoundLibraryStore.RegisterAsync(db, Owner, members, m2.Id, input with { Name = "Baile" }, 12_000, false, T0)).Sound!;

        // Publicar: sin casilla de derechos no; con casilla sí. El video de 60 MB es muy pesado.
        Assert.Equal("rights_required", (await SoundLibraryStore.PublishAsync(db, Owner, s1.Id, false, T0)).Error);
        var pub = await SoundLibraryStore.PublishAsync(db, Owner, s1.Id, true, T0);
        Assert.Equal(("public", true), (pub.Sound!.Visibility, pub.Sound.RightsConfirmed));
        Assert.Equal("too_big", (await SoundLibraryStore.PublishAsync(db, Owner, s2.Id, true, T0)).Error);

        // Público sin categoría: no se puede dejar.
        Assert.Equal("category_required", (await SoundLibraryStore.UpdateAsync(db, Owner, s1.Id, input with { Category = null, Name = "Risa" }, T0)).Error);
        Assert.Equal("Risa nueva", (await SoundLibraryStore.UpdateAsync(db, Owner, s1.Id, input with { Name = "Risa nueva" }, T0)).Sound!.Name);

        // Despublicar: vuelve a privado.
        Assert.Equal("private", (await SoundLibraryStore.UnpublishAsync(db, Owner, s1.Id, T0)).Sound!.Visibility);

        // Tope diario: 30 publicaciones en 24 h (las de antes de ayer no cuentan).
        for (var i = 0; i < 30; i++)
            db.SoundLibrarySounds.Add(new SoundLibrarySound { Origin = "user", OwnerUserId = Owner, FilePath = $"/tmp/{i}", MediaType = "sound", Name = $"s{i}", Visibility = "public", PublishedAt = T0.AddHours(-i / 2.0), CreatedAt = T0, UpdatedAt = T0 });
        await db.SaveChangesAsync();
        Assert.Equal("daily_limit", (await SoundLibraryStore.PublishAsync(db, Owner, s1.Id, true, T0)).Error);
        Assert.Null((await SoundLibraryStore.PublishAsync(db, Owner, s1.Id, true, T0.AddHours(20))).Error);
        await SoundLibraryStore.UnpublishAsync(db, Owner, s1.Id, T0);

        // Tres retiros confirmados vigentes: pierde el permiso de publicar. Uno vencido no cuenta, y varios del mismo sonido cuentan como uno (F5.2).
        var struck = new List<SoundLibrarySound>();
        for (var i = 0; i < 4; i++)
        {
            var x = new SoundLibrarySound { Origin = "user", OwnerUserId = Owner, FilePath = $"/tmp/r{i}", MediaType = "sound", Name = $"r{i}", Status = "removed", CreatedAt = T0, UpdatedAt = T0 };
            db.SoundLibrarySounds.Add(x); struck.Add(x);
        }
        await db.SaveChangesAsync();
        var expiries = new[] { T0.AddDays(100), T0.AddDays(200), T0.AddDays(-1), T0.AddDays(300) };
        for (var i = 0; i < 4; i++)
            db.SoundLibraryReports.Add(new SoundLibraryReport { SoundId = struck[i].Id, Kind = "takedown", Reason = "copyright", Status = "accepted", StrikeExpiresAt = expiries[i], CreatedAt = T0, UpdatedAt = T0 });
        db.SoundLibraryReports.Add(new SoundLibraryReport { SoundId = struck[0].Id, Kind = "takedown", Reason = "copyright", Status = "accepted", StrikeExpiresAt = T0.AddDays(150), CreatedAt = T0, UpdatedAt = T0 });
        await db.SaveChangesAsync();
        Assert.Equal(3, await SoundLibraryStore.ActiveStrikesAsync(db, Owner, T0.AddDays(2)));
        Assert.Equal("publish_blocked", (await SoundLibraryStore.PublishAsync(db, Owner, s1.Id, true, T0.AddDays(2))).Error);

        // Mis subidas: solo lo de la cuenta.
        var mine = await SoundLibraryStore.MineAsync(db, Owner);
        Assert.Contains(mine, x => x.Id == s1.Id);
        Assert.DoesNotContain(mine, x => x.OwnerUserId != Owner);

        await tx.RollbackAsync();
    }
}
