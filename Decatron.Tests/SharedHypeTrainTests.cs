using System.Text.Json;
using TwitchLib.EventSub.Core.SubscriptionTypes.Channel;
using Xunit;

namespace Decatron.Tests;

/// <summary>Un Hype Train compartido trae los ids de los canales como texto; TwitchLib.EventSub.Core 3.0.0 los esperaba como número y descartaba el evento.</summary>
public class SharedHypeTrainTests
{
    private const string Event = """
        {"id":"a","broadcaster_user_id":"123","broadcaster_user_login":"canal","broadcaster_user_name":"Canal","level":3,"is_shared_train":true,
         "shared_train_participants":[{"broadcaster_user_id":"456","broadcaster_user_login":"otro","broadcaster_user_name":"Otro"}]}
        """;
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    [Fact(DisplayName = "Hype Train compartido: se leen inicio, progreso y final")]
    public void SharedTrainIsRead()
    {
        var begin = JsonSerializer.Deserialize<HypeTrainBeginV2>(Event, Options)!;
        Assert.Equal(("canal", 3), (begin.BroadcasterUserLogin, begin.Level));
        var progress = JsonSerializer.Deserialize<HypeTrainProgressV2>(Event, Options)!;
        Assert.Equal(("canal", 3), (progress.BroadcasterUserLogin, progress.Level));
        var end = JsonSerializer.Deserialize<HypeTrainEndV2>(Event, Options)!;
        Assert.Equal(("canal", 3), (end.BroadcasterUserLogin, end.Level));
    }
}
