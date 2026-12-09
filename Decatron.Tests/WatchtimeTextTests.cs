using Decatron.Services.Watchtime;
using Xunit;
using static Decatron.Services.Watchtime.WatchtimeText;

namespace Decatron.Tests;

/// <summary>Watchtime F3: argumentos del comando, formato del tiempo y variables del mensaje.</summary>
public class WatchtimeTextTests
{
    [Theory(DisplayName = "Watchtime: argumentos (yo, top, otra persona con o sin @)")]
    [InlineData("!watchtime", Mode.Self, null)]
    [InlineData("!watchtime   ", Mode.Self, null)]
    [InlineData("!watchtime top", Mode.Top, null)]
    [InlineData("!watchtime TOP", Mode.Top, null)]
    [InlineData("!watchtime liliath_saloemy", Mode.Other, "liliath_saloemy")]
    [InlineData("!watchtime @Liliath_Saloemy", Mode.Other, "liliath_saloemy")]
    [InlineData("!watchtime @anthonydeca", Mode.Self, null)]
    [InlineData("!watchtime @", Mode.Self, null)]
    [InlineData("!watchtime nombre-raro!", Mode.Self, null)]
    [InlineData("!tiempo top extra", Mode.Top, null)]
    public void ParseArgs_Modes(string message, Mode mode, string? target)
    {
        var (m, t) = ParseArgs(message, "AnthonyDeca");
        Assert.Equal(mode, m);
        Assert.Equal(target, t);
    }

    [Theory(DisplayName = "Watchtime: formato del panel en español")]
    [InlineData(272_530, "minutes", "4542 minutos")]
    [InlineData(272_530, "hours_minutes", "75 horas 42 minutos")]
    [InlineData(272_530, "full", "3 días, 3 horas, 42 minutos, 10 segundos")]
    [InlineData(3600, "hours_minutes", "1 hora")]
    [InlineData(61, "full", "1 minuto, 1 segundo")]
    [InlineData(59, "hours_minutes", "0 minutos")]
    [InlineData(0, "full", "0 segundos")]
    [InlineData(5400, null, "1 hora, 30 minutos")]
    [InlineData(3_529_985, "full", "1 mes, 1 semana, 3 días, 20 horas, 33 minutos, 5 segundos")]
    [InlineData(40_000_000, "full", "1 año, 3 meses, 1 semana, 23 horas, 6 minutos, 40 segundos")]
    public void FormatDuration_Es(long seconds, string? format, string expected)
        => Assert.Equal(expected, FormatDuration(seconds, format, "es"));

    [Fact(DisplayName = "Watchtime: formato en inglés")]
    public void FormatDuration_En()
    {
        Assert.Equal("1 hour 1 minute", FormatDuration(3660, "hours_minutes", "en"));
        Assert.Equal("2 hours, 3 minutes, 4 seconds", FormatDuration(7384, "full", "en"));
    }

    [Fact(DisplayName = "Watchtime: variables nuevas y las de siempre siguen funcionando")]
    public void Apply_Variables()
    {
        var msg = Apply("@{user} {total} · hoy {stream} ({position}) [{position_stream}] {hours}h{minutes}m {total_minutes}",
            "ana", 272_530, 3_900, 3, 1, "hours_minutes", "es");
        Assert.Equal("@ana 75 horas 42 minutos · hoy 1 hora 5 minutos (#3) [#1] 75h42m 4542", msg);
    }

    [Fact(DisplayName = "Watchtime: sin posición no quedan paréntesis vacíos ni dobles espacios")]
    public void Apply_NoPosition()
        => Assert.Equal("@ana llevas 1 hora viendo el canal",
            Apply("@ana llevas {total} viendo el canal ({position})", "ana", 3600, 0, null, null, "hours_minutes", "es"));

    [Fact(DisplayName = "Watchtime: top en una línea y mensaje si no hay datos")]
    public void Top_Line()
    {
        Assert.Equal("Top watchtime: 1. ana (75 horas 42 minutos) · 2. luis (1 hora)",
            Top(null, "", "yo", new List<(string, long)> { ("ana", 272_530), ("luis", 3_600) }, "hours_minutes", "es"));
        Assert.Equal("Todavía no hay watchtime registrado en este canal.", Top("", null, "yo", new List<(string, long)>(), "full", "es"));
    }

    [Fact(DisplayName = "Watchtime: consulta de otra persona y persona sin datos")]
    public void Other_And_NotFound()
    {
        Assert.Equal("@yo ana lleva 75 horas 42 minutos viendo el canal (#2)", Other("", "yo", "ana", 272_530, 2, "hours_minutes", "es"));
        Assert.Equal("@yo nadie todavía no tiene tiempo registrado en este canal.", NotFound(null, "yo", "nadie", "es"));
    }

    [Fact(DisplayName = "Watchtime F4: textos propios de top y de otra persona; sin posición no quedan paréntesis")]
    public void Custom_Templates()
    {
        Assert.Equal("@yo mira: 1. ana (1 hora)", Top("@{user} mira: {list}", null, "yo", new List<(string, long)> { ("ana", 3_600) }, "full", "es"));
        Assert.Equal("@yo nadie aún", Top(null, "@{user} nadie aún", "yo", new List<(string, long)>(), "full", "es"));
        Assert.Equal("ana va #2 con 1 hora (pidió yo)", Other("{target} va {position} con {total} (pidió {user})", "yo", "ana", 3_600, 2, "hours_minutes", "es"));
        Assert.Equal("@yo ana lleva 1 hora viendo el canal", Other("", "yo", "ana", 3_600, null, "hours_minutes", "es"));
        Assert.Equal("¿quién es ana?", NotFound("¿quién es {target}?", "yo", "ana", "es"));
        Assert.Equal("@yo ana has watched the channel for 1 hour (#1)", Other(null, "yo", "ana", 3_600, 1, "full", "en"));
    }

    [Fact(DisplayName = "Watchtime: el top detallado no lleva segundos")]
    public void Top_Detailed()
    {
        Assert.Equal("Top watchtime: 1. ana (1 mes, 1 semana, 3 días, 20 horas, 33 minutos) · 2. luis (0 minutos)",
            Top(null, null, "yo", new List<(string, long)> { ("ana", 3_529_985), ("luis", 45) }, "full", "es"));
    }
}
