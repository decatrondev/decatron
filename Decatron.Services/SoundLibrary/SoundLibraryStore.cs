using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Decatron.Core.Models;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Services.SoundLibrary
{
    /// <summary>Lo que el streamer escribe al registrar o editar un sonido.</summary>
    public record SoundInput(string? Name, string? Category, List<string>? Moods, List<string>? Tags, bool Adult);

    /// <summary>Resultado de una operación: el sonido o el código de error (para el panel).</summary>
    public record SoundResult(SoundLibrarySound? Sound, string? Error)
    {
        public static SoundResult Fail(string error) => new(null, error);
        public static SoundResult Ok(SoundLibrarySound s) => new(s, null);
    }

    /// <summary>
    /// Biblioteca de sonidos sobre la base (F2): términos, registrar lo subido a la galería, editar, publicar y despublicar.
    /// Sin HTTP ni disco: el controlador sube el archivo con la galería de siempre y el procesador lo mide y lo procesa.
    /// </summary>
    public static class SoundLibraryStore
    {
        /// <summary>Lista de respaldo si el tenant no tiene sus propias categorías (igual a la semilla de Decatron).</summary>
        public static readonly string[] DefaultCategories =
        {
            "memes", "reactions", "laughs", "applause", "fails", "scares", "effects", "explosions", "voices", "music",
            "instruments", "animals", "games", "anime", "movies", "sports", "cartoons", "notifications", "ambient", "season",
        };
        public static readonly string[] DefaultMoods = { "happy", "party", "surprised", "angry", "sad", "scared", "funny", "calm" };

        // ── Interruptor y términos ──

        /// <summary>Lo nuevo solo funciona en las cuentas con el interruptor prendido (apagado por defecto).</summary>
        public static Task<bool> IsEnabledAsync(DecatronDbContext db, long ownerId)
            => db.SoundBoardChannels.AsNoTracking().AnyAsync(c => c.ChannelOwnerId == ownerId && c.Enabled);

        public static Task<bool> TermsAcceptedAsync(DecatronDbContext db, long ownerId)
            => db.SoundLibraryTermsAcceptances.AsNoTracking()
                .AnyAsync(a => a.ChannelOwnerId == ownerId && a.Version == SoundLibraryRules.TermsVersion);

        /// <summary>Guarda la aceptación de la versión vigente (si ya estaba, no hace nada).</summary>
        public static async Task AcceptTermsAsync(DecatronDbContext db, long userId, long ownerId, string language, DateTime nowUtc)
        {
            if (await TermsAcceptedAsync(db, ownerId)) return;
            db.SoundLibraryTermsAcceptances.Add(new SoundLibraryTermsAcceptance
            {
                UserId = userId,
                ChannelOwnerId = ownerId,
                Version = SoundLibraryRules.TermsVersion,
                Language = language == "en" ? "en" : "es",
                AcceptedAt = nowUtc,
            });
            await db.SaveChangesAsync();
        }

        // ── Catálogo ──

        public static async Task<(HashSet<string> Categories, HashSet<string> Moods)> CatalogAsync(DecatronDbContext db)
        {
            var tags = await db.SoundLibraryTags.AsNoTracking().Where(t => t.Active).Select(t => new { t.Kind, t.Slug }).ToListAsync();
            var cats = tags.Where(t => t.Kind == "category").Select(t => t.Slug).ToHashSet();
            var moods = tags.Where(t => t.Kind == "mood").Select(t => t.Slug).ToHashSet();
            return (cats.Count > 0 ? cats : DefaultCategories.ToHashSet(), moods.Count > 0 ? moods : DefaultMoods.ToHashSet());
        }

        // ── Registrar, editar, publicar ──

        /// <summary>
        /// Registra en la biblioteca (privado) un archivo de la galería de la cuenta. memberIds = filas de la cuenta
        /// (Twitch y Kick): el archivo tiene que ser de una de ellas. Un archivo de la galería se registra una sola vez.
        /// sourceUrl: de dónde salió (el clip, si se importó de uno).
        /// </summary>
        public static async Task<SoundResult> RegisterAsync(DecatronDbContext db, long ownerId, ICollection<long> memberIds, int mediaFileId,
            SoundInput input, int? durationMs, bool processed, DateTime nowUtc, string? sourceUrl = null)
        {
            if (!await TermsAcceptedAsync(db, ownerId)) return SoundResult.Fail("terms_required");
            var media = await db.TimerMediaFiles.FirstOrDefaultAsync(m => m.Id == mediaFileId);
            if (media == null || !memberIds.Contains(media.UserId)) return SoundResult.Fail("not_found");
            var type = SoundLibraryRules.NormalizeType(media.FileType);
            if (type == null) return SoundResult.Fail("bad_type");
            if (await db.SoundLibrarySounds.AnyAsync(s => s.MediaFileId == mediaFileId)) return SoundResult.Fail("already_registered");

            var name = SoundLibraryRules.CleanName(input.Name);
            if (name.Length == 0) name = SoundLibraryRules.CleanName(System.IO.Path.GetFileNameWithoutExtension(media.OriginalFileName ?? media.FileName));
            if (name.Length == 0) return SoundResult.Fail("name_required");
            var (cats, moods) = await CatalogAsync(db);
            var category = input.Category?.Trim().ToLowerInvariant();
            if (!string.IsNullOrEmpty(category) && !cats.Contains(category)) return SoundResult.Fail("bad_category");

            var sound = new SoundLibrarySound
            {
                Origin = "user",
                OwnerUserId = ownerId,
                MediaFileId = mediaFileId,
                MediaType = type,
                Name = name,
                Category = string.IsNullOrEmpty(category) ? null : category,
                Moods = JsonSerializer.Serialize(SoundLibraryRules.CleanMoods(input.Moods, moods)),
                Tags = JsonSerializer.Serialize(SoundLibraryRules.CleanTags(input.Tags)),
                Adult = input.Adult,
                Visibility = "private",
                Status = "active",
                DurationMs = durationMs,
                SizeBytes = media.FileSize,
                Processed = processed,
                SourceUrl = sourceUrl,
                CreatedAt = nowUtc,
                UpdatedAt = nowUtc,
            };
            db.SoundLibrarySounds.Add(sound);
            await db.SaveChangesAsync();
            return SoundResult.Ok(sound);
        }

        public static async Task<SoundResult> UpdateAsync(DecatronDbContext db, long ownerId, long soundId, SoundInput input, DateTime nowUtc)
        {
            var sound = await OwnAsync(db, ownerId, soundId);
            if (sound == null) return SoundResult.Fail("not_found");
            var name = SoundLibraryRules.CleanName(input.Name);
            if (name.Length == 0) return SoundResult.Fail("name_required");
            var (cats, moods) = await CatalogAsync(db);
            var category = input.Category?.Trim().ToLowerInvariant();
            if (!string.IsNullOrEmpty(category) && !cats.Contains(category)) return SoundResult.Fail("bad_category");
            if (string.IsNullOrEmpty(category) && sound.Visibility == "public") return SoundResult.Fail("category_required");

            sound.Name = name;
            sound.Category = string.IsNullOrEmpty(category) ? null : category;
            sound.Moods = JsonSerializer.Serialize(SoundLibraryRules.CleanMoods(input.Moods, moods));
            sound.Tags = JsonSerializer.Serialize(SoundLibraryRules.CleanTags(input.Tags));
            sound.Adult = input.Adult;
            sound.UpdatedAt = nowUtc;
            await db.SaveChangesAsync();
            return SoundResult.Ok(sound);
        }

        /// <summary>Retiros confirmados de esta cuenta que todavía cuentan (12 meses). Varios del mismo sonido cuentan como uno (F5.2).</summary>
        public static async Task<int> ActiveStrikesAsync(DecatronDbContext db, long ownerId, DateTime nowUtc)
        {
            var rows = await db.SoundLibraryReports.AsNoTracking()
                .Where(r => r.Kind == "takedown" && r.StrikeExpiresAt != null
                    && db.SoundLibrarySounds.Any(s => s.Id == r.SoundId && s.OwnerUserId == ownerId))
                .Select(r => new { r.SoundId, r.StrikeExpiresAt }).ToListAsync();
            var expiries = rows.GroupBy(r => r.SoundId).Select(g => g.Max(r => r.StrikeExpiresAt));
            return SoundLibraryRules.ActiveStrikes(expiries, nowUtc);
        }

        public static async Task<SoundResult> PublishAsync(DecatronDbContext db, long ownerId, long soundId, bool rightsConfirmed, DateTime nowUtc)
        {
            var sound = await OwnAsync(db, ownerId, soundId);
            if (sound == null) return SoundResult.Fail("not_found");
            if (sound.Visibility == "public") return SoundResult.Ok(sound);
            var since = nowUtc.AddDays(-1);
            var check = new PublishCheck(
                TermsAccepted: await TermsAcceptedAsync(db, ownerId),
                RightsConfirmed: rightsConfirmed,
                Status: sound.Status,
                ActiveStrikes: await ActiveStrikesAsync(db, ownerId, nowUtc),
                PublishedToday: await db.SoundLibrarySounds.CountAsync(s => s.OwnerUserId == ownerId && s.PublishedAt != null && s.PublishedAt > since),
                Category: sound.Category,
                MediaType: sound.MediaType,
                DurationMs: sound.DurationMs,
                SizeBytes: sound.SizeBytes);
            var block = SoundLibraryRules.PublishBlock(check);
            if (block != null) return SoundResult.Fail(block);

            sound.Visibility = "public";
            sound.RightsConfirmed = true;
            sound.PublishedAt = nowUtc;
            sound.UpdatedAt = nowUtc;
            await db.SaveChangesAsync();
            return SoundResult.Ok(sound);
        }

        /// <summary>Vuelve a privado: deja de aparecer en la biblioteca, pero sigue en los tableros que ya lo tenían (decisión 4).</summary>
        public static async Task<SoundResult> UnpublishAsync(DecatronDbContext db, long ownerId, long soundId, DateTime nowUtc)
        {
            var sound = await OwnAsync(db, ownerId, soundId);
            if (sound == null) return SoundResult.Fail("not_found");
            sound.Visibility = "private";
            sound.UpdatedAt = nowUtc;
            await db.SaveChangesAsync();
            return SoundResult.Ok(sound);
        }

        /// <summary>Lo subido por la cuenta (Mis subidas), lo más nuevo primero.</summary>
        public static Task<List<SoundLibrarySound>> MineAsync(DecatronDbContext db, long ownerId)
            => db.SoundLibrarySounds.AsNoTracking().Include(s => s.MediaFile)
                .Where(s => s.OwnerUserId == ownerId && s.Origin == "user" && s.Status != "removed")
                .OrderByDescending(s => s.CreatedAt).ToListAsync();

        private static Task<SoundLibrarySound?> OwnAsync(DecatronDbContext db, long ownerId, long soundId)
            => db.SoundLibrarySounds.FirstOrDefaultAsync(s => s.Id == soundId && s.OwnerUserId == ownerId && s.Origin == "user");
    }
}
