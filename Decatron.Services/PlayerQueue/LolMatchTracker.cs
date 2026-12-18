using System;

namespace Decatron.Services.PlayerQueue
{
    /// <summary>
    /// Detecta el fin de una partida de LoL del streamer para avanzar la cola sola (F4). Reglas puras, sin red ni base:
    /// <list type="bullet">
    /// <item>Decatron Desktop (si está abierto con la misma cuenta): después de <c>ingame</c>, la fase <c>postgame</c> es fin al instante,
    /// y también <c>lobby</c>, <c>matchmaking</c> o <c>champselect</c> (el streamer saltó la pantalla de fin antes de que la cola la viera:
    /// la fase sale del cliente real de LoL, así que fuera de partida = la partida terminó). «none» no cuenta: también aparece si el Desktop
    /// se desconecta a mitad de partida, y entonces se sigue con la API de Riot.</item>
    /// <item>API de Riot (si no hay Desktop): fin = estaba en partida y llegan <see cref="EndReadings"/> lecturas seguidas de
    /// «no está en partida». Un error de la API (null) no cuenta ni borra lo anterior.</item>
    /// </list>
    /// Solo avanza una vez por partida, y no avanza si mientras se jugaba alguien ya la dio por terminada a mano
    /// (el contador de partidas de la cola cambió: !siguiente o el botón del panel).
    /// <see cref="MatchStartedAt"/> guarda cuándo empezó la partida: quien entró al grupo después no la suma (decidido 2026-12-17).
    /// </summary>
    public sealed class LolMatchTracker
    {
        public const int EndReadings = 2;
        public static readonly TimeSpan RiotEvery = TimeSpan.FromSeconds(60);

        public bool WasInGame { get; private set; }
        public int NotInGameReadings { get; private set; }
        public DateTime LastRiotPoll { get; private set; } = DateTime.MinValue;
        /// <summary>Contador de partidas de la cola cuando empezó el juego.</summary>
        public int StartCounter { get; private set; }
        /// <summary>Hora de inicio de la partida en curso o recién terminada (Riot da la real; si no, la primera vez que se la vio).</summary>
        public DateTime? MatchStartedAt { get; private set; }

        private void Started(int counter, DateTime at, DateTime? gameStartedAt = null)
        {
            if (!WasInGame) { StartCounter = counter; MatchStartedAt = gameStartedAt ?? at; }
            else if (gameStartedAt != null && (MatchStartedAt == null || gameStartedAt < MatchStartedAt)) MatchStartedAt = gameStartedAt;
            WasInGame = true; NotInGameReadings = 0;
        }
        private bool Ended(int counter) { WasInGame = false; NotInGameReadings = 0; return counter == StartCounter; }

        /// <summary>¿Toca preguntarle a Riot? (cada <see cref="RiotEvery"/>).</summary>
        public bool RiotDue(DateTime now) => now - LastRiotPoll >= RiotEvery;

        /// <summary>Fase del Desktop. Devuelve true si la partida terminó.</summary>
        public bool OnDesktopPhase(string? phase, int counter, DateTime now)
        {
            switch (phase)
            {
                case "ingame":
                    Started(counter, now); return false;
                case "postgame" or "lobby" or "matchmaking" or "champselect" when WasInGame:
                    return Ended(counter);
                default:
                    return false;
            }
        }

        /// <summary>Lectura de Riot: true = en partida, false = no, null = error. <paramref name="gameStartedAt"/> = inicio según Riot.
        /// Devuelve true si la partida terminó.</summary>
        public bool OnRiotReading(bool? inGame, DateTime now, int counter, DateTime? gameStartedAt = null)
        {
            LastRiotPoll = now;
            if (inGame == null) return false;
            if (inGame.Value) { Started(counter, now, gameStartedAt); return false; }
            if (!WasInGame) return false;
            NotInGameReadings++;
            return NotInGameReadings >= EndReadings && Ended(counter);
        }

        /// <summary>Se cerró la cola, terminó el stream o alguien avanzó a mano: empezar de cero.</summary>
        public void Reset() { WasInGame = false; NotInGameReadings = 0; }
    }
}
