using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Decatron.Services.Promo
{
    /// <summary>
    /// Texto de la variable {{commands}} (etapa 2, F10; plan: .dev/plans/overlay-promo/PLAN.md §14.2 y §14.5). Se arma en el servidor con la lista de
    /// comandos del canal (la de la vista pública, <see cref="PublicCommandListService"/>):
    /// <list type="bullet">
    /// <item>«auto»: los primeros N (los fija el dueño) que puede usar cualquiera, sin los de la lista de exclusión del dueño ni alias de 1-2 letras.</item>
    /// <item>«pick»: los que eligió el streamer, en su orden (hasta <see cref="MaxPick"/>), solo si siguen activos en el canal.</item>
    /// </list>
    /// Los comandos por defecto del bot no traen permiso en la lista pública, por eso la exclusión del dueño es la que deja fuera Timer, moderación, etc.
    /// </summary>
    public static class PromoCommandsText
    {
        public const int MaxPick = 8;
        public const int MaxExcluded = 200;
        public const string Separator = " · ";
        public static readonly string[] Modes = { "auto", "pick" };

        public record Item(string Name, string? Restriction);

        /// <summary>Nombre comparable: sin «!», sin espacios a los lados y en minúsculas.</summary>
        public static string Key(string? name) => (name ?? "").Trim().TrimStart('!').Trim().ToLowerInvariant();

        /// <summary>true si cualquiera del chat puede usarlo (sin restricción o «all»). Los que piden sub, VIP, mod, Lead Moderator o streamer no salen en automático.</summary>
        public static bool ForEveryone(string? restriction) =>
            string.IsNullOrWhiteSpace(restriction) || restriction.Equals("all", StringComparison.OrdinalIgnoreCase) || restriction.Equals("everyone", StringComparison.OrdinalIgnoreCase);

        /// <summary>Lista JSON de nombres (lo ilegible = vacío). Normaliza, quita repetidos y conserva el orden.</summary>
        public static List<string> ParseList(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return new();
            try { return Clean(JsonSerializer.Deserialize<List<string>>(json) ?? new()); }
            catch (JsonException) { return new(); }
        }

        public static List<string> Clean(IEnumerable<string?> names) =>
            names.Select(Key).Where(n => n.Length is > 0 and <= 40 && !n.Any(char.IsWhiteSpace) && !n.Any(char.IsControl)).Distinct().ToList();

        public static string ToJson(IEnumerable<string> names) => JsonSerializer.Serialize(names.ToList());

        /// <summary>Los nombres que salen, en orden y como se escriben en el canal (sin «!»).</summary>
        public static List<string> Resolve(IEnumerable<Item> items, string? mode, IReadOnlyList<string> pick, IReadOnlyCollection<string> excluded, int autoCount)
        {
            // Una sola entrada por nombre (el canal puede tener el mismo nombre en dos categorías); gana la primera, como en la vista pública.
            var byKey = new Dictionary<string, Item>();
            foreach (var i in items) { var k = Key(i.Name); if (k.Length > 0 && !byKey.ContainsKey(k)) byKey[k] = i; }
            if (mode == "pick")
                return pick.Select(Key).Distinct().Where(byKey.ContainsKey).Take(MaxPick).Select(k => byKey[k].Name.Trim().TrimStart('!')).ToList();
            var ex = excluded.Select(Key).ToHashSet();
            return byKey.Where(kv => kv.Key.Length > 2 && !ex.Contains(kv.Key) && ForEveryone(kv.Value.Restriction))
                .Take(Math.Clamp(autoCount, 1, 10)).Select(kv => kv.Value.Name.Trim().TrimStart('!')).ToList();
        }

        public static string Build(IEnumerable<Item> items, string? mode, IReadOnlyList<string> pick, IReadOnlyCollection<string> excluded, int autoCount) =>
            string.Join(Separator, Resolve(items, mode, pick, excluded, autoCount).Select(n => "!" + n));

        /// <summary>Errores al guardar lo del streamer.</summary>
        public static List<string> ValidateChoice(string? mode, IReadOnlyCollection<string?>? pick)
        {
            var e = new List<string>();
            if (mode == null || !Modes.Contains(mode)) e.Add("commandsModeInvalid");
            if (pick != null && pick.Count > MaxPick) e.Add("commandsPickTooMany");
            if (pick != null && Clean(pick).Count != pick.Count(p => !string.IsNullOrWhiteSpace(p))) e.Add("commandsPickInvalid");
            return e;
        }

        /// <summary>Errores al guardar lo del dueño.</summary>
        public static List<string> ValidateOwner(int autoCount, IReadOnlyCollection<string?>? excluded)
        {
            var e = new List<string>();
            if (autoCount < 1 || autoCount > 10) e.Add("commandsAutoCountRange");
            if (excluded != null && excluded.Count > MaxExcluded) e.Add("commandsExcludedTooMany");
            return e;
        }
    }
}
