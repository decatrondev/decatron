using System;
using System.Collections.Generic;
using System.Linq;
using Decatron.Core.Models;

namespace Decatron.Services.Series
{
    /// <summary>
    /// Datos en vivo de las pantallas de Minecraft: el servidor, la noticia, las reglas, las redes y los próximos eventos de la serie. Aquí salen ya escritos, salvo
    /// la hora de los eventos; el mod los pone en las partes que los piden (Live en game-look/core/…/Design.java, en el repositorio del launcher) y el panel los muestra igual
    /// (live y shown en series-extension/game/model.ts): si cambia uno, cambian los tres.
    /// </summary>
    public static class SeriesGameLive
    {
        public const string Server = "server", News = "news", Rules = "rules", Links = "links", Event = "event";
        /// <summary>Con el encabezado entran en un recuadro del mod.</summary>
        public const int MaxRules = SeriesGameLook.MaxItems - 1, MaxRule = 200, MaxBody = 160;
        /// <summary>Más de uno: con el juego abierto y sin conexión, al terminar el primero sigue el otro.</summary>
        public const int MaxEvents = 3;

        private static readonly Dictionary<string, string> Names = new()
        {
            ["twitch"] = "Twitch", ["kick"] = "Kick", ["youtube"] = "YouTube", ["discord"] = "Discord", ["tiktok"] = "TikTok", ["instagram"] = "Instagram", ["x"] = "X", ["web"] = "Web",
        };

        /// <summary>El dato en vivo que puede mostrar cada tipo de parte, o null si no es uno suyo.</summary>
        public static string? Bind(string type, string? bind) => (type, bind) is ("text", Server) or ("panel", News) or ("panel", Rules) or ("panel", Event) or ("social", Links) ? bind : null;

        /// <summary>Solo lo que hay: sin noticias, sin reglas, sin redes, sin eventos o sin puerta instalada, ese dato no va.</summary>
        public static Dictionary<string, List<GameLookItem>> Read(GameSeries s, GameSeriesGate? gate, GameSeriesNews? news, DateTime now, IEnumerable<EventDate>? events = null)
        {
            var all = new Dictionary<string, List<GameLookItem>>();
            if (gate?.LastSeenAt != null)
            {
                var n = gate.Online;
                all[Server] = new()
                {
                    !SeriesGate.IsConnected(gate, now) ? Say("El servidor no responde", "The server is not responding")
                    : n > 0 ? Say($"Servidor encendido. {n} jugando", $"Server online. {n} playing") : Say("Servidor encendido", "Server online"),
                };
            }
            if (news != null) all[News] = new[] { news.Title, Cut(news.Body, MaxBody) }.Where(x => x.Length > 0).Select(x => Say(x, x)).ToList();
            var rules = s.Rules.Split('\n').Select(x => Cut(x.Trim(), MaxRule)).Where(x => x.Length > 0).Take(MaxRules).Select(x => Say(x, x)).ToList();
            if (rules.Count > 0) all[Rules] = rules;
            var links = SeriesLook.Read(s.Links).Select(l => { var i = Say(Names[l.Kind], Names[l.Kind]); i.Url = l.Url; return i; }).ToList();
            if (links.Count > 0) all[Links] = links;
            var next = (events ?? Enumerable.Empty<EventDate>()).Where(e => !e.Canceled).Take(MaxEvents).Select(e =>
            {
                var i = Say(e.Title, e.Title);
                (i.At, i.End) = (Iso(e.StartsAt), Iso(e.EndsAt ?? e.StartsAt + SeriesEvents.NoDuration));
                return i;
            }).ToList();
            if (next.Count > 0) all[Event] = next;
            return all;
        }

        /// <summary>
        /// Para los launchers que no conocen los datos en vivo: el diseño con lo de ahora ya puesto. Sin el servidor, que con el juego abierto quedaría viejo.
        /// </summary>
        public static GameLookDesign Fill(GameLookDesign d, IReadOnlyDictionary<string, List<GameLookItem>> live)
        {
            foreach (var screen in d.Screens!.Values)
                screen!.Parts = screen.Parts!.Where(p => Fill(p!, live)).ToList();
            return d;
        }

        /// <summary>Para los launchers anteriores al 0.2.19, cuyo mod no conoce los eventos: el recuadro saldría vacío.</summary>
        public static GameLookDesign WithoutEvents(GameLookDesign d)
        {
            foreach (var screen in d.Screens!.Values) screen!.Parts!.RemoveAll(p => p!.Bind == Event);
            return d;
        }

        private static bool Fill(GameLookPart p, IReadOnlyDictionary<string, List<GameLookItem>> live)
        {
            if (Bind(p.Type, p.Bind) is not { } bind) return true;
            p.Bind = null;
            if (bind == Server) return p.Text?.Count > 0;
            // La hora depende del equipo de cada persona: no se puede dejar escrita
            if (bind == Event) return false;
            if (!live.TryGetValue(bind, out var lines)) return false;
            p.Items = bind == Links ? lines.ToList<GameLookItem?>() : Lines(p.Items ?? new(), lines);
            return true;
        }

        /// <summary>El encabezado del recuadro y, debajo, cada dato con el estilo del renglón que ocupa; si hay más datos que renglones, el del último.</summary>
        private static List<GameLookItem?> Lines(List<GameLookItem?> own, List<GameLookItem> lines)
        {
            var all = own.Take(1).Where(i => i!.Text?.Count > 0).ToList();
            all.AddRange(lines.Select((l, i) =>
            {
                var like = own.Count == 0 ? null : own[Math.Min(i + 1, own.Count - 1)];
                return (GameLookItem?)new GameLookItem { Text = l.Text, Size = like?.Size, Color = like?.Color, Bold = like?.Bold };
            }));
            return all;
        }

        private static string Iso(DateTime utc) => utc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);

        private static GameLookItem Say(string es, string en) => new() { Text = new() { ["es"] = es, ["en"] = en } };

        private static string Cut(string s, int max)
        {
            if (s.Length <= max) return s;
            var end = max - 1;
            if (char.IsHighSurrogate(s[end - 1])) end--;
            return s[..end].TrimEnd() + "…";
        }
    }
}
