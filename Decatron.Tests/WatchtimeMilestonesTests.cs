using Decatron.Services.Watchtime;
using Xunit;

namespace Decatron.Tests;

public class WatchtimeMilestonesTests
{
    private static readonly List<WatchtimeMilestones.Milestone> List = WatchtimeMilestones.Parse("[{\"hours\":100,\"message\":\"\"},{\"hours\":10,\"message\":\"hola\"}]");

    [Theory(DisplayName = "Hitos: se avisa al cruzar, una vez, y después del último cada N horas")]
    [InlineData(9 * 3600 + 3590, 60, 1000, 10)]
    [InlineData(10 * 3600 - 60, 60, 1000, 10)]       // justo en el hito
    [InlineData(10 * 3600, 60, 1000, null)]          // ya lo tenía
    [InlineData(11 * 3600, 60, 1000, null)]
    [InlineData(200 * 3600 - 30, 60, 100, 200)]      // repetición
    [InlineData(200 * 3600 - 30, 60, 0, null)]       // sin repetición
    [InlineData(50 * 3600 - 30, 60, 50, null)]       // la repetición no toca lo que está por debajo del último
    [InlineData(1000L * 3600 - 30, 60, 1000, 1000)]
    [InlineData(0, 100 * 3600, 0, 100)]              // dos de golpe: el más alto
    public void Crossed(long before, long seconds, int every, int? expected)
        => Assert.Equal(expected, WatchtimeMilestones.Crossed(before, before + seconds, List, every)?.Hours);

    [Fact(DisplayName = "Hitos: vacío usa la lista de Decatron, [] ninguna, y se ordena sin repetidos ni valores malos")]
    public void Parse()
    {
        Assert.Equal(WatchtimeMilestones.DefaultHours, WatchtimeMilestones.Parse("").Select(m => m.Hours));
        Assert.Equal(WatchtimeMilestones.DefaultHours, WatchtimeMilestones.Parse("{roto").Select(m => m.Hours));
        Assert.Empty(WatchtimeMilestones.Parse("[]"));
        Assert.Equal("[{\"hours\":5,\"message\":\"b\"},{\"hours\":9,\"message\":\"\"}]",
            WatchtimeMilestones.Serialize(new WatchtimeMilestones.Milestone[] { new(9, ""), new(5, "a"), new(5, " b "), new(0, "x"), new(999999, "x") }));
    }

    [Fact(DisplayName = "Hitos: texto propio, general o el de Decatron, con sus variables")]
    public void Text()
    {
        var m = new WatchtimeMilestones.Milestone(100, "");
        Assert.Equal("general", WatchtimeMilestones.Template(m, "general", "es"));
        Assert.Equal("propio", WatchtimeMilestones.Template(m with { Message = "propio" }, "general", "es"));
        Assert.Equal("🎉 ¡@ana llegó a 100 horas viendo el canal!", WatchtimeMilestones.Text(WatchtimeMilestones.Template(m, " ", "es"), m, "ana", 360030, null, "full", "es"));
        Assert.Equal("🎉 @ana has reached 1 hour watching the channel!", WatchtimeMilestones.Text(WatchtimeMilestones.DefaultMessage("en"), m with { Hours = 1 }, "ana", 3600, null, "full", "en"));
        Assert.Equal("ana 100 100 horas #3", WatchtimeMilestones.Text("{user} {hours} {total} {position}", m, "ana", 360030, 3, "hours_minutes", "es"));
    }
}
