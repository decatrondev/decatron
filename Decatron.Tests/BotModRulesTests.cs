using Decatron.Services;
using Xunit;

namespace Decatron.Tests;

public class BotModRulesTests
{
    private static TwitchApiService.ModeratorCallResult Ok(params string[] ids) => new(true, new HashSet<string>(ids), null);
    private static TwitchApiService.ModeratorCallResult Fail(string error) => TwitchApiService.ModeratorCallResult.Fail(error);

    [Fact]
    public void State_solo_afirma_lo_que_Twitch_confirma()
    {
        Assert.Equal("mod", BotModRules.State(Ok("9", "bot"), "bot"));
        Assert.Equal("not_mod", BotModRules.State(Ok("9"), "bot"));
        Assert.Equal("unknown", BotModRules.State(Fail("token_expired"), "bot"));
        Assert.Equal("unknown", BotModRules.State(Fail("twitch_503"), "bot"));
    }

    [Theory]
    [InlineData("already_mod", "ok")]
    [InlineData("missing_scope", "needs_login")]
    [InlineData("token_expired", "needs_login")]
    [InlineData("token_invalid", "needs_login")]
    [InlineData("user_banned", "banned")]
    [InlineData("is_vip", "vip")]
    [InlineData("rate_limited", "failed")]
    [InlineData("twitch_500", "failed")]
    public void Outcome_traduce_el_error(string error, string expected) => Assert.Equal(expected, BotModRules.Outcome(Fail(error)));

    [Fact]
    public void Outcome_ok() => Assert.Equal("ok", BotModRules.Outcome(Ok()));
}
