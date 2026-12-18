using System.Collections.Generic;

namespace Decatron.Services.PlayerQueue
{
    /// <summary>
    /// Límites por plan de la Cola de jugadores (.dev/plans/cola-jugadores/PLAN.md §13). Todas las funciones son gratis;
    /// el plan del dueño del canal solo amplía cantidades. Bajar de plan no borra nada. Mismo patrón que SongRequestTierLimits.
    /// Cada número de aquí va también en la tabla de /supporters y en la documentación.
    /// </summary>
    public sealed class PlayerQueueTierLimits
    {
        public string Tier { get; init; } = "free";
        /// <summary>Personas esperando en la fila.</summary>
        public int MaxQueueSize { get; init; }
        /// <summary>Modos propios (las plantillas no cuentan).</summary>
        public int MaxCustomModes { get; init; }
        /// <summary>Diseños de overlay guardados (F6).</summary>
        public int MaxDesigns { get; init; }
        /// <summary>Días de historial de quién jugó. int.MaxValue = sin tope.</summary>
        public int HistoryDays { get; init; }
        /// <summary>false = la tarjeta de Decatron sale sí o sí en el overlay.</summary>
        public bool CanHidePromo { get; init; }

        public bool UnlimitedHistory => HistoryDays == int.MaxValue;

        private static readonly Dictionary<string, PlayerQueueTierLimits> ByTier = new()
        {
            ["free"] = new() { Tier = "free", MaxQueueSize = 30, MaxCustomModes = 5, MaxDesigns = 3, HistoryDays = 30, CanHidePromo = false },
            ["supporter"] = new() { Tier = "supporter", MaxQueueSize = 60, MaxCustomModes = 15, MaxDesigns = 10, HistoryDays = 90, CanHidePromo = true },
            ["premium"] = new() { Tier = "premium", MaxQueueSize = 100, MaxCustomModes = 30, MaxDesigns = 25, HistoryDays = 365, CanHidePromo = true },
            ["patrocinador"] = new() { Tier = "patrocinador", MaxQueueSize = 150, MaxCustomModes = 50, MaxDesigns = 50, HistoryDays = 730, CanHidePromo = true },
            ["fundador"] = new() { Tier = "fundador", MaxQueueSize = 200, MaxCustomModes = 100, MaxDesigns = 100, HistoryDays = int.MaxValue, CanHidePromo = true },
        };

        public static PlayerQueueTierLimits ForTier(string? tier)
        {
            if (tier is "fundador" or "admin") return ByTier["fundador"];
            return ByTier.GetValueOrDefault(tier ?? "free", ByTier["free"]);
        }
    }
}
