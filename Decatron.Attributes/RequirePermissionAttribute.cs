using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Decatron.Services;

namespace Decatron.Attributes
{
    /// <summary>
    /// Exige un nivel de acceso en el canal ACTIVO de la petición (ActiveChannel) antes de ejecutar una acción.
    /// Se puede poner en la clase o en la acción; si está en ambas, se exigen las dos.
    /// </summary>
    public class RequirePermissionAttribute : Attribute, IAsyncAuthorizationFilter
    {
        private readonly string _section;
        private readonly string? _specificLevel;

        public RequirePermissionAttribute(string section, string? specificLevel = null)
        {
            _section = section;
            _specificLevel = specificLevel;
        }

        public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
        {
            // Puesto en la clase, no afecta a las acciones públicas (overlays y similares)
            if (context.Result != null || context.ActionDescriptor.EndpointMetadata?.Any(m => m is IAllowAnonymous) == true) return;

            // Verificar si el usuario está autenticado
            if (!context.HttpContext.User.Identity?.IsAuthenticated ?? true)
            {
                context.Result = new UnauthorizedResult();
                return;
            }

            // Obtener servicios
            var permissionService = context.HttpContext.RequestServices.GetService<IPermissionService>();
            if (permissionService == null)
            {
                context.Result = new StatusCodeResult(500);
                return;
            }

            try
            {
                var user = ActiveChannel.UserId(context.HttpContext.User);
                var owner = ActiveChannel.OwnerId(context.HttpContext);
                if (user == null || owner == null)
                {
                    context.Result = new UnauthorizedResult();
                    return;
                }
                var userId = user.Value;
                var channelOwnerId = owner.Value;

                // Verificar permisos
                bool hasAccess;
                if (!string.IsNullOrEmpty(_specificLevel))
                {
                    hasAccess = await permissionService.HasPermissionLevelAsync(userId, channelOwnerId, _specificLevel);
                }
                else
                {
                    hasAccess = await permissionService.CanAccessAsync(userId, channelOwnerId, _section);
                }

                if (!hasAccess)
                {
                    context.Result = new ForbidResult();
                    return;
                }
            }
            catch (Exception)
            {
                context.Result = new StatusCodeResult(500);
                return;
            }
        }
    }
}