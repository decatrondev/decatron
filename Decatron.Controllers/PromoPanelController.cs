using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Decatron.Attributes;
using Decatron.Core.Helpers;
using Decatron.Core.Models.Promo;
using Decatron.Core.Settings;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;
using Decatron.Hubs;
using Decatron.Services;
using Decatron.Services.Accounts;
using Decatron.Services.Promo;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Decatron.Controllers
{
    /// <summary>
    /// Panel del streamer del overlay de Promociones (/overlays/promo): su clave de overlay, qué fuentes tiene conectadas en OBS y
    /// qué piezas del catálogo se están mostrando. Solo lectura por ahora; lo que el streamer personaliza llega en la fase siguiente.
    /// </summary>
    [ApiController]
    [Authorize]
    [Route("api/promo-panel")]
    [Decatron.Core.Interfaces.RequiresModule("module.ov_promo")]
    public class PromoPanelController : ControllerBase
    {
        public const string OverlayType = "promo";

        private readonly AccountChannelResolver _accounts;
        private readonly PromoCatalogService _catalog;
        private readonly IOptionsMonitor<PromoOverlaySettings> _settings;
        private readonly DecatronDbContext _db;
        private readonly CommandService _commands;
        private readonly PromoCommandService _promoCommand;
        private readonly PromoAudienceService _audience;
        private readonly ILogger<PromoPanelController> _logger;
        private readonly Microsoft.AspNetCore.Hosting.IWebHostEnvironment _env;
        private readonly PublicCommandListService _commandList;

        public PromoPanelController(AccountChannelResolver accounts, PromoCatalogService catalog,
            IOptionsMonitor<PromoOverlaySettings> settings, DecatronDbContext db, CommandService commands,
            PromoCommandService promoCommand, PromoAudienceService audience, ILogger<PromoPanelController> logger, Microsoft.AspNetCore.Hosting.IWebHostEnvironment env,
            PublicCommandListService commandList)
        {
            _commandList = commandList;
            _env = env;
            _audience = audience;
            _accounts = accounts;
            _catalog = catalog;
            _settings = settings;
            _db = db;
            _commands = commands;
            _promoCommand = promoCommand;
            _logger = logger;
        }

        private long GetChannelOwnerId()
        {
            var sessionChannelId = HttpContext.Session.GetString("ActiveChannelId");
            if (!string.IsNullOrEmpty(sessionChannelId) && long.TryParse(sessionChannelId, out var sessionId)) return sessionId;
            if (long.TryParse(User.FindFirst("ChannelOwnerId")?.Value, out var claimId)) return claimId;
            return long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var n) ? n : 0;
        }

        /// <summary>Clave de la cuenta, canales vinculados y cuántas fuentes del overlay hay conectadas en OBS (por variante) y si se pisan.</summary>
        [HttpGet("status")]
        [RequirePermission("overlays")]
        public async Task<IActionResult> Status()
        {
            if (!_settings.CurrentValue.Enabled) return NotFound();
            try
            {
                var account = await _accounts.ResolveByUserIdAsync(GetChannelOwnerId());
                if (account == null) return NotFound(new { success = false, message = "Canal no encontrado" });

                var counts = OverlayHub.CountOverlayVariants(account.OverlayKey, OverlayType);
                var warnings = new System.Collections.Generic.List<string>();
                if (counts["all"] > 0 && (counts["twitch"] > 0 || counts["kick"] > 0)) warnings.Add("mixed");
                if (counts.Values.Any(c => c > 1)) warnings.Add("repeated");
                return Ok(new
                {
                    success = true,
                    total = counts.Values.Sum(),
                    all = counts["all"], twitch = counts["twitch"], kick = counts["kick"],
                    warnings,
                    overlayKey = account.OverlayKey,
                    hasTwitch = account.HasTwitch,
                    hasKick = account.HasKick,
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error obteniendo el estado del overlay de promociones");
                return StatusCode(500, new { success = false, message = "Error interno del servidor" });
            }
        }

        /// <summary>Las piezas publicadas que le tocan a este canal (mismas reglas que la rotación), las zonas y los topes.</summary>
        [HttpGet("catalog")]
        [RequirePermission("overlays")]
        public async Task<IActionResult> Catalog()
        {
            if (!_settings.CurrentValue.Enabled) return NotFound();
            try
            {
                var account = await _accounts.ResolveByUserIdAsync(GetChannelOwnerId());
                if (account == null) return NotFound(new { success = false, message = "Canal no encontrado" });
                var snap = await _catalog.GetPublishedAsync();
                var principalId = account.Principal.UserId;
                var prefs = await _db.PromoChannelSettings.AsNoTracking().FirstOrDefaultAsync(c => c.UserId == principalId);
                var logins = account.Members.Select(m => m.Login).ToList();
                var tier = await TierResolver.GetEffectiveTierAsync(_db, principalId);
                var pinnedLocked = PromoFreeMinimum.IsFree(tier); // plan gratis: piezas fijas obligatorias (PromoFreeMinimum)
                var mine = logins.Select(l => l.ToLowerInvariant()).ToHashSet();
                var ownTemplates = await _db.PromoOwnTemplates.AsNoTracking().Where(t => t.UserId == principalId).OrderBy(t => t.Id).ToListAsync();
                var pieces = snap.Pieces
                    .Where(p => p.Kind != PromoPlayback.EmergencyKind)
                    .Where(p => p.Origin != "tercero" || (prefs?.AcceptThirdParty ?? false))
                    .Where(p => string.IsNullOrWhiteSpace(p.OnlyChannels)
                        || p.OnlyChannels.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Any(c => mine.Contains(c.ToLowerInvariant())))
                    .Select(p => new
                    {
                        p.Id, p.Kind, p.TitleEs, p.TitleEn, p.BodyEs, p.BodyEn, p.Zone, p.Platforms, p.DurationSeconds, p.Priority, p.Weight,
                        p.StartsAt, p.EndsAt, p.TemplateId, p.LinkUrl, p.ShowQr, p.ImageUrl, p.Icon, p.IsPinned, p.Origin, p.AdvertiserName,
                    });
                return Ok(new
                {
                    success = true,
                    pieces,
                    templates = snap.Templates.Select(t => new { t.Id, t.Zone, t.NameEs, t.NameEn, design = System.Text.Json.JsonDocument.Parse(t.Design).RootElement }),
                    zones = snap.Zones.Select(z => new { z.Key, z.NameEs, z.NameEn, z.Anchor, z.MarginX, z.MarginY }),
                    limits = new
                    {
                        snap.Limits.MinGapSeconds, snap.Limits.HourlyCapSeconds, snap.Limits.MinDurationSeconds, snap.Limits.MaxDurationSeconds,
                        snap.Limits.MinScalePercent, snap.Limits.MaxScalePercent, snap.Limits.MaxZoneMargin, snap.Limits.BotPerOwn, snap.Limits.OwnMinIntervalMinutes, snap.Limits.OneAtATime, snap.Limits.FreeMinIntervalMinutes, snap.Limits.FreeMinDurationSeconds, snap.Limits.CommandsAutoCount,
                        snap.Limits.OwnTplMaxWidth, snap.Limits.OwnTplMaxHeight, snap.Limits.OwnTplMaxElements, snap.Limits.OwnTplMaxKb,
                        snap.Limits.FreeLockCanvasPercent, snap.Limits.FreeLockTitlePx, snap.Limits.FreeLockQrPx, snap.Limits.FreeLockLinkPx,
                    },
                    pieceOverrides = await _db.PromoPieceOverrides.AsNoTracking().Where(o => o.UserId == principalId)
                        .Select(o => new { o.PieceId, o.DurationSeconds, o.TemplateId, o.ScalePercent, o.OwnTemplateId }).ToListAsync(),
                    ownCards = (await _db.PromoOwnCards.AsNoTracking().Where(c => c.UserId == principalId).OrderBy(c => c.Id).ToListAsync())
                        .Select(c => new { c.Id, c.Title, c.Body, c.Icon, c.LinkUrl, c.ShowQr, c.Zone, c.TemplateId, c.OwnTemplateId, c.DurationSeconds, c.IntervalMinutes, c.IsEnabled, c.HiddenByAdmin, imageUrl = c.ImageMediaId != null ? c.ImageUrl : null }),
                    ownQuota = new { max = PromoOwnCards.MaxCards(tier) },
                    ownTemplates = ownTemplates.Select(OwnTemplateDto),
                    ownTemplateQuota = new { max = PromoOwnTemplates.MaxTemplates(tier) },
                    // Imágenes de su galería que usan sus plantillas ("media:<id>" → dirección); una borrada de la galería no aparece y el panel avisa.
                    mediaImages = await PromoMedia.ImagesAsync(_db, await MediaChannelNameAsync(principalId), ownTemplates.SelectMany(t => PromoDesignValidator.MediaIds(t.Design)).Distinct().ToList()),
                    freeMinimum = new { active = pinnedLocked, intervalMinutes = snap.Limits.FreeMinIntervalMinutes, durationSeconds = snap.Limits.FreeMinDurationSeconds },
                    commands = await CommandsDtoAsync(principalId, prefs, snap.Limits),
                    variables = new { values = PromoVariables.Parse(prefs?.CustomVariables), max = PromoVariables.MaxCount(tier) },
                    templateOverrides = (await _db.PromoTemplateOverrides.AsNoTracking().Where(o => o.UserId == principalId).ToListAsync())
                        .Select(o => new { o.TemplateId, values = PromoSlots.Sanitize(snap.Templates.FirstOrDefault(t => t.Id == o.TemplateId)?.Design, PromoSlots.ParseStyle(o.Style)) }),
                    zoneOverrides = await _db.PromoZoneOverrides.AsNoTracking().Where(o => o.UserId == principalId)
                        .Select(o => new { o.ZoneKey, o.Anchor, o.MarginX, o.MarginY }).ToListAsync(),
                    views = await _catalog.GetChannelViewsAsync(principalId),
                    audience = _audience.Status(principalId, account.TwitchId, account.KickId),
                    mine = new { paused = prefs?.Paused ?? false, acceptThirdParty = prefs?.AcceptThirdParty ?? false, disabledPieces = PromoPlayback.EffectiveDisabled(PromoPlayback.DisabledIds(prefs), snap.Pieces, pinnedLocked), minGapSeconds = prefs?.MinGapSeconds, hourlyCapSeconds = prefs?.HourlyCapSeconds,
                    command = new { enabled = prefs?.CmdEnabled ?? false, name = prefs?.CmdName ?? PromoCommand.DefaultName, cooldownSeconds = prefs?.CmdCooldownSeconds ?? 10, minRole = prefs?.CmdMinRole ?? "moderator" },
                    triggers = new
                    {
                        start = TriggerDto(PromoTriggers.Of(prefs, PromoTriggers.Start)),
                        raid = TriggerDto(PromoTriggers.Of(prefs, PromoTriggers.Raid)),
                    } },
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error obteniendo el catálogo de promociones del streamer");
                return StatusCode(500, new { success = false, message = "Error interno del servidor" });
            }
        }

        /// <summary>La plantilla del bot que usaría una pieza: la que eligió el streamer si sirve, la de la pieza o la primera de su zona.</summary>
        public static PromoTemplate? BotTemplateOf(PromoCatalogService.PublishedSnapshot snap, PromoPiece piece, long? chosen) =>
            (chosen is long c ? snap.Templates.FirstOrDefault(t => t.Id == c && t.IsEnabled && t.Zone == piece.Zone) : null)
            ?? (piece.TemplateId != null ? snap.Templates.FirstOrDefault(t => t.Id == piece.TemplateId) : null)
            ?? snap.Templates.FirstOrDefault(t => t.Zone == piece.Zone);

        /// <summary>Tamaño del lienzo de un diseño (0×0 si no se puede leer).</summary>
        public static (int w, int h) CanvasOf(string design)
        {
            try
            {
                using var d = System.Text.Json.JsonDocument.Parse(design);
                var c = d.RootElement.GetProperty("canvas");
                return ((int)c.GetProperty("width").GetDouble(), (int)c.GetProperty("height").GetDouble());
            }
            catch (Exception) { return (0, 0); }
        }

        /// <summary>Una plantilla propia como la lee el panel (el diseño ya como objeto).</summary>
        public static object OwnTemplateDto(PromoOwnTemplate t) => new
        {
            t.Id, t.Name, t.Zone, t.SourceTemplateId, t.HiddenByAdmin, t.UpdatedAt,
            design = System.Text.Json.JsonDocument.Parse(t.Design).RootElement,
        };

        /// <summary>Estado de la publicidad de terceros del canal (directo, espectadores, contenido de marca). Al pedirlo, se muestrea la cuenta si el dato venció.</summary>
        [HttpGet("audience")]
        [RequirePermission("overlays")]
        public async Task<IActionResult> Audience()
        {
            if (!_settings.CurrentValue.Enabled) return NotFound();
            var account = await _accounts.ResolveByUserIdAsync(GetChannelOwnerId());
            if (account == null) return NotFound(new { success = false, message = "Canal no encontrado" });
            return Ok(new { success = true, audience = _audience.Status(account.Principal.UserId, account.TwitchId, account.KickId) });
        }

        /// <summary>Estadísticas del canal: entregas y tiempo en pantalla por día, ranking de piezas y de tarjetas propias. days = 7, 30 o 90.</summary>
        [HttpGet("stats")]
        [RequirePermission("overlays")]
        public async Task<IActionResult> Stats([FromQuery] int days = 30)
        {
            if (!_settings.CurrentValue.Enabled) return NotFound();
            try
            {
                var account = await _accounts.ResolveByUserIdAsync(GetChannelOwnerId());
                if (account == null) return NotFound(new { success = false, message = "Canal no encontrado" });
                return Ok(new { success = true, stats = await _catalog.GetChannelStatsAsync(account.Principal.UserId, days) });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error obteniendo las estadísticas de promociones del streamer");
                return StatusCode(500, new { success = false, message = "Error interno del servidor" });
            }
        }

        /// <summary>
        /// «Mostrar ahora»: deja la pieza (del bot si id &gt; 0, tarjeta propia si id &lt; 0, igual que en el overlay) pedida en su zona y el overlay la saca en
        /// su próxima consulta, aunque el streamer la tenga apagada o el overlay en pausa. Misma regla que `!dpromo mostrar`.
        /// </summary>
        [HttpPost("show/{pieceId:long}")]
        [RequirePermission("overlays")]
        public async Task<IActionResult> ShowNow(long pieceId)
        {
            if (!_settings.CurrentValue.Enabled) return NotFound();
            try
            {
                var account = await _accounts.ResolveByUserIdAsync(GetChannelOwnerId());
                if (account == null) return NotFound(new { success = false, message = "Canal no encontrado" });
                var principalId = account.Principal.UserId;
                var snap = await _catalog.GetPublishedAsync();
                var now = DateTime.UtcNow;
                PromoPiece? piece;
                if (PromoOwnCards.IsOwnPieceId(pieceId))
                {
                    var card = await _db.PromoOwnCards.AsNoTracking().FirstOrDefaultAsync(c => c.Id == -pieceId && c.UserId == principalId && !c.HiddenByAdmin);
                    piece = card == null ? null : PromoOwnCards.ToPiece(card, snap.Templates, snap.Limits);
                    if (piece?.TemplateId == null) piece = null;
                }
                else
                {
                    var logins = account.Members.Select(m => m.Login).ToList();
                    var accept = await _db.PromoChannelSettings.AsNoTracking().Where(c => c.UserId == principalId).Select(c => c.AcceptThirdParty).FirstOrDefaultAsync();
                    piece = snap.Pieces.FirstOrDefault(p => p.Id == pieceId && p.Kind != PromoPlayback.EmergencyKind && PromoPlayback.IsEligible(p, p.Zone, "all", logins, now, accept));
                }
                if (piece == null) return NotFound(new { success = false, errors = new[] { "pieceNotFound" } });
                PromoCommand.Force(PromoPlayback.StateOf(account.OverlayKey), piece, now);
                return Ok(new { success = true });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error mostrando una pieza de promociones ahora");
                return StatusCode(500, new { success = false, message = "Error interno del servidor" });
            }
        }

        public record PieceOverrideRequest(int? DurationSeconds, long? TemplateId, int? ScalePercent, long? OwnTemplateId = null);
        public record ZoneOverrideRequest(string Anchor, int MarginX, int MarginY);
        public record OwnCardRequest(string? Title, string? Body, string? Icon, string? LinkUrl, bool ShowQr, string? Zone, long? TemplateId, int DurationSeconds, int IntervalMinutes, bool IsEnabled, long? OwnTemplateId = null);

        /// <summary>Crea (id = 0) o edita una tarjeta propia del streamer. Solo texto; sale únicamente en su canal.</summary>
        [HttpPut("card/{id:long}")]
        [RequirePermission("overlays")]
        public async Task<IActionResult> SaveCard(long id, [FromBody] OwnCardRequest req)
        {
            if (!_settings.CurrentValue.Enabled) return NotFound();
            try
            {
                var account = await _accounts.ResolveByUserIdAsync(GetChannelOwnerId());
                if (account == null) return NotFound(new { success = false, message = "Canal no encontrado" });
                var principalId = account.Principal.UserId;
                var snap = await _catalog.GetPublishedAsync();
                PromoOwnCard? row = null;
                if (id > 0)
                {
                    row = await _db.PromoOwnCards.FirstOrDefaultAsync(c => c.Id == id && c.UserId == principalId);
                    if (row == null) return NotFound(new { success = false, message = "Tarjeta no encontrada" });
                }
                else
                {
                    var max = PromoOwnCards.MaxCards(await TierResolver.GetEffectiveTierAsync(_db, principalId));
                    if (await _db.PromoOwnCards.CountAsync(c => c.UserId == principalId) >= max) return BadRequest(new { success = false, errors = new[] { "cardQuota" } });
                }
                var draft = new PromoOwnCard
                {
                    Title = req.Title ?? "", Body = req.Body ?? "", Icon = req.Icon, LinkUrl = req.LinkUrl, ShowQr = req.ShowQr, Zone = req.Zone ?? "",
                    TemplateId = req.TemplateId, DurationSeconds = req.DurationSeconds, IntervalMinutes = req.IntervalMinutes, IsEnabled = req.IsEnabled,
                };
                PromoOwnCards.Normalize(draft);
                var customVars = PromoVariables.Parse(await _db.PromoChannelSettings.AsNoTracking().Where(c => c.UserId == principalId).Select(c => c.CustomVariables).FirstOrDefaultAsync());
                var errors = PromoOwnCards.Validate(draft, snap.Limits, snap.Zones, customVars.Keys.ToList());
                if (draft.TemplateId is long t && !snap.Templates.Any(x => x.Id == t && x.IsEnabled && x.Zone == draft.Zone)) errors.Add("templateInvalid");
                // Plantilla propia (F11a): tiene que ser suya, de la misma zona y no estar oculta por el dueño.
                // Si ya la tenía elegida y el dueño la ocultó después, se puede guardar igual (la promo sale con la del bot mientras siga oculta).
                if (req.OwnTemplateId is long ot && !await _db.PromoOwnTemplates.AnyAsync(x => x.Id == ot && x.UserId == principalId && x.Zone == draft.Zone && (!x.HiddenByAdmin || (row != null && row.OwnTemplateId == ot)))) errors.Add("ownTemplateInvalid");
                if (errors.Count > 0) return BadRequest(new { success = false, errors });

                if (row == null) { row = new PromoOwnCard { UserId = principalId }; _db.PromoOwnCards.Add(row); }
                row.Title = draft.Title; row.Body = draft.Body; row.Icon = draft.Icon; row.LinkUrl = draft.LinkUrl; row.ShowQr = draft.ShowQr; row.Zone = draft.Zone;
                row.TemplateId = draft.TemplateId; row.OwnTemplateId = req.OwnTemplateId; row.DurationSeconds = draft.DurationSeconds; row.IntervalMinutes = draft.IntervalMinutes; row.IsEnabled = draft.IsEnabled;
                row.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync();
                return Ok(new { success = true, id = row.Id });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error guardando una tarjeta propia de promociones");
                return StatusCode(500, new { success = false, message = "Error interno del servidor" });
            }
        }

        [HttpDelete("card/{id:long}")]
        [RequirePermission("overlays")]
        public async Task<IActionResult> DeleteCard(long id)
        {
            if (!_settings.CurrentValue.Enabled) return NotFound();
            try
            {
                var account = await _accounts.ResolveByUserIdAsync(GetChannelOwnerId());
                if (account == null) return NotFound(new { success = false, message = "Canal no encontrado" });
                var principalId = account.Principal.UserId;
                var row = await _db.PromoOwnCards.FirstOrDefaultAsync(c => c.Id == id && c.UserId == principalId);
                if (row != null)
                {
                    var media = row.ImageMediaId is int mid ? await _db.TimerMediaFiles.FirstOrDefaultAsync(m => m.Id == mid) : null;
                    _db.PromoOwnCards.Remove(row);
                    if (media != null) _db.TimerMediaFiles.Remove(media);
                    await _db.SaveChangesAsync();
                    PromoCardImageFiles.TryDelete(_env.ContentRootPath, media?.FilePath);
                }
                return Ok(new { success = true });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error borrando una tarjeta propia de promociones");
                return StatusCode(500, new { success = false, message = "Error interno del servidor" });
            }
        }

        /// <summary>Mismo nombre de canal con el que la biblioteca de medios guarda los archivos de la cuenta (Twitch si lo hay, si no Kick).</summary>
        private Task<string?> MediaChannelNameAsync(long userId) => PromoMedia.ChannelNameAsync(_db, userId);

        /// <summary>
        /// Sube o reemplaza la imagen de una tarjeta propia. PNG, JPG o WebP reales, hasta 1 MB y 1024 px; se reprocesa a WebP (sin metadatos), con nombre aleatorio,
        /// y se registra en la biblioteca de medios (categoría «promo»), así que cuenta contra la cuota de almacenamiento del plan igual que cualquier otro medio.
        /// </summary>
        [HttpPost("card/{id:long}/image")]
        [RequirePermission("overlays")]
        [RequestSizeLimit(2 * 1024 * 1024)]
        public async Task<IActionResult> UploadCardImage(long id, [FromForm] Microsoft.AspNetCore.Http.IFormFile? file)
        {
            if (!_settings.CurrentValue.Enabled) return NotFound();
            string? newPath = null;
            try
            {
                var account = await _accounts.ResolveByUserIdAsync(GetChannelOwnerId());
                if (account == null) return NotFound(new { success = false, message = "Canal no encontrado" });
                var principalId = account.Principal.UserId;
                var card = await _db.PromoOwnCards.FirstOrDefaultAsync(c => c.Id == id && c.UserId == principalId);
                if (card == null) return NotFound(new { success = false, message = "Tarjeta no encontrada" });
                if (file == null) return BadRequest(new { success = false, errors = new[] { "empty" } });

                PromoImage.Result img;
                await using (var stream = file.OpenReadStream()) img = PromoImage.Process(stream, file.Length);
                if (img.Webp == null) return BadRequest(new { success = false, errors = new[] { img.Error ?? "notImage" } });

                var channel = await MediaChannelNameAsync(principalId);
                if (string.IsNullOrEmpty(channel)) return NotFound(new { success = false, message = "Canal no encontrado" });

                var old = card.ImageMediaId is int oid ? await _db.TimerMediaFiles.FirstOrDefaultAsync(m => m.Id == oid) : null;
                // Misma cuota que el resto de la biblioteca: la del tier de la cuenta y el tope de almacenamiento del plan de la plataforma.
                var used = (await _db.TimerMediaFiles.Where(f => f.ChannelName == channel).SumAsync(f => (long?)f.FileSize) ?? 0) - (old?.FileSize ?? 0);
                var limit = await TierResolver.GetStorageBytesLimitAsync(_db, await TierResolver.GetEffectiveTierAsync(_db, principalId));
                if (limit != TierResolver.Unlimited && used + img.Webp.Length > limit) return BadRequest(new { success = false, errors = new[] { "storageFull" } });
                var planQuota = await Decatron.Services.Tenancy.StorageQuota.CheckUploadAsync(HttpContext.RequestServices.GetService<Decatron.Core.Interfaces.IEntitlements>(), _db, img.Webp.Length,
                    HttpContext.RequestServices.GetService<Decatron.Core.Interfaces.ITenantContext>()?.TenantId);
                if (!planQuota.IsAllowed) return StatusCode(403, new { success = false, errors = new[] { "quotaReached" } });

                var folder = PromoCardImageFiles.Folder(_env.ContentRootPath, channel);
                System.IO.Directory.CreateDirectory(folder);
                var fileName = PromoCardImageFiles.NewFileName();
                newPath = System.IO.Path.Combine(folder, fileName);
                await System.IO.File.WriteAllBytesAsync(newPath, img.Webp);

                var media = new Decatron.Core.Models.TimerMediaFile
                {
                    ChannelName = channel, UserId = principalId, FileType = "image", FilePath = newPath,
                    OriginalFileName = $"promo-tarjeta-{card.Id}.webp", FileName = fileName, Category = PromoCardImageFiles.Category,
                    FileSize = img.Webp.Length, UsageCount = 1, UploadedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow,
                };
                _db.TimerMediaFiles.Add(media);
                if (old != null) _db.TimerMediaFiles.Remove(old);
                await _db.SaveChangesAsync();
                card.ImageMediaId = media.Id;
                card.ImageUrl = PromoCardImageFiles.PublicUrl(channel, fileName);
                card.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync();
                PromoCardImageFiles.TryDelete(_env.ContentRootPath, old?.FilePath);
                return Ok(new { success = true, imageUrl = card.ImageUrl, width = img.Width, height = img.Height, bytes = img.Webp.Length });
            }
            catch (Exception ex)
            {
                PromoCardImageFiles.TryDelete(_env.ContentRootPath, newPath);
                _logger.LogError(ex, "Error subiendo la imagen de una tarjeta propia de promociones");
                return StatusCode(500, new { success = false, message = "Error interno del servidor" });
            }
        }

        /// <summary>Quita la imagen de una tarjeta propia (borra el archivo y libera la cuota). La tarjeta queda con su texto.</summary>
        [HttpDelete("card/{id:long}/image")]
        [RequirePermission("overlays")]
        public async Task<IActionResult> DeleteCardImage(long id)
        {
            if (!_settings.CurrentValue.Enabled) return NotFound();
            try
            {
                var account = await _accounts.ResolveByUserIdAsync(GetChannelOwnerId());
                if (account == null) return NotFound(new { success = false, message = "Canal no encontrado" });
                var principalId = account.Principal.UserId;
                var card = await _db.PromoOwnCards.FirstOrDefaultAsync(c => c.Id == id && c.UserId == principalId);
                if (card == null) return NotFound(new { success = false, message = "Tarjeta no encontrada" });
                var media = card.ImageMediaId is int mid ? await _db.TimerMediaFiles.FirstOrDefaultAsync(m => m.Id == mid) : null;
                card.ImageMediaId = null; card.ImageUrl = null; card.UpdatedAt = DateTime.UtcNow;
                if (media != null) _db.TimerMediaFiles.Remove(media);
                await _db.SaveChangesAsync();
                PromoCardImageFiles.TryDelete(_env.ContentRootPath, media?.FilePath);
                return Ok(new { success = true });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error quitando la imagen de una tarjeta propia de promociones");
                return StatusCode(500, new { success = false, message = "Error interno del servidor" });
            }
        }

        public record TemplateStyleRequest(System.Collections.Generic.Dictionary<string, string>? Values);

        /// <summary>Colores, textos y tipografía que el streamer elige para una plantilla, solo entre los ajustes que el dueño declaró. Vacío = vuelve al valor del dueño.</summary>
        [HttpPut("template/{templateId:long}")]
        [RequirePermission("overlays")]
        public async Task<IActionResult> SaveTemplateStyle(long templateId, [FromBody] TemplateStyleRequest req)
        {
            if (!_settings.CurrentValue.Enabled) return NotFound();
            try
            {
                var account = await _accounts.ResolveByUserIdAsync(GetChannelOwnerId());
                if (account == null) return NotFound(new { success = false, message = "Canal no encontrado" });
                var snap = await _catalog.GetPublishedAsync();
                var template = snap.Templates.FirstOrDefault(t => t.Id == templateId);
                if (template == null) return NotFound(new { success = false, message = "Plantilla no encontrada" });
                var errors = PromoSlots.ValidateValues(template.Design, req.Values);
                if (errors.Count > 0) return BadRequest(new { success = false, errors });

                var principalId = account.Principal.UserId;
                var values = PromoSlots.Sanitize(template.Design, req.Values);
                var row = await _db.PromoTemplateOverrides.FirstOrDefaultAsync(o => o.UserId == principalId && o.TemplateId == templateId);
                if (values.Count == 0)
                {
                    if (row != null) { _db.PromoTemplateOverrides.Remove(row); await _db.SaveChangesAsync(); }
                    return Ok(new { success = true });
                }
                if (row == null) { row = new PromoTemplateOverride { UserId = principalId, TemplateId = templateId }; _db.PromoTemplateOverrides.Add(row); }
                row.Style = System.Text.Json.JsonSerializer.Serialize(values);
                row.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync();
                return Ok(new { success = true });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error guardando el estilo de una plantilla de promociones");
                return StatusCode(500, new { success = false, message = "Error interno del servidor" });
            }
        }

        /// <summary>Lo que el streamer cambia de una pieza (duración, plantilla, escala), dentro de los límites del dueño. Todo vacío = vuelve al valor del dueño.</summary>
        [HttpPut("piece/{pieceId:long}")]
        [RequirePermission("overlays")]
        public async Task<IActionResult> SavePiece(long pieceId, [FromBody] PieceOverrideRequest req)
        {
            if (!_settings.CurrentValue.Enabled) return NotFound();
            try
            {
                var account = await _accounts.ResolveByUserIdAsync(GetChannelOwnerId());
                if (account == null) return NotFound(new { success = false, message = "Canal no encontrado" });
                var snap = await _catalog.GetPublishedAsync();
                var piece = snap.Pieces.FirstOrDefault(p => p.Id == pieceId && p.Kind != PromoPlayback.EmergencyKind);
                if (piece == null) return NotFound(new { success = false, message = "Pieza no encontrada" });
                var errors = PromoOverrides.ValidatePiece(req.DurationSeconds, req.ScalePercent, req.TemplateId, piece, snap.Limits, snap.Templates);
                if (piece.IsPinned && PromoFreeMinimum.IsFree(await TierResolver.GetEffectiveTierAsync(_db, account.Principal.UserId))
                    && (req.DurationSeconds is int pd && pd < piece.DurationSeconds || req.ScalePercent is int ps && ps < 100))
                    errors.Add("pinnedFloor");
                var principalId = account.Principal.UserId;
                var row = await _db.PromoPieceOverrides.FirstOrDefaultAsync(o => o.UserId == principalId && o.PieceId == pieceId);
                // Plantilla propia (F11b): suya, de la zona de la pieza, no oculta (salvo que ya la tuviera) y nunca en piezas de terceros. En la pieza
                // obligatoria del plan gratis, además, el candado: tiene que verse el título y el enlace al tamaño mínimo (PromoOwnTemplates.FreeLock).
                if (req.OwnTemplateId is long ot)
                {
                    var own = await _db.PromoOwnTemplates.AsNoTracking().FirstOrDefaultAsync(x => x.Id == ot && x.UserId == principalId);
                    if (piece.Origin == "tercero" || own == null || own.Zone != piece.Zone || (own.HiddenByAdmin && row?.OwnTemplateId != ot)) errors.Add("ownTemplateInvalid");
                    else if (piece.IsPinned && PromoFreeMinimum.IsFree(await TierResolver.GetEffectiveTierAsync(_db, principalId)))
                    {
                        var bot = BotTemplateOf(snap, piece, req.TemplateId);
                        if (bot != null) errors.AddRange(PromoOwnTemplates.FreeLock(own.Design, CanvasOf(bot.Design).w, CanvasOf(bot.Design).h, snap.Limits));
                    }
                }
                if (errors.Count > 0) return BadRequest(new { success = false, errors });

                if (req.DurationSeconds == null && req.TemplateId == null && req.ScalePercent == null && req.OwnTemplateId == null)
                {
                    if (row != null) { _db.PromoPieceOverrides.Remove(row); await _db.SaveChangesAsync(); }
                    return Ok(new { success = true });
                }
                if (row == null) { row = new PromoPieceOverride { UserId = principalId, PieceId = pieceId }; _db.PromoPieceOverrides.Add(row); }
                row.DurationSeconds = req.DurationSeconds;
                row.TemplateId = req.TemplateId;
                row.ScalePercent = req.ScalePercent;
                row.OwnTemplateId = req.OwnTemplateId;
                row.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync();
                return Ok(new { success = true });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error guardando los ajustes de una pieza de promociones");
                return StatusCode(500, new { success = false, message = "Error interno del servidor" });
            }
        }

        /// <summary>Dónde pone el streamer una zona (ancla y márgenes), dentro del margen máximo del dueño.</summary>
        [HttpPut("zone/{key}")]
        [RequirePermission("overlays")]
        public async Task<IActionResult> SaveZone(string key, [FromBody] ZoneOverrideRequest req)
        {
            if (!_settings.CurrentValue.Enabled) return NotFound();
            try
            {
                var account = await _accounts.ResolveByUserIdAsync(GetChannelOwnerId());
                if (account == null) return NotFound(new { success = false, message = "Canal no encontrado" });
                var snap = await _catalog.GetPublishedAsync();
                if (!snap.Zones.Any(z => z.Key == key)) return NotFound(new { success = false, message = "Zona no encontrada" });
                var errors = PromoOverrides.ValidateZone(req.Anchor ?? "", req.MarginX, req.MarginY, snap.Limits);
                if (errors.Count > 0) return BadRequest(new { success = false, errors });

                var principalId = account.Principal.UserId;
                var row = await _db.PromoZoneOverrides.FirstOrDefaultAsync(o => o.UserId == principalId && o.ZoneKey == key);
                if (row == null) { row = new PromoZoneOverride { UserId = principalId, ZoneKey = key }; _db.PromoZoneOverrides.Add(row); }
                row.Anchor = req.Anchor!;
                row.MarginX = req.MarginX;
                row.MarginY = req.MarginY;
                row.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync();
                return Ok(new { success = true });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error guardando la posición de una zona de promociones");
                return StatusCode(500, new { success = false, message = "Error interno del servidor" });
            }
        }

        /// <summary>Vuelve la zona a la posición del dueño.</summary>
        [HttpDelete("zone/{key}")]
        [RequirePermission("overlays")]
        public async Task<IActionResult> ResetZone(string key)
        {
            if (!_settings.CurrentValue.Enabled) return NotFound();
            try
            {
                var account = await _accounts.ResolveByUserIdAsync(GetChannelOwnerId());
                if (account == null) return NotFound(new { success = false, message = "Canal no encontrado" });
                var principalId = account.Principal.UserId;
                var row = await _db.PromoZoneOverrides.FirstOrDefaultAsync(o => o.UserId == principalId && o.ZoneKey == key);
                if (row != null) { _db.PromoZoneOverrides.Remove(row); await _db.SaveChangesAsync(); }
                return Ok(new { success = true });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error restableciendo la posición de una zona de promociones");
                return StatusCode(500, new { success = false, message = "Error interno del servidor" });
            }
        }

        private static object TriggerDto((bool Enabled, long? PieceId, int DelaySeconds) t) => new { enabled = t.Enabled, pieceId = t.PieceId, delaySeconds = t.DelaySeconds };

        /// <summary>{{commands}} del streamer: lo que eligió, las opciones (sus comandos activos) y cómo queda el texto ahora.</summary>
        private async Task<object> CommandsDtoAsync(long principalId, PromoChannelSettings? prefs, PromoOverlayLimits limits)
        {
            var all = await _commandList.BuildAsync(principalId, applyHiddenFilter: false);
            var mode = prefs?.CommandsMode ?? "auto";
            var pick = PromoCommandsText.ParseList(prefs?.CommandsPick);
            var items = all.Select(i => new PromoCommandsText.Item(i.name, i.restriction)).ToList();
            // En automático solo cuentan los que no ocultó de su página pública (igual que el overlay); para elegir se ofrecen todos los activos.
            var autoItems = all.Where(i => !i.hidden).Select(i => new PromoCommandsText.Item(i.name, i.restriction)).ToList();
            var excluded = PromoCommandsText.ParseList(limits.CommandsExcluded);
            return new
            {
                mode,
                pick,
                maxPick = PromoCommandsText.MaxPick,
                options = all.GroupBy(i => PromoCommandsText.Key(i.name)).Select(g => g.First())
                    .Select(i => new { name = i.name.Trim().TrimStart('!'), i.category, forEveryone = PromoCommandsText.ForEveryone(i.restriction), excluded = excluded.Contains(PromoCommandsText.Key(i.name)), i.hidden }),
                text = mode == "pick" ? PromoCommandsText.Build(items, mode, pick, excluded, limits.CommandsAutoCount) : PromoCommandsText.Build(autoItems, mode, pick, excluded, limits.CommandsAutoCount),
                autoText = PromoCommandsText.Build(autoItems, "auto", pick, excluded, limits.CommandsAutoCount),
            };
        }

        public record CommandsChoiceRequest(string? Mode, string?[]? Pick);

        /// <summary>PUT /api/promo-panel/commands: cómo se arma {{commands}} en este canal (automático o los elegidos, hasta 8, en orden).</summary>
        [HttpPut("commands")]
        [RequirePermission("overlays")]
        public async Task<IActionResult> SaveCommands([FromBody] CommandsChoiceRequest req)
        {
            if (!_settings.CurrentValue.Enabled) return NotFound();
            try
            {
                var account = await _accounts.ResolveByUserIdAsync(GetChannelOwnerId());
                if (account == null) return NotFound(new { success = false, message = "Canal no encontrado" });
                var errors = PromoCommandsText.ValidateChoice(req.Mode, req.Pick);
                if (errors.Count > 0) return BadRequest(new { success = false, errors });
                var principalId = account.Principal.UserId;
                var row = await _db.PromoChannelSettings.FirstOrDefaultAsync(c => c.UserId == principalId);
                if (row == null) { row = new PromoChannelSettings { UserId = principalId }; _db.PromoChannelSettings.Add(row); }
                row.CommandsMode = req.Mode!;
                row.CommandsPick = PromoCommandsText.ToJson(PromoCommandsText.Clean(req.Pick ?? Array.Empty<string?>()));
                row.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync();
                var snap = await _catalog.GetPublishedAsync();
                return Ok(new { success = true, commands = await CommandsDtoAsync(principalId, row, snap.Limits) });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error guardando los comandos de Promociones del streamer");
                return StatusCode(500, new { success = false, message = "Error interno del servidor" });
            }
        }

        public record VariablesRequest(System.Collections.Generic.Dictionary<string, string?>? Variables);

        /// <summary>PUT /api/promo-panel/variables: reemplaza las variables propias del streamer (cantidad por tier; solo para sus promos).</summary>
        [HttpPut("variables")]
        [RequirePermission("overlays")]
        public async Task<IActionResult> SaveVariables([FromBody] VariablesRequest req)
        {
            if (!_settings.CurrentValue.Enabled) return NotFound();
            try
            {
                var account = await _accounts.ResolveByUserIdAsync(GetChannelOwnerId());
                if (account == null) return NotFound(new { success = false, message = "Canal no encontrado" });
                var principalId = account.Principal.UserId;
                var max = PromoVariables.MaxCount(await TierResolver.GetEffectiveTierAsync(_db, principalId));
                var errors = PromoVariables.Validate(req.Variables, max, out var clean);
                if (errors.Count > 0) return BadRequest(new { success = false, errors });
                var row = await _db.PromoChannelSettings.FirstOrDefaultAsync(c => c.UserId == principalId);
                if (row == null) { row = new PromoChannelSettings { UserId = principalId }; _db.PromoChannelSettings.Add(row); }
                row.CustomVariables = PromoVariables.ToJson(clean);
                row.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync();
                return Ok(new { success = true, variables = new { values = clean, max } });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error guardando las variables de Promociones del streamer");
                return StatusCode(500, new { success = false, message = "Error interno del servidor" });
            }
        }

        public record CommandRequest(bool Enabled, string? Name, int? CooldownSeconds, string? MinRole);
        public record TriggerRequest(bool Enabled, long? PieceId, int DelaySeconds);
        public record TriggersRequest(TriggerRequest? Start, TriggerRequest? Raid);
        public record SaveRequest(bool Paused, long[]? DisabledPieces, int? MinGapSeconds, int? HourlyCapSeconds, CommandRequest? Command = null, TriggersRequest? Triggers = null, bool? AcceptThirdParty = null);

        /// <summary>Guarda lo que el streamer decide: pausar, piezas apagadas y topes más discretos (nunca más insistentes que los globales).</summary>
        [HttpPut("settings")]
        [RequirePermission("overlays")]
        public async Task<IActionResult> Save([FromBody] SaveRequest req)
        {
            if (!_settings.CurrentValue.Enabled) return NotFound();
            try
            {
                var account = await _accounts.ResolveByUserIdAsync(GetChannelOwnerId());
                if (account == null) return NotFound(new { success = false, message = "Canal no encontrado" });
                var snap = await _catalog.GetPublishedAsync();
                if (req.MinGapSeconds is < 0 or > 3600 || req.HourlyCapSeconds is < 0 or > 3600)
                    return BadRequest(new { success = false, errors = new[] { "outOfRange" } });
                if (req.MinGapSeconds is int gap && gap < snap.Limits.MinGapSeconds
                    || req.HourlyCapSeconds is int cap && snap.Limits.HourlyCapSeconds > 0 && cap > snap.Limits.HourlyCapSeconds)
                    return BadRequest(new { success = false, errors = new[] { "moreInsistent" } });

                var known = snap.Pieces.Select(p => p.Id).ToHashSet();
                var principalId = account.Principal.UserId;
                // En el plan gratis las piezas fijas no se pueden apagar: se ignoran en lo que llega.
                var pinnedOn = PromoFreeMinimum.IsFree(await TierResolver.GetEffectiveTierAsync(_db, principalId));
                var pinned = pinnedOn ? snap.Pieces.Where(p => p.IsPinned).Select(p => p.Id).ToHashSet() : new HashSet<long>();
                var disabled = (req.DisabledPieces ?? Array.Empty<long>()).Where(known.Contains).Where(id => !pinned.Contains(id)).Distinct().OrderBy(i => i).ToList();

                string? cmdName = null;
                if (req.Command != null)
                {
                    cmdName = PromoCommand.NormalizeName(req.Command.Name ?? PromoCommand.DefaultName);
                    if (cmdName == null) return BadRequest(new { success = false, errors = new[] { "cmdInvalid" } });
                    if (req.Command.CooldownSeconds is < 0 or > 600 || req.Command.MinRole != null && !PromoCommand.Roles.Contains(req.Command.MinRole))
                        return BadRequest(new { success = false, errors = new[] { "outOfRange" } });
                    // Solo se revisa el nombre al activarlo o cambiarlo: un nombre que ya funcionaba no se bloquea después.
                    var current = await _db.PromoChannelSettings.AsNoTracking().Where(c => c.UserId == principalId).Select(c => new { c.CmdEnabled, c.CmdName }).FirstOrDefaultAsync();
                    if (req.Command.Enabled && (current is not { CmdEnabled: true } || current.CmdName != cmdName))
                    {
                        if (_commands.IsReservedCommandName("!" + cmdName)) return BadRequest(new { success = false, errors = new[] { "cmdReserved" } });
                        var memberIds = account.Members.Select(m => m.UserId).ToList();
                        var taken = await _db.CustomCommands.AsNoTracking().AnyAsync(c => memberIds.Contains(c.UserId) && c.IsActive
                            && (c.CommandName.ToLower() == "!" + cmdName || c.CommandName.ToLower() == cmdName));
                        if (taken) return BadRequest(new { success = false, errors = new[] { "cmdCustom" } });
                    }
                }
                // Disparadores: la pieza elegida tiene que existir y ser del canal (bot publicada, o tarjeta propia suya); null = la siguiente de la rotación.
                foreach (var tr in new[] { req.Triggers?.Start, req.Triggers?.Raid })
                {
                    if (tr == null) continue;
                    if (!PromoTriggers.DelayValid(tr.DelaySeconds)) return BadRequest(new { success = false, errors = new[] { "outOfRange" } });
                    if (tr.PieceId is long pid && pid != 0)
                    {
                        var ok = PromoOwnCards.IsOwnPieceId(pid)
                            ? await _db.PromoOwnCards.AsNoTracking().AnyAsync(c => c.Id == -pid && c.UserId == principalId)
                            : snap.Pieces.Any(p => p.Id == pid && p.Kind != PromoPlayback.EmergencyKind);
                        if (!ok) return BadRequest(new { success = false, errors = new[] { "triggerPieceInvalid" } });
                    }
                }
                var row = await _db.PromoChannelSettings.FirstOrDefaultAsync(c => c.UserId == principalId);
                if (row == null) { row = new PromoChannelSettings { UserId = principalId }; _db.PromoChannelSettings.Add(row); }
                if (req.Triggers?.Start is { } st) { row.TriggerStartEnabled = st.Enabled; row.TriggerStartPieceId = st.PieceId == 0 ? null : st.PieceId; row.TriggerStartDelaySeconds = st.DelaySeconds; }
                if (req.Triggers?.Raid is { } rd) { row.TriggerRaidEnabled = rd.Enabled; row.TriggerRaidPieceId = rd.PieceId == 0 ? null : rd.PieceId; row.TriggerRaidDelaySeconds = rd.DelaySeconds; }
                row.Paused = req.Paused;
                if (req.AcceptThirdParty is bool accept) row.AcceptThirdParty = accept;
                row.DisabledPieces = System.Text.Json.JsonSerializer.Serialize(disabled);
                row.MinGapSeconds = req.MinGapSeconds;
                row.HourlyCapSeconds = req.HourlyCapSeconds;
                if (req.Command != null)
                {
                    row.CmdEnabled = req.Command.Enabled;
                    row.CmdName = cmdName!;
                    row.CmdCooldownSeconds = req.Command.CooldownSeconds ?? row.CmdCooldownSeconds;
                    row.CmdMinRole = req.Command.MinRole ?? row.CmdMinRole;
                }
                row.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync();
                _promoCommand.Invalidate(principalId);
                return Ok(new { success = true });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error guardando las preferencias del overlay de promociones");
                return StatusCode(500, new { success = false, message = "Error interno del servidor" });
            }
        }
    }
}
