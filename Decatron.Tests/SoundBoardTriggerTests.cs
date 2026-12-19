using System.Text.Json;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Hubs;
using Decatron.Services;
using Decatron.Services.Accounts;
using Decatron.Services.SoundLibrary;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Decatron.Tests;

/// <summary>
/// Biblioteca de sonidos F4.1: los canjes de recompensas salen del botón del perfil activo cuando el tablero está a cargo, y de lo
/// de hoy cuando no. Lo importante es que cada canje toma UN solo camino (nunca suena dos veces). Sobre decatron_schema (revierte).
/// </summary>
public class SoundBoardTriggerTests
{
    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
    private static readonly DateTime T0 = new(2026, 12, 18, 23, 0, 0, DateTimeKind.Utc);

    private sealed class RecordingProxy : IClientProxy
    {
        public readonly List<(string Method, object?[] Args)> Calls = new();
        public Task SendCoreAsync(string method, object?[] args, CancellationToken ct = default) { Calls.Add((method, args)); return Task.CompletedTask; }
    }
    private sealed class RecordingClients : IHubClients
    {
        public readonly RecordingProxy P = new();
        public IClientProxy All => P;
        public IClientProxy AllExcept(IReadOnlyList<string> c) => P;
        public IClientProxy Client(string c) => P;
        public IClientProxy Clients(IReadOnlyList<string> c) => P;
        public IClientProxy Group(string g) => P;
        public IClientProxy GroupExcept(string g, IReadOnlyList<string> c) => P;
        public IClientProxy Groups(IReadOnlyList<string> g) => P;
        public IClientProxy User(string u) => P;
        public IClientProxy Users(IReadOnlyList<string> u) => P;
    }
    private sealed class NoGroups : IGroupManager
    {
        public Task AddToGroupAsync(string c, string g, CancellationToken ct = default) => Task.CompletedTask;
        public Task RemoveFromGroupAsync(string c, string g, CancellationToken ct = default) => Task.CompletedTask;
    }
    private sealed class RecordingHub : IHubContext<OverlayHub>
    {
        public readonly RecordingClients C = new();
        public IHubClients Clients => C;
        public IGroupManager Groups { get; } = new NoGroups();
    }

