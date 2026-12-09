using System.Text.Json;
using Decatron.Core.Interfaces;
using Decatron.Data;
using Decatron.Services.Watchtime;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Decatron.Tests;

/// <summary>Watchtime F5: total o directo actual, y por user_id. Corre sobre decatron_schema (DECATRON_APP_CONN) y revierte.</summary>
public class WatchtimeReaderDbTests
{
    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");

    [Theory(DisplayName = "Watchtime F5: sin la opción (sorteos ya armados) se usa el total")]
    [InlineData("{}", false)]
    [InlineData("{\"watchTimeSource\":\"total\"}", false)]
    [InlineData("{\"watchTimeSource\":5}", false)]
    [InlineData("[]", false)]
    [InlineData("{\"watchTimeSource\":\"stream\"}", true)]
    public void Source_Default(string json, bool expected)
        => Assert.Equal(expected, WatchtimeReader.IsStream(JsonDocument.Parse(json).RootElement, "watchTimeSource"));

    [Theory(DisplayName = "Watchtime F6: sin elegir, el peso usa el directo actual; con «total» elegido, se respeta")]
    [InlineData("{}", true)]
    [InlineData("null", true)]
    [InlineData("{\"watchTimeSource\":\"stream\"}", true)]
    [InlineData("{\"watchTimeSource\":\"total\"}", false)]
    public void Source_WeightDefault(string json, bool expected)
        => Assert.Equal(expected, WatchtimeReader.IsStream(JsonDocument.Parse(json).RootElement, "watchTimeSource", streamByDefault: true));

    [Fact(DisplayName = "Watchtime F5: minutos del total y del directo, y el id de quien usa hoy un nombre")]
    public async Task Minutes_TotalAndStream()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        const string ch = "test-wt-read-ch";
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using (var cmd = new NpgsqlCommand($@"
            insert into watchtime_totals (platform, channel_id, user_id, username, total_seconds, last_seen_at) values
              ('twitch','{ch}','u1','Ana',36000, now() at time zone 'utc'), ('twitch','{ch}','viejo','ana',99999, '2026-01-01');
            insert into watchtime_streams (platform, channel_id, stream_id, stream_started_at, user_id, username, seconds, last_seen_at) values
              ('twitch','{ch}','s1','2026-12-01','u1','Ana',30000,'2026-12-01'), ('twitch','{ch}','s2', now() at time zone 'utc','u1','Ana',725, now() at time zone 'utc')", c, tx))
            await cmd.ExecuteNonQueryAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        Assert.Equal(600, await WatchtimeReader.MinutesAsync(db, ch, "u1", stream: false));
        Assert.Equal(12, await WatchtimeReader.MinutesAsync(db, ch, "u1", stream: true));
        Assert.Equal(0, await WatchtimeReader.MinutesAsync(db, ch, "nadie", stream: true));
        Assert.Equal("u1", await WatchtimeReader.FindUserIdAsync(db, ch, "ana"));
        await tx.RollbackAsync();
    }
}
