using System;
using System.Collections.Generic;
using System.Linq;
using Decatron.Core.Models;

namespace Decatron.Services.PlayerQueue
{
    public static class QueueStatus
    {
        public const string Waiting = "waiting";
        public const string Called = "called";
        public const string Playing = "playing";
        public const string Done = "done";
        public const string Left = "left";
        public const string Removed = "removed";
        public const string Expired = "expired";
        public const string Cleared = "cleared";
        /// <summary>Canje de puntos que no pudo entrar: solo existe para devolver los puntos.</summary>
        public const string Rejected = "rejected";

        public static readonly string[] Active = { Waiting, Called, Playing };
        public static bool IsActive(string s) => s is Waiting or Called or Playing;
        /// <summary>El grupo que está jugando (o al que ya llamaron).</summary>
        public static bool InGroup(string s) => s is Called or Playing;
    }

    public static class RedemptionStates
    {
        public const string Pending = "pending";
        /// <summary>Jugó: hay que marcar el canje como cumplido (F3).</summary>
        public const string Fulfill = "fulfill";
        /// <summary>No jugó: hay que devolver los puntos (F3).</summary>
        public const string Refund = "refund";
        public const string Fulfilled = "fulfilled";
        public const string Refunded = "refunded";
        public const string Failed = "failed";
    }

    public sealed record ModeTemplate(string Key, string Name, short Slots, bool UsesRoles, bool AsksGameAccount);

    /// <summary>Reglas puras de la cola (sin base de datos): plantillas, roles, Riot ID, argumentos de !unirse, orden, a quién llamar y espera tras jugar.</summary>
    public static class PlayerQueueRules
    {
        public const string GameLol = "lol";
        public const string GameOther = "other";

        /// <summary>¿El fin de una partida le cuenta a quien está jugando? Sin hora de inicio (avance a mano) cuenta para todos;
        /// con ella, solo para quien ya estaba en el grupo cuando empezó la partida.</summary>
        public static bool CountsForMatch(DateTime? joinedGroupAt, DateTime? matchStartedAt)
            => matchStartedAt == null || joinedGroupAt == null || joinedGroupAt.Value <= matchStartedAt.Value;

        public const int MaxModeSlots = 50;
        public const int MaxModeRoles = 10;
        public const int MaxNameLength = 50;
        public const int MaxRoleLength = 30;
        public const int MaxGameAccountLength = 100;

        public static readonly string[] LolRoles = { "top", "jungle", "mid", "adc", "support" };

        /// <summary>Plantillas de LoL que se siembran en cada canal (PLAN §1). Cupos = espectadores por partida.</summary>
        public static readonly ModeTemplate[] LolTemplates =
        {
            new("soloq", "SoloQ / Dúo", 1, true, true),
            new("flex", "Flex", 4, true, true),
            new("normal", "Normal", 4, true, true),
            new("aram", "ARAM", 4, false, true),
            new("custom5v5", "Personalizada 5v5", 9, false, true),
            new("arena", "Arena", 1, false, true),
            new("clash", "Clash", 4, true, true),
            new("urf", "URF", 4, false, true),
        };

        private static readonly Dictionary<string, string> LolRoleAliases = new(StringComparer.OrdinalIgnoreCase)
        {
            ["top"] = "top", ["toplane"] = "top", ["superior"] = "top",
            ["jungle"] = "jungle", ["jungla"] = "jungle", ["jg"] = "jungle", ["jung"] = "jungle", ["jgl"] = "jungle", ["jungler"] = "jungle",
            ["mid"] = "mid", ["middle"] = "mid", ["medio"] = "mid", ["midlane"] = "mid",
            ["adc"] = "adc", ["bot"] = "adc", ["ad"] = "adc", ["carry"] = "adc", ["tirador"] = "adc", ["botlane"] = "adc",
            ["support"] = "support", ["sup"] = "support", ["supp"] = "support", ["soporte"] = "support", ["apoyo"] = "support",
        };