    [Fact(DisplayName = "Biblioteca F4.1: límites, volumen, qué se ve y ajustes de disparo (reglas puras)")]
    public void Rules()
    {
        var b = new SoundBoardButton { CooldownS = 30, UserCooldownS = 120, PerStreamLimit = 2 };
        Assert.Null(SoundBoardTrigger.LimitBlock(b, T0, null, null, null));
        Assert.Equal("cooldown", SoundBoardTrigger.LimitBlock(b, T0, T0.AddSeconds(-29), null, null));
        Assert.Null(SoundBoardTrigger.LimitBlock(b, T0, T0.AddSeconds(-30), null, null));
        Assert.Equal("user_cooldown", SoundBoardTrigger.LimitBlock(b, T0, T0.AddSeconds(-60), T0.AddSeconds(-60), null));
        Assert.Equal("limit", SoundBoardTrigger.LimitBlock(b, T0, null, null, 2));
        Assert.Null(SoundBoardTrigger.LimitBlock(b, T0, null, null, 1));
        Assert.Null(SoundBoardTrigger.LimitBlock(new SoundBoardButton { CooldownS = 0, UserCooldownS = 0 }, T0, T0, T0, 99)); // migrados

        Assert.Equal(70, SoundBoardTrigger.Volume(null, null, 100));     // como hoy: 70 por defecto
        Assert.Equal(55, SoundBoardTrigger.Volume(null, 55, 100));       // el global
        Assert.Equal(40, SoundBoardTrigger.Volume(80, 55, 50));          // botón × archivo
        Assert.Equal(0, SoundBoardTrigger.Volume(0, 55, 100));

        Assert.Equal(new BoardVisual(false, null, null, null), SoundBoardTrigger.Visual("{\"visual\":\"none\"}", "sound"));
        Assert.Equal(new BoardVisual(false, null, null, null), SoundBoardTrigger.Visual("{\"visual\":\"decatron\"}", "video")); // videos tal cual
        Assert.Equal(new BoardVisual(true, null, "mascot", "#3b82f6"), SoundBoardTrigger.Visual("{}", "sound"));
        Assert.Equal(new BoardVisual(true, null, "eq", "#ff0000"), SoundBoardTrigger.Visual("{\"visual\":\"decatron\",\"visualStyle\":\"eq\",\"visualColor\":\"#ff0000\"}", "sound"));
        Assert.Equal(new BoardVisual(true, null, "mascot", "#3b82f6"), SoundBoardTrigger.Visual("{\"visualStyle\":\"x\",\"visualColor\":\"red\"}", "sound"));
        Assert.Equal(new BoardVisual(true, "https://x/y.png", null, null), SoundBoardTrigger.Visual("{\"visual\":\"own\",\"ownImage\":\"url\",\"imageUrl\":\"https://x/y.png\"}", "sound"));
        Assert.Equal("/uploads/a.png", SoundBoardTrigger.Visual("{\"visual\":\"own\",\"ownImage\":\"upload\",\"imagePath\":\"ClientApp/public/uploads/a.png\"}", "sound").ImageUrl);
        Assert.Equal("mascot", SoundBoardTrigger.Visual("{\"visual\":\"own\",\"ownImage\":\"upload\"}", "sound").DecatronStyle); // sin imagen: nunca el 🎵
        Assert.Equal("mascot", SoundBoardTrigger.Visual("no es json", "sound").DecatronStyle);

        Assert.Equal(BoardTriggerSettings.Default, BoardTriggerSettings.Parse(null));
        Assert.Equal(BoardTriggerSettings.Default, BoardTriggerSettings.Parse("{\"showAdult\":true}"));
        Assert.Equal(new BoardTriggerSettings(true, false), BoardTriggerSettings.Parse("{\"rewardsUseLimits\":true}"));
        Assert.Equal(new BoardTriggerSettings(false, true), BoardTriggerSettings.Parse("{\"rewardsUseLimits\":false,\"tipsUseLimits\":true}"));
        Assert.Equal(BoardTriggerSettings.Default, BoardTriggerSettings.Parse("[1]"));
    }

    [Fact(DisplayName = "Biblioteca F4.1: un solo camino por canje (tablero o lo de hoy), Rueda por lo de hoy, límites según el ajuste")]
    public async Task Flow()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        var name = "sbtr" + Guid.NewGuid().ToString("N")[..12];
        var me = new User { Login = name, DisplayName = name, TwitchId = name, Email = "private@example.org", ProfileImageUrl = "",
            OfflineImageUrl = "", BroadcasterType = "", ViewCount = 0, Description = "", AccessToken = "", RefreshToken = "", TokenExpiration = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow, UniqueId = Guid.NewGuid().ToString("N") };
        db.Users.Add(me); await db.SaveChangesAsync();

