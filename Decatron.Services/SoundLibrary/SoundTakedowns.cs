using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Decatron.Core.Models;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Services.SoundLibrary
{
    /// <summary>
    /// F5.1 — Pedido público de retiro por derechos de autor (sin cuenta). Plan: .dev/plans/biblioteca-sonidos/PLAN.md «Decisiones de F5».
    /// El pedido queda en pending_email hasta que quien reclama abre el enlace del correo; recién ahí pasa a open, el sonido se
    /// oculta de la biblioteca (sigue en los tableros) y empiezan los 14 días del autor para apelar.
    /// </summary>
    public static class SoundTakedownRules
    {
        public const string Kind = "takedown";
        public const string Reason = "copyright";
        public const string StatusPendingEmail = "pending_email";
        public const string StatusOpen = "open";
        public static readonly TimeSpan ConfirmLifetime = TimeSpan.FromHours(48);
        public const int NameMin = 2, NameMax = 100, EmailMax = 200, UrlMax = 500, DetailMax = 2000, SearchMax = 10;

        private static readonly Regex EmailRx = new(@"^[^@\s]+@[^@\s]+\.[^@\s]{2,}$", RegexOptions.Compiled);

        public record Request(long SoundId, string? Name, string? Email, string? OriginalUrl, string? Detail, bool Statement, string? Locale);
        public record Clean(long SoundId, string Name, string Email, string OriginalUrl, string Detail, string Locale);

        /// <summary>Valida y limpia lo que llega del formulario. Devuelve el código del primer error o los datos limpios.</summary>
        public static (string? Error, Clean? Value) Validate(Request r)
        {
            if (r.SoundId <= 0) return ("no_sound", null);
            var name = Regex.Replace((r.Name ?? "").Trim(), @"\s+", " ");
            if (name.Length < NameMin || name.Length > NameMax) return ("invalid_name", null);
            var email = (r.Email ?? "").Trim().ToLowerInvariant();
            if (email.Length == 0 || email.Length > EmailMax || !EmailRx.IsMatch(email)) return ("invalid_email", null);
            var url = (r.OriginalUrl ?? "").Trim();
            if (url.Length > UrlMax || !Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp))
                return ("invalid_url", null);
            var detail = (r.Detail ?? "").Trim();
            if (detail.Length > DetailMax) return ("invalid_detail", null);
            if (!r.Statement) return ("no_statement", null);
            return (null, new Clean(r.SoundId, name, email, u.ToString(), detail, r.Locale == "en" ? "en" : "es"));
        }

        public static string Sha256(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();

        public static string NewToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');

        public static bool IsTokenShape(string? t) => t != null && t.Length >= 20 && t.Length <= 100;
    }

    public static class SoundLibrarySettingsStore
    {
        /// <summary>Los ajustes del tenant; sin fila, los valores base (formulario apagado, 3 por correo, 10 por conexión, 40 correos al día, 10 reportes por persona).</summary>
        public static async Task<SoundLibrarySettings> GetAsync(DecatronDbContext db)
            => await db.SoundLibrarySettings.AsNoTracking().OrderBy(s => s.Id).FirstOrDefaultAsync() ?? new SoundLibrarySettings();

        public record Update(bool? TakedownsEnabled, int? TakedownMaxPerEmailDay, int? TakedownMaxPerIpDay, int? TakedownMaxEmailsDay, int? ReportMaxPerUserDay = null);

        /// <summary>Guarda lo que llega (lo demás queda igual). Topes entre 1 y 1000; devuelve el código de error o null.</summary>
        public static async Task<string?> SaveAsync(DecatronDbContext db, Update u, long by, DateTime now)
        {
            static bool Bad(int? v) => v is < 1 or > 1000;
            if (Bad(u.TakedownMaxPerEmailDay) || Bad(u.TakedownMaxPerIpDay) || Bad(u.TakedownMaxEmailsDay) || Bad(u.ReportMaxPerUserDay)) return "bad_limit";
            var row = await db.SoundLibrarySettings.OrderBy(s => s.Id).FirstOrDefaultAsync();
            if (row == null) { row = new SoundLibrarySettings { CreatedAt = now }; db.SoundLibrarySettings.Add(row); }
            if (u.TakedownsEnabled is bool e) row.TakedownsEnabled = e;
            if (u.TakedownMaxPerEmailDay is int a) row.TakedownMaxPerEmailDay = a;
            if (u.TakedownMaxPerIpDay is int b) row.TakedownMaxPerIpDay = b;
            if (u.TakedownMaxEmailsDay is int c) row.TakedownMaxEmailsDay = c;
            if (u.ReportMaxPerUserDay is int d) row.ReportMaxPerUserDay = d;
            row.UpdatedBy = by; row.UpdatedAt = now;
            await db.SaveChangesAsync();
            return null;
        }
    }

    public static class SoundTakedownStore
    {
        /// <summary>Un sonido que se puede reclamar: público. «in_review» si ya está oculto por otro pedido, «removed» si ya se retiró.</summary>
        public record PublicSound(long Id, string Name, string? Author, string MediaType, int? DurationMs, string? FileUrl, string State);

        /// <summary>Sonidos públicos de la biblioteca por nombre, etiqueta o autor (como Explorar); con id, solo ese (aunque esté en revisión).</summary>
        public static async Task<List<PublicSound>> SearchAsync(DecatronDbContext db, string? q, long? id)
        {
            var query = db.SoundLibrarySounds.AsNoTracking().Include(s => s.MediaFile).Where(s => s.Visibility == "public" || s.Origin == "decatron");
            if (id is long one) query = query.Where(s => s.Id == one);
            else
            {
                // Igual que Explorar: nombre por parte del texto, etiqueta exacta; además el autor
                var term = (q ?? "").Trim().ToLowerInvariant();
                if (term.Length < 2) return new();
                var like = "%" + term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
                var tag = System.Text.Json.JsonSerializer.Serialize(new[] { term });
                query = query.Where(s => s.Status == "active" && (EF.Functions.ILike(s.Name, like) || EF.Functions.JsonContains(s.Tags, tag)
                    || db.Users.Any(u => u.Id == s.OwnerUserId && EF.Functions.ILike(u.Login, like))));
            }
            var rows = await query.OrderByDescending(s => s.PlaysCount).ThenByDescending(s => s.Id).Take(SoundTakedownRules.SearchMax).ToListAsync();
            var ownerIds = rows.Where(s => s.OwnerUserId != null).Select(s => s.OwnerUserId!.Value).Distinct().ToList();
            var authors = await db.Users.AsNoTracking().Where(u => ownerIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Login);
            return rows.Select(s => new PublicSound(s.Id, s.Name,
                s.Origin == "decatron" ? "Decatron" : s.OwnerUserId is long o && authors.TryGetValue(o, out var n) ? n : null,
                s.MediaType, s.DurationMs, s.Status == "active" ? FileUrl(s) : null,
                s.Status == "active" ? "active" : s.Status == "hidden" ? "in_review" : "removed")).ToList();
        }

        private static string? FileUrl(SoundLibrarySound s)
            => s.MediaFile != null ? Decatron.Core.Helpers.MediaPathHelpers.ToPublicPath(s.MediaFile.FilePath)
             : s.FilePath != null ? Decatron.Core.Helpers.MediaPathHelpers.ToPublicPath(s.FilePath) : null;

        /// <summary>
        /// Resultado del alta. Code: null = guardado, hay que mandar el correo con Token; «duplicate» = ya había uno igual pendiente o abierto
        /// (no se manda otro correo); los demás son errores (not_enabled, not_found, in_review, removed, limit_email, limit_ip, busy).
        /// </summary>
        public record RequestResult(string? Code, SoundLibraryReport? Report, string? Token, string? SoundName);

        public static async Task<RequestResult> RequestAsync(DecatronDbContext db, SoundTakedownRules.Clean c, string ipHash, DateTime now)
        {
            var settings = await SoundLibrarySettingsStore.GetAsync(db);
            if (!settings.TakedownsEnabled) return new("not_enabled", null, null, null);

            var sound = await db.SoundLibrarySounds.AsNoTracking().FirstOrDefaultAsync(s => s.Id == c.SoundId && (s.Visibility == "public" || s.Origin == "decatron"));
            if (sound == null) return new("not_found", null, null, null);
            if (sound.Status == "removed") return new("removed", null, null, sound.Name);

            var takedowns = db.SoundLibraryReports.Where(r => r.Kind == SoundTakedownRules.Kind);
            // Mismo correo y mismo sonido con un pedido vivo: no se repite (ni se manda otro correo)
            var live = await takedowns.AnyAsync(r => r.SoundId == c.SoundId && r.ClaimantEmail == c.Email
                && ((r.Status == SoundTakedownRules.StatusPendingEmail && r.ConfirmExpiresAt > now) || r.Status == SoundTakedownRules.StatusOpen || r.Status == "appealed"));
            if (live) return new("duplicate", null, null, sound.Name);
            if (sound.Status == "hidden") return new("in_review", null, null, sound.Name);

            var since = now.AddDays(-1);
            if (await takedowns.CountAsync(r => r.ClaimantEmail == c.Email && r.CreatedAt >= since) >= settings.TakedownMaxPerEmailDay) return new("limit_email", null, null, sound.Name);
            if (await takedowns.CountAsync(r => r.IpHash == ipHash && r.CreatedAt >= since) >= settings.TakedownMaxPerIpDay) return new("limit_ip", null, null, sound.Name);
            // Cada pedido manda un correo: el tope global protege la cuota de correo que comparte el resto del bot
            if (await takedowns.CountAsync(r => r.CreatedAt >= since) >= settings.TakedownMaxEmailsDay) return new("busy", null, null, sound.Name);

            var token = SoundTakedownRules.NewToken();
            var report = new SoundLibraryReport
            {
                SoundId = sound.Id, Kind = SoundTakedownRules.Kind, Reason = SoundTakedownRules.Reason, Detail = c.Detail,
                ClaimantName = c.Name, ClaimantEmail = c.Email, OriginalUrl = c.OriginalUrl, StatementAt = now,
                Status = SoundTakedownRules.StatusPendingEmail, ConfirmTokenHash = SoundTakedownRules.Sha256(token),
                ConfirmExpiresAt = now + SoundTakedownRules.ConfirmLifetime, IpHash = ipHash, Locale = c.Locale, CreatedAt = now, UpdatedAt = now,
            };
            db.SoundLibraryReports.Add(report);
            await db.SaveChangesAsync();
            return new(null, report, token, sound.Name);
        }

        /// <summary>Resultado de abrir el enlace. Code: null = confirmado ahora; already = ya estaba confirmado; invalid_token; expired; not_enabled.</summary>
        public record ConfirmResult(string? Code, long? ReportId, string? SoundName);

        public static async Task<ConfirmResult> ConfirmAsync(DecatronDbContext db, string token, DateTime now)
        {
            if (!SoundTakedownRules.IsTokenShape(token)) return new("invalid_token", null, null);
            var hash = SoundTakedownRules.Sha256(token);
            var report = await db.SoundLibraryReports.FirstOrDefaultAsync(r => r.ConfirmTokenHash == hash && r.Kind == SoundTakedownRules.Kind);
            if (report == null) return new("invalid_token", null, null);
            var sound = await db.SoundLibrarySounds.FirstOrDefaultAsync(s => s.Id == report.SoundId);
            if (report.ConfirmedAt != null) return new("already", report.Id, sound?.Name);
            if (report.Status != SoundTakedownRules.StatusPendingEmail || report.ConfirmExpiresAt == null || report.ConfirmExpiresAt <= now)
                return new("expired", report.Id, sound?.Name);
            if (!(await SoundLibrarySettingsStore.GetAsync(db)).TakedownsEnabled) return new("not_enabled", report.Id, sound?.Name);
            // Ya retirado por otro pedido mientras este esperaba el correo (F5.2): no se reabre nada
            if (sound == null || sound.Status == "removed") return new("removed", report.Id, sound?.Name);

            await using var tx = db.Database.CurrentTransaction == null ? await db.Database.BeginTransactionAsync() : null;
            report.Status = SoundTakedownRules.StatusOpen;
            report.ConfirmedAt = now;
            report.AppealDeadline = now + SoundLibraryRules.AppealWindow; // los 14 días del autor empiezan con el pedido confirmado
            report.UpdatedAt = now;
            // Se oculta de la biblioteca; los tableros que ya lo tienen lo siguen usando mientras se resuelve
            if (sound != null && sound.Status == "active") { sound.Status = "hidden"; sound.UpdatedAt = now; }
            await db.SaveChangesAsync();
            // F5.4: aviso al autor con el plazo para apelar
            await SoundNotices.AuthorAsync(db, sound, SoundNotices.TakedownReceived, report.Id, now, new { deadline = report.AppealDeadline });
            if (tx != null) await tx.CommitAsync();
            return new(null, report.Id, sound?.Name);
        }
    }
}
