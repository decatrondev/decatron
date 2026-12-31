using Decatron.Core.Models;
using Decatron.Services.Series;
using Xunit;

namespace Decatron.Tests;

/// <summary>Series S3b: color, redes e imágenes del aspecto.</summary>
public class SeriesLookTests
{
    [Theory(DisplayName = "Redes: usuario o enlace dan el enlace correcto")]
    [InlineData("twitch", "@Ana_Juega", "https://www.twitch.tv/Ana_Juega")]
    [InlineData("twitch", "http://m.twitch.tv/ana", "https://m.twitch.tv/ana")]
    [InlineData("kick", "kick.com/ana", "https://kick.com/ana")]
    [InlineData("youtube", "ana.juega", "https://www.youtube.com/@ana.juega")]
    [InlineData("youtube", "https://youtu.be/abc?t=3", "https://youtu.be/abc?t=3")]
    [InlineData("discord", "discord.gg/abc", "https://discord.gg/abc")]
    [InlineData("discord", "https://discord.com/invite/abc", "https://discord.com/invite/abc")]
    [InlineData("tiktok", "@ana", "https://www.tiktok.com/@ana")]
    [InlineData("instagram", " ana.b ", "https://www.instagram.com/ana.b")]
    [InlineData("x", "https://twitter.com/ana", "https://twitter.com/ana")]
    [InlineData("web", "Mi-Sitio.net", "https://mi-sitio.net/")]
    public void Good(string kind, string raw, string want) => Assert.Equal(want, SeriesLook.Link(kind, raw));

    [Theory(DisplayName = "Redes: lo que no es de esa red, o no es un sitio público, no pasa")]
    [InlineData("twitch", "https://kick.com/ana")]
    [InlineData("twitch", "twitch.tv")]
    [InlineData("twitch", "https://twitch.tv.malo.net/ana")]
    [InlineData("youtube", "youtube.com")]
    [InlineData("discord", "ana")]
    [InlineData("discord", "https://discord.com/channels/1/2")]
    [InlineData("discord", "https://discord.com/invite/")]
    [InlineData("web", "javascript:alert(1)")]
    [InlineData("web", "file:///etc/passwd")]
    [InlineData("web", "https://ana:clave@sitio.net")]
    [InlineData("web", "http://127.0.0.1/")]
    [InlineData("web", "http://localhost/")]
    [InlineData("web", "impresora.local")]
    [InlineData("web", "https://sitio.net:8443/")]
    [InlineData("web", "sitio con espacios.net")]
    [InlineData("otra", "https://sitio.net")]
    [InlineData(null, "https://sitio.net")]
    public void Bad(string? kind, string raw) => Assert.Null(SeriesLook.Link(kind, raw));

    [Fact(DisplayName = "Redes: vacías fuera, una por red, en orden y guardadas igual")]
    public void CleanList()
    {
        var list = SeriesLook.Clean(new SeriesLink?[] { new() { Kind = "web", Url = "sitio.net" }, null, new() { Kind = "kick", Url = "  " }, new() { Kind = "twitch", Url = "ana" }, new() { Kind = "twitch", Url = "beto" } }, out var ok);
        Assert.True(ok);
        Assert.Equal(new[] { "https://www.twitch.tv/ana", "https://sitio.net/" }, list.Select(l => l.Url));
        Assert.Equal(list.Select(l => l.Url), SeriesLook.Read(SeriesLook.Write(list)).Select(l => l.Url));
        Assert.Null(SeriesLook.Write(new()));
        Assert.Empty(SeriesLook.Read("{roto"));
        Assert.Empty(SeriesLook.Read(null));
        SeriesLook.Clean(new[] { new SeriesLink { Kind = "x", Url = "https://otro.net/a" } }, out ok);
        Assert.False(ok);
    }

    [Fact(DisplayName = "Aspecto: null no toca nada, vacío quita y un enlace malo no guarda nada")]
    public void Apply()
    {
        var s = new GameSeries { Name = "Islas" };
        Assert.Null(SeriesRules.Apply(s, new SeriesInput { Name = "Islas", Accent = "#22C55E", Links = new() { new() { Kind = "kick", Url = "ana" } } }));
        Assert.Equal("#22c55e", s.Accent);
        Assert.Null(SeriesRules.Apply(s, new SeriesInput { Name = "Islas" }));
        Assert.Equal("https://kick.com/ana", Assert.Single(SeriesLook.Read(s.Links)).Url);
        Assert.Equal("invalid_link", SeriesRules.Apply(s, new SeriesInput { Name = "Otro nombre", Links = new() { new() { Kind = "kick", Url = "https://twitch.tv/ana" } } }));
        Assert.Equal("Islas", s.Name);
        Assert.Null(SeriesRules.Apply(s, new SeriesInput { Name = "Islas", Accent = "", Links = new() }));
        Assert.Null(s.Accent);
        Assert.Null(s.Links);
        Assert.Null(SeriesLook.Accent("red;x"));
    }

    [Theory(DisplayName = "Imágenes: solo los nombres que pone el servidor")]
    [InlineData("logo-0123456789abcdef0123456789abcdef.webp", true)]
    [InlineData("background-0123456789abcdef0123456789abcdef.webp", true)]
    [InlineData("cover-0123456789abcdef0123456789abcdef.webp", true)]
    [InlineData("../logo-0123456789abcdef0123456789abcdef.webp", false)]
    [InlineData("logo-0123.webp", false)]
    [InlineData(null, false)]
    public void Assets(string? file, bool ok) => Assert.Equal(ok, SeriesLook.IsAsset(file));
}