        // Lo de hoy: una recompensa con su archivo de sistema.
        db.SoundAlertRewardFiles.Add(new SoundAlertRewardFile { UserId = me.Id, RewardId = "rw-hoy", RewardTitle = "Hoy", SystemFilePath = "/system-files/sounds/fbi.mp3", ShowImage = false });
        // El tablero: un perfil activo con un botón de la recompensa «rw-tab».
        var sound = new SoundLibrarySound { Origin = "decatron", FilePath = "/system-files/sounds/" + name + ".mp3", MediaType = "sound", Name = "Bocina",
            Visibility = "private", Status = "active", CreatedAt = T0, UpdatedAt = T0 };
        db.SoundLibrarySounds.Add(sound);
        var board = new SoundBoard { ChannelOwnerId = me.Id, Name = "Principal", CreatedAt = T0, UpdatedAt = T0 };
        db.SoundBoards.Add(board);
        await db.SaveChangesAsync();
        var channel = new SoundBoardChannel { ChannelOwnerId = me.Id, Enabled = false, ActiveBoardId = board.Id, CreatedAt = T0, UpdatedAt = T0 };
        db.SoundBoardChannels.Add(channel);
        var button = new SoundBoardButton { ChannelOwnerId = me.Id, BoardId = board.Id, Name = "Bocina", Enabled = true, CooldownS = 60, UserCooldownS = 0,
            Volume = 80, Settings = "{\"visual\":\"decatron\",\"visualStyle\":\"waves\"}", CreatedAt = T0, UpdatedAt = T0 };
        db.SoundBoardButtons.Add(button);
        await db.SaveChangesAsync();
        db.SoundBoardButtonMedia.Add(new SoundBoardButtonMedia { ButtonId = button.Id, SoundId = sound.Id, Volume = 50 });
        db.SoundBoardButtonRewards.Add(new SoundBoardButtonReward { ChannelOwnerId = me.Id, ButtonId = button.Id, BoardId = board.Id, Platform = "twitch", RewardId = "rw-tab", RewardTitle = "Tablero" });
        await db.SaveChangesAsync();