        /// <summary>Rol escrito por el espectador → rol del modo, o null si no es ninguno. En LoL acepta sinónimos (jg, jungla, sup...).</summary>
        public static string? NormalizeRole(string? input, string game, IReadOnlyList<string> modeRoles)
        {
            if (string.IsNullOrWhiteSpace(input) || modeRoles.Count == 0) return null;
            var w = input.Trim();
            if (game == GameLol && LolRoleAliases.TryGetValue(w, out var canonical))
                return modeRoles.FirstOrDefault(r => string.Equals(r, canonical, StringComparison.OrdinalIgnoreCase));
            return modeRoles.FirstOrDefault(r => string.Equals(r, w, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Riot ID: nombre de 3 a 16 caracteres, «#» y etiqueta de 2 a 5 letras o números.</summary>
        public static bool IsValidRiotId(string? s)
        {
            if (string.IsNullOrWhiteSpace(s)) return false;
            var i = s.LastIndexOf('#');
            if (i <= 0 || i == s.Length - 1) return false;
            var name = s[..i].Trim();
            var tag = s[(i + 1)..].Trim();
            return name.Length is >= 3 and <= 16 && !name.Contains('#')
                && tag.Length is >= 2 and <= 5 && tag.All(char.IsLetterOrDigit);
        }

        /// <summary>Limpia el Riot ID (espacios alrededor del #).</summary>
        public static string CleanRiotId(string s)
        {
            var i = s.LastIndexOf('#');
            return $"{s[..i].Trim()}#{s[(i + 1)..].Trim()}";
        }

        public sealed record JoinArgs(string? GameAccount, string? Role, string? UnknownWord);

        /// <summary>
        /// Argumentos de !unirse: «Nombre con espacios#TAG mid», «mid», «Nombre#TAG», «Steve constructor».
        /// El rol puede ir al final o al principio («mid Nombre#TAG»); el resto es la cuenta de juego.
        /// En LoL una palabra sola sin «#» que no es rol se devuelve como UnknownWord (rol mal escrito).
        /// </summary>
        public static JoinArgs ParseJoinArgs(string? args, string game, IReadOnlyList<string> modeRoles, bool usesRoles)
        {
            var tokens = (args ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
            if (tokens.Count == 0) return new JoinArgs(null, null, null);

            string? role = null;
            if (usesRoles)
            {
                role = NormalizeRole(tokens[^1], game, modeRoles);
                if (role != null) tokens.RemoveAt(tokens.Count - 1);
                else if (tokens.Count > 1 && NormalizeRole(tokens[0], game, modeRoles) is { } first)
                {
                    role = first;
                    tokens.RemoveAt(0);
                }
            }
            // En un modo de LoL sin roles (ARAM, Arena...), «!unirse mid» no es un error: el rol se ignora (al final o al principio).
            else if (game == GameLol)
            {
                if (LolRoleAliases.ContainsKey(tokens[^1])) tokens.RemoveAt(tokens.Count - 1);
                else if (tokens.Count > 1 && LolRoleAliases.ContainsKey(tokens[0])) tokens.RemoveAt(0);
            }
            if (tokens.Count == 0) return new JoinArgs(null, role, null);

            // LoL: lo que viene después del Riot ID solo puede ser el rol; si no lo es, es un rol mal escrito.
            if (game == GameLol)
            {
                var hash = tokens.FindIndex(t => t.Contains('#'));
                if (hash >= 0 && hash < tokens.Count - 1) return new JoinArgs(null, role, string.Join(' ', tokens.Skip(hash + 1)));
            }

            var rest = string.Join(' ', tokens);
            if (game == GameLol && !rest.Contains('#') && tokens.Count == 1)
                return new JoinArgs(null, role, rest);
            return new JoinArgs(rest.Length > MaxGameAccountLength ? rest[..MaxGameAccountLength] : rest, role, null);
        }

        /// <summary>La fila en orden (sort_key, luego llegada).</summary>
        public static List<PlayerQueueEntry> Ordered(IEnumerable<PlayerQueueEntry> waiting)
            => waiting.Where(e => e.Status == QueueStatus.Waiting).OrderBy(e => e.SortKey).ThenBy(e => e.JoinedAt).ThenBy(e => e.Id).ToList();

        /// <summary>Dónde entra alguien nuevo: con prioridad, detrás del último con prioridad; sin prioridad, al final.</summary>
        public static int InsertIndex(IReadOnlyList<PlayerQueueEntry> ordered, bool prioritized)
        {
            if (!prioritized) return ordered.Count;
            var lastPrio = -1;
            for (var i = 0; i < ordered.Count; i++) if (ordered[i].Prioritized) lastPrio = i;
            return lastPrio + 1;
        }

        /// <summary>
        /// A quién llamar para el siguiente cupo. Con roles faltantes marcados, el primero de la fila que tenga uno de ellos;
        /// si nadie lo tiene: estricto = nadie, si no = el primero de la fila.
        /// </summary>
        public static PlayerQueueEntry? PickNext(IReadOnlyList<PlayerQueueEntry> ordered, IReadOnlyCollection<string> missingRoles, bool usesRoles, bool strict)
        {
            if (ordered.Count == 0) return null;
            if (usesRoles && missingRoles.Count > 0)
            {
                var match = ordered.FirstOrDefault(e => e.Role != null && missingRoles.Contains(e.Role, StringComparer.OrdinalIgnoreCase));
                if (match != null) return match;
                if (strict) return null;
            }
            return ordered[0];
        }

        /// <summary>Partidas que le faltan esperar a quien ya jugó (0 = puede entrar).</summary>
        public static int WaitMatchesLeft(int matchCounter, int? lastPlayedMatch, PlayerQueueSettings s)
        {
            if (!s.WaitAfterPlayEnabled || lastPlayedMatch == null) return 0;
            var since = matchCounter - lastPlayedMatch.Value;
            return Math.Max(0, s.WaitMatches - since);
        }

        /// <summary>Al cerrar una entrada con canje pendiente: jugó = cumplir, no jugó = devolver puntos.</summary>
        public static string? RedemptionOutcome(PlayerQueueEntry e)
        {
            if (e.RedemptionId == null || e.RedemptionState != RedemptionStates.Pending) return e.RedemptionState;
            return e.GamesThisTurn > 0 ? RedemptionStates.Fulfill : RedemptionStates.Refund;
        }

        /// <summary>Limpia la lista de roles de un modo (sin vacíos, sin repetidos, con tope).</summary>
        public static List<string> CleanRoles(IEnumerable<string>? roles)
            => (roles ?? Enumerable.Empty<string>())
                .Select(r => (r ?? "").Trim())
                .Where(r => r.Length > 0 && !r.Contains(' '))
                .Select(r => r.Length > MaxRoleLength ? r[..MaxRoleLength] : r)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(MaxModeRoles)
                .ToList();
    }
}
