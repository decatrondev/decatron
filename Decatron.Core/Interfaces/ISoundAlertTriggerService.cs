namespace Decatron.Core.Interfaces
{
    /// <summary>
    /// Datos de un canje ya traducidos a lo que hace falta para disparar una
    /// Sound Alert — el resto no sabe (ni le importa) de que plataforma vino.
    /// </summary>
    /// <param name="ChannelUserId">Id interno del canal (users.id), nunca el string visible — evita colisiones de nombre entre plataformas.</param>
    /// <param name="OverlayGroupKey">Clave exacta que el overlay usa para unirse al grupo de SignalR (mismo valor que "channelName" en la URL del overlay).</param>
    /// <param name="FromWheel">Premio de la Rueda: sigue siempre por el camino de hoy aunque la biblioteca de sonidos esté prendida (decisión F4).</param>
    /// <param name="RedemptionId">Id del canje en la plataforma: hace falta para cobrar o devolver los puntos.</param>
    public record SoundAlertRedemption(
        long ChannelUserId,
        string OverlayGroupKey,
        string RewardId,
        string RewardTitle,
        string RedeemerUsername,
        string? RedeemerId,
        DateTimeOffset RedeemedAt,
        bool FromWheel = false,
        string? RedemptionId = null
    );

    /// <summary>
    /// Un pedido a un botón del tablero de la biblioteca de sonidos (F4) que no viene de una recompensa: comando del chat, propina…
    /// </summary>
    /// <param name="OwnerId">Dueño de la cuenta (users.id de la fila principal): de quién es el tablero.</param>
    /// <param name="Platform">twitch | kick | web</param>
    /// <param name="Via">command | tip | …  (sound_board_plays.via)</param>
    /// <param name="Label">Lo que el texto de la alerta muestra como «recompensa» (el nombre del botón, el título de la recompensa…).</param>
    /// <param name="ApplyButtonLimits">Si se revisan el enfriamiento del sonido, el de la persona y el límite por directo del botón.</param>
    public record BoardButtonPlay(
        long ChannelUserId,
        string OverlayGroupKey,
        long OwnerId,
        long ButtonId,
        string Platform,
        string Via,
        string? ViewerId,
        string ViewerLogin,
        string Label,
        bool ApplyButtonLimits,
        decimal? Amount = null,
        string? Currency = null,
        // F4.5b — rol ya calculado por quien dispara (el comando del chat lo sabe por las insignias). null = se busca en la tabla de roles.
        string? ViewerRole = null,
        bool? ViewerRoleExact = null,
        // F9 — medio de pago de una propina: paypal | mercadopago | test
        string? Provider = null
    )
    {
        /// <summary>Via de «Probar en OBS»: suena aunque el botón esté apagado, sin registro, contadores ni «último sonido».</summary>
        public const string Test = "test";
    }

    /// <summary>
    /// Busca el archivo configurado para una recompensa, arma la alerta y la manda al overlay por SignalR: la
    /// parte de Sound Alerts que es igual sin importar de qué plataforma vino el canje. La usan el webhook de Kick,
    /// el canje de puntos de Twitch (EventSubNotificationHandler) y la Rueda; el aviso lleva un id único y la
    /// plataforma de origen.
    /// </summary>
    public interface ISoundAlertTriggerService
    {
        Task TriggerAsync(SoundAlertRedemption redemption);

        /// <summary>Hace sonar un botón del tablero. null si sonó; si no, el motivo (disabled, cooldown, no_file…).</summary>
        Task<string?> PlayBoardButtonAsync(BoardButtonPlay play);

        /// <summary>
        /// F7.6 — Si las esperas o el límite por directo frenarían este botón de Twitch ahora, sin hacerlo sonar ni registrar nada (se
        /// mira antes de cobrar Bits). null = puede sonar.
        /// </summary>
        Task<string?> CheckButtonLimitsAsync(long channelUserId, Decatron.Core.Models.SoundBoardButton button, string? viewerId);

        /// <summary>
        /// Manda una alerta ya armada (la de prueba del panel, la de la API pública) a los overlays de la cuenta: al grupo
        /// de siempre y al grupo v2. Le agrega el id único y la plataforma de origen si no los trae.
        /// </summary>
        /// <param name="legacyKey">La clave con la que ese caller emitía antes (login de la fila).</param>
        Task SendAlertAsync(long channelUserId, string legacyKey, object alertData);

        /// <summary>Avisa a los overlays de la cuenta (grupo de siempre y v2) que la configuración cambió.</summary>
        Task NotifyConfigChangedAsync(long channelUserId, string legacyKey);
    }
}
