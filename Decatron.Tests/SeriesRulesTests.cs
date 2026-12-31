using System.Text.Json;
using Decatron.Core.Models;
using Decatron.Services.Series;
using Xunit;

namespace Decatron.Tests;

/// <summary>Series S1: reglas puras (validación, estados, límites y quién entra).</summary>
public class SeriesRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 29, 20, 0, 0, DateTimeKind.Utc);
    private static readonly SeriesRole No = new(false, false, 0, false);

    [Theory(DisplayName = "Series: dirección del servidor")]
    [InlineData("Play.MiServer.net:25565", "play.miserver.net:25565", true)]
    [InlineData(" 203.0.113.7 ", "203.0.113.7", true)]
    [InlineData("", null, true)]
    [InlineData(null, null, true)]
    [InlineData("localhost", null, false)]
    [InlineData("192.168.1.20", null, false)]
    [InlineData("10.0.0.4:25565", null, false)]
    [InlineData("172.20.0.4", null, false)]
    [InlineData("127.0.0.1", null, false)]
    [InlineData("mi server.net", null, false)]
    [InlineData("play.miserver.net:99999", null, false)]
    [InlineData("play.miserver.net:+25", null, false)]
    [InlineData("http://play.miserver.net", null, false)]
    [InlineData("1.2.3", null, false)]
    [InlineData("play.miserver.net --demo", null, false)]
    public void Address(string? raw, string? expected, bool valid)
    {
        Assert.Equal(expected, SeriesRules.NormalizeAddress(raw, out var ok));
        Assert.Equal(valid, ok);
    }

    [Fact(DisplayName = "Series: Apply valida, limpia y no toca nada si hay error")]
    public void Apply()
    {
        var s = new GameSeries { Name = "Antes" };
        Assert.Equal("invalid_name", SeriesRules.Apply(s, new SeriesInput { Name = " a " }));
        Assert.Equal("invalid_version", SeriesRules.Apply(s, new SeriesInput { Name = "Serie", McVersion = "latest" }));
        Assert.Equal("invalid_loader", SeriesRules.Apply(s, new SeriesInput { Name = "Serie", Loader = "rift" }));
        Assert.Equal("invalid_dates", SeriesRules.Apply(s, new SeriesInput { Name = "Serie", StartsAt = Now, EndsAt = Now }));
        Assert.Equal("invalid_address", SeriesRules.Apply(s, new SeriesInput { Name = "Serie", ServerAddress = "localhost" }));
        Assert.Equal("Antes", s.Name);

        Assert.Null(SeriesRules.Apply(s, new SeriesInput
        {
            Name = "  Mi\nserie ", MaxPlayers = 5000, McVersion = "26.4.1", Loader = "Fabric", Visibility = "raro", Rules = "Uno\r\nDos\u0007",
            Entry = new SeriesEntry { Mode = "nadie", MinSubTier = 9, Approval = "?", AllowNames = "@Ana, beto\nANA" },
        }));
        Assert.Equal(("Mi serie", (short)100, "26.4.1", "fabric", "link", "Uno\nDos"), (s.Name, s.MaxPlayers, s.McVersion, s.Loader, s.Visibility, s.Rules));
        var e = SeriesRules.ReadEntry(s.Entry);
        Assert.Equal(("everyone", 3, "manual", "ana,beto"), (e.Mode, e.MinSubTier, e.Approval, e.AllowNames));
        Assert.Equal("everyone", SeriesRules.ReadEntry("no es json").Mode);
    }

    [Fact(DisplayName = "Series: el corte de un texto largo no parte un emoji")]
    public void CutsEmojiWhole()
    {
        var s = new GameSeries();
        Assert.Null(SeriesRules.Apply(s, new SeriesInput { Name = new string('a', 59) + "🎮" }));
        Assert.Equal(new string('a', 59), s.Name);
    }

    [Fact(DisplayName = "Series: cambios de estado y límite de activas")]
    public void Status()
    {
        var free = SeriesTierLimits.ForTier("free");
        GameSeries S(string status, string version = "1.21.4") => new() { Status = status, McVersion = version };
        Assert.Equal("ok", SeriesRules.CanMove(S("draft"), "open", 0, free));
        Assert.Equal("need_version", SeriesRules.CanMove(S("draft", ""), "open", 0, free));
        Assert.Equal("active_limit", SeriesRules.CanMove(S("draft"), "open", 1, free));
        Assert.Equal("ok", SeriesRules.CanMove(S("draft"), "open", 1, SeriesTierLimits.ForTier("supporter")));
        // Cerrada ya cuenta como activa: reabrirla no pide otro lugar, aunque el plan haya bajado
        Assert.Equal("ok", SeriesRules.CanMove(S("closed"), "open", 5, free));
        Assert.Equal("ok", SeriesRules.CanMove(S("open"), "ended", 5, free));
        Assert.Equal("active_limit", SeriesRules.CanMove(S("ended"), "open", 1, free));
        Assert.Equal("invalid_status", SeriesRules.CanMove(S("draft"), "ended", 0, free));
        Assert.Equal("invalid_status", SeriesRules.CanMove(S("open"), "draft", 0, free));
        Assert.Equal("invalid_status", SeriesRules.CanMove(S("open"), "loquesea", 0, free));
    }

    [Fact(DisplayName = "Series: límites por plan crecen y admin vale como fundador")]
    public void Tiers()
    {
        var order = new[] { "free", "supporter", "premium", "patrocinador", "fundador" }.Select(SeriesTierLimits.ForTier).ToList();
        Assert.Equal(new[] { 1, 2, 3, 5, 10 }, order.Select(l => l.MaxActive));
        Assert.Equal(new[] { 3, 10, 25, 50, 100 }, order.Select(l => l.MaxSaved));
        Assert.Equal(new[] { 5, 10, 20, 30, 40 }, order.Select(l => l.MaxSponsors));
        Assert.Equal(10, SeriesTierLimits.ForTier("admin").MaxActive);
        Assert.Equal("free", SeriesTierLimits.ForTier("desconocido").Tier);
    }

    [Fact(DisplayName = "Series: requisito por rol, con lo que no se sabe")]
    public void Roles()
    {
        SeriesCheck C(string mode, params SeriesRole[] r) => SeriesRules.Check(new SeriesEntry { Mode = mode, MinSubTier = 2, MinFollowDays = 30 }, r, Now);
        Assert.Equal(SeriesCheck.Pass, C("everyone"));
        Assert.Equal(SeriesCheck.Fail, C("list", new SeriesRole(true, true, 3, true)));
        Assert.Equal(SeriesCheck.Fail, C("vip", No));
        Assert.Equal(SeriesCheck.Fail, C("vip", No with { SubTier = 3 }));
        Assert.Equal(SeriesCheck.Pass, C("vip", No with { Mod = true }));
        Assert.Equal(SeriesCheck.Fail, C("subscribers", No with { SubTier = 1 }));
        Assert.Equal(SeriesCheck.Pass, C("subscribers", No with { SubTier = 2 }));
        Assert.Equal(SeriesCheck.Pass, C("followers", No with { Follower = true, FollowedAt = Now.AddDays(-31) }));
        Assert.Equal(SeriesCheck.Fail, C("followers", No with { Follower = true, FollowedAt = Now.AddDays(-2) }));
        // Kick: se sabe que sigue, pero no desde cuándo
        Assert.Equal(SeriesCheck.Unknown, C("followers", No with { Follower = true }));
        Assert.Equal(SeriesCheck.Unknown, C("subscribers", No with { SubTier = null }));
        Assert.Equal(SeriesCheck.Unknown, C("mods", No with { Mod = null }));
        // Dos plataformas: basta con una; y si una no se sabe, no se da por «no»
        Assert.Equal(SeriesCheck.Pass, C("vip", No with { Vip = null }, No with { Vip = true }));
        Assert.Equal(SeriesCheck.Unknown, C("vip", No, No with { Vip = null }));
        Assert.Equal(SeriesCheck.Fail, C("vip")); // sin plataformas vinculadas
    }

    [Fact(DisplayName = "Series: qué pasa con una solicitud")]
    public void Decide()
    {
        var s = new GameSeries { Status = "open", MaxPlayers = 2 };
        var manual = new SeriesEntry { Mode = "vip" };
        var auto = new SeriesEntry { Mode = "vip", Approval = "auto" };
        Assert.Equal(("pending", false), SeriesRules.Decide(s, manual, false, SeriesCheck.Pass, 0));
        Assert.Equal(("accepted", false), SeriesRules.Decide(s, auto, false, SeriesCheck.Pass, 0));
        Assert.Equal(("full", false), SeriesRules.Decide(s, auto, false, SeriesCheck.Pass, 2));
        Assert.Equal(("pending", true), SeriesRules.Decide(s, auto, false, SeriesCheck.Unknown, 0));
        Assert.Equal(("not_eligible", false), SeriesRules.Decide(s, auto, false, SeriesCheck.Fail, 0));
        Assert.Equal(("accepted", false), SeriesRules.Decide(s, manual, true, SeriesCheck.Fail, 0));
        s.Status = "closed";
        Assert.Equal(("not_open", false), SeriesRules.Decide(s, auto, true, SeriesCheck.Pass, 0));
    }

    [Fact(DisplayName = "Series: bloqueos por persona, por nombre y por Minecraft")]
    public void Blocks()
    {
        var uuid = new string('a', 32);
        var p = new SeriesPerson(7, "twitch", "ana", "Ana", new[] { "ana", "ana_kick" }, uuid, "AnaMC");
        bool B(GameSeriesBlock b) => SeriesRules.IsBlocked(new[] { b }, 5, p);
        Assert.True(B(new() { Login = "otro", PersonId = 7 }));
        Assert.True(B(new() { Login = "ANA_kick" }));
        Assert.True(B(new() { Login = "otro", McUuid = uuid, SeriesId = 5 }));
        Assert.False(B(new() { Login = "ana", SeriesId = 6 }));
        Assert.False(B(new() { Login = "otro" }));
        Assert.Equal(uuid, SeriesRules.NormalizeUuid("AAAAAAAA-AAAA-AAAA-AAAA-AAAAAAAAAAAA"));
        Assert.Null(SeriesRules.NormalizeUuid("123"));
        Assert.Null(SeriesRules.CleanLogin("ana beto"));
        Assert.Equal("ana", SeriesRules.CleanLogin(" @Ana "));
    }

    [Fact(DisplayName = "Series: leer una versión de modpack de Modrinth")]
    public void Modrinth()
    {
        var v = JsonDocument.Parse("""{"id":"abcd1234","name":"","version_number":"1.2","version_type":"release","date_published":"2026-12-01T10:00:00Z","game_versions":["1.21.3","1.21.4","24w10a"],"loaders":["mrpack"],"mrpack_loaders":["fabric"]}""").RootElement;
        var r = ModrinthPacks.ReadVersion(v);
        Assert.Equal(("1.2", "fabric", 2), (r.Name, r.Loader, r.McVersions.Count));
    }
}
