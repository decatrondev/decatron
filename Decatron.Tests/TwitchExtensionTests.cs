using System.IdentityModel.Tokens.Jwt;
using System.Reflection;
using System.Security.Claims;
using System.Security.Cryptography;
using Decatron.Controllers;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.Accounts;
using Decatron.Services.SoundLibrary;
using Decatron.Services.TwitchExtension;
using Decatron.Services.ViewerRoles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Decatron.Tests;

/// <summary>Biblioteca de sonidos F7.1: backend de la extensión oficial de Twitch.</summary>
public class TwitchExtensionTests
{
    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
    private static readonly byte[] Key = RandomNumberGenerator.GetBytes(32), OldKey = RandomNumberGenerator.GetBytes(32);

    private static IConfiguration Config(params (string, string?)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>("TwitchExtension:" + v.Item1, v.Item2))).Build();

    private static string Token(byte[] key, string alg = SecurityAlgorithms.HmacSha256, int minutes = 10, bool exp = true, params (string, string)[] claims)
    {
        var payload = new JwtPayload(claims.Select(c => new Claim(c.Item1, c.Item2)));
        if (exp) payload["exp"] = DateTimeOffset.UtcNow.AddMinutes(minutes).ToUnixTimeSeconds();
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(new JwtHeader(new SigningCredentials(new SymmetricSecurityKey(key), alg)), payload));
    }

    [Fact(DisplayName = "Extensión F7.1: solo vale un token firmado por Twitch, vigente y de un espectador")]
    public void Tokens()
    {
        var auth = new TwitchExtensionAuth(Config(("Secret", Convert.ToBase64String(Key)), ("PreviousSecret", Convert.ToBase64String(OldKey))));
        (string, string)[] ok = { ("channel_id", "123"), ("opaque_user_id", "U1"), ("role", "viewer"), ("user_id", "456") };
        Assert.Equal(new ExtensionViewer("123", "U1", "456", "viewer"), auth.Validate(Token(Key, claims: ok)));
        Assert.NotNull(auth.Validate(Token(OldKey, claims: ok))); // recién rotado
        Assert.Null(auth.Validate(Token(Key, claims: ok[..3]))!.UserId); // sin compartir identidad
        Assert.Null(auth.Validate(Token(RandomNumberGenerator.GetBytes(32), claims: ok)));
        Assert.Null(auth.Validate(Token(Key, minutes: -5, claims: ok)));
        Assert.Null(auth.Validate(Token(Key, exp: false, claims: ok)));
        Assert.Null(auth.Validate(Token(RandomNumberGenerator.GetBytes(64), SecurityAlgorithms.HmacSha512, claims: ok)));
        Assert.Null(auth.Validate(Token(Key, claims: new[] { ("channel_id", "123"), ("role", "external"), ("user_id", "456") })));
        Assert.Null(auth.Validate(Token(Key, claims: new[] { ("channel_id", "abc"), ("role", "viewer") })));
        var parts = Token(Key, claims: ok).Split('.');
        Assert.Null(auth.Validate("eyJhbGciOiJub25lIiwidHlwIjoiSldUIn0." + parts[1] + ".")); // alg none
        foreach (var bad in new[] { null, "", "x", "a.b.c" }) Assert.Null(auth.Validate(bad));

        Assert.False(new TwitchExtensionAuth(Config()).Configured);
        Assert.False(new TwitchExtensionAuth(Config(("Secret", "no es base64!"))).Configured);
    }

    [Fact(DisplayName = "Extensión F7.1: dominios permitidos y apagada de base")]
    public void OriginsAndSettings()
    {
        var c = Config(("ClientId", "AbC1"));
        Assert.True(TwitchExtensionAuth.OriginAllowed(c, "https://abc1.ext-twitch.tv"));
        foreach (var o in new[] { "https://otro.ext-twitch.tv", "http://abc1.ext-twitch.tv", "https://abc1.ext-twitch.tv.malo.com", "https://localhost:8080" })
            Assert.False(TwitchExtensionAuth.OriginAllowed(c, o));
        Assert.False(TwitchExtensionAuth.OriginAllowed(Config(), "https://.ext-twitch.tv"));
        Assert.True(TwitchExtensionAuth.OriginAllowed(Config(("AllowLocalTest", "true")), "https://localhost:8080"));
        foreach (var j in new[] { null, "{}", "mal", "[]", "{\"extension\":{\"enabled\":\"true\"}}" }) Assert.False(BoardExtensionSettings.Parse(j).Enabled);
        Assert.True(BoardExtensionSettings.Parse("{\"extension\":{\"enabled\":true}}").Enabled);
        Assert.False(new SoundBoardButton().ExtensionFree);
    }

    [Fact(DisplayName = "Extensión F7.1: el rol que no se sabe no se adivina y el del token manda")]
    public void Roles()
    {
        var none = new ViewerRoleFacts(false, false, false, false, 0, false);
        Assert.Null(SoundExtensionRules.RoleBlock("everyone", ViewerRoleFacts.Unknown));
        Assert.Equal("role", SoundExtensionRules.RoleBlock("followers", none));
        Assert.Null(SoundExtensionRules.RoleBlock("followers", none with { SubTier = 1 }));
        Assert.Equal("role_unknown", SoundExtensionRules.RoleBlock("subs", none with { SubTier = null }));
        Assert.Equal("role", SoundExtensionRules.RoleBlock("mods", none with { Vip = true }));
        foreach (var r in SoundBoardRules.Roles)
        {
            Assert.Null(SoundExtensionRules.RoleBlock(r, SoundExtensionRules.WithTokenRole(none, "moderator")));
            Assert.Null(SoundExtensionRules.RoleBlock(r, SoundExtensionRules.WithTokenRole(ViewerRoleFacts.Unknown, "broadcaster")));
        }
    }

    private sealed class FakeLookup : IExtensionViewerLookup
    {
        public bool? Banned; public string? Login = "ana";
        public Task<string?> LoginAsync(string userId) => Task.FromResult(Login);
        public Task<bool?> IsBannedAsync(string broadcasterId, string userId) => Task.FromResult(Banned);
    }

    public class FakeTrigger : DispatchProxy
    {
        public List<BoardButtonPlay> Plays = new(); public string? Reason;
        protected override object? Invoke(MethodInfo? m, object?[]? args)
        {
            Assert.Equal("PlayBoardButtonAsync", m!.Name);
            Plays.Add((BoardButtonPlay)args![0]!);
            return Task.FromResult(Reason);
        }
    }

    [Fact(DisplayName = "Extensión F7.1: tablero y pedidos; gratis solo lo que el streamer marcó, sin +18")]
    public async Task BoardAndPlay()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        var now = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Unspecified);
        var tid = Random.Shared.NextInt64(9_000_000_000, 9_999_999_999).ToString();
        var name = "ext" + Guid.NewGuid().ToString("N")[..10];
        var me = new User
        {
            Login = name, DisplayName = name, TwitchId = tid, Email = "private@example.org", ProfileImageUrl = "", OfflineImageUrl = "", BroadcasterType = "", ViewCount = 0,
            Description = "", AccessToken = "", RefreshToken = "", TokenExpiration = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            UniqueId = Guid.NewGuid().ToString("N"), IsActive = true,
        };
        db.Users.Add(me); await db.SaveChangesAsync();
        SoundLibrarySound S(bool adult) => new() { Origin = "user", OwnerUserId = me.Id, FilePath = "/system-files/sounds/x.mp3", MediaType = "sound", Name = "x", Adult = adult, Visibility = "private", Status = "active", CreatedAt = now, UpdatedAt = now };
        var snd = S(false); var adult = S(true);
        var board = new SoundBoard { ChannelOwnerId = me.Id, Name = "A", CreatedAt = now, UpdatedAt = now }; var other = new SoundBoard { ChannelOwnerId = me.Id, Name = "B", CreatedAt = now, UpdatedAt = now };
        db.SoundLibrarySounds.AddRange(snd, adult); db.SoundBoards.AddRange(board, other); await db.SaveChangesAsync();
        var channel = new SoundBoardChannel { ChannelOwnerId = me.Id, Enabled = true, MigratedAt = now, ActiveBoardId = board.Id, CreatedAt = now, UpdatedAt = now };
        db.SoundBoardChannels.Add(channel);
        db.TipsConfigs.Add(new TipsConfig { UserId = me.Id, ChannelName = name, IsEnabled = true, Currency = "PEN" });
        var order = 0;
        async Task<SoundBoardButton> Btn(string n, bool free, string? cmd = null, string role = "everyone", SoundBoard? b = null, SoundLibrarySound? s = null, decimal? tip = null, bool on = true)
        {
            var x = new SoundBoardButton { ChannelOwnerId = me.Id, BoardId = (b ?? board).Id, Name = n, Enabled = on, Command = cmd, CommandEnabled = cmd != null, ExtensionFree = free, AllowedRole = role, TipMin = tip, SortOrder = order++, CreatedAt = now, UpdatedAt = now };
            db.SoundBoardButtons.Add(x); await db.SaveChangesAsync();
            db.SoundBoardButtonMedia.Add(new SoundBoardButtonMedia { ButtonId = x.Id, SoundId = (s ?? snd).Id, Volume = 100 }); await db.SaveChangesAsync();
            return x;
        }
        var free = await Btn("Gratis", true); var chat = await Btn("Chat", false, "chatx"); var subs = await Btn("Subs", true, role: "subs");
        var adultBtn = await Btn("Adulto", true, s: adult); var tipOnly = await Btn("Propina", false, tip: 3m);
        var off = await Btn("Apagado", true, on: false); var elsewhere = await Btn("Otro perfil", true, b: other);

        await using var provider = new ServiceCollection().AddSingleton(db).BuildServiceProvider();
        var scopes = provider.GetRequiredService<IServiceScopeFactory>();
        var accounts = new AccountChannelResolver(scopes, NullLogger<AccountChannelResolver>.Instance);
        var pages = new SoundPublicPageService(db, accounts, new SoundRewardCosts(scopes, new MemoryCache(new MemoryCacheOptions()), NullLogger<SoundRewardCosts>.Instance),
            DispatchProxy.Create<ITenantResolver, SoundPublicPageTests.NoTenants>(), new ConfigurationBuilder().Build());
        var trigger = DispatchProxy.Create<ISoundAlertTriggerService, FakeTrigger>(); var fake = (FakeTrigger)(object)trigger;
        var lookup = new FakeLookup();
        var svc = new SoundExtensionService(db, accounts, pages, trigger, lookup);
        var viewer = new ExtensionViewer(tid, "U1", "456", "viewer");

        // Apagada de base: ni tablero ni pedidos, aunque la página pública esté encendida
        Assert.Null(await svc.BoardAsync(tid)); Assert.Equal("off", await svc.PlayAsync(viewer, free.Id));
        Assert.Null(await svc.BoardAsync("1")); Assert.True((await pages.GetAsync(name))!.Enabled);

        // Encendida con la página apagada: son interruptores distintos
        channel.Settings = "{\"extension\":{\"enabled\":true},\"page\":{\"enabled\":false}}"; await db.SaveChangesAsync();
        var page = (await svc.BoardAsync(tid))!;
        Assert.Equal(new[] { "Gratis", "Chat", "Subs" }, page.Sounds.Select(s => s.Name)); // sin +18, ni solo propina, ni otro perfil
        Assert.Equal(new[] { "free", "command", "free" }, page.Sounds.Select(s => Assert.Single(s.Ways).Kind));
        Assert.Null(page.TipUrl);

        Assert.Equal("identity_required", await svc.PlayAsync(viewer with { UserId = null }, free.Id));
        foreach (var b in new[] { chat, adultBtn, tipOnly, off, elsewhere }) Assert.Equal("not_available", await svc.PlayAsync(viewer, b.Id));
        lookup.Banned = true; Assert.Equal("banned", await svc.PlayAsync(viewer, free.Id));
        lookup.Banned = null; lookup.Login = null; Assert.Equal("try_again", await svc.PlayAsync(viewer, free.Id));
        lookup.Login = "ana";
        Assert.Equal("role_unknown", await svc.PlayAsync(viewer, subs.Id));
        Assert.Empty(fake.Plays);
        var skipped = await db.SoundBoardPlays.AsNoTracking().SingleAsync(p => p.ButtonId == subs.Id);
        Assert.Equal(("skipped", "role", "extension", "ana"), (skipped.Status, skipped.Reason, skipped.Via, skipped.ViewerLogin));

        Assert.Null(await svc.PlayAsync(viewer, free.Id));
        var play = Assert.Single(fake.Plays);
        Assert.Equal((me.Id, name, me.Id, free.Id, "twitch", "extension", "456", "ana", true),
            (play.ChannelUserId, play.OverlayGroupKey, play.OwnerId, play.ButtonId, play.Platform, play.Via, play.ViewerId, play.ViewerLogin, play.ApplyButtonLimits));
        Assert.Null(await svc.PlayAsync(viewer with { Role = "moderator" }, subs.Id));
        fake.Reason = "cooldown"; Assert.Equal("cooldown", await svc.PlayAsync(viewer, free.Id));

        // La página pública no anuncia lo gratis de la extensión
        channel.Settings = "{\"extension\":{\"enabled\":true}}"; await db.SaveChangesAsync();
        Assert.DoesNotContain((await pages.GetAsync(name))!.Sounds.SelectMany(s => s.Ways), w => w.Kind == "free");
    }
}
