using Decatron.Core.Models;
using Decatron.Services.PlayerQueue;
using Xunit;

namespace Decatron.Tests;

/// <summary>Cola de jugadores F1: reglas puras (roles, Riot ID, argumentos de !unirse, orden, a quién llamar, espera, canjes, límites).</summary>
public class PlayerQueueRulesTests
{
    private static readonly string[] Lol = PlayerQueueRules.LolRoles;

    [Theory(DisplayName = "Cola: sinónimos de roles de LoL")]
    [InlineData("jg", "jungle")]
    [InlineData("Jungla", "jungle")]
    [InlineData("sup", "support")]
    [InlineData("soporte", "support")]
    [InlineData("bot", "adc")]
    [InlineData("MID", "mid")]
    [InlineData("top", "top")]
    [InlineData("medi", null)]
    public void LolRoles(string input, string? expected)
        => Assert.Equal(expected, PlayerQueueRules.NormalizeRole(input, PlayerQueueRules.GameLol, Lol));

    [Fact(DisplayName = "Cola: en otros juegos el rol tiene que ser uno del modo, sin sinónimos")]
    public void OtherGameRoles()
    {
        var roles = new[] { "constructor", "minero" };
        Assert.Equal("minero", PlayerQueueRules.NormalizeRole("Minero", PlayerQueueRules.GameOther, roles));
        Assert.Null(PlayerQueueRules.NormalizeRole("jg", PlayerQueueRules.GameOther, roles));
    }

    [Theory(DisplayName = "Cola: Riot ID válido")]
    [InlineData("Deca#LAS", true)]
    [InlineData("Deca Tron#LAN1", true)]
    [InlineData("Ño Ñandú#ES1", true)]
    [InlineData("De#LAS", false)]          // nombre corto
    [InlineData("Deca#L", false)]          // etiqueta corta
    [InlineData("Deca#LASXYZ", false)]     // etiqueta larga
    [InlineData("Deca", false)]
    [InlineData("#LAS", false)]
    [InlineData("Deca#", false)]
    [InlineData("Deca#LA-S", false)]
    public void RiotId(string s, bool ok) => Assert.Equal(ok, PlayerQueueRules.IsValidRiotId(s));

    [Fact(DisplayName = "Cola: argumentos de !unirse (Riot ID con espacios, rol al final, rol mal escrito)")]
    public void JoinArgs()
    {
        var a = PlayerQueueRules.ParseJoinArgs("Deca Tron#LAS jg", PlayerQueueRules.GameLol, Lol, true);
        Assert.Equal(("Deca Tron#LAS", "jungle", (string?)null), (a.GameAccount, a.Role, a.UnknownWord));

        a = PlayerQueueRules.ParseJoinArgs("mid", PlayerQueueRules.GameLol, Lol, true);
        Assert.Equal(((string?)null, "mid"), (a.GameAccount, a.Role));

        a = PlayerQueueRules.ParseJoinArgs("Deca#LAS", PlayerQueueRules.GameLol, Lol, true);
        Assert.Equal(("Deca#LAS", (string?)null), (a.GameAccount, a.Role));

        a = PlayerQueueRules.ParseJoinArgs("medi", PlayerQueueRules.GameLol, Lol, true);
        Assert.Equal("medi", a.UnknownWord);

        a = PlayerQueueRules.ParseJoinArgs("Deca#LAS medi", PlayerQueueRules.GameLol, Lol, true);
        Assert.Equal("medi", a.UnknownWord);

        // El rol también puede ir al principio (lo escribieron así en el chat de prueba).
        a = PlayerQueueRules.ParseJoinArgs("mid deca#deca", PlayerQueueRules.GameLol, Lol, true);
        Assert.Equal(("deca#deca", "mid", (string?)null), (a.GameAccount, a.Role, a.UnknownWord));
        a = PlayerQueueRules.ParseJoinArgs("sup Deca Tron#LAS", PlayerQueueRules.GameLol, Lol, true);
        Assert.Equal(("Deca Tron#LAS", "support"), (a.GameAccount, a.Role));
        // Si va al final, gana el final (un nombre que empieza con una palabra de rol no se rompe).
        a = PlayerQueueRules.ParseJoinArgs("Mid Laner#LAS top", PlayerQueueRules.GameLol, Lol, true);
        Assert.Equal(("Mid Laner#LAS", "top"), (a.GameAccount, a.Role));

        // ARAM (sin roles): el rol escrito se ignora.
        a = PlayerQueueRules.ParseJoinArgs("Deca#LAS mid", PlayerQueueRules.GameLol, new string[0], false);
        Assert.Equal(("Deca#LAS", (string?)null, (string?)null), (a.GameAccount, a.Role, a.UnknownWord));
        a = PlayerQueueRules.ParseJoinArgs("mid Deca#LAS", PlayerQueueRules.GameLol, new string[0], false);
        Assert.Equal(("Deca#LAS", (string?)null, (string?)null), (a.GameAccount, a.Role, a.UnknownWord));

        // Otro juego: todo lo que no es rol es la cuenta.
        a = PlayerQueueRules.ParseJoinArgs("Steve Minero minero", PlayerQueueRules.GameOther, new[] { "minero" }, true);
        Assert.Equal(("Steve Minero", "minero"), (a.GameAccount, a.Role));

        Assert.Equal(new PlayerQueueRules.JoinArgs(null, null, null), PlayerQueueRules.ParseJoinArgs("  ", PlayerQueueRules.GameLol, Lol, true));
    }

    private static PlayerQueueEntry E(long id, long key, bool prio = false, string? role = null)
        => new() { Id = id, SortKey = key, Prioritized = prio, Role = role, Status = QueueStatus.Waiting };

