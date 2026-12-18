using System.Text;
using System.Text.Json;
using Decatron.Services.PlayerQueue;
using Xunit;

namespace Decatron.Tests;

/// <summary>Overlay de OBS de la Cola de jugadores (F6): lo que el servidor acepta como diseño guardado.</summary>
public class PlayerQueueOverlayTests
{
    private static JsonElement Json(string s) => JsonDocument.Parse(s).RootElement.Clone();

    [Theory(DisplayName = "Cola F6: un diseño válido es un objeto con layout list, bar o card")]
    [InlineData("list")]
    [InlineData("bar")]
    [InlineData("card")]
    public void ValidLayouts(string layout)
    {
        var (json, error) = PlayerQueueOverlay.ValidateDesign(Json($"{{\"layout\":\"{layout}\",\"nextCount\":5}}"));
        Assert.Null(error);
        Assert.Contains(layout, json);
    }

    [Theory(DisplayName = "Cola F6: se rechaza lo que no es un diseño")]
    [InlineData("[]", "invalid_design")]
    [InlineData("\"hola\"", "invalid_design")]
    [InlineData("{}", "invalid_layout")]
    [InlineData("{\"layout\":\"grid\"}", "invalid_layout")]
    [InlineData("{\"layout\":5}", "invalid_layout")]
    public void Rejected(string raw, string expected)
    {
        Assert.Equal(expected, PlayerQueueOverlay.ValidateDesign(Json(raw)).Error);
        Assert.Equal("invalid_design", PlayerQueueOverlay.ValidateDesign(null).Error);
    }

    [Fact(DisplayName = "Cola F6: un diseño de más de 32 KB no se guarda")]
    public void TooLarge()
    {
        var big = new StringBuilder("{\"layout\":\"list\",\"x\":\"").Append('a', PlayerQueueOverlay.MaxDesignBytes).Append("\"}").ToString();
        Assert.Equal("design_too_large", PlayerQueueOverlay.ValidateDesign(Json(big)).Error);
    }

    [Fact(DisplayName = "Cola F6: el nombre se recorta a 60 y vacío no vale")]
    public void Names()
    {
        Assert.Null(PlayerQueueOverlay.CleanName("   "));
        Assert.Null(PlayerQueueOverlay.CleanName(null));
        Assert.Equal("Mi barra", PlayerQueueOverlay.CleanName("  Mi barra "));
        Assert.Equal(60, PlayerQueueOverlay.CleanName(new string('x', 90))!.Length);
    }

    [Fact(DisplayName = "Cola F6: un diseño guardado roto se lee como nulo (OBS usa el de por defecto)")]
    public void ParseBroken()
    {
        Assert.Null(PlayerQueueOverlay.ParseDesign("no es json"));
        Assert.Null(PlayerQueueOverlay.ParseDesign("[1,2]"));
        Assert.Null(PlayerQueueOverlay.ParseDesign(null));
        Assert.Equal("bar", PlayerQueueOverlay.ParseDesign("{\"layout\":\"bar\"}")!.Value.GetProperty("layout").GetString());
    }
}
