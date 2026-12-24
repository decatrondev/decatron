using System.Text.Json;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.SoundLibrary;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Decatron.Tests;

/// <summary>Biblioteca de sonidos F3.1: armado inicial del tablero desde lo de hoy (reglas puras y flujo sobre decatron_schema, revierte).</summary>
public class SoundBoardBootstrapTests
{
    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
    private static readonly DateTime T0 = new(2026, 12, 18, 22, 0, 0, DateTimeKind.Utc);

    [Fact(DisplayName = "Biblioteca F3.1: qué se ve en cada botón migrado y tipo de los archivos de sistema")]
    public void LegacyVisual()
    {
        string V(string type, bool show, string? path, string? url, string? src)
            => (string)SoundBoardBootstrap.LegacyButtonSettings(type, show, path, null, url, src)["visual"]!;
        Assert.Equal("decatron", V("sound", true, null, null, "upload"));   // hoy: 🎵 genérico → animación de Decatron
        Assert.Equal("own", V("sound", true, "/uploads/x.png", null, "upload"));
        Assert.Equal("own", V("sound", true, null, "https://x/y.gif", "url"));
        Assert.Equal("decatron", V("sound", true, "/uploads/x.png", null, "url")); // fuente url sin url
        Assert.Equal("none", V("sound", false, "/uploads/x.png", null, "upload")); // imagen oculta a propósito: sigue oculta
        Assert.Equal("decatron", V("sound", false, null, null, "upload"));         // solo sonido, sin imagen: animación de Decatron
        Assert.Equal("none", V("video", true, null, null, "upload"));     // video, imagen y GIF se ven tal cual
        var keep = SoundBoardBootstrap.LegacyButtonSettings("video", true, "/uploads/x.png", "x.png", null, "upload");
        Assert.Equal(("/uploads/x.png", "x.png"), ((string?)keep["imagePath"], (string?)keep["imageName"])); // se conserva

        Assert.Equal("sound", SoundBoardBootstrap.SystemFileType("/system-files/sounds/fbi.mp3"));
        Assert.Equal("video", SoundBoardBootstrap.SystemFileType("/system-files/videos/fbi.mp4"));
        Assert.Equal("gif", SoundBoardBootstrap.SystemFileType("/system-files/images/a.gif"));
        Assert.Equal("image", SoundBoardBootstrap.SystemFileType("/system-files/images/a.png"));
        Assert.Null(SoundBoardBootstrap.SystemFileType("/system-files/../secret"));
        Assert.Null(SoundBoardBootstrap.SystemFileType("/uploads/a.mp3"));
        Assert.Null(SoundBoardBootstrap.SystemFileType(null));
        // Así lo guarda hoy sound_alert_reward_files en prod: se acepta y se guarda la ruta pública.
        Assert.Equal("video", SoundBoardBootstrap.SystemFileType("ClientApp/public/system-files/videos/test.mp4"));
        Assert.Equal("/system-files/sounds/fbi.mp3", SoundBoardBootstrap.NormalizeSystemPath("ClientApp/public/system-files/sounds/fbi.mp3"));
        Assert.Null(SoundBoardBootstrap.NormalizeSystemPath("ClientApp/public/uploads/x.mp3"));
    }

    private static async Task<User> NewUser(DecatronDbContext db, bool twitch)
    {
        var name = "sbqa" + Guid.NewGuid().ToString("N")[..12];
        var user = new User { Login = twitch ? name : "kick_" + name, DisplayName = name, TwitchId = twitch ? name : null, KickId = twitch ? null : name,
            KickUsername = twitch ? null : name, Email = "private@example.org", ProfileImageUrl = "",
            OfflineImageUrl = "", BroadcasterType = "", ViewCount = 0, Description = "", AccessToken = "", RefreshToken = "", TokenExpiration = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow, UniqueId = Guid.NewGuid().ToString("N") };
        db.Users.Add(user); await db.SaveChangesAsync(); return user;
    }

    [Fact(DisplayName = "Biblioteca F3.1: arma el tablero desde las recompensas de hoy, una sola vez y sin tocar las filas originales")]
    public async Task Flow()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        var tw = await NewUser(db, twitch: true);
        var kick = await NewUser(db, twitch: false);
        var members = new[] { tw.Id, kick.Id };
        var gal = tw.Login.ToLower();
        TimerMediaFile Media(string type, long user, string file, string category = "sound-alerts") => new()
        {
            ChannelName = gal, UserId = user, FileType = type, FilePath = "/tmp/" + file, FileName = file, OriginalFileName = file,
            Category = category, FileSize = 1000, DurationSeconds = type is "audio" or "sound" or "video" ? 2.5 : null, UploadedAt = T0, CreatedAt = T0,
        };
        var risa = Media("audio", tw.Id, "mi_risa.mp3");
        var baile = Media("video", kick.Id, "baile.mp4");
        var fondo = Media("image", tw.Id, "fondo.png", "backgrounds"); // del Timer: también pasa, privado
        db.TimerMediaFiles.AddRange(risa, baile, fondo);
        await db.SaveChangesAsync();

