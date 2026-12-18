using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Decatron.Core.Models;

namespace Decatron.Services.PlayerQueue
{
    public enum QueueAction { Join, Leave, List, Ready, Open, Close, Next, Remove, Clear, Mode }

    /// <summary>Reglas puras del chat de la cola (F2): nombres de comandos, roles, textos con variables, !lista y choques de nombres.</summary>
    public static partial class PlayerQueueChat
    {
        /// <summary>Del menor al mayor. Lead Moderator va entre moderador y streamer.</summary>
        public static readonly string[] RoleOrder = { "everyone", "subscriber", "vip", "moderator", "lead_moderator", "broadcaster" };

        public const int MaxAliases = 5;
        public const int MaxCommandLength = 25;
        public const int MaxMessageLength = 400;
        public const int MaxChatLength = 480;

        /// <summary>Acciones que solo hace quien maneja la cola (rol de ManageRole).</summary>
        public static bool IsManage(QueueAction a) => a is QueueAction.Open or QueueAction.Close or QueueAction.Next or QueueAction.Remove or QueueAction.Clear or QueueAction.Mode;

        /// <summary>Mensajes del bot que el streamer puede editar (Resources/bot-messages → playerqueue).</summary>
        public static readonly string[] MessageKeys =
        {
            "joined", "updated", "position", "in_group", "closed", "full", "wait", "followers_only", "role_required", "points_only",
            "need_riot_id", "need_game_account", "need_riot_id_role", "need_game_account_role", "invalid_riot_id", "need_role", "invalid_role", "no_mode",
            "left", "not_in_queue", "called", "called_direct", "called_group", "called_group_direct", "ready_ok", "not_called", "missed", "expired",
            "list", "list_more", "list_empty", "opened", "already_open", "closed_now", "already_closed", "next_done", "next_none",
            "removed", "remove_usage", "remove_not_found", "cleared", "mode_set", "mode_usage", "mode_not_found", "no_permission", "points_refunded",
        };

        [GeneratedRegex(@"^[\p{L}\p{N}_]+$")]
        private static partial Regex CommandNameRegex();

        /// <summary>Un nombre de comando válido (sin «!»): letras, números o «_», hasta 25.</summary>
        public static string? CleanName(string? raw)
        {
            var n = (raw ?? "").Trim().TrimStart('!').ToLowerInvariant();
            return n.Length is >= 1 and <= MaxCommandLength && CommandNameRegex().IsMatch(n) ? n : null;
        }

        private static List<string> CleanList(List<string>? names)
            => (names ?? new()).Select(CleanName).Where(n => n != null).Select(n => n!).Distinct().Take(MaxAliases).ToList();

        public static PlayerQueueCommandNames CleanCommands(PlayerQueueCommandNames c) => new()
        {
            Join = CleanList(c.Join), Leave = CleanList(c.Leave), List = CleanList(c.List), Ready = CleanList(c.Ready),
            Open = CleanList(c.Open), Close = CleanList(c.Close), Next = CleanList(c.Next), Remove = CleanList(c.Remove),
            Clear = CleanList(c.Clear), Mode = CleanList(c.Mode),
        };

        public static IEnumerable<(QueueAction Action, List<string> Names)> All(PlayerQueueCommandNames c)
        {
            yield return (QueueAction.Join, c.Join);
            yield return (QueueAction.Leave, c.Leave);
            yield return (QueueAction.List, c.List);
            yield return (QueueAction.Ready, c.Ready);
            yield return (QueueAction.Open, c.Open);
            yield return (QueueAction.Close, c.Close);
            yield return (QueueAction.Next, c.Next);
            yield return (QueueAction.Remove, c.Remove);
            yield return (QueueAction.Clear, c.Clear);
            yield return (QueueAction.Mode, c.Mode);
        }

        /// <summary>Nombre escrito (sin «!») → acción. Si dos acciones comparten nombre gana la primera (el panel lo avisa).</summary>
        public static Dictionary<string, QueueAction> BuildMap(PlayerQueueCommandNames c)
        {
            var map = new Dictionary<string, QueueAction>(StringComparer.OrdinalIgnoreCase);
            foreach (var (action, names) in All(c))
                foreach (var n in names) map.TryAdd(n, action);
            return map;
        }

        /// <summary>Primer nombre de una acción con «!», para mostrarlo en los mensajes. Vacío si está apagada.</summary>
        public static string Display(List<string> names) => names.Count > 0 ? "!" + names[0] : "";

        /// <summary>0 todos, 1 sub, 2 vip, 3 mod, 4 lead mod, 5 streamer.</summary>
        public static int RoleLevel(CommandContext ctx) => ctx.IsBroadcaster ? 5 : ctx.IsLeadModerator ? 4 : ctx.IsModerator ? 3 : ctx.IsVip ? 2 : ctx.IsSubscriber ? 1 : 0;

        public static bool Reaches(int level, string requiredRole)
        {
            var need = Array.IndexOf(RoleOrder, requiredRole);
            return need <= 0 || level >= need;
        }

        /// <summary>Reemplaza {variables} y recorta al largo del chat. Texto vacío = no se manda nada.</summary>
        public static string Render(string template, IReadOnlyDictionary<string, string> vars)
        {
            if (string.IsNullOrWhiteSpace(template)) return "";
            var text = vars.Aggregate(template, (t, kv) => t.Replace("{" + kv.Key + "}", kv.Value));
            return text.Length > MaxChatLength ? text[..(MaxChatLength - 1)] + "…" : text;
        }

        /// <summary>«ana (mid)», o solo el nombre si no tiene rol. Nunca la cuenta de juego.</summary>
        public static string Name(PlayerQueueEntry e) => string.IsNullOrEmpty(e.Role) ? e.DisplayName : $"{e.DisplayName} ({e.Role})";

        /// <summary>«1. ana (mid), 2. beto… y 3 más».</summary>
        public static string FormatWaiting(IReadOnlyList<PlayerQueueEntry> waiting, int max, string moreTemplate)
        {
            var shown = waiting.Take(max).Select((e, i) => $"{i + 1}. {Name(e)}");
            var text = string.Join(", ", shown);
            var rest = waiting.Count - max;
            return rest > 0 ? text + moreTemplate.Replace("{count}", rest.ToString()) : text;
        }

        /// <summary>
        /// Choques de nombres: entre acciones de la cola, con los comandos del bot y con los comandos propios del streamer.
        /// Devuelve (nombre, con qué choca): «queue» si dos acciones de la cola lo usan, «bot» o «custom».
        /// </summary>
        public static List<(string Name, string With)> Conflicts(PlayerQueueCommandNames c, Func<string, bool> isBotCommand, IEnumerable<string> customCommands)
        {
            var custom = customCommands.Select(x => x.Trim().TrimStart('!').ToLowerInvariant()).ToHashSet();
            var seen = new HashSet<string>();
            var result = new List<(string, string)>();
            foreach (var (_, names) in All(c))
                foreach (var n in names)
                {
                    if (!seen.Add(n)) { result.Add((n, "queue")); continue; }
                    if (isBotCommand("!" + n)) result.Add((n, "bot"));
                    else if (custom.Contains(n)) result.Add((n, "custom"));
                }
            return result;
        }
    }
}
