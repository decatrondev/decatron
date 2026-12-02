using Decatron.Services;
using Xunit;

namespace Decatron.Tests;

/// <summary>Pedidos de /integraciones: validación y normalización (reglas puras, sin base de datos).</summary>
public class IntegrationRequestRulesTests
{
    [Fact]
    public void PedidoValido_NoDaError() =>
        Assert.Null(IntegrationRequestRules.Validate("Sortear con encuestas del chat", "Que el sorteo use las encuestas nativas.", "twitch", "twitch.create-poll"));

    [Theory]
    [InlineData("corto", "title_short")]
    [InlineData("       ", "title_short")]
    public void TituloCorto_Rechaza(string title, string code) =>
        Assert.Equal(code, IntegrationRequestRules.Validate(IntegrationRequestRules.CleanLine(title), "", "twitch", null));

    [Fact]
    public void TituloLargo_Rechaza() =>
        Assert.Equal("title_long", IntegrationRequestRules.Validate(new string('a', 121), "", "twitch", null));

    [Fact]
    public void CuerpoLargo_Rechaza() =>
        Assert.Equal("body_long", IntegrationRequestRules.Validate("Un título válido", new string('a', 1001), "kick", null));

    [Theory]
    [InlineData("youtube")]
    [InlineData("")]
    [InlineData("TWITCH")]
    public void PlataformaInvalida_Rechaza(string p) =>
        Assert.Equal("platform_invalid", IntegrationRequestRules.Validate("Un título válido", "", p, null));

    [Theory]
    [InlineData("twitch.create-poll", null)]
    [InlineData("kick.event.chat.message.sent", null)]
    [InlineData("../etc/passwd", "catalog_invalid")]
    [InlineData("a b", "catalog_invalid")]
    [InlineData("UPPER", "catalog_invalid")]
    public void CatalogId_SoloIdsDelCatalogo(string id, string? expected) =>
        Assert.Equal(expected, IntegrationRequestRules.Validate("Un título válido", "", "twitch", id));

    [Theory]
    [InlineData("Mira https://spam.example y gana")]
    [InlineData("entra a www.spam.example ya")]
    [InlineData("HTTP://SPAM.EXAMPLE/x")]
    public void Enlaces_SeRechazan_EnTituloYCuerpo(string text)
    {
        Assert.Equal("links_not_allowed", IntegrationRequestRules.Validate(text + " pedido", "", "twitch", null));
        Assert.Equal("links_not_allowed", IntegrationRequestRules.Validate("Un título válido", text, "twitch", null));
    }

    [Fact]
    public void CleanLine_QuitaControlYJuntaEspacios() =>
        Assert.Equal("hola mundo", IntegrationRequestRules.CleanLine("  hola\u0007   \n mundo\t "));

    [Fact]
    public void CleanBody_ConservaSaltosPeroLimpia() =>
        Assert.Equal("uno\n\ndos", IntegrationRequestRules.CleanBody("uno  \r\n\r\ndos\u0000  "));

    [Fact]
    public void TitleKey_IgnoraMayusculasYSignos() =>
        Assert.Equal(IntegrationRequestRules.TitleKey("¡Crear Encuestas!"), IntegrationRequestRules.TitleKey("crear  encuestas"));
}
