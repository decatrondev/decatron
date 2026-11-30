using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Decatron.Core.Models.Promo;
using Decatron.Services.Promo;
using Xunit;

namespace Decatron.Tests;

/// <summary>Promociones, etapa 2 (F11a): plantillas propias del streamer (topes, galería, imágenes del dueño, variables propias y a qué promo llegan).</summary>
public class PromoOwnTemplatesTests
{
    private static readonly PromoOverlayLimits Limits = new();
    private static readonly PromoZone[] Zones = { new() { Key = "corner", IsEnabled = true }, new() { Key = "banner", IsEnabled = true }, new() { Key = "off", IsEnabled = false } };
    private static readonly HashSet<int> NoMedia = new();
    private static readonly HashSet<string> OwnerAssets = new() { "asset:12" };

    private static JsonObject Design() => PromoDesignValidatorTests.ValidDesign();
    private static JsonObject El(JsonObject d, int i) => d["elements"]![i]!.AsObject();

    private static List<string> Check(JsonObject d, string name = "Mi tarjeta", string zone = "corner", HashSet<int>? media = null, HashSet<string>? assets = null, string[]? vars = null) =>
        PromoOwnTemplates.Validate(name, zone, d.ToJsonString(), Limits, Zones, vars ?? new[] { "discord" }, media ?? NoMedia, assets ?? OwnerAssets);

    [Theory(DisplayName = "Promo plantillas propias: cantidad por tier (solo cantidades)")]
    [InlineData(null, 10)] [InlineData("free", 10)] [InlineData("supporter", 20)] [InlineData("premium", 40)] [InlineData("patrocinador", 80)] [InlineData("fundador", 200)] [InlineData("admin", 200)]
    public void Cantidades(string? tier, int max) => Assert.Equal(max, PromoOwnTemplates.MaxTemplates(tier));

    [Fact(DisplayName = "Promo plantillas propias: un diseño sano del dueño pasa con las reglas del streamer")]
    public void Valida() => Assert.Empty(Check(Design()));

    [Fact(DisplayName = "Promo plantillas propias: nombre obligatorio, corto y sin < >; zona activa")]
    public void NombreYZona()
    {
        Assert.Contains("tplNameRequired", Check(Design(), name: ""));
        Assert.Contains("tplNameTooLong", Check(Design(), name: new string('x', 61)));
        Assert.Contains("noAngleBrackets", Check(Design(), name: "<b>"));
        Assert.Contains("zoneInvalid", Check(Design(), zone: "off"));
        Assert.Contains("zoneInvalid", Check(Design(), zone: "nada"));
        Assert.Equal("Promo", PromoOwnTemplates.CleanName("  Pro\u0007mo "));
    }

    [Fact(DisplayName = "Promo plantillas propias: topes del dueño (lienzo, elementos, peso)")]
    public void Topes()
    {
        var d = Design(); d["canvas"]!["width"] = 1921;
        Assert.Contains("designCanvasRange", Check(d));
        d = Design(); d["canvas"]!["height"] = 1081;
        Assert.Contains("designCanvasRange", Check(d));
        d = Design(); d["canvas"]!["width"] = 1920; d["canvas"]!["height"] = 1080;
        Assert.Empty(Check(d));
        d = Design();
        var els = d["elements"]!.AsArray();
        var first = El(d, 0);
        for (var i = 0; i < 26; i++) { var c = first.DeepClone().AsObject(); c["id"] = $"x{i}"; els.Add(c); }
        Assert.Equal(31, els.Count);
        Assert.Contains("designTooManyElements", Check(d));
        // El dueño de la plataforma sigue con su tope de 60.
        Assert.DoesNotContain("designTooManyElements", PromoDesignValidator.Validate(d.ToJsonString()));
        var tight = new PromoOverlayLimits { OwnTplMaxKb = 8 };
        var big = Design(); var bigEls = big["elements"]!.AsArray();
        for (var i = 0; i < 20; i++) { var c = El(big, 3).DeepClone().AsObject(); c["id"] = $"t{i}"; c["template"] = new string('a', 390); bigEls.Add(c); }
        Assert.Contains("designTooLarge", PromoOwnTemplates.Validate("x", "corner", big.ToJsonString(), tight, Zones, null, NoMedia, OwnerAssets));
    }

    [Fact(DisplayName = "Promo plantillas propias: sin ajustes personalizables (slots)")]
    public void SinSlots()
    {
        var d = Design();
        d["slots"] = new JsonArray { new JsonObject { ["id"] = "s1", ["kind"] = "color", ["labelEs"] = "Color", ["labelEn"] = "Color", ["targets"] = new JsonArray() } };
        Assert.Contains("designSlotsNotAllowed", Check(d));
        d["slots"] = new JsonArray();
        Assert.Empty(Check(d));
    }

