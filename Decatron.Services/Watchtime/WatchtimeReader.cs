using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Decatron.Core.Interfaces;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Services.Watchtime
{
    /// <summary>
    /// Los minutos de una persona para sorteos y rueda: total del canal o solo el directo actual.
    /// Plan: .dev/plans/watchtime/PLAN.md (F5).
    /// </summary>
    public static class WatchtimeReader
    {
        public const string Stream = "stream";

        /// <summary>"stream" o "total" según la opción; sin elegir (o con otra cosa), lo que diga <paramref name="streamByDefault"/>.</summary>
        public static bool IsStream(JsonElement settings, string key, bool streamByDefault = false)
        {
            var value = settings.ValueKind == JsonValueKind.Object && settings.TryGetProperty(key, out var v)
                && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            return streamByDefault ? value != "total" : value == Stream;
        }

        public static async Task<int> MinutesAsync(DecatronDbContext db, string channelTwitchId, string userTwitchId, bool stream)
        {
            long seconds;
            if (!stream)
            {
                seconds = await db.WatchtimeTotals.AsNoTracking()
                    .Where(w => w.Platform == "twitch" && w.ChannelId == channelTwitchId && w.UserId == userTwitchId)
                    .Select(w => (long?)w.TotalSeconds).FirstOrDefaultAsync() ?? 0;
            }
            else
            {
                var streamId = WatchtimeTickService.CurrentStreamId(TenantAmbient.Current ?? 1, channelTwitchId);
                if (streamId == null)
                {
                    // Recién reiniciado el bot todavía no hay tick: vale el directo que se contó hace instantes
                    var since = DateTime.UtcNow.AddMinutes(-5);
                    streamId = await db.WatchtimeStreams.AsNoTracking()
                        .Where(w => w.Platform == "twitch" && w.ChannelId == channelTwitchId && w.LastSeenAt > since)
                        .OrderByDescending(w => w.LastSeenAt).Select(w => w.StreamId).FirstOrDefaultAsync();
                }
                if (streamId == null) return 0;
                seconds = await db.WatchtimeStreams.AsNoTracking()
                    .Where(w => w.Platform == "twitch" && w.ChannelId == channelTwitchId && w.StreamId == streamId && w.UserId == userTwitchId)
                    .Select(w => (long?)w.Seconds).FirstOrDefaultAsync() ?? 0;
            }
            return (int)Math.Min(seconds / 60, int.MaxValue);
        }

        /// <summary>Id de Twitch de un nombre en el canal. Un nombre puede haber sido de varias personas: vale la última vista.</summary>
        public static Task<string?> FindUserIdAsync(DecatronDbContext db, string channelTwitchId, string login)
            => db.WatchtimeTotals.AsNoTracking()
                .Where(w => w.Platform == "twitch" && w.ChannelId == channelTwitchId && w.Username.ToLower() == login)
                .OrderByDescending(w => w.LastSeenAt).Select(w => (string?)w.UserId).FirstOrDefaultAsync();
    }
}
