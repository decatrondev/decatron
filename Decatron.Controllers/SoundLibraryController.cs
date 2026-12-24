using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Tasks;
using Decatron.Attributes;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.Accounts;
using Decatron.Services.SoundLibrary;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Decatron.Services;

namespace Decatron.Controllers
{
    /// <summary>
    /// Biblioteca de sonidos (F2): términos, registrar lo subido, editar, publicar y despublicar.
    /// El archivo se sube con la galería de siempre (POST /api/timer/media/upload, categoría sound-alerts) y aquí se registra.
    /// Todo responde not_enabled mientras la cuenta tenga el interruptor apagado (sound_board_channels.enabled, apagado por defecto).
    /// Plan: .dev/plans/biblioteca-sonidos/PLAN.md.
    /// </summary>
    [ApiController]
    [Authorize]
    [Route("api/sound-library")]
    [Decatron.Core.Interfaces.RequiresModule("module.ov_sound_alerts")]
    [RequirePermission("moderation")]
    public class SoundLibraryController : ControllerBase
    {
        private readonly DecatronDbContext _db;
        private readonly AccountChannelResolver _accounts;
        private readonly SoundMediaProcessor _processor;
        private readonly IWebHostEnvironment _env;
        private readonly ILogger<SoundLibraryController> _logger;
        private readonly TwitchApiService _twitch;
        private readonly ClipDownloadService _clipDownloads;
        private readonly IOptionsMonitor<Decatron.Core.Settings.ClipCommandSettings> _clipSettings;
        private readonly string _clipsPath;

        /// <summary>Una importación de clip a la vez por cuenta, y una a la vez en todo el servidor (recodificar usa CPU del bot).</summary>
        private static readonly ConcurrentDictionary<long, byte> ImportsInProgress = new();
        private static readonly System.Threading.SemaphoreSlim ServerCutSlot = new(1, 1);

        public SoundLibraryController(DecatronDbContext db, AccountChannelResolver accounts, SoundMediaProcessor processor,
            IWebHostEnvironment env, ILogger<SoundLibraryController> logger, TwitchApiService twitch, ClipDownloadService clipDownloads,
            IOptionsMonitor<Decatron.Core.Settings.ClipCommandSettings> clipSettings, IConfiguration configuration)
        {
            _db = db; _accounts = accounts; _processor = processor; _env = env; _logger = logger;
            _twitch = twitch; _clipDownloads = clipDownloads; _clipSettings = clipSettings;
            // Misma carpeta que usa ClipDownloadService (caché de clips de !clip y !so).
            _clipsPath = configuration["ClipSettings:DownloadsPath"] ?? "/var/www/html/decatron/clips";
        }

        private long SessionChannelId()
        {
            var sessionChannelId = HttpContext.Session.GetString("ActiveChannelId");
            if (!string.IsNullOrEmpty(sessionChannelId) && long.TryParse(sessionChannelId, out var sessionId)) return sessionId;
            if (long.TryParse(User.FindFirst("ChannelOwnerId")?.Value, out var claimId)) return claimId;
            return long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var n) ? n : 0;
        }