        // Ya registrado antes (F2): no se duplica.
        var pre = await SoundLibraryStore.RegisterAsync(db, tw.Id, members, fondo.Id, new SoundInput("Fondo", null, null, null, false), null, false, T0);
        Assert.Equal("terms_required", pre.Error); // sin términos no se registra: el armado no los pide (lo de hoy pasa privado)

        var sys = "/system-files/sounds/sbqa_" + Guid.NewGuid().ToString("N")[..8] + ".mp3";
        SoundAlertRewardFile Rf(long user, string reward, int? media, string? system, bool show = true, string? img = null, string? url = null,
            string src = "upload", int? vol = null, bool on = true) => new()
        {
            UserId = user, RewardId = reward, RewardTitle = "Recompensa " + reward, MediaFileId = media, SystemFilePath = system, ShowImage = show,
            ImagePath = img, ImageUrl = url, ImageSource = src, Volume = vol, Enabled = on, CreatedAt = T0, UpdatedAt = T0,
        };
        var r1 = Rf(tw.Id, "r1", risa.Id, null);                                   // sonido con 🎵 → animación
        var r2 = Rf(kick.Id, "k1", baile.Id, null, vol: 40);                      // video en Kick con volumen
        var r3 = Rf(tw.Id, "r3", null, sys, img: "/uploads/i.png");              // sistema con imagen propia
        var r4 = Rf(tw.Id, "r4", risa.Id, null, show: false, on: false);          // solo sonido, apagada
        var r5 = Rf(tw.Id, "r5", null, "ClientApp/public" + sys, url: "https://e/x.gif", src: "url"); // mismo de sistema con la ruta como en prod
        var r6 = Rf(tw.Id, "r6", null, "/uploads/../nada.mp3");                   // sin archivo válido: sin botón
        db.SoundAlertRewardFiles.AddRange(r1, r2, r3, r4, r5, r6);
        db.SoundBoardChannels.Add(new SoundBoardChannel { ChannelOwnerId = tw.Id, Enabled = false, CreatedAt = T0, UpdatedAt = T0 });
        await db.SaveChangesAsync();
        var before = JsonSerializer.Serialize(await db.SoundAlertRewardFiles.AsNoTracking().Where(r => members.Contains(r.UserId)).OrderBy(r => r.Id)
            .Select(r => new { r.Id, r.MediaFileId, r.SystemFilePath, r.Volume, r.Enabled, r.ShowImage, r.ImagePath, r.UpdatedAt }).ToListAsync());

        // Apagado: no arma nada.
        Assert.False((await SoundBoardBootstrap.RunAsync(db, tw.Id, members, gal, T0)).Ran);
        Assert.False(await db.SoundBoards.AnyAsync(b => b.ChannelOwnerId == tw.Id));

        var ch = await db.SoundBoardChannels.FirstAsync(x => x.ChannelOwnerId == tw.Id);
        ch.Enabled = true; await db.SaveChangesAsync();
        var res = await SoundBoardBootstrap.RunAsync(db, tw.Id, members, gal, T0);
        Assert.True(res.Ran);
        Assert.Equal((3, 1, 5), (res.GalleryRegistered, res.SystemSounds, res.Buttons));

        // Galería → privada, de la cuenta, sin procesar; «audio» queda como sound.
        var mine = await db.SoundLibrarySounds.Where(s => s.OwnerUserId == tw.Id).OrderBy(s => s.MediaFileId).ToListAsync();
        Assert.Equal(3, mine.Count);
        Assert.All(mine, s => Assert.Equal(("private", "user", false), (s.Visibility, s.Origin, s.Processed)));
        Assert.Equal(("mi risa", "sound", 2500), (mine[0].Name, mine[0].MediaType, mine[0].DurationMs));
        var sysSound = await db.SoundLibrarySounds.SingleAsync(s => s.FilePath == sys);
        Assert.Equal(("decatron", "private", (long?)null), (sysSound.Origin, sysSound.Visibility, sysSound.OwnerUserId));