    [Fact(DisplayName = "Cola: con prioridad entra detrás del último con prioridad; sin prioridad, al final")]
    public void Insert()
    {
        var list = new List<PlayerQueueEntry> { E(1, 10, true), E(2, 20, true), E(3, 30), E(4, 40) };
        Assert.Equal(2, PlayerQueueRules.InsertIndex(list, true));
        Assert.Equal(4, PlayerQueueRules.InsertIndex(list, false));
        Assert.Equal(0, PlayerQueueRules.InsertIndex(new List<PlayerQueueEntry> { E(3, 30) }, true));
    }

    [Fact(DisplayName = "Cola: a quién llamar con roles faltantes (normal y estricto)")]
    public void PickNext()
    {
        var list = new List<PlayerQueueEntry> { E(1, 10, role: "mid"), E(2, 20, role: "support"), E(3, 30, role: "jungle") };
        Assert.Equal(1, PlayerQueueRules.PickNext(list, new List<string>(), true, false)!.Id);
        Assert.Equal(3, PlayerQueueRules.PickNext(list, new[] { "jungle" }, true, false)!.Id);
        Assert.Equal(1, PlayerQueueRules.PickNext(list, new[] { "top" }, true, false)!.Id);
        Assert.Null(PlayerQueueRules.PickNext(list, new[] { "top" }, true, true));
        Assert.Equal(1, PlayerQueueRules.PickNext(list, new[] { "jungle" }, false, false)!.Id); // el modo no usa roles
        Assert.Null(PlayerQueueRules.PickNext(new List<PlayerQueueEntry>(), new string[0], true, false));
    }

    [Fact(DisplayName = "Cola: espera tras jugar en partidas")]
    public void Wait()
    {
        var s = new PlayerQueueSettings { WaitMatches = 2 };
        Assert.Equal(0, PlayerQueueRules.WaitMatchesLeft(5, null, s));
        Assert.Equal(2, PlayerQueueRules.WaitMatchesLeft(5, 5, s));
        Assert.Equal(1, PlayerQueueRules.WaitMatchesLeft(6, 5, s));
        Assert.Equal(0, PlayerQueueRules.WaitMatchesLeft(7, 5, s));
        s.WaitAfterPlayEnabled = false;
        Assert.Equal(0, PlayerQueueRules.WaitMatchesLeft(5, 5, s));
    }

    [Fact(DisplayName = "Cola: canje de puntos al salir (jugó = cumplir, no jugó = devolver)")]
    public void Redemption()
    {
        Assert.Null(PlayerQueueRules.RedemptionOutcome(new PlayerQueueEntry()));
        Assert.Equal(RedemptionStates.Refund, PlayerQueueRules.RedemptionOutcome(new PlayerQueueEntry { RedemptionId = "r", RedemptionState = RedemptionStates.Pending }));
        Assert.Equal(RedemptionStates.Fulfill, PlayerQueueRules.RedemptionOutcome(new PlayerQueueEntry { RedemptionId = "r", RedemptionState = RedemptionStates.Pending, GamesThisTurn = 1 }));
        Assert.Equal(RedemptionStates.Refunded, PlayerQueueRules.RedemptionOutcome(new PlayerQueueEntry { RedemptionId = "r", RedemptionState = RedemptionStates.Refunded }));
    }

    [Fact(DisplayName = "Cola: límites por plan y ajustes dentro de rango")]
    public void Limits()
    {
        Assert.Equal((30, 5, 3, 30, false), Tuple(PlayerQueueTierLimits.ForTier("free")));
        Assert.Equal((60, 15, 10, 90, true), Tuple(PlayerQueueTierLimits.ForTier("supporter")));
        Assert.Equal((100, 30, 25, 365, true), Tuple(PlayerQueueTierLimits.ForTier("premium")));
        Assert.Equal((150, 50, 50, 730, true), Tuple(PlayerQueueTierLimits.ForTier("patrocinador")));
        Assert.True(PlayerQueueTierLimits.ForTier("admin").UnlimitedHistory);
        Assert.Equal("free", PlayerQueueTierLimits.ForTier("raro").Tier);

        var s = PlayerQueueSettingsRules.Normalize(new PlayerQueueSettings { MaxSize = 500, WaitMatches = 0, GamesPerTurn = 99, ReadyTimeoutMinutes = 0, MaxMissedCalls = -1 }, PlayerQueueTierLimits.ForTier("free"));
        Assert.Equal((30, 1, 20, 1, 0), (s.MaxSize, s.WaitMatches, s.GamesPerTurn, s.ReadyTimeoutMinutes, s.MaxMissedCalls));

        var round = PlayerQueueSettingsRules.Parse(PlayerQueueSettingsRules.Serialize(new PlayerQueueSettings { MaxSize = 7, SubsVipPriority = true }));
        Assert.Equal((7, true), (round.MaxSize, round.SubsVipPriority));
        Assert.Equal(20, PlayerQueueSettingsRules.Parse("{roto").MaxSize);
    }

    private static (int, int, int, int, bool) Tuple(PlayerQueueTierLimits l) => (l.MaxQueueSize, l.MaxCustomModes, l.MaxDesigns, l.HistoryDays, l.CanHidePromo);

    [Fact(DisplayName = "Cola: plantillas de LoL con los cupos acordados")]
    public void Templates()
    {
        var t = PlayerQueueRules.LolTemplates.ToDictionary(x => x.Key, x => x.Slots);
        Assert.Equal(new Dictionary<string, short> { ["soloq"] = 1, ["flex"] = 4, ["normal"] = 4, ["aram"] = 4, ["custom5v5"] = 9, ["arena"] = 1, ["clash"] = 4, ["urf"] = 4 }, t);
    }
}
