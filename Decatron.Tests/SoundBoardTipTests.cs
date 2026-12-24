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
/// Biblioteca de sonidos F4.4: sonidos en la página de Tips (mínimo por botón en la moneda del Tips, debajo se acepta sin sonido)
/// y botones con costo que no deben pedirse gratis por el comando.
/// </summary>
public class SoundBoardTipTests
{
    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
    private static readonly DateTime T0 = new(2026, 12, 19, 1, 0, 0, DateTimeKind.Utc);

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


    [Fact(DisplayName = "Biblioteca F4.4: mínimo de propina por botón y botones con costo pedibles gratis (reglas puras)")]
    public void Rules()
    {
        Assert.True(SoundBoardTipRules.Qualifies(2m, 2m, "USD", "USD"));
        Assert.True(SoundBoardTipRules.Qualifies(2m, 5m, "usd", "USD"));
        Assert.False(SoundBoardTipRules.Qualifies(2m, 1.99m, "USD", "USD")); // debajo del mínimo: sin sonido
        Assert.False(SoundBoardTipRules.Qualifies(2m, 5m, "EUR", "USD"));    // otra moneda: no se compara
        Assert.False(SoundBoardTipRules.Qualifies(null, 5m, "USD", "USD"));  // botón sin propina
        Assert.False(SoundBoardTipRules.Qualifies(0m, 5m, "USD", "USD"));
        Assert.False(SoundBoardTipRules.Qualifies(2m, 5m, null, "USD"));

        Assert.True(SoundBoardTipRules.FreeByCommand(true, hasReward: true, null, null));
        Assert.True(SoundBoardTipRules.FreeByCommand(true, false, 1m, null));
        Assert.True(SoundBoardTipRules.FreeByCommand(true, false, null, 100));
        Assert.False(SoundBoardTipRules.FreeByCommand(false, true, 1m, 100)); // comando apagado: solo pagando
        Assert.False(SoundBoardTipRules.FreeByCommand(true, false, null, null)); // sin costo: el comando es la forma de pedirlo
    }

    [Fact(DisplayName = "Biblioteca F4.4: la página de Tips lista los botones con mínimo y la propina dispara el elegido solo si llega")]
    public async Task Flow()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        var name = "sbtip" + Guid.NewGuid().ToString("N")[..12];
        var me = new User { Login = name, DisplayName = name, TwitchId = name, Email = "private@example.org", ProfileImageUrl = "",
            OfflineImageUrl = "", BroadcasterType = "", ViewCount = 0, Description = "", AccessToken = "", RefreshToken = "", TokenExpiration = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow, UniqueId = Guid.NewGuid().ToString("N") };
        db.Users.Add(me); await db.SaveChangesAsync();
        var tips = new TipsConfig { UserId = me.Id, ChannelName = name, IsEnabled = true, Currency = "USD" };

        var sound = new SoundLibrarySound { Origin = "decatron", FilePath = "/system-files/sounds/" + name + ".mp3", MediaType = "sound", Name = "Bocina",
            Visibility = "private", Status = "active", CreatedAt = T0, UpdatedAt = T0 };
        db.SoundLibrarySounds.Add(sound);
        var board = new SoundBoard { ChannelOwnerId = me.Id, Name = "Principal", CreatedAt = T0, UpdatedAt = T0 };
        var other = new SoundBoard { ChannelOwnerId = me.Id, Name = "Otro", CreatedAt = T0, UpdatedAt = T0 };
        db.SoundBoards.AddRange(board, other);
        await db.SaveChangesAsync();
        var channel = new SoundBoardChannel { ChannelOwnerId = me.Id, Enabled = false, ActiveBoardId = board.Id, CreatedAt = T0, UpdatedAt = T0 };
        db.SoundBoardChannels.Add(channel);
        SoundBoardButton B(long boardId, string n, decimal? min, bool enabled = true) => new()
        {
            ChannelOwnerId = me.Id, BoardId = boardId, Name = n, Enabled = enabled, TipMin = min, CooldownS = 60, UserCooldownS = 0,
            AllowedRole = "mods", CreatedAt = T0, UpdatedAt = T0,
        };
        var tipBtn = B(board.Id, "Bocina", 2m);
        var noTip = B(board.Id, "Gratis", null);
        var off = B(board.Id, "Apagado", 1m, enabled: false);
        var empty = B(board.Id, "Sin archivo", 1m);
        var otherBtn = B(other.Id, "De otro perfil", 1m);
        db.SoundBoardButtons.AddRange(tipBtn, noTip, off, empty, otherBtn);
        await db.SaveChangesAsync();
        foreach (var b in new[] { tipBtn, noTip, off, otherBtn })
            db.SoundBoardButtonMedia.Add(new SoundBoardButtonMedia { ButtonId = b.Id, SoundId = sound.Id, Volume = 100 });
        await db.SaveChangesAsync();

