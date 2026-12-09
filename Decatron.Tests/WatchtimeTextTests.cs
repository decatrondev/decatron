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
    [InlineData(272_530, "full", "75 horas 42 minutos 10 segundos")]
    [InlineData(3600, "hours_minutes", "1 hora")]
    [InlineData(61, "full", "1 minuto 1 segundo")]
    [InlineData(59, "hours_minutes", "0 minutos")]
    [InlineData(0, "full", "0 segundos")]
    [InlineData(5400, null, "1 hora 30 minutos")]
    public void FormatDuration_Es(long seconds, string? format, string expected)
        => Assert.Equal(expected, FormatDuration(seconds, format, "es"));

    [Fact(DisplayName = "Watchtime: formato en inglés")]
    public void FormatDuration_En()
    {
        Assert.Equal("1 hour 1 minute", FormatDuration(3660, "hours_minutes", "en"));
        Assert.Equal("2 hours 3 minutes 4 seconds", FormatDuration(7384, "full", "en"));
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
            Top(new List<(string, long)> { ("ana", 272_530), ("luis", 3_600) }, "es"));
        Assert.Equal("Todavía no hay watchtime registrado en este canal.", Top(new List<(string, long)>(), "es"));
    }

    [Fact(DisplayName = "Watchtime: consulta de otra persona y persona sin datos")]
    public void Other_And_NotFound()
    {
        Assert.Equal("@yo ana lleva 75 horas 42 minutos viendo el canal (#2)", Other("yo", "ana", 272_530, 2, "hours_minutes", "es"));
        Assert.Equal("@yo nadie todavía no tiene tiempo registrado en este canal.", NotFound("yo", "nadie", "es"));
    }
}
