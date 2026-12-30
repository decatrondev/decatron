using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services;
using Decatron.Services.Watchtime;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Decatron.Controllers
{
    [ApiController]
    [Route("api/watchtime")]
    [Authorize]
    [Decatron.Core.Interfaces.RequiresModule("module.cmd_watchtime")]
    [Decatron.Attributes.RequirePermission("commands")]
    public class WatchtimeController : ControllerBase
    {
        private readonly DecatronDbContext _dbContext;
        private readonly ILogger<WatchtimeController> _logger;
        private readonly TwitchApiService _twitch;
        private readonly IBotListService _botList;
        private readonly WatchtimeAdjuster _adjuster;
        private readonly IPermissionService _permissions;

        private const int RankingPageSize = 25;
        private const int MaxMessageLength = 500;

        public WatchtimeController(DecatronDbContext dbContext, ILogger<WatchtimeController> logger, TwitchApiService twitch, IBotListService botList,
            WatchtimeAdjuster adjuster, IPermissionService permissions)
        {
            _dbContext = dbContext;
            _twitch = twitch;
            _botList = botList;
            _adjuster = adjuster;
            _permissions = permissions;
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

        [HttpGet("config")]
        public async Task<IActionResult> GetConfiguration()
        {
            try
            {
                var channelOwnerId = GetChannelOwnerId();

                var config = await _dbContext.WatchtimeCommandConfigs
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.UserId == channelOwnerId);

                config ??= new WatchtimeCommandConfig();

                return Ok(new
                {
                    success = true,
                    config = ToDto(config, await LanguageAsync(channelOwnerId)),
                    channel = await LoginAsync(channelOwnerId)
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "⏱️ [Watchtime] Error obteniendo configuración");
                return StatusCode(500, new { success = false, message = "Error interno del servidor" });
            }
        }

        [HttpPost("config")]
        public async Task<IActionResult> SaveConfiguration([FromBody] WatchtimeConfigDto request)
        {
            try
            {
                var channelOwnerId = GetChannelOwnerId();

                if (request.CooldownGlobal < 0 || request.CooldownUser < 0)
                {
                    return BadRequest(new { success = false, message = "Los cooldowns no pueden ser negativos" });
                }

                if (request.MinMinutesToRespond < 0)
                {
                    return BadRequest(new { success = false, message = "El tiempo mínimo no puede ser negativo" });
                }

                var validPermissions = new[] { "everyone", "subscriber", "vip", "moderator", "lead_moderator", "broadcaster" };
                if (!validPermissions.Contains(request.Permission))
                {
                    return BadRequest(new { success = false, message = "Nivel de permiso inválido" });
                }

                var validFormats = new[] { "minutes", "hours_minutes", "full" };
                if (!validFormats.Contains(request.TimeFormat))
                {
                    return BadRequest(new { success = false, message = "Formato de tiempo inválido" });
                }

                if (string.IsNullOrWhiteSpace(request.CommandName) || request.CommandName.Trim().Length > 50)
                {
                    return BadRequest(new { success = false, message = "El nombre del comando debe tener entre 1 y 50 caracteres" });
                }

                var texts = new[]
                {
                    request.CustomMessage, request.FirstTimeMessage, request.NotEnoughTimeMessage, request.OfflineMessage,
                    request.TopMessage, request.TopEmptyMessage, request.OtherMessage, request.NotFoundMessage,
                };
                if (texts.Any(m => m?.Length > MaxMessageLength))
                {
                    return BadRequest(new { success = false, message = $"Un mensaje no puede pasar de {MaxMessageLength} caracteres" });
                }

                if (request.Milestones != null && (request.Milestones.Count > WatchtimeMilestones.MaxCount
                    || request.Milestones.Any(m => m == null || m.Hours < 1 || m.Hours > WatchtimeMilestones.MaxHours || m.Message?.Length > MaxMessageLength)
                    || request.Milestones.Select(m => m.Hours).Distinct().Count() != request.Milestones.Count))
                    return BadRequest(new { success = false, message = "La lista de hitos no es válida" });
                if (request.MilestoneEveryHours is < 0 or > WatchtimeMilestones.MaxHours || request.MilestoneMessage?.Length > MaxMessageLength)
                    return BadRequest(new { success = false, message = "Los ajustes de hitos no son válidos" });

                if (request.Ranks != null && (request.Ranks.Count > WatchtimeRanks.MaxCount
                    || request.Ranks.Any(r => r == null || r.Hours < 0 || r.Hours > WatchtimeRanks.MaxHours || string.IsNullOrWhiteSpace(r.Name) || r.Name.Trim().Length > WatchtimeRanks.MaxName)
                    || request.Ranks.Select(r => r.Hours).Distinct().Count() != request.Ranks.Count))
                    return BadRequest(new { success = false, message = "La lista de rangos no es válida" });

                // Un mensaje encendido y vacío no respondería nada en el chat
                if (string.IsNullOrWhiteSpace(request.CustomMessage)
                    || (request.UseFirstTimeMessage && string.IsNullOrWhiteSpace(request.FirstTimeMessage))
                    || (request.UseNotEnoughTimeMessage && string.IsNullOrWhiteSpace(request.NotEnoughTimeMessage))
                    || (request.UseOfflineMessage && string.IsNullOrWhiteSpace(request.OfflineMessage)))
                {
                    return BadRequest(new { success = false, message = "Un mensaje activado no puede quedar vacío" });
                }

                var config = await _dbContext.WatchtimeCommandConfigs
                    .FirstOrDefaultAsync(c => c.UserId == channelOwnerId);

                if (config == null)
                {
                    config = new WatchtimeCommandConfig { UserId = channelOwnerId, CreatedAt = DateTime.UtcNow };
                    _dbContext.WatchtimeCommandConfigs.Add(config);
                }

                config.Enabled = request.Enabled;
                config.CommandName = request.CommandName.Trim();
                config.CooldownGlobal = request.CooldownGlobal;
                config.CooldownUser = request.CooldownUser;
                config.Permission = request.Permission;
                config.TrackLurkers = request.TrackLurkers;
                config.MinMinutesToRespond = request.MinMinutesToRespond;
                config.TimeFormat = request.TimeFormat;
                config.ShowPosition = request.ShowPosition;
                config.OnlyWhenLive = request.OnlyWhenLive;
                config.CustomMessage = request.CustomMessage;
                config.UseFirstTimeMessage = request.UseFirstTimeMessage;
                config.FirstTimeMessage = request.FirstTimeMessage;
                config.UseNotEnoughTimeMessage = request.UseNotEnoughTimeMessage;
                config.NotEnoughTimeMessage = request.NotEnoughTimeMessage;
                config.UseOfflineMessage = request.UseOfflineMessage;
                config.OfflineMessage = request.OfflineMessage;
                // null = una pantalla anterior a estos campos: no se borra lo guardado
                config.TopMessage = request.TopMessage?.Trim() ?? config.TopMessage;
                config.TopEmptyMessage = request.TopEmptyMessage?.Trim() ?? config.TopEmptyMessage;
                config.OtherMessage = request.OtherMessage?.Trim() ?? config.OtherMessage;
                config.NotFoundMessage = request.NotFoundMessage?.Trim() ?? config.NotFoundMessage;
                config.PublicRanking = request.PublicRanking ?? config.PublicRanking;
                config.MilestonesEnabled = request.MilestonesEnabled ?? config.MilestonesEnabled;
                config.MilestoneLurkers = request.MilestoneLurkers ?? config.MilestoneLurkers;
                config.MilestoneEveryHours = request.MilestoneEveryHours ?? config.MilestoneEveryHours;
                config.MilestoneMessage = request.MilestoneMessage?.Trim() ?? config.MilestoneMessage;
                config.RanksEnabled = request.RanksEnabled ?? config.RanksEnabled;
                if (request.Ranks != null) config.Ranks = WatchtimeRanks.Serialize(request.Ranks);
                if (request.Milestones != null) config.Milestones = WatchtimeMilestones.Serialize(request.Milestones);
                config.UpdatedAt = DateTime.UtcNow;

                await _dbContext.SaveChangesAsync();

                _logger.LogInformation($"⏱️ [Watchtime] Configuración guardada para canal {channelOwnerId}");

                return Ok(new { success = true, config = ToDto(config, await LanguageAsync(channelOwnerId)), channel = await LoginAsync(channelOwnerId) });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "⏱️ [Watchtime] Error guardando configuración");
                return StatusCode(500, new { success = false, message = "Error interno del servidor" });
            }
        }

        /// <summary>
        /// Cómo se cuenta a quienes miran sin escribir: off (apagado en el panel), ok, needs_login (falta el permiso del streamer),
        /// unknown (no se pudo comprobar) o unavailable (canal sin Twitch).
        /// </summary>
        [HttpGet("status")]
        public async Task<IActionResult> GetStatus()
        {
            try
            {
                var channelOwnerId = GetChannelOwnerId();
                var isOwner = channelOwnerId == GetUserId();
                var twitchId = await _dbContext.Users.AsNoTracking().Where(u => u.Id == channelOwnerId).Select(u => u.TwitchId).FirstOrDefaultAsync();
                if (string.IsNullOrEmpty(twitchId)) return Ok(new { success = true, lurkers = "unavailable", isOwner });

                var off = await _dbContext.WatchtimeCommandConfigs.AsNoTracking().AnyAsync(c => c.UserId == channelOwnerId && !c.TrackLurkers);
                if (off) return Ok(new { success = true, lurkers = "off", isOwner });

                // En vivo y leyendo la lista (con la cuenta que sea): funciona, no hace falta preguntar por el permiso
                if (WatchtimeTickService.LastChattersSource(TenantAmbient.Current ?? 1, twitchId) != null)
                    return Ok(new { success = true, lurkers = "ok", isOwner });

                var has = await _twitch.StreamerHasScopeAsync(twitchId, "moderator:read:chatters");
                return Ok(new { success = true, lurkers = has == null ? "unknown" : has.Value ? "ok" : "needs_login", isOwner });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "⏱️ [Watchtime] Error obteniendo estado");
                return StatusCode(500, new { success = false, message = "Error interno del servidor" });
            }
        }

        /// <summary>Ranking histórico del canal, de a 25, con buscador por nombre. El puesto es el del ranking completo.</summary>
        [HttpGet("ranking")]
        public async Task<IActionResult> GetRanking([FromQuery] string? search = null, [FromQuery] int page = 1)
        {
            try
            {
                var channelOwnerId = GetChannelOwnerId();
                page = Math.Clamp(page, 1, 100_000);
                if (search?.Length > 100) search = search[..100];

                var owner = await _dbContext.Users.AsNoTracking().Where(u => u.Id == channelOwnerId)
                    .Select(u => new { u.TwitchId, u.Login }).FirstOrDefaultAsync();
                if (owner == null || string.IsNullOrEmpty(owner.TwitchId))
                    return Ok(new { success = true, total = 0, page, pageSize = RankingPageSize, items = Array.Empty<object>() });

                var excluded = await WatchtimeRanking.ExcludedLoginsAsync(_botList, channelOwnerId, owner.Login);
                var (rows, total) = await WatchtimeRanking.PageAsync(_dbContext, owner.TwitchId, excluded, search, page, RankingPageSize);
                var ranksConfig = await _dbContext.WatchtimeCommandConfigs.AsNoTracking().FirstOrDefaultAsync(c => c.UserId == channelOwnerId && c.RanksEnabled);
                var ranks = ranksConfig == null ? null : WatchtimeRanks.Parse(ranksConfig.Ranks, await LanguageAsync(channelOwnerId));
                return Ok(new
                {
                    success = true,
                    total,
                    page,
                    pageSize = RankingPageSize,
                    canEdit = await CanAdjustAsync(),
                    items = rows.Select(r => new { userId = r.UserId, position = r.Position, username = r.Username, seconds = r.Seconds, rank = WatchtimeRanks.For(ranks, r.Seconds), lastSeenAt = r.LastSeenAt }),
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "⏱️ [Watchtime] Error obteniendo ranking");
                return StatusCode(500, new { success = false, message = "Error interno del servidor" });
            }
        }

        /// <summary>Corregir tiempos es del streamer y de quien tenga control total del canal.</summary>
        private Task<bool> CanAdjustAsync() => _permissions.HasPermissionLevelAsync(GetUserId(), GetChannelOwnerId(), "control_total");

        private Task<string?> ChannelTwitchIdAsync()
        {
            var id = GetChannelOwnerId();
            return _dbContext.Users.AsNoTracking().Where(u => u.Id == id).Select(u => u.TwitchId).FirstOrDefaultAsync();
        }

        /// <summary>Suma, resta o pone en cero el tiempo de una persona del ranking. Queda registrado.</summary>
        [HttpPost("adjust")]
        public async Task<IActionResult> Adjust([FromBody] WatchtimeAdjustDto request)
        {
            try
            {
                if (!await CanAdjustAsync()) return StatusCode(403, new { success = false });
                if (request.Mode is not (WatchtimeAdjuster.Add or WatchtimeAdjuster.Subtract or WatchtimeAdjuster.Zero)
                    || string.IsNullOrWhiteSpace(request.UserId) || request.UserId.Length > 50
                    || (request.Reason?.Length ?? 0) > WatchtimeAdjuster.MaxReason
                    || (request.Mode != WatchtimeAdjuster.Zero && (request.Seconds < 1 || request.Seconds > WatchtimeAdjuster.MaxSeconds)))
                    return BadRequest(new { success = false });

                var twitchId = await ChannelTwitchIdAsync();
                if (string.IsNullOrEmpty(twitchId)) return NotFound(new { success = false });

                var actor = GetUserId();
                var result = await _adjuster.AdjustAsync(twitchId, request.UserId, request.Mode, request.Seconds, request.IncludeMonth,
                    request.Reason?.Trim() ?? "", actor, await LoginAsync(actor) ?? "", DateTime.UtcNow);
                if (result == null) return NotFound(new { success = false });

                _logger.LogInformation("⏱️ [Watchtime] Corrección en el canal {Channel} por {Actor}: persona {Viewer}, {Before}s -> {After}s",
                    twitchId, actor, request.UserId, result.Value.Before, result.Value.After);
                return Ok(new { success = true, before = result.Value.Before, after = result.Value.After });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "⏱️ [Watchtime] Error corrigiendo el tiempo");
                return StatusCode(500, new { success = false, message = "Error interno del servidor" });
            }
        }

        /// <summary>Las últimas correcciones del canal.</summary>
        [HttpGet("adjustments")]
        public async Task<IActionResult> GetAdjustments()
        {
            try
            {
                if (!await CanAdjustAsync()) return StatusCode(403, new { success = false });
                var twitchId = await ChannelTwitchIdAsync();
                var items = string.IsNullOrEmpty(twitchId) ? new List<WatchtimeAdjuster.Entry>() : await _adjuster.HistoryAsync(twitchId);
                return Ok(new { success = true, items });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "⏱️ [Watchtime] Error obteniendo correcciones");
                return StatusCode(500, new { success = false, message = "Error interno del servidor" });
            }
        }

        private async Task<string> LanguageAsync(long userId)
            => await _dbContext.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.PreferredLanguage).FirstOrDefaultAsync() == "en" ? "en" : "es";

        private Task<string?> LoginAsync(long userId)
            => _dbContext.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => (string?)u.Login).FirstOrDefaultAsync();

        private static object ToDto(WatchtimeCommandConfig config, string language) => new
        {
            enabled = config.Enabled,
            commandName = config.CommandName,
            cooldownGlobal = config.CooldownGlobal,
            cooldownUser = config.CooldownUser,
            permission = config.Permission,
            trackLurkers = config.TrackLurkers,
            minMinutesToRespond = config.MinMinutesToRespond,
            timeFormat = config.TimeFormat,
            showPosition = config.ShowPosition,
            onlyWhenLive = config.OnlyWhenLive,
            customMessage = config.CustomMessage,
            useFirstTimeMessage = config.UseFirstTimeMessage,
            firstTimeMessage = config.FirstTimeMessage,
            useNotEnoughTimeMessage = config.UseNotEnoughTimeMessage,
            notEnoughTimeMessage = config.NotEnoughTimeMessage,
            useOfflineMessage = config.UseOfflineMessage,
            offlineMessage = config.OfflineMessage,
            topMessage = config.TopMessage,
            topEmptyMessage = config.TopEmptyMessage,
            otherMessage = config.OtherMessage,
            notFoundMessage = config.NotFoundMessage,
            publicRanking = config.PublicRanking,
            milestonesEnabled = config.MilestonesEnabled,
            milestones = WatchtimeMilestones.Parse(config.Milestones).Select(m => new { hours = m.Hours, message = m.Message }),
            milestoneEveryHours = config.MilestoneEveryHours,
            milestoneMessage = config.MilestoneMessage,
            milestoneLurkers = config.MilestoneLurkers,
            ranksEnabled = config.RanksEnabled,
            ranks = WatchtimeRanks.Parse(config.Ranks, language).Select(r => new { hours = r.Hours, name = r.Name }),
            defaultRanks = WatchtimeRanks.Defaults(language).Select(r => new { hours = r.Hours, name = r.Name }),
            // Idioma en que responde el bot y los textos que usa cuando un campo queda vacío
            language,
            defaultMessages = new
            {
                top = WatchtimeText.DefaultTop(language),
                topEmpty = WatchtimeText.DefaultTopEmpty(language),
                other = WatchtimeText.DefaultOther(language),
                notFound = WatchtimeText.DefaultNotFound(language),
                milestone = WatchtimeMilestones.DefaultMessage(language),
            },
        };
    }

    public class WatchtimeAdjustDto
    {
        public string UserId { get; set; } = "";
        public string Mode { get; set; } = "";
        public long Seconds { get; set; }
        public bool IncludeMonth { get; set; }
        public string? Reason { get; set; }
    }

    public class WatchtimeConfigDto
    {
        public bool Enabled { get; set; } = true;
        public string CommandName { get; set; } = "!watchtime";
        public int CooldownGlobal { get; set; } = 5;
        public int CooldownUser { get; set; } = 30;
        public string Permission { get; set; } = "everyone";
        public bool TrackLurkers { get; set; } = true;
        public int MinMinutesToRespond { get; set; } = 0;
        public string TimeFormat { get; set; } = "full";
        public bool ShowPosition { get; set; } = true;
        public bool OnlyWhenLive { get; set; } = false;
        public string CustomMessage { get; set; } = "";
        public bool UseFirstTimeMessage { get; set; } = true;
        public string FirstTimeMessage { get; set; } = "";
        public bool UseNotEnoughTimeMessage { get; set; } = true;
        public string NotEnoughTimeMessage { get; set; } = "";
        public bool UseOfflineMessage { get; set; } = false;
        public string OfflineMessage { get; set; } = "";
        public string? TopMessage { get; set; }
        public string? TopEmptyMessage { get; set; }
        public string? OtherMessage { get; set; }
        public string? NotFoundMessage { get; set; }
        public bool? PublicRanking { get; set; }
        public bool? MilestonesEnabled { get; set; }
        public List<WatchtimeMilestones.Milestone>? Milestones { get; set; }
        public int? MilestoneEveryHours { get; set; }
        public string? MilestoneMessage { get; set; }
        public bool? MilestoneLurkers { get; set; }
        public bool? RanksEnabled { get; set; }
        public List<WatchtimeRanks.Rank>? Ranks { get; set; }
    }
}
