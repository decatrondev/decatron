using System;
using System.Linq;
using System.Net;
using System.Security.Claims;
using System.Threading.Tasks;
using Decatron.Attributes;
using Decatron.Data;
using Decatron.Services;
using Decatron.Services.SoundLibrary;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Decatron.Controllers
{
    /// <summary>
    /// Biblioteca de sonidos F5.1 — pedido público de retiro por derechos de autor, sin cuenta (/retiro-sonidos, /sound-takedown).
    /// El sonido se oculta de la biblioteca cuando quien reclama confirma su correo; sigue en los tableros mientras se resuelve.
    /// Topes (por correo, por conexión y de correos al día) y el interruptor del formulario: sound_library_settings, los maneja un admin.
    /// </summary>
    [ApiController]
    public class SoundTakedownController : ControllerBase
    {
        private readonly DecatronDbContext _db;
        private readonly EmailService _email;
        private readonly IConfiguration _config;
        private readonly ILogger<SoundTakedownController> _log;
        private readonly SoundTakedownNotifier _notify;

        public SoundTakedownController(DecatronDbContext db, EmailService email, IConfiguration config, ILogger<SoundTakedownController> log, SoundTakedownNotifier notify)
        {
            _db = db; _email = email; _config = config; _log = log; _notify = notify;
        }

        private string BaseUrl => (_config["SoundLibrary:PublicBaseUrl"] ?? "https://decatron.net").TrimEnd('/');

        private string ClientIp()
        {
            var forwarded = Request.Headers["X-Forwarded-For"].ToString();
            return string.IsNullOrWhiteSpace(forwarded)
                ? HttpContext.Connection.RemoteIpAddress?.ToString() ?? "anon"
                : forwarded.Split(',')[0].Trim();
        }

        /// <summary>Si el formulario está abierto (la página muestra el aviso de correo si no).</summary>
        [HttpGet("api/public/sound-library/takedown/config")]
        [AllowAnonymous]
        public async Task<IActionResult> PublicConfig()
        {
            var s = await SoundLibrarySettingsStore.GetAsync(_db);
            return Ok(new { success = true, enabled = s.TakedownsEnabled, maxPerEmailDay = s.TakedownMaxPerEmailDay });
        }

        /// <summary>Busca sonidos públicos por nombre, etiqueta o autor; con id, ese sonido (para el enlace «Pedir retiro» de cada sonido).</summary>
        [HttpGet("api/public/sound-library/takedown/sounds")]
        [AllowAnonymous]
        [EnableRateLimiting("sound-takedown-search")]
        public async Task<IActionResult> Sounds([FromQuery] string? q, [FromQuery] long? id)
        {
            if (!(await SoundLibrarySettingsStore.GetAsync(_db)).TakedownsEnabled) return Ok(new { success = true, sounds = Array.Empty<object>() });
            if (q?.Length > 60) q = q[..60];
            var rows = await SoundTakedownStore.SearchAsync(_db, q, id);
            return Ok(new
            {
                success = true,
                sounds = rows.Select(s => new { id = s.Id, name = s.Name, author = s.Author, mediaType = s.MediaType, durationMs = s.DurationMs, fileUrl = s.FileUrl, state = s.State }),
            });
        }

        public class TakedownRequest
        {
            public long SoundId { get; set; }
            public string? Name { get; set; }
            public string? Email { get; set; }
            public string? OriginalUrl { get; set; }
            public string? Detail { get; set; }
            public bool Statement { get; set; }
            public string? Locale { get; set; }
            /// <summary>Trampa para bots: el formulario lo deja oculto y vacío.</summary>
            public string? Website { get; set; }
        }

        [HttpPost("api/public/sound-library/takedown")]
        [AllowAnonymous]
        [EnableRateLimiting("sound-takedown")]
        [RequestSizeLimit(16 * 1024)]
        public async Task<IActionResult> Submit([FromBody] TakedownRequest req)
        {
            var ok = Ok(new { success = true });
            if (!string.IsNullOrEmpty(req.Website)) return ok; // bot: parece que salió bien y no se guarda nada

            var (error, clean) = SoundTakedownRules.Validate(new(req.SoundId, req.Name, req.Email, req.OriginalUrl, req.Detail, req.Statement, req.Locale));
            if (error != null) return BadRequest(new { success = false, code = error });

            var now = DateTime.UtcNow;
            var result = await SoundTakedownStore.RequestAsync(_db, clean!, SoundTakedownRules.Sha256(ClientIp()), now);
            switch (result.Code)
            {
                case null: break;
                case "duplicate": return ok; // ya hay uno vivo de ese correo para ese sonido: no se manda otro correo
                case "busy":
                    _log.LogWarning("[SoundTakedown] Tope diario de correos de confirmación alcanzado");
                    return StatusCode(503, new { success = false, code = "busy" });
                case "not_found": return NotFound(new { success = false, code = "not_found" });
                default: return BadRequest(new { success = false, code = result.Code });
            }

            var report = result.Report!;
            var path = clean!.Locale == "en" ? "/sound-takedown/confirm" : "/retiro-sonidos/confirmar";
            var (subject, html) = BuildConfirmationEmail(clean.Locale, result.SoundName ?? "", $"{BaseUrl}{path}?token={result.Token}");
            var (sent, _, mailError) = await _email.SendEmailAsync(clean.Email, subject, html, "Decatron <support@decatron.net>");
            if (!sent) _log.LogWarning("[SoundTakedown] No se pudo enviar la confirmación del pedido {Id} ({Error})", report.Id, mailError);
            _log.LogInformation("[SoundTakedown] Pedido {Id} del sonido {Sound}: esperando que confirme el correo", report.Id, report.SoundId);
            return ok;
        }

        public class ConfirmRequest { public string? Token { get; set; } }

        [HttpPost("api/public/sound-library/takedown/confirm")]
        [AllowAnonymous]
        [EnableRateLimiting("sound-takedown")]
        public async Task<IActionResult> Confirm([FromBody] ConfirmRequest req)
        {
            var r = await SoundTakedownStore.ConfirmAsync(_db, (req.Token ?? "").Trim(), DateTime.UtcNow);
            if (r.Code == null)
            {
                _log.LogInformation("[SoundTakedown] Pedido {Id} confirmado: sonido oculto de la biblioteca", r.ReportId);
                await _notify.ConfirmedAsync(r.ReportId ?? 0, r.SoundName ?? "");
            }
            if (r.Code is null or "already") return Ok(new { success = true, already = r.Code == "already", sound = r.SoundName });
            return BadRequest(new { success = false, code = r.Code });
        }

        // ── Admin: cola de pedidos (F5.2) ──

        private long AdminId() => long.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : 0;

        /// <summary>Pedidos por grupo: live (abiertos y apelados, por defecto), pending (sin confirmar el correo), closed, all.</summary>
        [HttpGet("api/admin/sound-library/takedowns")]
        [Authorize, RequireSystemOwner]
        public async Task<IActionResult> AdminTakedowns([FromQuery] string? group)
        {
            var now = DateTime.UtcNow;
            var rows = await SoundTakedownReview.AdminListAsync(_db, group, now);
            var counts = await _db.SoundLibraryReports.AsNoTracking().Where(r => r.Kind == SoundTakedownRules.Kind)
                .GroupBy(r => r.Status).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
            return Ok(new
            {
                success = true,
                now,
                strikesToBlock = SoundLibraryRules.StrikesToBlock,
                counts,
                reports = rows.Select(r => new
                {
                    id = r.Id, status = r.Status, createdAt = r.CreatedAt, confirmedAt = r.ConfirmedAt, appealDeadline = r.AppealDeadline,
                    decidedAt = r.DecidedAt, decidedBy = r.DecidedBy, strikeExpiresAt = r.StrikeExpiresAt,
                    claimantName = r.ClaimantName, claimantEmail = r.ClaimantEmail, originalUrl = r.OriginalUrl, detail = r.Detail, appealText = r.AppealText,
                    sound = new { id = r.SoundId, name = r.SoundName, status = r.SoundStatus, origin = r.SoundOrigin, mediaType = r.MediaType, durationMs = r.DurationMs, fileUrl = r.FileUrl, author = r.Author },
                    otherLive = r.OtherLive, authorStrikes = r.AuthorStrikes,
                }),
            });
        }

        /// <summary>Rechaza un pedido abierto: el sonido vuelve a la biblioteca si no le queda otro pedido vivo.</summary>
        [HttpPost("api/admin/sound-library/takedowns/{id:long}/reject")]
        [Authorize, RequireSystemOwner]
        public async Task<IActionResult> AdminReject(long id)
        {
            var r = await SoundTakedownReview.RejectAsync(_db, id, AdminId(), DateTime.UtcNow);
            if (r.Code != null) return r.Code == "not_found" ? NotFound(new { success = false, code = r.Code }) : BadRequest(new { success = false, code = r.Code });
            _log.LogInformation("[SoundTakedown] Pedido {Id} rechazado por {Admin}; sonido {Sound} queda {Status}", id, AdminId(), r.SoundId, r.SoundStatus);
            return Ok(new { success = true, soundStatus = r.SoundStatus });
        }

        public class AppealDecision { public bool Accept { get; set; } }

        /// <summary>Decide la apelación del sonido de ese pedido: aceptar = vuelve; rechazar = retiro firme.</summary>
        [HttpPost("api/admin/sound-library/takedowns/{id:long}/appeal-decision")]
        [Authorize, RequireSystemOwner]
        public async Task<IActionResult> AdminAppealDecision(long id, [FromBody] AppealDecision body)
        {
            var r = await SoundTakedownReview.DecideAppealAsync(_db, id, body.Accept, AdminId(), DateTime.UtcNow);
            if (r.Code != null) return r.Code == "not_found" ? NotFound(new { success = false, code = r.Code }) : BadRequest(new { success = false, code = r.Code });
            _log.LogInformation("[SoundTakedown] Apelación del pedido {Id} {Decision} por {Admin}; sonido {Sound} queda {Status}",
                id, body.Accept ? "aceptada" : "rechazada", AdminId(), r.SoundId, r.SoundStatus);
            return Ok(new { success = true, soundStatus = r.SoundStatus });
        }

        // ── Admin: reportes de contenido ofensivo (F5.3) ──

        /// <summary>Reportes agrupados por sonido: live (con reportes abiertos, por defecto) o closed.</summary>
        [HttpGet("api/admin/sound-library/reports")]
        [Authorize, RequireSystemOwner]
        public async Task<IActionResult> AdminReports([FromQuery] string? group)
        {
            var rows = await SoundReports.AdminListAsync(_db, group);
            var openSounds = await _db.SoundLibraryReports.AsNoTracking().Where(r => r.Kind == SoundReports.Kind && r.Status == SoundReports.Open)
                .Select(r => r.SoundId).Distinct().CountAsync();
            return Ok(new
            {
                success = true,
                openSounds,
                sounds = rows.Select(s => new
                {
                    soundId = s.SoundId, name = s.Name, status = s.Status, origin = s.Origin, mediaType = s.MediaType, adult = s.Adult, visibility = s.Visibility,
                    fileUrl = s.FileUrl, author = s.Author, openCount = s.OpenCount, lastAt = s.LastAt,
                    reports = s.Reports.Select(r => new { id = r.Id, reason = r.Reason, detail = r.Detail, reporter = r.Reporter, status = r.Status, createdAt = r.CreatedAt, decidedAt = r.DecidedAt, decidedBy = r.DecidedBy }),
                }),
            });
        }

        public class ReportDecision { public string? Action { get; set; } }

        /// <summary>Decide todos los reportes abiertos del sonido: dismiss, remove (sale de la biblioteca y de los tableros, sin strike) o adult.</summary>
        [HttpPost("api/admin/sound-library/reports/{soundId:long}/decide")]
        [Authorize, RequireSystemOwner]
        public async Task<IActionResult> AdminReportDecide(long soundId, [FromBody] ReportDecision body)
        {
            var r = await SoundReports.DecideAsync(_db, soundId, body.Action, AdminId(), DateTime.UtcNow);
            if (r.Code != null) return BadRequest(new { success = false, code = r.Code });
            _log.LogInformation("[SoundReport] Reportes del sonido {Sound} decididos por {Admin}: {Action}", soundId, AdminId(), body.Action);
            return Ok(new { success = true, soundStatus = r.SoundStatus });
        }

        // ── Admin: interruptor y topes ──

        [HttpGet("api/admin/sound-library/settings")]
        [Authorize, RequireSystemOwner]
        public async Task<IActionResult> AdminSettings()
        {
            var s = await SoundLibrarySettingsStore.GetAsync(_db);
            return Ok(new
            {
                success = true,
                takedownsEnabled = s.TakedownsEnabled, takedownMaxPerEmailDay = s.TakedownMaxPerEmailDay,
                takedownMaxPerIpDay = s.TakedownMaxPerIpDay, takedownMaxEmailsDay = s.TakedownMaxEmailsDay, reportMaxPerUserDay = s.ReportMaxPerUserDay, updatedAt = s.Id == 0 ? (DateTime?)null : s.UpdatedAt,
            });
        }

        [HttpPut("api/admin/sound-library/settings")]
        [Authorize, RequireSystemOwner]
        public async Task<IActionResult> AdminSaveSettings([FromBody] SoundLibrarySettingsStore.Update u)
        {
            var by = long.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : 0;
            var err = await SoundLibrarySettingsStore.SaveAsync(_db, u, by, DateTime.UtcNow);
            if (err != null) return BadRequest(new { success = false, code = err });
            _log.LogInformation("[SoundTakedown] Ajustes de la biblioteca cambiados por {User}", by);
            return await AdminSettings();
        }

        private static (string subject, string html) BuildConfirmationEmail(string locale, string soundName, string link)
        {
            var safe = WebUtility.HtmlEncode(link);
            var sound = WebUtility.HtmlEncode(soundName);
            const string button = "display:inline-block;background:#2f5fc6;color:#fff;padding:12px 20px;border-radius:6px;text-decoration:none;font-weight:bold";
            if (locale == "en")
                return ($"Confirm your takedown request: {soundName}",
                    $"<div style=\"font-family:Arial,sans-serif;max-width:480px;color:#12151c\"><h2 style=\"margin:0 0 12px\">Confirm your request</h2>" +
                    $"<p>We received a copyright takedown request for the sound <strong>«{sound}»</strong> in the Decatron sound library.</p>" +
                    $"<p>Open this link to confirm it. When you confirm, the sound is hidden from the library while the request is reviewed.</p>" +
                    $"<p><a href=\"{safe}\" style=\"{button}\">Confirm my request</a></p>" +
                    $"<p style=\"color:#5b6475;font-size:13px\">The link works for 48 hours. If you did not send this request, ignore this message and nothing will happen.</p></div>");
            return ($"Confirma tu pedido de retiro: {soundName}",
                $"<div style=\"font-family:Arial,sans-serif;max-width:480px;color:#12151c\"><h2 style=\"margin:0 0 12px\">Confirma tu pedido</h2>" +
                $"<p>Recibimos un pedido de retiro por derechos de autor del sonido <strong>«{sound}»</strong> de la biblioteca de sonidos de Decatron.</p>" +
                $"<p>Abre este enlace para confirmarlo. Al confirmarlo, el sonido se oculta de la biblioteca mientras se revisa el pedido.</p>" +
                $"<p><a href=\"{safe}\" style=\"{button}\">Confirmar mi pedido</a></p>" +
                $"<p style=\"color:#5b6475;font-size:13px\">El enlace sirve durante 48 horas. Si no enviaste este pedido, ignora este mensaje y no pasará nada.</p></div>");
        }
    }
}
