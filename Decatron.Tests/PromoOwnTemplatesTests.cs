using Microsoft.EntityFrameworkCore;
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

/// <summary>Promociones, etapa 2 (F11b): candado del plan gratis para la pieza obligatoria con plantilla propia.</summary>
public class PromoFreeLockTests
{
    private static readonly PromoOverlayLimits L = new(); // 60 %, título 20 px, QR 64 px, enlace 16 px
    private static JsonObject D() => PromoDesignValidatorTests.ValidDesign(); // lienzo 420×130: título {{title}} 30 px, QR 100×50
    private static JsonObject El(JsonObject d, int i) => d["elements"]![i]!.AsObject();
    private static List<string> Lock(JsonObject d, int botW = 420, int botH = 130) => PromoOwnTemplates.FreeLock(d.ToJsonString(), botW, botH, L);

    private static JsonObject Ok()
    {
        var d = D();
        El(d, 4)["width"] = 80; El(d, 4)["height"] = 80; El(d, 4)["x"] = 300; El(d, 4)["y"] = 20; // QR de 80 dentro del lienzo
        return d;
    }

    [Fact(DisplayName = "Promo candado free: con título y QR visibles y lienzo suficiente, cumple")]
    public void Cumple() => Assert.Empty(Lock(Ok()));

    [Fact(DisplayName = "Promo candado free: sin título, título apagado, transparente, chico, fuera del lienzo o parpadeando, no cumple")]
    public void Titulo()
    {
        void No(System.Action<JsonObject> m) { var d = Ok(); m(El(d, 3)); Assert.Contains("freeLockTitle", Lock(d)); }
        No(t => t["template"] = "{{body}}");
        No(t => t["enabled"] = false);
        No(t => t["opacity"] = 69);
        No(t => t["fontSize"] = 19);
        No(t => t["x"] = 330);
        No(t => t["x"] = -1);
        No(t => t["loop"]!["type"] = "blink");
        var ok = Ok(); El(ok, 3)["template"] = "Mira {{ Title }}"; Assert.Empty(Lock(ok));
    }

    [Fact(DisplayName = "Promo candado free: el enlace vale con un QR del tamaño mínimo o con un texto con {{link}}")]
    public void Enlace()
    {
        var d = Ok(); El(d, 4)["width"] = 63;
        Assert.Contains("freeLockLink", Lock(d));
        El(d, 4)["enabled"] = false;
        Assert.Contains("freeLockLink", Lock(d));
        var link = El(d, 3).DeepClone().AsObject(); link["id"] = "lk"; link["template"] = "{{link}}"; link["fontSize"] = 16; link["y"] = 60; link["height"] = 30;
        d["elements"]!.AsArray().Add(link);
        Assert.Empty(Lock(d));
        link["fontSize"] = 15;
        Assert.Contains("freeLockLink", Lock(d));
    }

    [Fact(DisplayName = "Promo candado free: el lienzo no puede ser menor que el % de la plantilla del bot")]
    public void Lienzo()
    {
        Assert.Empty(Lock(Ok(), 700, 216));                     // 420 = 60 % de 700; 130 ≥ 60 % de 216
        Assert.Contains("freeLockCanvas", Lock(Ok(), 701, 216));
        Assert.Contains("freeLockCanvas", Lock(Ok(), 420, 217));
        Assert.Equal(new[] { "freeLockTitle", "freeLockLink" }, PromoOwnTemplates.FreeLock("roto", 10, 10, L).Skip(0).Where(c => c != "freeLockCanvas"));
    }

    [Fact(DisplayName = "Promo candado free: rangos de los topes del dueño")]
    public void Rangos()
    {
        Assert.Contains("freeLockCanvasRange", PromoOwnTemplates.ValidateLimits(new PromoOverlayLimits { FreeLockCanvasPercent = 9 }));
        Assert.Contains("freeLockTextRange", PromoOwnTemplates.ValidateLimits(new PromoOverlayLimits { FreeLockTitlePx = 201 }));
        Assert.Contains("freeLockQrRange", PromoOwnTemplates.ValidateLimits(new PromoOverlayLimits { FreeLockQrPx = 15 }));
    }
}

/// <summary>Promociones, F11b: las funciones del dueño cruzan tenants (lista con usos, ocultar, imágenes de galería). Contra decatron_schema en una transacción revertida.</summary>
public class PromoOwnTemplatesDbTests
{
    private static string? Conn => System.Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
    private static Decatron.Data.DecatronDbContext Ctx(long tenant) => new(new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<Decatron.Data.DecatronDbContext>()
        .UseNpgsql(Decatron.Core.Interfaces.TenantNpgsql.Create(Conn, tenant)).Options);

    [Fact(DisplayName = "Promo plantillas propias: el dueño ve las de otro tenant con sus usos, las oculta y ve sus imágenes")]
    public async Task Moderacion()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        using var db = Ctx(9101);
        await using var tx = await db.Database.BeginTransactionAsync();
        const long user = 987654321;
        await db.Database.ExecuteSqlRawAsync($"INSERT INTO users (id, login, display_name, email, profile_image_url, offline_image_url, broadcaster_type, view_count, description, access_token, refresh_token, token_expiration, created_at, updated_at, is_active, unique_id) VALUES ({user}, 'prueba_f11b', 'zz', 'zz@x', '', '', '', 0, '', '', '', now(), now(), now(), true, 'zz-{user}')");
        var media = (await db.Database.SqlQueryRaw<int>($"INSERT INTO timer_media_files (channel_name, user_id, file_type, file_path, original_file_name, file_name, category, file_size, usage_count, uploaded_at, created_at) VALUES ('prueba_f11b', {user}, 'image', '/x/ClientApp/public/timerextensible/prueba_f11b/a.png', 'logo.png', 'a.png', 'general', 10, 1, now(), now()) RETURNING id AS \"Value\"").ToListAsync()).Single();
        var design = PromoDesignValidatorTests.ValidDesign(); design["elements"]![1]!["ref"] = $"media:{media}";
        var tpl = new PromoOwnTemplate { UserId = 987654321, Name = "Prueba", Zone = "corner", Design = design.ToJsonString() };
        db.PromoOwnTemplates.Add(tpl);
        await db.SaveChangesAsync();
        db.PromoOwnCards.Add(new PromoOwnCard { UserId = 987654321, Title = "x", Zone = "corner", OwnTemplateId = tpl.Id });
        await db.SaveChangesAsync();

        // Mismo connection/transacción, pero leído con el servicio como lo hace el admin (las funciones son SECURITY DEFINER).
        var svc = new PromoCatalogService(db, new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()));
        var row = Assert.Single(await svc.GetAllOwnTemplatesAsync(), r => r.Id == tpl.Id);
        Assert.Equal((9101L, 1, 0, false), (row.TenantId, row.CardsUsing, row.PiecesUsing, row.HiddenByAdmin));
        Assert.True(await svc.SetOwnTemplateHiddenAsync(tpl.Id, true));
        Assert.True((await svc.GetAllOwnTemplatesAsync()).Single(r => r.Id == tpl.Id).HiddenByAdmin);
        Assert.False(await svc.SetOwnTemplateHiddenAsync(-5, true));
        var img = (await svc.MediaPublicAsync(new[] { media }))[$"media:{media}"];
        Assert.Equal(("/timerextensible/prueba_f11b/a.png", "logo.png"), (img.Url, img.Name));
        await tx.RollbackAsync();
    }
}
