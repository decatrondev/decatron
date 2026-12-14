using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using Decatron.Core.Models;
using Decatron.Services.GiftTree;
using Xunit;

namespace Decatron.Tests;

/// <summary>Árbol de regalos A3: validación de lo que manda el panel y activación con medio de pago.</summary>
public class GiftTreeSettingsTests
{
    private static GiftTreeEvent Ev() => new() { MinAmountUsd = 1m, SizeMediumUsd = 5m, SizeLargeUsd = 10m, SizeGiantUsd = 50m };

    [Theory(DisplayName = "Árbol A3: errores de validación del panel")]
    [InlineData("{\"status\":\"live\"}", "invalid_status")]
    [InlineData("{\"timeZone\":\"Marte/Base\"}", "invalid_time_zone")]
    [InlineData("{\"unlockMinute\":1440}", "invalid_unlock_time")]
    [InlineData("{\"minAmountUsd\":0.5}", "min_below_platform")]
    [InlineData("{\"minAmountUsd\":6}", "invalid_sizes")]
    [InlineData("{\"sizeLargeUsd\":5}", "invalid_sizes")]
    [InlineData("{\"sizeGiantUsd\":20000}", "amount_too_large")]
    [InlineData("{\"treeVariant\":\"otro\"}", "invalid_tree")]
    [InlineData("{\"scene\":\"otra\"}", "invalid_scene")]
    [InlineData("{\"settings\":{\"openMode\":\"nunca\"}}", "invalid_open_mode")]
    [InlineData("{\"settings\":{\"moderatorRoles\":[\"vip\"]}}", "invalid_roles")]
    [InlineData("{\"settings\":{\"reminderHours\":[0]}}", "invalid_reminder_hours")]
    [InlineData("{\"settings\":{\"reminderHours\":[1,2,3,4,5,6,7]}}", "invalid_reminder_hours")]
    [InlineData("{\"goals\":[{\"threshold\":5,\"decorationKey\":\"elf\"},{\"threshold\":5,\"decorationKey\":\"snow\"}]}", "duplicate_goal")]
    [InlineData("{\"goals\":[{\"threshold\":0,\"decorationKey\":\"elf\"}]}", "invalid_goal")]
    [InlineData("{\"goals\":[{\"threshold\":3,\"decorationKey\":\"dragon\"}]}", "invalid_goal")]
    public void Invalid(string json, string error)
    {
        var input = JsonSerializer.Deserialize<GiftTreeEventInput>(json, GiftTreeSettingsRules.Json)!;
        Assert.Equal(error, GiftTreeSettingsRules.Validate(input, Ev()));
    }

    [Fact(DisplayName = "Árbol A3: lo válido pasa; se normalizan roles y horas; activar exige un medio de pago")]
    public void Valid_And_Normalize()
    {
        var input = new GiftTreeEventInput
        {
            Status = "active", TimeZone = "America/Santiago", UnlockMinute = 20 * 60, MinAmountUsd = 2, SizeMediumUsd = 2, SizeLargeUsd = 10, SizeGiantUsd = 50,
            TreeVariant = "neon", Scene = "gamer",
            Settings = new GiftTreeSettings { OpenMode = "auto", ModeratorRoles = new() { "lead_moderator", "lead_moderator" }, ReminderHours = new() { 1, 3, 3 } },
            Goals = new List<GiftTreeGoalInput> { new() { Threshold = 10, DecorationKey = "elf" } },
        };
        Assert.Null(GiftTreeSettingsRules.Validate(input, Ev()));
        var n = GiftTreeSettingsRules.Normalize(input.Settings!);
        Assert.Equal(new[] { "lead_moderator" }, n.ModeratorRoles);
        Assert.Equal(new[] { 3, 1 }, n.ReminderHours);

        Assert.False(GiftTreeSettingsRules.CanActivate(false, false));
        Assert.True(GiftTreeSettingsRules.CanActivate(true, false));
        Assert.True(GiftTreeSettingsRules.CanActivate(false, true));
    }

    [Fact(DisplayName = "Árbol A3: ajustes guardados se leen igual; JSON roto da los valores por defecto")]
    public void RoundTrip()
    {
        var s = new GiftTreeSettings { OpenMode = "auto", ShowBrandOnOverlay = true, Voice = JsonDocument.Parse("{\"enabled\":true,\"voice\":\"Lupe\"}").RootElement };
        var back = GiftTreeSettingsRules.Parse(GiftTreeSettingsRules.Serialize(s));
        Assert.Equal("auto", back.OpenMode);
        Assert.True(back.ShowBrandOnOverlay);
        Assert.Equal("Lupe", back.Voice!.Value.GetProperty("voice").GetString());

        var def = GiftTreeSettingsRules.Parse("{roto");
        Assert.Equal("manual", def.OpenMode);
        Assert.False(def.ShowBrandOnOverlay);
        Assert.True(def.ShowQrOnOverlay);
        Assert.Equal(new[] { "moderator", "lead_moderator" }, def.ModeratorRoles);
    }

    [Fact(DisplayName = "Árbol A2: adorno solo en el árbol, envoltura en las demás zonas; claves únicas")]
    public void OrnamentCatalog()
    {
        Assert.True(GiftTreeCatalog.ValidOrnament("tree", "ball-red"));
        Assert.False(GiftTreeCatalog.ValidOrnament("tree", "wrap-red"));
        Assert.True(GiftTreeCatalog.ValidOrnament("under", "wrap-kraft"));
        Assert.True(GiftTreeCatalog.ValidOrnament("room", "wrap-gold"));
        Assert.False(GiftTreeCatalog.ValidOrnament("room", "bell"));
        Assert.False(GiftTreeCatalog.ValidOrnament("tree", null));
        Assert.False(GiftTreeCatalog.ValidOrnament("tree", "<script>"));
        var all = GiftTreeCatalog.Ornaments.Concat(GiftTreeCatalog.Wraps).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
    }
}
