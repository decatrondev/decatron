using System.Net;
using System.Text;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Discord;
using Decatron.Discord.Models;
using Decatron.Services;
using Decatron.Services.DiscordServer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Decatron.Tests;

/// <summary>Administrar un servidor de Discord: quién entra (se mira en Discord en el momento) y qué se lee de la API.</summary>
public class DiscordServerAccessTests
{
    private const string G = "900";
    private static readonly GuildSummary Guild = new(G, "Prueba", null, "1", false, 3);
    private static readonly List<GuildRole> Roles = new()
    {
        new(G, "@everyone", 0, 0, 1024, false, false, false),
        new("50", "Admin", 0, 5, 8, false, true, false),
        new("40", "Moderación", 0, 4, 1UL << 1, false, true, false),
    };
    private static GuildMember Member(string id, params string[] roles) => new(id, "n" + id, null, null, "", roles.ToList(), null, false, null);

    [Theory]
    [InlineData("1", new string[0], true, true)]
    [InlineData("2", new[] { "50" }, false, true)]
    [InlineData("3", new[] { "40" }, false, false)] // puede expulsar, pero no es administrador
    [InlineData("4", new string[0], false, false)]
    public void AdminComesFromRolesOrOwnership(string id, string[] roles, bool owner, bool admin)
    {
        var p = GuildPerson.From(Guild, Roles, Member(id, roles));
        Assert.Equal((owner, admin), (p.IsOwner, p.IsAdmin));
        if (id == "2") Assert.Equal(5, p.TopPosition);
    }

    [Fact]
    public void ChannelsFollowDiscordOrder()
    {
        GuildChannel C(string id, int type, string? parent, int pos) => new(id, id, type, parent, pos, null, false);
        var tree = GuildChannelTree.Build(new() { C("voz", 2, "b", 0), C("texto", 0, "b", 3), C("b", 4, null, 1), C("a", 4, null, 0), C("suelto", 0, null, 9), C("huerfano", 0, "oculta", 1) });
        Assert.Equal(new string?[] { null, "a", "b" }, tree.Select(g => g.Id));
        Assert.Equal(new[] { "huerfano", "suelto" }, tree[0].Channels.Select(c => c.Id));
        Assert.Equal(new[] { "texto", "voz" }, tree[2].Channels.Select(c => c.Id));
    }

    [Fact]
    public async Task ReaderPagesMembersSharesReadsAndForgetsFailures()
    {
        static string Page(int from, int n) => "[" + string.Join(",", Enumerable.Range(from, n).Select(i => $$$"""{"user":{"id":"{{{i}}}","username":"u{{{i}}}"},"roles":[],"joined_at":"2026-01-02T03:04:05+00:00"}""")) + "]";
        var api = new FakeApi(url => url.Contains("after=0") ? (200, Page(1, 1000)) : url.Contains("after=1000") ? (200, Page(1001, 5)) : (404, """{"code":10007,"message":"Unknown Member"}"""));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var reader = new DiscordGuildReader(api, Options.Create(new DiscordSettings { BotToken = "t" }), cache, NullLogger<DiscordGuildReader>.Instance);

        var lists = await Task.WhenAll(reader.GetMembersAsync(G), reader.GetMembersAsync(G));
        Assert.Equal((1005, false), (lists[0].Items.Count, lists[0].Partial));
        Assert.Equal(2, api.Urls.Count); // las dos lecturas compartieron las dos páginas
        Assert.Equal(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), lists[0].Items[0].JoinedAt);
        Assert.Null(await reader.GetMemberAsync(G, "77"));