    [Fact(DisplayName = "Promo plantillas propias: imágenes de su galería (suyas) y del dueño (solo las que vienen en una plantilla del dueño)")]
    public void Imagenes()
    {
        var d = Design(); El(d, 1)["ref"] = "media:55";
        Assert.Contains("designMediaNotOwned", Check(d));
        Assert.Empty(Check(d, media: new HashSet<int> { 55 }));
        Assert.Equal(new HashSet<int> { 55 }, PromoDesignValidator.MediaIds(d.ToJsonString()));
        // El dueño no puede usar media: (no tiene galería de streamer).
        Assert.Contains("designImageRefInvalid", PromoDesignValidator.Validate(d.ToJsonString()));
        d = Design(); El(d, 1)["ref"] = "asset:99";
        Assert.Contains("designAssetNotAllowed", Check(d));
        d = Design(); El(d, 1)["ref"] = "builtin:mascot-hd";
        Assert.Empty(Check(d));
        d = Design(); El(d, 1)["ref"] = "media:abc";
        Assert.Contains("designImageRefInvalid", Check(d));
        Assert.Equal(new HashSet<string> { "asset:12" }, PromoOwnTemplates.AssetRefs(new[] { Design().ToJsonString(), null, "roto" }));
    }

    [Fact(DisplayName = "Promo plantillas propias: variables propias en los textos fijos, que se reemplazan al servir")]
    public void Variables()
    {
        var d = Design(); El(d, 3)["template"] = "Únete a {{discord}} · {{title}}";
        Assert.Empty(Check(d));
        Assert.Contains("designUnknownVariable", Check(d, vars: new string[0]));
        El(d, 3)["template"] = "{{otra2}}";
        Assert.Contains("designUnknownVariable", Check(d));
        // El dueño no puede usar variables propias.
        El(d, 3)["template"] = "{{discord}}";
        Assert.Contains("designUnknownVariable", PromoDesignValidator.Validate(d.ToJsonString()));

        El(d, 3)["template"] = "{{discord}} en {{channel}} {{borrada}}";
        var served = JsonNode.Parse(PromoOwnTemplates.ApplyCustomVariables(d.ToJsonString(), new Dictionary<string, string> { ["discord"] = "discord.gg/abc" }))!;
        Assert.Equal("discord.gg/abc en {{channel}} ", (string?)served["elements"]![3]!["template"]);
        Assert.Equal("{\"x\":1}", PromoOwnTemplates.ApplyCustomVariables("{\"x\":1}", new Dictionary<string, string>()));
    }

    [Fact(DisplayName = "Promo plantillas propias: una promo usa la suya solo si existe, es de su zona y el dueño no la ocultó")]
    public void ParaLaPromo()
    {
        var tpls = new[] { new PromoOwnTemplate { Id = 1, Zone = "corner" }, new PromoOwnTemplate { Id = 2, Zone = "banner" }, new PromoOwnTemplate { Id = 3, Zone = "corner", HiddenByAdmin = true } };
        PromoOwnTemplate? For(long? id) => PromoOwnTemplates.ForCard(new PromoOwnCard { Zone = "corner", OwnTemplateId = id }, tpls);
        Assert.Equal(1, For(1)?.Id);
        Assert.Null(For(2));
        Assert.Null(For(3));
        Assert.Null(For(9));
        Assert.Null(For(null));
    }

    [Fact(DisplayName = "Promo plantillas propias: rangos de los topes que fija el dueño")]
    public void RangosDelDueño()
    {
        Assert.Empty(PromoOwnTemplates.ValidateLimits(new PromoOverlayLimits()));
        Assert.Contains("ownTplCanvasRange", PromoOwnTemplates.ValidateLimits(new PromoOverlayLimits { OwnTplMaxWidth = 99 }));
        Assert.Contains("ownTplCanvasRange", PromoOwnTemplates.ValidateLimits(new PromoOverlayLimits { OwnTplMaxHeight = 2161 }));
        Assert.Contains("ownTplElementsRange", PromoOwnTemplates.ValidateLimits(new PromoOverlayLimits { OwnTplMaxElements = 61 }));
        Assert.Contains("ownTplKbRange", PromoOwnTemplates.ValidateLimits(new PromoOverlayLimits { OwnTplMaxKb = 97 }));
    }
}
