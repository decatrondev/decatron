using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace Decatron.Attributes
{
    /// <summary>
    /// El canal sobre el que trabaja una petición del panel: el activo en la sesión (tras cambiar de canal), el del token o el propio.
    /// Los permisos y los controladores tienen que usar el mismo; si no, se comprueba un canal y se modifica otro.
    /// </summary>
    public static class ActiveChannel
    {
        public static long? UserId(ClaimsPrincipal user)
            => long.TryParse(user.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : null;

        public static long? OwnerId(HttpContext http)
        {
            if (long.TryParse(http.Session.GetString("ActiveChannelId"), out var active)) return active;
            if (long.TryParse(http.User.FindFirst("ChannelOwnerId")?.Value, out var claimed)) return claimed;
            return UserId(http.User);
        }
    }
}
