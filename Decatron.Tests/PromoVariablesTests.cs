using Decatron.Core.Models.Promo;
using Decatron.Services.Promo;
using Xunit;

namespace Decatron.Tests;

/// <summary>Promociones, etapa 2 (F10): variables propias del streamer para sus promos.</summary>
public class PromoVariablesTests
{
    [Theory(DisplayName = "Promo variables: cantidad por tier (solo cantidades)")]
    [InlineData(null, 10)] [InlineData("free", 10)] [InlineData("supporter", 20)] [InlineData("premium", 40)] [InlineData("patrocinador", 80)] [InlineData("fundador", 200)] [InlineData("admin", 200)]
    public void Cantidades(string? tier, int max) => Assert.Equal(max, PromoVariables.MaxCount(tier));

    [Fact(DisplayName = "Promo variables: limpia y valida nombre y valor")]
    public void Validacion()
    {
        Assert.Empty(PromoVariables.Validate(new Dictionary<string, string?> { ["Discord"] = "  discord.gg/abc\u0007 ", ["horario_2"] = "Lun-Vie 8 pm" }, 10, out var ok));
        Assert.Equal("discord.gg/abc", ok["discord"]);
        Assert.Equal(2, ok.Count);
        void Has(string name, string? value, string code) => Assert.Contains(code, PromoVariables.Validate(new Dictionary<string, string?> { [name] = value }, 10, out _));
        Has("1abc", "x", "varNameInvalid");
        Has("a", "x", "varNameInvalid");
        Has("con espacio", "x", "varNameInvalid");
        Has("link", "x", "varNameReserved");
        Has("commands", "x", "varNameReserved");
        Has("discord", "  ", "varValueEmpty");
        Has("discord", new string('x', 121), "varValueTooLong");
        Has("discord", "<b>hola</b>", "noAngleBrackets");
        Has("discord", "ver {{otra}}", "varValueHasVariable");
        Assert.Contains("varTooMany", PromoVariables.Validate(Enumerable.Range(1, 11).ToDictionary(i => $"v{i:00}", i => (string?)"x"), 10, out _));
    }

    [Fact(DisplayName = "Promo variables: reemplaza las propias, deja las del sistema y borra las que ya no existen")]
    public void Reemplazo()
    {
        var vars = new Dictionary<string, string> { ["discord"] = "discord.gg/abc" };
        Assert.Equal("Únete: discord.gg/abc en {{channel}} · {{ link }} · ", PromoVariables.Apply("Únete: {{discord}} en {{channel}} · {{ link }} · {{borrada}}", vars));
        Assert.Equal(new HashSet<string> { "discord", "borrada" }, PromoVariables.Used(new[] { "{{discord}} {{channel}}", "{{Borrada}}" }));
    }

    [Fact(DisplayName = "Promo variables: JSON tolerante (ilegible = vacío; nombres inválidos se ignoran)")]
    public void Json()
    {
        Assert.Empty(PromoVariables.Parse("roto"));
        var d = PromoVariables.Parse("{\"discord\":\"x\",\"MAL nombre\":\"y\"}");
        Assert.Single(d);
    }

    [Fact(DisplayName = "Promo tarjetas propias: aceptan las variables propias definidas y rechazan las que no existen")]
    public void TarjetaConVariablePropia()
    {
        var limits = new PromoOverlayLimits { MinDurationSeconds = 5, MaxDurationSeconds = 60, OwnMinIntervalMinutes = 5 };
        var zones = new[] { new PromoZone { Key = "corner", IsEnabled = true } };
        var c = new PromoOwnCard { Title = "Mi Discord", Body = "Únete en {{discord}} · {{horario2}}", Zone = "corner", DurationSeconds = 8, IntervalMinutes = 10 };
        Assert.Contains("unknownVariable", PromoOwnCards.Validate(c, limits, zones));
        Assert.Empty(PromoOwnCards.Validate(c, limits, zones, new[] { "discord", "horario2" }));
    }
}