        var status = 500;
        var flaky = new FakeApi(_ => (status, status == 200 ? """{"id":"900","name":"P","owner_id":"1","features":["COMMUNITY"],"approximate_member_count":7}""" : "{}"));
        reader = new DiscordGuildReader(flaky, Options.Create(new DiscordSettings { BotToken = "t" }), cache, NullLogger<DiscordGuildReader>.Instance);
        await Assert.ThrowsAsync<DiscordApiException>(() => reader.GetGuildAsync(G));
        status = 200;
        Assert.Equal((true, 7), ((await reader.GetGuildAsync(G)).Community, (await reader.GetGuildAsync(G)).MemberCount));
        Assert.Equal(2, flaky.Urls.Count);
        await reader.GetGuildAsync(G, fresh: true);
        Assert.Equal(3, flaky.Urls.Count);
    }

    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");

    [Fact(DisplayName = "Servidor de Discord en la base: dueño siempre, control total solo si además es administrador, y canal principal")]
    public async Task AccessInDatabase()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        async Task<User> NewUser(string login, string? discord, long? account = null)
        {
            var u = new User
            {
                Login = login, TwitchId = null!, DisplayName = login, Email = "", ProfileImageUrl = "", OfflineImageUrl = "", BroadcasterType = "", Description = "",
                AccessToken = "", RefreshToken = "", UniqueId = login, AuthProvider = "discord", IsActive = true, DiscordId = discord, AccountId = account
            };
            db.Users.Add(u);
            await db.SaveChangesAsync();
            return u;
        }
        var streamer = await NewUser("prueba_srv_1", null);
        var account = new Account();
        db.Add(account);
        await db.SaveChangesAsync();
        streamer.AccountId = account.Id;
        await NewUser("prueba_srv_1b", "9000000000000002", account.Id); // su Discord está en otra fila de la misma cuenta
        var owner = await NewUser("prueba_srv_2", "9000000000000001");
        var stranger = await NewUser("prueba_srv_3", "9000000000000003");
        var noDiscord = await NewUser("prueba_srv_4", null);
        db.DiscordGuildConfigs.AddRange(
            new DiscordGuildConfig { GuildId = G, GuildName = "Prueba", ChannelName = streamer.Login, IsActive = true, IsDefault = true },
            new DiscordGuildConfig { GuildId = G, GuildName = "Prueba", ChannelName = stranger.Login, IsActive = true });
        await db.SaveChangesAsync();

        var discord = new FakeReader { Guild = Guild with { OwnerId = "9000000000000001" } };
        discord.Members["9000000000000002"] = Member("9000000000000002", "50");
        var control = new Control((u, ch) => u == ch || (u == noDiscord.Id && ch == streamer.Id)); // cada quien en su canal; noDiscord administra el del streamer
        var access = new DiscordServerAccess(db, control, discord, discord, NullLogger<DiscordServerAccess>.Instance);
        async Task<string?> Error(User u, User channel) => (await access.CheckAsync(u.Id, channel.Id, G, false)).Error;

        var ok = await access.CheckAsync(streamer.Id, streamer.Id, G, true);
        Assert.Equal((null, true, false), (ok.Error, ok.CanEdit, ok.Person!.IsOwner));
        Assert.True(discord.AskedFresh); // un cambio no se fía de lo guardado

        var own = await access.CheckAsync(owner.Id, owner.Id, G, false); // sin canal vinculado: entra por ser el dueño
        Assert.Equal((null, true, true), (own.Error, own.CanEdit, own.Person!.IsOwner));
        Assert.Equal("no_discord", await Error(noDiscord, streamer));
        Assert.Equal("no_control", await Error(stranger, streamer));
        Assert.Equal("not_linked", await Error(noDiscord, noDiscord)); // no se confirma que el servidor exista
        Assert.Equal("not_member", await Error(stranger, stranger));

        discord.Members["9000000000000003"] = Member("9000000000000003", "40");
        Assert.Equal("not_admin", await Error(stranger, stranger)); // control total sin ser administrador
        discord.Members["9000000000000003"] = Member("9000000000000003", "50");
        var second = await access.CheckAsync(stranger.Id, stranger.Id, G, false);
        Assert.Equal((null, false), (second.Error, second.CanEdit)); // canal secundario: mira, no cambia

        discord.Members["9000000000000002"] = Member("9000000000000002"); // le quitan el rol en Discord
        Assert.Equal("not_admin", await Error(streamer, streamer));

        Assert.Single((await access.ListAsync(owner.Id, owner.Id)).Servers);
        Assert.Equal("not_admin", Assert.Single((await access.ListAsync(streamer.Id, streamer.Id)).Servers).Access.Error);
        Assert.Empty((await access.ListAsync(noDiscord.Id, noDiscord.Id)).Servers);

        Assert.False(await DiscordGuildAccess.SetPrimaryAsync(db, G, "no_vinculado"));
        Assert.True(await DiscordGuildAccess.SetPrimaryAsync(db, G, stranger.Login));
        await db.SaveChangesAsync();
        Assert.Equal(stranger.Login, await db.DiscordGuildConfigs.Where(g => g.GuildId == G && g.IsDefault).Select(g => g.ChannelName).SingleAsync());

        discord.Fail = new DiscordApiException(404, 10004, "Unknown Guild");
        Assert.Equal("bot_missing", await Error(streamer, streamer));
        Assert.Equal("not_linked", await Error(owner, owner));
        discord.Fail = new HttpRequestException("caído");
        Assert.Equal("discord_error", await Error(streamer, streamer));

        using (TenantAmbient.Push(2)) Assert.Equal("tenant_unsupported", await Error(streamer, streamer));
        await tx.RollbackAsync();
    }

    sealed class FakeReader : IDiscordGuildReader, IGuildOwnerLookup
    {
        public GuildSummary Guild = null!;
        public readonly Dictionary<string, GuildMember> Members = new();
        public Exception? Fail;
        public bool AskedFresh;
        public string? OwnerOf(string guildId) => guildId == Guild.Id ? Guild.OwnerId : null;
        public Task<GuildSummary> GetGuildAsync(string g, bool fresh) { AskedFresh |= fresh; return Fail != null ? Task.FromException<GuildSummary>(Fail) : Task.FromResult(Guild); }
        public Task<List<GuildRole>> GetRolesAsync(string g, bool fresh) => Task.FromResult(Roles);
        public Task<GuildMember?> GetMemberAsync(string g, string u, bool fresh) => Task.FromResult(Members.GetValueOrDefault(u));
        public Task<List<GuildChannel>> GetChannelsAsync(string g, bool fresh) => throw new NotSupportedException();
        public Task<GuildMember> GetBotAsync(string g, bool fresh) => throw new NotSupportedException();
        public Task<Dictionary<string, int>> GetRoleCountsAsync(string g, bool fresh) => throw new NotSupportedException();
        public Task<GuildMemberList> GetMembersAsync(string g, bool fresh) => throw new NotSupportedException();
        public Task<List<GuildMember>> SearchMembersAsync(string g, string q) => throw new NotSupportedException();
    }

    sealed class FakeApi : HttpMessageHandler, IHttpClientFactory
    {
        private readonly Func<string, (int, string)> _reply;
        public readonly List<string> Urls = new();
        public FakeApi(Func<string, (int, string)> reply) => _reply = reply;
        public HttpClient CreateClient(string name) => new(this, false);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken t)
        {
            await Task.Yield();
            lock (Urls) Urls.Add(r.RequestUri!.ToString());
            var (status, body) = _reply(r.RequestUri!.ToString());
            return new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    sealed class Control : IPermissionService
    {
        private readonly Func<long, long, bool> _rule;
        public Control(Func<long, long, bool> rule) => _rule = rule;
        public Task<bool> HasPermissionLevelAsync(long userId, long channelOwnerId, string requiredLevel) => Task.FromResult(_rule(userId, channelOwnerId));
        public Task<bool> CanAccessAsync(long userId, long channelOwnerId, string section) => throw new NotSupportedException();
        public Task<string?> GetUserAccessLevelAsync(long userId, long channelOwnerId) => throw new NotSupportedException();
        public Task<bool> IsChannelOwnerAsync(long userId, long channelOwnerId) => throw new NotSupportedException();
        public Task<List<UserPermissionInfo>> GetChannelUsersAsync(long channelOwnerId) => throw new NotSupportedException();
        public Task<UserChannelPermissions> AddUserPermissionAsync(UserChannelPermissions permission) => throw new NotSupportedException();
        public Task<bool> RemoveUserPermissionAsync(long permissionId) => throw new NotSupportedException();
        public Task<bool> UpdateUserPermissionAsync(long permissionId, string newAccessLevel) => throw new NotSupportedException();
        public Task<List<UserAccountDto>> GetUserAvailableAccountsAsync(long userId) => throw new NotSupportedException();
        public Task<Dictionary<string, bool>> GetUserSectionsAccessAsync(long userId, long channelOwnerId) => throw new NotSupportedException();
    }
}
