using Decatron.Core.Helpers;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Decatron.Controllers
{
    [ApiController]
    [Decatron.Core.Interfaces.RequiresModule("module.cmd_public")]
    public class PublicCommandsController : ControllerBase
    {
        private readonly DecatronDbContext _dbContext;
        private readonly ICommandStateService _commandStateService;
        private readonly ICommandTranslationService _commandTranslationService;
        private readonly Decatron.Services.SongRequest.SongRequestService _songs;
        private readonly ILogger<PublicCommandsController> _logger;
        private readonly PublicCommandListService _commandList;

        public PublicCommandsController(
            DecatronDbContext dbContext,
            ICommandStateService commandStateService,
            ICommandTranslationService commandTranslationService,
            Decatron.Services.SongRequest.SongRequestService songs,
            ILogger<PublicCommandsController> logger,
            PublicCommandListService commandList)
        {
            _commandList = commandList;
            _dbContext = dbContext;
            _commandStateService = commandStateService;
            _commandTranslationService = commandTranslationService;
            _songs = songs;
            _logger = logger;
        }

        private long GetUserId()
        {
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (long.TryParse(userIdClaim, out var userId))
                return userId;
            throw new UnauthorizedAccessException("User not found");
        }

        private long GetChannelOwnerId()
        {
            var sessionChannelId = HttpContext.Session.GetString("ActiveChannelId");
            if (!string.IsNullOrEmpty(sessionChannelId) && long.TryParse(sessionChannelId, out var sessionId))
                return sessionId;

            var channelOwnerIdClaim = User.FindFirst("ChannelOwnerId")?.Value;
            if (long.TryParse(channelOwnerIdClaim, out var channelOwnerId))
                return channelOwnerId;

            return GetUserId();
        }

        // ── Config (dashboard, autenticado) ─────────────────────────────────────

        [Authorize]
        [HttpGet("api/publiccommands/config")]
        [Decatron.Attributes.RequirePermission("commands")]
        public async Task<IActionResult> GetConfig()
        {
            try
            {
                var channelOwnerId = GetChannelOwnerId();
                var items = await BuildCommandListAsync(channelOwnerId, applyHiddenFilter: false);
                var channelInfo = await ChannelResolver.ResolveChannelInfoByIdAsync(_dbContext, channelOwnerId);
                return Ok(new { success = true, items, channel = channelInfo?.Login });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "🌐 [PublicCommands] Error obteniendo config");
                return StatusCode(500, new { success = false, message = "Error interno del servidor" });
            }
        }

        [Authorize]
        [HttpPost("api/publiccommands/config")]
        [Decatron.Attributes.RequirePermission("commands")]
        public async Task<IActionResult> SaveConfig([FromBody] List<PublicCommandOverrideDto> overrides)
        {
            try
            {
                var channelOwnerId = GetChannelOwnerId();

                var existing = await _dbContext.PublicCommandOverrides
                    .Where(o => o.UserId == channelOwnerId)
                    .ToListAsync();
                _dbContext.PublicCommandOverrides.RemoveRange(existing);

                // Solo persistimos overrides que difieren del default (oculto o con descripción pública)
                var toSave = overrides
                    .Where(o => o.Hidden || !string.IsNullOrWhiteSpace(o.PublicDescription))
                    .Select(o => new PublicCommandOverride
                    {
                        UserId = channelOwnerId,
                        Category = o.Category,
                        CommandKey = o.CommandKey,
                        Hidden = o.Hidden,
                        PublicDescription = string.IsNullOrWhiteSpace(o.PublicDescription) ? null : o.PublicDescription,
                        CreatedAt = DateTime.UtcNow,
                        UpdatedAt = DateTime.UtcNow,
                    });

                await _dbContext.PublicCommandOverrides.AddRangeAsync(toSave);
                await _dbContext.SaveChangesAsync();

                _logger.LogInformation("🌐 [PublicCommands] Overrides guardados para canal {ChannelOwnerId}", channelOwnerId);

                return Ok(new { success = true });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "🌐 [PublicCommands] Error guardando config");
                return StatusCode(500, new { success = false, message = "Error interno del servidor" });
            }
        }

        // ── Vista pública (sin auth) ─────────────────────────────────────────────

        [HttpGet("api/public/commands/{channel}")]
        public async Task<IActionResult> GetPublicCommands(string channel)
        {
            try
            {
                var channelInfo = await ChannelResolver.ResolveChannelInfoAsync(_dbContext, channel);
                if (channelInfo == null)
                    return NotFound(new { success = false, message = "Canal no encontrado" });

                var items = await BuildCommandListAsync(channelInfo.UserId, applyHiddenFilter: true);

                return Ok(new
                {
                    success = true,
                    channel = channelInfo.Login,
                    displayName = channelInfo.DisplayName,
                    items = items.Select(i => new
                    {
                        i.category,
                        i.name,
                        description = i.publicDescription ?? i.description,
                        i.restriction,
                    })
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "🌐 [PublicCommands] Error obteniendo vista pública para {Channel}", channel);
                return StatusCode(500, new { success = false, message = "Error interno del servidor" });
            }
        }

        // La lista la arma PublicCommandListService (también la usa el overlay de Promociones para {{commands}}).
        private Task<List<PublicCommandItemResult>> BuildCommandListAsync(long channelOwnerId, bool applyHiddenFilter) =>
            _commandList.BuildAsync(channelOwnerId, applyHiddenFilter);
    }

    public class PublicCommandOverrideDto
    {
        public string Category { get; set; } = "";
        public string CommandKey { get; set; } = "";
        public bool Hidden { get; set; }
        public string? PublicDescription { get; set; }
    }
}
