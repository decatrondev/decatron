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
        Assert.Equal(new BoardTriggerSettings(true, false, false, 240, "played"), BoardTriggerSettings.Parse("{\"rewardsUseLimits\":true,\"rewardsWait\":false,\"rewardsWaitMaxMin\":9999,\"rewardsPoints\":\"played\"}"));
        Assert.Equal("manual", BoardTriggerSettings.Parse("{\"rewardsPoints\":\"x\"}").RewardsPoints);
        // Regla propia de un botón
        var general = new BoardTriggerSettings(true, false, false, 10, "charge");
        Assert.Equal(general, general.ForButton("{\"onLimit\":\"general\",\"points\":\"general\"}"));
        Assert.Equal((false, "played"), (general.ForButton("{\"onLimit\":\"play\",\"points\":\"played\"}").RewardsUseLimits, general.ForButton("{\"points\":\"played\"}").RewardsPoints));
        Assert.True(general.ForButton("{\"onLimit\":\"wait\"}").RewardsWait);
        Assert.Equal(("fulfill", "refund", "fulfill", "none"), (SoundPointsRules.After("charge", false), SoundPointsRules.After("played", false), SoundPointsRules.After("played", true), SoundPointsRules.After("manual", false)));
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
        channel.Settings = "{\"rewardsUseLimits\":true,\"rewardsWait\":false}"; await db.SaveChangesAsync();
        await svc.TriggerAsync(R("rw-tab", "v3"));
        Assert.Equal(5, calls.Count);
        var skipped = await db.SoundBoardPlays.Where(p => p.ChannelOwnerId == me.Id).OrderByDescending(p => p.Id).FirstAsync();
        Assert.Equal(("skipped", "cooldown"), (skipped.Status, skipped.Reason));
        Assert.Equal("Botón en enfriamiento", (await History())[^1].ErrorMessage);

        // 5b) Esperar turno y puntos: el frenado espera, suena en orden cuando puede y los puntos siguen la regla.
        channel.Settings = "{\"rewardsUseLimits\":true,\"rewardsPoints\":\"played\"}"; await db.SaveChangesAsync();
        var open = true;
        // Con la cuenta resuelta (los avisos «empezó a sonar» van por cuenta): cada alerta sale a los dos grupos.
        var hub2 = new RecordingHub();
        var accounts2 = new AccountChannelResolver(new ServiceCollection().AddSingleton(db).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), NullLogger<AccountChannelResolver>.Instance);
        var svc2 = new SoundAlertTriggerService(db, hub2, accounts2, NullLogger<SoundAlertTriggerService>.Instance, new ServiceCollection().BuildServiceProvider()) { OverlayOpen = (_, _) => open };
        List<JsonElement> Sent() => hub2.C.P.Calls.Where(c => c.Method == "ShowSoundAlert").Select(c => JsonSerializer.SerializeToElement(c.Args[0])).DistinctBy(e => e.GetProperty("id").GetString()).ToList();
        SoundAlertRedemption C(string id, string viewer) => R("rw-tab", viewer) with { RedemptionId = id };
        async Task<SoundBoardRedemption> Row(string id) => await db.SoundBoardRedemptions.SingleAsync(r => r.RedemptionId == name + id);
        var solved = new List<string>();
        var processor = new SoundRedemptionProcessor(db, svc2, accounts2, (r, _) => { solved.Add(r.RedemptionId[name.Length..] + ":" + r.Points); return Task.FromResult((true, (string?)null)); }, NullLogger.Instance);
        var t0 = DateTime.UtcNow;
        await svc2.TriggerAsync(C(name + "a", "w1")); await svc2.TriggerAsync(C(name + "b", "w2")); await svc2.TriggerAsync(C(name + "a", "w1"));
        Assert.Empty(Sent());                                                  // esperan, no dan error
        Assert.Equal("waiting", (await Row("a")).State);
        Assert.InRange(((await Row("a")).DueAt - t0).TotalSeconds, 50, 61);
        Assert.Equal(1, await db.SoundBoardRedemptions.CountAsync(r => r.RedemptionId == name + "a")); // el mismo canje no entra dos veces
        Assert.True(await processor.RunAsync(t0.AddSeconds(20)));
        Assert.Empty(Sent());
        await processor.RunAsync(t0.AddSeconds(62));                                   // suena uno solo: el segundo vuelve a esperar 60 s
        Assert.Single(Sent());
        Assert.Equal("w1_login", Sent()[^1].GetProperty("redeemer").GetString());
        Assert.Equal(("sent", "waiting", "none"), ((await Row("a")).State, (await Row("b")).State, (await Row("a")).Points));
        Assert.Empty(solved);                                                          // no se cobra hasta que empiece a sonar
        SoundStarts.Started((await Row("a")).AlertId!, name, t0.AddSeconds(63));
        await processor.RunAsync(t0.AddSeconds(64));
        Assert.Equal(new[] { "a:fulfill" }, solved);
        Assert.Equal(("played", "fulfilled"), ((await Row("a")).State, (await Row("a")).Points));
        // Mandado y nunca empezó, y ya empezó uno posterior: se devuelve y deja de contar como sonado.
        await processor.RunAsync(t0.AddSeconds(125));
        Assert.Equal("sent", (await Row("b")).State);
        SoundStarts.Sent(name + "x", new SoundStart(name, name, "Otro", "z", "twitch", t0.AddSeconds(130)));
        SoundStarts.Started(name + "x", name, t0.AddSeconds(131));
        await processor.RunAsync(t0.AddSeconds(140));
        Assert.Equal(("not_played", "not_heard", "refunded"), ((await Row("b")).State, (await Row("b")).Reason, (await Row("b")).Points));
        var lostId = (await Row("b")).PlayId;
        Assert.Equal("skipped", (await db.SoundBoardPlays.SingleAsync(p => p.Id == lostId)).Status);
        // OBS cerrado: no se manda y se devuelve. Vaciar la cola: también los que esperan. Pasado el máximo: no suena.
        var n0 = Sent().Count; open = false; button.CooldownS = 0; await db.SaveChangesAsync();
        await svc2.TriggerAsync(C(name + "c", "w3"));
        Assert.Equal((n0, "no_overlay"), (Sent().Count, (await Row("c")).Reason));
        open = true; button.CooldownS = 300; await db.SaveChangesAsync();
        await svc2.TriggerAsync(C(name + "d", "w4"));
        Assert.Equal(1, await SoundRedemptionProcessor.ClearAsync(db, me.Id, DateTime.UtcNow));
        await svc2.TriggerAsync(C(name + "e", "w5"));
        await processor.RunAsync(DateTime.UtcNow.AddMinutes(11));
        Assert.Equal(("cleared", "refunded", "wait_expired", "refunded"), ((await Row("d")).Reason, (await Row("d")).Points, (await Row("e")).Reason, (await Row("e")).Points));
        button.CooldownS = 3600; await db.SaveChangesAsync();
        await svc2.TriggerAsync(C(name + "g", "w7"));                                  // ni en el máximo le tocaría: se devuelve ya
        Assert.Equal(("not_played", "cooldown", "refund"), ((await Row("g")).State, (await Row("g")).Reason, (await Row("g")).Points));
        // Sin esperar y cobrando siempre: el que no suena también se cobra, y queda cuánto faltaba.
        channel.Settings = "{\"rewardsUseLimits\":true,\"rewardsWait\":false,\"rewardsPoints\":\"charge\"}"; await db.SaveChangesAsync();
        await svc2.TriggerAsync(C(name + "f", "w6"));
        await processor.RunAsync(DateTime.UtcNow.AddSeconds(1));
        Assert.Equal(("not_played", "cooldown", "fulfilled"), ((await Row("f")).State, (await Row("f")).Reason, (await Row("f")).Points));
        Assert.InRange((await db.SoundBoardPlays.Where(p => p.ChannelOwnerId == me.Id).OrderByDescending(p => p.Id).FirstAsync()).WaitLeftS!.Value, 1, 3700);
        // Twitch no deja: se anota y no se insiste.
        var refused = new SoundBoardRedemption { Points = "refund" }; SoundPointsRules.Settle(refused, false, "not_ours", t0);
        Assert.Equal(("failed", "not_ours"), (refused.Points, refused.PointsError));
        var retry = new SoundBoardRedemption { Points = "refund" }; SoundPointsRules.Settle(retry, false, null, t0);
        Assert.Equal(("refund", t0.AddSeconds(30)), (retry.Points, retry.DueAt));
        button.CooldownS = 60; await db.SaveChangesAsync();
        db.SoundBoardPlays.RemoveRange(db.SoundBoardPlays.Where(p => p.ChannelOwnerId == me.Id && p.CreatedAt > DateTime.UtcNow)); // usos «del futuro» de esta parte
        db.SoundBoardPlays.Add(new SoundBoardPlay { ChannelOwnerId = me.Id, ButtonId = button.Id, ButtonName = "Bocina", Platform = "twitch", Via = "reward", Status = "played", CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();
        Assert.Equal(5, calls.Count);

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

        // 6c) «Probar en OBS»: llega al overlay aunque el botón esté apagado, y no deja registro ni cuenta como uso
        button.Enabled = false; await db.SaveChangesAsync();
        var plays = await db.SoundBoardPlays.CountAsync(p => p.ChannelOwnerId == me.Id);
        Assert.Null(await svc.PlayBoardButtonAsync(cmd with { Via = BoardButtonPlay.Test, ViewerId = null, ApplyButtonLimits = false }));
        Assert.Equal((7, plays), (calls.Count, await db.SoundBoardPlays.CountAsync(p => p.ChannelOwnerId == me.Id)));
        button.Enabled = true; await db.SaveChangesAsync();

        // 6d) «Personalizar este botón»: su texto (con variables) y su entrada llegan al overlay; apagado, los generales
        var general = Last().GetProperty("textLines").GetString();
        var before = button.Settings;
        button.Settings = "{\"custom\":true,\"animation\":\"animation\",\"animationType\":\"zoom\",\"animationSpeed\":\"slow\",\"animationText\":\"{usuario} · {sonido} · {plataforma}\"}";
        await db.SaveChangesAsync();
        var probe = cmd with { Via = BoardButtonPlay.Test, ApplyButtonLimits = false };
        Assert.Null(await svc.PlayBoardButtonAsync(probe));
        Assert.Contains("v9_login \\u00B7 Bocina \\u00B7 Twitch", Last().GetProperty("textLines").GetString());
        Assert.Equal(("zoom", "slow"), (Last().GetProperty("animation").GetProperty("type").GetString(), Last().GetProperty("animation").GetProperty("speed").GetString()));
        button.Settings = before; await db.SaveChangesAsync();
        Assert.Null(await svc.PlayBoardButtonAsync(probe));
        Assert.Equal(general, Last().GetProperty("textLines").GetString());

        // 7) Apagar el interruptor vuelve a lo de hoy al instante.
        channel.Enabled = false; await db.SaveChangesAsync();
        await svc.TriggerAsync(R("rw-hoy"));
        Assert.Equal(10, calls.Count);
    }
}
