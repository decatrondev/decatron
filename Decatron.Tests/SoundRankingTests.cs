using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Hubs;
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
        var big = System.Text.Json.JsonSerializer.SerializeToElement(new { x = new string('a', SoundOverlayJson.DesignMaxChars) });
        Assert.Equal("bad_design", RankOverlaySettings.Validate("all", 5, big));
        Assert.Equal("bad_design", RankOverlaySettings.Validate("all", 5, System.Text.Json.JsonSerializer.SerializeToElement(3)));
    }

    [Fact(DisplayName = "Biblioteca F8.2: el último sonido es el que empezó a sonar, una vez y solo desde su canal")]
    public void Starts()
    {
        var key = "Canal_" + Guid.NewGuid().ToString("N")[..8];
        var t = new DateTime(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);
        SoundStart S(string name, string platform = "twitch") => new(key, "viejo_" + key, name, "Ana", platform, t);
        SoundStarts.Sent(key + "1", S("Uno")); SoundStarts.Sent(key + "2", S("Dos")); SoundStarts.Sent(key + "3", S("Tres", "kick"));
        Assert.Null(SoundStarts.Last(key));                                   // mandado no es sonando
        Assert.Null(SoundStarts.Started("no-existe", "v2:" + key, t));
        Assert.Null(SoundStarts.Started(key + "1", "v2:otro", t));            // de otro canal: no se gasta
        Assert.Equal(key, SoundStarts.Started(key + "1", "v2:" + key.ToLowerInvariant(), t));
        Assert.Null(SoundStarts.Started(key + "1", "v2:" + key, t.AddSeconds(9))); // el segundo overlay no lo reinicia
        Assert.Equal(("Uno", t), (SoundStarts.Last(key)!.Value.Sound.ButtonName, SoundStarts.Last(key)!.Value.At));
        Assert.Equal(key, SoundStarts.Started(key + "3", "viejo_" + key, t.AddSeconds(5))); // overlay con la clave de antes
        Assert.Equal("Tres", SoundStarts.Last(key.ToUpperInvariant())!.Value.Sound.ButtonName);
        Assert.Equal("Uno", SoundStarts.Last(key, "twitch")!.Value.Sound.ButtonName);
        Assert.Null(SoundStarts.Last(key, "web"));

        Assert.Equal((0, true), (LastOverlaySettings.Parse(null).HideAfterS, LastOverlaySettings.Parse("{}").Design == null));
        var saved = new LastOverlaySettings(20, null).SaveInto(new RankOverlaySettings("all", 9, false, null, true).SaveInto("{\"showAdult\":true}"));
        Assert.Equal((20, 9, true), (LastOverlaySettings.Parse(saved).HideAfterS, RankOverlaySettings.Parse(saved).Size, RankOverlaySettings.Parse(saved).CountOwn));
        Assert.Contains("\"showAdult\":true", saved);
        Assert.Equal("bad_seconds", LastOverlaySettings.Validate(-1, null)); Assert.Null(LastOverlaySettings.Validate(3600, null));
    }

    [Fact(DisplayName = "Biblioteca F8.2: último sonido desde la base tras reiniciar, sin nombre si está oculto o es anónimo")]
    public async Task LastSoundState()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);
        const long owner = 987_654_329;
        var key = "sbl" + Guid.NewGuid().ToString("N")[..12];
        var account = AccountChannelPicker.Build(new[] { new ChannelRow(owner, 1, key, "tw_" + key, null, null), new ChannelRow(owner + 5, 1, "kick_9", null, "9", "CanalK") })!;
        var svc = new SoundOverlayService(db, new SoundRankingService(db, NullLogger<SoundRankingService>.Instance));
        var t = new DateTime(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);
        Assert.Null(await svc.LastAsync(account, null, t)); // biblioteca apagada
        db.SoundBoardChannels.Add(new SoundBoardChannel { ChannelOwnerId = owner, Enabled = true, MigratedAt = t, CreatedAt = t, UpdatedAt = t, Settings = "{\"ranking\":{\"hidden\":[\"beto\"]}}" });
        await db.SaveChangesAsync();
        Assert.Null((await svc.LastAsync(account, null, t))!.Sound);
        async Task P(string platform, string via, string login, string status = "played")
        {
            db.SoundBoardPlays.Add(new SoundBoardPlay { ChannelOwnerId = owner, ButtonName = via, Platform = platform, Via = via, ViewerId = "1", ViewerLogin = login, Status = status, CreatedAt = t });
            await db.SaveChangesAsync();
        }
        async Task<string> Show(string? source = null) { var x = (await svc.LastAsync(account, source, t.AddSeconds(3)))!.Sound!; return $"{x.Name}/{x.Viewer ?? "-"}/{x.Platform ?? "-"}/{x.AgeMs}"; }
        await P("twitch", "reward", "Ana"); Assert.Equal("reward/Ana/twitch/3000", await Show());
        await P("kick", "command", "Beto"); Assert.Equal("command/-/kick/3000", await Show());
        await P("web", "tip", "Anonymous"); Assert.Equal("tip/-/-/3000", await Show());
        await P("twitch", "bits", "Carla", "skipped"); await P("twitch", "test", "Dora"); Assert.Equal("tip/-/-/3000", await Show());
        Assert.Equal("reward/Ana/twitch/3000", await Show("twitch"));
        // Lo que avisa el overlay manda sobre la base
        SoundStarts.Sent(key, new SoundStart(account.OverlayKey, key, "Campana", "Eva", "twitch", t));
        SoundStarts.Started(key, "v2:" + account.OverlayKey, t.AddSeconds(1));
        Assert.Equal("Campana/Eva/twitch/2000", await Show());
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

        // El streamer puede salir en su propio ranking; si además se ocultó, no
        Assert.Equal("1canal:9", Show((await svc.GetAsync(account, s with { CountOwn = true, Size = 1 }, "month", null, now)).Lists[0].Rows));
        Assert.Equal("1Carla:4", Show((await svc.GetAsync(account, s with { CountOwn = true, Size = 1, Hidden = new[] { "oculta", "canal" } }, "month", null, now)).Lists[0].Rows));

        // Los bots cuentan solo si el streamer lo elige, y el panel sabe cuántos sonidos quedaron fuera
        Assert.Equal("1Robot:9 2Carla:4", Show((await svc.GetAsync(account, s with { CountBots = true, Size = 2 }, "month", null, now)).Lists[0].Rows));
        Assert.Equal((9, 9), (month.SkippedOwn, month.SkippedBots));
        Assert.DoesNotContain("kipped", System.Text.Json.JsonSerializer.Serialize(month));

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
