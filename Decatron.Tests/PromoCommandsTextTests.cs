using Decatron.Services.Promo;
using Xunit;
using Item = Decatron.Services.Promo.PromoCommandsText.Item;

namespace Decatron.Tests;

/// <summary>Promociones, etapa 2 (F10): texto de {{commands}} (automático con los filtros del dueño o los elegidos por el streamer).</summary>
public class PromoCommandsTextTests
{
    // Como la lista real de un canal: alias cortos, comandos del Timer, uno solo para mods, repetidos entre categorías y microcomandos con «!».
    private static readonly Item[] Canal =
    {
        new("title", null), new("t", null), new("game", null), new("g", null), new("dstart", null), new("dpause", null), new("so", null),
        new("sr", null), new("srclear", "lead_mod"), new("queue", null), new("bola", "all"), new("vipcmd", "vip"), new("!peak", null), new("SR", null),
    };
    private static readonly string[] Excluidos = { "dstart", "dpause", "so" };

    [Fact(DisplayName = "Promo {{commands}} automático: sin alias cortos, sin excluidos, solo los de cualquiera, sin repetir y con el tope del dueño")]
    public void Automatico()
    {
        Assert.Equal("!title · !game · !queue · !bola · !peak", PromoCommandsText.Build(Canal, "auto", new List<string>(), Excluidos, 5));
        Assert.Equal("!title · !game", PromoCommandsText.Build(Canal, "auto", new List<string>(), Excluidos, 2));
    }

    [Fact(DisplayName = "Promo {{commands}} elegidos: en el orden del streamer, solo los que siguen activos, hasta 8 (también los de mods si los elige)")]
    public void Elegidos()
    {
        Assert.Equal("!sr · !srclear · !peak", PromoCommandsText.Build(Canal, "pick", new List<string> { "!SR", "srclear", "borrado", "peak" }, Excluidos, 5));
        var muchos = Enumerable.Range(1, 12).Select(i => new Item($"cmd{i}", null)).ToList();
        Assert.Equal(8, PromoCommandsText.Resolve(muchos, "pick", muchos.Select(m => m.Name).ToList(), Excluidos, 5).Count);
    }

    [Fact(DisplayName = "Promo {{commands}}: listas JSON tolerantes (ilegible = vacía; normaliza y quita repetidos)")]
    public void Listas()
    {
        Assert.Empty(PromoCommandsText.ParseList("no es json"));
        Assert.Equal(new[] { "sr", "queue" }, PromoCommandsText.ParseList("[\"!SR\",\" queue \",\"sr\",\"\"]"));
    }

    [Fact(DisplayName = "Promo {{commands}}: validación de lo del streamer y del dueño")]
    public void Validacion()
    {
        Assert.Empty(PromoCommandsText.ValidateChoice("auto", null));
        Assert.Contains("commandsModeInvalid", PromoCommandsText.ValidateChoice("otro", null));
        Assert.Contains("commandsPickTooMany", PromoCommandsText.ValidateChoice("pick", Enumerable.Range(1, 9).Select(i => (string?)$"c{i}").ToList()));
        Assert.Contains("commandsPickInvalid", PromoCommandsText.ValidateChoice("pick", new string?[] { "con espacio" }));
        Assert.Empty(PromoCommandsText.ValidateOwner(5, new string?[] { "dstart" }));
        Assert.Contains("commandsAutoCountRange", PromoCommandsText.ValidateOwner(0, null));
        Assert.Contains("commandsAutoCountRange", PromoCommandsText.ValidateOwner(11, null));
    }
}
