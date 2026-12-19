using System;

namespace Decatron.Core.Models
{
    /// <summary>
    /// Un canal al que se le siguen los roles de los espectadores y cómo quedó cada lista en la última revisión
    /// (Biblioteca de sonidos F4.5a). Status: ok | missing_scope | failed; null = sin revisar.
    /// </summary>
    public class ViewerRoleChannel
    {
        public long Id { get; set; }
        /// <summary>twitch | kick</summary>
        public string Platform { get; set; } = "twitch";
        public string BroadcasterId { get; set; } = string.Empty;
        public long OwnerUserId { get; set; }
        public bool Enabled { get; set; } = true;
        public string? SubsStatus { get; set; }
        public DateTime? SubsSyncedAt { get; set; }
        public int? SubsCount { get; set; }
        public string? VipsStatus { get; set; }
        public DateTime? VipsSyncedAt { get; set; }
        public int? VipsCount { get; set; }
        public string? ModsStatus { get; set; }
        public DateTime? ModsSyncedAt { get; set; }
        public int? ModsCount { get; set; }
        /// <summary>ok | partial | failed</summary>
        public string? EventsStatus { get; set; }
        public string? EventsMissing { get; set; }
        public DateTime? EventsCheckedAt { get; set; }
        public string? LastError { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    /// <summary>
    /// El rol de una persona en un canal. Cada campo en null = no se sabe (nunca se adivina).
    /// Source: sync (lista completa de Twitch) | event (aviso de Twitch) | chat (insignias de un mensaje).
    /// </summary>
    public class ViewerRoleEntry
    {
        public long Id { get; set; }
        public string Platform { get; set; } = "twitch";
        public string BroadcasterId { get; set; } = string.Empty;
        public string UserId { get; set; } = string.Empty;
        public string? UserLogin { get; set; }
        /// <summary>0 no es suscriptor; 1 a 3 el nivel.</summary>
        public short? SubTier { get; set; }
        public bool? SubIsGift { get; set; }
        public string? SubSource { get; set; }
        public DateTime? SubAt { get; set; }
        public bool? IsVip { get; set; }
        public string? VipSource { get; set; }
        public DateTime? VipAt { get; set; }
        public bool? IsMod { get; set; }
        public string? ModSource { get; set; }
        public DateTime? ModAt { get; set; }
        /// <summary>Solo por la insignia del chat de Twitch (la API no distingue al Lead Moderator).</summary>
        public bool? IsLeadMod { get; set; }
        public DateTime? LeadAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }
}
