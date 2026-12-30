using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Decatron.Services;
using Decatron.Core.Models;
using Decatron.Attributes;
using Decatron.Controllers.Dtos;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;
using System;
using System.Security.Claims;
using System.Linq;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Text.Json;

namespace Decatron.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    [Decatron.Core.Interfaces.RequiresModule("module.giveaways")]
    public class GiveawayController : ControllerBase
    {
        private readonly GiveawayService _giveawayService;
        private readonly ILogger<GiveawayController> _logger;
        private readonly DecatronDbContext _context;
        private readonly TwitchApiService _twitchApi;

        public GiveawayController(
            GiveawayService giveawayService,
            ILogger<GiveawayController> logger,
            DecatronDbContext context,
            TwitchApiService twitchApi)
        {
            _twitchApi = twitchApi;
            _giveawayService = giveawayService;
            _logger = logger;
            _context = context;
        }

        // ========================================================================
        // CONFIG ENDPOINTS
        // ========================================================================

        [HttpGet("config")]
        [RequirePermission("giveaways")]
        public async Task<IActionResult> GetConfig()
        {
            try
            {
                var twitchId = (await ActiveTwitchChannel.ResolveAsync(_context, HttpContext))?.TwitchId;
                if (string.IsNullOrEmpty(twitchId))
                    return BadRequest(new { success = false, code = "no_twitch", message = "Este canal no tiene Twitch conectado" });

                var config = await _giveawayService.GetConfig(twitchId);

                return Ok(new { success = true, config });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al obtener config de giveaway");
                return StatusCode(500, new { success = false, message = "An internal error occurred. Please try again later." });
            }
        }

        [HttpPost("config")]
        [RequirePermission("giveaways")]
        public async Task<IActionResult> SaveConfig([FromBody] GiveawayConfigInput input)
        {
            try
            {
                _logger.LogInformation("=== GIVEAWAY CONFIG SAVE REQUEST ===");

                // Check ModelState first
                if (!ModelState.IsValid)
                {
                    var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).ToList();
                    _logger.LogError($"ModelState is invalid: {string.Join(", ", errors)}");
                    return BadRequest(new { success = false, message = "Errores de validación", errors });
                }

                _logger.LogInformation($"Config received: Name={input?.Name}, Prize={input?.PrizeName}");

                var twitchId = (await ActiveTwitchChannel.ResolveAsync(_context, HttpContext))?.TwitchId;
                if (string.IsNullOrEmpty(twitchId))
                    return BadRequest(new { success = false, code = "no_twitch", message = "Este canal no tiene Twitch conectado" });

                if (input == null)
                {
                    _logger.LogError("Config is null");
                    return BadRequest(new { success = false, message = "Config no puede ser null" });
                }

                // Map DTO to Entity
                var config = new GiveawayConfig
                {
                    Name = input.Name,
                    PrizeName = input.PrizeName,
                    PrizeDescription = input.PrizeDescription,
                    DurationType = input.DurationType,
                    DurationMinutes = input.DurationMinutes,
                    MaxParticipants = input.MaxParticipants,
                    MaxParticipantsEnabled = input.MaxParticipantsEnabled,
                    AllowMultipleEntries = input.AllowMultipleEntries,
                    NumberOfWinners = input.NumberOfWinners,
                    HasBackupWinners = input.HasBackupWinners,
                    NumberOfBackupWinners = input.NumberOfBackupWinners,
                    EntryCommand = input.EntryCommand,
                    AllowAutoEntry = input.AllowAutoEntry,
                    Requirements = input.Requirements.ValueKind != JsonValueKind.Undefined ? input.Requirements.ToString() : "{}",
                    Weights = input.Weights.ValueKind != JsonValueKind.Undefined ? input.Weights.ToString() : "{}",
                    Settings = input.Settings.ValueKind == JsonValueKind.Object ? input.Settings.ToString() : "{}",
                    WinnerCooldownEnabled = input.WinnerCooldownEnabled,
                    WinnerCooldownDays = input.WinnerCooldownDays,
                    AnnounceOnStart = input.AnnounceOnStart,
                    AnnounceReminders = input.AnnounceReminders,
                    ReminderIntervalMinutes = input.ReminderIntervalMinutes,
                    AnnounceParticipantCount = input.AnnounceParticipantCount,
                    StartMessage = input.StartMessage,
                    ReminderMessage = input.ReminderMessage,
                    WinnerMessage = input.WinnerMessage,
                    NoResponseMessage = input.NoResponseMessage,
                    WinnerResponseTimeout = input.WinnerResponseTimeout,
                    AutoRerollOnTimeout = input.AutoRerollOnTimeout
                };

                var savedConfig = await _giveawayService.SaveConfig(twitchId, config);

                return Ok(new { success = true, config = savedConfig });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al guardar config de giveaway");
                return BadRequest(new { success = false, message = "Error saving giveaway configuration. Please try again." });
            }
        }

        // ========================================================================
        // GIVEAWAY CONTROL ENDPOINTS
        // ========================================================================

        [HttpPost("start")]
        [RequirePermission("giveaways")]
        public async Task<IActionResult> StartGiveaway([FromBody] GiveawayConfigInput input)
        {
            try
            {
                var twitchId = (await ActiveTwitchChannel.ResolveAsync(_context, HttpContext))?.TwitchId;
                if (string.IsNullOrEmpty(twitchId))
                    return BadRequest(new { success = false, code = "no_twitch", message = "Este canal no tiene Twitch conectado" });

                if (input == null)
                    return BadRequest(new { success = false, message = "Config requerida" });

                // Map DTO to Entity
                var config = new GiveawayConfig
                {
                    Name = input.Name,
                    PrizeName = input.PrizeName,
                    PrizeDescription = input.PrizeDescription,
                    DurationType = input.DurationType,
                    DurationMinutes = input.DurationMinutes,
                    MaxParticipants = input.MaxParticipants,
                    MaxParticipantsEnabled = input.MaxParticipantsEnabled,
                    AllowMultipleEntries = input.AllowMultipleEntries,
                    NumberOfWinners = input.NumberOfWinners,
                    HasBackupWinners = input.HasBackupWinners,
                    NumberOfBackupWinners = input.NumberOfBackupWinners,
                    EntryCommand = input.EntryCommand,
                    AllowAutoEntry = input.AllowAutoEntry,
                    Requirements = input.Requirements.ValueKind != JsonValueKind.Undefined ? input.Requirements.ToString() : "{}",
                    Weights = input.Weights.ValueKind != JsonValueKind.Undefined ? input.Weights.ToString() : "{}",
                    Settings = input.Settings.ValueKind == JsonValueKind.Object ? input.Settings.ToString() : "{}",
                    WinnerCooldownEnabled = input.WinnerCooldownEnabled,
                    WinnerCooldownDays = input.WinnerCooldownDays,
                    AnnounceOnStart = input.AnnounceOnStart,
                    AnnounceReminders = input.AnnounceReminders,
                    ReminderIntervalMinutes = input.ReminderIntervalMinutes,
                    AnnounceParticipantCount = input.AnnounceParticipantCount,
                    StartMessage = input.StartMessage,
                    ReminderMessage = input.ReminderMessage,
                    WinnerMessage = input.WinnerMessage,
                    NoResponseMessage = input.NoResponseMessage,
                    WinnerResponseTimeout = input.WinnerResponseTimeout,
                    AutoRerollOnTimeout = input.AutoRerollOnTimeout
                };

                // CRITICAL FIX: Save config first to get a valid ID for the foreign key
                var savedConfig = await _giveawayService.SaveConfig(twitchId, config);

                // Start giveaway using the saved config (which has an ID)
                var session = await _giveawayService.StartGiveaway(twitchId, savedConfig);

                // Deserialize snapshot for response
                var configObj = JsonSerializer.Deserialize<GiveawayConfig>(session.ConfigSnapshot);

                return Ok(new { 
                    success = true, 
                    giveaway = new {
                        giveawayId = session.Id.ToString(),
                        config = configObj,
                        status = session.Status,
                        startedAt = session.StartedAt,
                        endsAt = session.EndsAt,
                        totalParticipants = session.TotalParticipants,
                        totalWeight = session.TotalWeight,
                        selectedWinners = new List<object>(),
                        backupWinners = new List<object>()
                    }
                });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = "An internal error occurred. Please try again later." });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al iniciar giveaway");
                return StatusCode(500, new { success = false, message = "An internal error occurred. Please try again later." });
            }
        }

        [HttpPost("end")]
        [RequirePermission("giveaways")]
        public async Task<IActionResult> EndGiveaway()
        {
            try
            {
                var twitchId = (await ActiveTwitchChannel.ResolveAsync(_context, HttpContext))?.TwitchId;
                if (string.IsNullOrEmpty(twitchId))
                    return BadRequest(new { success = false, code = "no_twitch", message = "Este canal no tiene Twitch conectado" });

                var session = await _giveawayService.EndGiveaway(twitchId);

                // Deserialize snapshot
                var configObj = JsonSerializer.Deserialize<GiveawayConfig>(session.ConfigSnapshot);

                return Ok(new { 
                    success = true, 
                    giveaway = new {
                        giveawayId = session.Id.ToString(),
                        config = configObj,
                        status = session.Status,
                        startedAt = session.StartedAt,
                        endsAt = session.EndsAt,
                        totalParticipants = session.TotalParticipants,
                        totalWeight = session.TotalWeight,
                        selectedWinners = new List<object>(), // Placeholder
                        backupWinners = new List<object>()
                    }
                });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = "An internal error occurred. Please try again later." });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al finalizar giveaway");
                return StatusCode(500, new { success = false, message = "An internal error occurred. Please try again later." });
            }
        }

        [HttpPost("cancel")]
        [RequirePermission("giveaways")]
        public async Task<IActionResult> CancelGiveaway([FromBody] CancelRequest request)
        {
            try
            {
                var twitchId = (await ActiveTwitchChannel.ResolveAsync(_context, HttpContext))?.TwitchId;
                if (string.IsNullOrEmpty(twitchId))
                    return BadRequest(new { success = false, code = "no_twitch", message = "Este canal no tiene Twitch conectado" });

                var session = await _giveawayService.CancelGiveaway(twitchId, request.Reason);

                return Ok(new { success = true, session });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = "An internal error occurred. Please try again later." });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cancelar giveaway");
                return StatusCode(500, new { success = false, message = "An internal error occurred. Please try again later." });
            }
        }

        [HttpPost("reroll")]
        [RequirePermission("giveaways")]
        public async Task<IActionResult> RerollWinner([FromBody] RerollRequest request)
        {
            try
            {
                var twitchId = (await ActiveTwitchChannel.ResolveAsync(_context, HttpContext))?.TwitchId;
                if (string.IsNullOrEmpty(twitchId))
                    return BadRequest(new { success = false, code = "no_twitch", message = "Este canal no tiene Twitch conectado" });

                var winner = await _giveawayService.RerollWinner(twitchId, request.Position);

                return Ok(new { success = true, winner });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = "An internal error occurred. Please try again later." });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al re-sortear ganador");
                return StatusCode(500, new { success = false, message = "An internal error occurred. Please try again later." });
            }
        }

        [HttpPost("disqualify")]
        [RequirePermission("giveaways")]
        public async Task<IActionResult> DisqualifyWinner([FromBody] DisqualifyRequest request)
        {
            try
            {
                var twitchId = (await ActiveTwitchChannel.ResolveAsync(_context, HttpContext))?.TwitchId;
                if (string.IsNullOrEmpty(twitchId))
                    return BadRequest(new { success = false, code = "no_twitch", message = "Este canal no tiene Twitch conectado" });

                await _giveawayService.DisqualifyWinner(twitchId, request.Username, request.Reason);

                return Ok(new { success = true, message = "Ganador descalificado correctamente" });
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest(new { success = false, message = "An internal error occurred. Please try again later." });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al descalificar ganador");
                return StatusCode(500, new { success = false, message = "An internal error occurred. Please try again later." });
            }
        }

        // ========================================================================
        // STATE ENDPOINTS
        // ========================================================================

        [HttpGet("active")]
        [RequirePermission("giveaways")]
        public async Task<IActionResult> GetActiveGiveaway()
        {
            try
            {
                var twitchId = (await ActiveTwitchChannel.ResolveAsync(_context, HttpContext))?.TwitchId;
                if (string.IsNullOrEmpty(twitchId))
                    return BadRequest(new { success = false, code = "no_twitch", message = "Este canal no tiene Twitch conectado" });

                var session = await _giveawayService.GetActiveSession(twitchId);

                if (session == null)
                {
                    return Ok(new { success = true, giveaway = (object?)null });
                }

                // Deserialize config snapshot
                var configObj = JsonSerializer.Deserialize<GiveawayConfig>(session.ConfigSnapshot);

                // Load participants from database
                var participants = await _context.GiveawayParticipants
                    .Where(p => p.SessionId == session.Id)
                    .OrderByDescending(p => p.CalculatedWeight)
                    .ToListAsync();

                // Load winners
                var winners = await _context.GiveawayWinners
                    .Where(w => w.SessionId == session.Id && !w.IsBackup)
                    .OrderBy(w => w.Position)
                    .ToListAsync();

                var backupWinners = await _context.GiveawayWinners
                    .Where(w => w.SessionId == session.Id && w.IsBackup)
                    .OrderBy(w => w.Position)
                    .ToListAsync();

                // Load participant data for winners
                var winnerData = new List<object>();
                foreach (var w in winners)
                {
                    var participant = await _context.GiveawayParticipants
                        .FirstOrDefaultAsync(p => p.Id == w.ParticipantId);

                    if (participant != null)
                    {
                        winnerData.Add(new {
                            participant = participant,
                            position = w.Position,
                            selectedAt = w.SelectedAt,
                            isBackup = w.IsBackup,
                            hasResponded = w.HasResponded,
                            wasDisqualified = w.WasDisqualified
                        });
                    }
                }

                var backupWinnerData = new List<object>();
                foreach (var w in backupWinners)
                {
                    var participant = await _context.GiveawayParticipants
                        .FirstOrDefaultAsync(p => p.Id == w.ParticipantId);

                    if (participant != null)
                    {
                        backupWinnerData.Add(new {
                            participant = participant,
                            position = w.Position,
                            selectedAt = w.SelectedAt,
                            isBackup = w.IsBackup
                        });
                    }
                }

                return Ok(new {
                    success = true,
                    giveaway = new {
                        giveawayId = session.Id.ToString(),
                        config = configObj,
                        status = session.Status,
                        startedAt = session.StartedAt,
                        endsAt = session.EndsAt,
                        totalParticipants = session.TotalParticipants,
                        totalWeight = session.TotalWeight,
                        participants = participants,
                        selectedWinners = winnerData,
                        backupWinners = backupWinnerData,
                        cancelReason = session.CancelReason
                    }
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al obtener giveaway activo");
                return StatusCode(500, new { success = false, message = "An internal error occurred. Please try again later." });
            }
        }

        [HttpGet("participants")]
        [RequirePermission("giveaways")]
        public async Task<IActionResult> GetParticipants()
        {
            try
            {
                var twitchId = (await ActiveTwitchChannel.ResolveAsync(_context, HttpContext))?.TwitchId;
                if (string.IsNullOrEmpty(twitchId))
                    return BadRequest(new { success = false, code = "no_twitch", message = "Este canal no tiene Twitch conectado" });

                var session = await _giveawayService.GetActiveSession(twitchId);
                if (session == null)
                    return Ok(new { success = true, participants = new List<object>() });

                // Get participants from database
                var participants = await _context.GiveawayParticipants
                    .Where(p => p.SessionId == session.Id)
                    .OrderByDescending(p => p.CalculatedWeight)
                    .ToListAsync();

                _logger.LogInformation($"Devolviendo {participants.Count} participantes para sesión {session.Id}");

                return Ok(new { success = true, participants });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al obtener participantes");
                return StatusCode(500, new { success = false, message = "An internal error occurred. Please try again later." });
            }
        }

        /// <summary>Gestión de participantes: lista con estado, peso, probabilidad y roles.</summary>
        [HttpGet("participants/detail")]
        [RequirePermission("giveaways")]
        public async Task<IActionResult> GetParticipantsDetail()
        {
            var twitchId = (await ActiveTwitchChannel.ResolveAsync(_context, HttpContext))?.TwitchId;
            if (string.IsNullOrEmpty(twitchId)) return BadRequest(new { success = false, code = "no_twitch", message = "Este canal no tiene Twitch conectado" });
            try
            {
                var detail = await _giveawayService.GetParticipantsDetailAsync(twitchId);
                return Ok(new { success = true, detail });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al obtener el detalle de participantes");
                return StatusCode(500, new { success = false, message = "An internal error occurred. Please try again later." });
            }
        }

        /// <summary>
        /// Acciones sobre un participante o sobre la participación, las mismas que los comandos de chat: choose (esa persona gana),
        /// reroll (re-sortea a ese ganador), remove (sacarla del giveaway), close/open (participación) y finish (terminar).
        /// </summary>
        [HttpPost("participants/{verb}")]
        [RequirePermission("giveaways")]
        public async Task<IActionResult> ParticipantAction(string verb, [FromBody] ParticipantActionRequest? request)
        {
            var twitchId = (await ActiveTwitchChannel.ResolveAsync(_context, HttpContext))?.TwitchId;
            if (string.IsNullOrEmpty(twitchId)) return BadRequest(new { success = false, code = "no_twitch", message = "Este canal no tiene Twitch conectado" });
            var user = request?.Username?.Trim().TrimStart('@');
            try
            {
                switch (verb)
                {
                    case "choose":
                        if (string.IsNullOrEmpty(user)) return BadRequest(new { success = false, message = "Falta el usuario" });
                        await _giveawayService.ChooseAsync(twitchId, user);
                        return Ok(new { success = true, code = "choose_ok", user, message = $"{user} fue elegido como ganador" });
                    case "reroll":
                        await _giveawayService.RerollFromChatAsync(twitchId, string.IsNullOrEmpty(user) ? null : user);
                        return Ok(new { success = true, code = string.IsNullOrEmpty(user) ? "reroll_ok" : "reroll_user_ok", user, message = string.IsNullOrEmpty(user) ? "Re-sorteo hecho" : $"{user} fue re-sorteado" });
                    case "remove":
                    {
                        if (string.IsNullOrEmpty(user)) return BadRequest(new { success = false, message = "Falta el usuario" });
                        var result = await _giveawayService.RemoveParticipantAsync(twitchId, user);
                        var msg = result switch
                        {
                            "removed" => $"{user} salió del giveaway",
                            "winner_locked" => $"{user} es ganador: primero hay que re-sortearlo",
                            "has_history" => $"{user} ya figura en el sorteo y no se puede borrar",
                            "not_in" => $"{user} no está participando",
                            _ => "No hay un giveaway en curso"
                        };
                        return Ok(new { success = result == "removed", code = result, user, message = msg });
                    }
                    case "add":
                    {
                        if (string.IsNullOrEmpty(user)) return BadRequest(new { success = false, message = "Falta el usuario" });
                        // Kick no ofrece buscar a una persona por su nombre con el permiso del streamer: por ahora solo Twitch
                        if (!string.Equals(request?.Platform ?? "twitch", "twitch", StringComparison.OrdinalIgnoreCase))
                            return Ok(new { success = false, code = "platform_unsupported", user, message = "Solo se puede anotar a mano a cuentas de Twitch" });
                        var found = await _twitchApi.GetUserByLoginAsync(user);
                        if (found == null || string.IsNullOrEmpty(found.id))
                            return Ok(new { success = false, code = "user_not_found", user, message = $"{user} no existe en Twitch" });
                        DateTime? created = DateTime.TryParse(found.created_at, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var c) ? c : null;
                        var result = await _giveawayService.AddManualAsync(twitchId, "twitch", found.id, found.login, found.display_name, created);
                        var msg = result switch
                        {
                            "added" => $"{found.display_name} fue anotado",
                            "already_in" => $"{found.display_name} ya está participando",
                            _ => "No hay un giveaway en curso"
                        };
                        return Ok(new { success = result == "added", code = result, user = found.login, message = msg });
                    }
                    case "close" or "open":
                    {
                        var done = await _giveawayService.SetEntriesClosedAsync(twitchId, verb == "close");
                        return Ok(new { success = done, code = !done ? "none" : verb == "close" ? "closed" : "opened", message = !done ? "No hay un giveaway en curso" : verb == "close" ? "Participación cerrada" : "Participación abierta" });
                    }
                    case "finish":
                    {
                        var done = await _giveawayService.FinishAsync(twitchId);
                        return Ok(new { success = done, code = done ? "finished" : "nothing_to_finish", message = done ? "Giveaway terminado" : "No hay un sorteo hecho que terminar" });
                    }
                    default:
                        return BadRequest(new { success = false, message = "Acción desconocida" });
                }
            }
            catch (InvalidOperationException ex)
            {
                // Motivos esperados del servicio (nadie que elegir, ya es ganador, ya respondió…) en palabras del panel
                var message = ex.Message switch
                {
                    "none_active" => "No hay un sorteo hecho todavía",
                    "places_full" => "Todos los lugares ya tienen ganador",
                    "pick_not_found" => $"{user} no está participando",
                    "already_winner" => $"{user} ya es ganador o fue descartado",
                    "all_responded" => "Todos los ganadores ya respondieron",
                    "confirmed_locked" => $"{user} ya respondió y no se permite reemplazar a un confirmado",
                    _ => "No hay participantes disponibles para eso"
                };
                return Ok(new { success = false, code = ex.Message is "none_active" or "places_full" or "pick_not_found" or "already_winner" or "all_responded" or "confirmed_locked" ? ex.Message : "no_candidates", user, message });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error en la acción {Action} de participantes", verb);
                return StatusCode(500, new { success = false, message = "An internal error occurred. Please try again later." });
            }
        }

        public class ParticipantActionRequest { public string? Username { get; set; } public string? Platform { get; set; } }

        /// <summary>Rechazos recientes del giveaway activo (motivo por viewer), para el panel.</summary>
        [HttpGet("rejections")]
        [RequirePermission("giveaways")]
        public async Task<IActionResult> GetRejections()
        {
            try
            {
                var twitchId = (await ActiveTwitchChannel.ResolveAsync(_context, HttpContext))?.TwitchId;
                if (string.IsNullOrEmpty(twitchId))
                    return BadRequest(new { success = false, code = "no_twitch", message = "Este canal no tiene Twitch conectado" });

                var rejections = await _giveawayService.GetRecentRejections(twitchId);
                return Ok(new { success = true, rejections });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al obtener rechazos del giveaway");
                return StatusCode(500, new { success = false, message = "An internal error occurred. Please try again later." });
            }
        }

        /// <summary>
        /// Qué puede comprobar el bot en cada plataforma y cuáles tiene vinculadas esta cuenta. El panel dibuja con esto
        /// la tabla «qué se puede verificar» y los interruptores de plataformas (la fuente es GiveawayCapabilities).
        /// </summary>
        [HttpGet("platforms")]
        [RequirePermission("giveaways")]
        public async Task<IActionResult> GetPlatforms([FromServices] Decatron.Services.Accounts.AccountChannelResolver accounts)
        {
            try
            {
                var twitchId = (await ActiveTwitchChannel.ResolveAsync(_context, HttpContext))?.TwitchId;
                if (string.IsNullOrEmpty(twitchId))
                    return BadRequest(new { success = false, code = "no_twitch", message = "Este canal no tiene Twitch conectado" });

                var row = await _context.Users.AsNoTracking().Where(u => u.TwitchId == twitchId).Select(u => new { u.Id }).FirstOrDefaultAsync();
                var account = row == null ? null : await accounts.ResolveByUserIdAsync(row.Id);

                return Ok(new
                {
                    success = true,
                    capabilities = GiveawayCapabilities.All,
                    supported = GiveawayCapabilities.Matrix(),
                    linked = new { twitch = account?.HasTwitch ?? true, kick = account?.HasKick ?? false },
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al obtener las plataformas del giveaway");
                return StatusCode(500, new { success = false, message = "An internal error occurred. Please try again later." });
            }
        }

        /// <summary>Qué overlays de giveaway hay conectados en OBS, por variante, y si se pisan (como el Chat y Sound Alerts).</summary>
        [HttpGet("overlay/status")]
        [RequirePermission("giveaways")]
        public async Task<IActionResult> GetOverlayStatus([FromServices] GiveawayOverlayService overlay)
        {
            try
            {
                var twitchId = (await ActiveTwitchChannel.ResolveAsync(_context, HttpContext))?.TwitchId;
                if (string.IsNullOrEmpty(twitchId))
                    return BadRequest(new { success = false, code = "no_twitch", message = "Este canal no tiene Twitch conectado" });

                var key = await overlay.OverlayKeyAsync(twitchId);
                if (key == null) return NotFound(new { success = false, message = "Canal no encontrado" });

                var counts = Decatron.Hubs.OverlayHub.CountOverlayVariants(key, "giveaway");
                var all = counts["all"]; var tw = counts["twitch"]; var kk = counts["kick"];
                var warnings = new List<string>();
                if (all > 0 && (tw > 0 || kk > 0)) warnings.Add("mixed");
                if (all > 1 || tw > 1 || kk > 1) warnings.Add("repeated");
                return Ok(new { success = true, overlayKey = key, total = all + tw + kk, all, twitch = tw, kick = kk, warnings });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al obtener el estado de los overlays del giveaway");
                return StatusCode(500, new { success = false, message = "An internal error occurred. Please try again later." });
            }
        }

        /// <summary>Corre el ciclo completo (entradas, ruleta, ganador, resultado) en el overlay de OBS con datos de prueba, sin tocar el chat ni la base.</summary>
        [HttpPost("overlay/simulate")]
        [RequirePermission("giveaways")]
        public async Task<IActionResult> SimulateOverlay([FromServices] GiveawayOverlayService overlay)
        {
            try
            {
                var twitchId = (await ActiveTwitchChannel.ResolveAsync(_context, HttpContext))?.TwitchId;
                if (string.IsNullOrEmpty(twitchId))
                    return BadRequest(new { success = false, code = "no_twitch", message = "Este canal no tiene Twitch conectado" });

                var error = await overlay.StartSimulationAsync(twitchId);
                if (error != null) return Conflict(new { success = false, code = error });
                return Ok(new { success = true });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al simular el overlay del giveaway");
                return StatusCode(500, new { success = false, message = "An internal error occurred. Please try again later." });
            }
        }

        // ========================================================================
        // DEBUG ENDPOINTS (participantes de prueba)
        // ========================================================================

        [HttpPost("debug/generate-participants")]
        [RequirePermission("giveaways")]
        public async Task<IActionResult> GenerateTestParticipants([FromBody] GenerateParticipantsInput input)
        {
            try
            {
                var twitchId = (await ActiveTwitchChannel.ResolveAsync(_context, HttpContext))?.TwitchId;
                if (string.IsNullOrEmpty(twitchId))
                    return BadRequest(new { success = false, code = "no_twitch", message = "Este canal no tiene Twitch conectado" });

                var generated = await _giveawayService.GenerateTestParticipants(twitchId, input.Count,
                    input.VipPercentage, input.ModPercentage, input.SubPercentage, input.FollowerPercentage,
                    input.UseCustomNames ? input.CustomNames : null);
                return Ok(new { success = true, generated });
            }
            catch (InvalidOperationException ex)
            {
                return Ok(new { success = false, message = ex.Message });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al generar participantes de prueba");
                return StatusCode(500, new { success = false, message = "An internal error occurred. Please try again later." });
            }
        }

        [HttpDelete("debug/clear-participants")]
        [RequirePermission("giveaways")]
        public async Task<IActionResult> ClearTestParticipants()
        {
            try
            {
                var twitchId = (await ActiveTwitchChannel.ResolveAsync(_context, HttpContext))?.TwitchId;
                if (string.IsNullOrEmpty(twitchId))
                    return BadRequest(new { success = false, code = "no_twitch", message = "Este canal no tiene Twitch conectado" });

                var deleted = await _giveawayService.ClearTestParticipants(twitchId);
                return Ok(new { success = true, deleted });
            }
            catch (InvalidOperationException ex)
            {
                return Ok(new { success = false, message = ex.Message });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al borrar participantes de prueba");
                return StatusCode(500, new { success = false, message = "An internal error occurred. Please try again later." });
            }
        }

        // ========================================================================
        // HISTORY ENDPOINTS
        // ========================================================================

        [HttpGet("history")]
        [RequirePermission("giveaways")]
        public async Task<IActionResult> GetHistory([FromQuery] int limit = 50)
        {
            try
            {
                var twitchId = (await ActiveTwitchChannel.ResolveAsync(_context, HttpContext))?.TwitchId;
                if (string.IsNullOrEmpty(twitchId))
                    return BadRequest(new { success = false, code = "no_twitch", message = "Este canal no tiene Twitch conectado" });

                var sessions = await _giveawayService.GetHistory(twitchId, limit);

                // Transform to frontend format
                var history = new List<object>();
                foreach (var session in sessions)
                {
                    var config = JsonSerializer.Deserialize<GiveawayConfig>(session.ConfigSnapshot);

                    // Load winners for this session
                    var winners = await _context.GiveawayWinners
                        .Where(w => w.SessionId == session.Id && !w.IsBackup)
                        .OrderBy(w => w.Position)
                        .ToListAsync();

                    var winnerData = new List<object>();
                    foreach (var w in winners)
                    {
                        var participant = await _context.GiveawayParticipants
                            .FirstOrDefaultAsync(p => p.Id == w.ParticipantId);

                        if (participant != null)
                        {
                            winnerData.Add(new
                            {
                                participant = participant,
                                position = w.Position,
                                selectedAt = w.SelectedAt
                            });
                        }
                    }

                    var durationMinutes = (session.EndedAt.HasValue && session.StartedAt.HasValue)
                        ? (int)(session.EndedAt.Value - session.StartedAt.Value).TotalMinutes
                        : 0;

                    history.Add(new
                    {
                        id = session.Id.ToString(),
                        config = config,
                        totalParticipants = session.TotalParticipants,
                        totalWeight = session.TotalWeight,
                        startedAt = session.StartedAt,
                        endedAt = session.EndedAt,
                        durationMinutes = durationMinutes,
                        winners = winnerData,
                        status = session.Status,
                        cancelReason = session.CancelReason
                    });
                }

                return Ok(new { success = true, history });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al obtener historial");
                return StatusCode(500, new { success = false, message = "An internal error occurred. Please try again later." });
            }
        }

        [HttpDelete("history/{id}")]
        [RequirePermission("giveaways")]
        public Task<IActionResult> DeleteHistoryEntry(int id)
        {
            return Task.FromResult<IActionResult>(
                StatusCode(501, new { success = false, message = "Delete history not implemented yet" }));
        }

        [HttpGet("statistics")]
        [RequirePermission("giveaways")]
        public async Task<IActionResult> GetStatistics()
        {
            try
            {
                var twitchId = (await ActiveTwitchChannel.ResolveAsync(_context, HttpContext))?.TwitchId;
                if (string.IsNullOrEmpty(twitchId))
                    return BadRequest(new { success = false, code = "no_twitch", message = "Este canal no tiene Twitch conectado" });

                var statistics = await _giveawayService.GetStatistics(twitchId);

                // If no statistics, return empty data
                if (statistics == null)
                {
                    return Ok(new
                    {
                        success = true,
                        statistics = new
                        {
                            totalGiveaways = 0,
                            totalParticipations = 0,
                            totalWinners = 0,
                            averageParticipantsPerGiveaway = 0.0,
                            topWinners = new List<object>(),
                            averageEngagementRate = 0.0,
                            peakParticipationTime = ""
                        }
                    });
                }

                return Ok(new { success = true, statistics });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al obtener estadísticas");
                return StatusCode(500, new { success = false, message = "An internal error occurred. Please try again later." });
            }
        }

        [HttpGet("export")]
        [RequirePermission("giveaways")]
        public Task<IActionResult> ExportHistory([FromQuery] string format = "json")
        {
            return Task.FromResult<IActionResult>(
                StatusCode(501, new { success = false, message = "Export functionality not implemented yet" }));
        }

        // ========================================================================
        // DTOs
        // ========================================================================

        public class CancelRequest
        {
            public string? Reason { get; set; }
        }

        public class RerollRequest
        {
            public int? Position { get; set; }
        }

        public class DisqualifyRequest
        {
            public string Username { get; set; } = string.Empty;
            public string? Reason { get; set; }
        }
    }
}
