using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Tasks;
using Decatron.Attributes;
using Decatron.Core.Helpers;
using Decatron.Core.Models.Promo;
using Decatron.Core.Settings;
using Decatron.Data;
using Decatron.Services.Accounts;
using Decatron.Services.Promo;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Decatron.Controllers
{
    /// <summary>
    /// Plantillas propias del streamer en el panel de Promociones (etapa 2, F11a; PLAN.md §14.8): crear (desde cero o duplicando una del dueño, lo arma el
    /// panel), editar y borrar. El diseño pasa por el mismo validador del dueño con los topes del streamer; las imágenes salen de SU galería.
    /// La lista viene en <c>GET api/promo-panel/catalog</c> (<c>ownTemplates</c>).
    /// </summary>
    [ApiController]
    [Authorize]
    [Route("api/promo-panel/own-template")]
    [Decatron.Core.Interfaces.RequiresModule("module.ov_promo")]
    public class PromoOwnTemplatesController : ControllerBase
    {
        private readonly AccountChannelResolver _accounts;
        private readonly PromoCatalogService _catalog;
        private readonly IOptionsMonitor<PromoOverlaySettings> _settings;
        private readonly DecatronDbContext _db;
        private readonly ILogger<PromoOwnTemplatesController> _logger;

        public PromoOwnTemplatesController(AccountChannelResolver accounts, PromoCatalogService catalog, IOptionsMonitor<PromoOverlaySettings> settings,
            DecatronDbContext db, ILogger<PromoOwnTemplatesController> logger)
        {
            _accounts = accounts;
            _catalog = catalog;
            _settings = settings;
            _db = db;
            _logger = logger;
        }

        private long GetChannelOwnerId()
        {
            var sessionChannelId = HttpContext.Session.GetString("ActiveChannelId");
            if (!string.IsNullOrEmpty(sessionChannelId) && long.TryParse(sessionChannelId, out var sessionId)) return sessionId;
            if (long.TryParse(User.FindFirst("ChannelOwnerId")?.Value, out var claimId)) return claimId;
            return long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var n) ? n : 0;
        }

        public class OwnTemplateRequest
        {
            public string? Name { get; set; }
            public string? Zone { get; set; }
            public JsonElement Design { get; set; }
            /// <summary>Plantilla del dueño de la que se duplicó (solo al crear; referencia).</summary>
            public long? SourceTemplateId { get; set; }
        }

        /// <summary>Crea (id = 0) o edita una plantilla propia. Devuelve la plantilla guardada.</summary>
        [HttpPut("{id:long}")]
        [RequirePermission("overlays")]
        public async Task<IActionResult> Save(long id, [FromBody] OwnTemplateRequest req)
        {
            if (!_settings.CurrentValue.Enabled) return NotFound();
            try
            {
                var account = await _accounts.ResolveByUserIdAsync(GetChannelOwnerId());
                if (account == null) return NotFound(new { success = false, message = "Canal no encontrado" });
                var principalId = account.Principal.UserId;
                var snap = await _catalog.GetPublishedAsync();

                PromoOwnTemplate? row = null;
                if (id > 0)
                {
                    row = await _db.PromoOwnTemplates.FirstOrDefaultAsync(t => t.Id == id && t.UserId == principalId);
                    if (row == null) return NotFound(new { success = false, errors = new[] { "ownTemplateNotFound" } });
                }
                else
                {
                    var max = PromoOwnTemplates.MaxTemplates(await TierResolver.GetEffectiveTierAsync(_db, principalId));
                    if (await _db.PromoOwnTemplates.CountAsync(t => t.UserId == principalId) >= max) return BadRequest(new { success = false, errors = new[] { "ownTemplateQuota" } });
                }

                var name = PromoOwnTemplates.CleanName(req.Name);
                var zone = (req.Zone ?? "").Trim().ToLowerInvariant();
                var design = req.Design.ValueKind == JsonValueKind.Object ? req.Design.GetRawText() : null;

                var channel = await PromoMedia.ChannelNameAsync(_db, principalId);
                var owned = await PromoMedia.OwnedImageIdsAsync(_db, channel, PromoDesignValidator.MediaIds(design).ToList());
                // Imágenes del dueño que puede conservar: las de alguna plantilla del dueño o las que ya estaban en esta (si el dueño borró la suya).
                var allowedAssets = PromoOwnTemplates.AssetRefs(snap.Templates.Select(t => t.Design).Append(row?.Design));
                var customVars = PromoVariables.Parse(await _db.PromoChannelSettings.AsNoTracking().Where(c => c.UserId == principalId).Select(c => c.CustomVariables).FirstOrDefaultAsync());
                var errors = PromoOwnTemplates.Validate(name, zone, design, snap.Limits, snap.Zones, customVars.Keys.ToList(), owned, allowedAssets);
                if (row != null && row.Zone != zone && (await _db.PromoOwnCards.AnyAsync(c => c.UserId == principalId && c.OwnTemplateId == row.Id)
                    || await _db.PromoPieceOverrides.AnyAsync(o => o.UserId == principalId && o.OwnTemplateId == row.Id))) errors.Add("ownTemplateZoneInUse");
                if (errors.Count > 0) return BadRequest(new { success = false, errors });

                var before = PromoDesignValidator.MediaIds(row?.Design);
                if (row == null)
                {
                    long? source = req.SourceTemplateId is long s && snap.Templates.Any(t => t.Id == s) ? s : null;
                    row = new PromoOwnTemplate { UserId = principalId, SourceTemplateId = source, CreatedAt = DateTime.UtcNow };
                    _db.PromoOwnTemplates.Add(row);
                }
                row.Name = name; row.Zone = zone; row.Design = design!; row.UpdatedAt = DateTime.UtcNow;
                await AdjustMediaUsageAsync(channel, before, PromoDesignValidator.MediaIds(design));
                await _db.SaveChangesAsync();
                return Ok(new { success = true, template = PromoPanelController.OwnTemplateDto(row) });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error guardando una plantilla propia de promociones");
                return StatusCode(500, new { success = false, message = "Error interno del servidor" });
            }
        }

        /// <summary>Borra una plantilla propia. Sus promos y las piezas del bot que la usaban vuelven a la plantilla del bot (las columnas quedan en null por la clave foránea).</summary>
        [HttpDelete("{id:long}")]
        [RequirePermission("overlays")]
        public async Task<IActionResult> Delete(long id)
        {
            if (!_settings.CurrentValue.Enabled) return NotFound();
            try
            {
                var account = await _accounts.ResolveByUserIdAsync(GetChannelOwnerId());
                if (account == null) return NotFound(new { success = false, message = "Canal no encontrado" });
                var principalId = account.Principal.UserId;
                var row = await _db.PromoOwnTemplates.FirstOrDefaultAsync(t => t.Id == id && t.UserId == principalId);
                if (row != null)
                {
                    var channel = await PromoMedia.ChannelNameAsync(_db, principalId);
                    await AdjustMediaUsageAsync(channel, PromoDesignValidator.MediaIds(row.Design), new HashSet<int>());
                    _db.PromoOwnTemplates.Remove(row);
                    await _db.SaveChangesAsync();
                }
                return Ok(new { success = true });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error borrando una plantilla propia de promociones");
                return StatusCode(500, new { success = false, message = "Error interno del servidor" });
            }
        }

        /// <summary>
        /// Lleva la cuenta de uso de la galería (la que avisa «se usa en N configuraciones» antes de borrar un archivo): suma uno a las imágenes que entran
        /// en la plantilla y resta uno a las que salen. No guarda: lo hace quien llama, junto con la plantilla.
        /// </summary>
        private async Task AdjustMediaUsageAsync(string? channel, HashSet<int> before, HashSet<int> after)
        {
            var changed = before.Union(after).Where(i => before.Contains(i) != after.Contains(i)).ToList();
            if (string.IsNullOrEmpty(channel) || changed.Count == 0) return;
            var files = await _db.TimerMediaFiles.Where(f => changed.Contains(f.Id) && f.ChannelName == channel).ToListAsync();
            foreach (var f in files) f.UsageCount = Math.Max(0, f.UsageCount + (after.Contains(f.Id) ? 1 : -1));
        }
    }
}
