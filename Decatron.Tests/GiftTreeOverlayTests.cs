using System.Linq;
using System.Text.Json;
using Decatron.Core.Models;
using Decatron.Services.GiftTree;
using Xunit;

namespace Decatron.Tests;

/// <summary>Árbol de regalos A6: ajustes del overlay, voz de la apertura, tope de voces, metas cruzadas y contenido visible.</summary>
public class GiftTreeOverlayTests
{
    private static GiftTreeEvent Ev() => new() { MinAmountUsd = 1m, SizeMediumUsd = 5m, SizeLargeUsd = 10m, SizeGiantUsd = 50m };

    [Theory(DisplayName = "Árbol A6: errores de validación del overlay")]
    [InlineData("{\"settings\":{\"overlay\":{\"textShadow\":\"neon\"}}}", "invalid_overlay")]
    [InlineData("{\"settings\":{\"overlay\":{\"enter\":{\"type\":\"spin\"}}}}", "invalid_overlay")]
    [InlineData("{\"settings\":{\"overlay\":{\"exit\":{\"direction\":\"up\"}}}}", "invalid_overlay")]
    [InlineData("{\"settings\":{\"overlay\":{\"textColor\":\"red;background:url(x)\"}}}", "invalid_overlay")]
    [InlineData("{\"settings\":{\"overlay\":{\"font\":\"Inter'};\"}}}", "invalid_overlay")]
    [InlineData("{\"settings\":{\"overlay\":{\"theme\":null}}}", "invalid_overlay")]
    [InlineData("{\"settings\":{\"overlay\":{\"scene\":null}}}", "invalid_overlay")]
    [InlineData("{\"settings\":{\"overlay\":{\"giftAlert\":{\"title\":\"012345678901234567890123456789012345678901234567890123456789012345678901234567890\"}}}}", "overlay_text_too_long")]
    [InlineData("{\"settings\":{\"overlay\":{\"sceneStyle\":{\"mode\":\"jungle\"}}}}", "invalid_overlay")]
    [InlineData("{\"settings\":{\"overlay\":{\"starAlert\":{\"layout\":\"grid\"}}}}", "invalid_overlay")]
    [InlineData("{\"settings\":{\"overlay\":{\"openingStyle\":{\"layout\":\"left\"}}}}", "invalid_overlay")]
    [InlineData("{\"settings\":{\"overlay\":{\"sceneStyle\":{\"groundColor\":\"#fff;x\"}}}}", "invalid_overlay")]
    [InlineData("{\"settings\":{\"overlay\":{\"openingStyle\":null}}}", "invalid_overlay")]
    public void Invalid(string json, string error)
    {
        var input = JsonSerializer.Deserialize<GiftTreeEventInput>(json, GiftTreeSettingsRules.Json)!;
        Assert.Equal(error, GiftTreeSettingsRules.Validate(input, Ev()));
    }

    [Fact(DisplayName = "Árbol A6: un overlay parcial conserva los valores por defecto y se normaliza al rango")]
    public void Partial_And_Normalize()
    {
        var input = JsonSerializer.Deserialize<GiftTreeEventInput>(
            "{\"settings\":{\"overlay\":{\"alertSeconds\":500,\"maxVoicesInRow\":-3,\"volume\":140,\"scene\":{\"enabled\":true,\"x\":5000,\"y\":-9000,\"width\":10,\"height\":99999},\"giftAlert\":{\"title\":\"  ¡Regalo!  \",\"minUsd\":-4,\"iconSize\":900},\"openingStyle\":{\"shakeMs\":5,\"messageSize\":-1,\"drawingSize\":99},\"sceneStyle\":{\"mode\":\"snow\",\"snowDensity\":5000}}}}",
            GiftTreeSettingsRules.Json)!;
        Assert.Null(GiftTreeSettingsRules.Validate(input, Ev()));
        var s = GiftTreeSettingsRules.Normalize(input.Settings!);
        var o = s.Overlay;
        Assert.Equal(60, o.AlertSeconds);
        Assert.Equal(0, o.MaxVoicesInRow);
        Assert.Equal(100, o.Volume);
        Assert.Equal(40, o.Scene.Width);
        Assert.Equal(1080, o.Scene.Height);
        Assert.True(o.Scene.X <= 1900 && o.Scene.Y >= -1060);
        Assert.Equal("¡Regalo!", o.GiftAlert.Title);
        Assert.Equal(0m, o.GiftAlert.MinUsd);
        Assert.Equal(400, o.GiftAlert.IconSize);
        Assert.Equal(300, o.OpeningStyle.ShakeMs);
        Assert.Equal(0, o.OpeningStyle.MessageSize);
        Assert.Equal(80, o.OpeningStyle.DrawingSize);
        Assert.Equal("snow", o.SceneStyle.Mode);
        Assert.Equal(200, o.SceneStyle.SnowDensity);
        Assert.True(o.StarAlert.Enabled && o.OpeningStyle.BurstEnabled && o.SceneStyle.ShowUnder);
        // Lo que no vino queda con el valor por defecto
        Assert.Equal("Inter", o.Font);
        Assert.Equal(10, new GiftTreeOverlaySettings().MaxVoicesInRow);
        Assert.Equal(940, o.Opening.Width);
        // Ida y vuelta por el jsonb
        var back = GiftTreeSettingsRules.Parse(GiftTreeSettingsRules.Serialize(s));
        Assert.Equal(o.GiftAlert.Title, back.Overlay.GiftAlert.Title);
        Assert.Equal("snow", back.Overlay.SceneStyle.Mode);
        Assert.Equal(o.Scene.Height, back.Overlay.Scene.Height);
        // Ajustes viejos sin «overlay» reciben el de fábrica
        Assert.NotNull(GiftTreeSettingsRules.Parse("{\"openMode\":\"auto\"}").Overlay);
    }

