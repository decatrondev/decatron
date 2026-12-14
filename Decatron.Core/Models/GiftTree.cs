using System;

namespace Decatron.Core.Models
{
    /// <summary>Árbol de regalos: un evento por canal, festividad y año (Add_GiftTree.sql).</summary>
    public class GiftTreeEvent
    {
        public long Id { get; set; }
        public long ChannelOwnerId { get; set; }
        public string ChannelName { get; set; } = string.Empty;
        public string Occasion { get; set; } = "christmas";
        public int Year { get; set; }
        public short Month { get; set; } = 12;
        public short FirstDay { get; set; } = 1;
        public short LastDay { get; set; } = 25;
        /// <summary>draft | active | closed</summary>
        public string Status { get; set; } = "draft";
        /// <summary>Zona horaria IANA del streamer.</summary>
        public string TimeZone { get; set; } = "UTC";
        /// <summary>Minuto del día local en que se desbloquea cada día (0 = medianoche).</summary>
        public short UnlockMinute { get; set; }
        public string Currency { get; set; } = "USD";
        public decimal MinAmountUsd { get; set; } = 1m;
        public decimal SizeMediumUsd { get; set; } = 5m;
        public decimal SizeLargeUsd { get; set; } = 10m;
        public decimal SizeGiantUsd { get; set; } = 50m;
        public bool StarEnabled { get; set; } = true;
        public string TreeVariant { get; set; } = "classic";
        public string Scene { get; set; } = "cabin";
        public short TreeSlots { get; set; } = 40;
        public short UnderSlots { get; set; } = 16;
        /// <summary>JSON con los ajustes del panel (A3).</summary>
        public string Settings { get; set; } = "{}";
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    /// <summary>Un regalo del árbol. Siempre pagado (mínimo 1 US$ o lo que fije el streamer).</summary>
    public class GiftTreeGift
    {
        public long Id { get; set; }
        public long EventId { get; set; }
        public short Day { get; set; }
        /// <summary>tree | under | room: lo que eligió quien regala.</summary>
        public string RequestedZone { get; set; } = "tree";
        public short? RequestedSlot { get; set; }
        /// <summary>tree | under | room | sack: dónde quedó. Null mientras no tenga lugar.</summary>
        public string? Zone { get; set; }
        public short? Slot { get; set; }
        public string OrnamentKey { get; set; } = string.Empty;
        public string DonorPlatform { get; set; } = "twitch";
        public string DonorUserId { get; set; } = string.Empty;
        public string DonorLogin { get; set; } = string.Empty;
        public string DonorDisplay { get; set; } = string.Empty;
        public string? DonorAvatar { get; set; }
        public bool Anonymous { get; set; }
        public string? NotifyEmail { get; set; }
        public string? Message { get; set; }
        public string? DrawingPath { get; set; }
        /// <summary>none | pending | approved | rejected</summary>
        public string DrawingStatus { get; set; } = "none";
        public decimal Amount { get; set; }
        public string Currency { get; set; } = "USD";
        public decimal AmountUsd { get; set; }
        public string? PaymentProvider { get; set; }
        public string? PaymentRef { get; set; }
        /// <summary>draft | pending_payment | paid | opened | refunded | cancelled</summary>
        public string Status { get; set; } = "draft";
        public bool Hidden { get; set; }
        /// <summary>users.id de quien lo ocultó (streamer, editor o mod) y cuándo.</summary>
        public long? HiddenBy { get; set; }
        public DateTime? HiddenAt { get; set; }
        /// <summary>users.id de quien aprobó o rechazó el dibujo y cuándo.</summary>
        public long? DrawingReviewedBy { get; set; }
        public DateTime? DrawingReviewedAt { get; set; }
        /// <summary>Regalo pagado en modo prueba (canal en prueba): no cuenta fuera de ese modo y se borra al salir.</summary>
        public bool TestMode { get; set; }
        public DateTime? HoldUntil { get; set; }
        public DateTime? PaidAt { get; set; }
        public DateTime? OpenedAt { get; set; }
        /// <summary>A5e: aviso por correo al abrirse. NULL = pendiente; sending / sent / failed / skipped.</summary>
        public string? NotifyStatus { get; set; }
        public DateTime? NotifiedAt { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    /// <summary>Meta del salón: con <see cref="Threshold"/> regalos pagados aparece una decoración.</summary>
    public class GiftTreeGoal
    {
        public long Id { get; set; }
        public long EventId { get; set; }
        public int Threshold { get; set; }
        public string DecorationKey { get; set; } = string.Empty;
        public string? Label { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    /// <summary>Reporte de un regalo por alguien del público.</summary>
    public class GiftTreeReport
    {
        public long Id { get; set; }
        public long GiftId { get; set; }
        public string ReporterPlatform { get; set; } = "twitch";
        public string ReporterUserId { get; set; } = string.Empty;
        public string Reason { get; set; } = string.Empty;
        /// <summary>open | dismissed | actioned</summary>
        public string Status { get; set; } = "open";
        public long? ReviewedBy { get; set; }
        public DateTime? ReviewedAt { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    /// <summary>Donador bloqueado en un canal (todos los años): no puede dejar regalos nuevos (A5).</summary>
    public class GiftTreeBlock
    {
        public long Id { get; set; }
        public long ChannelOwnerId { get; set; }
        public string DonorPlatform { get; set; } = "twitch";
        public string DonorUserId { get; set; } = string.Empty;
        public string DonorDisplay { get; set; } = string.Empty;
        public string? Reason { get; set; }
        public long CreatedBy { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    /// <summary>Mensaje programado del árbol ya enviado al chat (A7): evita repetirlo tras un reinicio.</summary>
    public class GiftTreeChatSent
    {
        public long Id { get; set; }
        public long EventId { get; set; }
        /// <summary>reminder | start | goal</summary>
        public string Kind { get; set; } = string.Empty;
        /// <summary>twitch | kick</summary>
        public string Platform { get; set; } = string.Empty;
        public string RefKey { get; set; } = string.Empty;
        public DateTime SentAt { get; set; }
    }

    /// <summary>Lead Moderator visto en el chat de un canal (la API de Twitch no lo distingue de un moderador).</summary>
    public class TwitchLeadModeratorSeen
    {
        public long Id { get; set; }
        public string BroadcasterTwitchId { get; set; } = string.Empty;
        public string UserTwitchId { get; set; } = string.Empty;
        public DateTime LastSeenAt { get; set; }
    }
}
