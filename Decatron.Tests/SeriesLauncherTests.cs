using System.Net;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.LiveTranslation;
using Decatron.Services.Series;
using Decatron.Services.ViewerRoles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Decatron.Tests;

/// <summary>Series S2a: lo que usa Decatron Launcher (roles reales, cuenta de Minecraft comprobada, qué ve cada quien y salir).</summary>
public class SeriesLauncherTests
{
    private static readonly DateTime Now = new(2026, 12, 29, 20, 0, 0, DateTimeKind.Utc);
    private const string Uuid = "0123456789abcdef0123456789abcdef";

    [Fact(DisplayName = "Series S2: un «no» de Twitch solo vale si el permiso estaba; si no, manda lo guardado o no se sabe")]
    public void MergeRoles()
    {
        var none = new ViewerRole(false, false, 0, null);
        var all = new HashSet<string> { StreamerRoleService.ScopeFollowers, StreamerRoleService.ScopeSubs, StreamerRoleService.ScopeVips, StreamerRoleService.ScopeMods[0] };
        SeriesCheck C(string mode, ViewerRole? live, HashSet<string>? scopes, ViewerRoleFacts saved) =>
            SeriesRules.Check(new SeriesEntry { Mode = mode }, new[] { SeriesRules.Merge(live, scopes, mode, saved) }, Now);

        Assert.Equal(SeriesCheck.Fail, C("followers", none, all, ViewerRoleFacts.Unknown));
        Assert.Equal(SeriesCheck.Pass, C("followers", none with { FollowedAt = Now.AddDays(-1) }, all, ViewerRoleFacts.Unknown));
        Assert.Equal(SeriesCheck.Pass, C("subscribers", none with { SubTier = 1 }, all, ViewerRoleFacts.Unknown));
        // Solo con permiso de seguidores: no se sabe si es suscriptor, VIP o moderador
        var onlyFollow = new HashSet<string> { StreamerRoleService.ScopeFollowers };
        Assert.Equal(SeriesCheck.Unknown, C("followers", none, onlyFollow, ViewerRoleFacts.Unknown));
        Assert.Equal(SeriesCheck.Fail, C("followers", none, onlyFollow, new ViewerRoleFacts(false, false, false, false, 0, null)));
        // Twitch no respondió: lo guardado, o no se sabe
        Assert.Equal(SeriesCheck.Unknown, C("vip", null, null, ViewerRoleFacts.Unknown));
        Assert.Equal(SeriesCheck.Pass, C("vip", null, all, new ViewerRoleFacts(false, null, null, true, null, null)));
        // Lo que Twitch dice ahora le gana a lo guardado
        Assert.Equal(SeriesCheck.Fail, C("vip", none, all, new ViewerRoleFacts(false, false, true, true, 3, true)));
    }

    [Fact(DisplayName = "Series S2: quién ve la serie y quién recibe la dirección del servidor")]
    public void Visibility()
    {
        GameSeries S(string status) => new() { Status = status };
        Assert.False(SeriesRules.CanSee(S("draft"), false, null));
        Assert.True(SeriesRules.CanSee(S("draft"), true, null));
        Assert.True(SeriesRules.CanSee(S("open"), false, null));
        Assert.True(SeriesRules.CanSee(S("closed"), false, null));
        Assert.False(SeriesRules.CanSee(S("ended"), false, null));
        Assert.False(SeriesRules.CanSee(S("ended"), false, "left"));
        Assert.True(SeriesRules.CanSee(S("ended"), false, "accepted"));

        Assert.True(SeriesRules.CanPlay(S("open"), "accepted", false));
        Assert.True(SeriesRules.CanPlay(S("closed"), "accepted", false));
        Assert.False(SeriesRules.CanPlay(S("open"), "accepted", true));
        Assert.False(SeriesRules.CanPlay(S("ended"), "accepted", false));
        foreach (var st in new[] { null, "pending", "rejected", "removed", "left" }) Assert.False(SeriesRules.CanPlay(S("open"), st, false));
    }