        // Perfil «Principal» activo y un botón por asignación válida, en el orden de hoy.
        var ch2 = await db.SoundBoardChannels.AsNoTracking().FirstAsync(x => x.ChannelOwnerId == tw.Id);
        Assert.Equal((res.BoardId, true), (ch2.ActiveBoardId, ch2.MigratedAt != null));
        Assert.Equal("Principal", (await db.SoundBoards.SingleAsync(b => b.ChannelOwnerId == tw.Id)).Name);
        var buttons = await db.SoundBoardButtons.Where(b => b.ChannelOwnerId == tw.Id).OrderBy(b => b.SortOrder).ToListAsync();
        Assert.Equal(new long?[] { r1.Id, r2.Id, r3.Id, r4.Id, r5.Id }, buttons.Select(b => b.LegacyRewardFileId).ToArray());
        // Rol y esperas = los valores de los botones nuevos del comando del chat (F4.2); las recompensas no los respetan por defecto.
        Assert.All(buttons, b => Assert.Equal((30, 120, "subs", (string?)null), (b.CooldownS, b.UserCooldownS, b.AllowedRole, b.Command)));
        // F4.4: nacen de una recompensa (con costo): el comando nace apagado para que no se pidan gratis por el chat.
        Assert.All(buttons, b => Assert.False(b.CommandEnabled));
        Assert.Equal("Recompensa r1", buttons[0].Name);
        Assert.Equal(((short?)40, false), (buttons[1].Volume, buttons[3].Enabled));
        string Visual(SoundBoardButton b) => JsonDocument.Parse(b.Settings).RootElement.GetProperty("visual").GetString()!;
        Assert.Equal(new[] { "decatron", "none", "own", "decatron", "own" }, buttons.Select(Visual).ToArray());

        var ids = buttons.Select(b => b.Id).ToList();
        var rewards = await db.SoundBoardButtonRewards.Where(r => ids.Contains(r.ButtonId)).OrderBy(r => r.ButtonId).ToListAsync();
        Assert.Equal(new[] { "twitch", "kick", "twitch", "twitch", "twitch" }, rewards.Select(r => r.Platform).ToArray());
        Assert.Equal(new[] { "r1", "k1", "r3", "r4", "r5" }, rewards.Select(r => r.RewardId).ToArray());
        var media = await db.SoundBoardButtonMedia.Where(m => ids.Contains(m.ButtonId)).ToListAsync();
        Assert.Equal(5, media.Count);
        Assert.All(media, m => Assert.Equal(100, m.Volume));
        Assert.Equal(1, mine[0].AddsCount);  // la risa está en dos botones del mismo tablero: cuenta un tablero
        Assert.Equal(1, sysSound.AddsCount);

        // Lo de hoy, intacto.
        var after = JsonSerializer.Serialize(await db.SoundAlertRewardFiles.AsNoTracking().Where(r => members.Contains(r.UserId)).OrderBy(r => r.Id)
            .Select(r => new { r.Id, r.MediaFileId, r.SystemFilePath, r.Volume, r.Enabled, r.ShowImage, r.ImagePath, r.UpdatedAt }).ToListAsync());
        Assert.Equal(before, after);
        Assert.Equal(3, await db.TimerMediaFiles.CountAsync(m => m.ChannelName == gal));

        // Una sola vez.
        Assert.False((await SoundBoardBootstrap.RunAsync(db, tw.Id, members, gal, T0)).Ran);
        Assert.Equal(5, await db.SoundBoardButtons.CountAsync(b => b.ChannelOwnerId == tw.Id));

        // Otra cuenta con el mismo archivo de sistema: reutiliza la fila «de Decatron» (no la duplica).
        var other = await NewUser(db, twitch: true);
        db.SoundAlertRewardFiles.Add(Rf(other.Id, "o1", null, sys));
        db.SoundBoardChannels.Add(new SoundBoardChannel { ChannelOwnerId = other.Id, Enabled = true, CreatedAt = T0, UpdatedAt = T0 });
        await db.SaveChangesAsync();
        var res2 = await SoundBoardBootstrap.RunAsync(db, other.Id, new[] { other.Id }, other.Login.ToLower(), T0);
        Assert.Equal((0, 0, 1), (res2.GalleryRegistered, res2.SystemSounds, res2.Buttons));
        Assert.Equal(1, await db.SoundLibrarySounds.CountAsync(s => s.FilePath == sys));
        await db.Entry(sysSound).ReloadAsync();
        Assert.Equal(2, sysSound.AddsCount);

        await tx.RollbackAsync();
    }
}
