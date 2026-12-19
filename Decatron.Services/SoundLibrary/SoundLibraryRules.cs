using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Decatron.Services.SoundLibrary
{
    /// <summary>
    /// Reglas puras de la biblioteca de sonidos (sin base ni disco): límites técnicos, qué se puede publicar, retiros y
    /// versión de los términos. Plan: .dev/plans/biblioteca-sonidos/PLAN.md.
    /// </summary>
    public static class SoundLibraryRules
    {
        /// <summary>Versión vigente de los términos. Al cambiar el texto se sube la versión y se pide aceptar de nuevo.
        /// Debe coincidir con TERMS_VERSION de ClientApp/src/pages/legal/soundLibraryTerms.ts.</summary>
        public const string TermsVersion = "2026-12-18";

        public static readonly string[] MediaTypes = { "sound", "video", "image", "gif" };
        public static readonly string[] Visibilities = { "private", "public" };

        // Freno técnico para PUBLICAR, igual para todos y fuera de los planes. Lo privado mantiene los límites de subida de hoy.
        public const int PublicMaxSeconds = 30;
        public const long PublicSoundMaxBytes = 5L * 1024 * 1024;
        public const long PublicVideoMaxBytes = 50L * 1024 * 1024;
        public const long PublicImageMaxBytes = 5L * 1024 * 1024;
        public const int PublishesPerDay = 30;

        /// <summary>Retiros confirmados que hacen perder el permiso de publicar, y cuánto cuenta cada uno.</summary>
        public const int StrikesToBlock = 3;
        public static readonly TimeSpan StrikeLifetime = TimeSpan.FromDays(365);
        public static readonly TimeSpan AppealWindow = TimeSpan.FromDays(14);

        public const int NameMax = 60;
        public const int TagsMax = 10;
        public const int TagMax = 30;
        public const int MoodsMax = 3;

        /// <summary>Extensiones que acepta la galería por tipo (las mismas de hoy).</summary>
        public static readonly IReadOnlyDictionary<string, string[]> Extensions = new Dictionary<string, string[]>
        {
            ["sound"] = new[] { ".mp3", ".wav", ".ogg", ".m4a", ".aac" },
            ["video"] = new[] { ".mp4", ".webm", ".mov", ".mkv" },
            ["image"] = new[] { ".png", ".jpg", ".jpeg", ".webp", ".svg" },
            ["gif"] = new[] { ".gif" },
        };

        /// <summary>Normaliza el tipo de la galería ("audio" → "sound"); null si no es uno de los cuatro.</summary>
        public static string? NormalizeType(string? fileType)
        {
            var t = (fileType ?? "").Trim().ToLowerInvariant();
            if (t == "audio") t = "sound";
            return MediaTypes.Contains(t) ? t : null;
        }

        public static bool HasValidExtension(string mediaType, string fileName)
            => Extensions.TryGetValue(mediaType, out var exts) && exts.Contains(Path.GetExtension(fileName ?? "").ToLowerInvariant());

        /// <summary>Solo los sonidos pasan por igualar volumen y recortar silencio.</summary>
        public static bool NeedsAudioProcessing(string mediaType) => mediaType == "sound";

        public static string CleanName(string? name)
        {
            var n = string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return n.Length > NameMax ? n[..NameMax].TrimEnd() : n;
        }

        /// <summary>Etiquetas libres: minúsculas, sin repetidas, sin vacías, con tope de cantidad y largo.</summary>
        public static List<string> CleanTags(IEnumerable<string>? tags)
            => (tags ?? Array.Empty<string>())
                .Select(t => string.Join(' ', (t ?? "").Trim().ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))
                .Where(t => t.Length > 0)
                .Select(t => t.Length > TagMax ? t[..TagMax] : t)
                .Distinct()
                .Take(TagsMax)
                .ToList();

        public static List<string> CleanMoods(IEnumerable<string>? moods, ICollection<string> validMoods)
            => (moods ?? Array.Empty<string>()).Select(m => (m ?? "").Trim().ToLowerInvariant())
                .Where(validMoods.Contains).Distinct().Take(MoodsMax).ToList();

        /// <summary>Motivo por el que NO se puede publicar, o null si se puede.</summary>
        public static string? PublishBlock(PublishCheck c)
        {
            if (!c.TermsAccepted) return "terms_required";
            if (!c.RightsConfirmed) return "rights_required";
            if (c.Status != "active") return "not_active";
            if (c.ActiveStrikes >= StrikesToBlock) return "publish_blocked";
            if (c.PublishedToday >= PublishesPerDay) return "daily_limit";
            if (string.IsNullOrWhiteSpace(c.Category)) return "category_required";
            if (c.MediaType is "sound" or "video")
            {
                if (c.DurationMs is null) return "duration_unknown";
                if (c.DurationMs > PublicMaxSeconds * 1000) return "too_long";
            }
            var max = c.MediaType switch
            {
                "sound" => PublicSoundMaxBytes,
                "video" => PublicVideoMaxBytes,
                _ => PublicImageMaxBytes,
            };
            if (c.SizeBytes is null || c.SizeBytes > max) return "too_big";
            return null;
        }

        /// <summary>Retiros confirmados que todavía cuentan para la regla de 3.</summary>
        public static int ActiveStrikes(IEnumerable<DateTime?> strikeExpiries, DateTime nowUtc)
            => strikeExpiries.Count(e => e.HasValue && e.Value > nowUtc);
    }

    public record PublishCheck(
        bool TermsAccepted,
        bool RightsConfirmed,
        string Status,
        int ActiveStrikes,
        int PublishedToday,
        string? Category,
        string MediaType,
        int? DurationMs,
        long? SizeBytes);
}
