using System;

namespace Decatron.Core.Models
{
    /// <summary>Intento de pago con Mercado Pago (Add_MercadoPago_Payments.sql). Un pago aprobado registra el tip una sola vez.</summary>
    public class MercadoPagoPayment
    {
        public long Id { get; set; }
        public long ChannelOwnerId { get; set; }
        public string ChannelName { get; set; } = string.Empty;
        public string ExternalReference { get; set; } = string.Empty;
        public string? PreferenceId { get; set; }
        public string Purpose { get; set; } = "tip";
        public string DonorName { get; set; } = string.Empty;
        public string? Message { get; set; }
        /// <summary>En la moneda del streamer.</summary>
        public decimal Amount { get; set; }
        public string Currency { get; set; } = "USD";
        /// <summary>Lo que cobra Mercado Pago, en la moneda de la cuenta del streamer.</summary>
        public decimal LocalAmount { get; set; }
        public string LocalCurrency { get; set; } = string.Empty;
        public decimal Rate { get; set; }
        public string Status { get; set; } = "created";
        public long? MpPaymentId { get; set; }
        public int? TipId { get; set; }
        /// <summary>Regalo del Árbol que paga (purpose = gift).</summary>
        public long? GiftId { get; set; }
        /// <summary>Cobro hecho con una conexión de prueba: no es dinero real.</summary>
        public bool TestMode { get; set; }
        /// <summary>Biblioteca de sonidos F4.4: botón del tablero elegido en la página de Tips (suena si la propina alcanza su mínimo).</summary>
        public long? SoundButtonId { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }
}
