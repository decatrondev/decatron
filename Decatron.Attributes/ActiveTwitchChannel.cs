using Decatron.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Attributes
{
    /// <summary>Datos de Twitch del canal activo, para los módulos que guardan por id de Twitch (Sorteos y Metas).</summary>
    public static class ActiveTwitchChannel
    {
        /// <summary>
        /// Null si el canal no tiene Twitch. Estando en el canal de Kick propio se usa el Twitch de la misma cuenta;
        /// a quien solo tiene acceso delegado a ese Kick no se le abre el Twitch del dueño.
        /// </summary>
        public static async Task<(string TwitchId, string Login)?> ResolveAsync(DecatronDbContext db, HttpContext http)
        {
            var owner = ActiveChannel.OwnerId(http);
            var user = ActiveChannel.UserId(http.User);
            if (owner == null || user == null) return null;

            var rows = db.Users.AsNoTracking();
            var row = await rows.Where(u => u.Id == owner).Select(u => new { u.TwitchId, u.Login, u.AccountId }).FirstOrDefaultAsync();
            if (row == null) return null;
            if (!string.IsNullOrEmpty(row.TwitchId)) return (row.TwitchId, row.Login);
            if (row.AccountId == null) return null;

            var mine = owner == user || await rows.AnyAsync(u => u.Id == user && u.AccountId == row.AccountId);
            if (!mine) return null;
            var twitch = await rows.Where(u => u.AccountId == row.AccountId && u.TwitchId != null && u.TwitchId != "")
                .OrderBy(u => u.Id).Select(u => new { u.TwitchId, u.Login }).FirstOrDefaultAsync();
            return twitch == null ? null : (twitch.TwitchId!, twitch.Login);
        }
    }
}
