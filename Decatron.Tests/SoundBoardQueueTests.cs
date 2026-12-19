using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Hubs;
using Decatron.Services.Accounts;
using Decatron.Services.SoundLibrary;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Decatron.Tests;

/// <summary>
/// Biblioteca de sonidos F4.3: moderación de la cola (saltar, pausar, seguir, vaciar) desde el chat y el panel. La cola vive en el
/// overlay; el servidor guarda la pausa, manda la orden y la registra.
/// </summary>
public class SoundBoardQueueTests
{
    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
    private static readonly DateTime T0 = new(2026, 12, 18, 23, 0, 0, DateTimeKind.Utc);

    private static CommandContext Ctx(bool owner = false, bool lead = false, bool mod = false, bool vip = false)
    {
        var c = new CommandContext("u", "canal", "!sonido saltar", "1") { IsBroadcaster = owner, IsLeadModerator = lead, IsVip = vip };
        if (mod) c.IsModerator = true;
        return c;
    }

    [Fact(DisplayName = "Biblioteca F4.3: palabras del chat, quién modera, ajustes, afectados y respuestas (reglas puras)")]
    public void Rules()
    {
        Assert.Equal("skip", SoundBoardQueueRules.ParseAction("saltar"));
        Assert.Equal("skip", SoundBoardQueueRules.ParseAction("SKIP"));
        Assert.Equal("pause", SoundBoardQueueRules.ParseAction("pausar"));
        Assert.Equal("pause", SoundBoardQueueRules.ParseAction("pausa"));
        Assert.Equal("resume", SoundBoardQueueRules.ParseAction("seguir"));
        Assert.Equal("resume", SoundBoardQueueRules.ParseAction(" resume "));
        Assert.Equal("clear", SoundBoardQueueRules.ParseAction("vaciar"));
        Assert.Equal("clear", SoundBoardQueueRules.ParseAction("clear"));
        Assert.Null(SoundBoardQueueRules.ParseAction("pedo"));
        Assert.Null(SoundBoardQueueRules.ParseAction("saltar ya"));
        Assert.Null(SoundBoardQueueRules.ParseAction(null));

        // Base: moderadores, Lead Moderators y el canal; nunca VIP ni espectadores.
        Assert.True(SoundBoardQueueRules.CanModerate(Ctx(mod: true), "mods"));
        Assert.True(SoundBoardQueueRules.CanModerate(Ctx(lead: true), "mods"));
        Assert.True(SoundBoardQueueRules.CanModerate(Ctx(owner: true), "mods"));
        Assert.False(SoundBoardQueueRules.CanModerate(Ctx(vip: true), "mods"));
        Assert.False(SoundBoardQueueRules.CanModerate(Ctx(), "mods"));
        Assert.False(SoundBoardQueueRules.CanModerate(Ctx(mod: true), "lead"));
        Assert.True(SoundBoardQueueRules.CanModerate(Ctx(lead: true), "lead"));
        Assert.True(SoundBoardQueueRules.CanModerate(Ctx(owner: true), "lead"));
        Assert.False(SoundBoardQueueRules.CanModerate(Ctx(lead: true), "owner"));
        Assert.True(SoundBoardQueueRules.CanModerate(Ctx(owner: true), "owner"));

        Assert.Equal("mods", BoardQueueSettings.Parse(null).Moderators);
        Assert.Equal("mods", BoardQueueSettings.Parse("{\"showAdult\":true}").Moderators);
        Assert.Equal("lead", BoardQueueSettings.Parse("{\"queue\":{\"moderators\":\"lead\"}}").Moderators);
        Assert.Equal("mods", BoardQueueSettings.Parse("{\"queue\":{\"moderators\":\"vip\"}}").Moderators);
        Assert.Equal("mods", BoardQueueSettings.Parse("no es json").Moderators);

        var q = new List<SoundQueueState>
        {
            new("v2:x", "twitch", true, "Pedo · ana", 3, false, 0, T0),
            new("v2:x", "kick", false, null, 5, false, 2, T0),
        };
        Assert.Equal(1, SoundBoardQueueRules.Affected("skip", q));
        Assert.Equal(5, SoundBoardQueueRules.Affected("clear", q));
        Assert.Equal(0, SoundBoardQueueRules.Affected("pause", q));
        Assert.Equal(0, SoundBoardQueueRules.Affected("skip", new List<SoundQueueState>()));
        Assert.Equal(0, SoundBoardQueueRules.Affected("clear", new List<SoundQueueState>()));

        var account = new AccountChannels(new AccountChannel(1, "Anthony", "twitch", "11", null, null),
            new[] { new AccountChannel(1, "Anthony", "twitch", "11", null, null), new AccountChannel(2, "k_anthony", "kick", null, "999", "anthony") });
        Assert.Equal(new[] { "v2:Anthony", "anthony", "k_anthony", "999" }, SoundBoardQueueRules.OverlayChannels(account));

        Assert.Equal("🔊 Sonido saltado.", SoundBoardChat.QueueReply("skip", 1, false));
        Assert.Equal("🔊 No está sonando nada.", SoundBoardChat.QueueReply("skip", 0, false));
        Assert.Equal("🔊 Cola de sonidos vaciada (4).", SoundBoardChat.QueueReply("clear", 4, false));
        Assert.Equal("🔊 Sound queue paused.", SoundBoardChat.QueueReply("pause", 0, true));
    }

