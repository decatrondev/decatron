using System.Collections.Generic;

namespace Decatron.Services.Series
{
    /// <summary>
    /// Límites por plan de las Series. Todas las funciones son gratis; el plan del dueño del canal solo amplía cantidades y los
    /// jugadores por serie son iguales para todos. Bajar de plan no borra nada. Cada número va también en /supporters y en la documentación.
    /// </summary>
    public sealed class SeriesTierLimits
    {
        public const int MaxPlayers = 100;

        public string Tier { get; init; } = "free";
        /// <summary>Series abiertas o cerradas (no borradores ni terminadas) a la vez.</summary>
        public int MaxActive { get; init; }
        /// <summary>Series guardadas en total, con borradores y terminadas.</summary>
        public int MaxSaved { get; init; }
        /// <summary>Patrocinadores por serie.</summary>
        public int MaxSponsors { get; init; }

        private static readonly Dictionary<string, SeriesTierLimits> ByTier = new()
        {
            ["free"] = new() { Tier = "free", MaxActive = 1, MaxSaved = 3, MaxSponsors = 5 },
            ["supporter"] = new() { Tier = "supporter", MaxActive = 2, MaxSaved = 10, MaxSponsors = 10 },
            ["premium"] = new() { Tier = "premium", MaxActive = 3, MaxSaved = 25, MaxSponsors = 20 },
            ["patrocinador"] = new() { Tier = "patrocinador", MaxActive = 5, MaxSaved = 50, MaxSponsors = 30 },
            ["fundador"] = new() { Tier = "fundador", MaxActive = 10, MaxSaved = 100, MaxSponsors = 40 },
        };

        public static SeriesTierLimits ForTier(string? tier)
        {
            if (tier is "fundador" or "admin") return ByTier["fundador"];
            return ByTier.GetValueOrDefault(tier ?? "free", ByTier["free"]);
        }
    }
}
