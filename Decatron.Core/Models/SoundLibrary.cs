using System;

namespace Decatron.Core.Models
{
    // Biblioteca de sonidos (Add_SoundLibrary.sql, plan en .dev/plans/biblioteca-sonidos/PLAN.md).
    // Convive con el Sound Alerts de hoy (sound_alert_*): no lo reemplaza hasta que cada canal se prende.

    /// <summary>Categoría o estado de ánimo de la biblioteca (los edita un admin).</summary>
    public class SoundLibraryTag
    {
        public long Id { get; set; }
        /// <summary>category | mood</summary>
        public string Kind { get; set; } = "category";
        public string Slug { get; set; } = string.Empty;
        public string NameEs { get; set; } = string.Empty;
        public string NameEn { get; set; } = string.Empty;
        public short SortOrder { get; set; }
        public bool Active { get; set; } = true;
        public DateTime CreatedAt { get; set; }
    }

    /// <summary>
    /// Un sonido de la biblioteca. Exactamente uno de MediaFileId (subida del streamer, vive en su galería)
    /// o FilePath (sonido de Decatron en disco). Los públicos de otros se referencian, nunca se copian.
    /// </summary>
    public class SoundLibrarySound
    {
        public long Id { get; set; }
        /// <summary>decatron | user</summary>
        public string Origin { get; set; } = "user";
        public long? OwnerUserId { get; set; }
        public int? MediaFileId { get; set; }
        public string? FilePath { get; set; }
        /// <summary>sound | video | image | gif</summary>
        public string MediaType { get; set; } = "sound";
        public string Name { get; set; } = string.Empty;
        public string? Category { get; set; }
        /// <summary>JSON: slugs de estados de ánimo.</summary>
        public string Moods { get; set; } = "[]";
        /// <summary>JSON: palabras libres para buscar.</summary>
        public string Tags { get; set; } = "[]";
        public bool Adult { get; set; }
        /// <summary>private | public</summary>
        public string Visibility { get; set; } = "private";
        /// <summary>active | hidden | removed</summary>
        public string Status { get; set; } = "active";
        public int? DurationMs { get; set; }
        public long? SizeBytes { get; set; }
        /// <summary>Volumen igualado y silencio recortado (F2).</summary>
        public bool Processed { get; set; }
        public bool RightsConfirmed { get; set; }
        /// <summary>Sonidos de Decatron: cc0.</summary>
        public string? License { get; set; }
        public string? SourceUrl { get; set; }
        public int PlaysCount { get; set; }
        public int AddsCount { get; set; }
        public int FavoritesCount { get; set; }
        public bool Featured { get; set; }
        public DateTime? PublishedAt { get; set; }
        public DateTime? RemovedAt { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }

        public TimerMediaFile? MediaFile { get; set; }
    }

