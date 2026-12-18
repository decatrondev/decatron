using System;

namespace Decatron.Core.Models
{
    /// <summary>
    /// Cuenta de Mercado Pago que un canal conectó por OAuth para recibir pagos a su nombre
    /// (tips y Árbol de regalos). El dinero va directo a esa cuenta; Decatron no cobra comisión.
    /// Los tokens se guardan cifrados (convertidor de la base).
    /// </summary>
    public class MercadoPagoConnection
    {
        public long Id { get; set; }
        /// <summary>Dueño del canal (users.id). Uno por canal.</summary>
        public long ChannelOwnerId { get; set; }
        /// <summary>user_id de la cuenta de Mercado Pago.</summary>
        public long MpUserId { get; set; }
        public string? Nickname { get; set; }
        /// <summary>Sitio de Mercado Pago (MPE, MLC, MLA...). Define la moneda.</summary>
        public string SiteId { get; set; } = string.Empty;
        public string Currency { get; set; } = string.Empty;
        public string AccessToken { get; set; } = string.Empty;
        public string RefreshToken { get; set; } = string.Empty;
        public string? PublicKey { get; set; }
        public bool LiveMode { get; set; }
        /// <summary>Conectada en modo prueba (canal en mercadopago_test_channels, token pedido con test_token=true).</summary>
        public bool TestMode { get; set; }
        /// <summary>oauth (vinculada con «Conectar», aplicación de Decatron) | own (Client ID y Client Secret de la aplicación del streamer).</summary>
        public string AuthMode { get; set; } = "oauth";
        /// <summary>Client ID de la aplicación propia (solo en modo own).</summary>
        public string? OwnClientId { get; set; }
        /// <summary>Client Secret de la aplicación propia (solo en modo own). Cifrado en la base, nunca se devuelve al panel.</summary>
        public string? OwnClientSecret { get; set; }
        public DateTime ExpiresAt { get; set; }
        /// <summary>connected | revoked (la desconectó desde Mercado Pago) | refresh_failed.</summary>
        public string Status { get; set; } = "connected";
        public string? LastError { get; set; }
        public DateTime ConnectedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    /// <summary>Canal en modo prueba de Mercado Pago (Add_GiftTree_A4_TestMode.sql). Lo maneja el dueño del sistema.</summary>
    public class MercadoPagoTestChannel
    {
        public long Id { get; set; }
        public long ChannelOwnerId { get; set; }
        public long CreatedBy { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}