        private long LoggedUserId() => long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var n) ? n : 0;

        /// <summary>Fila principal de la cuenta (dueña de la biblioteca) y todas sus filas (Twitch y Kick).</summary>
        private async Task<(long OwnerId, long[] MemberIds)> OwnerAsync()
        {
            var row = SessionChannelId();
            var account = await _accounts.ResolveByUserIdAsync(row);
            var owner = account?.Principal.UserId ?? row;
            var members = account?.Members.Select(m => m.UserId).Distinct().ToArray() ?? new[] { row };
            return (owner, members);
        }

        private IActionResult NotEnabled() => NotFound(new { success = false, error = "not_enabled" });
        private IActionResult Fail(string error) => error == "not_found"
            ? NotFound(new { success = false, error })
            : BadRequest(new { success = false, error });

        private static object Dto(SoundLibrarySound s, string? fileUrl = null) => new
        {
            id = s.Id,
            name = s.Name,
            mediaType = s.MediaType,
            category = s.Category,
            moods = JsonSerializer.Deserialize<string[]>(s.Moods) ?? Array.Empty<string>(),
            tags = JsonSerializer.Deserialize<string[]>(s.Tags) ?? Array.Empty<string>(),
            adult = s.Adult,
            visibility = s.Visibility,
            status = s.Status,
            durationMs = s.DurationMs,
            sizeBytes = s.SizeBytes,
            processed = s.Processed,
            playsCount = s.PlaysCount,
            addsCount = s.AddsCount,
            favoritesCount = s.FavoritesCount,
            publishedAt = s.PublishedAt,
            fileUrl,
        };

        /// <summary>URL pública de un archivo de la galería (mismo criterio que la galería: /timerextensible/... o /uploads/...).</summary>
        private static string? PublicUrl(TimerMediaFile? m)
        {
            if (m == null) return null;
            var p = m.FilePath.Replace('\\', '/');
            var i = p.IndexOf("/public/", StringComparison.Ordinal);
            if (i >= 0) return p[(i + "/public".Length)..];
            return p.StartsWith("ClientApp/public/") ? p["ClientApp/public".Length..] : null;
        }

        private string FullPath(string filePath) => Path.IsPathRooted(filePath) ? filePath : Path.Combine(_env.ContentRootPath, filePath);

        // ── Estado y términos ──

        /// <summary>Si la biblioteca está prendida para la cuenta, la versión de los términos y si ya la aceptó.</summary>
        [HttpGet("status")]
        public async Task<IActionResult> Status()
        {
            var (ownerId, members) = await OwnerAsync();
            var enabled = await SoundLibraryStore.IsEnabledAsync(_db, ownerId);
            return Ok(new
            {
                success = true,
                enabled,
                canOpen = !enabled && await SoundOpening.CanOpenAsync(_db, ownerId), // la biblioteca ya está abierta y esta cuenta todavía no pasó
                termsVersion = SoundLibraryRules.TermsVersion,
                termsAccepted = enabled && await SoundLibraryStore.TermsAcceptedAsync(_db, ownerId),
                boardReady = enabled && await _db.SoundBoardChannels.AsNoTracking().AnyAsync(c => c.ChannelOwnerId == ownerId && c.MigratedAt != null),
                canAcceptTerms = members.Contains(LoggedUserId()),
                noticesUnseen = enabled ? await SoundNotices.UnseenAsync(_db, ownerId) : 0, // F5.4: aviso arriba del panel
                limits = new
                {
                    publicMaxSeconds = SoundLibraryRules.PublicMaxSeconds,
                    publicSoundMaxBytes = SoundLibraryRules.PublicSoundMaxBytes,
                    publicVideoMaxBytes = SoundLibraryRules.PublicVideoMaxBytes,
                    publicImageMaxBytes = SoundLibraryRules.PublicImageMaxBytes,
                    publishesPerDay = SoundLibraryRules.PublishesPerDay,
                },
            });
        }

        /// <summary>
        /// F3.1: arma el tablero la primera vez (galería → privada, sonidos de sistema usados → de Decatron, perfil «Principal» con un
        /// botón por recompensa de hoy). Idempotente: si ya estaba armado no hace nada. Las filas de hoy no se tocan.
        /// </summary>
        [HttpPost("board/bootstrap")]
        public async Task<IActionResult> Bootstrap()
        {
            var (ownerId, members) = await OwnerAsync();
            if (!await SoundLibraryStore.IsEnabledAsync(_db, ownerId)) return NotEnabled();
            var galleryName = await SoundLibraryGallery.ChannelNameAsync(_db, ownerId);
            var result = await SoundBoardBootstrap.RunAsync(_db, ownerId, members, galleryName, DateTime.UtcNow);
            if (result.Ran)
                _logger.LogInformation("[SoundLibrary] Tablero armado para la cuenta {OwnerId}: {Gallery} de la galería, {System} de sistema, {Buttons} botones (perfil {BoardId})",
                    ownerId, result.GalleryRegistered, result.SystemSounds, result.Buttons, result.BoardId);
            return Ok(new { success = true, ran = result.Ran, gallery = result.GalleryRegistered, systemSounds = result.SystemSounds, buttons = result.Buttons, boardId = result.BoardId });
        }

        /// <summary>Pasa la cuenta a la biblioteca (abierta a todos): arma el tablero con lo que ya tiene. Si falla, sigue el Sound Alerts de siempre.</summary>
        [HttpPost("open")]
        public async Task<IActionResult> Open()
        {
            var (ownerId, members) = await OwnerAsync();
            try
            {
                var r = await SoundOpening.OpenAsync(_db, ownerId, members, await SoundLibraryGallery.ChannelNameAsync(_db, ownerId), DateTime.UtcNow);
                if (r.JustOpened) _logger.LogInformation("[SoundLibrary] La cuenta {OwnerId} pasó a la biblioteca con {Buttons} botones", ownerId, r.Buttons);
                return Ok(new { success = true, enabled = r.Enabled, justOpened = r.JustOpened, buttons = r.Buttons });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[SoundLibrary] La cuenta {OwnerId} no pudo pasar a la biblioteca; sigue el Sound Alerts de siempre", ownerId);
                return StatusCode(500, new { success = false, error = "open_failed" });
            }
        }

        public record AcceptTermsRequest(string Version, string? Language);

        /// <summary>Acepta los términos vigentes. Solo el dueño de la cuenta (no un moderador): es quien responde por lo que sube.</summary>
        [HttpPost("terms/accept")]
        public async Task<IActionResult> AcceptTerms([FromBody] AcceptTermsRequest request)
        {
            var (ownerId, members) = await OwnerAsync();
            if (!await SoundLibraryStore.IsEnabledAsync(_db, ownerId)) return NotEnabled();
            var userId = LoggedUserId();
            if (!members.Contains(userId)) return StatusCode(403, new { success = false, error = "owner_only" });
            if (request.Version != SoundLibraryRules.TermsVersion) return BadRequest(new { success = false, error = "old_version", version = SoundLibraryRules.TermsVersion });
            await SoundLibraryStore.AcceptTermsAsync(_db, userId, ownerId, request.Language ?? "es", DateTime.UtcNow);
            _logger.LogInformation("[SoundLibrary] Términos {Version} aceptados por {UserId} para la cuenta {OwnerId}", SoundLibraryRules.TermsVersion, userId, ownerId);
            return Ok(new { success = true });
        }

        // ── Mis subidas ──

        [HttpGet("mine")]
        public async Task<IActionResult> Mine()
        {
            var (ownerId, _) = await OwnerAsync();
            if (!await SoundLibraryStore.IsEnabledAsync(_db, ownerId)) return NotEnabled();
            var list = await SoundLibraryStore.MineAsync(_db, ownerId);
            return Ok(new { success = true, sounds = list.Select(s => Dto(s, PublicUrl(s.MediaFile))) });
        }

        public record RegisterRequest(int MediaFileId, string? Name, string? Category, string[]? Moods, string[]? Tags, bool Adult, bool FreshUpload);

        /// <summary>
        /// Registra en la biblioteca (privado) un archivo ya subido a la galería. Mide la duración en el servidor. Si es un sonido
        /// recién subido para la biblioteca (FreshUpload, subido hace menos de 10 min y sin usar en alertas), iguala el volumen y
        /// recorta el silencio del principio. Los archivos que ya existían nunca se modifican.
        /// </summary>
        [HttpPost("sounds")]
        public async Task<IActionResult> Register([FromBody] RegisterRequest request)
        {
            var (ownerId, members) = await OwnerAsync();
            if (!await SoundLibraryStore.IsEnabledAsync(_db, ownerId)) return NotEnabled();
            if (!await SoundLibraryStore.TermsAcceptedAsync(_db, ownerId)) return Fail("terms_required");

            var media = await _db.TimerMediaFiles.FirstOrDefaultAsync(m => m.Id == request.MediaFileId);
            if (media == null || !members.Contains(media.UserId)) return Fail("not_found");
            var type = SoundLibraryRules.NormalizeType(media.FileType);
            if (type == null) return Fail("bad_type");
            if (await _db.SoundLibrarySounds.AnyAsync(s => s.MediaFileId == media.Id)) return Fail("already_registered");

            var path = FullPath(media.FilePath);
            if (!System.IO.File.Exists(path)) return Fail("file_missing");

            var processed = false;
            var fresh = request.FreshUpload
                && media.UploadedAt > DateTime.UtcNow.AddMinutes(-10)
                && !await _db.SoundAlertRewardFiles.AnyAsync(r => r.MediaFileId == media.Id);
            if (fresh && SoundLibraryRules.NeedsAudioProcessing(type))
            {
                processed = await _processor.NormalizeSoundAsync(path);
                if (processed)
                {
                    media.FileSize = new FileInfo(path).Length;
                    media.UpdatedAt = DateTime.UtcNow;
                }
            }
            int? durationMs = type is "sound" or "video" ? await _processor.ProbeDurationMsAsync(path) : null;
            if (durationMs != null) media.DurationSeconds = Math.Round(durationMs.Value / 1000.0, 2);
            await _db.SaveChangesAsync();

            var input = new SoundInput(request.Name, request.Category, request.Moods?.ToList(), request.Tags?.ToList(), request.Adult);
            var result = await SoundLibraryStore.RegisterAsync(_db, ownerId, members, media.Id, input, durationMs, processed, DateTime.UtcNow);
            if (result.Error != null) return Fail(result.Error);
            return Ok(new { success = true, sound = Dto(result.Sound!, PublicUrl(media)) });
        }

        public record UpdateRequest(string? Name, string? Category, string[]? Moods, string[]? Tags, bool Adult);

        [HttpPut("sounds/{id:long}")]
        public async Task<IActionResult> Update(long id, [FromBody] UpdateRequest request)
        {
            var (ownerId, _) = await OwnerAsync();
            if (!await SoundLibraryStore.IsEnabledAsync(_db, ownerId)) return NotEnabled();
            var input = new SoundInput(request.Name, request.Category, request.Moods?.ToList(), request.Tags?.ToList(), request.Adult);
            var result = await SoundLibraryStore.UpdateAsync(_db, ownerId, id, input, DateTime.UtcNow);
            return result.Error != null ? Fail(result.Error) : Ok(new { success = true, sound = Dto(result.Sound!) });
        }

        public record PublishRequest(bool RightsConfirmed);

        [HttpPost("sounds/{id:long}/publish")]
        public async Task<IActionResult> Publish(long id, [FromBody] PublishRequest request)
        {
            var (ownerId, _) = await OwnerAsync();
            if (!await SoundLibraryStore.IsEnabledAsync(_db, ownerId)) return NotEnabled();
            var result = await SoundLibraryStore.PublishAsync(_db, ownerId, id, request.RightsConfirmed, DateTime.UtcNow);
            return result.Error != null ? Fail(result.Error) : Ok(new { success = true, sound = Dto(result.Sound!) });
        }

        [HttpPost("sounds/{id:long}/unpublish")]
        public async Task<IActionResult> Unpublish(long id)
        {
            var (ownerId, _) = await OwnerAsync();
            if (!await SoundLibraryStore.IsEnabledAsync(_db, ownerId)) return NotEnabled();
            var result = await SoundLibraryStore.UnpublishAsync(_db, ownerId, id, DateTime.UtcNow);
            return result.Error != null ? Fail(result.Error) : Ok(new { success = true, sound = Dto(result.Sound!) });
        }

        // ── Retiros: pedidos sobre mis sonidos y apelación (F5.2) ──

        /// <summary>Mis sonidos con pedidos de retiro confirmados (uno por sonido) y los retiros que cuentan para la regla de 3.</summary>
        [HttpGet("takedowns")]
        public async Task<IActionResult> Takedowns()
        {
            var (ownerId, members) = await OwnerAsync();
            if (!await SoundLibraryStore.IsEnabledAsync(_db, ownerId)) return NotEnabled();
            var now = DateTime.UtcNow;
            var cases = await SoundTakedownReview.OwnerCasesAsync(_db, ownerId);
            return Ok(new
            {
                success = true,
                now,
                strikes = await SoundLibraryStore.ActiveStrikesAsync(_db, ownerId, now),
                strikesToBlock = SoundLibraryRules.StrikesToBlock,
                canAppeal = members.Contains(LoggedUserId()),
                appealMin = SoundTakedownReview.AppealMin,
                appealMax = SoundTakedownReview.AppealMax,
                cases = cases.Select(c => new
                {
                    soundId = c.SoundId, name = c.SoundName, soundStatus = c.SoundStatus, mediaType = c.MediaType, fileUrl = c.FileUrl, state = c.State,
                    confirmedAt = c.ConfirmedAt, appealDeadline = c.AppealDeadline, appealText = c.AppealText, decidedAt = c.DecidedAt, reports = c.Reports, originalUrls = c.OriginalUrls,
                }),
                // F5.3: reportes de contenido ofensivo decididos en contra de la cuenta (quitado o marcado +18)
                reportDecisions = (await SoundReports.OwnerDecisionsAsync(_db, ownerId)).Select(d => new { soundId = d.SoundId, name = d.SoundName, state = d.State, decidedAt = d.DecidedAt }),
            });
        }

        // ── Avisos de la biblioteca (F5.4) ──

        /// <summary>Los avisos de la cuenta (lo más nuevo primero, hasta 100) y cuántos sin leer.</summary>
        [HttpGet("notices")]
        public async Task<IActionResult> Notices()
        {
            var (ownerId, _) = await OwnerAsync();
            if (!await SoundLibraryStore.IsEnabledAsync(_db, ownerId)) return NotEnabled();
            var (items, unseen) = await SoundNotices.ListAsync(_db, ownerId);
            return Ok(new
            {
                success = true,
                unseen,
                notices = items.Select(n => new
                {
                    id = n.Id, kind = n.Kind, soundId = n.SoundId, soundName = n.SoundName, detail = JsonDocument.Parse(n.Detail).RootElement,
                    createdAt = n.CreatedAt, seen = n.SeenAt != null, dm = n.DmStatus,
                }),
            });
        }

        /// <summary>Marca leídos todos los avisos de la cuenta (al abrir la pestaña Retiros).</summary>
        [HttpPost("notices/seen")]
        public async Task<IActionResult> NoticesSeen()
        {
            var (ownerId, _) = await OwnerAsync();
            if (!await SoundLibraryStore.IsEnabledAsync(_db, ownerId)) return NotEnabled();
            var changed = await SoundNotices.MarkSeenAsync(_db, ownerId, DateTime.UtcNow);
            return Ok(new { success = true, changed });
        }

        public record AppealRequest(string? Text);

        /// <summary>Apela los pedidos abiertos de un sonido propio, dentro de los 14 días. Solo el dueño de la cuenta (como los términos).</summary>
        [HttpPost("sounds/{id:long}/appeal")]
        public async Task<IActionResult> Appeal(long id, [FromBody] AppealRequest request, [FromServices] SoundTakedownNotifier notifier)
        {
            var (ownerId, members) = await OwnerAsync();
            if (!await SoundLibraryStore.IsEnabledAsync(_db, ownerId)) return NotEnabled();
            if (!members.Contains(LoggedUserId())) return StatusCode(403, new { success = false, error = "owner_only" });
            var r = await SoundTakedownReview.AppealAsync(_db, ownerId, id, request.Text, DateTime.UtcNow);
            if (r.Code != null) return Fail(r.Code);
            _logger.LogInformation("[SoundLibrary] Apelación de la cuenta {OwnerId} por el sonido {Sound}", ownerId, id);
            var login = await _db.Users.AsNoTracking().Where(u => u.Id == ownerId).Select(u => u.Login).FirstOrDefaultAsync();
            await notifier.AppealedAsync(r.SoundName ?? "", login);
            return Ok(new { success = true });
        }

        public record ReportRequest(string? Reason, string? Detail);

        /// <summary>F5.3: reporta un sonido público de otra cuenta por contenido ofensivo. Sigue visible hasta que decide un admin.</summary>
        [HttpPost("sounds/{id:long}/report")]
        public async Task<IActionResult> Report(long id, [FromBody] ReportRequest request, [FromServices] SoundTakedownNotifier notifier)
        {
            var (ownerId, _) = await OwnerAsync();
            if (!await SoundLibraryStore.IsEnabledAsync(_db, ownerId)) return NotEnabled();
            var r = await SoundReports.CreateAsync(_db, LoggedUserId(), ownerId, id, request.Reason, request.Detail, DateTime.UtcNow);
            if (r.Code == "duplicate") return Ok(new { success = true, already = true });
            if (r.Code != null) return Fail(r.Code);
            _logger.LogInformation("[SoundLibrary] Reporte de {UserId} por el sonido {Sound} ({Reason})", LoggedUserId(), id, request.Reason);
            if (r.FirstForSound) await notifier.ReportedAsync(r.SoundName ?? "", request.Reason!);
            return Ok(new { success = true, already = false });
        }

        // ── Importar desde clips del propio canal (solo Twitch) ──

        /// <summary>Fila de Twitch de la cuenta (id de Twitch y login), o null si la cuenta no tiene Twitch.</summary>
        private async Task<(string TwitchId, string Login)?> TwitchOfAccountAsync(long[] members)
        {
            var row = await _db.Users.AsNoTracking().Where(u => members.Contains(u.Id) && u.TwitchId != null && u.TwitchId != "")
                .Select(u => new { u.TwitchId, u.Login }).FirstOrDefaultAsync();
            return row == null || string.IsNullOrEmpty(row.Login) ? null : (row.TwitchId!, row.Login.ToLowerInvariant());
        }

        /// <summary>Clips del propio canal de Twitch (de a 20, con cursor), marcando los que ya se importaron.</summary>
        [HttpGet("clips")]
        public async Task<IActionResult> Clips([FromQuery] string? after = null)
        {
            var (ownerId, members) = await OwnerAsync();
            if (!await SoundLibraryStore.IsEnabledAsync(_db, ownerId)) return NotEnabled();
            var twitch = await TwitchOfAccountAsync(members);
            if (twitch == null) return Fail("no_twitch");

            var page = await _twitch.GetClipsPageAsync(twitch.Value.TwitchId, 20, after);
            if (page.Failed) return StatusCode(502, new { success = false, error = "twitch_unavailable" });

            var urls = page.Clips.Select(c => SoundLibraryRules.ClipSourceUrl(c.id)).ToList();
            var imported = await _db.SoundLibrarySounds.AsNoTracking()
                .Where(s => s.OwnerUserId == ownerId && s.SourceUrl != null && urls.Contains(s.SourceUrl))
                .Select(s => new { s.Id, s.SourceUrl }).ToListAsync();

            return Ok(new
            {
                success = true,
                cursor = page.Cursor,
                maxSeconds = SoundLibraryRules.ClipImportMaxSeconds,
                clips = page.Clips.Select(c => new
                {
                    id = c.id,
                    title = c.title,
                    url = c.url,
                    thumbnailUrl = c.thumbnail_url,
                    durationMs = (int)Math.Round(c.duration * 1000),
                    viewCount = c.view_count,
                    creatorName = c.creator_name,
                    createdAt = c.created_at,
                    importedSoundIds = imported.Where(i => i.SourceUrl == SoundLibraryRules.ClipSourceUrl(c.id)).Select(i => i.Id).ToArray(),
                }),
            });
        }

        public record ClipImportRequest(string ClipId, string Mode, int StartMs, int EndMs, string? Name, string? Category,
            string[]? Moods, string[]? Tags, bool Adult);

        /// <summary>
        /// Importa un tramo de un clip del propio canal como un archivo NUEVO de la galería (categoría sound-alerts, gasta espacio
        /// de la cuota) y lo registra privado en la biblioteca. mode = sound (solo el audio, mp3, silencio inicial recortado y volumen
        /// igualado) o video (mp4 con el volumen igualado). Hasta 60 s; para publicarlo rige el freno de 30 s. El clip descargado
        /// queda en la caché de clips de siempre y nunca se modifica.
        /// </summary>
        [HttpPost("clips/import")]
        public async Task<IActionResult> ImportClip([FromBody] ClipImportRequest request)
        {
            var (ownerId, members) = await OwnerAsync();
            if (!await SoundLibraryStore.IsEnabledAsync(_db, ownerId)) return NotEnabled();
            if (!await SoundLibraryStore.TermsAcceptedAsync(_db, ownerId)) return Fail("terms_required");
            if (!SoundLibraryRules.IsValidClipId(request.ClipId)) return Fail("not_found");
            var trim = SoundLibraryRules.ClipTrimBlock(request.Mode, request.StartMs, request.EndMs, 0);
            if (trim != null) return Fail(trim);

            var twitch = await TwitchOfAccountAsync(members);
            if (twitch == null) return Fail("no_twitch");
            var clip = await _twitch.GetClipByIdAsync(request.ClipId);
            if (clip == null) return Fail("not_found");
            // Solo clips del propio canal (decisión 8): lo comprueba el servidor, no el panel.
            if (clip.broadcaster_id != twitch.Value.TwitchId) return StatusCode(403, new { success = false, error = "not_own_clip" });
            // Twitch da la duración con decimales: se le da un poco de margen.
            trim = SoundLibraryRules.ClipTrimBlock(request.Mode, request.StartMs, request.EndMs, (int)Math.Ceiling(clip.duration * 1000) + 250);
            if (trim != null) return Fail(trim);

            var channelName = await SoundLibraryGallery.ChannelNameAsync(_db, ownerId);
            if (string.IsNullOrEmpty(channelName)) return Fail("not_found");

            if (!ImportsInProgress.TryAdd(ownerId, 0)) return Conflict(new { success = false, error = "import_in_progress" });
            var gotSlot = false;
            string? dest = null;
            try
            {
                gotSlot = await ServerCutSlot.WaitAsync(0);
                if (!gotSlot) return StatusCode(503, new { success = false, error = "server_busy" });

                // Misma válvula que !clip: con poco disco libre no se descarga nada.
                var minFree = _clipSettings.CurrentValue.MinFreeDiskGb;
                if (minFree > 0 && new DriveInfo(Path.GetFullPath(_clipsPath)).AvailableFreeSpace < (long)minFree * 1024 * 1024 * 1024)
                    return StatusCode(507, new { success = false, error = "disk_full" });

                var download = await _clipDownloads.DownloadClipAsync(SoundLibraryRules.ClipSourceUrl(clip.id), twitch.Value.Login);
                if (!download.Success || string.IsNullOrEmpty(download.LocalPath))
                {
                    _logger.LogWarning("[SoundLibrary] No se pudo descargar el clip {ClipId} para la cuenta {OwnerId}: {Error}", clip.id, ownerId, download.Error);
                    return StatusCode(502, new { success = false, error = download.Error == "tenant_no_download" ? "not_available" : "download_failed" });
                }
                var source = Path.Combine(_clipsPath, download.LocalPath["/downloads/".Length..]);
                if (!System.IO.File.Exists(source)) return StatusCode(502, new { success = false, error = "download_failed" });

                // La duración real del archivo manda sobre la de Twitch.
                var realMs = await _processor.ProbeDurationMsAsync(source);
                if (realMs != null && SoundLibraryRules.ClipTrimBlock(request.Mode, request.StartMs, request.EndMs, realMs.Value + 250) is string realTrim)
                    return Fail(realTrim);

                var audioOnly = request.Mode == "sound";
                var ext = audioOnly ? ".mp3" : ".mp4";
                var folder = SoundLibraryGallery.FolderPath(_env.ContentRootPath, channelName);
                Directory.CreateDirectory(folder);
                var fileName = $"clip_{clip.id}_{Guid.NewGuid().ToString("N")[..8]}{ext}";
                dest = Path.Combine(folder, fileName);
                if (!await _processor.CutClipAsync(source, dest, request.StartMs, request.EndMs, audioOnly))
                {
                    dest = null;
                    return StatusCode(500, new { success = false, error = "cut_failed" });
                }

                var size = new FileInfo(dest).Length;
                if (!await SoundLibraryGallery.FitsQuotaAsync(_db, ownerId, channelName, size))
                    return BadRequest(new { success = false, error = "quota_exceeded" });

                var durationMs = await _processor.ProbeDurationMsAsync(dest);
                var name = SoundLibraryRules.CleanName(string.IsNullOrWhiteSpace(request.Name) ? clip.title : request.Name);
                var now = DateTime.UtcNow;
                var media = new TimerMediaFile
                {
                    ChannelName = channelName,
                    UserId = ownerId,
                    FileType = request.Mode,
                    FilePath = dest,
                    OriginalFileName = (name.Length > 0 ? name : $"clip_{clip.id}") + ext,
                    FileName = fileName,
                    Category = SoundLibraryGallery.Category,
                    FileSize = size,
                    DurationSeconds = durationMs != null ? Math.Round(durationMs.Value / 1000.0, 2) : null,
                    UsageCount = 0,
                    UploadedAt = now,
                    CreatedAt = now,
                };
                _db.TimerMediaFiles.Add(media);
                await _db.SaveChangesAsync();

                var input = new SoundInput(name, request.Category, request.Moods?.ToList(), request.Tags?.ToList(), request.Adult);
                var result = await SoundLibraryStore.RegisterAsync(_db, ownerId, members, media.Id, input, durationMs,
                    processed: audioOnly, now, SoundLibraryRules.ClipSourceUrl(clip.id));
                if (result.Error != null)
                {
                    // No queda nada a medias: se quita el archivo nuevo de la galería.
                    _db.TimerMediaFiles.Remove(media);
                    await _db.SaveChangesAsync();
                    return Fail(result.Error);
                }
                dest = null; // quedó registrado: no se borra
                _logger.LogInformation("[SoundLibrary] Clip {ClipId} importado ({Mode}, {StartMs}-{EndMs} ms) como sonido {SoundId} de la cuenta {OwnerId}",
                    clip.id, request.Mode, request.StartMs, request.EndMs, result.Sound!.Id, ownerId);
                return Ok(new { success = true, sound = Dto(result.Sound!, SoundLibraryGallery.PublicUrl(channelName, fileName)) });
            }
            finally
            {
                if (dest != null) { try { System.IO.File.Delete(dest); } catch { /* nada */ } }
                if (gotSlot) ServerCutSlot.Release();
                ImportsInProgress.TryRemove(ownerId, out _);
            }
        }
    }
}
