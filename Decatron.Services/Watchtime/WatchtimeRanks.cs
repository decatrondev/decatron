using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Decatron.Services.Watchtime
{
    /// <summary>Rangos por horas con nombres del canal. El de una persona sale de su tiempo histórico. Sin base ni red.</summary>
    public static class WatchtimeRanks
    {
        public const int MaxCount = 20, MaxHours = 100_000, MaxName = 30;

        /// <summary>Variables de los mensajes; la segunda es la misma en inglés.</summary>
        private static readonly string[] Variables = { "{rango}", "{rank}" };

        public sealed record Rank(int Hours, string Name);

        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        public static List<Rank> Defaults(string? lang)
        {
            var names = lang == "en"
                ? new[] { "Newcomer", "Regular", "Loyal", "Veteran", "Elite", "Legend" }
                : new[] { "Nuevo", "Habitual", "Fiel", "Veterano", "Élite", "Leyenda" };
            var hours = new[] { 0, 10, 50, 100, 500, 1000 };
            return hours.Select((h, i) => new Rank(h, names[i])).ToList();
        }

        /// <summary>Vacío o ilegible = los de Decatron; "[]" = ninguno.</summary>
        public static List<Rank> Parse(string? json, string? lang)
        {
            if (!string.IsNullOrWhiteSpace(json))
            {
                try { if (JsonSerializer.Deserialize<List<Rank>>(json, Json) is { } list) return Clean(list); }
                catch (JsonException) { /* los de Decatron */ }
            }
            return Defaults(lang);
        }

        public static string Serialize(IEnumerable<Rank> list) => JsonSerializer.Serialize(Clean(list), Json);

        private static List<Rank> Clean(IEnumerable<Rank> list) => list
            .Where(r => r is { Hours: >= 0 and <= MaxHours } && !string.IsNullOrWhiteSpace(r.Name) && r.Name.Trim().Length <= MaxName)
            .GroupBy(r => r.Hours).Select(g => new Rank(g.Key, g.Last().Name.Trim()))
            .OrderBy(r => r.Hours).Take(MaxCount).ToList();

        /// <summary>El rango más alto alcanzado, o null si no llega a ninguno. La lista va de menor a mayor.</summary>
        public static string? For(IReadOnlyList<Rank>? ranks, long totalSeconds)
            => ranks?.LastOrDefault(r => totalSeconds >= r.Hours * 3600L)?.Name;

        /// <summary>Pone el rango en el mensaje. Sin rango no quedan paréntesis ni corchetes vacíos.</summary>
        public static string Fill(string template, string? rank)
        {
            foreach (var v in Variables)
                template = string.IsNullOrEmpty(rank)
                    ? template.Replace($"({v})", "").Replace($"[{v}]", "").Replace(v, "")
                    : template.Replace(v, rank);
            return template;
        }
    }
}
