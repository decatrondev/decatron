using Decatron.Core.Functions;
using Decatron.Core.Resolvers;
using Xunit;

namespace Decatron.Tests;

public class RandomUserPickerTests
{
    private static Task<bool> NoExcluir(string _) => Task.FromResult(false);

    [Fact]
    public async Task Elige_PersonasDistintas_SinRepetir()
    {
        var chat = new[] { "ana", "luis", "rosa", "pedro", "sofia" };
        for (var semilla = 0; semilla < 200; semilla++)
        {
            var elegidas = await RandomUserPicker.PickAsync(chat, 3, NoExcluir, new Random(semilla));
            Assert.Equal(3, elegidas.Count);
            Assert.Equal(3, elegidas.Distinct().Count());
            Assert.All(elegidas, e => Assert.Contains(e, chat));
        }
    }

    [Fact]
    public async Task Nunca_EligeBotsDeLaLista()
    {
        var chat = new[] { "ana", "nightbot", "luis", "streamelements" };
        var bots = new HashSet<string> { "nightbot", "streamelements" };
        for (var semilla = 0; semilla < 200; semilla++)
        {
            var elegidas = await RandomUserPicker.PickAsync(chat, 2, l => Task.FromResult(bots.Contains(l)), new Random(semilla));
            Assert.Equal(new[] { "ana", "luis" }, elegidas.OrderBy(x => x));
        }
    }

    [Fact]
    public async Task ConMenosGenteQueLugares_RepiteSinAvisar()
    {
        var elegidas = await RandomUserPicker.PickAsync(new[] { "ana", "luis" }, 5, NoExcluir, new Random(1));
        Assert.Equal(5, elegidas.Count);
        Assert.Equal(2, elegidas.Distinct().Count());
        Assert.Equal(new[] { "ana", "luis" }, elegidas.Take(2).OrderBy(x => x));
    }

    [Fact]
    public async Task SoloBotsOChatVacio_DevuelveVacio()
    {
        Assert.Empty(await RandomUserPicker.PickAsync(Array.Empty<string>(), 2, NoExcluir, new Random(1)));
        Assert.Empty(await RandomUserPicker.PickAsync(new[] { "nightbot" }, 2, _ => Task.FromResult(true), new Random(1)));
    }

    [Fact]
    public async Task TodosPuedenSalir()
    {
        var chat = Enumerable.Range(0, 1500).Select(i => $"u{i}").ToArray();
        var vistos = new HashSet<string>();
        var rng = new Random(7);
        for (var i = 0; i < 20000; i++)
            vistos.Add((await RandomUserPicker.PickAsync(chat, 1, NoExcluir, rng))[0]);
        // más allá de los primeros 100 (antes solo se leía la primera página del chat)
        Assert.Contains(vistos, v => int.Parse(v[1..]) >= 1000);
    }

    [Theory]
    [InlineData("$(ruser) abraza a $(ruser)", new[] { "ruser" })]
    [InlineData("$(ruser1) se casa con $(ruser2) y $(ruser1) llora", new[] { "ruser1", "ruser2" })]
    [InlineData("$(ruser3) $(ruser) $(ruser10)", new[] { "ruser3", "ruser", "ruser10" })]
    [InlineData("$(ruser0) $(ruser100) $(rusers) $(user)", new string[0])]
    public void DetectaLasClaves(string texto, string[] esperadas)
    {
        Assert.Equal(esperadas, VariableResolver.FindRandomUserKeys(texto));
    }
}
