using System;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Attributes;
using Decatron.Controllers.Extensions;
using Decatron.Core.Interfaces;
using Decatron.Data;
using Decatron.Services.GiftTree;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Decatron.Controllers
{
    /// <summary>
    /// Overlay de OBS del Árbol de regalos (A6, .dev/plans/arbol-regalos). La fuente de OBS pregunta sin sesión la clave del grupo
    /// y la foto del árbol; el panel consulta si hay un overlay conectado y manda avisos de prueba.
    /// </summary>
    [ApiController]
    public class GiftTreeOverlayController : ControllerBase
    {
        private readonly DecatronDbContext _db;
        private readonly ITenantContext _tenant;
        private readonly GiftTreeOverlayService _overlay;
        private readonly ILogger<GiftTreeOverlayController> _logger;

        public GiftTreeOverlayController(DecatronDbContext db, ITenantContext tenant, GiftTreeOverlayService overlay, ILogger<GiftTreeOverlayController> logger)
        {
            _db = db; _tenant = tenant; _overlay = overlay; _logger = logger;
        }

        private long UserId => long.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : 0;

        private bool Available(long ownerId) => _overlay.ChannelAvailable(_tenant.TenantId, ownerId) || _overlay.ChannelAvailable(_tenant.TenantId, UserId);

        /// <summary>Lo que pregunta OBS al conectarse y en cada reconexión: a qué grupo unirse y la foto actual del árbol.</summary>
        [AllowAnonymous]
        [HttpGet("api/gift-tree/overlay/{alias}")]
        public async Task<IActionResult> Get(string alias, CancellationToken ct)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(alias) || alias.Length > 60) return Ok(new { success = true, found = false });
                var resolved = await _overlay.ResolveAsync(_db, alias.Trim().TrimStart('@'), ct);
                if (resolved == null) return Ok(new { success = true, found = false });
                var (key, ev) = resolved.Value;
                if (ev == null || !_overlay.ChannelAvailable(_tenant.TenantId, ev.ChannelOwnerId))
                    return Ok(new { success = true, found = false, overlayKey = key });
                return Ok(new { success = true, found = true, overlayKey = key, snapshot = await _overlay.BuildSnapshotAsync(_db, ev, ct) });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[GiftTree] Error resolviendo el overlay");
                return StatusCode(500, new { success = false });
            }
        }

        /// <summary>Si la fuente de OBS está conectada (chip «Conectado en OBS» del panel) y la clave del enlace.</summary>
        [Authorize]
        [RequiresModule("module.tips")]
        [RequirePermission("overlays")]
        [HttpGet("api/gift-tree/overlay-status")]
        public async Task<IActionResult> Status()
        {
            var ownerId = this.GetChannelOwnerId();
            if (!Available(ownerId)) return NotFound(new { error = "not_available" });
            var s = await _overlay.StatusAsync(_db, ownerId);
            if (s == null) return NotFound(new { error = "channel_not_found" });
            var count = s.Value.Count;
            return Ok(new
            {
                success = true, overlayKey = s.Value.Key, total = count, all = count, twitch = 0, kick = 0,
                warnings = count > 1 ? new[] { "repeated" } : Array.Empty<string>(),
            });
        }

        public sealed class SimulateInput { public string Kind { get; set; } = ""; }

        /// <summary>Aviso de ejemplo en el overlay (regalo nuevo, apertura, estrella o meta). No toca la base ni gasta voz.</summary>
        [Authorize]
        [RequiresModule("module.tips")]
        [RequirePermission("overlays")]
        [HttpPost("api/gift-tree/overlay-simulate")]
        public async Task<IActionResult> Simulate([FromBody] SimulateInput body, CancellationToken ct)
        {
            var ownerId = this.GetChannelOwnerId();
            if (!Available(ownerId)) return NotFound(new { error = "not_available" });
            var error = await _overlay.SimulateAsync(_db, ownerId, (body?.Kind ?? "").Trim().ToLowerInvariant(), ct);
            if (error != null) return BadRequest(new { error });
            return Ok(new { success = true });
        }
    }
}
