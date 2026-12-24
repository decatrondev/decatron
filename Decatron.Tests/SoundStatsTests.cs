using System;
using System.Linq;
using System.Threading.Tasks;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.Accounts;
using Decatron.Services.SoundLibrary;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Decatron.Tests;

public class SoundStatsTests
{
    private static readonly string? Conn = Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
    private static DateTime U(int y, int m, int d, int h = 0, int min = 0) => new(y, m, d, h, min, 0, DateTimeKind.Utc);

    [Fact(DisplayName = "Biblioteca F9: períodos en la hora del streamer y botones que cambiaron de nombre")]
    public void Rules()
    {
        var lima = SoundStatsRules.Zone("America/Lima"); // UTC-5
        Assert.Equal("America/Lima", lima.Id);
        foreach (var bad in new[] { null, "", "No/Existe", "x'; drop table", "Pacific Standard Time" }) Assert.Equal(TimeZoneInfo.Utc, SoundStatsRules.Zone(bad));
        Assert.Equal(U(2026, 11, 1, 5), SoundStatsRules.From("month", U(2026, 12, 1, 3), lima)); // en Lima todavía es 30 de noviembre
        Assert.Equal(U(2026, 12, 1, 5), SoundStatsRules.From("month", U(2026, 12, 1, 5), lima));
        Assert.Equal(U(2026, 12, 21, 5), SoundStatsRules.From("week", U(2026, 12, 24, 12), lima)); // lunes
        Assert.Null(SoundStatsRules.From("all", U(2026, 12, 1), lima));
        Assert.Equal(U(2026, 9, 6, 4), SoundStatsRules.ToUtc(new DateTime(2026, 9, 6), SoundStatsRules.Zone("America/Santiago"))); // esa medianoche no existe
        var top = SoundStatsRules.Top(new (long?, string, int, long)[] { (1, "Viejo", 3, 10), (1, "Nuevo", 2, 20), (null, "Borrado", 4, 5), (2, "Otro", 1, 6) }, 2);
        Assert.Equal(new[] { new StatsCount("Nuevo", 5), new StatsCount("Borrado", 4) }, top);
    }