    [Fact(DisplayName = "Árbol A6e: aviso de regalo nuevo con monto mínimo y apagable")]
    public void Gift_Alert_Min()
    {
        var o = new GiftTreeOverlaySettings();
        Assert.True(GiftTreeOverlayRules.ShouldAlertGift(o, 1m));
        o.GiftAlert.MinUsd = 5m;
        Assert.False(GiftTreeOverlayRules.ShouldAlertGift(o, 4.99m));
        Assert.True(GiftTreeOverlayRules.ShouldAlertGift(o, 5m));
        o.GiftAlert.Enabled = false;
        Assert.False(GiftTreeOverlayRules.ShouldAlertGift(o, 100m));
    }

    [Fact(DisplayName = "Árbol A6: voz solo con overlay conectado y dentro del tope seguido")]
    public void Speak()
    {
        Assert.True(GiftTreeOverlayRules.ShouldSpeak(true, true, 0, 10));
        Assert.True(GiftTreeOverlayRules.ShouldSpeak(true, true, 9, 10));
        Assert.False(GiftTreeOverlayRules.ShouldSpeak(true, true, 10, 10));
        Assert.False(GiftTreeOverlayRules.ShouldSpeak(true, false, 0, 10)); // sin OBS no se gastan créditos
        Assert.False(GiftTreeOverlayRules.ShouldSpeak(false, true, 0, 10));
        Assert.False(GiftTreeOverlayRules.ShouldSpeak(true, true, 0, 0));
    }

    [Fact(DisplayName = "Árbol A6: plantilla de voz y mensaje legible")]
    public void Template_And_Message()
    {
        Assert.Equal("¡Ana te dejó 5 USD para el día 24 en canal!",
            GiftTreeOverlayRules.FillTemplate("¡{username} te dejó {amount} para el día {day} en {channel}!", "Ana", "5 USD", 24, "canal"));
        Assert.Equal("Ana Ana", GiftTreeOverlayRules.FillTemplate("{userName}  {USERNAME}", "Ana", "", 1, ""));
        Assert.Equal("", GiftTreeOverlayRules.FillTemplate("  ", "Ana", "1", 1, "c"));

        var msg = "**Feliz** *Navidad* __a todos__\n- uno\n> cita\nmira https://clips.twitch.tv/abc ok";
        Assert.Equal("Feliz Navidad a todos. uno. cita. mira ok", GiftTreeOverlayRules.SpeakableMessage(msg, 200));
        var cut = GiftTreeOverlayRules.SpeakableMessage("palabra larga otra palabra más", 20);
        Assert.True(cut.Length <= 20);
        Assert.DoesNotContain("  ", cut);
        Assert.Equal("", GiftTreeOverlayRules.SpeakableMessage(null, 100));
        Assert.Equal("", GiftTreeOverlayRules.SpeakableMessage("hola", 0));

        Assert.Equal("5 USD", GiftTreeOverlayRules.FormatAmount(5m, "USD"));
        Assert.Equal("4500 CLP", GiftTreeOverlayRules.FormatAmount(4500m, "CLP"));
        Assert.Equal("2.50 PEN", GiftTreeOverlayRules.FormatAmount(2.5m, "PEN"));
    }

    [Fact(DisplayName = "Árbol A6: metas cruzadas por un pago y contenido de la apertura")]
    public void Goals_And_Content()
    {
        var goals = new[] { 5, 15, 30 }.Select(t => new GiftTreeGoal { Threshold = t, DecorationKey = "elf" }).ToList();
        Assert.Equal(new[] { 5 }, GiftTreeOverlayRules.GoalsCrossed(goals, 4, 5).Select(g => g.Threshold));
        Assert.Empty(GiftTreeOverlayRules.GoalsCrossed(goals, 5, 6));
        Assert.Equal(new[] { 15, 30 }, GiftTreeOverlayRules.GoalsCrossed(goals, 10, 40).Select(g => g.Threshold));

        var g = new GiftTreeGift { Status = GiftStatus.Opened, DrawingPath = "x.webp", DrawingStatus = "approved" };
        Assert.Equal((true, true), GiftTreeOverlayRules.OpeningContent(g));
        g.DrawingStatus = "pending";
        Assert.Equal((true, false), GiftTreeOverlayRules.OpeningContent(g)); // sin revisar no sale en directo
        g.DrawingStatus = "rejected";
        Assert.Equal((true, false), GiftTreeOverlayRules.OpeningContent(g));
        g.Hidden = true;
        Assert.Equal((false, false), GiftTreeOverlayRules.OpeningContent(g));
        Assert.Equal((false, false), GiftTreeOverlayRules.OpeningContent(new GiftTreeGift { Status = GiftStatus.Paid }));

        Assert.Equal(30, GiftTreeOverlayRules.TurnHold(0, 0).TotalSeconds);
        Assert.Equal(180, GiftTreeOverlayRules.TurnHold(100000, 10).TotalSeconds);
    }
}
