using Decatron.Core.Models;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Services.SoundLibrary
{
    /// <summary>
    /// F5.3 — Reporte de contenido ofensivo (distinto del retiro por derechos de autor). Plan: .dev/plans/biblioteca-sonidos/PLAN.md
    /// «Decisiones de F5.3». Solo con sesión; el sonido sigue visible hasta que decide un admin, sin ocultado automático por cantidad.
    /// El admin decide por sonido (todos sus reportes abiertos a la vez): descartar, quitar de la biblioteca (removed, como un retiro
    /// firme, pero no cuenta para la regla de 3) o marcarlo +18 sin quitarlo.
    /// </summary>
    public static class SoundReports
    {
        public const string Kind = "report";
        public const string Open = "open", Dismissed = "rejected", Removed = "accepted", AdultMarked = "adult_marked";
        public const int DetailMax = 1000, AdminListMax = 200;
        public static readonly string[] Reasons = { "hate", "sexual", "violence", "spam", "other" };
        public static readonly string[] Actions = { "dismiss", "remove", "adult" };

        private static IQueryable<SoundLibraryReport> All(DecatronDbContext db) => db.SoundLibraryReports.Where(r => r.Kind == Kind);

        /// <summary>Code null = guardado (FirstForSound: es el primer reporte abierto de ese sonido, para avisar a Discord una sola vez).</summary>
        public record CreateResult(string? Code, string? SoundName = null, bool FirstForSound = false);

        /// <summary>
        /// Reporta un sonido público de otra cuenta. Códigos: invalid_reason, invalid_detail, not_found (no es público o no está activo),
        /// own (es de la propia cuenta), duplicate (ya tiene uno abierto de esta persona), limit (tope diario por persona).
        /// </summary>
        public static async Task<CreateResult> CreateAsync(DecatronDbContext db, long reporterUserId, long accountOwnerId, long soundId,
            string? reason, string? detail, DateTime now)
        {
            if (reason == null || !Reasons.Contains(reason)) return new("invalid_reason");
            var text = (detail ?? "").Trim();
            if (text.Length > DetailMax) return new("invalid_detail");
            var sound = await db.SoundLibrarySounds.AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == soundId && s.Status == "active" && (s.Visibility == "public" || s.Origin == "decatron"));
            if (sound == null) return new("not_found");
            if (sound.OwnerUserId == accountOwnerId) return new("own", sound.Name);
            if (await All(db).AnyAsync(r => r.SoundId == soundId && r.ReporterUserId == reporterUserId && r.Status == Open)) return new("duplicate", sound.Name);
            var settings = await SoundLibrarySettingsStore.GetAsync(db);
            var since = now.AddDays(-1);
            if (await All(db).CountAsync(r => r.ReporterUserId == reporterUserId && r.CreatedAt >= since) >= settings.ReportMaxPerUserDay) return new("limit", sound.Name);

            var first = !await All(db).AnyAsync(r => r.SoundId == soundId && r.Status == Open);
            db.SoundLibraryReports.Add(new SoundLibraryReport
            {
                SoundId = soundId, Kind = Kind, Reason = reason, Detail = text, ReporterUserId = reporterUserId,
                Status = Open, CreatedAt = now, UpdatedAt = now,
            });
            await db.SaveChangesAsync();
            return new(null, sound.Name, first);
        }

        public record AdminReport(long Id, string Reason, string Detail, string? Reporter, string Status, DateTime CreatedAt, DateTime? DecidedAt, string? DecidedBy);
        public record AdminSound(long SoundId, string Name, string Status, string Origin, string MediaType, bool Adult, string Visibility, string? FileUrl,
            string? Author, int OpenCount, DateTime LastAt, List<AdminReport> Reports);

        /// <summary>Reportes agrupados por sonido: live = sonidos con reportes abiertos (los más reportados primero); closed = ya decididos.</summary>
        public static async Task<List<AdminSound>> AdminListAsync(DecatronDbContext db, string? group)
        {
            var closed = group == "closed";
            var soundIds = await All(db).AsNoTracking().Where(r => closed ? r.Status != Open : r.Status == Open)
                .GroupBy(r => r.SoundId).Select(g => new { g.Key, Last = g.Max(r => r.CreatedAt), Count = g.Count() })
                .OrderByDescending(x => closed ? 0 : x.Count).ThenByDescending(x => x.Last).Take(AdminListMax).Select(x => x.Key).ToListAsync();
            if (soundIds.Count == 0) return new();

            var reports = await All(db).AsNoTracking().Where(r => soundIds.Contains(r.SoundId)).OrderByDescending(r => r.CreatedAt).ToListAsync();
            var sounds = await db.SoundLibrarySounds.AsNoTracking().Include(s => s.MediaFile).Where(s => soundIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id);
            var userIds = reports.Select(r => r.ReporterUserId).Concat(reports.Select(r => r.DecidedBy)).Concat(sounds.Values.Select(s => s.OwnerUserId))
                .Where(x => x != null).Select(x => x!.Value).Distinct().ToList();
            var logins = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Login);
            string? Login(long? id) => id is long v && logins.TryGetValue(v, out var l) ? l : null;

            return soundIds.Where(sounds.ContainsKey).Select(id =>
            {
                var s = sounds[id];
                var mine = reports.Where(r => r.SoundId == id).ToList();
                var shown = closed ? mine.Where(r => r.Status != Open).ToList() : mine.Where(r => r.Status == Open).ToList();
                return new AdminSound(id, s.Name, s.Status, s.Origin, s.MediaType, s.Adult, s.Visibility, FileUrl(s),
                    s.Origin == "decatron" ? "Decatron" : Login(s.OwnerUserId), mine.Count(r => r.Status == Open), mine.Max(r => r.CreatedAt),
                    shown.Select(r => new AdminReport(r.Id, r.Reason, r.Detail, Login(r.ReporterUserId), r.Status, r.CreatedAt, r.DecidedAt, Login(r.DecidedBy))).ToList());
            }).ToList();
        }

        private static string? FileUrl(SoundLibrarySound s)
            => s.MediaFile != null ? Decatron.Core.Helpers.MediaPathHelpers.ToPublicPath(s.MediaFile.FilePath)
             : s.FilePath != null ? Decatron.Core.Helpers.MediaPathHelpers.ToPublicPath(s.FilePath) : null;

        /// <summary>
        /// El admin decide todos los reportes abiertos de un sonido: dismiss (sigue igual), remove (removed: sale de la biblioteca y deja de
        /// sonar en los tableros; sin strike) o adult (queda +18). Códigos: invalid_action, nothing_open.
        /// </summary>
        public static async Task<SoundTakedownReview.ActionResult> DecideAsync(DecatronDbContext db, long soundId, string? action, long adminId, DateTime now)
        {
            if (action == null || !Actions.Contains(action)) return new("invalid_action");
            var open = await All(db).Where(r => r.SoundId == soundId && r.Status == Open).ToListAsync();
            if (open.Count == 0) return new("nothing_open");
            var status = action == "remove" ? Removed : action == "adult" ? AdultMarked : Dismissed;
            foreach (var r in open) { r.Status = status; r.DecidedBy = adminId; r.DecidedAt = now; r.UpdatedAt = now; }
            var sound = await db.SoundLibrarySounds.FirstOrDefaultAsync(s => s.Id == soundId);
            var newlyRemoved = sound != null && action == "remove" && sound.Status != "removed";
            if (newlyRemoved) { sound!.Status = "removed"; sound.RemovedAt = now; sound.UpdatedAt = now; }
            if (sound != null && action == "adult" && !sound.Adult) { sound.Adult = true; sound.UpdatedAt = now; }
            await db.SaveChangesAsync();
            // F5.4: avisos al autor y, si se quitó, a cada cuenta que lo tenía en un botón
            if (action == "remove") await SoundNotices.AuthorAsync(db, sound, SoundNotices.ReportRemoved, open[0].Id, now);
            if (action == "adult") await SoundNotices.AuthorAsync(db, sound, SoundNotices.ReportAdult, open[0].Id, now);
            if (newlyRemoved) await SoundNotices.BoardsAsync(db, sound!, open[0].Id, now);
            return new(null, soundId, sound?.Name, sound?.Status);
        }

        public record OwnerDecision(long SoundId, string SoundName, string State, DateTime DecidedAt);

        /// <summary>Lo que el autor ve de los reportes: solo lo decidido en su contra (quitado o marcado +18), uno por sonido. Lo abierto no.</summary>
        public static async Task<List<OwnerDecision>> OwnerDecisionsAsync(DecatronDbContext db, long ownerId)
        {
            var rows = await All(db).AsNoTracking()
                .Where(r => (r.Status == Removed || r.Status == AdultMarked) && r.DecidedAt != null
                    && db.SoundLibrarySounds.Any(s => s.Id == r.SoundId && s.OwnerUserId == ownerId))
                .Select(r => new { r.SoundId, r.Status, DecidedAt = r.DecidedAt!.Value }).ToListAsync();
            if (rows.Count == 0) return new();
            var ids = rows.Select(r => r.SoundId).Distinct().ToList();
            var names = await db.SoundLibrarySounds.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name);
            return rows.GroupBy(r => r.SoundId).Select(g =>
            {
                var removed = g.Any(r => r.Status == Removed);
                return new OwnerDecision(g.Key, names.GetValueOrDefault(g.Key, ""), removed ? "removed_offensive" : "marked_adult", g.Max(r => r.DecidedAt));
            }).OrderByDescending(d => d.DecidedAt).ToList();
        }
    }
}
