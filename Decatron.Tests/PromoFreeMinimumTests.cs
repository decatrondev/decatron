using Decatron.Core.Models.Promo;
using Decatron.Services.Promo;
using Xunit;

namespace Decatron.Tests;

/// <summary>Promociones, etapa 2 (F9): mínimo del plan gratis (la pieza fija sale cada N minutos durante unos segundos; los planes de pago no tienen mínimo).</summary>
public class PromoFreeMinimumTests
{
    private static readonly DateTime Now = new(2026, 11, 29, 20, 0, 0, DateTimeKind.Utc);
    private static PromoPiece P(long id, bool pinned = true, int duration = 30) => new() { Id = id, IsPinned = pinned, DurationSeconds = duration, Zone = "banner", Status = "published", Weight = 1, TemplateId = 14 };
    private static readonly PromoOverlayLimits L = new() { FreeMinIntervalMinutes = 15, FreeMinDurationSeconds = 10, MinDurationSeconds = 30, MaxDurationSeconds = 300 };

    [Theory(DisplayName = "Promo mínimo free: solo el plan gratis tiene mínimo")]
    [InlineData(null, true)] [InlineData("", true)] [InlineData("free", true)] [InlineData("FREE", true)]
    [InlineData("supporter", false)] [InlineData("premium", false)] [InlineData("patrocinador", false)] [InlineData("fundador", false)] [InlineData("admin", false)]
    public void SoloFree(string? tier, bool free) => Assert.Equal(free, PromoFreeMinimum.IsFree(tier));

    [Fact(DisplayName = "Promo mínimo free: la fija toca si nunca salió o si pasó el intervalo; antes no")]
    public void Vencimiento()
    {
        var last = new Dictionary<long, DateTime>();
        Assert.Equal(6, PromoFreeMinimum.Due(new[] { P(6) }, last, 15, Now)?.Id);
        last[6] = Now.AddMinutes(-14);
        Assert.Null(PromoFreeMinimum.Due(new[] { P(6) }, last, 15, Now));
        last[6] = Now.AddMinutes(-15);
        Assert.Equal(6, PromoFreeMinimum.Due(new[] { P(6) }, last, 15, Now)?.Id);
    }

    [Fact(DisplayName = "Promo mínimo free: ignora las piezas que no son fijas y elige la fija que lleva más tiempo sin salir")]
    public void EligeLaMasAtrasada()
    {
        var last = new Dictionary<long, DateTime> { [6] = Now.AddMinutes(-20), [8] = Now.AddMinutes(-40) };
        Assert.Equal(8, PromoFreeMinimum.Due(new[] { P(6), P(8), P(9, pinned: false) }, last, 15, Now)?.Id);
        Assert.Null(PromoFreeMinimum.Due(new[] { P(9, pinned: false) }, new Dictionary<long, DateTime>(), 15, Now));
    }

    [Fact(DisplayName = "Promo mínimo free: sale con la duración del mínimo (aparte del piso de los Topes) sin tocar el catálogo")]
    public void DuracionPropia()
    {
        var original = P(6, duration: 30);
        var m = PromoFreeMinimum.AsMandatory(original, L);
        Assert.Equal(10, m.DurationSeconds);
        Assert.Equal(30, original.DurationSeconds);
        Assert.True(m.IsPinned);
        Assert.Equal(60, PromoFreeMinimum.AsMandatory(original, new PromoOverlayLimits { FreeMinDurationSeconds = 999 }).DurationSeconds);
    }

    [Fact(DisplayName = "Promo mínimo free: una salida normal de la fija también reinicia el reloj del mínimo")]
    public void LaRotacionCuenta()
    {
        var s = new PromoPlayback.State();
        PromoPlayback.MarkShown(s, P(6), L, Now.AddMinutes(-5));
        Assert.Null(PromoFreeMinimum.Due(new[] { P(6) }, s.PinnedLastShown, 15, Now));
        PromoPlayback.MarkShown(s, P(7, pinned: false), L, Now);
        Assert.False(s.PinnedLastShown.ContainsKey(7));
    }

    [Fact(DisplayName = "Promo topes: intervalo 5-240 min y duración 3-60 s del mínimo free; proporción 0-10")]
    public void ValidacionTopes()
    {
        PromoOverlayLimits Ok() => new() { MinDurationSeconds = 5, MaxDurationSeconds = 60, MinScalePercent = 60, MaxScalePercent = 150, MaxZoneMargin = 600, BotPerOwn = 0, OwnMinIntervalMinutes = 5, FreeMinIntervalMinutes = 15, FreeMinDurationSeconds = 10 };
        Assert.Empty(PromoOverrides.ValidateLimits(Ok()));
        var a = Ok(); a.FreeMinIntervalMinutes = 4; Assert.Contains("freeMinIntervalRange", PromoOverrides.ValidateLimits(a));
        var b = Ok(); b.FreeMinDurationSeconds = 61; Assert.Contains("freeMinDurationRange", PromoOverrides.ValidateLimits(b));
        var c = Ok(); c.BotPerOwn = -1; Assert.Contains("botPerOwnRange", PromoOverrides.ValidateLimits(c));
    }
}
