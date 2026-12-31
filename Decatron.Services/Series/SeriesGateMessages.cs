using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Decatron.Services.Series
{
    /// <summary>
    /// Lo que lee quien no puede entrar al servidor, escrito por el streamer (game_series.gate_messages). Vacío = el texto de fábrica, que lo pone
    /// el complemento en el idioma del servidor. Colores con «&amp;» y datos entre llaves: {serie}, {canal}, {codigo}, {launcher} y {jugador}.
    /// </summary>
    public sealed class SeriesGateMessages
    {
        /// <summary>Está aceptado, pero no entró con «Jugar».</summary>
        public string NoPass { get; set; } = "";
        /// <summary>No está en la serie.</summary>
        public string NotMember { get; set; } = "";
        /// <summary>La serie está en borrador o terminada.</summary>
        public string Inactive { get; set; } = "";
        /// <summary>Lo expulsaron mientras jugaba.</summary>
        public string Removed { get; set; } = "";

        public const int MaxLength = 400, MaxLines = 8;
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
        private static readonly Regex CodeRx = new("&([0-9a-fk-or])", RegexOptions.Compiled);
        private static readonly Regex TokenRx = new(@"\{(\w+)\}", RegexOptions.Compiled);

        /// <summary>null = todo de fábrica.</summary>
        public static string? Write(SeriesGateMessages? m)
        {
            var c = Clean(m);
            return c.NoPass + c.NotMember + c.Inactive + c.Removed == "" ? null : JsonSerializer.Serialize(c, Json);
        }

        public static SeriesGateMessages Read(string? json)
        {
            try { return Clean(string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<SeriesGateMessages>(json, Json)); }
            catch (JsonException) { return new(); }
        }

        private static SeriesGateMessages Clean(SeriesGateMessages? m) => new() { NoPass = Text(m?.NoPass), NotMember = Text(m?.NotMember), Inactive = Text(m?.Inactive), Removed = Text(m?.Removed) };

        private static string Text(string? s)
        {
            // «§» es el signo que usa Minecraft por dentro: se guarda como «&», que se puede escribir
            var lines = SeriesRules.CleanText(s?.Replace('§', '&'), MaxLength).Split('\n');
            return string.Join('\n', lines.Take(MaxLines)).TrimEnd();
        }

        /// <summary>
        /// Los textos propios, listos para el complemento (él pone el jugador, el nombre del launcher y los textos que falten). Los datos no traen colores: un nombre con «&amp;» se ve tal cual.
        /// null si no hay ninguno.
        /// </summary>
        public static Dictionary<string, string>? ForGate(string? json, string series, string channel, string code)
        {
            var m = Read(json);
            var data = new Dictionary<string, string>
            {
                ["serie"] = series, ["series"] = series, ["canal"] = channel, ["channel"] = channel, ["codigo"] = code, ["code"] = code, ["launcher"] = "{launcher}",
                ["jugador"] = "{player}", ["player"] = "{player}",
            };
            string Ready(string s) => TokenRx.Replace(Colors(s), t => data.TryGetValue(t.Groups[1].Value.ToLowerInvariant(), out var v) ? v.Replace("§", "") : t.Value);
            var all = new Dictionary<string, string> { ["noPass"] = m.NoPass, ["notMember"] = m.NotMember, ["inactive"] = m.Inactive, ["removed"] = m.Removed };
            var own = all.Where(x => x.Value.Length > 0).ToDictionary(x => x.Key, x => Ready(x.Value));
            return own.Count == 0 ? null : own;
        }

        /// <summary>«&amp;a» → «§a». El color sigue en la línea siguiente, así que se repite al empezarla: no depende de cómo la corte el juego.</summary>
        private static string Colors(string s)
        {
            var active = "";
            var outText = new StringBuilder();
            foreach (var line in s.Split('\n'))
            {
                if (outText.Length > 0) outText.Append('\n');
                outText.Append(active);
                outText.Append(CodeRx.Replace(line, x =>
                {
                    var c = x.Groups[1].Value[0];
                    // Un color o «r» borra negrita y demás, como en el juego
                    active = c == 'r' ? "" : c is >= 'k' and <= 'o' ? active + "§" + c : "§" + c;
                    return "§" + c;
                }));
            }
            return outText.ToString();
        }
    }
}
