using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Decatron.Services.PlayerQueue
{
    /// <summary>
    /// Ajustes del panel de la Cola de jugadores, guardados en player_queue_channels.settings (jsonb).
    /// Todo es configurable (pedido del usuario). Las fases siguientes agregan comandos, mensajes y overlay aquí mismo.
    /// </summary>
    public sealed class PlayerQueueSettings
    {
        /// <summary>Apagado = el bot no atiende ningún comando de la cola en el chat (los nombres quedan libres para otros comandos).</summary>
        public bool Enabled { get; set; } = true;

        // ── Chat (F2) ──
        /// <summary>Nombres de cada comando, sin «!». Lista vacía = ese comando apagado.</summary>
        public PlayerQueueCommandNames Commands { get; set; } = new();
        /// <summary>Rol mínimo para entrar: everyone | subscriber | vip | moderator | lead_moderator | broadcaster.</summary>
        public string JoinRole { get; set; } = "everyone";
        /// <summary>Rol mínimo para manejar la cola por chat (abrir, cerrar, siguiente, sacar, vaciar, modo). Lead Moderator está entre mod y streamer.</summary>
        public string ManageRole { get; set; } = "moderator";
        /// <summary>Textos del bot que editó el streamer (clave → texto). Texto vacío = ese mensaje apagado.</summary>
        public Dictionary<string, string> Messages { get; set; } = new();
        /// <summary>Espera entre dos !lista del canal (en silencio, para no llenar el chat).</summary>
        public int ListCooldownSeconds { get; set; } = 10;
        /// <summary>Cuántos nombres de la fila muestra !lista.</summary>
        public int ListMaxNames { get; set; } = 10;
        /// <summary>Abrir, cerrar, vaciar y cambiar de modo se avisan en todos los chats vinculados (Twitch y Kick), no solo donde se escribió.</summary>
        public bool AnnounceAllPlatforms { get; set; } = true;
        /// <summary>Lo que se hace desde el panel (abrir, cerrar, siguiente, vaciar, modo) también se avisa en el chat. A quien le toca se le avisa siempre.</summary>
        public bool PanelAnnounces { get; set; } = true;
        /// <summary>
        /// «Solo seguidores» en Kick: Kick no tiene API para saber si alguien sigue el canal y Decatron solo conoce los follows que vio llegar.
        /// open = en Kick entra cualquiera · known = solo quien Decatron vio seguir el canal.
        /// </summary>
        public string KickFollowersMode { get; set; } = "open";

        // ── Entrada ──
        public bool CommandEnabled { get; set; } = true;
        /// <summary>Entrar canjeando la recompensa de puntos de canal (F3). El bot crea la recompensa en Twitch y en Kick.</summary>
        public bool PointsEnabled { get; set; }
        /// <summary>Cómo es la recompensa que crea el bot.</summary>
        public PlayerQueueRewardSettings Reward { get; set; } = new();
        /// <summary>Quien entra con puntos se adelanta (queda detrás de los otros con prioridad).</summary>
        public bool PointsGivePriority { get; set; } = true;
        /// <summary>Subs y VIPs entran con prioridad.</summary>
        public bool SubsVipPriority { get; set; }
        public bool FollowersOnly { get; set; }
        /// <summary>Personas esperando en la fila; tope = el del plan.</summary>
        public int MaxSize { get; set; } = 20;
        /// <summary>Si el modo usa roles, el espectador tiene que decir su rol para entrar.</summary>
        public bool RoleRequired { get; set; } = true;
        /// <summary>Con roles faltantes marcados: true = solo entra quien tenga uno de esos roles; false = si nadie lo tiene, entra el siguiente.</summary>
        public bool RoleStrict { get; set; }

        // ── Reinicios y rotación ──
        /// <summary>a) Vaciar la cola al terminar el stream.</summary>
        public bool ClearOnStreamEnd { get; set; } = true;
        /// <summary>Cerrar la cola al terminar el stream (se abre siempre a mano).</summary>
        public bool CloseOnStreamEnd { get; set; } = true;
        /// <summary>b) Quien ya jugó espera X partidas antes de volver a entrar.</summary>
        public bool WaitAfterPlayEnabled { get; set; } = true;
        public int WaitMatches { get; set; } = 1;
        /// <summary>c) Quien juega se queda N partidas y rota. Apagado = se queda hasta que salga o lo saquen.</summary>
        public bool GamesPerTurnEnabled { get; set; } = true;
        public int GamesPerTurn { get; set; } = 1;
        /// <summary>d) Al tocarle tiene que escribir !listo en X minutos; si no, pasa al final.</summary>
        public bool ReadyCheckEnabled { get; set; } = true;
        public int ReadyTimeoutMinutes { get; set; } = 3;
        /// <summary>Veces que puede perder el turno antes de salir de la cola. 0 = sin límite.</summary>
        public int MaxMissedCalls { get; set; }
        /// <summary>LoL: avanzar solo al terminar la partida del streamer (F4).</summary>
        public bool AutoAdvanceLol { get; set; } = true;
    }

    public static class PlayerQueueSettingsRules
    {
        private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

        public static PlayerQueueSettings Parse(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return new PlayerQueueSettings();
            try { return JsonSerializer.Deserialize<PlayerQueueSettings>(json, Json) ?? new PlayerQueueSettings(); }
            catch (JsonException) { return new PlayerQueueSettings(); }
        }

        public static string Serialize(PlayerQueueSettings s) => JsonSerializer.Serialize(s, Json);

        /// <summary>Deja cada número dentro de su rango. El máximo de la fila nunca pasa el del plan.</summary>
        public static PlayerQueueSettings Normalize(PlayerQueueSettings s, PlayerQueueTierLimits limits)
        {
            s.MaxSize = Math.Clamp(s.MaxSize, 1, limits.MaxQueueSize);
            s.WaitMatches = Math.Clamp(s.WaitMatches, 1, 20);
            s.GamesPerTurn = Math.Clamp(s.GamesPerTurn, 1, 20);
            s.ReadyTimeoutMinutes = Math.Clamp(s.ReadyTimeoutMinutes, 1, 30);
            s.MaxMissedCalls = Math.Clamp(s.MaxMissedCalls, 0, 10);
            s.ListCooldownSeconds = Math.Clamp(s.ListCooldownSeconds, 0, 300);
            s.ListMaxNames = Math.Clamp(s.ListMaxNames, 1, 30);
            if (Array.IndexOf(PlayerQueueChat.RoleOrder, s.JoinRole) < 0) s.JoinRole = "everyone";
            if (Array.IndexOf(PlayerQueueChat.RoleOrder, s.ManageRole) < 1) s.ManageRole = "moderator";
            if (s.KickFollowersMode is not ("open" or "known")) s.KickFollowersMode = "open";
            s.Commands = PlayerQueueChat.CleanCommands(s.Commands ?? new PlayerQueueCommandNames());
            s.Reward = PlayerQueueRewardSettings.Normalize(s.Reward ?? new PlayerQueueRewardSettings());
            s.Messages = (s.Messages ?? new()).Where(kv => PlayerQueueChat.MessageKeys.Contains(kv.Key))
                .ToDictionary(kv => kv.Key, kv => (kv.Value ?? "").Length > PlayerQueueChat.MaxMessageLength ? kv.Value![..PlayerQueueChat.MaxMessageLength] : kv.Value ?? "");
            return s;
        }
    }

    /// <summary>Nombres de los comandos (sin «!»). Cada uno admite alias; vacío = apagado.</summary>
    public sealed class PlayerQueueCommandNames
    {
        public List<string> Join { get; set; } = new() { "unirse", "cola" };
        public List<string> Leave { get; set; } = new() { "salir" };
        public List<string> List { get; set; } = new() { "lista" };
        public List<string> Ready { get; set; } = new() { "listo" };
        public List<string> Open { get; set; } = new() { "abrircola" };
        public List<string> Close { get; set; } = new() { "cerrarcola" };
        public List<string> Next { get; set; } = new() { "siguiente" };
        public List<string> Remove { get; set; } = new() { "sacar" };
        public List<string> Clear { get; set; } = new() { "vaciarcola" };
        public List<string> Mode { get; set; } = new() { "modo" };
    }

    /// <summary>La recompensa de puntos de canal que crea el bot (una en Twitch y otra en Kick, con los mismos datos).</summary>
    public sealed class PlayerQueueRewardSettings
    {
        /// <summary>Vacío = el texto por defecto en el idioma del canal.</summary>
        public string Title { get; set; } = "";
        public int Cost { get; set; } = 1000;
        /// <summary>Instrucción que ve quien canjea. Vacío = el texto por defecto.</summary>
        public string Prompt { get; set; } = "";
        /// <summary>Pide escribir el Riot ID / ID de juego y el rol al canjear.</summary>
        public bool RequireInput { get; set; } = true;
        public string Color { get; set; } = "#3B82F6";
        /// <summary>Con la cola cerrada la recompensa se pausa (Twitch) o se oculta (Kick no tiene pausa), para que nadie gaste puntos.</summary>
        public bool PauseWhenClosed { get; set; } = true;
        /// <summary>En qué plataformas crearla (si el canal está vinculado).</summary>
        public bool OnTwitch { get; set; } = true;
        public bool OnKick { get; set; } = true;
        /// <summary>Solo Twitch (Kick no tiene estas opciones). 0 = sin límite.</summary>
        public int GlobalCooldownSeconds { get; set; }
        public int MaxPerStream { get; set; }
        public int MaxPerUserPerStream { get; set; }

        public const int MaxTitle = 45;   // Twitch 45, Kick 50: el menor sirve para las dos
        public const int MaxPrompt = 200;

        public static PlayerQueueRewardSettings Normalize(PlayerQueueRewardSettings r)
        {
            r.Title = (r.Title ?? "").Trim();
            if (r.Title.Length > MaxTitle) r.Title = r.Title[..MaxTitle];
            r.Prompt = (r.Prompt ?? "").Trim();
            if (r.Prompt.Length > MaxPrompt) r.Prompt = r.Prompt[..MaxPrompt];
            r.Cost = Math.Clamp(r.Cost, 1, 10_000_000);
            if (!System.Text.RegularExpressions.Regex.IsMatch(r.Color ?? "", "^#[0-9A-Fa-f]{6}$")) r.Color = "#3B82F6";
            r.GlobalCooldownSeconds = Math.Clamp(r.GlobalCooldownSeconds, 0, 604800);
            r.MaxPerStream = Math.Clamp(r.MaxPerStream, 0, 100000);
            r.MaxPerUserPerStream = Math.Clamp(r.MaxPerUserPerStream, 0, 100000);
            return r;
        }
    }
}
