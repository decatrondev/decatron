using Decatron.Core.Interfaces;
using Decatron.Data;
using Decatron.Services.Watchtime;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Decatron.Tests;

/// <summary>Watchtime F4: ranking del panel (puestos, buscador, exclusiones). Corre sobre decatron_schema (DECATRON_APP_CONN) y revierte.</summary>
public class WatchtimeRankingDbTests
{
    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");

    [Fact(DisplayName = "Watchtime F4: el puesto es el del ranking completo, sin el canal, los bots ni quien no tiene tiempo")]
    public async Task Ranking_PositionsAndSearch()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        const string ch = "test-wt-rank-ch";
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using (var cmd = new NpgsqlCommand($@"insert into watchtime_totals (platform, channel_id, user_id, username, total_seconds) values
            ('twitch','{ch}','{ch}','dueño',9999), ('twitch','{ch}','b','Nightbot',8000), ('twitch','{ch}','1','Ana',500),
            ('twitch','{ch}','2','luis',300), ('twitch','{ch}','3','lucia',300), ('twitch','{ch}','4','l_100%',100), ('twitch','{ch}','5','cero',0)", c, tx))
            await cmd.ExecuteNonQueryAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);
        var excluded = new List<string> { "dueño", "nightbot" };

        var (all, total) = await WatchtimeRanking.PageAsync(db, ch, excluded, null, 1, 25);
        Assert.Equal(4, total);
        Assert.Equal(new[] { ("Ana", 1), ("luis", 2), ("lucia", 2), ("l_100%", 4) }, all.Select(r => (r.Username, r.Position)).ToArray());

        var (found, n) = await WatchtimeRanking.PageAsync(db, ch, excluded, "@LUI", 1, 25);
        Assert.Equal(1, n);
        Assert.Equal(("luis", 2), (found[0].Username, found[0].Position));
        Assert.Equal(1, (await WatchtimeRanking.PageAsync(db, ch, excluded, "%", 1, 25)).Total); // el % se busca tal cual

        Assert.Equal(new[] { "lucia", "l_100%" }, (await WatchtimeRanking.PageAsync(db, ch, excluded, null, 2, 2)).Rows.Select(r => r.Username).ToArray());
        Assert.Equal(1, await WatchtimeRanking.PositionAsync(db, ch, excluded, 500));
        await tx.RollbackAsync();
    }
}
