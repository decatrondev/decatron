using Decatron.Core.Models;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Services.SoundLibrary
{
    /// <summary>
    /// F5.2 — Cola de admins, apelación del autor y retiro firme por plazo. Plan: .dev/plans/biblioteca-sonidos/PLAN.md
    /// «Decisiones de F5» y «Decisiones de F5.2».
    /// - Pedido confirmado (open): el sonido está oculto de la biblioteca y sigue en los tableros; el autor tiene 14 días para apelar.
    ///   Antes de que venza, el admin solo puede rechazarlo (el sonido vuelve).
    /// - Apelación (appealed): ya no vence sola; decide el admin (appeal_accepted → vuelve; appeal_rejected → firme).
    /// - Sin apelación al vencer el plazo: firme (accepted). El sonido queda removed: sale de la biblioteca y deja de sonar en todos
    ///   los tableros (las filas del botón no se borran), y cuenta 12 meses para la regla de 3. Varios firmes del mismo sonido = uno.
    /// </summary>
    public static class SoundTakedownReview
    {
        public const string Open = "open", Appealed = "appealed", Accepted = "accepted", Rejected = "rejected",
            AppealAccepted = "appeal_accepted", AppealRejected = "appeal_rejected";
        public const int AppealMin = 20, AppealMax = 2000, AdminListMax = 200;

        public static readonly string[] Live = { Open, Appealed };
        public static readonly string[] Closed = { Accepted, Rejected, AppealAccepted, AppealRejected };

        /// <summary>Limpia el texto de la apelación; null si no cumple el largo.</summary>
        public static string? CleanAppeal(string? text)
        {
            var t = (text ?? "").Trim();
            return t.Length < AppealMin || t.Length > AppealMax ? null : t;
        }

        /// <summary>Estado de un sonido para su autor, mirando todos sus pedidos confirmados: en revisión gana a apelado, y este a cerrado.</summary>
        public static string OwnerState(IEnumerable<string> statuses)
        {
            var s = statuses.ToList();
            if (s.Contains(Open)) return "in_review";
            if (s.Contains(Appealed)) return "appealed";
            if (s.Contains(Accepted) || s.Contains(AppealRejected)) return "removed";
            return "restored";
        }

        private static IQueryable<SoundLibraryReport> Takedowns(DecatronDbContext db) => db.SoundLibraryReports.Where(r => r.Kind == SoundTakedownRules.Kind);

        // ── Admin ──

        public record AdminRow(long Id, string Status, DateTime CreatedAt, DateTime? ConfirmedAt, DateTime? AppealDeadline, DateTime? DecidedAt,
            string? DecidedBy, DateTime? StrikeExpiresAt, string? ClaimantName, string? ClaimantEmail, string? OriginalUrl, string Detail,
            string? AppealText, long SoundId, string SoundName, string SoundStatus, string SoundOrigin, string MediaType, int? DurationMs,
            string? FileUrl, string? Author, int OtherLive, int AuthorStrikes);

        /// <summary>Pedidos de retiro por grupo: live (abiertos y apelados), pending (sin confirmar el correo), closed, all.</summary>
        public static async Task<List<AdminRow>> AdminListAsync(DecatronDbContext db, string? group, DateTime now)
        {
            var q = Takedowns(db).AsNoTracking();
            q = group switch
            {
                "pending" => q.Where(r => r.Status == SoundTakedownRules.StatusPendingEmail),
                "closed" => q.Where(r => Closed.Contains(r.Status)),
                "all" => q,
                _ => q.Where(r => Live.Contains(r.Status)),
            };
            var reports = await q.OrderBy(r => r.Status == Appealed ? 0 : r.Status == Open ? 1 : 2)
                .ThenBy(r => r.AppealDeadline).ThenByDescending(r => r.CreatedAt).Take(AdminListMax).ToListAsync();
            if (reports.Count == 0) return new();

            var soundIds = reports.Select(r => r.SoundId).Distinct().ToList();
            var sounds = await db.SoundLibrarySounds.AsNoTracking().Include(s => s.MediaFile).Where(s => soundIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id);
            var liveBySound = await Takedowns(db).AsNoTracking().Where(r => soundIds.Contains(r.SoundId) && Live.Contains(r.Status))
                .GroupBy(r => r.SoundId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
            var userIds = sounds.Values.Where(s => s.OwnerUserId != null).Select(s => s.OwnerUserId!.Value)
                .Concat(reports.Where(r => r.DecidedBy != null).Select(r => r.DecidedBy!.Value)).Distinct().ToList();
            var logins = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Login);
            var strikes = new Dictionary<long, int>();
            foreach (var owner in sounds.Values.Where(s => s.OwnerUserId != null).Select(s => s.OwnerUserId!.Value).Distinct())
                strikes[owner] = await SoundLibraryStore.ActiveStrikesAsync(db, owner, now);

            return reports.Select(r =>
            {
                sounds.TryGetValue(r.SoundId, out var s);
                var owner = s?.OwnerUserId;
                var live = liveBySound.TryGetValue(r.SoundId, out var n) ? n : 0;
                return new AdminRow(r.Id, r.Status, r.CreatedAt, r.ConfirmedAt, r.AppealDeadline, r.DecidedAt,
                    r.DecidedBy is long d && logins.TryGetValue(d, out var dl) ? dl : null, r.StrikeExpiresAt,
                    r.ClaimantName, r.ClaimantEmail, r.OriginalUrl, r.Detail, r.AppealText, r.SoundId,
                    s?.Name ?? "", s?.Status ?? "removed", s?.Origin ?? "", s?.MediaType ?? "sound", s?.DurationMs,
                    s == null ? null : FileUrl(s),
                    s?.Origin == "decatron" ? "Decatron" : owner is long o && logins.TryGetValue(o, out var ol) ? ol : null,
                    Math.Max(0, live - (Live.Contains(r.Status) ? 1 : 0)),
                    owner is long so && strikes.TryGetValue(so, out var k) ? k : 0);
            }).ToList();
        }

        private static string? FileUrl(SoundLibrarySound s)
            => s.MediaFile != null ? Decatron.Core.Helpers.MediaPathHelpers.ToPublicPath(s.MediaFile.FilePath)
             : s.FilePath != null ? Decatron.Core.Helpers.MediaPathHelpers.ToPublicPath(s.FilePath) : null;

        /// <summary>Resultado de una acción. Code null = hecho; SoundName para el registro y el aviso.</summary>
        public record ActionResult(string? Code, long? SoundId = null, string? SoundName = null, string? SoundStatus = null);

        /// <summary>
        /// El admin rechaza un pedido abierto (antes o después de que venza no importa: firme solo lo deja la tarea o una apelación rechazada).
        /// El sonido vuelve a la biblioteca si no le queda otro pedido vivo.
        /// </summary>
        public static async Task<ActionResult> RejectAsync(DecatronDbContext db, long reportId, long adminId, DateTime now)
        {
            var report = await Takedowns(db).FirstOrDefaultAsync(r => r.Id == reportId);
            if (report == null) return new("not_found");
            if (report.Status != Open) return new("not_open");
            await using var tx = db.Database.CurrentTransaction == null ? await db.Database.BeginTransactionAsync() : null;
            report.Status = Rejected; report.DecidedBy = adminId; report.DecidedAt = now; report.UpdatedAt = now;
            await db.SaveChangesAsync();
            var sound = await RestoreIfClearAsync(db, report.SoundId, now);
            await SoundNotices.AuthorAsync(db, sound, SoundNotices.TakedownRejected, report.Id, now);
            if (tx != null) await tx.CommitAsync();
            return new(null, report.SoundId, sound?.Name, sound?.Status);
        }

        /// <summary>El admin decide la apelación de un sonido (todas las apeladas de ese sonido a la vez): aceptar = vuelve; rechazar = firme.</summary>
        public static async Task<ActionResult> DecideAppealAsync(DecatronDbContext db, long reportId, bool accept, long adminId, DateTime now)
        {
            var report = await Takedowns(db).FirstOrDefaultAsync(r => r.Id == reportId);
            if (report == null) return new("not_found");
            if (report.Status != Appealed) return new("not_appealed");
            await using var tx = db.Database.CurrentTransaction == null ? await db.Database.BeginTransactionAsync() : null;
            var appealed = await Takedowns(db).Where(r => r.SoundId == report.SoundId && r.Status == Appealed).ToListAsync();
            SoundLibrarySound? sound;
            if (accept)
            {
                foreach (var r in appealed) { r.Status = AppealAccepted; r.DecidedBy = adminId; r.DecidedAt = now; r.UpdatedAt = now; }
                await db.SaveChangesAsync();
                sound = await RestoreIfClearAsync(db, report.SoundId, now);
                await SoundNotices.AuthorAsync(db, sound, SoundNotices.AppealAccepted, report.Id, now);
            }
            else
            {
                foreach (var r in appealed) { r.Status = AppealRejected; r.DecidedBy = adminId; }
                sound = await FirmSoundAsync(db, report.SoundId, appealed, now);
                await SoundNotices.AuthorAsync(db, sound, SoundNotices.AppealRejected, report.Id, now);
            }
            if (tx != null) await tx.CommitAsync();
            return new(null, report.SoundId, sound?.Name, sound?.Status);
        }

        /// <summary>Vuelve a la biblioteca un sonido oculto que ya no tiene pedidos vivos. Un retirado no vuelve.</summary>
        private static async Task<SoundLibrarySound?> RestoreIfClearAsync(DecatronDbContext db, long soundId, DateTime now)
        {
            var sound = await db.SoundLibrarySounds.FirstOrDefaultAsync(s => s.Id == soundId);
            if (sound == null || sound.Status != "hidden") return sound;
            if (await Takedowns(db).AnyAsync(r => r.SoundId == soundId && Live.Contains(r.Status))) return sound;
            sound.Status = "active"; sound.UpdatedAt = now;
            await db.SaveChangesAsync();
            return sound;
        }

        /// <summary>
        /// Retiro firme del sonido: los pedidos dados quedan con su estado de cierre (accepted si venían abiertos) y los demás abiertos del
        /// mismo sonido también se cierran como firmes. Todos cuentan 12 meses (la regla de 3 cuenta una vez por sonido). Guarda los cambios.
        /// </summary>
        private static async Task<SoundLibrarySound?> FirmSoundAsync(DecatronDbContext db, long soundId, List<SoundLibraryReport> closing, DateTime now)
        {
            var stillOpen = await Takedowns(db).Where(r => r.SoundId == soundId && r.Status == Open).ToListAsync();
            foreach (var r in closing.Concat(stillOpen).DistinctBy(r => r.Id))
            {
                if (r.Status == Open) r.Status = Accepted;
                r.DecidedAt ??= now; r.StrikeExpiresAt = now + SoundLibraryRules.StrikeLifetime; r.UpdatedAt = now;
            }
            var sound = await db.SoundLibrarySounds.FirstOrDefaultAsync(s => s.Id == soundId);
            var newlyRemoved = sound != null && sound.Status != "removed";
            if (newlyRemoved) { sound!.Status = "removed"; sound.RemovedAt = now; sound.UpdatedAt = now; }
            await db.SaveChangesAsync();
            // F5.4: cada cuenta que lo tenía en un botón se entera de que ya no suena
            if (newlyRemoved) await SoundNotices.BoardsAsync(db, sound!, closing.FirstOrDefault()?.Id, now);
            return sound;
        }

        public record Firmed(long SoundId, string SoundName, string? Author, int Reports);

        /// <summary>
        /// Tarea de cada hora: los pedidos abiertos con el plazo vencido quedan firmes. Un sonido con una apelación esperando al admin no se
        /// toca (decide el admin). Devuelve los sonidos retirados, para el registro y el aviso a Discord.
        /// </summary>
        public static async Task<List<Firmed>> FirmExpiredAsync(DecatronDbContext db, DateTime now)
        {
            var due = await Takedowns(db).Where(r => r.Status == Open && r.AppealDeadline != null && r.AppealDeadline <= now
                    && !db.SoundLibraryReports.Any(x => x.Kind == SoundTakedownRules.Kind && x.SoundId == r.SoundId && x.Status == Appealed))
                .ToListAsync();
            var result = new List<Firmed>();
            foreach (var group in due.GroupBy(r => r.SoundId))
            {
                await using var tx = db.Database.CurrentTransaction == null ? await db.Database.BeginTransactionAsync() : null;
                var sound = await FirmSoundAsync(db, group.Key, group.ToList(), now);
                await SoundNotices.AuthorAsync(db, sound, SoundNotices.TakedownFirm, group.First().Id, now);
                if (tx != null) await tx.CommitAsync();
                string? author = sound?.Origin == "decatron" ? "Decatron"
                    : sound?.OwnerUserId is long o ? await db.Users.AsNoTracking().Where(u => u.Id == o).Select(u => u.Login).FirstOrDefaultAsync() : null;
                result.Add(new Firmed(group.Key, sound?.Name ?? "", author, group.Count()));
            }
            return result;
        }

        // ── Autor (pestaña Retiros del panel) ──

        public record OwnerCase(long SoundId, string SoundName, string SoundStatus, string MediaType, string? FileUrl, string State,
            DateTime? ConfirmedAt, DateTime? AppealDeadline, string? AppealText, DateTime? DecidedAt, int Reports, List<string> OriginalUrls);

        /// <summary>Los sonidos de la cuenta con pedidos confirmados (los que esperan el correo de quien reclama no se muestran), uno por sonido.</summary>
        public static async Task<List<OwnerCase>> OwnerCasesAsync(DecatronDbContext db, long ownerId)
        {
            var reports = await Takedowns(db).AsNoTracking()
                .Where(r => r.Status != SoundTakedownRules.StatusPendingEmail && db.SoundLibrarySounds.Any(s => s.Id == r.SoundId && s.OwnerUserId == ownerId))
                .ToListAsync();
            if (reports.Count == 0) return new();
            var ids = reports.Select(r => r.SoundId).Distinct().ToList();
            var sounds = await db.SoundLibrarySounds.AsNoTracking().Include(s => s.MediaFile).Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id);
            return reports.GroupBy(r => r.SoundId).Select(g =>
            {
                var s = sounds[g.Key];
                var open = g.Where(r => r.Status == Open).ToList();
                var appeal = g.Where(r => r.AppealText != null).OrderByDescending(r => r.UpdatedAt).FirstOrDefault();
                return new OwnerCase(g.Key, s.Name, s.Status, s.MediaType, FileUrl(s), OwnerState(g.Select(r => r.Status)),
                    g.Min(r => r.ConfirmedAt), open.Count > 0 ? open.Min(r => r.AppealDeadline) : null, appeal?.AppealText,
                    g.Max(r => r.DecidedAt), g.Count(),
                    // El autor ve la obra que se reclama (le sirve para apelar), nunca el nombre ni el correo de quien reclama.
                    g.Select(r => r.OriginalUrl).Where(u => !string.IsNullOrWhiteSpace(u)).Select(u => u!).Distinct().ToList());
            }).OrderBy(c => c.State == "in_review" ? 0 : c.State == "appealed" ? 1 : 2).ThenByDescending(c => c.ConfirmedAt).ToList();
        }

        /// <summary>
        /// El autor apela: todos los pedidos abiertos y en plazo de ese sonido pasan a appealed con su texto. Códigos: invalid_text,
        /// not_found (no es un sonido de la cuenta), nothing_to_appeal (sin pedidos abiertos en plazo).
        /// </summary>
        public static async Task<ActionResult> AppealAsync(DecatronDbContext db, long ownerId, long soundId, string? text, DateTime now)
        {
            var clean = CleanAppeal(text);
            if (clean == null) return new("invalid_text");
            var sound = await db.SoundLibrarySounds.AsNoTracking().FirstOrDefaultAsync(s => s.Id == soundId && s.OwnerUserId == ownerId);
            if (sound == null) return new("not_found");
            var open = await Takedowns(db).Where(r => r.SoundId == soundId && r.Status == Open && r.AppealDeadline > now).ToListAsync();
            if (open.Count == 0) return new("nothing_to_appeal");
            foreach (var r in open) { r.Status = Appealed; r.AppealText = clean; r.UpdatedAt = now; }
            await db.SaveChangesAsync();
            return new(null, soundId, sound.Name, sound.Status);
        }
    }
}
