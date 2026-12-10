using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Decatron.Services.Watchtime
{
    /// <summary>Hitos de horas que se avisan en el chat: lista del canal, repetición después del último y texto. Sin base ni red.</summary>
    public static class WatchtimeMilestones
    {
        public const int MaxCount = 50, MaxHours = 100_000;
        /// <summary>Avisos por canal y tick; el resto espera al siguiente.</summary>
        public const int PerTick = 3;

        /// <summary>Message vacío = el texto general del canal.</summary>
        public sealed record Milestone(int Hours, string Message);

        public static readonly int[] DefaultHours = { 10, 50, 100, 250, 500, 1000, 1500, 2000, 3000, 5000 };

        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        /// <summary>Vacío o ilegible = la lista de Decatron; "[]" = ninguno propio (solo la repetición).</summary>
        public static List<Milestone> Parse(string? json)
        {
            if (!string.IsNullOrWhiteSpace(json))
            {
                try { if (JsonSerializer.Deserialize<List<Milestone>>(json, Json) is { } list) return Clean(list); }
                catch (JsonException) { /* la de Decatron */ }
            }
            return DefaultHours.Select(h => new Milestone(h, "")).ToList();
        }

        public static string Serialize(IEnumerable<Milestone> list) => JsonSerializer.Serialize(Clean(list), Json);

        private static List<Milestone> Clean(IEnumerable<Milestone> list) => list
            .Where(m => m is { Hours: >= 1 and <= MaxHours })
            .GroupBy(m => m.Hours).Select(g => new Milestone(g.Key, g.Last().Message?.Trim() ?? ""))
            .OrderBy(m => m.Hours).Take(MaxCount).ToList();

        /// <summary>El hito más alto que se cruza al pasar de <paramref name="before"/> a <paramref name="after"/> segundos, o null.</summary>
        public static Milestone? Crossed(long before, long after, IReadOnlyList<Milestone> list, int everyHours)
        {
            if (after <= before) return null;
            var last = list.Count > 0 ? list[^1].Hours : 0;
            if (everyHours > 0)
            {
                // Múltiplos de everyHours por encima del último de la lista
                var hours = after / 3600 / everyHours * everyHours;
                if (hours > last && hours <= int.MaxValue && before < hours * 3600) return new Milestone((int)hours, "");
            }
            for (var i = list.Count - 1; i >= 0; i--)
                if (before < list[i].Hours * 3600L && after >= list[i].Hours * 3600L) return list[i];
            return null;
        }

        public static string DefaultMessage(string? lang) => lang == "en"
            ? "🎉 @{user} has reached {milestone} watching the channel!"
            : "🎉 ¡@{user} llegó a {milestone} viendo el canal!";

        /// <summary>El texto del hito, si no el general del canal, si no el de Decatron.</summary>
        public static string Template(Milestone milestone, string? general, string? lang)
            => !string.IsNullOrWhiteSpace(milestone.Message) ? milestone.Message
                : !string.IsNullOrWhiteSpace(general) ? general : DefaultMessage(lang);

        public static string Text(string template, Milestone milestone, string user, long totalSeconds, int? position, string? format, string? lang)
            => WatchtimeText.Apply(template.Replace("{milestone}", WatchtimeText.FormatDuration(milestone.Hours * 3600L, "hours_minutes", lang)),
                user, totalSeconds, 0, position, null, format, lang);
    }
}