    [Fact(DisplayName = "Biblioteca F9: resumen, personas, ingresos y sonidos publicados salen de los usos reales")]
    public async Task Stats()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);
        const long other = 987_654_499;
        var key = "sbs" + Guid.NewGuid().ToString("N")[..12];
        var me = new User { Login = key, DisplayName = key, TwitchId = "tw_" + key, Email = "private@example.org", ProfileImageUrl = "", OfflineImageUrl = "", BroadcasterType = "", ViewCount = 0, Description = "",
            AccessToken = "", RefreshToken = "", TokenExpiration = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow, UniqueId = Guid.NewGuid().ToString("N") };
        db.Users.Add(me); await db.SaveChangesAsync();
        var owner = me.Id;
        var account = AccountChannelPicker.Build(new[] { new ChannelRow(owner, 1, key, "tw_" + key, null, null), new ChannelRow(owner + 5, 1, "kick_9", null, "9", "CanalK") })!;
        var svc = new SoundStatsService(db, new SoundRankingService(db, NullLogger<SoundRankingService>.Instance));
        var lima = SoundStatsRules.Zone("America/Lima");
        var now = U(2026, 12, 24, 12);
        db.SoundBoardChannels.Add(new SoundBoardChannel { ChannelOwnerId = owner, Enabled = true, MigratedAt = now, CreatedAt = now, UpdatedAt = now, Settings = "{\"ranking\":{\"hidden\":[\"beto\"],\"size\":5}}" });
        void P(DateTime at, string platform, string via, string? id, string login, string name = "Uno", string status = "played", decimal? amount = null, string? cur = null, string? provider = null, long? ch = null, long? sound = null)
            => db.SoundBoardPlays.Add(new SoundBoardPlay { ChannelOwnerId = ch ?? owner, ButtonName = name, Platform = platform, Via = via, ViewerId = id, ViewerLogin = login, Status = status, Amount = amount, Currency = cur, Provider = provider, SoundId = sound, CreatedAt = at });
        P(U(2026, 12, 1, 3), "twitch", "reward", "1", "Ana");               // 30 de noviembre en Lima
        P(U(2026, 12, 10), "twitch", "reward", "1", "Ana"); P(U(2026, 12, 10), "kick", "command", "1", "Beto", "Dos");
        P(U(2026, 12, 11), "twitch", "command", "2", "Caro"); P(U(2026, 12, 11), "twitch", "command", "2", "Caro", status: "skipped");
        P(U(2026, 12, 11), "twitch", "test", "2", "Caro");
        P(U(2026, 12, 12), "web", "tip", null, "Dana", amount: 5m, cur: "USD", provider: "paypal");
        P(U(2026, 12, 12), "web", "tip", null, "Dana", amount: 7m, cur: "USD", provider: "mercadopago", status: "skipped"); // no sonó, pero pagó
        P(U(2026, 12, 12), "web", "tip", null, "Eli", amount: 3m, cur: "PEN");
        P(U(2026, 12, 12), "web", "tip", null, "Prueba", amount: 99m, cur: "USD", provider: "test");
        P(U(2025, 6, 1), "twitch", "reward", "9", "Vieja");
        db.SoundBoardBitsTransactions.Add(new SoundBoardBitsTransaction { TransactionId = key, ChannelOwnerId = owner, ChannelTwitchId = "1", ButtonId = 1, ButtonName = "Uno", ViewerId = "1", Sku = "x", Bits = 10, Status = "played", CreatedAt = U(2026, 12, 20), UpdatedAt = now });
        await db.SaveChangesAsync();

        string C(System.Collections.Generic.IEnumerable<StatsCount> l) => string.Join(",", l.Select(x => $"{x.Key}:{x.Count}"));
        string M(System.Collections.Generic.IEnumerable<StatsMoney> l) => string.Join(",", l.OrderBy(x => x.Currency).Select(x => $"{x.Amount:0.##}{x.Currency}"));
        var s = await svc.SummaryAsync(account, "month", lima, now, true);
        Assert.Equal((5, 3), (s.Played, s.People)); // el mismo id en Twitch y en Kick son dos personas
        Assert.Equal("twitch:2,web:2,kick:1", C(s.Platforms)); Assert.Equal("command:2,tip:2,reward:1", C(s.Ways)); Assert.Equal("Uno:4,Dos:1", C(s.Sounds));
        Assert.Equal("3PEN,12USD", M(s.Tips!));
        Assert.Equal((12, "2026-01:0", "2026-11:1,2026-12:5"), (s.Months.Count, C(s.Months.Take(1)), C(s.Months.TakeLast(2))));
        Assert.Null((await svc.SummaryAsync(account, "month", lima, now, false)).Tips);
        Assert.Equal(7, (await svc.SummaryAsync(account, "all", lima, now, false)).Played);
        var stream = await svc.SummaryAsync(account, "stream", lima, now, true);
        Assert.Equal((false, 0), (stream.Live, stream.Played));

        db.TipsConfigs.Add(new TipsConfig { UserId = owner, ChannelName = key, IsEnabled = true, Currency = "USD" });
        await db.SaveChangesAsync();
        var people = await svc.PeopleAsync(account, "month", lima, now, true);
        Assert.Equal("Ana:1,Caro:1", string.Join(",", people.Lists.Single().Rows.Select(r => $"{r.Name}:{r.Count}"))); // Beto está oculto
        Assert.Equal(("Dana", 5m), (people.Tips!.Single().Name, people.Tips!.Single().Amount));
        Assert.Null((await svc.PeopleAsync(account, "month", lima, now, false)).Tips);

        var y = await svc.IncomeAsync(owner, null, lima, now);
        Assert.Equal((2026, "2026,2025", 10, 12), (y.Year, string.Join(",", y.Years), y.Bits30, y.Months.Count));
        Assert.Equal("mercadopago=7USD,other=3PEN,paypal=5USD", string.Join(",", y.Last30.Select(x => $"{x.Provider}={M(x.Amounts)}")));
        Assert.Equal(("2026-12", 5, "3PEN,12USD", 10), (y.Months[11].Month, y.Months[11].Played, M(y.Months[11].Tips), y.Months[11].Bits));
        var before = await svc.IncomeAsync(owner, 2025, lima, now);
        Assert.Equal((2025, 1, 0), (before.Year, before.Months[4].Played, before.Months[5].Played)); // 1 de junio a las 0:00 UTC = 31 de mayo en Lima
        Assert.Equal(2026, (await svc.IncomeAsync(owner, 1990, lima, now)).Year);

        var mine = new SoundLibrarySound { Origin = "user", OwnerUserId = owner, FilePath = "/x/" + key, MediaType = "sound", Name = "Publicado", Visibility = "public", Status = "active", CreatedAt = now, UpdatedAt = now };
        db.SoundLibrarySounds.Add(mine); await db.SaveChangesAsync();
        P(now, "twitch", "reward", "1", "x", ch: other, sound: mine.Id); P(now, "twitch", "reward", "1", "x", ch: other + 1, sound: mine.Id); P(now, "twitch", "reward", "2", "x", ch: other, sound: mine.Id);
        P(now, "twitch", "reward", "2", "x", sound: mine.Id); // en su propio canal: no cuenta
        db.SoundLibraryFavorites.Add(new SoundLibraryFavorite { UserId = other, SoundId = mine.Id, CreatedAt = now });
        await db.SaveChangesAsync();
        Assert.Equal(new StatsAuthored(mine.Id, "Publicado", 3, 2, 1), Assert.Single(await svc.AuthoredAsync(account)));
    }
}
