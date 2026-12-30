using System.Text.Json;
using Decatron.Services.Series;
using Xunit;

namespace Decatron.Tests;

/// <summary>Series S3a: qué se guarda del diseño del banner.</summary>
public class SeriesBannerTests
{
    private const string File = "layer-0123456789abcdef0123456789abcdef.webp";
    private static string Url(long id, string file = File) => SeriesBanner.AssetUrl(id, file);

    [Theory(DisplayName = "Banner: un diseño que no se entiende no se guarda")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("no es json")]
    [InlineData("null")]
    [InlineData("[]")]
    public void Unreadable(string? json) => Assert.Null(SeriesBanner.Read(json, 1));

    [Fact(DisplayName = "Banner: demasiado largo no se guarda")]
    public void TooLong() => Assert.Null(SeriesBanner.Read("{\"x\":\"" + new string('a', SeriesBanner.MaxJson) + "\"}", 1));

    [Fact(DisplayName = "Banner: campos vacíos toman su valor por defecto")]
    public void Defaults()
    {
        var d = SeriesBanner.Read("{\"background\":null,\"layers\":null}", 1)!;
        Assert.Equal("gradient", d.Background.Kind);
        Assert.Empty(d.Layers);
        Assert.Empty(SeriesBanner.Files(d));
        Assert.Empty(SeriesBanner.Files(null));
    }

    [Fact(DisplayName = "Banner: limpia medidas, colores, textos y capas repetidas")]
    public void Cleans()
    {
        var json = """
        {"background":{"kind":"video","color":"red;x","color2":"#ABCDEF","focusX":-5,"focusY":900,"shade":100},
         "layers":[{"id":"a","kind":"raro","x":99999,"y":-99999,"width":1,"height":99999,"text":"  Hola\u0000 ","font":"Inter, url(x)","size":9999,"align":"medio","color":"#FFF"},
                   {"id":"a","text":"repetida"},{"id":"MAL ID"},{"id":null}]}
        """;
        var d = SeriesBanner.Read(json, 1)!;
        Assert.Equal(("gradient", "#1f2430", "#abcdef", 0, 100, 90), (d.Background.Kind, d.Background.Color, d.Background.Color2, d.Background.FocusX, d.Background.FocusY, d.Background.Shade));
        var l = Assert.Single(d.Layers);
        Assert.Equal(("text", 1920, -480, 8, 960), (l.Kind, l.X, l.Y, l.Width, l.Height));
        Assert.Equal(("Hola", "Inter", 400, "center", "#ffffff"), (l.Text, l.Font, l.Size, l.Align, l.Color));
    }

    [Fact(DisplayName = "Banner: solo imágenes de la misma serie")]
    public void OnlyOwnImages()
    {
        SeriesBannerDesign Read(string? url) => SeriesBanner.Read(SeriesBanner.Write(new() { Background = new() { Kind = "image", Image = url } }), 7)!;
        Assert.Equal(Url(7), Read(Url(7)).Background.Image);
        foreach (var bad in new[] { Url(8), "https://otro.example/" + File, "/x/" + File, Url(7, "../" + File), Url(7, "cover-0123456789abcdef0123456789abcdef.webp"), null })
            Assert.Null(Read(bad).Background.Image);
        Assert.Equal(new[] { File }, SeriesBanner.Files(Read(Url(7))));
    }

    [Fact(DisplayName = "Banner: máximo de capas, y lo guardado se lee igual")]
    public void LimitAndRoundTrip()
    {
        var d = new SeriesBannerDesign { Layers = Enumerable.Range(0, 30).Select(i => new SeriesBannerLayer { Id = $"c{i}", Width = 100, Height = 50, Text = "Ñandú 🎮" }).ToList() };
        var once = SeriesBanner.Read(SeriesBanner.Write(d), 1)!;
        Assert.Equal(SeriesBanner.MaxLayers, once.Layers.Count);
        Assert.Equal(SeriesBanner.Write(once), SeriesBanner.Write(SeriesBanner.Read(SeriesBanner.Write(once), 1)!));
        Assert.Contains("\"focusX\"", SeriesBanner.Write(once));
        Assert.Equal("Ñandú 🎮", JsonSerializer.Deserialize<SeriesBannerDesign>(SeriesBanner.Write(once), new JsonSerializerOptions(JsonSerializerDefaults.Web))!.Layers[0].Text);
    }
}
