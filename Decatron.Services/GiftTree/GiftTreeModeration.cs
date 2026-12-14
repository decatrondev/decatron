using System;
using System.Collections.Generic;
using System.Linq;
using Decatron.Core.Models;

namespace Decatron.Services.GiftTree
{
    /// <summary>Lo que se sabe de la persona con sesión respecto de un canal (lo arma <see cref="GiftTreeModerators"/>).</summary>
    /// <param name="IsOwner">Dueño del canal.</param>
    /// <param name="IsEditor">Tiene acceso al dashboard del canal (sección overlays), como el panel del árbol.</param>
    /// <param name="IsTwitchMod">Twitch dice que es moderador del canal (incluye a los Lead Moderator).</param>
    /// <param name="LeadSeenAt">Última vez que el bot la vio en el chat con la insignia de Lead Moderator.</param>
    public sealed record ModFacts(bool IsOwner, bool IsEditor, bool IsTwitchMod, DateTime? LeadSeenAt);

    /// <summary>Resultado para la persona: qué puede hacer.</summary>
    public sealed record ModAccess(bool CanModerate, bool CanOpen, bool IsOwner)
    {
        public static readonly ModAccess None = new(false, false, false);
    }

    /// <summary>
    /// Reglas puras de la moderación y la apertura (A5, decisiones del 2026-12-12 en ESTADO.md):
    /// - Moderan el streamer, los editores de su dashboard y, según el panel, los mods de Twitch y/o los Lead Moderator.
    /// - La API de Twitch no distingue al Lead Moderator: se reconoce por la insignia vista en el chat en los últimos 30 días.
    /// - En modo manual abren solo el streamer y los editores (los mods moderan, no abren).
    /// </summary>
    public static class GiftTreeModeration
    {
        public static readonly TimeSpan LeadSeenWindow = TimeSpan.FromDays(30);
        public const int MaxBlockReason = 300;

        public static bool LeadSeenRecently(DateTime? seenAtUtc, DateTime nowUtc)
            => seenAtUtc != null && nowUtc - seenAtUtc.Value <= LeadSeenWindow;

        public static ModAccess Access(ModFacts f, GiftTreeSettings s, DateTime nowUtc)
        {
            if (f.IsOwner) return new ModAccess(true, true, true);
            if (f.IsEditor) return new ModAccess(true, true, false);
            var lead = LeadSeenRecently(f.LeadSeenAt, nowUtc);
            var mods = s.ModeratorRoles.Contains("moderator") && (f.IsTwitchMod || lead);
            var leads = s.ModeratorRoles.Contains("lead_moderator") && lead;
            return mods || leads ? new ModAccess(true, false, false) : ModAccess.None;
        }

        /// <summary>Hace falta preguntarle a Twitch si es mod (solo si el panel deja moderar a los mods y no es dueño ni editor).</summary>
        public static bool NeedsTwitchModCheck(bool isOwner, bool isEditor, GiftTreeSettings s)
            => !isOwner && !isEditor && s.ModeratorRoles.Contains("moderator");

        /// <summary>Se puede aprobar o rechazar un dibujo que existe (también cambiar una decisión anterior).</summary>
        public static bool CanReviewDrawing(GiftTreeGift g)
            => g.DrawingPath != null && g.DrawingStatus is "pending" or "approved" or "rejected"
               && g.Status is GiftStatus.Paid or GiftStatus.Opened or GiftStatus.PendingPayment;

        /// <summary>Se oculta o se vuelve a mostrar solo lo que está en el árbol (pagado o abierto).</summary>
        public static bool CanHide(GiftTreeGift g) => GiftStatus.Counts(g.Status);

        /// <summary>Apertura automática: con el modo «auto», todo regalo pagado de un día ya desbloqueado se abre solo.</summary>
        public static bool AutoOpens(GiftTreeSettings s, GiftTreeGift g, GiftTreeEvent ev, DateTime nowUtc)
            => s.OpenMode == "auto" && ev.Status != "draft" && GiftTreeRules.CanOpen(g, ev, nowUtc);

        /// <summary>Último día ya desbloqueado (0 si ninguno): todo regalo pagado hasta ese día se puede abrir.</summary>
        public static int LastUnlockedDay(GiftTreeEvent ev, DateTime nowUtc)
        {
            var last = 0;
            for (var d = ev.FirstDay; d <= ev.LastDay; d++)
                if (GiftTreeRules.IsUnlocked(ev, d, nowUtc)) last = d; else break;
            return last;
        }

        /// <summary>Por abrir: pagados, de días desbloqueados, más antiguos primero (día y luego hora del pago).</summary>
        public static List<GiftTreeGift> ToOpen(IEnumerable<GiftTreeGift> gifts, GiftTreeEvent ev, DateTime nowUtc)
            => gifts.Where(g => GiftTreeRules.CanOpen(g, ev, nowUtc))
                .OrderBy(g => g.Day).ThenBy(g => g.PaidAt ?? g.CreatedAt).ThenBy(g => g.Id).ToList();

        /// <summary>Motivo del bloqueo limpio (opcional).</summary>
        public static string? CleanBlockReason(string? reason)
        {
            var c = GiftTreePublic.CleanReason(reason);
            return c == null ? null : c.Length > MaxBlockReason ? c[..MaxBlockReason] : c;
        }
    }
}
