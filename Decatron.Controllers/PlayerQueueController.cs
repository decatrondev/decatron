using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Decatron.Attributes;
using Decatron.Core.Helpers;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services;
using Decatron.Services.Accounts;
using Decatron.Services.PlayerQueue;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Decatron.Controllers
{
    /// <summary>
    /// Panel de la Cola de jugadores (/features/player-queue, F5): ajustes, modos, la cola en vivo con sus acciones, la recompensa de
    /// puntos y el historial. Una sola cola por cuenta: la de la fila principal, también desde una sesión de Kick.
    /// Streamer, moderadores y Lead Moderators (nivel «moderación» del panel). Plan: .dev/plans/cola-jugadores/PLAN.md.
    /// </summary>
    [ApiController]
    [Authorize]
    [Route("api/player-queue")]
    [RequiresModule("module.player_queue")]
    [RequirePermission("moderation")]
    public class PlayerQueueController : ControllerBase
    {
        private readonly PlayerQueueService _queue;
        private readonly PlayerQueueRewards _rewards;
        private readonly PlayerQueueChatHandler _chat;
        private readonly AccountChannelResolver _accounts;
        private readonly CommandService _commands;
        private readonly ICommandMessagesService _messages;
        private readonly DecatronDbContext _db;
        private readonly ILogger<PlayerQueueController> _logger;

        public PlayerQueueController(PlayerQueueService queue, PlayerQueueRewards rewards, PlayerQueueChatHandler chat, AccountChannelResolver accounts,
            CommandService commands, ICommandMessagesService messages, DecatronDbContext db, ILogger<PlayerQueueController> logger)
        {
            _queue = queue; _rewards = rewards; _chat = chat; _accounts = accounts; _commands = commands; _messages = messages; _db = db; _logger = logger;
        }

        private long SessionChannelId()
        {
            var sessionChannelId = HttpContext.Session.GetString("ActiveChannelId");
            if (!string.IsNullOrEmpty(sessionChannelId) && long.TryParse(sessionChannelId, out var sessionId)) return sessionId;
            if (long.TryParse(User.FindFirst("ChannelOwnerId")?.Value, out var claimId)) return claimId;
            return long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var n) ? n : 0;
        }

        /// <summary>Cuenta del canal activo y su fila principal (dueña de la cola).</summary>
        private async Task<(AccountChannels? Account, long OwnerId)> OwnerAsync()
        {
            var row = SessionChannelId();
            var account = await _accounts.ResolveByUserIdAsync(row);
            return (account, account?.Principal.UserId ?? row);
        }

        private async Task<string> LangAsync(long ownerId)
        {
            var pref = await _db.Users.AsNoTracking().Where(u => u.Id == ownerId).Select(u => u.PreferredLanguage).FirstOrDefaultAsync();
            return pref != null && pref.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "en" : "es";
        }

        // ── Lectura ──

        /// <summary>Todo lo que el panel necesita al cargar. La primera vez crea la cola con las plantillas de LoL (cerrada).</summary>
        [HttpGet]
        public async Task<IActionResult> Get()
        {
            try
            {
                var (account, ownerId) = await OwnerAsync();
                if (ownerId == 0) return NotFound(new { success = false, error = "not_found" });
                var data = await _queue.RunAsync(ownerId, true, async qc =>
                {
                    var modes = await PlayerQueueStore.ModesAsync(qc.Db, ownerId);
                    var live = await LiveAsync(qc);
                    return new { modes, live, settings = qc.Settings, limits = qc.Limits, twitchReward = qc.Channel.TwitchRewardId, kickReward = qc.Channel.KickRewardId };
                }, notify: false);
                if (data == null) return NotFound(new { success = false, error = "not_found" });

                var lang = await LangAsync(ownerId);
                var defaults = PlayerQueueChat.MessageKeys.ToDictionary(k => k, k => _messages.GetMessage("playerqueue", k, lang));
                return Ok(new
                {
                    success = true,
                    ownerId,
                    channel = account?.Principal.Login,
                    hasTwitch = account?.HasTwitch ?? true,
                    hasKick = account?.HasKick ?? false,
                    lang,
                    settings = data.settings,
                    limits = new { data.limits.Tier, data.limits.MaxQueueSize, data.limits.MaxCustomModes, data.limits.MaxDesigns, historyDays = data.limits.UnlimitedHistory ? 0 : data.limits.HistoryDays, data.limits.CanHidePromo },
                    modes = data.modes.Select(ModeDto),
                    live = data.live,
                    reward = new
                    {
                        twitchCreated = data.twitchReward != null, kickCreated = data.kickReward != null,
                        defaultTitle = _messages.GetMessage("playerqueue_reward", "title", lang),
                        defaultPrompt = _messages.GetMessage("playerqueue_reward", "prompt", lang),
                    },
                    messageKeys = PlayerQueueChat.MessageKeys,
                    defaultMessages = defaults,
                    conflicts = await ConflictsAsync(account, data.settings.Commands),
                    roleOrder = PlayerQueueChat.RoleOrder,
                    lolRoles = PlayerQueueRules.LolRoles,
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[PlayerQueue] Error cargando el panel");
                return StatusCode(500, new { success = false, error = "failed" });
            }
        }

        /// <summary>La cola en vivo (el panel la vuelve a pedir con cada aviso de SignalR).</summary>
        [HttpGet("live")]
        public async Task<IActionResult> Live()
        {
            var (_, ownerId) = await OwnerAsync();
            var live = await _queue.RunAsync(ownerId, false, LiveAsync, notify: false);
            return live == null ? NotFound(new { success = false, error = "not_found" }) : Ok(new { success = true, live });
        }

        private static async Task<object> LiveAsync(QueueContext qc)
        {
            var snap = await PlayerQueueStore.SnapshotAsync(qc.Db, qc.Channel);
            // «Jugó N veces» en esta sesión: desde que se abrió la cola (se abre a mano al empezar el directo).
            var since = qc.Channel.OpenedAt ?? qc.Now.AddHours(-12);
            var plays = await PlayerQueueStore.PlaysSinceAsync(qc.Db, qc.Channel.ChannelOwnerId, since);
            object Entry(PlayerQueueEntry e) => new
            {
                e.Id, e.Platform, e.Login, e.DisplayName, e.GameAccount, e.Role, e.Prioritized, e.Source, e.Status,
                e.GamesThisTurn, e.MissedCalls, e.JoinedAt, e.CalledAt, e.CallDeadline, e.StartedAt,
                redemption = e.RedemptionState,
                playedThisSession = plays.GetValueOrDefault($"{e.Platform}:{e.PlatformUserId}"),
            };
            return new
            {
                isOpen = qc.Channel.IsOpen,
                openedAt = qc.Channel.OpenedAt,
                activeModeId = qc.Channel.ActiveModeId,
                matchCounter = qc.Channel.MatchCounter,
                missingRoles = snap.MissingRoles,
                maxSize = Math.Min(qc.Settings.MaxSize, qc.Limits.MaxQueueSize),
                group = snap.Group.Select(Entry),
                waiting = snap.Waiting.Select(Entry),
                sessionPlays = plays.Values.Sum(),
                now = qc.Now,
            };
        }

        private static object ModeDto(PlayerQueueMode m) => new
        {
            m.Id, m.Game, m.TemplateKey, m.Name, m.Slots, m.UsesRoles, roles = PlayerQueueStore.RolesOf(m), m.AsksGameAccount, m.SortOrder,
        };

        /// <summary>Nombres de comandos que chocan: entre acciones de la cola, con comandos del bot o con comandos propios del canal.</summary>
        private async Task<List<object>> ConflictsAsync(AccountChannels? account, PlayerQueueCommandNames names)
        {
            var memberIds = account?.Members.Select(m => m.UserId).ToList() ?? new List<long>();
            var custom = await _db.CustomCommands.AsNoTracking().Where(c => memberIds.Contains(c.UserId) && c.IsActive).Select(c => c.CommandName).ToListAsync();
            return PlayerQueueChat.Conflicts(names, _commands.IsReservedCommandName, custom).Select(c => (object)new { name = c.Name, with = c.With }).ToList();
        }

        // ── Ajustes ──

        /// <summary>
        /// Guardar los ajustes. Se normalizan (rangos y tope del plan). Si cambió la entrada por puntos o la recompensa, se sincroniza
        /// la recompensa en Twitch y Kick y se devuelve el resultado por plataforma.
        /// </summary>
        [HttpPut("settings")]
        public async Task<IActionResult> SaveSettings([FromBody] PlayerQueueSettings body)
        {
            if (body == null) return BadRequest(new { success = false, error = "invalid" });
            var (account, ownerId) = await OwnerAsync();
            var r = await _queue.RunAsync(ownerId, true, async qc =>
            {
                var before = PlayerQueueSettingsRules.Serialize(new PlayerQueueSettings { PointsEnabled = qc.Settings.PointsEnabled, Reward = qc.Settings.Reward });
                var clean = PlayerQueueSettingsRules.Normalize(body, qc.Limits);
                qc.Channel.Settings = PlayerQueueSettingsRules.Serialize(clean);
                qc.Channel.UpdatedAt = qc.Now;
                await qc.Db.SaveChangesAsync();
                var after = PlayerQueueSettingsRules.Serialize(new PlayerQueueSettings { PointsEnabled = clean.PointsEnabled, Reward = clean.Reward });
                return (settings: clean, rewardChanged: before != after);
            });
            _queue.Invalidate(ownerId);
            Dictionary<string, string>? rewardResult = null;
            if (r.rewardChanged) rewardResult = await SafeSyncAsync(ownerId);
            return Ok(new { success = true, settings = r.settings, conflicts = await ConflictsAsync(account, r.settings.Commands), reward = rewardResult });
        }

        /// <summary>Crear o poner al día la recompensa de puntos en Twitch y Kick. Código por plataforma (ver PlayerQueueRewards.SyncAsync).</summary>
        [HttpPost("reward/sync")]
        public async Task<IActionResult> SyncReward()
        {
            var (_, ownerId) = await OwnerAsync();
            return Ok(new { success = true, reward = await SafeSyncAsync(ownerId) });
        }

        private async Task<Dictionary<string, string>> SafeSyncAsync(long ownerId)
        {
            try { return await _rewards.SyncAsync(ownerId); }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[PlayerQueue] Error sincronizando la recompensa de {Owner}", ownerId);
                return new Dictionary<string, string> { ["twitch"] = "error", ["kick"] = "error" };
            }
        }

        // ── Modos ──

        public sealed record ModeBody(string? Name, short Slots, bool UsesRoles, List<string>? Roles, bool AsksGameAccount, string? Game);

        private static ModeInput Input(ModeBody b) => new((b.Name ?? "").Trim(), b.Slots, b.UsesRoles, b.Roles, b.AsksGameAccount,
            b.Game == PlayerQueueRules.GameLol ? PlayerQueueRules.GameLol : PlayerQueueRules.GameOther);

        [HttpPost("modes")]
        public async Task<IActionResult> CreateMode([FromBody] ModeBody body)
        {
            var (_, ownerId) = await OwnerAsync();
            var r = await _queue.RunAsync(ownerId, true, qc => PlayerQueueStore.CreateModeAsync(qc.Db, ownerId, Input(body), qc.Limits, qc.Now));
            _queue.Invalidate(ownerId);
            return r.Code == "ok" ? Ok(new { success = true, mode = ModeDto(r.Mode!) }) : BadRequest(new { success = false, error = r.Code });
        }

        [HttpPut("modes/{id:long}")]
        public async Task<IActionResult> UpdateMode(long id, [FromBody] ModeBody body)
        {
            var (_, ownerId) = await OwnerAsync();
            var code = await _queue.RunAsync(ownerId, true, qc => PlayerQueueStore.UpdateModeAsync(qc.Db, ownerId, id, Input(body), qc.Now));
            return code == "ok" ? Ok(new { success = true }) : BadRequest(new { success = false, error = code });
        }

        [HttpDelete("modes/{id:long}")]
        public async Task<IActionResult> DeleteMode(long id)
        {
            var (_, ownerId) = await OwnerAsync();
            var code = await _queue.RunAsync(ownerId, true, qc => PlayerQueueStore.DeleteModeAsync(qc.Db, qc.Channel, id, qc.Now));
            return code == "ok" ? Ok(new { success = true }) : BadRequest(new { success = false, error = code });
        }

        // ── Acciones en vivo (con aviso en el chat como el comando, si el ajuste lo pide; a quien le toca se le avisa siempre) ──

        private async Task AnnounceAsync(long ownerId, string? key, Dictionary<string, string>? vars, List<PlayerQueueEntry>? called)
        {
            try
            {
                var cfg = await _queue.ChatConfigAsync(ownerId);
                var general = cfg != null && cfg.Settings.PanelAnnounces ? key : null;
                await _chat.AnnounceSystemAsync(ownerId, general, vars, Array.Empty<(string, PlayerQueueEntry)>(), called ?? new List<PlayerQueueEntry>());
            }
            catch (Exception ex) { _logger.LogWarning(ex, "[PlayerQueue] No se pudo avisar en el chat la acción del panel de {Owner}", ownerId); }
        }

        [HttpPost("open")]
        public Task<IActionResult> Open() => OpenClose(true);

        [HttpPost("close")]
        public Task<IActionResult> Close() => OpenClose(false);

        private async Task<IActionResult> OpenClose(bool open)
        {
            var (_, ownerId) = await OwnerAsync();
            var r = await _queue.RunAsync(ownerId, true, async qc =>
            {
                var was = qc.Channel.IsOpen;
                if (open) await PlayerQueueStore.OpenAsync(qc.Db, qc.Channel, qc.Now);
                else await PlayerQueueStore.CloseAsync(qc.Db, qc.Channel, qc.Now);
                return (was, mode: await PlayerQueueStore.ActiveModeAsync(qc.Db, qc.Channel));
            });
            if (r.was != open)
            {
                await AnnounceAsync(ownerId, open ? "opened" : "closed_now",
                    new() { ["mode"] = r.mode?.Name ?? "", ["slots"] = (r.mode?.Slots ?? 0).ToString() }, null);
                _ = _rewards.OnOpenChangedAsync(ownerId);
            }
            return Ok(new { success = true });
        }

        /// <summary>Terminó la partida (botón «Siguiente»): cuenta para todos los que juegan, como !siguiente.</summary>
        [HttpPost("next")]
        public async Task<IActionResult> Next()
        {
            var (_, ownerId) = await OwnerAsync();
            var r = await _queue.RunAsync(ownerId, false, qc => PlayerQueueStore.MatchFinishedAsync(qc.Db, qc.Channel, qc.Settings, qc.Now));
            if (r == null) return NotFound(new { success = false, error = "not_found" });
            await AnnounceAsync(ownerId, r.Finished.Count == 0 ? "next_none" : "next_done",
                new() { ["finished"] = string.Join(", ", r.Finished.Select(e => e.DisplayName)) }, r.Called);
            return Ok(new { success = true, finished = r.Finished.Count, called = r.Called.Count });
        }

        [HttpPost("clear")]
        public async Task<IActionResult> Clear()
        {
            var (_, ownerId) = await OwnerAsync();
            var count = await _queue.RunAsync(ownerId, false, qc => PlayerQueueStore.ClearAsync(qc.Db, qc.Channel, qc.Now));
            if (count > 0) await AnnounceAsync(ownerId, "cleared", new() { ["count"] = count.ToString() }, null);
            return Ok(new { success = true, count });
        }

        [HttpPost("mode/{id:long}")]
        public async Task<IActionResult> SetMode(long id)
        {
            var (_, ownerId) = await OwnerAsync();
            var r = await _queue.RunAsync(ownerId, true, async qc =>
            {
                var (code, called) = await PlayerQueueStore.SetModeAsync(qc.Db, qc.Channel, qc.Settings, id, qc.Now);
                return (code, called, mode: await PlayerQueueStore.ActiveModeAsync(qc.Db, qc.Channel));
            });
            if (r.code != "ok") return BadRequest(new { success = false, error = r.code });
            await AnnounceAsync(ownerId, "mode_set", new() { ["mode"] = r.mode?.Name ?? "", ["slots"] = (r.mode?.Slots ?? 0).ToString() }, r.called);
            return Ok(new { success = true });
        }

        public sealed record RolesBody(List<string>? Roles);

        [HttpPost("missing-roles")]
        public async Task<IActionResult> MissingRoles([FromBody] RolesBody body)
        {
            var (_, ownerId) = await OwnerAsync();
            var called = await _queue.RunAsync(ownerId, false, qc => PlayerQueueStore.SetMissingRolesAsync(qc.Db, qc.Channel, qc.Settings, body?.Roles ?? new(), qc.Now));
            if (called == null) return NotFound(new { success = false, error = "not_found" });
            await AnnounceAsync(ownerId, null, null, called);
            return Ok(new { success = true });
        }

        [HttpPost("entries/{id:long}/remove")]
        public async Task<IActionResult> Remove(long id)
        {
            var (_, ownerId) = await OwnerAsync();
            var r = await _queue.RunAsync(ownerId, false, qc => PlayerQueueStore.RemoveAsync(qc.Db, qc.Channel, qc.Settings, id, qc.Now));
            if (r.Code != "ok") return BadRequest(new { success = false, error = r.Code ?? "not_found" });
            await AnnounceAsync(ownerId, null, null, r.Called);
            return Ok(new { success = true });
        }

        [HttpPost("entries/{id:long}/skip")]
        public async Task<IActionResult> Skip(long id)
        {
            var (_, ownerId) = await OwnerAsync();
            var r = await _queue.RunAsync(ownerId, false, qc => PlayerQueueStore.SkipAsync(qc.Db, qc.Channel, qc.Settings, id, qc.Now));
            if (r.Code != "ok") return BadRequest(new { success = false, error = r.Code ?? "not_found" });
            await AnnounceAsync(ownerId, null, null, r.Called);
            return Ok(new { success = true });
        }

        [HttpPost("entries/{id:long}/ready")]
        public async Task<IActionResult> MarkReady(long id)
        {
            var (_, ownerId) = await OwnerAsync();
            var code = await _queue.RunAsync(ownerId, false, qc => PlayerQueueStore.MarkReadyAsync(qc.Db, qc.Channel, id, qc.Now));
            return code == "ok" ? Ok(new { success = true }) : BadRequest(new { success = false, error = code ?? "not_found" });
        }

        public sealed record MoveBody(int Index);

        [HttpPost("entries/{id:long}/move")]
        public async Task<IActionResult> Move(long id, [FromBody] MoveBody body)
        {
            var (_, ownerId) = await OwnerAsync();
            var code = await _queue.RunAsync(ownerId, false, qc => PlayerQueueStore.MoveAsync(qc.Db, qc.Channel, id, body?.Index ?? 0, qc.Now));
            return code == "ok" ? Ok(new { success = true }) : BadRequest(new { success = false, error = code ?? "not_found" });
        }

        // ── Historial ──

        /// <summary>Partidas jugadas, las más nuevas primero (sin rankings: decisión del plan §10). days = 0 → todo lo que guarda el plan.</summary>
        [HttpGet("history")]
        public async Task<IActionResult> History([FromQuery] int days = 7, [FromQuery] int page = 1)
        {
            var (_, ownerId) = await OwnerAsync();
            page = Math.Max(1, page);
            const int size = 50;
            var q = _db.PlayerQueuePlays.AsNoTracking().Where(p => p.ChannelOwnerId == ownerId);
            if (days > 0) { var since = DateTime.UtcNow.AddDays(-Math.Min(days, 3650)); q = q.Where(p => p.PlayedAt >= since); }
            var total = await q.CountAsync();
            var rows = await q.OrderByDescending(p => p.PlayedAt).ThenByDescending(p => p.Id).Skip((page - 1) * size).Take(size)
                .Select(p => new { p.Id, p.Platform, p.Login, p.DisplayName, p.ModeName, p.MatchNumber, p.PlayedAt }).ToListAsync();
            return Ok(new { success = true, total, page, pageSize = size, rows });
        }
    }
}
