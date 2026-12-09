using Decatron.Services.Watchtime;
using Npgsql;
using Xunit;

namespace Decatron.Tests;

/// <summary>Watchtime F2: cálculo del tick (puro) y escritura en watchtime_totals / watchtime_streams.</summary>
public class WatchtimeTickTests
{
    private static readonly DateTime Now = new(2026, 12, 9, 20, 0, 0, DateTimeKind.Utc);

    [Fact(DisplayName = "Watchtime tick: mismo directo suma el tiempo real desde el tick anterior")]
    public void SameStream_AddsElapsed()
        => Assert.Equal(63, WatchtimeTickMath.SecondsFor(Now.AddSeconds(-63), "s1", "s1", Now.AddHours(-2), Now));

    [Fact(DisplayName = "Watchtime tick: una pausa larga (reinicio) suma como máximo 2 intervalos")]
    public void LongGap_IsCapped()
        => Assert.Equal(120, WatchtimeTickMath.SecondsFor(Now.AddMinutes(-40), "s1", "s1", Now.AddHours(-2), Now));

    [Fact(DisplayName = "Watchtime tick: primer tick o directo nuevo suma hasta un intervalo, sin pasar del tiempo del directo")]
    public void NewStream_UpToOneInterval()
    {
        Assert.Equal(60, WatchtimeTickMath.SecondsFor(null, null, "s2", Now.AddHours(-1), Now));
        Assert.Equal(60, WatchtimeTickMath.SecondsFor(Now.AddSeconds(-30), "s1", "s2", Now.AddHours(-1), Now));
        Assert.Equal(20, WatchtimeTickMath.SecondsFor(null, null, "s2", Now.AddSeconds(-20), Now));
        Assert.Equal(0, WatchtimeTickMath.SecondsFor(null, null, "s2", Now.AddSeconds(10), Now));
    }

    [Fact(DisplayName = "Watchtime tick: presentes = chat + chatters, sin el canal ni los bots y sin repetir")]
    public void Present_MergesAndExcludes()
    {
        var chat = new Dictionary<string, string> { ["u1"] = "uno_nuevo", ["owner"] = "dueno" };
        var chatters = new[] { ("u1", "uno"), ("u2", "dos"), ("b1", "unbot"), ("", "sin_id") };
        var present = WatchtimeTickMath.Present(chat, chatters, "owner", login => login == "unbot");
        Assert.Equal(new[] { "u1", "u2" }, present.Keys.OrderBy(k => k));
        Assert.Equal("uno_nuevo", present["u1"]);
    }

    [Fact(DisplayName = "Watchtime tick: sin lurkers cuenta solo a quien escribió")]
    public void Present_ChatOnly()
    {
        var present = WatchtimeTickMath.Present(new Dictionary<string, string> { ["u1"] = "uno" }, null, "owner", _ => false);
        Assert.Single(present);
    }

    [Fact(DisplayName = "Watchtime tick: sin lista de chatters, quien escribió sigue presente 15 minutos y después deja de contar")]
    public void ChatGrace_WithoutChatters()
    {
        var seen = new Dictionary<string, (string Login, DateTime LastUtc)>();
        var none = new Dictionary<string, string>();
        Assert.Single(WatchtimeTickMath.ChatPresent(seen, new Dictionary<string, string> { ["u1"] = "uno" }, false, Now));
        Assert.Single(WatchtimeTickMath.ChatPresent(seen, none, false, Now.AddMinutes(14)));
        Assert.Empty(WatchtimeTickMath.ChatPresent(seen, none, false, Now.AddMinutes(15)));
        Assert.Empty(seen);
    }

    [Fact(DisplayName = "Watchtime tick: con lista de chatters no hay margen (la lista dice quién sigue), y si la lista falla vuelve el margen")]
    public void ChatGrace_WithChatters()
    {
        var seen = new Dictionary<string, (string Login, DateTime LastUtc)>();
        var none = new Dictionary<string, string>();
        Assert.Single(WatchtimeTickMath.ChatPresent(seen, new Dictionary<string, string> { ["u1"] = "uno" }, true, Now));
        Assert.Empty(WatchtimeTickMath.ChatPresent(seen, none, true, Now.AddMinutes(1)));
        Assert.Single(WatchtimeTickMath.ChatPresent(seen, none, false, Now.AddMinutes(2)));
    }

    [Fact(DisplayName = "Watchtime tick: started_at de Twitch se lee en UTC")]
    public void ParseStartedAt_Utc()
    {
        var d = WatchtimeTickMath.ParseStartedAt("2026-12-09T18:30:00Z", Now);
        Assert.Equal(new DateTime(2026, 12, 9, 18, 30, 0), d);
        Assert.Equal(DateTimeKind.Utc, d.Kind);
        Assert.Equal(Now, WatchtimeTickMath.ParseStartedAt("basura", Now));
    }

