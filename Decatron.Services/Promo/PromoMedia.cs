using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Decatron.Core.Helpers;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Services.Promo
{
    /// <summary>
    /// La galería de medios de la cuenta (<c>timer_media_files</c>, la misma de Timer, Event Alerts y Sound Alerts) vista desde Promociones: con qué
    /// nombre de canal guarda los archivos y qué imágenes de ella usa una plantilla propia (<c>media:&lt;id&gt;</c>).
    /// </summary>
    public static class PromoMedia
    {
        /// <summary>Tipos de archivo de la galería que sirven como imagen de una plantilla.</summary>
        public static readonly string[] ImageTypes = { "image", "gif" };

        public sealed record Image(string Url, string Name);

        /// <summary>Mismo nombre de canal con el que la galería guarda los archivos de la cuenta (Twitch si lo hay, si no Kick).</summary>
        public static async Task<string?> ChannelNameAsync(DecatronDbContext db, long userId)
        {
            var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId);
            if (user == null) return null;
            var linked = user.AccountId != null ? await db.Users.Where(u => u.AccountId == user.AccountId).ToListAsync() : new List<Decatron.Core.Models.User> { user };
            var twitch = linked.FirstOrDefault(u => u.TwitchId != null);
            if (twitch != null) return twitch.Login?.ToLower();
            return linked.FirstOrDefault(u => u.KickUsername != null)?.KickUsername?.ToLower() ?? user.Login?.ToLower();
        }

        /// <summary>De estos ids, los que son imágenes de la galería de este canal.</summary>
        public static async Task<HashSet<int>> OwnedImageIdsAsync(DecatronDbContext db, string? channel, IReadOnlyCollection<int> ids)
        {
            if (string.IsNullOrEmpty(channel) || ids.Count == 0) return new HashSet<int>();
            return (await db.TimerMediaFiles.AsNoTracking().Where(f => ids.Contains(f.Id) && f.ChannelName == channel && ImageTypes.Contains(f.FileType)).Select(f => f.Id).ToListAsync()).ToHashSet();
        }

        /// <summary>Las imágenes de la galería de este canal con estos ids, como "media:&lt;id&gt;" → dirección pública. Las que ya no existen no aparecen (el overlay no las dibuja).</summary>
        public static async Task<Dictionary<string, Image>> ImagesAsync(DecatronDbContext db, string? channel, IReadOnlyCollection<int> ids)
        {
            var map = new Dictionary<string, Image>();
            if (string.IsNullOrEmpty(channel) || ids.Count == 0) return map;
            var rows = await db.TimerMediaFiles.AsNoTracking().Where(f => ids.Contains(f.Id) && f.ChannelName == channel && ImageTypes.Contains(f.FileType))
                .Select(f => new { f.Id, f.FilePath, f.OriginalFileName }).ToListAsync();
            foreach (var r in rows) map[$"media:{r.Id}"] = new Image(MediaPathHelpers.ToPublicPath(r.FilePath), r.OriginalFileName);
            return map;
        }
    }
}
