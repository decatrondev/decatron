using Decatron.Controllers.Extensions;
using Decatron.Core.Helpers;
using Decatron.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Controllers
{
    /// <summary>¿El canal que se administra perdió el permiso de Twitch? Alimenta el aviso del inicio del panel.</summary>
    [ApiController]
    [Route("api/twitch-login")]
    [Authorize]
    public class TwitchLoginController : ControllerBase
    {
        private readonly DecatronDbContext _db;
        private readonly ILogger<TwitchLoginController> _logger;

        public TwitchLoginController(DecatronDbContext db, ILogger<TwitchLoginController> logger) { _db = db; _logger = logger; }

        [HttpGet("status")]
        public async Task<IActionResult> Status()
        {
            try
            {
                var ownerId = this.GetChannelOwnerId();
                var row = await _db.Users.AsNoTracking().Where(u => u.Id == ownerId && u.IsActive).Select(u => new { u.TwitchId, u.RefreshToken }).FirstOrDefaultAsync();
                var needsLogin = row != null && !string.IsNullOrEmpty(row.TwitchId) && RejectedRefreshTokens.Contains(RejectedRefreshTokens.UserKey(ownerId), row.RefreshToken);
                return Ok(new { success = true, needsLogin, isOwner = this.GetAuthenticatedUserId() == ownerId });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[TwitchLogin] Error consultando el permiso de Twitch");
                return StatusCode(500, new { success = false });
            }
        }
    }
}
