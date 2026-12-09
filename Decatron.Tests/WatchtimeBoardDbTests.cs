using Decatron.Core.Interfaces;
using Decatron.Data;
using Decatron.Services.Watchtime;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Decatron.Tests;

/// <summary>Watchtime F6: las tres vistas del ranking público. Corre sobre decatron_schema (DECATRON_APP_CONN) y revierte.</summary>
public class WatchtimeBoardDbTests
{
    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");

    [Fact(DisplayName = "Watchtime F6: histórico, mes y directo; sin canal ni bots, con el nombre de hoy y empates en el mismo puesto")]
    public async Task Board_Views()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        const string ch = "test-wt-board-ch";
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using (var cmd = new NpgsqlCommand($@"
            insert into watchtime_totals (platform, channel_id, user_id, username, total_seconds) values
              ('twitch','{ch}','u1','ana_nueva',9000), ('twitch','{ch}','u2','luis',9000), ('twitch','{ch}','u3','mar',100),
              ('twitch','{ch}','b1','BotUno',99999), ('twitch','{ch}','{ch}','canal',99999);
            insert into watchtime_streams (platform, channel_id, stream_id, stream_started_at, user_id, username, seconds) values
              ('twitch','{ch}','nov','2026-11-30 23:59:59','u3','mar',5000),
              ('twitch','{ch}','dic1','2026-12-01 00:00:00','u1','ana_vieja',60), ('twitch','{ch}','dic1','2026-12-01 00:00:00','b1','BotUno',999),
              ('twitch','{ch}','dic2','2026-12-05 10:00:00','u1','ana_nueva',40), ('twitch','{ch}','dic2','2026-12-05 10:00:00','u2','luis',300)", c, tx))
            await cmd.ExecuteNonQueryAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);
        var excluded = new List<string> { "canal", "botuno" };
        var now = new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
        async Task<string> View(string v, string? live = null)
            => string.Join(" ", (await WatchtimeRanking.BoardAsync(db, ch, excluded, v, live, now)).Rows.Select(r => $"{r.Position}:{r.Username}:{r.Seconds}"));

        Assert.Equal("1:ana_nueva:9000 1:luis:9000 3:mar:100", await View("total"));
        Assert.Equal("1:luis:300 2:ana_nueva:100", await View("month"));
        Assert.Equal("1:luis:300 2:ana_nueva:40", await View("stream"));
        Assert.Equal("1:ana_nueva:60", await View("stream", "dic1"));
        Assert.Equal("", await View("stream", "recien-empezado"));

        var board = await WatchtimeRanking.BoardAsync(db, ch, excluded, "total", null, now);
        var (rows, total) = WatchtimeRanking.Slice(board.Rows, "@MAR", 1, 25);
        Assert.Equal((1, 3), (total, rows.Single().Position));
        Assert.Empty(WatchtimeRanking.Slice(board.Rows, null, 2, 25).Rows);
        await tx.RollbackAsync();
    }
}
