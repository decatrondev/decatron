using System.Threading.Tasks;
using Decatron.Core.Models;
using Decatron.Core.Services.Moderation;
using Decatron.Services.Payments;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Decatron.Tests;

public class TipsRequestGuardTests
{
    private sealed class FakeWords : IModerationFilter
    {
        public string Key => BannedWordsFilter.FilterKey;
        public Task<FilterHit?> CheckAsync(ModerationMessage m, ModerationFilter c)
            => Task.FromResult(m.Text.ToLower().Contains("feo") ? new FilterHit { FilterKey = Key } : null);
    }

    private static TipsRequestGuard Guard() => new(new IModerationFilter[] { new FakeWords() }, new MemoryCache(new MemoryCacheOptions()), NullLogger<TipsRequestGuard>.Instance);
    private static TipsConfig Cfg(int cooldown = 0, bool filter = true) => new() { ChannelName = "Canal", CooldownSeconds = cooldown, BadWordsFilter = filter };

    [Fact]
    public async Task Palabra_prohibida_en_nombre_o_mensaje()
    {
        var g = Guard();
        Assert.Equal("message_blocked", await g.CheckAsync(Cfg(), "Ana", "algo FEO", "1.1.1.1"));
        Assert.Equal("message_blocked", await g.CheckAsync(Cfg(), "feo123", null, "1.1.1.1"));
        Assert.Null(await g.CheckAsync(Cfg(), "Ana", "hola", "1.1.1.1"));
        Assert.Null(await g.CheckAsync(Cfg(filter: false), "Ana", "algo feo", "1.1.1.1")); // filtro apagado
    }

    [Fact]
    public async Task Espera_despues_de_donar_por_ip_y_canal()
    {
        var g = Guard();
        var cfg = Cfg(cooldown: 60);
        Assert.Null(await g.CheckAsync(cfg, "Ana", null, "1.1.1.1"));
        g.MarkCompleted(cfg, "1.1.1.1");
        Assert.Equal("cooldown", await g.CheckAsync(cfg, "Ana", null, "1.1.1.1"));
        Assert.Null(await g.CheckAsync(cfg, "Ana", null, "2.2.2.2"));                     // otra persona
        Assert.Null(await g.CheckAsync(new TipsConfig { ChannelName = "otro", CooldownSeconds = 60 }, "Ana", null, "1.1.1.1")); // otro canal
    }

    [Fact]
    public async Task Sin_espera_configurada_no_bloquea()
    {
        var g = Guard();
        var cfg = Cfg(cooldown: 0);
        g.MarkCompleted(cfg, "1.1.1.1");
        Assert.Null(await g.CheckAsync(cfg, "Ana", null, "1.1.1.1"));
    }
}
