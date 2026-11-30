using System;
using System.Collections.Generic;
using System.Linq;
using Decatron.Core.Models.Promo;

namespace Decatron.Services.Promo
{
    /// <summary>
    /// Mínimo del plan gratis (etapa 2, F9; plan: .dev/plans/overlay-promo/PLAN.md §14.1). Si una cuenta free usa el overlay, las piezas fijas del dueño
    /// no se pueden apagar y salen cada <see cref="PromoOverlayLimits.FreeMinIntervalMinutes"/> minutos durante <see cref="PromoOverlayLimits.FreeMinDurationSeconds"/>
    /// segundos, aunque el streamer haya alargado la pausa entre piezas o bajado el tope por hora. En los planes de pago no hay mínimo: se puede apagar todo.
    /// La pausa del streamer sí lo detiene (decidido: es un momento del directo y en pausa tampoco salen sus tarjetas propias). Sin base de datos ni reloj propio.
    /// </summary>
    public static class PromoFreeMinimum
    {
        /// <summary>true si el tier de la cuenta es el gratis (sin tier o "free"). Cualquier plan, también el de admin, queda sin mínimo.</summary>
        public static bool IsFree(string? tier) => string.IsNullOrWhiteSpace(tier) || tier.Equals("free", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// La pieza fija que ya toca mostrar en esta zona, o null. Toca si nunca salió en este overlay o si su última salida (por la rotación normal o por este
        /// mínimo) fue hace al menos <paramref name="intervalMinutes"/>. Entre varias fijas vencidas, la que lleva más tiempo sin salir.
        /// </summary>
        public static PromoPiece? Due(IEnumerable<PromoPiece> eligiblePinned, IReadOnlyDictionary<long, DateTime> lastShown, int intervalMinutes, DateTime now)
        {
            var interval = TimeSpan.FromMinutes(Math.Max(1, intervalMinutes));
            return eligiblePinned
                .Where(p => p.IsPinned)
                .Select(p => (Piece: p, Last: lastShown.TryGetValue(p.Id, out var at) ? at : (DateTime?)null))
                .Where(x => x.Last == null || now - x.Last.Value >= interval)
                .OrderBy(x => x.Last ?? DateTime.MinValue).ThenBy(x => x.Piece.Id)
                .Select(x => x.Piece)
                .FirstOrDefault();
        }

        /// <summary>La pieza tal como sale por el mínimo: copia con la duración del mínimo (no la de la rotación normal ni el piso de los Topes).</summary>
        public static PromoPiece AsMandatory(PromoPiece piece, PromoOverlayLimits limits)
        {
            var copy = PromoOverrides.Copy(piece);
            copy.DurationSeconds = Math.Clamp(limits.FreeMinDurationSeconds, 3, 60);
            return copy;
        }
    }
}
