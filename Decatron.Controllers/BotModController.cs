using System.Collections.Concurrent;
using Decatron.Controllers.Extensions;
using Decatron.Core.Interfaces;
using Decatron.Data;
using Decatron.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Controllers
{
    /// <summary>
    /// «Darle moderador al bot» desde el inicio del panel, con el token del streamer. Solo el bot y solo en el canal que se está
    /// administrando: no recibe a quién ni dónde.
    /// </summary>
    [ApiController]
    [Route("api/bot-mod")]
    [Authorize]
    public class BotModController : ControllerBase
    {
        // El id de Twitch del bot no cambia: se pregunta una vez por nombre de bot
        private static readonly ConcurrentDictionary<string, string> _botIds = new();

        private readonly DecatronDbContext _db;
        private readonly TwitchApiService _twitch;
        private readonly ICredentialProvider _credentials;
        private readonly IPermissionService _permissions;
        private readonly ILogger<BotModController> _logger;

        public BotModController(DecatronDbContext db, TwitchApiService twitch, ICredentialProvider credentials, IPermissionService permissions, ILogger<BotModController> logger)
        {
            _db = db;
            _twitch = twitch;
            _credentials = credentials;
            _permissions = permissions;
            _logger = logger;
        }

        private async Task<string?> BotIdAsync()
        {
            var login = (_credentials.GetTwitchBotUsername() ?? "").ToLowerInvariant();
            if (login.Length == 0) return null;
            if (_botIds.TryGetValue(login, out var known)) return known;
            var data = await _twitch.GetUserByLoginAsync(login);
            if (data == null || string.IsNullOrEmpty(data.id)) return null;
            return _botIds[login] = data.id;
        }

        private Task<string?> ChannelTwitchIdAsync(long ownerId) =>
            _db.Users.AsNoTracking().Where(u => u.Id == ownerId && u.IsActive).Select(u => u.TwitchId).FirstOrDefaultAsync();

        /// <summary>Si el bot es moderador del canal: mod, not_mod, unknown (Twitch no lo confirmó) o unavailable (sin Twitch).</summary>
        [HttpGet]
        public async Task<IActionResult> Get()
        {
            try
            {
                var userId = this.GetAuthenticatedUserId();
                var ownerId = this.GetChannelOwnerId();
                var canManage = await _permissions.HasPermissionLevelAsync(userId, ownerId, "control_total");
                var isOwner = userId == ownerId;

                var twitchId = await ChannelTwitchIdAsync(ownerId);
                var state = BotModRules.Unavailable;
                if (!string.IsNullOrEmpty(twitchId))
                {
                    var botId = await BotIdAsync();
                    if (botId == null) state = BotModRules.Unknown;
                    else if (botId != twitchId) state = BotModRules.State(await _twitch.GetModeratorsAmongAsync(twitchId, new[] { botId }), botId);
                }
                return Ok(new { success = true, state, canManage, isOwner, channelId = ownerId, bot = _credentials.GetTwitchBotUsername() });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[BotMod] Error consultando si el bot es moderador");
                return StatusCode(500, new { success = false });
            }
        }

        /// <summary>Da moderador al bot en el canal. Lo puede pedir el dueño o quien tenga control total.</summary>
        [HttpPost]
        public async Task<IActionResult> Give()
        {
            try
            {
                var userId = this.GetAuthenticatedUserId();
                var ownerId = this.GetChannelOwnerId();
                if (!await _permissions.HasPermissionLevelAsync(userId, ownerId, "control_total"))
                    return StatusCode(403, new { success = false });

                var twitchId = await ChannelTwitchIdAsync(ownerId);
                if (string.IsNullOrEmpty(twitchId)) return NotFound(new { success = false });
                var botId = await BotIdAsync();
                if (botId == null) return Ok(new { success = true, result = "failed" });
                if (botId == twitchId) return BadRequest(new { success = false });

                var result = BotModRules.Outcome(await _twitch.SetModeratorAsync(twitchId, botId, true));
                _logger.LogInformation("[BotMod] El usuario {User} pidió moderador para el bot en el canal {Channel}: {Result}", userId, ownerId, result);
                return Ok(new { success = true, result });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[BotMod] Error dando moderador al bot");
                return StatusCode(500, new { success = false });
            }
        }
    }
}
