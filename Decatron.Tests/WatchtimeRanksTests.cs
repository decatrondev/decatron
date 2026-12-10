using Decatron.Services.Watchtime;
using Xunit;

namespace Decatron.Tests;

public class WatchtimeRanksTests
{
    [Theory(DisplayName = "Rangos: el más alto alcanzado, o ninguno")]
    [InlineData(0, null)]
    [InlineData(5 * 3600 - 1, null)]
    [InlineData(5 * 3600, "A")]
    [InlineData(99 * 3600, "A")]
    [InlineData(5000L * 3600, "B")]
    public void For(long seconds, string? expected)
        => Assert.Equal(expected, WatchtimeRanks.For(WatchtimeRanks.Parse("[{\"hours\":100,\"name\":\"B\"},{\"hours\":5,\"name\":\" A \"},{\"hours\":9,\"name\":\" \"}]", "es"), seconds));

    [Fact(DisplayName = "Rangos: vacío usa los de Decatron en el idioma del canal, [] ninguno")]
    public void Parse()
    {
        Assert.Equal("Nuevo", WatchtimeRanks.For(WatchtimeRanks.Parse("", "es"), 0));
        Assert.Equal("Legend", WatchtimeRanks.For(WatchtimeRanks.Parse("{roto", "en"), 1000 * 3600));
        Assert.Empty(WatchtimeRanks.Parse("[]", "es"));
        Assert.Null(WatchtimeRanks.For(null, 999999));
    }

    [Fact(DisplayName = "Rangos: la variable se reemplaza en los dos idiomas y sin rango no deja restos")]
    public void Fill()
    {
        Assert.Equal("ana Fiel Fiel", WatchtimeRanks.Fill("ana {rango} {rank}", "Fiel"));
        Assert.Equal("ana lleva 1 hora", WatchtimeText.Apply(WatchtimeRanks.Fill("{user} ({rango}) [{rank}] {rango} lleva {total}", null), "ana", 3600, 0, null, null, "hours_minutes", "es"));
    }
}
