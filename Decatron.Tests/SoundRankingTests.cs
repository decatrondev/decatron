using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.Accounts;
using Decatron.Services.SoundLibrary;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Decatron.Tests;

/// <summary>Biblioteca de sonidos F6.2: ranking de quienes más sonidos piden.</summary>
public class SoundRankingTests
{
    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");

    private sealed class FakeBots : IBotListService
    {
        private static BotEffects E(string p, string n, bool skip) => new(p, n, n, "utilidad", false, false, skip, true, true, true);
        public Task<BotEffects?> GetEffectsAsync(string platform, string channel, string username) => Task.FromResult<BotEffects?>(null);
        public Task<BotEffects?> GetEffectsAsync(string platform, long channelUserId, string username) => Task.FromResult<BotEffects?>(null);
        public Task<IReadOnlyDictionary<string, BotEffects>> GetChannelBotsAsync(long channelUserId) => Task.FromResult<IReadOnlyDictionary<string, BotEffects>>(
            new Dictionary<string, BotEffects> { ["twitch:robot"] = E("twitch", "robot", true), ["twitch:cuenta"] = E("twitch", "cuenta", false) });
        public void InvalidateChannel(long channelUserId) { }
        public void InvalidateCatalog() { }
    }

    [Fact(DisplayName = "Biblioteca F6.2: valores base y limpieza de los ajustes del ranking")]
    public void Settings()
    {
        var d = BoardRankingSettings.Parse(null);
        Assert.Equal((true, "month", false, 10, false, false, 4), (d.Enabled, d.DefaultPeriod, d.Split, d.Size, d.Tips, d.TipAmounts, d.Periods.Count));
        Assert.Same(BoardRankingSettings.Default, BoardRankingSettings.Parse("no es json"));
        var c = BoardRankingSettings.Parse("{\"ranking\":{\"enabled\":false,\"periods\":[\"all\",\"week\",\"otro\"],\"defaultPeriod\":\"month\",\"split\":true,\"size\":7,\"hidden\":[\" @Ana \",\"ana\",\"\",3],\"tips\":true}}");
        Assert.Equal((false, "week,all", "week", true, 10, "ana", true, false),
            (c.Enabled, string.Join(",", c.Periods), c.DefaultPeriod, c.Split, c.Size, string.Join(",", c.Hidden), c.Tips, c.TipAmounts));
        Assert.Equal(4, BoardRankingSettings.Clean(true, Array.Empty<string>(), null, false, 5, null, false, false).Periods.Count);
        var again = BoardRankingSettings.Parse(System.Text.Json.JsonSerializer.Serialize(new { ranking = c.ToJson() }));
        Assert.Equal((c.DefaultPeriod, c.Split, c.Size, "ana"), (again.DefaultPeriod, again.Split, again.Size, string.Join(",", again.Hidden)));
    }

    [Fact(DisplayName = "Biblioteca F6.2: semana desde el lunes, mes desde el día 1 y empates con el mismo puesto")]
    public void Rules()
    {
        Assert.Equal(new DateTime(2026, 12, 21), SoundRankingRules.From("week", new DateTime(2026, 12, 21, 3, 0, 0))); // lunes
        Assert.Equal(new DateTime(2026, 12, 21), SoundRankingRules.From("week", new DateTime(2026, 12, 27, 23, 0, 0))); // domingo
        Assert.Equal(new DateTime(2026, 12, 1), SoundRankingRules.From("month", new DateTime(2026, 12, 21)));
        Assert.Null(SoundRankingRules.From("all", DateTime.UtcNow));
        var people = new[] { ("b", (string?)"kick", 3, (decimal?)1m), ("a", "twitch", 5, 9m), ("c", "twitch", 3, 1m), ("d", "twitch", 1, 5m) };
        Assert.Equal("1a 2b 2c 4d", string.Join(" ", SoundRankingRules.Rank(people, false, false, 10).Select(r => r.Position + r.Name)));
        Assert.All(SoundRankingRules.Rank(people, true, false, 10), r => Assert.Null(r.Amount)); // sin mostrar montos no salen nunca
        Assert.Equal("1a 2d", string.Join(" ", SoundRankingRules.Rank(people, true, true, 2).Select(r => r.Position + r.Name)));
        Assert.True(SoundRankingRules.IsAnonymous("Anonymous") && SoundRankingRules.IsAnonymous(" Anónimo ") && !SoundRankingRules.IsAnonymous("Ana"));
    }

