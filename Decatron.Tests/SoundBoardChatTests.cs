using Decatron.Core.Models;
using Decatron.Services.SoundLibrary;
using Xunit;

namespace Decatron.Tests;

/// <summary>Biblioteca de sonidos F4.2: reglas puras del comando del chat (!pedo, !sonido nombre, !sonidos).</summary>
public class SoundBoardChatTests
{
    private static readonly BoardCommandSettings S = BoardCommandSettings.Default;

    private static SoundBoardButton B(long id, string name, string? cmd, bool cmdOn = true) => new() { Id = id, Name = name, Command = cmd, CommandEnabled = cmdOn };

    [Fact(DisplayName = "Biblioteca F4.2: valores base y lectura de los ajustes del comando")]
    public void Settings()
    {
        Assert.Equal((true, "sonido", "sound", "subs", 120, 30, "sonidos"),
            (S.Enabled, S.Name, string.Join(",", S.Aliases), S.Role, S.UserCooldownS, S.SoundCooldownS, S.ListCommand));
        Assert.Equal(S, BoardCommandSettings.Parse(null));
        Assert.Equal(S, BoardCommandSettings.Parse("{\"showAdult\":true}"));
        var c = BoardCommandSettings.Parse("{\"command\":{\"enabled\":false,\"name\":\"!Sfx\",\"aliases\":[\"s\",\"S\",\"!!\"],\"role\":\"vip\",\"userCooldownS\":-5,\"soundCooldownS\":999999,\"listCommand\":\"lista\"}}");
        Assert.Equal((false, "sfx", "s", "vip", 0, SoundBoardRules.CooldownMaxS, "lista"),
            (c.Enabled, c.Name, string.Join(",", c.Aliases), c.Role, c.UserCooldownS, c.SoundCooldownS, c.ListCommand));
        Assert.Equal("subs", BoardCommandSettings.Parse("{\"command\":{\"role\":\"admins\"}}").Role);
        Assert.Equal(S, BoardCommandSettings.Parse("no es json"));
    }

    [Fact(DisplayName = "Biblioteca F4.2: !sonidos y !sonido solos dan la lista; !sonido nombre y !pedo piden un botón")]
    public void ParseAndFind()
    {
        Assert.Equal(BoardChatKind.List, SoundBoardChat.Parse("!sonidos", S).Kind);
        Assert.Equal(BoardChatKind.List, SoundBoardChat.Parse("!sonido", S).Kind);
        Assert.Equal(BoardChatKind.List, SoundBoardChat.Parse("  !SOUND  ", S).Kind);
        Assert.Equal(new BoardChatIntent(BoardChatKind.Play, "Aplausos fuertes", true), SoundBoardChat.Parse("!sonido Aplausos fuertes", S));
        Assert.Equal(new BoardChatIntent(BoardChatKind.Play, "pedo", false), SoundBoardChat.Parse("!Pedo y algo más", S));
        Assert.Equal(BoardChatKind.None, SoundBoardChat.Parse("hola !pedo", S).Kind);
        Assert.Equal(BoardChatKind.None, SoundBoardChat.Parse("!", S).Kind);

        var buttons = new List<SoundBoardButton> { B(1, "Aplausos fuertes", null), B(2, "Pedo", "pedo"), B(3, "Risa", "risa", cmdOn: false), B(4, "Bocina", "aplausos") };
        Assert.Equal(2, SoundBoardChat.Find(buttons, SoundBoardChat.Parse("!pedo", S))!.Id);
        Assert.Equal(2, SoundBoardChat.Find(buttons, SoundBoardChat.Parse("!sonido pedo", S))!.Id);
        Assert.Equal(2, SoundBoardChat.Find(buttons, SoundBoardChat.Parse("!sonido !Pedo", S))!.Id);
        Assert.Equal(1, SoundBoardChat.Find(buttons, SoundBoardChat.Parse("!sonido  aplausos   FUERTES", S))!.Id); // por nombre
        Assert.Equal(4, SoundBoardChat.Find(buttons, SoundBoardChat.Parse("!sonido aplausos", S))!.Id);             // el comando gana al nombre
        Assert.Null(SoundBoardChat.Find(buttons, SoundBoardChat.Parse("!risa", S)));                                // comando apagado en el botón
        Assert.Null(SoundBoardChat.Find(buttons, SoundBoardChat.Parse("!sonido risa", S)));
        Assert.Null(SoundBoardChat.Find(buttons, SoundBoardChat.Parse("!nada", S)));
    }

    [Fact(DisplayName = "Biblioteca F4.2: niveles de rol (Lead Moderators y el canal siempre pueden) y lista para el chat")]
    public void RolesAndList()
    {
        CommandContext C(bool b = false, bool lead = false, bool mod = false, bool vip = false, bool sub = false)
            => new("u", "c", "!x", "1") { IsBroadcaster = b, IsLeadModerator = lead, IsModerator = mod, IsVip = vip, IsSubscriber = sub };
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, SoundBoardRules.Roles.Select(SoundBoardChat.Need).ToArray());
        Assert.Equal(0, SoundBoardChat.Level(C(), false));
        Assert.Equal(1, SoundBoardChat.Level(C(), true));
        Assert.Equal(2, SoundBoardChat.Level(C(sub: true), false));
        Assert.Equal(3, SoundBoardChat.Level(C(vip: true, sub: true), false));
        Assert.Equal(4, SoundBoardChat.Level(C(lead: true), false));
        Assert.Equal(4, SoundBoardChat.Level(C(mod: true), false));
        Assert.Equal(5, SoundBoardChat.Level(C(b: true), false));
        Assert.True(SoundBoardChat.Level(C(lead: true), false) >= SoundBoardChat.Need("mods"));

        var text = SoundBoardChat.ListText("🔊 Sonidos: ", new[] { B(1, "Aplausos", null), B(2, "Pedo", "pedo") }, "sonido");
        Assert.Equal("🔊 Sonidos: Aplausos, !pedo · !sonido <nombre>", text);
        var many = Enumerable.Range(1, 200).Select(i => B(i, "x", "sonido_numero_" + i)).ToList();
        var cut = SoundBoardChat.ListText("🔊 Sonidos: ", many, "sonido");
        Assert.True(cut.Length <= SoundBoardChat.MaxChatLength);
        Assert.Contains("(+", cut);
    }
}
