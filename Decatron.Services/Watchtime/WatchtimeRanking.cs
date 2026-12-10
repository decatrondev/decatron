using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Services.Watchtime
{
    /// <summary>
    /// El ranking de un canal, igual para el chat, el panel y la página pública: sin el propio canal ni los bots que no cuentan.
    /// Plan: .dev/plans/watchtime/PLAN.md (F4 y F6).
    /// </summary>
    public static class WatchtimeRanking
    {
        public sealed record Row(string Username, long Seconds, DateTime LastSeenAt, int Position, string UserId);

        /// <summary>Filas de watchtime_streams que suman en el mes pero no son un directo: correcciones a mano y chat recuperado.</summary>
        public const string AdjustPrefix = "adjust-", RecoveredPrefix = "chat-";

        /// <summary>Logins en minúsculas que no entran al ranking: el canal y los bots que no cuentan.</summary>
        public static async Task<List<string>> ExcludedLoginsAsync(IBotListService? botList, long channelUserId, string channelLogin)
        {
            var excluded = new HashSet<string> { (channelLogin ?? "").ToLowerInvariant() };
            if (botList != null)
                foreach (var kv in await botList.GetChannelBotsAsync(channelUserId))
                    if (kv.Value.SkipCounting && kv.Key.StartsWith("twitch:")) excluded.Add(kv.Key["twitch:".Length..].ToLowerInvariant());
            return excluded.ToList();
        }

        public static IQueryable<WatchtimeTotal> Query(DecatronDbContext db, string channelId, List<string> excluded)
            => db.WatchtimeTotals.AsNoTracking()
                .Where(w => w.Platform == "twitch" && w.ChannelId == channelId && w.UserId != channelId
                            && w.TotalSeconds > 0 && !excluded.Contains(w.Username.ToLower()));

        /// <summary>Puesto: cuántas personas del ranking tienen más tiempo, más uno.</summary>
        public static async Task<int> PositionAsync(DecatronDbContext db, string channelId, List<string> excluded, long seconds)
            => await Query(db, channelId, excluded).CountAsync(w => w.TotalSeconds > seconds) + 1;

        /// <summary>Una página del ranking. El puesto es el del ranking completo aunque se busque por nombre.</summary>
        public static async Task<(List<Row> Rows, int Total)> PageAsync(DecatronDbContext db, string channelId, List<string> excluded,
            string? search, int page, int pageSize)
        {
            var all = Query(db, channelId, excluded);
            var q = all;
            var s = (search ?? "").Trim().TrimStart('@').ToLowerInvariant();
            if (s.Length > 0) q = q.Where(w => w.Username.ToLower().Contains(s));

            var total = await q.CountAsync();
            var rows = await q.OrderByDescending(w => w.TotalSeconds).ThenBy(w => w.Id)
                .Skip((page - 1) * pageSize).Take(pageSize)
                .Select(w => new { w.UserId, w.Username, w.TotalSeconds, w.LastSeenAt, Ahead = all.Count(o => o.TotalSeconds > w.TotalSeconds) })
                .ToListAsync();
            return (rows.Select(r => new Row(r.Username, r.TotalSeconds, DateTime.SpecifyKind(r.LastSeenAt, DateTimeKind.Utc), r.Ahead + 1, r.UserId)).ToList(), total);
        }

        /// <summary>Un ranking completo. From: desde cuándo cuenta (inicio del mes o del directo, en UTC); null en el histórico o sin directos.</summary>
        public sealed record Board(List<BoardRow> Rows, DateTime? From);
        public sealed record BoardRow(string Username, long Seconds, int Position, long TotalSeconds); // TotalSeconds: el histórico, de ahí sale el rango

        /// <summary>
        /// El ranking entero de una vista: total (histórico), month (directos que empezaron en el mes de <paramref name="nowUtc"/>)
        /// o stream (<paramref name="liveStreamId"/> o, si el canal no está en vivo, su último directo). En los empates, mismo puesto.
        /// </summary>
        public static async Task<Board> BoardAsync(DecatronDbContext db, string channelId, List<string> excluded, string view, string? liveStreamId, DateTime nowUtc)
        {
            var people = Query(db, channelId, excluded);
            var streams = db.WatchtimeStreams.AsNoTracking().Where(w => w.Platform == "twitch" && w.ChannelId == channelId);
            DateTime? from = null;
            List<(string Name, long Seconds, long Total)> list;

            if (view is "month" or "stream")
            {
                if (view == "month")
                {
                    // Columnas "timestamp without time zone": fechas sin zona, siempre en UTC
                    var start = new DateTime(nowUtc.Year, nowUtc.Month, 1);
                    var end = start.AddMonths(1);
                    streams = streams.Where(w => w.StreamStartedAt >= start && w.StreamStartedAt < end);
                    from = start;
                }
                else
                {
                    var current = await streams.Where(w => liveStreamId == null
                            ? !w.StreamId.StartsWith(AdjustPrefix) && !w.StreamId.StartsWith(RecoveredPrefix) : w.StreamId == liveStreamId)
                        .OrderByDescending(w => w.StreamStartedAt).Select(w => new { w.StreamId, w.StreamStartedAt }).FirstOrDefaultAsync();
                    if (current == null) return new Board(new List<BoardRow>(), null);
                    streams = streams.Where(w => w.StreamId == current.StreamId);
                    from = current.StreamStartedAt;
                }
                // Por persona, no por nombre: quien se cambió el nombre sale una vez y con el de hoy
                var sums = streams.GroupBy(w => w.UserId).Select(g => new { UserId = g.Key, Seconds = g.Sum(x => (long)x.Seconds) });
                list = (await sums.Join(people, s => s.UserId, p => p.UserId, (s, p) => new { p.Username, s.Seconds, p.TotalSeconds }).ToListAsync())
                    .Where(x => x.Seconds > 0).Select(x => (x.Username, x.Seconds, x.TotalSeconds)).ToList();
            }
            else
            {
                list = (await people.Select(p => new { p.Username, p.TotalSeconds }).ToListAsync()).Select(x => (x.Username, x.TotalSeconds, x.TotalSeconds)).ToList();
            }

            var rows = new List<BoardRow>(list.Count);
            foreach (var (name, seconds, historic) in list.OrderByDescending(x => x.Seconds).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
                rows.Add(new BoardRow(name, seconds, rows.Count > 0 && rows[^1].Seconds == seconds ? rows[^1].Position : rows.Count + 1, historic));
            return new Board(rows, from == null ? null : DateTime.SpecifyKind(from.Value, DateTimeKind.Utc));
        }

        /// <summary>Una página de un ranking ya armado, con buscador por nombre; cada quien conserva su puesto.</summary>
        public static (List<BoardRow> Rows, int Total) Slice(List<BoardRow> rows, string? search, int page, int pageSize)
        {
            var s = (search ?? "").Trim().TrimStart('@');
            var found = s.Length == 0 ? rows : rows.Where(r => r.Username.Contains(s, StringComparison.OrdinalIgnoreCase)).ToList();
            return (found.Skip((page - 1) * pageSize).Take(pageSize).ToList(), found.Count);
        }
    }
}
