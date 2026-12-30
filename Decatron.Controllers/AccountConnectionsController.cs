using Decatron.Attributes;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Core.Settings;
using Decatron.Services.Accounts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Decatron.Controllers
{
    /// <summary>
    /// «Mis cuentas»: las plataformas de la persona con la sesión iniciada. Siempre sobre su propia cuenta (nunca sobre el canal que administra),
    /// por eso no lleva RequirePermission.
    /// </summary>
    [Authorize]
    [ApiController]
    [Route("api/me/connections")]
    public class AccountConnectionsController : ControllerBase
    {
        private readonly AccountLinker _linker;
        private readonly IAuthService _auth;
        private readonly KickAccounts _kick;
        private readonly TwitchChannelStarter _twitch;
        private readonly IMemoryCache _cache;
        private readonly JwtSettings _jwt;

        public AccountConnectionsController(AccountLinker linker, IAuthService auth, KickAccounts kick, TwitchChannelStarter twitch, IMemoryCache cache, IOptions<JwtSettings> jwt)
        {
            _linker = linker;
            _auth = auth;
            _kick = kick;
            _twitch = twitch;
            _cache = cache;
            _jwt = jwt.Value;
        }

        [HttpGet]
        public Task<IActionResult> List() => Run(async me => Ok(new { connections = await _linker.ListAsync(me), canConnect = (TenantAmbient.Current ?? 1) == 1 }));

        /// <summary>Qué se va a juntar. No cambia nada.</summary>
        [HttpGet("pending/{code}")]
        public Task<IActionResult> Preview(string code) => Run(async me => Ok(await _linker.PreviewAsync(me, Pending(code, me, false).Identity)));

        [HttpPost("pending/{code}")]
        public Task<IActionResult> Confirm(string code) => Run(async me =>
        {
            var identity = Pending(code, me, true).Identity;
            await _linker.CheckAsync(me, identity);
            if (identity.Platform == "twitch")
                _twitch.Start(await _auth.AuthenticateUserAsync(identity.Twitch!, identity.TwitchToken!, Request.Headers.AcceptLanguage.ToString()));
            else if (identity.Platform == "kick")
                await _kick.SignInAsync(identity);
            return Session(await _linker.ConnectAsync(me, identity));
        });

        [HttpDelete("{platform}")]
        public Task<IActionResult> Disconnect(string platform) => Run(async me => Session(await _linker.DisconnectAsync(me, platform)));

        private PendingConnection Pending(string code, long me, bool consume)
            => ConnectFlow.Get(_cache, code, me, consume) ?? throw new AccountLinkException("expired");

        /// <summary>Token nuevo: la sesión puede pasar a otra fila de la misma persona y las plataformas que lleva dentro cambiaron.</summary>
        private IActionResult Session(User user)
        {
            HttpContext.Session.Remove("ActiveChannelId");
            return Ok(new { success = true, token = SessionTokens.Create(user, _jwt) });
        }

        private async Task<IActionResult> Run(Func<long, Task<IActionResult>> action)
        {
            if (ActiveChannel.UserId(User) is not { } me) return Unauthorized();
            try { return await action(me); }
            catch (AccountLinkException ex)
            {
                return StatusCode(ex.Code == "expired" ? StatusCodes.Status410Gone : StatusCodes.Status409Conflict, new { success = false, code = ex.Code, detail = ex.Detail });
            }
        }
    }
}
