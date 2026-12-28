using System.Text.Json;
using Decatron.Core.Models;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Services.SoundLibrary
{
    /// <summary>
    /// F5.4 — Avisos de la biblioteca a cada cuenta (panel siempre; mensaje directo de Discord lo manda SoundNoticeDeliveryService).
    /// Plan: .dev/plans/biblioteca-sonidos/PLAN.md «Decisiones de F5.4». Crear un aviso nunca frena la acción que lo origina.
    /// </summary>
    public static class SoundNotices
    {
        public const string TakedownReceived = "takedown_received", TakedownRejected = "takedown_rejected", TakedownFirm = "takedown_firm",
            AppealAccepted = "appeal_accepted", AppealRejected = "appeal_rejected", ReportRemoved = "report_removed", ReportAdult = "report_adult",
            BoardSoundRemoved = "board_sound_removed";
        public static readonly TimeSpan SeenLifetime = TimeSpan.FromDays(90);
        public const int PanelMax = 100;

        /// <summary>Aviso al autor del sonido (los de Decatron no tienen autor: no se avisa a nadie). Guarda los cambios.</summary>
        public static async Task AuthorAsync(DecatronDbContext db, SoundLibrarySound? sound, string kind, long? reportId, DateTime now, object? detail = null)
        {
            if (sound?.OwnerUserId is not long owner) return;
            db.SoundLibraryNotices.Add(new SoundLibraryNotice
            {
                ChannelOwnerId = owner, Kind = kind, SoundId = sound.Id, ReportId = reportId, SoundName = Trim(sound.Name),
                Detail = JsonSerializer.Serialize(detail ?? new { }), CreatedAt = now,
            });
            await db.SaveChangesAsync();
        }

        /// <summary>Aviso a cada cuenta que tiene el sonido en algún botón: deja de sonar (con los nombres de los botones). Guarda los cambios.</summary>
        public static async Task BoardsAsync(DecatronDbContext db, SoundLibrarySound sound, long? reportId, DateTime now)
        {
            // También donde es el efecto de pantalla completa (F10): deja de verse
            var rows = await (from b in db.SoundBoardButtons
                              where db.SoundBoardButtonMedia.Any(m => m.ButtonId == b.Id && m.SoundId == sound.Id)
                                    || db.SoundBoardButtonEffects.Any(e => e.ButtonId == b.Id && e.SoundId == sound.Id)
                              select new { b.ChannelOwnerId, b.Name }).AsNoTracking().ToListAsync();
            foreach (var g in rows.GroupBy(r => r.ChannelOwnerId))
                db.SoundLibraryNotices.Add(new SoundLibraryNotice
                {
                    ChannelOwnerId = g.Key, Kind = BoardSoundRemoved, SoundId = sound.Id, ReportId = reportId, SoundName = Trim(sound.Name),
                    Detail = JsonSerializer.Serialize(new { buttons = g.Select(x => x.Name).Distinct().OrderBy(x => x).ToArray() }), CreatedAt = now,
                });
            if (rows.Count > 0) await db.SaveChangesAsync();
        }

        private static string Trim(string s) => s.Length > 100 ? s[..100] : s;

        /// <summary>Los avisos de la cuenta, lo más nuevo primero, y cuántos sin leer.</summary>
        public static async Task<(List<SoundLibraryNotice> Items, int Unseen)> ListAsync(DecatronDbContext db, long ownerId)
        {
            var q = db.SoundLibraryNotices.AsNoTracking().Where(n => n.ChannelOwnerId == ownerId);
            var items = await q.OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id).Take(PanelMax).ToListAsync();
            return (items, await q.CountAsync(n => n.SeenAt == null));
        }

        public static Task<int> UnseenAsync(DecatronDbContext db, long ownerId)
            => db.SoundLibraryNotices.CountAsync(n => n.ChannelOwnerId == ownerId && n.SeenAt == null);

        /// <summary>Marca leídos todos los avisos de la cuenta. Devuelve cuántos cambió.</summary>
        public static Task<int> MarkSeenAsync(DecatronDbContext db, long ownerId, DateTime now)
            => db.SoundLibraryNotices.Where(n => n.ChannelOwnerId == ownerId && n.SeenAt == null)
                .ExecuteUpdateAsync(u => u.SetProperty(n => n.SeenAt, now));

        /// <summary>Borra los avisos leídos hace más de 90 días.</summary>
        public static Task<int> CleanupAsync(DecatronDbContext db, DateTime now)
        {
            var before = now - SeenLifetime;
            return db.SoundLibraryNotices.Where(n => n.SeenAt != null && n.SeenAt < before).ExecuteDeleteAsync();
        }

        // ── Texto del mensaje directo (uno por cuenta con todos sus avisos pendientes) ──

        public static string DmText(IEnumerable<SoundLibraryNotice> notices, string? language, string panelUrl)
        {
            var en = language?.StartsWith("en", StringComparison.OrdinalIgnoreCase) == true;
            var lines = notices.OrderBy(n => n.CreatedAt).Select(n => "• " + Line(n, en)).ToList();
            var head = en ? "🔔 Decatron sound library" : "🔔 Biblioteca de sonidos de Decatron";
            var foot = en ? $"Details in your panel: {panelUrl}" : $"Detalles en tu panel: {panelUrl}";
            return $"{head}\n{string.Join("\n", lines)}\n{foot}";
        }

        public static string Line(SoundLibraryNotice n, bool en)
        {
            var name = SoundTakedownNotifier.Plain(n.SoundName, 80);
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(n.Detail) ? "{}" : n.Detail);
            var d = doc.RootElement;
            string Deadline() => d.TryGetProperty("deadline", out var x) && x.TryGetDateTime(out var dt)
                ? dt.ToString(en ? "MMM d" : "d 'de' MMMM", System.Globalization.CultureInfo.GetCultureInfo(en ? "en-US" : "es-ES")) : "";
            string Buttons() => d.TryGetProperty("buttons", out var b) && b.ValueKind == JsonValueKind.Array
                ? string.Join(", ", b.EnumerateArray().Select(x => SoundTakedownNotifier.Plain(x.GetString(), 60))) : "";
            return (n.Kind, en) switch
            {
                (TakedownReceived, false) => $"Pidieron retirar «{name}» por derechos de autor. Se ocultó de la biblioteca; puedes apelar hasta el {Deadline()}.",
                (TakedownReceived, true) => $"Someone asked to remove «{name}» for copyright. It was hidden from the library; you can appeal until {Deadline()}.",
                (TakedownRejected, false) => $"Se rechazó un pedido de retiro de «{name}»: el sonido se mantiene.",
                (TakedownRejected, true) => $"A takedown request for «{name}» was rejected: the sound stays.",
                (TakedownFirm, false) => $"El retiro de «{name}» quedó firme: ya no está en la biblioteca ni suena en los tableros.",
                (TakedownFirm, true) => $"The takedown of «{name}» is final: it is no longer in the library or playing on boards.",
                (AppealAccepted, false) => $"Se aceptó tu apelación por «{name}»: volvió a la biblioteca.",
                (AppealAccepted, true) => $"Your appeal for «{name}» was accepted: it is back in the library.",
                (AppealRejected, false) => $"Se rechazó tu apelación por «{name}»: el retiro quedó firme.",
                (AppealRejected, true) => $"Your appeal for «{name}» was rejected: the takedown is final.",
                (ReportRemoved, false) => $"Un admin quitó «{name}» por contenido ofensivo.",
                (ReportRemoved, true) => $"An admin removed «{name}» for offensive content.",
                (ReportAdult, false) => $"Un admin marcó «{name}» como +18.",
                (ReportAdult, true) => $"An admin marked «{name}» as 18+.",
                (BoardSoundRemoved, false) => $"«{name}» se retiró de la biblioteca y ya no suena en tu tablero (botones: {Buttons()}).",
                (BoardSoundRemoved, true) => $"«{name}» was removed from the library and no longer plays on your board (buttons: {Buttons()}).",
                _ => name,
            };
        }
    }
}