    [Fact(DisplayName = "Biblioteca F8.1: ajustes del overlay de ranking, sin pisar las demás claves")]
    public void OverlaySettings()
    {
        var d = RankOverlaySettings.Parse(null);
        Assert.Equal(("stream", 5, false, true), (d.Period, d.Size, d.Split, d.Design == null));
        Assert.Same(RankOverlaySettings.Default, RankOverlaySettings.Parse("no es json"));
        var design = System.Text.Json.JsonDocument.Parse("{\"fontSize\":30}").RootElement;
        var saved = new RankOverlaySettings("week", 8, true, design).SaveInto("{\"ranking\":{\"size\":25},\"overlays\":{\"last\":{\"a\":1}}}");
        var again = RankOverlaySettings.Parse(saved);
        Assert.Equal(("week", 8, true, 30), (again.Period, again.Size, again.Split, again.Design!.Value.GetProperty("fontSize").GetInt32()));
        Assert.Equal(25, BoardRankingSettings.Parse(saved).Size);
        Assert.Contains("\"last\":{\"a\":1}", saved);
        var odd = RankOverlaySettings.Parse("{\"overlays\":{\"rank\":{\"period\":\"x\",\"size\":900,\"design\":[1]}}}");
        Assert.Equal(("stream", 25, true), (odd.Period, odd.Size, odd.Design == null));
        Assert.Null(RankOverlaySettings.Validate("all", 25, design));
        Assert.Equal("bad_period", RankOverlaySettings.Validate("year", 5, null));
        Assert.Equal("bad_size", RankOverlaySettings.Validate("all", 0, null));
        var big = System.Text.Json.JsonSerializer.SerializeToElement(new { x = new string('a', RankOverlaySettings.DesignMaxChars) });
        Assert.Equal("bad_design", RankOverlaySettings.Validate("all", 5, big));
        Assert.Equal("bad_design", RankOverlaySettings.Validate("all", 5, System.Text.Json.JsonSerializer.SerializeToElement(3)));
    }