    public class SoundLibraryFavorite
    {
        public long Id { get; set; }
        public long UserId { get; set; }
        public long SoundId { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    /// <summary>Ajustes del módulo por cuenta. Enabled es el interruptor de lo nuevo: apagado por defecto.</summary>
    public class SoundBoardChannel
    {
        public long Id { get; set; }
        public long ChannelOwnerId { get; set; }
        public bool Enabled { get; set; }
        public long? ActiveBoardId { get; set; }
        public bool QueuePaused { get; set; }
        /// <summary>JSON: !sonido, ranking, +18, avisos (todo configurable).</summary>
        public string Settings { get; set; } = "{}";
        /// <summary>Cuándo se armó el tablero desde las recompensas de hoy.</summary>
        public DateTime? MigratedAt { get; set; }
        /// <summary>null = sigue al interruptor general (SoundLibrarySettings.OpenToAll); on / off = decidido a mano para esta cuenta.</summary>
        public string? Access { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    /// <summary>Perfil de tablero («Jugando», «Charlando»…).</summary>
    public class SoundBoard
    {
        public long Id { get; set; }
        public long ChannelOwnerId { get; set; }
        public string Name { get; set; } = string.Empty;
        public short SortOrder { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    public class SoundBoardButton
    {
        public long Id { get; set; }
        public long ChannelOwnerId { get; set; }
        public long BoardId { get; set; }
        public string Name { get; set; } = string.Empty;
        public bool Enabled { get; set; } = true;
        public int SortOrder { get; set; }
        /// <summary>everyone | followers | subs | vip | mods</summary>
        public string AllowedRole { get; set; } = "everyone";
        public string? Command { get; set; }
        public bool CommandEnabled { get; set; } = true;
        /// <summary>F7: suena gratis al tocarlo en la extensión de Twitch. Apagado de base; no depende del comando.</summary>
        public bool ExtensionFree { get; set; }
        public decimal? TipMin { get; set; }
        /// <summary>F7.6: Bits que cuesta en la extensión de Twitch (precios de SoundBitsRules). null = no se pide con Bits.</summary>
        public int? BitsAmount { get; set; }
        public int CooldownS { get; set; } = 30;
        public int UserCooldownS { get; set; } = 120;
        public int? PerStreamLimit { get; set; }
        /// <summary>NULL = volumen general.</summary>
        public short? Volume { get; set; }
        /// <summary>JSON: personalización (animación, texto, chat, qué se ve con un sonido).</summary>
        public string Settings { get; set; } = "{}";
        public string? ThumbnailPath { get; set; }
        /// <summary>sound_alert_reward_files.id del que nació al migrar.</summary>
        public long? LegacyRewardFileId { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    public class SoundBoardButtonMedia
    {
        public long Id { get; set; }
        public long ButtonId { get; set; }
        public long SoundId { get; set; }
        public short Volume { get; set; } = 80;
        public short SortOrder { get; set; }
    }

    /// <summary>F10 — Efecto de pantalla completa de un botón (como mucho uno). Sin fila = sin efecto.</summary>
    public class SoundBoardButtonEffect
    {
        public long Id { get; set; }
        public long ButtonId { get; set; }
        public long SoundId { get; set; }
        public bool WithSound { get; set; }
        public short Volume { get; set; } = 80;
        /// <summary>behind | front</summary>
        public string Layer { get; set; } = "behind";
        /// <summary>cover | contain</summary>
        public string Fit { get; set; } = "cover";
    }

    public class SoundBoardButtonReward
    {
        public long Id { get; set; }
        public long ChannelOwnerId { get; set; }
        public long ButtonId { get; set; }
        /// <summary>Perfil del botón: una recompensa puede disparar un botón distinto en cada perfil (suena el del activo).</summary>
        public long BoardId { get; set; }
        /// <summary>twitch | kick</summary>
        public string Platform { get; set; } = "twitch";
        public string RewardId { get; set; } = string.Empty;
        public string RewardTitle { get; set; } = string.Empty;
    }

    /// <summary>Cada pedido de un botón: Actividad, ranking y estadísticas.</summary>
    public class SoundBoardPlay
    {
        public long Id { get; set; }
        public long ChannelOwnerId { get; set; }
        public long? ButtonId { get; set; }
        public long? SoundId { get; set; }
        public string ButtonName { get; set; } = string.Empty;
        /// <summary>twitch | kick | web</summary>
        public string Platform { get; set; } = "twitch";
        /// <summary>reward | command | tip | bits | extension | page | wheel | api | test</summary>
        public string Via { get; set; } = "reward";
        public string? ViewerId { get; set; }
        public string? ViewerLogin { get; set; }
        public decimal? Amount { get; set; }
        public string? Currency { get; set; }
        /// <summary>F9 — Medio de pago de una propina: paypal | mercadopago | test (pago de prueba: no cuenta en las estadísticas).</summary>
        public string? Provider { get; set; }
        /// <summary>played | queued | skipped | failed</summary>
        public string Status { get; set; } = "played";
        /// <summary>disabled | system_off | cooldown | role | limit | no_file</summary>
        public string? Reason { get; set; }
        /// <summary>Segundos que faltaban cuando una espera lo frenó.</summary>
        public int? WaitLeftS { get; set; }
        /// <summary>F4.5b — rol de quien lo pidió: owner | lead_mod | mod | vip | sub | follower | none; null = no se sabe.</summary>
        public string? ViewerRole { get; set; }
        /// <summary>true = ningún rol de arriba quedó sin saber; false = es «al menos» ese rol.</summary>
        public bool? ViewerRoleExact { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    /// <summary>Un canje de puntos que espera turno o cuyos puntos resuelve Decatron. Ver Add_SoundBoard_Redemptions.sql.</summary>
    public class SoundBoardRedemption
    {
        public long Id { get; set; }
        public long ChannelOwnerId { get; set; }
        public long ChannelUserId { get; set; }
        public string OverlayKey { get; set; } = string.Empty;
        public string Platform { get; set; } = "twitch";
        public string RedemptionId { get; set; } = string.Empty;
        public string RewardId { get; set; } = string.Empty;
        public string RewardTitle { get; set; } = string.Empty;
        public long ButtonId { get; set; }
        public string ButtonName { get; set; } = string.Empty;
        public string? ViewerId { get; set; }
        public string ViewerLogin { get; set; } = string.Empty;
        /// <summary>waiting | sent | played | not_played</summary>
        public string State { get; set; } = "waiting";
        public string? Reason { get; set; }
        public string? AlertId { get; set; }
        public long? PlayId { get; set; }
        /// <summary>manual | charge | played</summary>
        public string PointsRule { get; set; } = "manual";
        /// <summary>none | fulfill | refund | fulfilled | refunded | failed</summary>
        public string Points { get; set; } = "none";
        /// <summary>not_ours | already | error</summary>
        public string? PointsError { get; set; }
        public int Tries { get; set; }
        public DateTime DueAt { get; set; }
        public DateTime ExpiresAt { get; set; }
        public DateTime? SentAt { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    /// <summary>F7.6 — Un pago con Bits en la extensión, según el recibo firmado por Twitch. Una fila por recibo.</summary>
    public class SoundBoardBitsTransaction
    {
        public long Id { get; set; }
        public string TransactionId { get; set; } = string.Empty;
        public long ChannelOwnerId { get; set; }
        public string ChannelTwitchId { get; set; } = string.Empty;
        public long ButtonId { get; set; }
        public string ButtonName { get; set; } = string.Empty;
        public string ViewerId { get; set; } = string.Empty;
        public string? ViewerLogin { get; set; }
        public string Sku { get; set; } = string.Empty;
        public int Bits { get; set; }
        /// <summary>pending | played | failed</summary>
        public string Status { get; set; } = "pending";
        public string? Reason { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    /// <summary>F4.3 — Una orden de moderación de la cola (saltar, pausar, seguir, vaciar) desde el panel o el chat.</summary>
    public class SoundBoardQueueEvent
    {
        public long Id { get; set; }
        public long ChannelOwnerId { get; set; }
        /// <summary>skip | pause | resume | clear</summary>
        public string Action { get; set; } = string.Empty;
        /// <summary>panel | chat</summary>
        public string Via { get; set; } = "panel";
        public string? Platform { get; set; }
        public string? ActorId { get; set; }
        public string? ActorLogin { get; set; }
        /// <summary>Sonidos cortados o descartados, según lo que informó el overlay.</summary>
        public int Affected { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    /// <summary>Pedido de retiro (supuesto dueño) o reporte, con apelación del streamer.</summary>
    public class SoundLibraryReport
    {
        public long Id { get; set; }
        public long SoundId { get; set; }
        /// <summary>takedown | report</summary>
        public string Kind { get; set; } = "report";
        public string Reason { get; set; } = string.Empty;
        public string Detail { get; set; } = string.Empty;
        public long? ReporterUserId { get; set; }
        public string? ClaimantName { get; set; }
        public string? ClaimantEmail { get; set; }
        /// <summary>open | accepted | rejected | appealed | appeal_accepted | appeal_rejected</summary>
        public string Status { get; set; } = "open";
        public string? AppealText { get; set; }
        public DateTime? AppealDeadline { get; set; }
        public long? DecidedBy { get; set; }
        public DateTime? DecidedAt { get; set; }
        /// <summary>Retiro confirmado: cuenta 12 meses para la regla de 3.</summary>
        public DateTime? StrikeExpiresAt { get; set; }
        // F5.1 — pedido público de retiro (Add_SoundLibrary_Takedowns.sql)
        /// <summary>Enlace a la obra original.</summary>
        public string? OriginalUrl { get; set; }
        /// <summary>Cuándo aceptó la declaración de que es el dueño o actúa en su nombre.</summary>
        public DateTime? StatementAt { get; set; }
        /// <summary>sha256 del enlace del correo; se borra al usarlo.</summary>
        public string? ConfirmTokenHash { get; set; }
        public DateTime? ConfirmExpiresAt { get; set; }
        /// <summary>Correo confirmado: desde aquí el sonido queda oculto de la biblioteca.</summary>
        public DateTime? ConfirmedAt { get; set; }
        public string? IpHash { get; set; }
        /// <summary>Idioma de los correos: es | en.</summary>
        public string? Locale { get; set; }
        /// <summary>F5.4: cuándo se mandó a quien reclama el correo con la decisión final (null = falta).</summary>
        public DateTime? DecisionEmailAt { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    /// <summary>F5.1 — Ajustes de la biblioteca que manejan los admins (una fila por tenant; sin fila = valores base).</summary>
    /// <summary>F5.4 — Aviso de la biblioteca a una cuenta: panel siempre y mensaje directo de Discord (Add_SoundLibrary_Notices.sql).</summary>
    public class SoundLibraryNotice
    {
        public long Id { get; set; }
        public long ChannelOwnerId { get; set; }
        public string Kind { get; set; } = string.Empty;
        public long? SoundId { get; set; }
        public long? ReportId { get; set; }
        public string SoundName { get; set; } = string.Empty;
        /// <summary>JSON: plazo, botones afectados...</summary>
        public string Detail { get; set; } = "{}";
        public DateTime? SeenAt { get; set; }
        /// <summary>pending | sent | skipped | failed</summary>
        public string DmStatus { get; set; } = "pending";
        public DateTime? DmAt { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class SoundLibrarySettings
    {
        public long Id { get; set; }
        public bool TakedownsEnabled { get; set; }
        /// <summary>La biblioteca abierta a todas las cuentas (Add_SoundLibrary_Opening.sql).</summary>
        public bool OpenToAll { get; set; }
        public int TakedownMaxPerEmailDay { get; set; } = 3;
        public int TakedownMaxPerIpDay { get; set; } = 10;
        public int TakedownMaxEmailsDay { get; set; } = 40;
        /// <summary>F5.3: reportes de contenido ofensivo al día por persona (Add_SoundLibrary_Reports.sql).</summary>
        public int ReportMaxPerUserDay { get; set; } = 10;
        public long? UpdatedBy { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    /// <summary>Quién aceptó los términos de la biblioteca, qué versión y cuándo (Add_SoundLibrary_Terms.sql).</summary>
    public class SoundLibraryTermsAcceptance
    {
        public long Id { get; set; }
        public long UserId { get; set; }
        public long ChannelOwnerId { get; set; }
        public string Version { get; set; } = string.Empty;
        public string Language { get; set; } = "es";
        public DateTime AcceptedAt { get; set; }
    }
}
