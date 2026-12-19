using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Decatron.Core.Helpers;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Services.SoundLibrary
{
    /// <summary>
    /// Lo mínimo de la galería de siempre (TimerMediaController) que necesita la biblioteca para guardar un archivo nuevo
    /// (importado de un clip) con el mismo nombre de carpeta y la misma cuota. Es una copia a propósito: el controlador de la
    /// galería no se toca (lo usan el Timer y otros módulos).
    /// </summary>
    public static class SoundLibraryGallery
    {
        public const string Category = "sound-alerts";

        /// <summary>
        /// Nombre bajo el que se guarda la media de la cuenta: uno solo por persona, el login de Twitch si lo tiene;
        /// si no, el usuario de Kick. Mismo criterio que TimerMediaController.GetChannelUsernameAsync.
        /// </summary>
        public static async Task<string?> ChannelNameAsync(DecatronDbContext db, long rowId)
        {
            var user = await db.Users.FirstOrDefaultAsync(u => u.Id == rowId);
            if (user == null) return null;
            var linked = user.AccountId != null
                ? await db.Users.Where(u => u.AccountId == user.AccountId).ToListAsync()
                : new List<Decatron.Core.Models.User> { user };
            var twitch = linked.FirstOrDefault(u => u.TwitchId != null);
            if (twitch != null) return twitch.Login?.ToLower();
            var kick = linked.FirstOrDefault(u => u.KickUsername != null);
            if (kick != null) return kick.KickUsername?.ToLower();
            return user.Login?.ToLower();
        }

        /// <summary>Carpeta de la galería: ClientApp/public/timerextensible/{nombre}/sound-alerts.</summary>
        public static string FolderPath(string contentRoot, string channelName)
            => Path.Combine(contentRoot, "ClientApp", "public", "timerextensible", channelName, Category);

        /// <summary>URL pública del archivo de la galería.</summary>
        public static string PublicUrl(string channelName, string fileName) => $"/timerextensible/{channelName}/{Category}/{fileName}";

        /// <summary>Si caben <paramref name="bytes"/> más en la cuota de espacio del plan de la cuenta (la misma de la galería).</summary>
        public static async Task<bool> FitsQuotaAsync(DecatronDbContext db, long rowId, string channelName, long bytes)
        {
            var tier = await TierResolver.GetEffectiveTierAsync(db, rowId);
            var limit = await TierResolver.GetStorageBytesLimitAsync(db, tier);
            if (limit == TierResolver.Unlimited) return true;
            var used = await db.TimerMediaFiles.Where(f => f.ChannelName == channelName).SumAsync(f => (long?)f.FileSize) ?? 0;
            return used + bytes <= limit;
        }
    }
}