    private sealed class Mojang : HttpMessageHandler, IHttpClientFactory
    {
        public HttpStatusCode Status = HttpStatusCode.OK;
        public string Body = "";
        public string? Asked;
        public HttpClient CreateClient(string name) => new(this, false);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Asked = r.RequestUri!.ToString();
            return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(Body) });
        }
    }

    [Fact(DisplayName = "Series S2: la cuenta de Minecraft se comprueba con Mojang; cada número sirve una vez y solo para su persona")]
    public async Task Proof()
    {
        var m = new Mojang { Body = $"{{\"id\":\"{Uuid}\",\"name\":\"Ana_MC\"}}" };
        var p = new MinecraftProof(m, new MemoryCache(new MemoryCacheOptions()), NullLogger<MinecraftProof>.Instance);
        Assert.Equal("proof_expired", (await p.CheckAsync(1, "Ana_MC")).Code);
        var id = p.Start(1);
        Assert.Matches("^[0-9a-f]{40}$", id);
        Assert.Equal("proof_expired", (await p.CheckAsync(2, "Ana_MC")).Code);
        Assert.Equal("invalid_mc", (await p.CheckAsync(1, "a&serverId=x")).Code);
        Assert.Null(m.Asked);
        Assert.Equal(("ok", Uuid, "Ana_MC"), await p.CheckAsync(1, "ana_mc"));
        Assert.EndsWith($"hasJoined?username=ana_mc&serverId={id}", m.Asked);
        Assert.Equal("proof_expired", (await p.CheckAsync(1, "ana_mc")).Code);

        async Task<string> With(HttpStatusCode s, string body) { p.Start(1); (m.Status, m.Body) = (s, body); return (await p.CheckAsync(1, "ana_mc")).Code; }
        Assert.Equal("proof_failed", await With(HttpStatusCode.NoContent, ""));
        Assert.Equal("proof_failed", await With(HttpStatusCode.OK, "[]"));
        Assert.Equal("proof_failed", await With(HttpStatusCode.OK, "{\"id\":7,\"name\":\"x\"}"));
        Assert.Equal("mojang_down", await With(HttpStatusCode.InternalServerError, ""));
    }

    [Fact(DisplayName = "Series S2: pedir, salir, volver, listas y canales con roles, sobre la base")]
    public async Task Store()
    {
        var conn = Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
        if (string.IsNullOrWhiteSpace(conn)) return;
        const long owner = -781;
        await using var c = TenantNpgsql.Create(conn, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);
        var plan = SeriesTierLimits.ForTier("premium");
        async Task<GameSeries> New(string name, string mode, string visibility) =>
            (await SeriesStore.CreateAsync(db, owner, new SeriesInput { Name = name, McVersion = "1.21.4", Visibility = visibility, Entry = new SeriesEntry { Mode = mode, AllowNames = "ana" } }, plan, Now)).Series!;
        SeriesPerson P(int n, string login) => new(-2000 - n, "twitch", login, login, new[] { login }, n.ToString("x32"), "MC_" + login);

        var s = await New("Publica", "vip", "public");
        Assert.Empty((await SeriesStore.PublicAsync(db, 500)).Where(x => x.Id == s.Id));
        Assert.DoesNotContain(owner, await SeriesStore.OwnersNeedingRolesAsync(db));
        await SeriesStore.MoveAsync(db, s, "open", plan, Now);
        Assert.Contains(await SeriesStore.PublicAsync(db, 500), x => x.Id == s.Id);
        Assert.Contains(owner, await SeriesStore.OwnersNeedingRolesAsync(db));
        Assert.Equal(s.Id, (await SeriesStore.FindByCodeAsync(db, " " + s.Code.ToUpperInvariant()))!.Id);
        Assert.Null(await SeriesStore.FindByCodeAsync(db, "x"));

        // Invitada por nombre: solo cuenta en las plataformas donde el streamer tiene canal
        Assert.Equal("not_eligible", (await SeriesStore.RequestAsync(db, s, P(1, "ana") with { InviteLogins = Array.Empty<string>() }, SeriesCheck.Fail, null, Now)).Code);
        Assert.Equal("accepted", (await SeriesStore.RequestAsync(db, s, P(1, "ana"), SeriesCheck.Fail, null, Now)).Code);
        // El dueño entra sin revisión
        Assert.Equal("accepted", (await SeriesStore.RequestAsync(db, s, P(2, "duena") with { IsOwner = true }, SeriesCheck.Pass, null, Now)).Code);
        Assert.Equal("pending", (await SeriesStore.RequestAsync(db, s, P(3, "beto"), SeriesCheck.Pass, null, Now)).Code);
        Assert.Equal(2, (await SeriesStore.AcceptedCountsAsync(db, new[] { s.Id }))[s.Id]);

        // Salir y volver; un rechazado no puede borrar esa decisión saliendo
        Assert.Equal("ok", await SeriesStore.LeaveAsync(db, s, -2001, Now));
        Assert.Equal("ok", await SeriesStore.LeaveAsync(db, s, -2001, Now));
        Assert.Empty(await SeriesStore.MineAsync(db, -2001, 10));
        Assert.Equal("accepted", (await SeriesStore.RequestAsync(db, s, P(1, "ana"), SeriesCheck.Fail, null, Now)).Code);
        Assert.Equal("accepted", Assert.Single(await SeriesStore.MineAsync(db, -2001, 10)).Me.Status);
        var beto = (await SeriesStore.MembersAsync(db, s.Id)).Single(m => m.Login == "beto");
        Assert.Equal("ok", await SeriesStore.DecideAsync(db, s, beto.Id, "reject", 9, Now));
        Assert.Equal("invalid_status", await SeriesStore.LeaveAsync(db, s, beto.PersonId, Now));
        Assert.Equal("not_found", await SeriesStore.LeaveAsync(db, s, -9999, Now));
        await tx.RollbackAsync();
    }
}
