using System.Text.Json;
using Decatron.Core.Models;
using Decatron.Services.PlayerQueue;
using Xunit;

namespace Decatron.Tests;

/// <summary>Cola de jugadores F2: nombres de comandos, roles, textos con variables, !lista, choques de nombres y textos es/en completos.</summary>
public class PlayerQueueChatTests
{
    [Theory(DisplayName = "Cola chat: nombres de comando válidos")]
    [InlineData("!Unirse", "unirse")]
    [InlineData("  cola ", "cola")]
    [InlineData("jugar_ya", "jugar_ya")]
    [InlineData("únete", "únete")]
    [InlineData("dos palabras", null)]
    [InlineData("con-guion", null)]
    [InlineData("", null)]
    [InlineData("!", null)]
    [InlineData("abcdefghijklmnopqrstuvwxyz", null)]
    public void CleanName(string raw, string? expected) => Assert.Equal(expected, PlayerQueueChat.CleanName(raw));

    [Fact(DisplayName = "Cola chat: alias limpios, sin repetir, máximo 5; lista vacía apaga el comando")]
    public void CleanCommands()
    {
        var c = PlayerQueueChat.CleanCommands(new PlayerQueueCommandNames
        {
            Join = new() { "!Unirse", "unirse", "mal nombre", "a", "b", "c", "d", "e" },
            Leave = new(),
        });
        Assert.Equal(new[] { "unirse", "a", "b", "c", "d" }, c.Join);
        Assert.Empty(c.Leave);
        var map = PlayerQueueChat.BuildMap(c);
        Assert.Equal(QueueAction.Join, map["UNIRSE"]);
        Assert.False(map.ContainsKey("salir"));
        Assert.Equal("", PlayerQueueChat.Display(c.Leave));
        Assert.Equal("!unirse", PlayerQueueChat.Display(c.Join));
    }

    [Fact(DisplayName = "Cola chat: si dos acciones comparten nombre gana la primera y se avisa como choque")]
    public void SharedName()
    {
        var c = new PlayerQueueCommandNames { Join = new() { "cola" }, List = new() { "cola", "lista" } };
        Assert.Equal(QueueAction.Join, PlayerQueueChat.BuildMap(c)["cola"]);
        var conflicts = PlayerQueueChat.Conflicts(c, _ => false, Array.Empty<string>());
        Assert.Contains(("cola", "queue"), conflicts);
    }

    [Fact(DisplayName = "Cola chat: choques con comandos del bot y con comandos propios (con o sin «!»)")]
    public void Conflicts()
    {
        var c = new PlayerQueueCommandNames();
        var r = PlayerQueueChat.Conflicts(c, n => n == "!siguiente", new[] { "!lista", "Salir", "otro" });
        Assert.Contains(("siguiente", "bot"), r);
        Assert.Contains(("lista", "custom"), r);
        Assert.Contains(("salir", "custom"), r);
        Assert.DoesNotContain(r, x => x.Name == "unirse");
    }

    private static CommandContext Ctx(bool b = false, bool lead = false, bool mod = false, bool vip = false, bool sub = false)
        => new("u", "c", "!x", "1") { IsBroadcaster = b, IsLeadModerator = lead, IsModerator = mod, IsVip = vip, IsSubscriber = sub };

    [Fact(DisplayName = "Cola chat: niveles de rol con Lead Moderator entre mod y streamer")]
    public void Roles()
    {
        Assert.Equal(5, PlayerQueueChat.RoleLevel(Ctx(b: true)));
        Assert.Equal(4, PlayerQueueChat.RoleLevel(Ctx(lead: true)));
        Assert.Equal(3, PlayerQueueChat.RoleLevel(Ctx(mod: true)));
        Assert.Equal(2, PlayerQueueChat.RoleLevel(Ctx(vip: true)));
        Assert.Equal(1, PlayerQueueChat.RoleLevel(Ctx(sub: true)));
        Assert.Equal(0, PlayerQueueChat.RoleLevel(Ctx()));

        Assert.True(PlayerQueueChat.Reaches(4, "moderator"));   // Lead Moderator maneja la cola por defecto
        Assert.False(PlayerQueueChat.Reaches(3, "lead_moderator"));
        Assert.True(PlayerQueueChat.Reaches(0, "everyone"));
        Assert.False(PlayerQueueChat.Reaches(1, "vip"));
        Assert.True(PlayerQueueChat.IsManage(QueueAction.Next));
        Assert.False(PlayerQueueChat.IsManage(QueueAction.Ready));
    }

