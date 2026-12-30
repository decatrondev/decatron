using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Decatron.Services.Series
{
    public sealed class SeriesBannerBackground
    {
        /// <summary>color | gradient | image</summary>
        public string Kind { get; set; } = "gradient";
        public string Color { get; set; } = "#1f2430";
        public string Color2 { get; set; } = "#0b0d10";
        public string? Image { get; set; }
        /// <summary>Qué parte de la imagen se ve cuando no tiene la forma del banner (0 = arriba o izquierda, 100 = abajo o derecha).</summary>
        public int FocusX { get; set; } = 50;
        public int FocusY { get; set; } = 50;
        /// <summary>Oscurecer el fondo para que se lea el texto (0 a 90 %).</summary>
        public int Shade { get; set; }
    }

    public sealed class SeriesBannerLayer
    {
        public string Id { get; set; } = "";
        /// <summary>text | image</summary>
        public string Kind { get; set; } = "text";
        public bool Enabled { get; set; } = true;
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public string Text { get; set; } = "";
        public string Font { get; set; } = "Inter";
        public int Size { get; set; } = 96;
        public string Color { get; set; } = "#ffffff";
        public string Align { get; set; } = "center";
        public bool Bold { get; set; } = true;
        public bool Shadow { get; set; } = true;
        public string? Image { get; set; }
    }

    public sealed class SeriesBannerDesign
    {
        public SeriesBannerBackground Background { get; set; } = new();
        /// <summary>De atrás hacia delante.</summary>
        public List<SeriesBannerLayer> Layers { get; set; } = new();
    }

    /// <summary>Reglas puras del banner de una serie: qué se guarda del diseño y qué archivos usa.</summary>
    public static class SeriesBanner
    {
        public const int Width = 1920, Height = 480, MaxLayers = 12, MaxLayerFiles = 40, MaxJson = 32 * 1024;

        private static readonly Regex HexRx = new("^#[0-9a-fA-F]{6}$", RegexOptions.Compiled);
        private static readonly Regex FontRx = new("^[A-Za-z0-9 ]{1,40}$", RegexOptions.Compiled);
        private static readonly Regex IdRx = new("^[a-z0-9]{1,16}$", RegexOptions.Compiled);
        private static readonly Regex LayerFileRx = new("^layer-[0-9a-f]{32}\\.webp$", RegexOptions.Compiled);
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        public static string AssetUrl(long seriesId, string file) => $"/api/public/series/assets/{seriesId}/{file}";

        /// <summary>El diseño ya limpio, o null si no se entiende. Las imágenes que no sean de esta serie se quitan.</summary>
        public static SeriesBannerDesign? Read(string? json, long seriesId)
        {
            if (string.IsNullOrWhiteSpace(json) || json.Length > MaxJson) return null;
            SeriesBannerDesign? d;
            try { d = JsonSerializer.Deserialize<SeriesBannerDesign>(json, Json); }
            catch (JsonException) { return null; }
            if (d == null) return null;
            var b = d.Background ?? new();
            var background = new SeriesBannerBackground
            {
                Kind = b.Kind is "color" or "image" ? b.Kind : "gradient",
                Color = Hex(b.Color, "#1f2430"), Color2 = Hex(b.Color2, "#0b0d10"), Image = Own(b.Image, seriesId),
                FocusX = Math.Clamp(b.FocusX, 0, 100), FocusY = Math.Clamp(b.FocusY, 0, 100), Shade = Math.Clamp(b.Shade, 0, 90),
            };
            var ids = new HashSet<string>();
            var layers = (d.Layers ?? new()).Where(l => l != null && IdRx.IsMatch(l.Id ?? "") && ids.Add(l.Id!)).Take(MaxLayers).Select(l => new SeriesBannerLayer
            {
                Id = l.Id, Kind = l.Kind == "image" ? "image" : "text", Enabled = l.Enabled,
                X = Math.Clamp(l.X, -Width, Width), Y = Math.Clamp(l.Y, -Height, Height),
                Width = Math.Clamp(l.Width, 8, Width * 2), Height = Math.Clamp(l.Height, 8, Height * 2),
                Text = SeriesRules.CleanText(l.Text, 120), Font = l.Font != null && FontRx.IsMatch(l.Font) ? l.Font : "Inter",
                Size = Math.Clamp(l.Size, 12, 400), Color = Hex(l.Color, "#ffffff"),
                Align = l.Align is "left" or "right" ? l.Align : "center", Bold = l.Bold, Shadow = l.Shadow, Image = Own(l.Image, seriesId),
            }).ToList();
            return new SeriesBannerDesign { Background = background, Layers = layers };
        }

        public static string Write(SeriesBannerDesign d) => JsonSerializer.Serialize(d, Json);

        /// <summary>Archivos de capa que usa el diseño: los demás se pueden borrar.</summary>
        public static IReadOnlySet<string> Files(SeriesBannerDesign? d) =>
            d == null ? new HashSet<string>() : d.Layers.Select(l => l.Image).Append(d.Background.Image).Where(u => u != null).Select(u => u!.Split('/')[^1]).ToHashSet();

        private static string Hex(string? c, string fallback) => c != null && HexRx.IsMatch(c) ? c.ToLowerInvariant() : fallback;

        private static string? Own(string? url, long seriesId)
        {
            var file = url?.Split('/')[^1];
            return file != null && LayerFileRx.IsMatch(file) && url == AssetUrl(seriesId, file) ? url : null;
        }
    }
}
