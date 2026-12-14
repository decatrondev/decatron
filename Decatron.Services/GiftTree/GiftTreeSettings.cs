using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Decatron.Core.Models;

namespace Decatron.Services.GiftTree
{
    /// <summary>Ajustes del panel del Árbol de regalos (A3), guardados en gift_tree_events.settings (jsonb).</summary>
    public sealed class GiftTreeSettings
    {
        /// <summary>manual: el streamer abre cada regalo · auto: se abren solos al desbloquearse el día.</summary>
        public string OpenMode { get; set; } = "manual";
        public bool AllowAnonymous { get; set; } = true;
        public bool AllowDrawings { get; set; } = true;
        public bool AllowEmailNotify { get; set; } = true;
        /// <summary>Revisa nombre y mensaje con las palabras prohibidas de la moderación del canal.</summary>
        public bool UseWordFilter { get; set; } = true;
        /// <summary>Quién modera además del streamer: moderator, lead_moderator.</summary>
        public List<string> ModeratorRoles { get; set; } = new() { "moderator", "lead_moderator" };
        /// <summary>Recordatorios al chat (solo con el directo en vivo).</summary>
        public bool RemindersEnabled { get; set; }
        /// <summary>Horas antes del desbloqueo del día en que se avisa.</summary>
        public List<int> ReminderHours { get; set; } = new() { 3, 1 };
        /// <summary>Texto del recordatorio; vacío = el texto por defecto del idioma del canal.</summary>
        public string ReminderMessage { get; set; } = "";
        public bool AnnounceOpenings { get; set; } = true;
        public bool AnnounceGoals { get; set; } = true;
        /// <summary>Mensajes del bot en el chat (A7): plataformas, espera, margen, inicio del directo, regalo, estrella, textos.</summary>
        public GiftTreeChatSettings Chat { get; set; } = new();
        public bool ShowQrOnOverlay { get; set; } = true;
        /// <summary>Marca de Decatron en el overlay: opcional, apagada por defecto.</summary>
        public bool ShowBrandOnOverlay { get; set; }
        /// <summary>Voz al abrir (mismo formato que la voz de las alertas: TtsConfig del front).</summary>
        public JsonElement? Voice { get; set; }
        /// <summary>Overlay de OBS (A6): bloques, tema, textos, animaciones, sonidos y tope de voces seguidas.</summary>
        public GiftTreeOverlaySettings Overlay { get; set; } = new();

        [JsonIgnore] public static readonly string[] OpenModes = { "manual", "auto" };
        [JsonIgnore] public static readonly string[] ModRoles = { "moderator", "lead_moderator" };
    }

    /// <summary>Lo que se puede cambiar del evento desde el panel.</summary>
    public sealed class GiftTreeEventInput
    {
        public string? Status { get; set; }
        public string? TimeZone { get; set; }
        public int? UnlockMinute { get; set; }
        public decimal? MinAmountUsd { get; set; }
        public decimal? SizeMediumUsd { get; set; }
        public decimal? SizeLargeUsd { get; set; }
        public decimal? SizeGiantUsd { get; set; }
        public bool? StarEnabled { get; set; }
        public string? TreeVariant { get; set; }
        public string? Scene { get; set; }
        public GiftTreeSettings? Settings { get; set; }
        public List<GiftTreeGoalInput>? Goals { get; set; }
    }

    public sealed class GiftTreeGoalInput
    {
        public int Threshold { get; set; }
        public string DecorationKey { get; set; } = "";
        public string? Label { get; set; }
    }

    /// <summary>Catálogo base (A2 agrega el arte de cada uno). Las claves son estables: se guardan en la base.</summary>
    public static class GiftTreeCatalog
    {
        public static readonly string[] Trees =
        {
            "classic", "snowy", "white", "pink", "golden", "ice", "natural", "geometric", "pixel", "kawaii",
            "neon", "red", "wood", "lights", "candy", "crystal", "elegant", "forest", "summer", "galaxy",
        };
        public static readonly string[] Scenes = { "cabin", "modern", "outdoor", "summer", "space", "gamer", "minimal" };
        /// <summary>Decoraciones del salón que se desbloquean con las metas.</summary>
        public static readonly string[] Decorations =
        {
            "garland", "stockings", "candles", "wreath", "snowman", "reindeer", "elf", "train", "gingerbread", "fireplace", "lights", "snow",
        };
        /// <summary>Adornos que se cuelgan en el árbol (zona tree). Arte en SVG (A2).</summary>
        public static readonly string[] Ornaments =
        {
            "ball-red", "ball-gold", "ball-blue", "ball-striped", "ball-silver", "bell",
            "mini-star", "candy-cane", "gingerbread", "snowflake", "heart", "pinecone",
        };
        /// <summary>Envolturas de las cajas (bajo el árbol, salón y saco).</summary>
        public static readonly string[] Wraps =
        {
            "wrap-red", "wrap-green", "wrap-blue", "wrap-gold", "wrap-candy", "wrap-purple", "wrap-silver", "wrap-kraft",
        };

        /// <summary>Un adorno solo vale en el árbol y una envoltura en las demás zonas.</summary>
        public static bool ValidOrnament(string zone, string? key) =>
            key != null && (zone == "tree" ? Ornaments.Contains(key) : Wraps.Contains(key));
    }

