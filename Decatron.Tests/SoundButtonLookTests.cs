using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Decatron.Hubs;
using Decatron.Services.SoundLibrary;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace Decatron.Tests;

public class SoundButtonLookTests
{
    [Fact(DisplayName = "Biblioteca: variables de los textos en una sola pasada y mensaje de chat que nunca es un comando")]
    public void Texts()
    {
        Assert.Equal("ana pidió Campana por 5 PEN en Tips", SoundTextVars.Fill("{usuario} pidió {sonido} por {monto} en {plataforma}", "ana", "Campana", 5m, "PEN", "web"));
        Assert.Equal("ana / Bell /  / Kick", SoundTextVars.Fill("{user} / {SOUND} / {amount} / {platform}", "ana", "Bell", null, null, "kick"));
        Assert.Equal("{sonido} x", SoundTextVars.Fill("{usuario} x", "{sonido}", "Campana", null, null, "twitch"));
        Assert.Equal("ban pepe", SoundTextVars.ForChat("/ban\npepe"));
        Assert.Equal("sonido vaciar", SoundTextVars.ForChat(" !/.sonido  vaciar"));
        Assert.Null(SoundTextVars.ForChat(" / ! "));
        Assert.Equal(SoundTextVars.ChatMaxChars, SoundTextVars.ForChat(new string('a', 900))!.Length);
    }

    [Fact(DisplayName = "Biblioteca: el mensaje de chat es el general (apagado de base), el propio del botón o ninguno")]
    public void Chat()
    {
        var off = BoardChatMessage.Parse("{\"rewardsUseLimits\":true}"); var on = BoardChatMessage.Parse("{\"chat\":{\"enabled\":true,\"text\":\"Suena {sonido}\"}}");
        Assert.Null(off.For("{}")); Assert.Null(off.For(null)); Assert.Null(BoardChatMessage.Parse("roto").For("{}"));
        Assert.Equal("Suena {sonido}", on.For("{\"chat\":\"global\"}"));
        Assert.Null(on.For("{\"chat\":\"none\"}"));
        Assert.Equal("propio", off.For("{\"chat\":\"custom\",\"chatText\":\"propio\"}"));
        Assert.Null(off.For("{\"chat\":\"custom\",\"chatText\":\" \"}"));
        Assert.Equal(on, BoardChatMessage.Parse(JsonSerializer.Serialize(new { chat = on.ToJson() })));
    }

    [Fact(DisplayName = "Biblioteca: «Personalizar este botón» reemplaza texto y entrada solo si está encendido")]
    public void Look()
    {
        const string s = "\"animation\":\"animation\",\"animationType\":\"zoom\",\"animationSpeed\":\"fast\",\"animationText\":\"hola\"}";
        Assert.Equal(SoundButtonLook.General, SoundButtonLook.Parse("{\"custom\":false," + s));
        Assert.Equal(new SoundButtonLook("hola", "zoom", "fast"), SoundButtonLook.Parse("{\"custom\":true," + s));
        Assert.Equal(new SoundButtonLook("hola", null, null), SoundButtonLook.Parse("{\"custom\":true," + s.Replace("\"animation\":\"animation\"", "\"animation\":\"global\"")));
        Assert.Null(SoundButtonLook.Parse("{\"custom\":true,\"animation\":\"animation\",\"animationType\":\"javascript\"}").AnimationType);

        static JsonElement One(string json) => Assert.Single(JsonDocument.Parse(json).RootElement.EnumerateArray());
        var own = One(SoundButtonLook.OwnLines("[{\"text\":\"a\",\"enabled\":false,\"x\":1},{\"Text\":\"b\",\"Enabled\":true,\"x\":7,\"fontSize\":30}]", "mi \"texto\""));
        Assert.Equal(("mi \"texto\"", true, 7, 30), (own.GetProperty("text").GetString()!, own.GetProperty("enabled").GetBoolean(), own.GetProperty("x").GetInt32(), own.GetProperty("fontSize").GetInt32()));
        Assert.False(own.TryGetProperty("Text", out _));
        Assert.Equal(1, One(SoundButtonLook.OwnLines("[{\"text\":\"a\",\"enabled\":false,\"x\":1}]", "t")).GetProperty("x").GetInt32()); // todas ocultas
        foreach (var empty in new[] { null, "[]", "roto", "{}" }) Assert.Equal("t", One(SoundButtonLook.OwnLines(empty, "t")).GetProperty("text").GetString());
    }

    [Fact(DisplayName = "Biblioteca: imágenes por contenido real; la miniatura se achica y la misma imagen no se guarda dos veces")]
    public void Images()
    {
        var root = Directory.CreateTempSubdirectory("deca-img").FullName;
        try
        {
            using var img = new Image<Rgba32>(900, 450); using var ms = new MemoryStream(); img.SaveAsPng(ms); var png = ms.ToArray();
            var (path, error) = SoundButtonImage.Save(png, false, 42, root);
            Assert.Null(error); Assert.StartsWith("/uploads/soundalerts/lib/42/", path); Assert.EndsWith(".png", path);
            Assert.Equal(png, File.ReadAllBytes(Path.Combine(root, path!.TrimStart('/'))));
            Assert.Equal(path, SoundButtonImage.Save(png, false, 42, root).Path);
            var thumb = SoundButtonImage.Save(png, true, 42, root).Path!;
            var info = Image.Identify(Path.Combine(root, thumb.TrimStart('/')));
            Assert.Equal((320, 160), (info.Width, info.Height)); Assert.EndsWith(".webp", thumb);
            Assert.Equal(2, Directory.GetFiles(root, "*", SearchOption.AllDirectories).Length);
            Assert.Equal("not_image", SoundButtonImage.Save(System.Text.Encoding.UTF8.GetBytes("<svg onload=alert(1)>"), false, 42, root).Error);
            Assert.Equal("empty", SoundButtonImage.Save(Array.Empty<byte>(), true, 42, root).Error);
            Assert.Equal("image_too_large", SoundButtonImage.Save(new byte[SoundButtonImage.MaxBytes + 1], true, 42, root).Error);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact(DisplayName = "Biblioteca: el mensaje de chat sale una sola vez, cuando el overlay avisa que empezó")]
    public void ChatOnce()
    {
        var id = Guid.NewGuid().ToString("N"); var now = DateTime.UtcNow;
        SoundStarts.Sent(id, new SoundStart("canal_" + id, "canal_" + id, "Campana", "ana", "twitch", now, "canal", "hola"));
        Assert.Null(SoundStarts.Started(id, "v2:otro", now, out var none)); Assert.Null(none);
        Assert.NotNull(SoundStarts.Started(id, "v2:canal_" + id, now, out var s)); Assert.Equal(("canal", "hola"), (s!.ChatChannel, s.ChatText));
        Assert.Null(SoundStarts.Started(id, "v2:canal_" + id, now, out var again)); Assert.Null(again);
    }
}
