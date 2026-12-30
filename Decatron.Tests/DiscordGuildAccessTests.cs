using System.Net;
using System.Security.Claims;
using System.Text;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Discord;
using Decatron.Discord.Models;
using Decatron.Services;
using Decatron.Core.Interfaces;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Decatron.Tests;

/// <summary>Vinculación de servidores de Discord: el callback llega sin cookies y nadie puede enlazar un servidor que no administra.</summary>
public class DiscordGuildAccessTests
{
    [Theory]
    [InlineData(true, "0", true)]
    [InlineData(false, "8", true)]
    [InlineData(false, "562949953421311", true)]
    [InlineData(false, "32", false)] // Gestionar servidor, sin Administrador
    [InlineData(false, null, false)]
    [InlineData(false, "x", false)]
    public void OnlyOwnerOrAdministratorCanLink(bool owner, string? permissions, bool expected)
        => Assert.Equal(expected, DiscordGuildAccess.IsGuildAdmin(new DiscordGuildDto { owner = owner, permissions = permissions }));

    [Fact]
    public async Task CallbackWithoutSessionReturnsToThePanelAndOnlyTheStarterCanConfirm()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var state = Start(cache, userId: 164);
        var link = Query(await Controller(cache, null, "twitch.decatron.net", Guilds("10", "8")).Callback("code", state, "10"), "link");
        Assert.NotEmpty(link);

