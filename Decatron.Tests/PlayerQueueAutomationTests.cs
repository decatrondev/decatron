using Decatron.Services.PlayerQueue;
using Xunit;

namespace Decatron.Tests;

/// <summary>Cola de jugadores F4: detector de fin de partida de LoL (Riot y Decatron Desktop).</summary>
public class PlayerQueueAutomationTests
{
    private static readonly DateTime T0 = new(2026, 12, 17, 22, 0, 0, DateTimeKind.Utc);

    [Fact(DisplayName = "Cola F4: Riot necesita 2 lecturas seguidas de «no está en partida»")]
    public void RiotTwoReadings()
    {
        var t = new LolMatchTracker();
        Assert.False(t.OnRiotReading(false, T0, 5));          // nunca estuvo en partida
        Assert.False(t.OnRiotReading(true, T0.AddMinutes(1), 5));
        Assert.False(t.OnRiotReading(false, T0.AddMinutes(2), 5)); // una sola lectura no alcanza
        Assert.False(t.OnRiotReading(true, T0.AddMinutes(3), 5));  // volvió a aparecer: se reinicia la cuenta
        Assert.False(t.OnRiotReading(false, T0.AddMinutes(4), 5));
        Assert.True(t.OnRiotReading(false, T0.AddMinutes(5), 5));  // fin
        Assert.False(t.OnRiotReading(false, T0.AddMinutes(6), 5)); // solo una vez
        Assert.False(t.WasInGame);
    }

    [Fact(DisplayName = "Cola F4: un error de Riot no cuenta ni borra lo anterior")]
    public void RiotErrorsIgnored()
    {
        var t = new LolMatchTracker();
        t.OnRiotReading(true, T0, 1);
        Assert.False(t.OnRiotReading(null, T0.AddMinutes(1), 1));
        Assert.True(t.WasInGame);
        Assert.False(t.OnRiotReading(false, T0.AddMinutes(2), 1));
        Assert.False(t.OnRiotReading(null, T0.AddMinutes(3), 1));
        Assert.Equal(1, t.NotInGameReadings);
        Assert.True(t.OnRiotReading(false, T0.AddMinutes(4), 1));
    }

    [Fact(DisplayName = "Cola F4: a Riot se le pregunta cada 60 s")]
    public void RiotEvery()
    {
        var t = new LolMatchTracker();
        Assert.True(t.RiotDue(T0));
        t.OnRiotReading(true, T0, 0);
        Assert.False(t.RiotDue(T0.AddSeconds(45)));
        Assert.True(t.RiotDue(T0.AddSeconds(60)));
    }

    [Fact(DisplayName = "Cola F4: Desktop termina al instante con postgame (o lobby si se saltó la pantalla de fin); none no cuenta")]
    public void Desktop()
    {
        var t = new LolMatchTracker();
        Assert.False(t.OnDesktopPhase("postgame", 2, T0)); // sin haber visto la partida
        Assert.False(t.OnDesktopPhase("lobby", 2, T0));    // antes de jugar: no es fin
        Assert.False(t.OnDesktopPhase("champselect", 2, T0));
        Assert.False(t.OnDesktopPhase("ingame", 2, T0));
        Assert.False(t.OnDesktopPhase("none", 2, T0));     // el Desktop se desconectó: no es fin
        Assert.True(t.WasInGame);
        Assert.True(t.OnDesktopPhase("postgame", 2, T0));
        Assert.False(t.OnDesktopPhase("postgame", 2, T0)); // solo una vez
        Assert.False(t.OnDesktopPhase("lobby", 2, T0));    // ni otra vez al volver al lobby

        // Saltó la pantalla de fin: de ingame directo a lobby (o a buscar otra partida) también es fin.
        foreach (var after in new[] { "lobby", "matchmaking", "champselect" })
        {
            var u = new LolMatchTracker();
            u.OnDesktopPhase("ingame", 3, T0);
            Assert.True(u.OnDesktopPhase(after, 3, T0));
        }
    }

    [Fact(DisplayName = "Cola F4: si alguien avanzó a mano durante la partida, no se avanza otra vez")]
    public void ManualAdvanceWins()
    {
        var t = new LolMatchTracker();
        t.OnDesktopPhase("ingame", 7, T0);
        Assert.False(t.OnDesktopPhase("postgame", 8, T0)); // el contador cambió: !siguiente durante la partida
        Assert.False(t.WasInGame);

        t.OnRiotReading(true, T0, 8);
        t.OnRiotReading(false, T0.AddMinutes(1), 9);
        Assert.False(t.OnRiotReading(false, T0.AddMinutes(2), 9));

        // La siguiente partida vuelve a contar normal.
        t.OnRiotReading(true, T0.AddMinutes(3), 9);
        t.OnRiotReading(false, T0.AddMinutes(4), 9);
        Assert.True(t.OnRiotReading(false, T0.AddMinutes(5), 9));
    }
    [Fact(DisplayName = "Cola F5: el inicio de la partida sale de Riot si lo da; si no, de la primera vez que se la vio")]
    public void MatchStartTime()
    {
        var t = new LolMatchTracker();
        t.OnRiotReading(true, T0.AddMinutes(2), 1, T0);
        Assert.Equal(T0, t.MatchStartedAt);
        t.OnRiotReading(true, T0.AddMinutes(3), 1, T0.AddMinutes(1)); // una lectura posterior no la corre hacia adelante
        Assert.Equal(T0, t.MatchStartedAt);

        var d = new LolMatchTracker();
        d.OnDesktopPhase("ingame", 1, T0.AddMinutes(5));
        d.OnDesktopPhase("ingame", 1, T0.AddMinutes(6));
        Assert.Equal(T0.AddMinutes(5), d.MatchStartedAt);
    }

    [Fact(DisplayName = "Cola F5: quien entró al grupo con la partida empezada no la suma; a mano cuenta para todos")]
    public void CountsForMatch()
    {
        Assert.True(PlayerQueueRules.CountsForMatch(T0, null));
        Assert.True(PlayerQueueRules.CountsForMatch(null, T0));
        Assert.True(PlayerQueueRules.CountsForMatch(T0, T0));
        Assert.True(PlayerQueueRules.CountsForMatch(T0.AddMinutes(-1), T0));
        Assert.False(PlayerQueueRules.CountsForMatch(T0.AddSeconds(1), T0));
    }
}
