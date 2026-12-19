using System.Diagnostics;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.SoundLibrary;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Decatron.Tests;

/// <summary>Biblioteca de sonidos F2: importar desde clips del propio canal (reglas, recorte real con ffmpeg y registro sobre decatron_schema, revierte).</summary>
public class SoundLibraryClipImportTests
{
    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
    private static readonly DateTime T0 = new(2026, 12, 18, 20, 0, 0, DateTimeKind.Utc);

    [Fact(DisplayName = "Biblioteca clips: tramo válido, hasta 60 s, solo sonido o video, id de clip limpio")]
    public void TrimRules()
    {
        Assert.Null(SoundLibraryRules.ClipTrimBlock("sound", 0, 60_000, 60_000));
        Assert.Null(SoundLibraryRules.ClipTrimBlock("video", 5_000, 35_000, 40_000));
        Assert.Null(SoundLibraryRules.ClipTrimBlock("sound", 0, 10_000, 0)); // sin duración conocida todavía
        Assert.Equal("too_long", SoundLibraryRules.ClipTrimBlock("sound", 0, 60_001, 0));
        Assert.Equal("too_short", SoundLibraryRules.ClipTrimBlock("sound", 1_000, 1_499, 5_000));
        Assert.Null(SoundLibraryRules.ClipTrimBlock("sound", 1_000, 1_500, 5_000));
        Assert.Equal("bad_range", SoundLibraryRules.ClipTrimBlock("sound", 3_000, 3_000, 5_000));
        Assert.Equal("bad_range", SoundLibraryRules.ClipTrimBlock("sound", -1, 3_000, 5_000));
        Assert.Equal("bad_range", SoundLibraryRules.ClipTrimBlock("sound", 0, 5_001, 5_000)); // más allá del clip
        Assert.Equal("bad_mode", SoundLibraryRules.ClipTrimBlock("gif", 0, 3_000, 5_000));
        Assert.Equal("bad_mode", SoundLibraryRules.ClipTrimBlock(null, 0, 3_000, 5_000));

        Assert.True(SoundLibraryRules.IsValidClipId("AwkwardHelplessSalamanderSwiftRage-abc_12"));
        Assert.False(SoundLibraryRules.IsValidClipId(""));
        Assert.False(SoundLibraryRules.IsValidClipId("../etc/passwd"));
        Assert.False(SoundLibraryRules.IsValidClipId("abc?x=1"));
        Assert.Equal("https://clips.twitch.tv/Abc", SoundLibraryRules.ClipSourceUrl("Abc"));
    }

    private static async Task Ffmpeg(params string[] args)
    {
        var psi = new ProcessStartInfo("ffmpeg") { RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        await p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        Assert.Equal(0, p.ExitCode);
    }

    private static async Task<(int W, int H)> VideoSize(string file)
    {
        var psi = new ProcessStartInfo("ffprobe") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in new[] { "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=width,height", "-of", "csv=p=0", file }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var o = (await p.StandardOutput.ReadToEndAsync()).Trim().Split(',');
        await p.WaitForExitAsync();
        return (int.Parse(o[0]), int.Parse(o[1]));
    }

    [Fact(DisplayName = "Biblioteca clips: recorta solo el audio (mp3) o el video (mp4 hasta 720p) sin tocar el clip original")]
    public async Task Cut()
    {
        var dir = Path.Combine(Path.GetTempPath(), "slclip-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // «Clip» de 6 s a 1080p con tono.
            var clip = Path.Combine(dir, "clip_x.mp4");
            await Ffmpeg("-hide_banner", "-nostdin", "-y", "-f", "lavfi", "-i", "testsrc2=size=1920x1080:rate=30:duration=6",
                "-f", "lavfi", "-i", "sine=frequency=440:duration=6:sample_rate=48000", "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "aac", "-shortest", clip);
            var original = await File.ReadAllBytesAsync(clip);
            var proc = new SoundMediaProcessor(NullLogger<SoundMediaProcessor>.Instance);

            var mp3 = Path.Combine(dir, "a.mp3");
            Assert.True(await proc.CutClipAsync(clip, mp3, 1_000, 3_500, audioOnly: true));
            Assert.InRange((await proc.ProbeDurationMsAsync(mp3))!.Value, 2_300, 2_700);

            var mp4 = Path.Combine(dir, "v.mp4");
            Assert.True(await proc.CutClipAsync(clip, mp4, 2_000, 5_000, audioOnly: false));
            Assert.InRange((await proc.ProbeDurationMsAsync(mp4))!.Value, 2_800, 3_200);
            Assert.Equal((1280, 720), await VideoSize(mp4));

            Assert.Equal(original, await File.ReadAllBytesAsync(clip)); // el clip no se toca
            Assert.Empty(Directory.GetFiles(dir, ".proc-*"));           // no deja temporales

            // No pisa un archivo que ya existe ni deja basura si falla.
            Assert.False(await proc.CutClipAsync(clip, mp3, 0, 1_000, audioOnly: true));
            var broken = Path.Combine(dir, "roto.mp4");
            await File.WriteAllTextAsync(broken, "no soy video");
            Assert.False(await proc.CutClipAsync(broken, Path.Combine(dir, "b.mp3"), 0, 1_000, audioOnly: true));
            Assert.False(File.Exists(Path.Combine(dir, "b.mp3")));
            Assert.Empty(Directory.GetFiles(dir, ".proc-*"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact(DisplayName = "Biblioteca clips: lo importado nace privado y guarda de qué clip salió")]
    public async Task RegisterWithSource()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        var name = "slcl" + Guid.NewGuid().ToString("N")[..12];
        var user = new User { Login = name, DisplayName = name, TwitchId = name, Email = "private@example.org", ProfileImageUrl = "",
            OfflineImageUrl = "", BroadcasterType = "", ViewCount = 0, Description = "", AccessToken = "", RefreshToken = "", TokenExpiration = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow, UniqueId = Guid.NewGuid().ToString("N") };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        Assert.Equal(name, await SoundLibraryGallery.ChannelNameAsync(db, user.Id));

        var media = new TimerMediaFile { ChannelName = name, UserId = user.Id, FileType = "sound", FilePath = "/tmp/x", FileName = "clip_A_1.mp3",
            OriginalFileName = "Grito.mp3", Category = SoundLibraryGallery.Category, FileSize = 50_000, UploadedAt = T0, CreatedAt = T0 };
        db.TimerMediaFiles.Add(media);
        db.SoundBoardChannels.Add(new SoundBoardChannel { ChannelOwnerId = user.Id });
        await db.SaveChangesAsync();
        await SoundLibraryStore.AcceptTermsAsync(db, user.Id, user.Id, "es", T0);

        var r = await SoundLibraryStore.RegisterAsync(db, user.Id, new[] { user.Id }, media.Id,
            new SoundInput("Grito", "scares", null, null, false), 45_000, true, T0, SoundLibraryRules.ClipSourceUrl("A"));
        Assert.Null(r.Error);
        Assert.Equal(("private", "https://clips.twitch.tv/A", 45_000), (r.Sound!.Visibility, r.Sound.SourceUrl, r.Sound.DurationMs));
        // 45 s se puede tener privado, pero no publicar (freno de 30 s).
        Assert.Equal("too_long", (await SoundLibraryStore.PublishAsync(db, user.Id, r.Sound.Id, true, T0)).Error);

        await tx.RollbackAsync();
    }
}