        // Otra persona con el enlace no puede completarlo ni lo gasta.
        Assert.Equal("other_user", Code(await Controller(cache, 7, "decatron.net").CompleteLink(new CompleteLinkRequest { Code = link })));
        // Quien lo empezó, sí llega a la comprobación de permisos.
        Assert.Equal("no_control", Code(await Controller(cache, 164, "decatron.net").CompleteLink(new CompleteLinkRequest { Code = link })));
        // Un solo uso.
        Assert.Equal("expired", Code(await Controller(cache, 164, "decatron.net").CompleteLink(new CompleteLinkRequest { Code = link })));
    }

    [Theory]
    [InlineData("10", "32", "not_admin")]
    [InlineData("99", "8", "no_guild")] // guild_id alterado en la URL
    [InlineData(null, "8", "no_guild")]
    public async Task CallbackRejectsServersThePersonDoesNotManage(string? guildId, string permissions, string reason)
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var state = Start(cache, 164);
        Assert.Equal(reason, Query(await Controller(cache, null, "twitch.decatron.net", Guilds("10", permissions)).Callback("code", state, guildId), "reason"));
    }

    [Fact]
    public async Task CallbackHandlesCancelForgedAndReusedState()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var c = Controller(cache, null, "twitch.decatron.net", Guilds("10", "8"));
        Assert.Equal("expired", Query(await c.Callback("code", "forged", "10"), "reason"));
        var state = Start(cache, 164);
        Assert.Equal("cancelled", Query(await c.Callback(null, state, null, "access_denied"), "reason"));
        Assert.Equal("expired", Query(await c.Callback("code", state, "10"), "reason"));
    }

    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");

    [Fact(DisplayName = "Discord en la base: canal principal y secundario, relevo al desvincular y permisos por servidor")]
    public async Task PrimaryChannelAndAccessInDatabase()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        User NewUser(string login, string? twitch) => new()
        {
            Login = login, TwitchId = twitch!, DisplayName = login, Email = "", ProfileImageUrl = "", OfflineImageUrl = "", BroadcasterType = "", Description = "",
            AccessToken = "", RefreshToken = "", UniqueId = login, AuthProvider = "discord", IsActive = true
        };
        var first = NewUser("prueba_dc_1", null); // cuenta sin Twitch: antes daba error 500
        var second = NewUser("prueba_dc_2", "9990002");
        db.Users.AddRange(first, second);
        await db.SaveChangesAsync();

        async Task<DiscordGuildConfig> Link(User u)
        {
            var row = await DiscordGuildAccess.LinkAsync(db, new PendingGuildLink(u.Id, u.Id, "777", "Prueba", null), u.Login, u.TwitchId);
            await db.SaveChangesAsync();
            return row;
        }
        async Task<int> Access(User u, string method, bool primaryOnly, string guild = "777", bool allowed = true)
        {
            var http = new DefaultHttpContext();
            http.Request.Method = method;
            http.Features.Set<ISessionFeature>(new SessionFeature { Session = new EmptySession() });
            http.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, u.Id.ToString()) }, "test"));
            http.RequestServices = new ServiceCollection().AddSingleton<IPermissionService>(new NoPermissions(allowed)).AddSingleton(db).BuildServiceProvider();
            var route = new Microsoft.AspNetCore.Routing.RouteData();
            route.Values["guildId"] = guild;
            var ctx = new AuthorizationFilterContext(new ActionContext(http, route, new ActionDescriptor()), new List<IFilterMetadata>());
            await new RequireLinkedGuildAttribute { PrimaryForChanges = primaryOnly }.OnAuthorizationAsync(ctx);
            return (ctx.Result as ObjectResult)?.StatusCode ?? 200;
        }

        Assert.True((await Link(first)).IsDefault);
        Assert.Equal(404, await Access(second, "GET", false)); // aún sin vincular
        Assert.False((await Link(second)).IsDefault);
        Assert.True((await Link(first)).IsDefault); // volver a vincular no cambia el principal
        Assert.Equal(2, await db.DiscordGuildConfigs.CountAsync(g => g.GuildId == "777"));

        Assert.Equal(200, await Access(first, "PUT", true));
        Assert.Equal(200, await Access(second, "GET", true));
        Assert.Equal(403, await Access(second, "PUT", true));
        Assert.Equal(200, await Access(second, "POST", false)); // sus propias alertas
        Assert.Equal(404, await Access(first, "PUT", true, guild: "778"));
        Assert.Equal(403, await Access(first, "GET", false, allowed: false)); // sin control total en el canal activo

        Assert.True(await DiscordGuildAccess.UnlinkAsync(db, "777", first.Login));
        await db.SaveChangesAsync();
        Assert.Equal(200, await Access(second, "PUT", true)); // hereda el principal
        Assert.False((await Link(first)).IsDefault);
        await tx.RollbackAsync();
    }

    sealed class NoPermissions : IPermissionService
    {
        private readonly bool _allowed;
        public NoPermissions(bool allowed = false) => _allowed = allowed;
        public Task<bool> HasPermissionLevelAsync(long userId, long channelOwnerId, string requiredLevel) => Task.FromResult(_allowed);
        public Task<bool> CanAccessAsync(long userId, long channelOwnerId, string section) => Task.FromResult(_allowed);
        public Task<string?> GetUserAccessLevelAsync(long userId, long channelOwnerId) => throw new NotSupportedException();
        public Task<bool> IsChannelOwnerAsync(long userId, long channelOwnerId) => throw new NotSupportedException();
        public Task<List<UserPermissionInfo>> GetChannelUsersAsync(long channelOwnerId) => throw new NotSupportedException();
        public Task<UserChannelPermissions> AddUserPermissionAsync(UserChannelPermissions permission) => throw new NotSupportedException();
        public Task<bool> RemoveUserPermissionAsync(long permissionId) => throw new NotSupportedException();
        public Task<bool> UpdateUserPermissionAsync(long permissionId, string newAccessLevel) => throw new NotSupportedException();
        public Task<List<UserAccountDto>> GetUserAvailableAccountsAsync(long userId) => throw new NotSupportedException();
        public Task<Dictionary<string, bool>> GetUserSectionsAccessAsync(long userId, long channelOwnerId) => throw new NotSupportedException();
    }

    static string Start(IMemoryCache cache, long userId)
    {
        var ok = Assert.IsType<OkObjectResult>(Controller(cache, userId, "decatron.net").GetAuthUrl());
        var url = new Uri((string)ok.Value!.GetType().GetProperty("url")!.GetValue(ok.Value)!);
        var q = QueryHelpers.ParseQuery(url.Query);
        Assert.Equal("https://twitch.decatron.net/api/discord/callback", q["redirect_uri"].ToString());
        return q["state"].ToString();
    }

    static string Query(IActionResult result, string key)
    {
        var uri = new Uri(Assert.IsType<RedirectResult>(result).Url!);
        Assert.Equal("/discord", uri.AbsolutePath);
        return QueryHelpers.ParseQuery(uri.Query)[key].ToString();
    }

    static string? Code(IActionResult r)
    {
        var v = Assert.IsType<OkObjectResult>(r).Value!;
        return v.GetType().GetProperty("code")?.GetValue(v) as string;
    }

    static string Guilds(string id, string permissions) => $$"""[{"id":"{{id}}","name":"Prueba","icon":null,"owner":false,"permissions":"{{permissions}}"}]""";

    static DiscordOAuthController Controller(IMemoryCache cache, long? userId, string host, string guilds = "[]")
    {
        var http = new DefaultHttpContext();
        http.Request.Host = new HostString(host);
        http.Features.Set<ISessionFeature>(new SessionFeature { Session = new EmptySession() });
        if (userId != null) http.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, userId.ToString()!) }, "test"));
        return new DiscordOAuthController(Options.Create(new DiscordSettings { AppId = "1", ClientSecret = "s", RedirectUri = "https://twitch.decatron.net/api/discord/callback" }),
            null!, NullLogger<DiscordOAuthController>.Instance, new FakeDiscord(guilds), cache, new NoPermissions())
        { ControllerContext = new ControllerContext { HttpContext = http } };
    }

    sealed class SessionFeature : ISessionFeature { public ISession Session { get; set; } = null!; }

    sealed class EmptySession : ISession
    {
        public bool IsAvailable => true;
        public string Id => "x";
        public IEnumerable<string> Keys => Array.Empty<string>();
        public void Clear() { }
        public Task CommitAsync(CancellationToken t = default) => Task.CompletedTask;
        public Task LoadAsync(CancellationToken t = default) => Task.CompletedTask;
        public void Remove(string key) { }
        public void Set(string key, byte[] value) { }
        public bool TryGetValue(string key, out byte[] value) { value = Array.Empty<byte>(); return false; }
    }

    sealed class FakeDiscord : HttpMessageHandler, IHttpClientFactory
    {
        private readonly string _guilds;
        public FakeDiscord(string guilds) => _guilds = guilds;
        public HttpClient CreateClient(string name) => new(this, false);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken t)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(r.RequestUri!.AbsolutePath.EndsWith("/token") ? """{"access_token":"t"}""" : _guilds, Encoding.UTF8, "application/json")
            });
    }
}