    [Fact(DisplayName = "Watchtime presencia: Drain vacía el canal y separa tenants")]
    public void Presence_DrainPerTenant()
    {
        WatchtimePresence.Mark(1, "test-wt-pres", "u1", "uno");
        WatchtimePresence.Mark(1, "test-wt-pres", "u1", "uno_renombrado");
        WatchtimePresence.Mark(9101, "test-wt-pres", "u2", "dos");
        var t1 = WatchtimePresence.Drain(1, "test-wt-pres");
        Assert.Equal("uno_renombrado", Assert.Single(t1).Value);
        Assert.Empty(WatchtimePresence.Drain(1, "test-wt-pres"));
        Assert.Single(WatchtimePresence.Drain(9101, "test-wt-pres"));
    }

    // ── Base (decatron_schema, rol decatron_app con RLS, tenant 1) ──────────────────────────────────────
    private static string? App => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
    private const string Channel = "test-wt-tick-ch";

    private static string AppConn => App!.TrimEnd(';') + ";Options=-c app.tenant_id=1";

    private static NpgsqlConnection Open()
    {
        var c = new NpgsqlConnection(AppConn);
        c.Open();
        using var chk = new NpgsqlCommand("select current_database()", c);
        if ((string)chk.ExecuteScalar()! != "decatron_schema") { c.Dispose(); throw new InvalidOperationException("Base inesperada: solo decatron_schema"); }
        return c;
    }

    private static void Clean(NpgsqlConnection c)
    {
        using var a = new NpgsqlCommand($"delete from watchtime_totals where channel_id='{Channel}'", c); a.ExecuteNonQuery();
        using var b = new NpgsqlCommand($"delete from watchtime_streams where channel_id='{Channel}'", c); b.ExecuteNonQuery();
    }

    private static long Q(NpgsqlConnection c, string sql) { using var cmd = new NpgsqlCommand(sql, c); return Convert.ToInt64(cmd.ExecuteScalar()); }

    [Fact(DisplayName = "Watchtime almacén: suma al histórico y al directo, acumula entre ticks y separa directos")]
    public async Task Store_AccumulatesPerStream()
    {
        if (string.IsNullOrWhiteSpace(App)) return;
        using var c = Open();
        Clean(c);
        try
        {
            var store = new WatchtimeStore(AppConn);
            var started = new DateTime(2026, 12, 9, 18, 0, 0, DateTimeKind.Utc);
            await store.AddSecondsAsync("twitch", Channel, "s1", started, new Dictionary<string, string> { ["u1"] = "uno", ["u2"] = "dos" }, 60);
            await store.AddSecondsAsync("twitch", Channel, "s1", started, new Dictionary<string, string> { ["u1"] = "uno_nuevo" }, 45);
            await store.AddSecondsAsync("twitch", Channel, "s2", started.AddDays(1), new Dictionary<string, string> { ["u1"] = "" }, 30);

            Assert.Equal(135, Q(c, $"select total_seconds from watchtime_totals where channel_id='{Channel}' and user_id='u1'"));
            Assert.Equal(60, Q(c, $"select total_seconds from watchtime_totals where channel_id='{Channel}' and user_id='u2'"));
            Assert.Equal(105, Q(c, $"select seconds from watchtime_streams where channel_id='{Channel}' and stream_id='s1' and user_id='u1'"));
            Assert.Equal(30, Q(c, $"select seconds from watchtime_streams where channel_id='{Channel}' and stream_id='s2' and user_id='u1'"));
            Assert.Equal(1, Q(c, $"select count(*) from watchtime_totals where channel_id='{Channel}' and user_id='u1' and username='uno_nuevo'"));
            Assert.Equal(2, Q(c, $"select count(*) from watchtime_streams where channel_id='{Channel}' and stream_id='s1' and stream_started_at='2026-12-09 18:00'"));
        }
        finally { Clean(c); }
    }

    [Fact(DisplayName = "Watchtime almacén: cero segundos o nadie presente no escribe nada")]
    public async Task Store_NoopWhenEmpty()
    {
        if (string.IsNullOrWhiteSpace(App)) return;
        using var c = Open();
        Clean(c);
        try
        {
            var store = new WatchtimeStore(AppConn);
            await store.AddSecondsAsync("twitch", Channel, "s1", DateTime.UtcNow, new Dictionary<string, string>(), 60);
            await store.AddSecondsAsync("twitch", Channel, "s1", DateTime.UtcNow, new Dictionary<string, string> { ["u1"] = "uno" }, 0);
            Assert.Equal(0, Q(c, $"select count(*) from watchtime_totals where channel_id='{Channel}'"));
        }
        finally { Clean(c); }
    }
}
