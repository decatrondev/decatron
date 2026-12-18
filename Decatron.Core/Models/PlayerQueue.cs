using System;

namespace Decatron.Core.Models
{
    /// <summary>Cola de jugadores: estado de la cola de un canal (Add_PlayerQueue.sql).</summary>
    public class PlayerQueueChannel
    {
        public long Id { get; set; }
        public long ChannelOwnerId { get; set; }
        public bool IsOpen { get; set; }
        public long? ActiveModeId { get; set; }
        /// <summary>Partidas terminadas del canal; sirve para la espera tras jugar.</summary>
        public int MatchCounter { get; set; }
        /// <summary>JSON: roles que el streamer marcó como faltantes.</summary>
        public string MissingRoles { get; set; } = "[]";
        /// <summary>JSON con los ajustes del panel (PlayerQueueSettings).</summary>
        public string Settings { get; set; } = "{}";
        public DateTime? OpenedAt { get; set; }
        /// <summary>Recompensa de puntos creada por el bot en Twitch (F3).</summary>
        public string? TwitchRewardId { get; set; }
        /// <summary>Recompensa de puntos creada por el bot en Kick (F3).</summary>
        public string? KickRewardId { get; set; }
        /// <summary>false = el streamer ocultó la tarjeta de Decatron del overlay (solo vale desde Supporter).</summary>
        public bool OverlayShowPromo { get; set; } = true;
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    /// <summary>Modo de juego de la cola. TemplateKey null = modo propio del streamer.</summary>
    public class PlayerQueueMode
    {
        public long Id { get; set; }
        public long ChannelOwnerId { get; set; }
        /// <summary>lol | other</summary>
        public string Game { get; set; } = "lol";
        public string? TemplateKey { get; set; }
        public string Name { get; set; } = string.Empty;
        /// <summary>Espectadores por partida (el streamer no cuenta).</summary>
        public short Slots { get; set; } = 1;
        public bool UsesRoles { get; set; }
        /// <summary>JSON: lista de roles válidos del modo.</summary>
        public string Roles { get; set; } = "[]";
        public bool AsksGameAccount { get; set; }
        public short SortOrder { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    /// <summary>Una entrada a la cola. Activas: waiting, called, playing.</summary>
    public class PlayerQueueEntry
    {
        public long Id { get; set; }
        public long ChannelOwnerId { get; set; }
        public string Platform { get; set; } = "twitch";
        public string PlatformUserId { get; set; } = string.Empty;
        public string Login { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        /// <summary>Riot ID o ID de juego. Solo lo ven streamer y mods.</summary>
        public string? GameAccount { get; set; }
        public string? Role { get; set; }
        public bool Prioritized { get; set; }
        /// <summary>command | points | manual</summary>
        public string Source { get; set; } = "command";
        public string? RedemptionId { get; set; }
        /// <summary>pending | fulfill | refund | fulfilled | refunded | failed</summary>
        public string? RedemptionState { get; set; }
        /// <summary>Recompensa del canje (Twitch la pide para cumplir o devolver).</summary>
        public string? RedemptionRewardId { get; set; }
        public short RedemptionTries { get; set; }
        public string Status { get; set; } = "waiting";
        public long SortKey { get; set; }
        public short GamesThisTurn { get; set; }
        public short MissedCalls { get; set; }
        public DateTime JoinedAt { get; set; }
        public DateTime? CalledAt { get; set; }
        public DateTime? CallDeadline { get; set; }
        public DateTime? StartedAt { get; set; }
        public DateTime? EndedAt { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    /// <summary>Cuenta de juego guardada de un espectador en un canal.</summary>
    public class PlayerQueueProfile
    {
        public long Id { get; set; }
        public long ChannelOwnerId { get; set; }
        public string Platform { get; set; } = "twitch";
        public string PlatformUserId { get; set; } = string.Empty;
        public string Game { get; set; } = "lol";
        public string GameAccount { get; set; } = string.Empty;
        public DateTime UpdatedAt { get; set; }
    }

    /// <summary>Historial: una fila por partida jugada por un espectador.</summary>
    public class PlayerQueuePlay
    {
        public long Id { get; set; }
        public long ChannelOwnerId { get; set; }
        public string Platform { get; set; } = "twitch";
        public string PlatformUserId { get; set; } = string.Empty;
        public string Login { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string ModeName { get; set; } = string.Empty;
        public int MatchNumber { get; set; }
        public DateTime PlayedAt { get; set; }
    }

    /// <summary>Diseño guardado del overlay de OBS (Add_PlayerQueue_Overlay.sql). Uno activo por canal.</summary>
    public class PlayerQueueDesign
    {
        public long Id { get; set; }
        public long ChannelOwnerId { get; set; }
        public string Name { get; set; } = string.Empty;
        public bool IsActive { get; set; }
        /// <summary>JSON con la apariencia (PlayerQueueOverlay.cs, mismo formato que model.ts del front).</summary>
        public string Data { get; set; } = "{}";
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }
}
