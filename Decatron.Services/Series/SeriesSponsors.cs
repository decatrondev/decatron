using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Decatron.Services.Series
{
    /// <summary>Un patrocinador: nombre obligatorio, página y logo opcionales. Solo salen en el launcher, nunca dentro de Minecraft.</summary>
    public sealed class SeriesSponsor
    {
        public string Name { get; set; } = "";
        public string Url { get; set; } = "";
        public string? Logo { get; set; }
    }

    /// <summary>Reglas puras de los patrocinadores de una serie. El orden es el que puso el streamer; la cantidad depende del plan.</summary>
    public static class SeriesSponsors
    {
        public const int MaxName = 60;
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        /// <summary>Limpios, sin las filas vacías. ok = false si a alguno le falta el nombre o su página no sirve. Un logo que no es de esta serie se quita.</summary>
        public static List<SeriesSponsor> Clean(IEnumerable<SeriesSponsor?>? list, long seriesId, out bool ok)
        {
            ok = true;
            var result = new List<SeriesSponsor>();
            foreach (var s in list ?? Enumerable.Empty<SeriesSponsor?>())
            {
                if (s == null) continue;
                var name = SeriesRules.CleanLine(s.Name, MaxName);
                var raw = (s.Url ?? "").Trim();
                var logo = SeriesLook.OwnAsset(s.Logo, seriesId, "sponsor");
                if (name.Length == 0 && raw.Length == 0 && logo == null) continue;
                var url = raw.Length == 0 ? "" : SeriesLook.Link("web", raw);
                if (name.Length == 0 || url == null) { ok = false; continue; }
                result.Add(new SeriesSponsor { Name = name, Url = url, Logo = logo });
            }
            return result;
        }

        public static List<SeriesSponsor> Read(string? json, long seriesId)
        {
            try { return Clean(string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<List<SeriesSponsor?>>(json, Json), seriesId, out _); }
            catch (JsonException) { return new(); }
        }

        public static string? Write(List<SeriesSponsor> list) => list.Count == 0 ? null : JsonSerializer.Serialize(list, Json);

        /// <summary>¿Pasa del límite? Quien bajó de plan conserva los que tenía, pero no puede agregar.</summary>
        public static bool Over(int next, int before, SeriesTierLimits limits) => next > limits.MaxSponsors && next > before;

        public static IReadOnlySet<string> Files(IEnumerable<SeriesSponsor> list) => list.Where(s => s.Logo != null).Select(s => s.Logo!.Split('/')[^1]).ToHashSet();
    }
}