    [Fact(DisplayName = "Biblioteca F6.2: cuenta solo lo que sonó, sin el canal, los bots ni las personas ocultas; propinas aparte")]
    public async Task Ranking()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        const long owner = 987_654_321;
        var now = new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);
        var today = new DateTime(2026, 12, 21, 1, 0, 0); var earlier = new DateTime(2026, 12, 5); var old = new DateTime(2026, 11, 5);
        void P(string platform, string? id, string? login, DateTime at, int n = 1, string via = "reward", string status = "played", decimal? amount = null, string? cur = null)
        {
            for (var i = 0; i < n; i++)
                db.SoundBoardPlays.Add(new SoundBoardPlay { ChannelOwnerId = owner, ButtonName = "x", Platform = platform, Via = via, ViewerId = id, ViewerLogin = login, Status = status, Amount = amount, Currency = cur, CreatedAt = at });
        }
        P("twitch", "1", "ana_vieja", old, 3); P("twitch", "1", "Ana", today, 2);  // cambió de nombre: es la misma persona
        P("kick", "1", "Beto", today, 3, "command");                               // mismo id en otra plataforma: otra persona
        P("twitch", "3", "Carla", earlier, 4);
        P("twitch", "3", "Carla", today, 9, status: "skipped");                    // no sonó
        P("twitch", "3", "Carla", today, 9, "test");
        P("twitch", "tw_me", "canal", today, 9);                                   // el propio canal
        P("twitch", "5", "Robot", today, 9); P("twitch", "6", "Cuenta", today, 1); // bot que no cuenta / que sí
        P("twitch", "7", "Oculta", today, 9);
        P("web", null, "Dora", today, 2, "tip", amount: 5m, cur: "PEN"); P("web", null, "dora ", today, 1, "tip", amount: 1m, cur: "PEN");
        P("web", null, "Eva", today, 1, "tip", amount: 20m, cur: "PEN"); P("web", null, "Eva", today, 1, "tip", amount: 99m, cur: "USD");
        P("web", null, "Anonymous", today, 1, "tip", amount: 500m, cur: "PEN");
        await db.SaveChangesAsync();
        db.SoundBoardPlays.Add(new SoundBoardPlay { ChannelOwnerId = owner + 1, ButtonName = "x", Platform = "twitch", Via = "reward", ViewerId = "9", ViewerLogin = "DeOtroCanal", CreatedAt = today });
        await db.SaveChangesAsync();

        var account = AccountChannelPicker.Build(new[] { new ChannelRow(owner, 1, "canal", "tw_me", null, null), new ChannelRow(owner + 5, 1, "kick_9", null, "9", "CanalK") })!;
        var svc = new SoundRankingService(db, NullLogger<SoundRankingService>.Instance, new FakeBots());
        var s = BoardRankingSettings.Default with { Hidden = new[] { "oculta" } };
        static string Show(IEnumerable<RankingEntry> rows) => string.Join(" ", rows.Select(r => $"{r.Position}{r.Name}:{r.Count}"));

        var month = await svc.GetAsync(account, s, "month", "PEN", now);
        Assert.Equal("1Carla:4 2Beto:3 3Ana:2 4Cuenta:1", Show(Assert.Single(month.Lists).Rows));
        Assert.Null(month.Tips);
        Assert.Equal("1Beto:3 2Ana:2 3Cuenta:1", Show((await svc.GetAsync(account, s, "week", null, now)).Lists[0].Rows));
        Assert.Equal("1Ana:5 2Carla:4 3Beto:3 4Cuenta:1", Show((await svc.GetAsync(account, s, "all", null, now)).Lists[0].Rows));

        var split = await svc.GetAsync(account, s with { Split = true, Size = 1 }, "month", null, now);
        Assert.Equal(new[] { "twitch", "kick" }, split.Lists.Select(l => l.Platform));
        Assert.Equal(new[] { "1Carla:4", "1Beto:3" }, split.Lists.Select(l => Show(l.Rows)));

        // F8.1: enlace de una sola plataforma
        Assert.Equal("1Beto:3", Show(Assert.Single((await svc.GetAsync(account, s, "month", null, now, "kick")).Lists).Rows));
        Assert.Equal("1Carla:4 2Ana:2 3Cuenta:1", Show((await svc.GetAsync(account, s, "month", null, now, "twitch")).Lists[0].Rows));

        var stream = await svc.GetAsync(account, s with { Tips = true }, "stream", "PEN", now); // sin directo en curso
        Assert.False(stream.Live); Assert.Empty(stream.Lists[0].Rows); Assert.Empty(stream.Tips!);

        // Propinas: por nombre, solo la moneda del Tips, sin anónimos; el monto solo si se activa
        var tips = await svc.GetAsync(account, s with { Tips = true }, "month", "PEN", now);
        Assert.Equal("1Eva:1 2Dora:3", string.Join(" ", tips.Tips!.Select(r => $"{r.Position}{char.ToUpper(r.Name[0]) + r.Name[1..]}:{r.Count}")));
        Assert.All(tips.Tips!, r => Assert.Null(r.Amount)); Assert.Null(tips.Currency);
        var money = await svc.GetAsync(account, s with { Tips = true, TipAmounts = true }, "month", "PEN", now);
        Assert.Equal(new decimal?[] { 20m, 11m }, money.Tips!.Select(r => r.Amount)); Assert.Equal("PEN", money.Currency);
    }
}
