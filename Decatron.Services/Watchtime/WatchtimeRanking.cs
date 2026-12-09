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
    /// El ranking histórico de un canal, igual para el chat y para el panel: sin el propio canal ni los bots que no cuentan.
    /// Plan: .dev/plans/watchtime/PLAN.md (F4).
    /// </summary>
    public static class WatchtimeRanking
    {
        public sealed record Row(string Username, long Seconds, DateTime LastSeenAt, int Position);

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
                .Select(w => new { w.Username, w.TotalSeconds, w.LastSeenAt, Ahead = all.Count(o => o.TotalSeconds > w.TotalSeconds) })
                .ToListAsync();
            return (rows.Select(r => new Row(r.Username, r.TotalSeconds, DateTime.SpecifyKind(r.LastSeenAt, DateTimeKind.Utc), r.Ahead + 1)).ToList(), total);
        }
    }
}
