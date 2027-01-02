using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.Series;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Decatron.Tests;

/// <summary>Vidas que manda el servidor de Minecraft y lista pública. La de base corre sobre decatron_schema (DECATRON_APP_CONN) y revierte.</summary>
public class SeriesLivesTests
{
    private const long Owner = -783;
    private static readonly DateTime T0 = new(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc);
    private static readonly long Ms = new DateTimeOffset(T0).ToUnixTimeMilliseconds();
    private static string Id(int n) => Guid.ParseExact(n.ToString("x32"), "N").ToString();
    private static SeriesPerson P(int n, string login, string platform = "twitch") => new(-1300 - n, platform, login, login, new[] { login }, n.ToString("x32"), "MC_" + login);
    private static LivesEntry L(int n, int lives, int? deaths = 0, long? outSince = null, bool recovered = false) => new(Id(n), "x", lives, deaths, outSince, recovered);
    private static LivesReport R(long sent, params LivesEntry[] p) => new(sent, p.ToList());

    [Fact(DisplayName = "Vidas: qué envío se acepta y cuál llegó tarde")]
    public void Rules()
    {
        Assert.True(SeriesLives.IsValid(R(Ms)));
        Assert.True(SeriesLives.IsValid(R(Ms, L(1, 0), L(2, 4, null))));
        foreach (var bad in new[] { null, new LivesReport(Ms, null), R(0, L(1, 1)), R(Ms, L(1, 5)), R(Ms, L(1, -1)), R(Ms, L(1, 1, -1)), R(Ms, L(1, 1) with { Uuid = "ana" }), R(Ms, L(1, 1) with { Uuid = null }), R(Ms, new LivesEntry[] { null! }),
            R(Ms, Enumerable.Range(1, SeriesLives.MaxPlayers + 1).Select(n => L(n, 1)).ToArray()) })
            Assert.False(SeriesLives.IsValid(bad));
        Assert.Equal(1.ToString("x32"), SeriesLives.Uuid(Id(1).ToUpperInvariant()));
        var s = new GameSeries { LivesAt = T0, LivesSent = Ms };
        Assert.True(SeriesLives.IsLate(s, Ms - 1, T0.AddMinutes(1)));
        Assert.False(SeriesLives.IsLate(s, Ms, T0.AddMinutes(1)));
        Assert.False(SeriesLives.IsLate(s, Ms - 1, T0.AddMinutes(11)));
        Assert.Equal(("https://www.twitch.tv/ana", "https://kick.com/a%2Fb", null), (SeriesLives.ChannelUrl("twitch", "ana"), SeriesLives.ChannelUrl("kick", "a/b"), SeriesLives.ChannelUrl("other", "x")));
    }

    [Fact(DisplayName = "Vidas: guardar, ignorar a quien no está, lista pública y aislamiento, sobre la base")]
    public async Task Flow()
    {
        var conn = Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
        if (string.IsNullOrWhiteSpace(conn)) return;
        await using var c = TenantNpgsql.Create(conn, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);
        var free = SeriesTierLimits.ForTier("free");
        var s = (await SeriesStore.CreateAsync(db, Owner, new SeriesInput { Name = "Vidas", MaxPlayers = 9, McVersion = "26.4.1", Entry = new SeriesEntry { AllowNames = "ana,beto,caro" } }, free, T0)).Series!;
        await SeriesStore.MoveAsync(db, s, "open", free, T0);
        foreach (var p in new[] { P(1, "ana"), P(2, "beto", "kick"), P(3, "caro"), P(4, "espera") }) await SeriesStore.RequestAsync(db, s, p, SeriesCheck.Pass, null, T0);
        async Task<Dictionary<string, GameSeriesMember>> Now() { db.ChangeTracker.Clear(); return (await SeriesStore.MembersAsync(db, s.Id)).ToDictionary(m => m.Login); }

        var (code, saved, ignored) = await SeriesLives.SaveAsync(db, s.Id, R(Ms, L(1, 3, 1), L(2, 0, 5, Ms - 1000, true), L(4, 2), L(99, 4)), T0);
        Assert.Equal(("ok", 2), (code, saved));
        Assert.Equal(new[] { Id(4), Id(99) }, ignored.Order());
        var m = await Now();
        Assert.Equal(((short?)3, (int?)1, null, false), (m["ana"].Lives, m["ana"].Deaths, m["ana"].OutSince, m["ana"].Recovered));
        Assert.Equal(((short?)0, (DateTime?)T0.AddSeconds(-1), true), (m["beto"].Lives, m["beto"].OutSince, m["beto"].Recovered));
        Assert.Null(m["caro"].Lives);
        Assert.Null(m["espera"].Lives);

        // Uno atrasado no pisa; uno inválido tampoco; el siguiente corrige todo
        Assert.Equal("late", (await SeriesLives.SaveAsync(db, s.Id, R(Ms - 1, L(1, 1)), T0.AddSeconds(5))).Code);
        Assert.Equal("invalid_lives", (await SeriesLives.SaveAsync(db, s.Id, R(Ms + 1, L(1, 9)), T0.AddSeconds(5))).Code);
        Assert.Equal((short?)3, (await Now())["ana"].Lives);
        Assert.Equal("ok", (await SeriesLives.SaveAsync(db, s.Id, R(Ms + 1, L(1, 2, 2, Ms), L(1, 1, 3, Ms)), T0.AddSeconds(5))).Code);
        m = await Now();
        Assert.Equal(((short?)1, null), (m["ana"].Lives, m["ana"].OutSince));
        Assert.Equal((null, null, false), (m["beto"].Lives, m["beto"].OutSince, m["beto"].Recovered));

        // La lista pública nace apagada y solo se ve con la serie activa
        Assert.Null(await SeriesLives.FindPublicAsync(db, s.Code));
        s = (await SeriesStore.FindAsync(db, Owner, s.Id))!;
        await SeriesLives.SetPublicAsync(db, s, true);
        Assert.Equal(s.Id, (await SeriesLives.FindPublicAsync(db, s.Code))!.Id);
        Assert.Equal("ok", await SeriesLives.HideChannelAsync(db, s.Id, m["ana"].Id, true));
        Assert.Equal("not_found", await SeriesLives.HideChannelAsync(db, s.Id + 1, m["ana"].Id, false));
        Assert.Equal(new[] { true, false, false }, (await SeriesGate.MembersAsync(db, s)).Select(x => x.HideChannel));
        // Guardar la serie desde el panel no apaga la lista ni borra las vidas
        Assert.Equal("ok", await SeriesStore.UpdateAsync(db, s, new SeriesInput { Name = "Vidas 2", MaxPlayers = 9, McVersion = "26.4.1" }, null, T0));
        Assert.NotNull((await SeriesLives.FindPublicAsync(db, s.Code))!.LivesAt);
        await db.Database.ExecuteSqlRawAsync("SELECT set_config('app.tenant_id', '2', false)");
        Assert.Null(await SeriesLives.FindPublicAsync(db, s.Code));
        await db.Database.ExecuteSqlRawAsync("SELECT set_config('app.tenant_id', '1', false)");
        await SeriesStore.MoveAsync(db, s, "ended", free, T0);
        Assert.Null(await SeriesLives.FindPublicAsync(db, s.Code));
        await tx.RollbackAsync();
    }
}
