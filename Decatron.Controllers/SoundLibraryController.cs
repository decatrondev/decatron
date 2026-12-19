using System;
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
using Microsoft.Extensions.Logging;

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

        public SoundLibraryController(DecatronDbContext db, AccountChannelResolver accounts, SoundMediaProcessor processor,
            IWebHostEnvironment env, ILogger<SoundLibraryController> logger)
        {
            _db = db; _accounts = accounts; _processor = processor; _env = env; _logger = logger;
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
                termsVersion = SoundLibraryRules.TermsVersion,
                termsAccepted = enabled && await SoundLibraryStore.TermsAcceptedAsync(_db, ownerId),
                canAcceptTerms = members.Contains(LoggedUserId()),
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
    }
}