        var hub = new RecordingHub();
        var accounts = new AccountChannelResolver(new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), NullLogger<AccountChannelResolver>.Instance);
        var svc = new SoundAlertTriggerService(db, hub, accounts, NullLogger<SoundAlertTriggerService>.Instance, new ServiceCollection().BuildServiceProvider());
        SoundAlertRedemption R(string reward, string viewer = "v1", bool wheel = false)
            => new(me.Id, name, reward, reward, viewer + "_login", viewer, DateTimeOffset.UtcNow, wheel);
        var calls = hub.C.P.Calls;
        JsonElement Last() => JsonSerializer.SerializeToElement(calls[^1].Args[0]);
        async Task<List<SoundAlertHistory>> History() => await db.SoundAlertHistories.Where(h => h.UserId == me.Id).OrderBy(h => h.Id).ToListAsync();

        // 1) Interruptor apagado: todo por lo de hoy (el botón del tablero no existe para lo de hoy).
        await svc.TriggerAsync(R("rw-hoy"));
        Assert.Single(calls);
        Assert.EndsWith("/fbi.mp3", Last().GetProperty("fileUrl").GetString());
        await svc.TriggerAsync(R("rw-tab"));
        Assert.Single(calls);
        Assert.Equal("No hay archivo configurado", (await History())[^1].ErrorMessage);

        // 2) Prendido pero sin armar (migrated_at vacío): sigue lo de hoy.
        channel.Enabled = true; await db.SaveChangesAsync();
        await svc.TriggerAsync(R("rw-hoy"));
        Assert.Equal(2, calls.Count);

        // 3) Armado: la recompensa del tablero suena UNA vez desde el botón; la de hoy sin botón en el perfil no suena.
        channel.MigratedAt = T0; await db.SaveChangesAsync();
        await svc.TriggerAsync(R("rw-tab"));
        Assert.Equal(3, calls.Count);
        var alert = Last();
        Assert.Equal("ShowSoundAlert", calls[^1].Method);
        Assert.Equal(sound.FilePath, alert.GetProperty("fileUrl").GetString());
        Assert.Equal(40, alert.GetProperty("volume").GetInt32());       // 80 del botón × 50 % del archivo
        Assert.Equal("waves", alert.GetProperty("soundVisual").GetProperty("style").GetString());
        Assert.True(alert.GetProperty("showImage").GetBoolean());
        Assert.Equal("rw-tab", alert.GetProperty("reward").GetString()); // el título viene del canje, como hoy
        var play = await db.SoundBoardPlays.SingleAsync(p => p.ChannelOwnerId == me.Id);
        Assert.Equal(("played", "reward", "v1", sound.Id), (play.Status, play.Via, play.ViewerId, play.SoundId!.Value));
        Assert.Null(play.ViewerRole); // F4.5b: sin datos en la tabla de roles, el rol no se sabe (nunca se adivina)
        Assert.True((await History())[^1].PlayedSuccessfully);
        Assert.Equal(1, (await db.SoundLibrarySounds.SingleAsync(s => s.Id == sound.Id)).PlaysCount);

        await svc.TriggerAsync(R("rw-hoy"));
        Assert.Equal(3, calls.Count);
        Assert.Equal("Sin botón en este perfil", (await History())[^1].ErrorMessage);

        // 4) La Rueda sigue por lo de hoy aunque el tablero esté a cargo.
        await svc.TriggerAsync(R("rw-hoy", wheel: true));
        Assert.Equal(4, calls.Count);
        Assert.EndsWith("/fbi.mp3", Last().GetProperty("fileUrl").GetString());

        // 5) Enfriamiento de 60 s: con la base (lo pagado suena siempre) vuelve a sonar; con el ajuste prendido se frena.
        await svc.TriggerAsync(R("rw-tab", "v2"));
        Assert.Equal(5, calls.Count);
        channel.Settings = "{\"rewardsUseLimits\":true}"; await db.SaveChangesAsync();
        await svc.TriggerAsync(R("rw-tab", "v3"));
        Assert.Equal(5, calls.Count);
        var skipped = await db.SoundBoardPlays.Where(p => p.ChannelOwnerId == me.Id).OrderByDescending(p => p.Id).FirstAsync();
        Assert.Equal(("skipped", "cooldown"), (skipped.Status, skipped.Reason));
        Assert.Equal("Botón en enfriamiento", (await History())[^1].ErrorMessage);

        // 6) Botón apagado: no suena y queda el motivo.
        channel.Settings = "{}"; button.Enabled = false; await db.SaveChangesAsync();
        await svc.TriggerAsync(R("rw-tab"));
        Assert.Equal(5, calls.Count);
        Assert.Equal("disabled", (await db.SoundBoardPlays.Where(p => p.ChannelOwnerId == me.Id).OrderByDescending(p => p.Id).FirstAsync()).Reason);

        // 6b) F4.2: un pedido del chat (PlayBoardButtonAsync) respeta siempre los límites del botón y queda con su vía.
        button.Enabled = true; await db.SaveChangesAsync();
        var cmd = new BoardButtonPlay(me.Id, name, me.Id, button.Id, "twitch", "command", "v9", "v9_login", button.Name, ApplyButtonLimits: true);
        Assert.Equal("cooldown", await svc.PlayBoardButtonAsync(cmd)); // sonó hace menos de 60 s (paso 5)
        Assert.Equal(5, calls.Count);
        button.CooldownS = 0; await db.SaveChangesAsync();
        Assert.Null(await svc.PlayBoardButtonAsync(cmd));
        Assert.Equal(6, calls.Count);
        Assert.Equal("Bocina", Last().GetProperty("reward").GetString());
        var viaCmd = await db.SoundBoardPlays.Where(p => p.ChannelOwnerId == me.Id).OrderByDescending(p => p.Id).FirstAsync();
        Assert.Equal(("played", "command", "v9"), (viaCmd.Status, viaCmd.Via, viaCmd.ViewerId));
        Assert.Equal("no_button", await svc.PlayBoardButtonAsync(cmd with { OwnerId = me.Id + 1_000_000 })); // botón de otra cuenta
        var histBefore = (await History()).Count;
        Assert.Equal(histBefore, (await History()).Count); // el chat no escribe en el historial de canjes

        // 7) Apagar el interruptor vuelve a lo de hoy al instante.
        channel.Enabled = false; await db.SaveChangesAsync();
        await svc.TriggerAsync(R("rw-hoy"));
        Assert.Equal(7, calls.Count);
    }
}