    [Fact(DisplayName = "Cola chat: textos con variables, apagados y recortados")]
    public void Render()
    {
        var vars = new Dictionary<string, string> { ["user"] = "ana", ["position"] = "3" };
        Assert.Equal("@ana #3 {otra}", PlayerQueueChat.Render("@{user} #{position} {otra}", vars));
        Assert.Equal("", PlayerQueueChat.Render("", vars));
        Assert.Equal("", PlayerQueueChat.Render("   ", vars));
        var largo = PlayerQueueChat.Render(new string('x', 600), vars);
        Assert.Equal(PlayerQueueChat.MaxChatLength, largo.Length);
        Assert.EndsWith("…", largo);
    }

    private static PlayerQueueEntry E(string name, string? role = null) => new() { DisplayName = name, Role = role, GameAccount = "Secreto#LAS" };

    [Fact(DisplayName = "Cola chat: !lista numera, corta con «y N más» y nunca muestra la cuenta de juego")]
    public void List()
    {
        var waiting = new List<PlayerQueueEntry> { E("ana", "mid"), E("beto"), E("caro", "jungle") };
        Assert.Equal("1. ana (mid), 2. beto, 3. caro (jungle)", PlayerQueueChat.FormatWaiting(waiting, 10, " … y {count} más"));
        Assert.Equal("1. ana (mid), 2. beto … y 1 más", PlayerQueueChat.FormatWaiting(waiting, 2, " … y {count} más"));
        Assert.DoesNotContain("Secreto", PlayerQueueChat.FormatWaiting(waiting, 10, ""));
    }

    [Theory(DisplayName = "Cola chat: !modo acepta el nombre simplificado")]
    [InlineData("SoloQ / Dúo", "soloqduo")]
    [InlineData("Personalizada 5v5", "personalizada5v5")]
    [InlineData("ARAM", "aram")]
    public void Simplify(string name, string expected) => Assert.Equal(expected, PlayerQueueChatHandler.Simplify(name));

    [Fact(DisplayName = "Cola chat: ajustes del chat normalizados (roles, mensajes desconocidos, modo de Kick)")]
    public void Normalize()
    {
        var s = PlayerQueueSettingsRules.Normalize(new PlayerQueueSettings
        {
            JoinRole = "raro", ManageRole = "everyone", KickFollowersMode = "x", ListMaxNames = 0, ListCooldownSeconds = 9999,
            Messages = new() { ["joined"] = "hola {user}", ["inventada"] = "x", ["left"] = new string('y', 900) },
            Commands = new PlayerQueueCommandNames { Join = new() { "Unirse", "mal nombre" } },
        }, PlayerQueueTierLimits.ForTier("free"));
        Assert.Equal(("everyone", "moderator", "open", 1, 300), (s.JoinRole, s.ManageRole, s.KickFollowersMode, s.ListMaxNames, s.ListCooldownSeconds));
        Assert.Equal(new[] { "joined", "left" }, s.Messages.Keys.OrderBy(k => k));
        Assert.Equal(PlayerQueueChat.MaxMessageLength, s.Messages["left"].Length);
        Assert.Equal(new[] { "unirse" }, s.Commands.Join);

        // Lo guardado sin «commands» conserva los nombres por defecto; con una lista vacía, ese comando queda apagado.
        var parsed = PlayerQueueSettingsRules.Parse("{\"commands\":{\"leave\":[]}}");
        Assert.Equal(new[] { "unirse", "cola" }, parsed.Commands.Join);
        Assert.Empty(parsed.Commands.Leave);
    }

    [Fact(DisplayName = "Cola chat: cada mensaje editable existe en español e inglés, y nada sobra")]
    public void MessagesComplete()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Decatron.csproj"))) dir = dir.Parent;
        Assert.NotNull(dir);
        foreach (var lang in new[] { "es", "en" })
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir!.FullName, "Resources", "bot-messages", lang + ".json")));
            var keys = doc.RootElement.GetProperty("playerqueue").EnumerateObject().Select(p => p.Name).ToHashSet();
            Assert.Equal(PlayerQueueChat.MessageKeys.OrderBy(k => k), keys.OrderBy(k => k));
        }
    }
}
