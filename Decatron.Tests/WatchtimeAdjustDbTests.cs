using Decatron.Core.Interfaces;
using Decatron.Data;
using Decatron.Services.Watchtime;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Decatron.Tests;

/// <summary>Watchtime: correcciones a mano. La prueba de base corre sobre decatron_schema (DECATRON_APP_CONN) y revierte.</summary>
public class WatchtimeAdjustDbTests
{
    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");

    [Theory(DisplayName = "Watchtime corregir: el mes cambia solo si se pide y nunca supera al histórico")]
    [InlineData(100, 500, "add", 50, true, 150)]
    [InlineData(100, 500, "add", 50, false, 100)]
    [InlineData(100, 400, "subtract", 60, true, 40)]
    [InlineData(100, 400, "subtract", 60, false, 100)]
    [InlineData(100, 30, "subtract", 60, false, 30)]
    [InlineData(100, 0, "zero", 0, false, 0)]
    public void Month(long month, long totalAfter, string mode, long seconds, bool include, long expected)
        => Assert.Equal(expected, WatchtimeAdjuster.MonthAfter(month, totalAfter, mode, seconds, include));

    [Fact(DisplayName = "Watchtime corregir: sumar, restar y poner en cero, con registro y sin mostrarse como directo")]
    public async Task Adjust()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        const string ch = "test-wt-adj-ch";
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using (var cmd = new NpgsqlCommand($@"
            insert into watchtime_totals (platform, channel_id, user_id, username, total_seconds) values ('twitch','{ch}','u1','ana',5000), ('twitch','{ch}','u2','luis',900);
            insert into watchtime_streams (platform, channel_id, stream_id, stream_started_at, user_id, username, seconds) values
              ('twitch','{ch}','chat-2026-12','2026-12-01','u2','luis',10),
              ('twitch','{ch}','111','2026-12-02','u1','ana',300), ('twitch','{ch}','222','2026-12-05','u1','ana',200), ('twitch','{ch}','222','2026-12-05','u2','luis',800)", c, tx))
            await cmd.ExecuteNonQueryAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);
        var now = new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
        Task<(long, long)?> Do(string mode, long s, bool month, string u = "u1") => WatchtimeAdjuster.AdjustAsync(c, tx, ch, u, mode, s, month, "motivo", 7, "dueño", now);
        async Task<string> View(string v)
            => string.Join(" ", (await WatchtimeRanking.BoardAsync(db, ch, new List<string>(), v, null, now)).Rows.Select(r => $"{r.Username}:{r.Seconds}"));

        Assert.Null(await Do("add", 60, true, "nadie"));
        Assert.Equal((5000L, 6000L), await Do("add", 1000, true));
        Assert.Equal("ana:1500 luis:810", await View("month"));
        Assert.Equal("luis:800 ana:200", await View("stream"));   // ni el ajuste ni el chat recuperado son un directo
        Assert.Equal((6000L, 4900L), await Do("subtract", 1100, true));
        Assert.Equal("luis:810 ana:400", await View("month"));    // 1000 del ajuste + 100 del directo más viejo
        Assert.Equal("luis:800 ana:200", await View("stream"));
        Assert.Equal((4900L, 250L), await Do("subtract", 4650, false));
        Assert.Equal("luis:810 ana:250", await View("month"));    // no puede superar al histórico
        Assert.Equal((250L, 0L), await Do("zero", 0, false));
        Assert.Equal("luis:900", await View("total"));
        await using (var cmd = new NpgsqlCommand($"select string_agg(seconds_before||'>'||seconds_after||':'||month_delta, ' ' order by id) from watchtime_adjustments where channel_id='{ch}'", c, tx))
            Assert.Equal("5000>6000:1000 6000>4900:-1100 4900>250:-150 250>0:-250", (string?)await cmd.ExecuteScalarAsync());
        await tx.RollbackAsync();
    }
}
