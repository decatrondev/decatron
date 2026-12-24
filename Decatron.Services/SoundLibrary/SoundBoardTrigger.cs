using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Decatron.Core.Helpers;
using Decatron.Core.Models;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Services.SoundLibrary
{
    /// <summary>
    /// Ajustes de disparo de la cuenta (en sound_board_channels.settings). Base decidida con el usuario 2026-12-18: lo pagado
    /// (recompensas, propinas) suena siempre; lo gratis respeta enfriamientos, límite por directo y «quién puede». El streamer
    /// puede cambiar las dos cosas. 2026-12-24: si las recompensas respetan las esperas, el canje frenado espera su turno (RewardsWait,
    /// base) hasta RewardsWaitMaxMin minutos o no suena; RewardsPoints = qué pasa con los puntos (SoundPointsRules). Cada botón puede
    /// tener su propia regla.
    /// </summary>
    public record BoardTriggerSettings(bool RewardsUseLimits, bool TipsUseLimits, bool RewardsWait = true, int RewardsWaitMaxMin = 10, string RewardsPoints = SoundPointsRules.Manual)
    {
        public const int WaitMinMin = 1, WaitMaxMin = 240;
        /// <summary>Claves en settings del botón: onLimit = play | wait | block; points = manual | charge | played. Otra cosa = lo general.</summary>
        public BoardTriggerSettings ForButton(string? buttonSettings)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(buttonSettings)) return this;
                var root = JsonDocument.Parse(buttonSettings).RootElement;
                if (root.ValueKind != JsonValueKind.Object) return this;
                string? Str(string key) => root.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                var s = Str("onLimit") switch
                {
                    "play" => this with { RewardsUseLimits = false },
                    "wait" => this with { RewardsUseLimits = true, RewardsWait = true },
                    "block" => this with { RewardsUseLimits = true, RewardsWait = false },
                    _ => this,
                };
                return Str("points") is string p && SoundPointsRules.All.Contains(p) ? s with { RewardsPoints = p } : s;
            }
            catch (JsonException) { return this; }
        }

        public static readonly BoardTriggerSettings Default = new(false, false);

        public static BoardTriggerSettings Parse(string? json)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(json)) return Default;
                var root = JsonDocument.Parse(json).RootElement;
                if (root.ValueKind != JsonValueKind.Object) return Default;
                bool Flag(string key, bool fallback) => root.TryGetProperty(key, out var v)
                    ? v.ValueKind == JsonValueKind.True || (v.ValueKind != JsonValueKind.False && fallback)
                    : fallback;
                return new(Flag("rewardsUseLimits", Default.RewardsUseLimits), Flag("tipsUseLimits", Default.TipsUseLimits), Flag("rewardsWait", Default.RewardsWait),
                    root.TryGetProperty("rewardsWaitMaxMin", out var m) && m.ValueKind == JsonValueKind.Number && m.TryGetInt32(out var min) ? Math.Clamp(min, WaitMinMin, WaitMaxMin) : Default.RewardsWaitMaxMin,
                    root.TryGetProperty("rewardsPoints", out var p) && p.ValueKind == JsonValueKind.String && SoundPointsRules.All.Contains(p.GetString()) ? p.GetString()! : Default.RewardsPoints);
            }
            catch (JsonException) { return Default; }
        }
    }

    /// <summary>Lo que el overlay necesita para dibujar un sonido: imagen propia, animación de Decatron o nada.</summary>
    public record BoardVisual(bool ShowImage, string? ImageUrl, string? DecatronStyle, string? DecatronColor);

    /// <summary>
    /// F4 — Reglas del disparo desde el tablero (puras salvo CheckLimitsAsync). El camino único sigue siendo
    /// SoundAlertTriggerService: esto solo decide qué botón, qué archivo, qué se ve y si un límite lo frena.
    /// </summary>
    public static class SoundBoardTrigger
    {
        public static readonly string[] VisualStyles = { "mascot", "eq", "waves" };
        public const string DefaultVisualColor = "#3b82f6";

        /// <summary>Motivo por el que un límite frena el pedido, o null. Valores: cooldown | user_cooldown | limit.</summary>
        public static string? LimitBlock(SoundBoardButton b, DateTime nowUtc, DateTime? lastButtonPlayUtc, DateTime? lastViewerPlayUtc, int? playsThisStream)
        {
            if (b.CooldownS > 0 && lastButtonPlayUtc is DateTime lb && (nowUtc - lb).TotalSeconds < b.CooldownS) return "cooldown";
            if (b.UserCooldownS > 0 && lastViewerPlayUtc is DateTime lv && (nowUtc - lv).TotalSeconds < b.UserCooldownS) return "user_cooldown";
            if (b.PerStreamLimit is int max && playsThisStream is int n && n >= max) return "limit";
            return null;
        }

        /// <summary>
        /// Consulta los usos que cuentan para los límites del botón. streamStartUtc null = no hay directo en curso: el límite por
        /// directo no aplica (no hay directo que contar).
        /// </summary>
        public static async Task<string?> CheckLimitsAsync(DecatronDbContext db, SoundBoardButton b, string? viewerId, DateTime? streamStartUtc, DateTime nowUtc)
        {
            if (b.CooldownS <= 0 && b.UserCooldownS <= 0 && b.PerStreamLimit == null) return null;
            var played = db.SoundBoardPlays.AsNoTracking().Where(p => p.ButtonId == b.Id && p.Status == "played");

            DateTime? lastButton = null, lastViewer = null;
            int? count = null;
            if (b.CooldownS > 0)
                lastButton = await played.OrderByDescending(p => p.CreatedAt).Select(p => (DateTime?)p.CreatedAt).FirstOrDefaultAsync();
            if (b.UserCooldownS > 0 && !string.IsNullOrEmpty(viewerId))
                lastViewer = await played.Where(p => p.ViewerId == viewerId).OrderByDescending(p => p.CreatedAt).Select(p => (DateTime?)p.CreatedAt).FirstOrDefaultAsync();
            if (b.PerStreamLimit != null && streamStartUtc is DateTime start)
                count = await played.CountAsync(p => p.CreatedAt >= start);
            return LimitBlock(b, nowUtc, Utc(lastButton), Utc(lastViewer), count);
        }

        /// <summary>Desde cuándo las esperas del botón dejarían sonar a esta persona (el límite por directo no se cuenta: no se espera).</summary>
        public static async Task<DateTime> NextAllowedAsync(DecatronDbContext db, SoundBoardButton b, string? viewerId, DateTime nowUtc)
        {
            var played = db.SoundBoardPlays.AsNoTracking().Where(p => p.ButtonId == b.Id && p.Status == "played");
            var next = nowUtc;
            void Push(DateTime? last, int seconds) { if (Utc(last) is DateTime l && l.AddSeconds(seconds) > next) next = l.AddSeconds(seconds); }
            if (b.CooldownS > 0) Push(await played.MaxAsync(p => (DateTime?)p.CreatedAt), b.CooldownS);
            if (b.UserCooldownS > 0 && !string.IsNullOrEmpty(viewerId)) Push(await played.Where(p => p.ViewerId == viewerId).MaxAsync(p => (DateTime?)p.CreatedAt), b.UserCooldownS);
            return next;
        }

        private static DateTime? Utc(DateTime? d) => d is DateTime v ? DateTime.SpecifyKind(v, DateTimeKind.Utc) : null;

        /// <summary>Uno de los archivos del botón al azar (captura A). Solo los que se pueden reproducir.</summary>
        public static T? Pick<T>(IReadOnlyList<T> playable, Random random) where T : class
            => playable.Count == 0 ? null : playable[random.Next(playable.Count)];

        /// <summary>
        /// Volumen final: el del botón (o el global, o 70 como hoy) por el del archivo dentro del botón. Los migrados tienen el
        /// archivo en 100, así que suenan igual que hoy.
        /// </summary>
        public static int Volume(short? buttonVolume, int? globalVolume, short mediaVolume)
        {
            var baseVolume = buttonVolume ?? globalVolume ?? 70;
            return (int)Math.Round(Math.Clamp(baseVolume, 0, 100) * Math.Clamp((int)mediaVolume, 0, 100) / 100.0);
        }

        /// <summary>
        /// Qué se ve con un sonido según el botón («visual»: decatron | own | none). Videos, imágenes y GIF se ven tal cual
        /// (sin imagen extra). Sin «visual» guardado → animación de Decatron (el valor por defecto del panel).
        /// </summary>
        public static BoardVisual Visual(string? settingsJson, string mediaType)
        {
            if (mediaType != "sound") return new(false, null, null, null);
            JsonElement root = default;
            try { if (!string.IsNullOrWhiteSpace(settingsJson)) root = JsonDocument.Parse(settingsJson).RootElement; }
            catch (JsonException) { }
            string? Str(string key) => root.ValueKind == JsonValueKind.Object && root.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

            var visual = Str("visual") ?? "decatron";
            if (visual == "none") return new(false, null, null, null);
            if (visual == "own")
            {
                var url = Str("ownImage") == "url" ? Str("imageUrl") : Str("imagePath") is string p && p.Length > 0 ? MediaPathHelpers.ToPublicPath(p) : null;
                if (!string.IsNullOrWhiteSpace(url)) return new(true, url, null, null);
                // Imagen propia sin imagen: nunca el 🎵 genérico, la animación de Decatron.
            }
            var style = Str("visualStyle");
            var color = Str("visualColor");
            return new(true, null,
                style != null && VisualStyles.Contains(style) ? style : "mascot",
                color != null && System.Text.RegularExpressions.Regex.IsMatch(color, "^#[0-9a-fA-F]{6}$") ? color : DefaultVisualColor);
        }

        /// <summary>Texto para el historial de hoy (sound_alert_history.error_message) de cada motivo del tablero.</summary>
        public static string HistoryReason(string reason) => reason switch
        {
            "no_button" => "Sin botón en este perfil",
            "disabled" => "Alerta deshabilitada",
            "system_off" => "Sistema deshabilitado",
            "cooldown" => "Botón en enfriamiento",
            "user_cooldown" => "Enfriamiento por persona",
            "limit" => "Límite por directo alcanzado",
            "no_file" => "No hay archivo configurado",
            "no_overlay" => "Sin overlay abierto en OBS",
            "wait_expired" => "Esperó demasiado su turno",
            _ => reason,
        };
    }
}
