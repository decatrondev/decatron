using System.Collections.Generic;
using System.Linq;

namespace Decatron.Services.SoundLibrary
{
    /// <summary>
    /// F7.6 — Reglas de Bits en la extensión de Twitch. Los precios son productos fijos del catálogo de la consola (SKU sound_N): si se
    /// agrega uno aquí hay que crearlo allá. Twitch prohíbe cobrar Bits por música (6.2.2) y por algo al azar (6.2.4).
    /// </summary>
    public static class SoundBitsRules
    {
        public static readonly int[] Prices = { 10, 25, 50, 100, 200, 300, 500, 1000, 2500, 5000 };
        public static string Sku(int bits) => $"sound_{bits}";

        /// <summary>Por qué ese botón no puede cobrar esos Bits, o null: bad_bits | bits_random | bits_music.</summary>
        public static string? Block(int bits, IReadOnlyCollection<string?> categories)
        {
            if (!Prices.Contains(bits)) return "bad_bits";
            if (categories.Count > 1) return "bits_random";
            return categories.Contains("music") ? "bits_music" : null;
        }
    }
}
