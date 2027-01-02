using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Decatron.Services.Series
{
    public sealed class GameLookLayer
    {
        public string Src { get; set; } = "";
        public double X { get; set; }
        public double Y { get; set; }
        public double W { get; set; } = SeriesGameLook.Width;
        public double H { get; set; } = SeriesGameLook.Height;
        /// <summary>Cuánto se mueve con el ratón, en puntos del lienzo.</summary>
        public double Depth { get; set; }
    }

    public sealed class GameLookBackground
    {
        public string? Color { get; set; }
        /// <summary>null en una pantalla = el fondo común.</summary>
        public List<GameLookLayer?>? Layers { get; set; }
        public double? Shade { get; set; }
        public string? Move { get; set; }
        public string? Particles { get; set; }
    }

    public sealed class GameLookItem
    {
        public Dictionary<string, string?>? Text { get; set; }
        public double? Size { get; set; }
        public string? Color { get; set; }
        public bool? Bold { get; set; }
        public string? Url { get; set; }
        /// <summary>Solo en el próximo evento (SeriesGameLive): cuándo empieza y termina, en UTC. El mod escribe la hora del equipo de cada persona.</summary>
        public string? At { get; set; }
        public string? End { get; set; }
    }

    public sealed class GameLookPart
    {
        public string Id { get; set; } = "";
        public string Type { get; set; } = "";
        public bool? On { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double W { get; set; }
        public double H { get; set; }
        public string? Anim { get; set; }
        /// <summary>Por idioma: es y en.</summary>
        public Dictionary<string, string?>? Text { get; set; }
        /// <summary>Dato que pone el juego (status, reason o version) o la serie, en vivo (SeriesGameLive).</summary>
        public string? Bind { get; set; }
        public string? Act { get; set; }
        public string? Font { get; set; }
        public bool? Bold { get; set; }
        public double? Size { get; set; }
        public string? Color { get; set; }
        public string? Align { get; set; }
        public bool? Shadow { get; set; }
        public string? Fill { get; set; }
        public string? Line { get; set; }
        public double? Radius { get; set; }
        public string? Style { get; set; }
        public string? Src { get; set; }
        public int? Frames { get; set; }
        public int? Columns { get; set; }
        public int? FrameMs { get; set; }
        public List<GameLookItem?>? Items { get; set; }
    }

    public sealed class GameLookScreen
    {
        public GameLookBackground? Background { get; set; }
        /// <summary>De atrás hacia delante.</summary>
        public List<GameLookPart?>? Parts { get; set; }
    }

    /// <summary>La canción de la serie: suena en las pantallas elegidas y calla al entrar al mundo.</summary>
    public sealed class GameLookMusic
    {
        public string Src { get; set; } = "";
        /// <summary>El nombre del archivo que subió el streamer, solo para el panel.</summary>
        public string? Name { get; set; }
        public int? Seconds { get; set; }
        /// <summary>De 5 a 100; encima va el volumen de Minecraft de cada jugador.</summary>
        public double? Volume { get; set; }
        public List<string>? Screens { get; set; }
    }

    public sealed class GameLookDesign
    {
        public int V { get; set; }
        /// <summary>Interruptor del panel: apagado, Minecraft se ve normal y el diseño se conserva.</summary>
        public bool Enabled { get; set; } = true;
        public GameLookMusic? Music { get; set; }
        public GameLookBackground? Background { get; set; }
        public Dictionary<string, GameLookScreen?>? Screens { get; set; }
    }

    /// <summary>
    /// Reglas puras del diseño de las pantallas de Minecraft de una serie. Es el mismo formato que lee el mod (game-look/core/…/Design.java
    /// en el repositorio del launcher): si cambia uno, cambia el otro. Solo son datos; lo que no sirve toma el valor de siempre.
    /// </summary>
    public static class SeriesGameLook
    {
        public const int Width = 1920, Height = 1080, MaxJson = 128 * 1024, MaxParts = 60, MaxLayers = 6, MaxItems = 12, MaxText = 400;
        /// <summary>Archivos subidos por serie, contando los que todavía no se guardaron.</summary>
        public const int MaxFiles = 60;
        /// <summary>Canciones por serie, contando las que todavía no se guardaron o se cambiaron hoy.</summary>
        public const int MaxSongs = 5;
        /// <summary>Dónde puede sonar. En la carga no: Minecraft enciende el sonido al terminarla.</summary>
        public static readonly string[] MusicScreens = { "connecting", "menu", "disconnected", "pause" };
        /// <summary>Memoria de las imágenes de una pantalla dentro del juego.</summary>
        public const long MaxScreenBytes = 64L * 1024 * 1024;
        /// <summary>Plantillas propias por canal, igual en todos los planes.</summary>
        public const int MaxTemplates = 20;
        public const string Logo = "logo.png";

        public static readonly string[] Screens = { "loading", "connecting", "menu", "pause", "disconnected" };
        /// <summary>Lo que hace cada botón, por pantalla. Uno de cada uno.</summary>
        public static readonly IReadOnlyDictionary<string, string[]> Acts = new Dictionary<string, string[]>
        {
            ["loading"] = Array.Empty<string>(),
            ["connecting"] = new[] { "cancel" },
            ["menu"] = new[] { "play", "singleplayer", "multiplayer", "online", "options", "quit", "music" },
            ["pause"] = new[] { "resume", "advancements", "stats", "options", "disconnect" },
            ["disconnected"] = new[] { "reconnect", "back" },
        };
        /// <summary>Se mueven y cambian de estilo, pero no se ocultan: el juego las necesita.</summary>
        private static readonly string[] Fixed = { "mojang", "bar", "status", "reason", "version", "cancel", "options", "quit", "disconnect", "back", "music" };

        private static readonly Regex HexRx = new("^#[0-9a-fA-F]{6}$", RegexOptions.Compiled);
        private static readonly Regex FontRx = new("^[A-Za-z0-9 ]{1,40}$", RegexOptions.Compiled);
        private static readonly Regex IdRx = new("^[a-z0-9]{1,16}$", RegexOptions.Compiled);
        private static readonly Regex UploadRx = new("^game-[0-9a-f]{32}\\.png$", RegexOptions.Compiled);
        private static readonly Regex SongRx = new("^game-[0-9a-f]{32}\\.ogg$", RegexOptions.Compiled);
        // Los paisajes de las plantillas: ClientApp/public/series-templates
        private static readonly Regex BuiltInRx = new("^(cine|aventura|terror)-bg[0-3]\\.png$", RegexOptions.Compiled);
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

        /// <summary>Medidas de lo que no sube el streamer: los paisajes de las plantillas y el logo (como máximo).</summary>
        public static (int Width, int Height)? KnownSize(string file) => file == Logo ? (512, 512) : !BuiltInRx.IsMatch(file) ? null : file[^5] switch
        {
            '0' => (1920, 1080),
            '1' => (2048, file[0] == 'a' ? 672 : 816),
            '2' => (2048, file[0] == 'a' ? 500 : 540),
            _ => (2048, 248),
        };

        public static bool IsUpload(string? file) => file != null && UploadRx.IsMatch(file);

        public static bool IsSong(string? file) => file != null && SongRx.IsMatch(file);

        /// <summary>El diseño ya limpio, o null si no se entiende.</summary>
        public static GameLookDesign? Read(string? json)
        {
            if (string.IsNullOrWhiteSpace(json) || json.Length > MaxJson) return null;
            GameLookDesign? d;
            try { d = JsonSerializer.Deserialize<GameLookDesign>(json, Json); }
            catch (JsonException) { return null; }
            if (d == null || d.V != 1 || d.Screens == null) return null;
            var music = Song(d.Music);
            var ids = new HashSet<string>();
            var screens = new Dictionary<string, GameLookScreen?>();
            foreach (var name in Screens)
            {
                // Las cinco pantallas van siempre: si falta una, el diseño está incompleto
                if (!d.Screens.TryGetValue(name, out var s) || s == null) return null;
                var used = new HashSet<string>();
                screens[name] = new GameLookScreen
                {
                    Background = Back(s.Background, true),
                    Parts = (s.Parts ?? new()).Where(p => p != null).Take(MaxParts).Select(p => Part(name, p!, ids, used)).Where(p => p != null).ToList(),
                };
            }
            // El botón para silenciarla va siempre con la canción, y sin ella no hace falta
            var menu = screens["menu"]!.Parts!;
            if (music == null) menu.RemoveAll(p => p!.Act == "music");
            else if (!menu.Any(p => p!.Act == "music"))
            {
                while (menu.Count >= MaxParts) menu.RemoveAt(menu.FindLastIndex(p => !Fixed.Contains(p!.Act ?? p.Bind ?? p.Type)));
                menu.Add(MusicButton(menu, ids));
            }
            return new GameLookDesign { V = 1, Enabled = d.Enabled, Music = music, Background = Back(d.Background, false), Screens = screens };
        }

        public static string Write(GameLookDesign d) => JsonSerializer.Serialize(d, Json);

        private static GameLookMusic? Song(GameLookMusic? m) => m == null || !IsSong(m.Src) ? null : new GameLookMusic
        {
            Src = m.Src, Name = SeriesRules.CleanText(m.Name, 80) is { Length: > 0 } n ? n : null, Seconds = m.Seconds is > 0 and <= 3600 ? m.Seconds : null, Volume = Math.Round(Num(m.Volume ?? 60, 5, 100)),
            Screens = m.Screens == null ? MusicScreens.Take(3).ToList() : MusicScreens.Where(m.Screens.Contains).ToList(),
        };

        /// <summary>Arriba a la derecha, con el estilo del último botón del menú.</summary>
        private static GameLookPart MusicButton(List<GameLookPart?> menu, HashSet<string> ids)
        {
            var like = menu.LastOrDefault(p => p!.Type == "button");
            var id = "musica";
            while (!ids.Add(id)) id += "x";
            return new GameLookPart
            {
                Id = id, Type = "button", Act = "music", X = 1640, Y = 24, W = 256, H = 52, Anim = "fade", Text = new() { ["es"] = "Música", ["en"] = "Music" }, Font = like?.Font ?? "Inter", Bold = like?.Bold ?? false,
                Size = 26, Color = like?.Color ?? "#ffffff", Align = "center", Fill = like?.Fill ?? "#0d1224", Line = like?.Line ?? "#ffffff", Radius = like?.Radius ?? 6, Style = like?.Style ?? "fill",
            };
        }

        /// <summary>Archivos subidos que usa el diseño: las imágenes y la canción.</summary>
        public static IReadOnlySet<string> Files(GameLookDesign? d) =>
            d == null ? new HashSet<string>() : Screens.SelectMany(s => Sources(d, s, true)).Concat(Layers(d.Background)).Where(IsUpload).Concat(d.Music is { } m ? new[] { m.Src } : Array.Empty<string>()).ToHashSet();

        /// <summary>Memoria de las imágenes a la vista en una pantalla. size: ancho y alto de un archivo, o null si no está.</summary>
        public static long Weight(GameLookDesign d, string screen, Func<string, (int Width, int Height)?> size) =>
            Sources(d, screen, false).Distinct().Sum(f => size(f) is var (w, h) ? 4L * w * h : 0);

        private static IEnumerable<string> Sources(GameLookDesign d, string screen, bool hidden)
        {
            var s = d.Screens![screen]!;
            // La pausa deja ver el mundo: no dibuja el fondo
            var back = screen == "pause" && !hidden ? Enumerable.Empty<string>() : Layers(s.Background?.Layers != null ? s.Background : d.Background);
            return back.Concat(s.Parts!.Where(p => p!.Src != null && (hidden || p.On != false)).Select(p => p!.Src!));
        }

        private static IEnumerable<string> Layers(GameLookBackground? b) => (b?.Layers ?? new()).Select(l => l!.Src);

        private static GameLookBackground Back(GameLookBackground? b, bool own)
        {
            b ??= new();
            var layers = b.Layers?.Where(l => l != null && Source(l.Src) is { } f && f != Logo).Take(MaxLayers).Select(l => (GameLookLayer?)new GameLookLayer
            {
                Src = l!.Src, X = Num(l.X, -Width, Width), Y = Num(l.Y, -Height, Height), W = Num(l.W, 1, 2 * Width), H = Num(l.H, 1, 2 * Height), Depth = Num(l.Depth, 0, 200),
            }).ToList();
            return own
                ? new GameLookBackground { Color = Hex(b.Color), Layers = layers, Shade = Num(b.Shade ?? 0, 0, 90), Move = Pick(b.Move, "none", "zoom", "parallax"), Particles = Pick(b.Particles, "none", "dust", "snow", "embers") }
                : new GameLookBackground { Color = Hex(b.Color) ?? "#101318", Layers = layers ?? new() };
        }

        private static GameLookPart? Part(string screen, GameLookPart p, HashSet<string> ids, HashSet<string> used)
        {
            if (p.Type is not ("text" or "image" or "button" or "bar" or "panel" or "social" or "mojang") || !IdRx.IsMatch(p.Id ?? "") || !ids.Add(p.Id!)) return null;
            // La barra y el logo de Mojang son de la carga
            if (p.Type is "bar" or "mojang" && (screen != "loading" || !used.Add(p.Type))) return null;
            var w = Num(p.W, 20, Width);
            var h = Num(p.H, 10, Height);
            var r = new GameLookPart
            {
                Id = p.Id!, Type = p.Type, W = w, H = h, Anim = Pick(p.Anim, "none", "fade", "slide"),
                // Ninguna parte queda fuera de la pantalla: es la misma cuenta que hace el mod
                X = Num(p.X, -w / 2, Width - w / 2), Y = Num(p.Y, 0, Height - Math.Min(h, 40)),
            };
            var key = p.Type;
            switch (p.Type)
            {
                case "text":
                    r.Bind = (screen, p.Bind) is ("connecting", "status") or ("menu", "version") or ("disconnected", "reason") ? p.Bind : SeriesGameLive.Bind(p.Type, p.Bind);
                    // Con el dato del servidor, el texto escrito es lo que se ve cuando no hay dato
                    if (r.Bind is null or SeriesGameLive.Server) r.Text = Words(p.Text, MaxText); else if (!used.Add(key = r.Bind)) return null;
                    Letters(r, p);
                    r.Shadow = p.Shadow ?? true;
                    break;
                case "button":
                    if (!Acts[screen].Contains(p.Act) || !used.Add(p.Act!)) return null;
                    r.Act = key = p.Act!;
                    r.Text = Words(p.Text, 80);
                    Letters(r, p);
                    Box(r, p);
                    r.Line = Hex(p.Line) ?? "#ffffff";
                    r.Style = Pick(p.Style, "fill", "block", "line");
                    break;
                case "image":
                    r.Src = Source(p.Src);
                    if (r.Src == null) return null;
                    if (p.Frames is > 1)
                    {
                        r.Frames = Math.Min(p.Frames.Value, 400);
                        r.Columns = Math.Clamp(p.Columns ?? r.Frames.Value, 1, r.Frames.Value);
                        r.FrameMs = Math.Clamp(p.FrameMs ?? 100, 20, 5000);
                    }
                    break;
                case "bar": r.Fill = Hex(p.Fill) ?? "#ffffff"; break;
                case "panel":
                case "social":
                    Box(r, p);
                    r.Bind = SeriesGameLive.Bind(p.Type, p.Bind);
                    r.Items = (p.Items ?? new()).Where(i => i != null).Take(MaxItems).Select(i => Item(p.Type, i!)).Where(i => i != null).ToList();
                    break;
            }
            if (p.On == false && !Fixed.Contains(key)) r.On = false;
            return r;
        }

        private static void Letters(GameLookPart r, GameLookPart p) =>
            (r.Font, r.Bold, r.Size, r.Color, r.Align) = (p.Font != null && FontRx.IsMatch(p.Font) ? p.Font : "Inter", p.Bold ?? false, Num(p.Size ?? 36, 8, 400), Hex(p.Color) ?? "#ffffff", Pick(p.Align, "left", "center", "right"));

        private static void Box(GameLookPart r, GameLookPart p) => (r.Fill, r.Radius) = (Hex(p.Fill) ?? "#0d1224", Num(p.Radius ?? 0, 0, 200));

        private static GameLookItem? Item(string type, GameLookItem i)
        {
            if (type == "panel") return new GameLookItem { Text = Words(i.Text, MaxText), Size = Num(i.Size ?? 26, 8, 300), Color = Hex(i.Color) ?? "#ffffff", Bold = i.Bold ?? false };
            var url = SeriesLook.Link("web", i.Url);
            return url == null ? null : new GameLookItem { Text = Words(i.Text, 40), Url = url };
        }

        private static Dictionary<string, string?> Words(Dictionary<string, string?>? t, int max) =>
            new[] { "es", "en" }.Select(l => (l, Text: SeriesRules.CleanText(t?.GetValueOrDefault(l)?.Replace("§", ""), max))).Where(x => x.Text.Length > 0).ToDictionary(x => x.l, x => (string?)x.Text);

        private static string? Source(string? f) => f == Logo || IsUpload(f) || (f != null && BuiltInRx.IsMatch(f)) ? f : null;
        private static string? Hex(string? c) => c != null && HexRx.IsMatch(c) ? c.ToLowerInvariant() : null;
        private static string Pick(string? v, params string[] all) => v != null && all.Contains(v) ? v : all[0];
        private static double Num(double v, double min, double max) => Math.Round(Math.Clamp(double.IsFinite(v) ? v : min, min, max), 1);
    }
}
