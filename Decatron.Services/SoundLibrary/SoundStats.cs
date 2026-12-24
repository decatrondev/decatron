using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.Accounts;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Services.SoundLibrary
{
    public sealed record StatsCount(string Key, int Count);
    public sealed record StatsMoney(string Currency, decimal Amount);
    public sealed record StatsMonth(string Month, int Played, List<StatsMoney> Tips, int Bits);
    public sealed record StatsSource(string Provider, List<StatsMoney> Amounts, int Count);
    public sealed record StatsAuthored(long Id, string Name, int Uses, int Channels, int Favorites);

    /// <summary>Live = false: período «este directo» sin directo en curso. Tips null = quien mira no puede ver montos.</summary>
    public sealed record StatsSummary(string Period, bool Live, int Played, int People, List<StatsMoney>? Tips, List<StatsCount> Platforms, List<StatsCount> Ways, List<StatsCount> Sounds, List<StatsCount> Months);
    public sealed record StatsIncome(int Year, List<int> Years, List<StatsSource> Last30, int Bits30, List<StatsMonth> Months);

    /// <summary>F9 — Reglas puras de las estadísticas.</summary>
    public static class SoundStatsRules
    {
        public const int TopSounds = 25, People = 50, IncomeDays = 30;
        private static readonly Regex Iana = new(@"^[A-Za-z0-9_+\-/]{1,64}$", RegexOptions.Compiled);

        /// <summary>La zona horaria del navegador (nombre IANA, el mismo que entiende Postgres), o UTC si no sirve.</summary>
        public static TimeZoneInfo Zone(string? tz) => tz != null && Iana.IsMatch(tz) && TimeZoneInfo.TryFindSystemTimeZoneById(tz, out var z) ? z : TimeZoneInfo.Utc;

        /// <summary>Una medianoche local en UTC (si ese día el reloj se la salta, la hora siguiente).</summary>
        public static DateTime ToUtc(DateTime local, TimeZoneInfo zone)
        {
            local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
            while (zone.IsInvalidTime(local)) local = local.AddMinutes(30);
            return TimeZoneInfo.ConvertTimeToUtc(local, zone);
        }

        /// <summary>Desde cuándo, en UTC: el lunes o el día 1 en la hora del streamer; null en «siempre».</summary>
        public static DateTime? From(string period, DateTime nowUtc, TimeZoneInfo zone)
        {
            var today = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc), zone);
            return SoundRankingRules.From(period, today) is DateTime local ? ToUtc(local, zone) : null;
        }

        /// <summary>Suma los usos de un botón aunque haya cambiado de nombre (queda el último); los de botones borrados van por nombre.</summary>
        public static List<StatsCount> Top(IEnumerable<(long? ButtonId, string Name, int Count, long LastId)> rows, int size) => rows
            .GroupBy(r => r.ButtonId is long id ? $"#{id}" : r.Name)
            .Select(g => new StatsCount(g.OrderByDescending(r => r.LastId).First().Name, g.Sum(r => r.Count)))
            .OrderByDescending(r => r.Count).ThenBy(r => r.Key, StringComparer.OrdinalIgnoreCase).Take(size).ToList();
    }

    /// <summary>
    /// F9 — Estadísticas del módulo para el streamer, sobre sound_board_plays. Cuentan los sonidos que se mandaron a OBS; las pruebas, la
    /// Rueda y la API no se registran, y los pagos de prueba (provider = test) no cuentan. Los ingresos cuentan la propina aunque el
    /// sonido no haya salido: el dinero llegó igual.
    /// </summary>
    public class SoundStatsService
    {
        private readonly DecatronDbContext _db;
        private readonly SoundRankingService _ranking;
        public SoundStatsService(DecatronDbContext db, SoundRankingService ranking) { _db = db; _ranking = ranking; }

        private static DateTime Raw(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Unspecified); // las columnas son timestamp sin zona, en UTC

        private IQueryable<SoundBoardPlay> Plays(long ownerId) => _db.SoundBoardPlays.AsNoTracking().Where(p => p.ChannelOwnerId == ownerId && p.Via != "test" && (p.Provider == null || p.Provider != "test"));

        public async Task<StatsSummary> SummaryAsync(AccountChannels account, string period, TimeZoneInfo zone, DateTime nowUtc, bool money)
        {
            var ownerId = account.Principal.UserId;
            var q = Plays(ownerId);
            var live = true;
            if (period == "stream")
            {
                // Cada plataforma desde que empezó su directo; las propinas, desde el primero de los dos
                var tw = account.HasTwitch ? await _ranking.LiveSinceAsync(account, "twitch") : null;
                var kc = account.HasKick ? await _ranking.LiveSinceAsync(account, "kick") : null;
                live = tw != null || kc != null;
                var never = new DateTime(9000, 1, 1);
                DateTime t = Raw(tw ?? never), k = Raw(kc ?? never), w = t < k ? t : k;
                q = q.Where(p => (p.Platform == "twitch" && p.CreatedAt >= t) || (p.Platform == "kick" && p.CreatedAt >= k) || (p.Platform == "web" && p.CreatedAt >= w));
            }
            else if (SoundStatsRules.From(period, nowUtc, zone) is DateTime from) { var f = Raw(from); q = q.Where(p => p.CreatedAt >= f); }

            var played = q.Where(p => p.Status == "played");
            var by = await played.GroupBy(p => new { p.Platform, p.Via }).Select(g => new { g.Key.Platform, g.Key.Via, N = g.Count() }).ToListAsync();
            var people = await played.Where(p => p.ViewerId != null && p.ViewerId != "").Select(p => new { p.Platform, p.ViewerId }).Distinct().CountAsync();
            var sounds = await played.GroupBy(p => new { p.ButtonId, p.ButtonName }).Select(g => new { g.Key.ButtonId, g.Key.ButtonName, N = g.Count(), Last = g.Max(p => p.Id) }).ToListAsync();
            var tips = !money ? null : await q.Where(p => p.Via == "tip" && p.Amount != null && p.Currency != null).GroupBy(p => p.Currency!).Select(g => new StatsMoney(g.Key, g.Sum(p => p.Amount!.Value))).ToListAsync();

            // Últimos 12 meses, siempre completos, en la hora del streamer
            var today = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc), zone);
            var first = new DateTime(today.Year, today.Month, 1).AddMonths(-11);
            var months = (await PlayedByMonthAsync(ownerId, SoundStatsRules.ToUtc(first, zone), nowUtc.AddDays(1), zone)).ToDictionary(m => m.Month, m => m.N);
            List<StatsCount> Group(Func<string, string, string> key) => by.GroupBy(x => key(x.Platform, x.Via)).Select(g => new StatsCount(g.Key, g.Sum(x => x.N))).OrderByDescending(x => x.Count).ThenBy(x => x.Key).ToList();
            return new(period, live, by.Sum(x => x.N), people, tips, Group((p, _) => p), Group((_, v) => v),
                SoundStatsRules.Top(sounds.Select(s => (s.ButtonId, s.ButtonName, s.N, s.Last)), SoundStatsRules.TopSounds),
                Enumerable.Range(0, 12).Select(i => $"{first.AddMonths(i):yyyy-MM}").Select(m => new StatsCount(m, months.GetValueOrDefault(m))).ToList());
        }

        /// <summary>Quiénes piden más y quiénes apoyaron más, con las mismas reglas que el ranking de la página (ocultos, propio canal y bots).</summary>
        public async Task<SoundRankingResult> PeopleAsync(AccountChannels account, string period, TimeZoneInfo zone, DateTime nowUtc, bool money)
        {
            var ownerId = account.Principal.UserId;
            var settings = BoardRankingSettings.Parse(await _db.SoundBoardChannels.AsNoTracking().Where(c => c.ChannelOwnerId == ownerId).Select(c => c.Settings).FirstOrDefaultAsync());
            var members = account.Members.Select(m => m.UserId).ToList();
            var currencies = !money ? new() : await _db.TipsConfigs.AsNoTracking().Where(c => members.Contains(c.UserId)).Select(c => new { c.UserId, c.Currency }).ToListAsync();
            var currency = (currencies.FirstOrDefault(c => c.UserId == ownerId) ?? currencies.FirstOrDefault())?.Currency;
            return await _ranking.GetAsync(account, settings with { Size = SoundStatsRules.People, Tips = money, TipAmounts = money }, period, currency, nowUtc,
                fromUtc: period == "stream" ? null : SoundStatsRules.From(period, nowUtc, zone));
        }

        public async Task<StatsIncome> IncomeAsync(long ownerId, int? year, TimeZoneInfo zone, DateTime nowUtc)
        {
            int LocalYear(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone).Year;
            var current = LocalYear(nowUtc);
            var oldest = await Plays(ownerId).MinAsync(p => (DateTime?)p.CreatedAt);
            var firstYear = Math.Min(current, oldest is DateTime o ? LocalYear(o) : current);
            var years = Enumerable.Range(firstYear, current - firstYear + 1).Reverse().ToList();
            var y = year is int wanted && years.Contains(wanted) ? wanted : current;

            var since = Raw(nowUtc.AddDays(-SoundStatsRules.IncomeDays));
            var tips = await Plays(ownerId).Where(p => p.Via == "tip" && p.Amount != null && p.Currency != null && p.CreatedAt >= since)
                .GroupBy(p => new { p.Provider, p.Currency }).Select(g => new { g.Key.Provider, g.Key.Currency, N = g.Count(), Sum = g.Sum(p => p.Amount!.Value) }).ToListAsync();
            var bits = await _db.SoundBoardBitsTransactions.AsNoTracking().Where(b => b.ChannelOwnerId == ownerId && b.CreatedAt >= since).SumAsync(b => (int?)b.Bits) ?? 0;

            DateTime a = SoundStatsRules.ToUtc(new DateTime(y, 1, 1), zone), z = SoundStatsRules.ToUtc(new DateTime(y + 1, 1, 1), zone);
            var played = (await PlayedByMonthAsync(ownerId, a, z, zone)).ToDictionary(m => m.Month, m => m.N);
            DateTime ra = Raw(a), rz = Raw(z);
            var money = await _db.Database.SqlQuery<MoneyRow>($"""
                SELECT to_char((created_at AT TIME ZONE 'UTC') AT TIME ZONE {zone.Id}, 'YYYY-MM') AS "Month", currency AS "Currency", sum(amount) AS "Sum" FROM sound_board_plays
                WHERE channel_owner_id = {ownerId} AND via = 'tip' AND amount IS NOT NULL AND currency IS NOT NULL AND provider IS DISTINCT FROM 'test' AND created_at >= {ra}::timestamp AND created_at < {rz}::timestamp GROUP BY 1, 2
                """).ToListAsync();
            var bitsBy = (await _db.Database.SqlQuery<MonthRow>($"""
                SELECT to_char((created_at AT TIME ZONE 'UTC') AT TIME ZONE {zone.Id}, 'YYYY-MM') AS "Month", sum(bits)::int AS "N" FROM sound_board_bits_transactions
                WHERE channel_owner_id = {ownerId} AND created_at >= {ra}::timestamp AND created_at < {rz}::timestamp GROUP BY 1
                """).ToListAsync()).ToDictionary(m => m.Month, m => m.N);

            var last = y == current ? TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc), zone).Month : 12;
            return new(y, years,
                tips.GroupBy(t => t.Provider ?? "other").Select(g => new StatsSource(g.Key, g.Select(t => new StatsMoney(t.Currency!, t.Sum)).OrderBy(m => m.Currency).ToList(), g.Sum(t => t.N))).OrderBy(s => s.Provider).ToList(),
                bits, Enumerable.Range(1, last).Select(m => $"{y}-{m:00}").Select(m => new StatsMonth(m, played.GetValueOrDefault(m),
                    money.Where(x => x.Month == m).Select(x => new StatsMoney(x.Currency, x.Sum)).OrderBy(x => x.Currency).ToList(), bitsBy.GetValueOrDefault(m))).ToList());
        }

        /// <summary>Los sonidos que la cuenta publicó y cuánto se usan en otros canales. Nunca dice en cuáles.</summary>
        public async Task<List<StatsAuthored>> AuthoredAsync(AccountChannels account)
        {
            var members = account.Members.Select(m => m.UserId).ToList();
            var mine = await _db.SoundLibrarySounds.AsNoTracking().Where(s => s.OwnerUserId != null && members.Contains(s.OwnerUserId.Value) && s.Visibility == "public" && s.Status != "removed")
                .Select(s => new { s.Id, s.Name }).ToListAsync();
            var ids = mine.Select(s => s.Id).ToList();
            var uses = await _db.SoundBoardPlays.AsNoTracking().Where(p => p.SoundId != null && ids.Contains(p.SoundId.Value) && p.Status == "played" && !members.Contains(p.ChannelOwnerId))
                .GroupBy(p => p.SoundId!.Value).Select(g => new { g.Key, N = g.Count(), Channels = g.Select(p => p.ChannelOwnerId).Distinct().Count() }).ToDictionaryAsync(g => g.Key);
            var favs = await _db.SoundLibraryFavorites.AsNoTracking().Where(f => ids.Contains(f.SoundId) && !members.Contains(f.UserId)).GroupBy(f => f.SoundId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.N);
            return mine.Select(s => new StatsAuthored(s.Id, s.Name, uses.GetValueOrDefault(s.Id)?.N ?? 0, uses.GetValueOrDefault(s.Id)?.Channels ?? 0, favs.GetValueOrDefault(s.Id)))
                .OrderByDescending(s => s.Uses).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private sealed class MonthRow { public string Month { get; set; } = ""; public int N { get; set; } }
        private sealed class MoneyRow { public string Month { get; set; } = ""; public string Currency { get; set; } = ""; public decimal Sum { get; set; } }

        private Task<List<MonthRow>> PlayedByMonthAsync(long ownerId, DateTime fromUtc, DateTime toUtc, TimeZoneInfo zone)
        {
            DateTime a = Raw(fromUtc), z = Raw(toUtc);
            return _db.Database.SqlQuery<MonthRow>($"""
                SELECT to_char((created_at AT TIME ZONE 'UTC') AT TIME ZONE {zone.Id}, 'YYYY-MM') AS "Month", count(*)::int AS "N" FROM sound_board_plays
                WHERE channel_owner_id = {ownerId} AND status = 'played' AND via <> 'test' AND provider IS DISTINCT FROM 'test' AND created_at >= {a}::timestamp AND created_at < {z}::timestamp GROUP BY 1
                """).ToListAsync();
        }
    }
}
