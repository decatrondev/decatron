using System.Net;
using System.Reflection;
using System.Text.Json;
using Decatron.Core.Helpers;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Services;
using Decatron.Services.ChatOverlay;
using Decatron.Services.Tenancy;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Decatron.Tests;

/// <summary>Permisos de Twitch rechazados (no se reintentan) y borrados del chat por EventSub.</summary>
public class TwitchPermissionTests
{
    /// <summary>Interfaz falsa: solo responde lo que la prueba define.</summary>
    public class Fake : DispatchProxy
    {
        public Dictionary<string, Func<object?[], object?>> On = new();
        protected override object? Invoke(MethodInfo? m, object?[]? a) => On.TryGetValue(m!.Name, out var f) ? f(a!) : throw new NotImplementedException(m.Name);
        public static T Of<T>(params (string Name, Func<object?[], object?> Do)[] on) where T : class
        {
            var p = Create<T, Fake>();
            foreach (var (n, d) in on) ((Fake)(object)p).On[n] = d;
            return p;
        }
    }

    private sealed class Http(Func<HttpRequestMessage, string, (int, string)> reply) : HttpMessageHandler, IHttpClientFactory
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var (s, b) = reply(r, r.Content == null ? "" : await r.Content.ReadAsStringAsync(ct));
            return new HttpResponseMessage((HttpStatusCode)s) { Content = new StringContent(b) };
        }
        public HttpClient CreateClient(string name) => new(this, false);
    }

    [Theory(DisplayName = "Permiso: solo «invalid refresh token» es un rechazo definitivo")]
    [InlineData(400, "{\"status\":400,\"message\":\"Invalid refresh token\"}", true)]
    [InlineData(401, "Invalid refresh token", true)]
    [InlineData(400, "{\"message\":\"invalid client\"}", false)]
    [InlineData(500, "Invalid refresh token", false)]
    [InlineData(503, "", false)]
    [InlineData(400, null, false)]
    public void Rejection(int status, string? body, bool expected) => Assert.Equal(expected, RejectedRefreshTokens.IsRejection(status, body));

    private static UserTokenRefreshService Refresher(Func<string, Task<TokenResponse>> twitch) => new(
        Fake.Of<IUserRepository>(("UpdateAsync", a => Task.FromResult((User)a[0]!)), ("GetUsersWithTokensExpiringWithinAsync", _ => Task.FromResult(new List<User>()))),
        Fake.Of<IAuthService>(("RefreshTokenAsync", a => twitch((string)a[0]!))),
        NullLogger<UserTokenRefreshService>.Instance,
        new TenantShadow(Fake.Of<ITenantResolver>(), new ConfigurationBuilder().Build(), NullLogger<TenantShadow>.Instance));

    [Fact(DisplayName = "Permiso rechazado: se pregunta una vez y se vuelve a probar cuando la persona entra de nuevo")]
    public async Task RejectedOnceUntilNewLogin()
    {
        var calls = 0;
        var s = Refresher(t => { calls++; return t == "viejo" ? Task.FromException<TokenResponse>(new TwitchRefreshRejectedException()) : Task.FromResult(new TokenResponse { AccessToken = "a", RefreshToken = "r2", ExpiresIn = 100 }); });
        var u = new User { Id = 990001, Login = "ana", RefreshToken = "viejo" };
        for (var i = 0; i < 3; i++) await Assert.ThrowsAsync<TwitchRefreshRejectedException>(() => s.RefreshUserTokenAsync(u));
        Assert.Equal(1, calls);
        Assert.True(RejectedRefreshTokens.Contains(RejectedRefreshTokens.UserKey(u.Id), "viejo"));
        Assert.False(RejectedRefreshTokens.Contains(RejectedRefreshTokens.UserKey(990002), "viejo"));
        u.RefreshToken = "nuevo";
        Assert.False(RejectedRefreshTokens.Contains(RejectedRefreshTokens.UserKey(u.Id), "nuevo"));
        await s.RefreshUserTokenAsync(u);
        Assert.Equal((2, "r2"), (calls, u.RefreshToken));
    }

    [Fact(DisplayName = "Permiso: una caída de Twitch sí se reintenta")]
    public async Task OutageIsRetried()
    {
        var calls = 0;
        var s = Refresher(_ => { calls++; return Task.FromException<TokenResponse>(new Exception("503")); });
        var u = new User { Id = 990003, Login = "beto", RefreshToken = "t" };
        for (var i = 0; i < 2; i++) await Assert.ThrowsAsync<Exception>(() => s.RefreshUserTokenAsync(u));
        Assert.Equal(2, calls);
    }

    [Fact(DisplayName = "Overlay de chat: cada borrado de Twitch llega como lo espera el overlay")]
    public void Removals()
    {
        static string? Read(string type, string json) => ChatOverlayService.ReadRemoval(type, JObject.Parse(json)) is { } r ? $"{r.Channel} {r.Method} {JsonSerializer.Serialize(r.Payload)}" : null;
        const string all = "{\"broadcaster_user_login\":\"Canal\",\"target_user_login\":\"Troll\",\"message_id\":\"m-1\"}";
        Assert.Equal("canal ChatMessageDeleted {\"id\":\"m-1\"}", Read("channel.chat.message_delete", all));
        Assert.Equal("canal ChatUserCleared {\"login\":\"troll\",\"channel\":\"canal\"}", Read("channel.chat.clear_user_messages", all));
        Assert.Equal("canal ChatCleared {\"channel\":\"canal\"}", Read("channel.chat.clear", all));
        Assert.Null(Read("channel.chat.message_delete", "{\"broadcaster_user_login\":\"canal\"}"));
        Assert.Null(Read("channel.chat.clear_user_messages", "{\"broadcaster_user_login\":\"canal\"}"));
        Assert.Null(Read("channel.chat.clear", "{}"));
        Assert.All(EventSubService.ChatRemovalEventTypes, t => Assert.True(ChatOverlayService.IsRemoval(t)));
        Assert.False(ChatOverlayService.IsRemoval("channel.chat.message"));
    }

    [Fact(DisplayName = "EventSub: crea solo los borrados que faltan, con el canal y el bot en la condición")]
    public async Task CreatesOnlyMissing()
    {
        var created = new List<string>();
        string Sub(string type, string bot, string status = "enabled") => $"{{\"type\":\"{type}\",\"status\":\"{status}\",\"condition\":{{\"broadcaster_user_id\":\"77\",\"user_id\":\"{bot}\"}}}}";
        var http = new Http((r, body) =>
        {
            if (r.RequestUri!.Host == "id.twitch.tv") return (200, "{\"access_token\":\"app\",\"expires_in\":9999}");
            if (r.Method == HttpMethod.Post) { created.Add(body); return (202, "{}"); }
            // Uno vigente, uno de otro bot y uno caído: los dos últimos no cuentan
            return (200, $"{{\"data\":[{Sub("channel.chat.clear", "9")},{Sub("channel.chat.message_delete", "8")},{Sub("channel.chat.clear_user_messages", "9", "authorization_revoked")}],\"pagination\":{{}}}}");
        });
        var creds = Fake.Of<ICredentialProvider>(("GetTwitchApp", _ => new TwitchAppCredentials("app-dos", "s", null, null, null)));
        var bot = new TwitchBotSummary("bot", "9", null);
        var store = Fake.Of<ITenantCredentialStore>(("GetTwitchBotAsync", _ => Task.FromResult<TwitchBotSummary?>(bot)));
        var svc = new EventSubService(new ConfigurationBuilder().Build(), NullLogger<EventSubService>.Instance, new HttpClient(http), creds, new TenantAppTokens(http, creds, NullLogger<TenantAppTokens>.Instance), store);
        using var _ = TenantAmbient.Push(2);
        Assert.True((await svc.EnsureChatRemovalEventsAsync("77", EventSubTransportMode.Conduit, "c-1")).Success);
        Assert.Equal(new[] { "channel.chat.message_delete", "channel.chat.clear_user_messages" }, created.Select(c => JObject.Parse(c).Value<string>("type")));
        Assert.All(created, c => Assert.Equal("{\"broadcaster_user_id\":\"77\",\"user_id\":\"9\"}|conduit|c-1",
            $"{JObject.Parse(c)["condition"]!.ToString(Newtonsoft.Json.Formatting.None)}|{JObject.Parse(c)["transport"]!["method"]}|{JObject.Parse(c)["transport"]!["conduit_id"]}"));
    }
}
