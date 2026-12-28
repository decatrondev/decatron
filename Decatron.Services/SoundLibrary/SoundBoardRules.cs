using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Decatron.Services.SoundLibrary
{
    /// <summary>Lo que el panel manda al crear o editar un botón del tablero.</summary>
    public record ButtonInput(
        string? Name,
        bool Enabled,
        string? AllowedRole,
        string? Command,
        bool CommandEnabled,
        decimal? TipMin,
        int CooldownS,
        int UserCooldownS,
        int? PerStreamLimit,
        int? Volume,
        JsonElement? Settings,
        List<ButtonMediaInput>? Media,
        List<ButtonRewardInput>? Rewards,
        bool? ExtensionFree = null, // null = no se cambia (un panel viejo abierto no lo apaga)
        int? BitsAmount = null,    // F7.6: null = no se cambia; 0 = sin Bits
        string? Thumbnail = null, // null = no se cambia; "" = sin miniatura; si no, una imagen subida por esta cuenta
        ButtonEffectInput? Effect = null); // F10: null = no se cambia; SoundId 0 = sin efecto

    public record ButtonMediaInput(long SoundId, int Volume);
    public record ButtonRewardInput(string Platform, string RewardId, string? RewardTitle);

    /// <summary>
    /// Reglas puras del tablero (F3.2): limpieza y validación de botones y perfiles, topes por plan.
    /// Los topes por plan (botones encendidos POR PERFIL y perfiles) están en TierResolver; los de aquí son técnicos.
    /// </summary>
    public static class SoundBoardRules
    {
        public static readonly string[] Roles = { "everyone", "followers", "subs", "vip", "mods" };
        public static readonly string[] Platforms = { "twitch", "kick" };

        public const int ProfileNameMax = 40;
        public const int CommandMax = 40;
        // Topes técnicos (no son del plan): evitan valores absurdos o filas enormes.
        public const int CooldownMaxS = 86_400;        // un día
        public const int PerStreamLimitMax = 10_000;
        public const int MediaPerButtonMax = 20;
        public const int RewardsPerButtonMax = 20;
        public const int SettingsMaxBytes = 8_192;
        public const decimal TipMinMax = 100_000m;
        public const int ButtonsPerProfileHardMax = 1_000; // también con «sin tope», para que una cuenta no llene la base

        /// <summary>Volumen por defecto de un archivo agregado a un botón nuevo (como el borrador).</summary>
        public const int DefaultMediaVolume = 80;

        public static string CleanProfileName(string? name)
        {
            var n = string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return n.Length > ProfileNameMax ? n[..ProfileNameMax].TrimEnd() : n;
        }

        /// <summary>Palabra de !sonido: minúsculas, letras, números y guion bajo, sin «!». null si queda vacía.</summary>
        public static string? CleanCommand(string? command)
        {
            var c = new string((command ?? "").Trim().TrimStart('!').ToLowerInvariant()
                .Where(ch => char.IsLetterOrDigit(ch) || ch == '_').ToArray());
            if (c.Length == 0) return null;
            return c.Length > CommandMax ? c[..CommandMax] : c;
        }

        /// <summary>Si se puede tener un botón encendido más en el perfil (limit = -1 sin tope del plan).</summary>
        public static bool CanEnableAnother(int enabledInProfile, long limit)
            => enabledInProfile < ButtonsPerProfileHardMax && (limit < 0 || enabledInProfile < limit);

        public static bool CanAddProfile(int profiles, long limit) => limit < 0 || profiles < limit;

        /// <summary>Motivo por el que el botón no es válido, o null. No mira la base (eso lo hace el store).</summary>
        public static string? ButtonBlock(ButtonInput b)
        {
            if (SoundLibraryRules.CleanName(b.Name).Length == 0) return "name_required";
            if (b.AllowedRole != null && !Roles.Contains(b.AllowedRole)) return "bad_role";
            if (b.CooldownS < 0 || b.CooldownS > CooldownMaxS || b.UserCooldownS < 0 || b.UserCooldownS > CooldownMaxS) return "bad_cooldown";
            if (b.PerStreamLimit is int l && (l < 1 || l > PerStreamLimitMax)) return "bad_limit";
            if (b.Volume is int v && (v < 0 || v > 100)) return "bad_volume";
            if (b.TipMin is decimal t && (t < 0 || t > TipMinMax)) return "bad_tip";
            if (b.BitsAmount is int bits && bits != 0 && !SoundBitsRules.Prices.Contains(bits)) return "bad_bits";
            if (b.Media != null)
            {
                if (b.Media.Count > MediaPerButtonMax) return "too_many_media";
                if (b.Media.Any(m => m.Volume < 0 || m.Volume > 100)) return "bad_volume";
                if (b.Media.Select(m => m.SoundId).Distinct().Count() != b.Media.Count) return "duplicate_media";
            }
            if (b.Rewards != null)
            {
                if (b.Rewards.Count > RewardsPerButtonMax) return "too_many_rewards";
                if (b.Rewards.Any(r => !Platforms.Contains(r.Platform) || string.IsNullOrWhiteSpace(r.RewardId) || r.RewardId.Length > 64)) return "bad_reward";
                if (b.Rewards.Select(r => (r.Platform, r.RewardId)).Distinct().Count() != b.Rewards.Count) return "duplicate_reward";
            }
            if (b.Effect is ButtonEffectInput effect && SoundButtonEffects.Block(effect) is string effectBlock) return effectBlock;
            if (b.Settings is JsonElement s)
            {
                if (s.ValueKind != JsonValueKind.Object) return "bad_settings";
                if (System.Text.Encoding.UTF8.GetByteCount(s.GetRawText()) > SettingsMaxBytes) return "bad_settings";
            }
            return null;
        }

        /// <summary>Duración en la biblioteca (captura O): breve &lt; 2 s, media 2-7 s, larga &gt; 7 s.</summary>
        public static string? DurationBucket(int? ms) => ms switch
        {
            null => null,
            < 2_000 => "short",
            <= 7_000 => "medium",
            _ => "long",
        };
    }
}