    private sealed class NullProxy : IClientProxy
    {
        public int Sent;
        public Task SendCoreAsync(string method, object?[] args, CancellationToken ct = default) { Sent++; return Task.CompletedTask; }
    }
    private sealed class NullClients : IHubClients
    {
        public readonly NullProxy P = new();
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
    private sealed class NullHub : IHubContext<OverlayHub>
    {
        public readonly NullClients C = new();
        public IHubClients Clients => C;
        public IGroupManager Groups { get; } = new NoGroups();
    }

    [Fact(DisplayName = "Biblioteca F4.3: la orden solo vale con el tablero a cargo, la pausa se guarda y cada orden queda registrada")]
    public async Task Flow()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        var name = "sbq" + Guid.NewGuid().ToString("N")[..12];
        var me = new User { Login = name, DisplayName = name, TwitchId = name, Email = "private@example.org", ProfileImageUrl = "",
            OfflineImageUrl = "", BroadcasterType = "", ViewCount = 0, Description = "", AccessToken = "", RefreshToken = "", TokenExpiration = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow, UniqueId = Guid.NewGuid().ToString("N") };
        db.Users.Add(me); await db.SaveChangesAsync();
        var board = new SoundBoard { ChannelOwnerId = me.Id, Name = "Principal", CreatedAt = T0, UpdatedAt = T0 };
        db.SoundBoards.Add(board); await db.SaveChangesAsync();
        var channel = new SoundBoardChannel { ChannelOwnerId = me.Id, Enabled = false, ActiveBoardId = board.Id, CreatedAt = T0, UpdatedAt = T0 };
        db.SoundBoardChannels.Add(channel); await db.SaveChangesAsync();

        var accounts = new AccountChannelResolver(new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), NullLogger<AccountChannelResolver>.Instance);
        var svc = new SoundBoardQueueService(db, new NullHub(), accounts);

        // Interruptor apagado o tablero sin armar: no hace nada ni registra.
        Assert.Null(await svc.ApplyAsync(me.Id, "pause", "panel", null, "1", name));
        channel.Enabled = true; await db.SaveChangesAsync();
        Assert.Null(await svc.ApplyAsync(me.Id, "pause", "panel", null, "1", name));
        Assert.False(await db.SoundBoardQueueEvents.AnyAsync(e => e.ChannelOwnerId == me.Id));

        channel.MigratedAt = T0; await db.SaveChangesAsync();
        Assert.Equal(0, await svc.ApplyAsync(me.Id, "pause", "chat", "twitch", "42", "mod_ana"));
        Assert.True((await db.SoundBoardChannels.AsNoTracking().FirstAsync(x => x.Id == channel.Id)).QueuePaused);
        Assert.Equal(0, await svc.ApplyAsync(me.Id, "skip", "panel", null, "1", name)); // nada sonando (sin overlay)
        Assert.True((await db.SoundBoardChannels.AsNoTracking().FirstAsync(x => x.Id == channel.Id)).QueuePaused); // saltar no reanuda
        Assert.Equal(0, await svc.ApplyAsync(me.Id, "resume", "panel", null, "1", name));
        Assert.False((await db.SoundBoardChannels.AsNoTracking().FirstAsync(x => x.Id == channel.Id)).QueuePaused);
        await svc.ApplyAsync(me.Id, "clear", "chat", "kick", "43", "lead_beto");

        var events = await db.SoundBoardQueueEvents.AsNoTracking().Where(e => e.ChannelOwnerId == me.Id).OrderBy(e => e.Id).ToListAsync();
        Assert.Equal(new[] { "pause", "skip", "resume", "clear" }, events.Select(e => e.Action));
        Assert.Equal(("chat", "twitch", "mod_ana"), (events[0].Via, events[0].Platform, events[0].ActorLogin));
        Assert.Equal(("chat", "kick", "lead_beto"), (events[3].Via, events[3].Platform, events[3].ActorLogin));
        await Assert.ThrowsAsync<ArgumentException>(() => svc.ApplyAsync(me.Id, "borrar", "panel", null, null, null));

        await tx.RollbackAsync();
    }
}