        var hub = new RecordingHub();
        var accounts = new AccountChannelResolver(new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), NullLogger<AccountChannelResolver>.Instance);
        var trigger = new SoundAlertTriggerService(db, hub, accounts, NullLogger<SoundAlertTriggerService>.Instance, new ServiceCollection().BuildServiceProvider());
        var svc = new SoundBoardTipService(db, accounts, trigger, NullLogger<SoundBoardTipService>.Instance);
        var calls = hub.C.P.Calls;

        // 1) Biblioteca apagada: la página no muestra nada y la propina no suena.
        Assert.Null(await svc.PageSoundsAsync(tips));
        await svc.PlayForTipAsync(tips, tipBtn.Id, 10m, "USD", "Ana", "paypal");
        Assert.False(await db.SoundBoardPlays.AnyAsync(p => p.ChannelOwnerId == me.Id && p.Via == "tip" && p.Provider != "paypal"));
        Assert.Empty(calls);

        // 2) Prendida y armada: solo el botón prendido, con mínimo y archivo, del perfil activo.
        channel.Enabled = true; channel.MigratedAt = T0; await db.SaveChangesAsync();
        var list = await svc.PageSoundsAsync(tips);
        var only = Assert.Single(list!);
        Assert.Equal((tipBtn.Id, "Bocina", 2m, true), (only.Id, only.Name, only.TipMin, only.Available));
        Assert.Equal(sound.FilePath, only.PreviewUrl);

        // 3) Debajo del mínimo u otra moneda: la propina va sin sonido. El rol del botón (mods) no cuenta.
        await svc.PlayForTipAsync(tips, tipBtn.Id, 1.5m, "USD", "Ana");
        await svc.PlayForTipAsync(tips, tipBtn.Id, 10m, "EUR", "Ana");
        await svc.PlayForTipAsync(tips, noTip.Id, 10m, "USD", "Ana"); // botón sin propina
        Assert.Empty(calls);

        // 4) Llega al mínimo: suena una vez y queda el uso con monto y moneda.
        await svc.PlayForTipAsync(tips, tipBtn.Id, 2m, "USD", "Ana");
        Assert.Single(calls);
        var play = await db.SoundBoardPlays.SingleAsync(p => p.ChannelOwnerId == me.Id);
        Assert.Equal(("played", "tip", "web", 2m, "USD", "Ana"), (play.Status, play.Via, play.Platform, play.Amount!.Value, play.Currency, play.ViewerLogin));

        // 5) Base: lo pagado suena siempre (enfriamiento de 60 s ignorado). Con el ajuste de límites: la página lo muestra no disponible y no suena.
        await svc.PlayForTipAsync(tips, tipBtn.Id, 3m, "USD", "Beto");
        Assert.Equal(2, calls.Count);
        channel.Settings = "{\"tipsUseLimits\":true}"; await db.SaveChangesAsync();
        Assert.False(Assert.Single((await svc.PageSoundsAsync(tips))!).Available);
        await svc.PlayForTipAsync(tips, tipBtn.Id, 3m, "USD", "Carla");
        Assert.Equal(2, calls.Count);
        Assert.Equal("cooldown", (await db.SoundBoardPlays.Where(p => p.ChannelOwnerId == me.Id).OrderByDescending(p => p.Id).FirstAsync()).Reason);

        // 6) Botón de otra cuenta o inexistente: nada, sin lanzar.
        await svc.PlayForTipAsync(tips, 999_999_999, 50m, "USD", "Ana");
        await svc.PlayForTipAsync(null, tipBtn.Id, 50m, "USD", "Ana");
        await svc.PlayForTipAsync(tips, null, 50m, "USD", "Ana");
        Assert.Equal(2, calls.Count);
    }
}
