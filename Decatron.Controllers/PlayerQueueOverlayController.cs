using System;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Attributes;
using Decatron.Controllers.Extensions;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.Accounts;
using Decatron.Services.PlayerQueue;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Decatron.Controllers
{
    /// <summary>
    /// Overlay de OBS de la Cola de jugadores (F6, .dev/plans/cola-jugadores/PLAN.md §11). OBS pregunta sin sesión la clave de la
    /// cuenta y el estado público; el panel maneja los diseños guardados (tope por plan), la tarjeta de Decatron y el estado
    /// «Conectado en OBS». La fila de la cuenta principal es la dueña de la cola (igual que PlayerQueueController).
    /// </summary>
    [ApiController]
    public class PlayerQueueOverlayController : ControllerBase
    {
        private readonly DecatronDbContext _db;
        private readonly PlayerQueueOverlay _overlay;
        private readonly PlayerQueueService _queue;
        private readonly AccountChannelResolver _accounts;
        private readonly IEntitlements? _entitlements;
        private readonly ITenantContext _tenant;
        private readonly ILogger<PlayerQueueOverlayController> _logger;

        public PlayerQueueOverlayController(DecatronDbContext db, PlayerQueueOverlay overlay, PlayerQueueService queue, AccountChannelResolver accounts,
            ITenantContext tenant, ILogger<PlayerQueueOverlayController> logger, IEntitlements? entitlements = null)
        {
            _db = db; _overlay = overlay; _queue = queue; _accounts = accounts; _tenant = tenant; _logger = logger; _entitlements = entitlements;
        }

        private async Task<(AccountChannels? Account, long OwnerId)> OwnerAsync()
        {
            var row = this.GetChannelOwnerId();
            var account = await _accounts.ResolveByUserIdAsync(row);
            return (account, account?.Principal.UserId ?? row);
        }

        // ── OBS (sin sesión) ──

        /// <summary>Lo que pregunta OBS al conectarse y en cada reconexión: la clave del grupo y el estado actual de la cola.</summary>
        [AllowAnonymous]
        [HttpGet("api/player-queue/overlay/{alias}")]
        public async Task<IActionResult> Get(string alias, CancellationToken ct)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(alias) || alias.Length > 60) return Ok(new { success = true, found = false });
                var resolved = await _accounts.ResolveAliasAsync(alias.Trim().TrimStart('@'));
                if (resolved == null) return Ok(new { success = true, found = false });
                var key = resolved.Account.OverlayKey;
                if (_entitlements != null && !await _entitlements.HasAsync("module.player_queue", _tenant.TenantId, false, ct))
                    return Ok(new { success = true, found = false, overlayKey = key });
                var snapshot = await _overlay.SnapshotAsync(resolved.Account.Principal.UserId);
                return Ok(new { success = true, found = snapshot != null, overlayKey = key, snapshot });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[PlayerQueue] Error resolviendo el overlay");
                return StatusCode(500, new { success = false });
            }
        }

        // ── Panel ──

        /// <summary>Overlays conectados en OBS ahora, por enlace (Todo, Solo Twitch, Solo Kick), y avisos de fuentes que se pisan.</summary>
        [Authorize]
        [RequiresModule("module.player_queue")]
        [RequirePermission("overlays")]
        [HttpGet("api/player-queue/overlay-status")]
        public async Task<IActionResult> Status()
        {
            var (account, _) = await OwnerAsync();
            if (account == null) return NotFound(new { success = false, error = "not_found" });
            var counts = PlayerQueueOverlay.Counts(account.OverlayKey);
            var warnings = new System.Collections.Generic.List<string>();
            if (counts["all"] > 0 && (counts["twitch"] > 0 || counts["kick"] > 0)) warnings.Add("mixed");
            if (counts.Values.Any(c => c > 1)) warnings.Add("repeated");
            return Ok(new
            {
                success = true, overlayKey = account.OverlayKey, hasTwitch = account.HasTwitch, hasKick = account.HasKick,
                total = counts.Values.Sum(), all = counts["all"], twitch = counts["twitch"], kick = counts["kick"], warnings,
            });
        }

        /// <summary>Diseños guardados, cuál está activo, el tope del plan y la tarjeta de Decatron.</summary>
        [Authorize]
        [RequiresModule("module.player_queue")]
        [RequirePermission("overlays")]
        [HttpGet("api/player-queue/designs")]
        public async Task<IActionResult> Designs()
        {
            var (_, ownerId) = await OwnerAsync();
            var result = await _queue.RunAsync(ownerId, true, async qc =>
            {
                var items = await qc.Db.PlayerQueueDesigns.AsNoTracking().Where(d => d.ChannelOwnerId == ownerId)
                    .OrderBy(d => d.CreatedAt).ThenBy(d => d.Id).ToListAsync();
                return (object)new
                {
                    success = true,
                    max = qc.Limits.MaxDesigns,
                    canHidePromo = qc.Limits.CanHidePromo,
                    showPromo = !qc.Limits.CanHidePromo || qc.Channel.OverlayShowPromo,
                    items = items.Select(Dto),
                };
            }, notify: false);
            return result == null ? NotFound(new { success = false, error = "not_found" }) : Ok(result);
        }

        public sealed class DesignInput
        {
            public string? Name { get; set; }
            public JsonElement? Data { get; set; }
            /// <summary>Al crear: dejarlo como el activo (el que sale en OBS).</summary>
            public bool Activate { get; set; }
        }

        [Authorize]
        [RequiresModule("module.player_queue")]
        [RequirePermission("overlays")]
        [HttpPost("api/player-queue/designs")]
        public async Task<IActionResult> Create([FromBody] DesignInput body)
        {
            var name = PlayerQueueOverlay.CleanName(body?.Name);
            if (name == null) return BadRequest(new { success = false, error = "name_required" });
            var (json, error) = PlayerQueueOverlay.ValidateDesign(body!.Data);
            if (error != null) return BadRequest(new { success = false, error });
            var (_, ownerId) = await OwnerAsync();
            var result = await _queue.RunAsync(ownerId, true, async qc =>
            {
                var count = await qc.Db.PlayerQueueDesigns.CountAsync(d => d.ChannelOwnerId == ownerId);
                if (count >= qc.Limits.MaxDesigns) return ((PlayerQueueDesign?)null, "limit_reached");
                // El primero siempre queda activo: sin diseño activo, OBS usa el de por defecto
                var activate = body.Activate || count == 0;
                if (activate) await DeactivateAllAsync(qc.Db, ownerId);
                var d = new PlayerQueueDesign
                {
                    ChannelOwnerId = ownerId, Name = name, Data = json!, IsActive = activate, CreatedAt = qc.Now, UpdatedAt = qc.Now,
                };
                qc.Db.PlayerQueueDesigns.Add(d);
                await qc.Db.SaveChangesAsync();
                return (d, (string?)null);
            }, notify: false);
            if (result.Item2 != null) return BadRequest(new { success = false, error = result.Item2 });
            if (result.Item1 == null) return NotFound(new { success = false, error = "not_found" });
            if (result.Item1.IsActive) _overlay.Push(ownerId);
            return Ok(new { success = true, item = Dto(result.Item1) });
        }

        [Authorize]
        [RequiresModule("module.player_queue")]
        [RequirePermission("overlays")]
        [HttpPut("api/player-queue/designs/{id:long}")]
        public async Task<IActionResult> Update(long id, [FromBody] DesignInput body)
        {
            string? json = null;
            if (body?.Data != null)
            {
                var (j, error) = PlayerQueueOverlay.ValidateDesign(body.Data);
                if (error != null) return BadRequest(new { success = false, error });
                json = j;
            }
            var name = body?.Name == null ? null : PlayerQueueOverlay.CleanName(body.Name);
            if (body?.Name != null && name == null) return BadRequest(new { success = false, error = "name_required" });
            var (_, ownerId) = await OwnerAsync();
            var d = await _queue.RunAsync(ownerId, false, async qc =>
            {
                var row = await qc.Db.PlayerQueueDesigns.FirstOrDefaultAsync(x => x.Id == id && x.ChannelOwnerId == ownerId);
                if (row == null) return null;
                if (name != null) row.Name = name;
                if (json != null) row.Data = json;
                row.UpdatedAt = qc.Now;
                await qc.Db.SaveChangesAsync();
                return row;
            }, notify: false);
            if (d == null) return NotFound(new { success = false, error = "not_found" });
            if (d.IsActive) _overlay.Push(ownerId);
            return Ok(new { success = true, item = Dto(d) });
        }

        /// <summary>Elige el diseño que sale en OBS.</summary>
        [Authorize]
        [RequiresModule("module.player_queue")]
        [RequirePermission("overlays")]
        [HttpPost("api/player-queue/designs/{id:long}/activate")]
        public async Task<IActionResult> Activate(long id)
        {
            var (_, ownerId) = await OwnerAsync();
            var ok = await _queue.RunAsync(ownerId, false, async qc =>
            {
                var row = await qc.Db.PlayerQueueDesigns.FirstOrDefaultAsync(x => x.Id == id && x.ChannelOwnerId == ownerId);
                if (row == null) return false;
                if (row.IsActive) return true;
                await DeactivateAllAsync(qc.Db, ownerId);
                row.IsActive = true;
                row.UpdatedAt = qc.Now;
                await qc.Db.SaveChangesAsync();
                return true;
            }, notify: false);
            if (!ok) return NotFound(new { success = false, error = "not_found" });
            _overlay.Push(ownerId);
            return Ok(new { success = true });
        }

        /// <summary>Borra un diseño. Si era el activo, pasa a activo el más antiguo que quede (o el de por defecto si no queda ninguno).</summary>
        [Authorize]
        [RequiresModule("module.player_queue")]
        [RequirePermission("overlays")]
        [HttpDelete("api/player-queue/designs/{id:long}")]
        public async Task<IActionResult> Delete(long id)
        {
            var (_, ownerId) = await OwnerAsync();
            var ok = await _queue.RunAsync(ownerId, false, async qc =>
            {
                var row = await qc.Db.PlayerQueueDesigns.FirstOrDefaultAsync(x => x.Id == id && x.ChannelOwnerId == ownerId);
                if (row == null) return false;
                var wasActive = row.IsActive;
                qc.Db.PlayerQueueDesigns.Remove(row);
                await qc.Db.SaveChangesAsync();
                if (wasActive)
                {
                    var next = await qc.Db.PlayerQueueDesigns.Where(x => x.ChannelOwnerId == ownerId).OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).FirstOrDefaultAsync();
                    if (next != null) { next.IsActive = true; next.UpdatedAt = qc.Now; await qc.Db.SaveChangesAsync(); }
                }
                return true;
            }, notify: false);
            if (!ok) return NotFound(new { success = false, error = "not_found" });
            _overlay.Push(ownerId);
            return Ok(new { success = true });
        }

        public sealed class PromoInput { public bool Show { get; set; } = true; }

        /// <summary>Mostrar u ocultar la tarjeta de Decatron. En el plan gratis sale siempre.</summary>
        [Authorize]
        [RequiresModule("module.player_queue")]
        [RequirePermission("overlays")]
        [HttpPut("api/player-queue/overlay-promo")]
        public async Task<IActionResult> Promo([FromBody] PromoInput body)
        {
            var (_, ownerId) = await OwnerAsync();
            var result = await _queue.RunAsync(ownerId, true, async qc =>
            {
                if (!qc.Limits.CanHidePromo) return "plan_required";
                qc.Channel.OverlayShowPromo = body?.Show ?? true;
                qc.Channel.UpdatedAt = qc.Now;
                await qc.Db.SaveChangesAsync();
                return "";
            }, notify: false);
            if (result == null) return NotFound(new { success = false, error = "not_found" });
            if (result.Length > 0) return StatusCode(403, new { success = false, error = result });
            _overlay.Push(ownerId);
            return Ok(new { success = true, showPromo = body?.Show ?? true });
        }

        private static async Task DeactivateAllAsync(DecatronDbContext db, long ownerId)
        {
            var active = await db.PlayerQueueDesigns.Where(x => x.ChannelOwnerId == ownerId && x.IsActive).ToListAsync();
            foreach (var a in active) a.IsActive = false;
            // Se guarda antes de activar otro: el índice único parcial no deja dos activos ni dentro del mismo guardado
            if (active.Count > 0) await db.SaveChangesAsync();
        }

        private static object Dto(PlayerQueueDesign d) => new
        {
            d.Id, d.Name, d.IsActive, data = PlayerQueueOverlay.ParseDesign(d.Data), d.UpdatedAt,
        };
    }
}