    /// <summary>Validación pura de lo que manda el panel.</summary>
    public static class GiftTreeSettingsRules
    {
        public const decimal MaxUsd = 10_000m;
        public const int MaxGoals = 20;
        public const int MaxGoalThreshold = 100_000;
        public const int MaxReminderMessage = 300;
        public const int MaxGoalLabel = 60;

        public static GiftTreeSettings Parse(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return new GiftTreeSettings();
            try { return JsonSerializer.Deserialize<GiftTreeSettings>(json, Json) ?? new GiftTreeSettings(); }
            catch (JsonException) { return new GiftTreeSettings(); }
        }

        public static string Serialize(GiftTreeSettings s) => JsonSerializer.Serialize(s, Json);

        public static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };

        /// <summary>Devuelve la clave del error o null si todo está bien.</summary>
        public static string? Validate(GiftTreeEventInput i, GiftTreeEvent current)
        {
            if (i.Status != null && i.Status is not ("draft" or "active" or "closed")) return "invalid_status";
            if (i.TimeZone != null && !GiftTreeRules.IsValidTimeZone(i.TimeZone)) return "invalid_time_zone";
            if (i.UnlockMinute is int m && (m < 0 || m >= 24 * 60)) return "invalid_unlock_time";
            var min = i.MinAmountUsd ?? current.MinAmountUsd;
            var med = i.SizeMediumUsd ?? current.SizeMediumUsd;
            var large = i.SizeLargeUsd ?? current.SizeLargeUsd;
            var giant = i.SizeGiantUsd ?? current.SizeGiantUsd;
            if (min < GiftTreeRules.PlatformMinUsd) return "min_below_platform";
            if (giant > MaxUsd || min > MaxUsd) return "amount_too_large";
            if (!GiftTreeRules.ValidSizeThresholds(min, med, large, giant)) return "invalid_sizes";
            if (i.TreeVariant != null && !GiftTreeCatalog.Trees.Contains(i.TreeVariant)) return "invalid_tree";
            if (i.Scene != null && !GiftTreeCatalog.Scenes.Contains(i.Scene)) return "invalid_scene";

            if (i.Settings is { } s)
            {
                if (!GiftTreeSettings.OpenModes.Contains(s.OpenMode)) return "invalid_open_mode";
                if (s.ModeratorRoles.Any(r => !GiftTreeSettings.ModRoles.Contains(r))) return "invalid_roles";
                if (s.ReminderHours.Count > 6 || s.ReminderHours.Any(h => h < 1 || h > 48)) return "invalid_reminder_hours";
                if ((s.ReminderMessage ?? "").Length > MaxReminderMessage) return "reminder_too_long";
                if (s.Voice is { } v && v.ValueKind != JsonValueKind.Object && v.ValueKind != JsonValueKind.Null) return "invalid_voice";
                if (s.Voice is { ValueKind: JsonValueKind.Object } vo && vo.GetRawText().Length > 4000) return "invalid_voice";
                if (GiftTreeOverlayRules.Validate(s.Overlay ?? new GiftTreeOverlaySettings()) is string ovError) return ovError;
                if (GiftTreeChatRules.Validate(s.Chat ?? new GiftTreeChatSettings()) is string chatError) return chatError;
            }

            if (i.Goals is { } goals)
            {
                if (goals.Count > MaxGoals) return "too_many_goals";
                if (goals.Any(g => g.Threshold < 1 || g.Threshold > MaxGoalThreshold)) return "invalid_goal";
                if (goals.Select(g => g.Threshold).Distinct().Count() != goals.Count) return "duplicate_goal";
                if (goals.Any(g => !GiftTreeCatalog.Decorations.Contains(g.DecorationKey))) return "invalid_goal";
                if (goals.Any(g => (g.Label ?? "").Length > MaxGoalLabel)) return "goal_label_too_long";
            }
            return null;
        }

        /// <summary>Normaliza lo que se guarda: roles sin repetir, horas ordenadas de mayor a menor, textos recortados.</summary>
        public static GiftTreeSettings Normalize(GiftTreeSettings s)
        {
            s.ModeratorRoles = s.ModeratorRoles.Distinct().ToList();
            s.ReminderHours = s.ReminderHours.Distinct().OrderByDescending(h => h).ToList();
            s.ReminderMessage = (s.ReminderMessage ?? "").Trim();
            s.Overlay = GiftTreeOverlayRules.Normalize(s.Overlay ?? new GiftTreeOverlaySettings());
            s.Chat = GiftTreeChatRules.Normalize(s.Chat ?? new GiftTreeChatSettings());
            return s;
        }

        /// <summary>Para activar el árbol hace falta al menos un medio de pago conectado (PayPal o Mercado Pago).</summary>
        public static bool CanActivate(bool paypalConnected, bool mercadoPagoConnected) => paypalConnected || mercadoPagoConnected;

        /// <summary>Metas por defecto de un evento nuevo (el streamer las cambia).</summary>
        public static List<GiftTreeGoalInput> DefaultGoals() => new()
        {
            new() { Threshold = 5, DecorationKey = "garland" },
            new() { Threshold = 15, DecorationKey = "stockings" },
            new() { Threshold = 30, DecorationKey = "snowman" },
            new() { Threshold = 50, DecorationKey = "reindeer" },
            new() { Threshold = 100, DecorationKey = "train" },
        };
    }
}
