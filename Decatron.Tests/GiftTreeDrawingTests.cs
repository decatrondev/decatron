using System;
using System.IO;
using System.Text.Json;
using Decatron.Core.Models;
using Decatron.Services.GiftTree;
using Xunit;

namespace Decatron.Tests;

/// <summary>Árbol de regalos A4d: dibujo del regalo (reglas puras) y lugar del árbol en la imagen de vista previa.</summary>
public class GiftTreeDrawingTests
{
    private static readonly DateTime Now = new(2026, 12, 12, 15, 0, 0, DateTimeKind.Utc);

    private static GiftTreeEvent Ev() => new()
    {
        Id = 1, Year = 2026, Month = 12, FirstDay = 1, LastDay = 25, Status = "active", TimeZone = "America/Lima", Currency = "USD",
    };

    private static GiftTreeGift Gift(Action<GiftTreeGift>? f = null)
    {
        var g = new GiftTreeGift { Id = 9, EventId = 1, Day = 20, DonorPlatform = "twitch", DonorUserId = "555", Status = GiftStatus.Paid, DrawingPath = "x.webp", DrawingStatus = "pending" };
        f?.Invoke(g);
        return g;
    }

    [Fact(DisplayName = "Árbol A4d: el dibujo llega como data:URL PNG o WebP y con tope de tamaño")]
    public void Decode()
    {
        Assert.Null(GiftTreeDrawing.Decode("data:image/png;base64," + Convert.ToBase64String(new byte[] { 1, 2, 3 }), out var b));
        Assert.Equal(3, b.Length);
        Assert.Null(GiftTreeDrawing.Decode("data:image/webp;base64,AQID", out _));
        Assert.Equal("drawing_missing", GiftTreeDrawing.Decode(null, out _));
        Assert.Equal("drawing_format", GiftTreeDrawing.Decode("data:image/svg+xml;base64,AQID", out _));
        Assert.Equal("drawing_format", GiftTreeDrawing.Decode("data:image/png;base64,%%%", out _));
        Assert.Equal("drawing_too_big", GiftTreeDrawing.Decode("data:image/png;base64," + new string('A', GiftTreeDrawing.MaxDataUrlChars), out _));
        Assert.True(GiftTreeDrawing.SizeOk(600, 400));
        Assert.False(GiftTreeDrawing.SizeOk(6000, 4000));
    }

    [Fact(DisplayName = "Árbol A4d: quién ve el dibujo (dueño y autor siempre; el resto aprobado y abierto)")]
    public void Visibility()
    {
        var owner = new GiftViewer(true, null);
        var author = new GiftViewer(false, "twitch:555");
        var other = new GiftViewer(false, "twitch:777");
        var anon = new GiftViewer(false, null);
        Assert.True(GiftTreeDrawing.CanSee(Gift(), owner));
        Assert.True(GiftTreeDrawing.CanSee(Gift(), author));
        Assert.False(GiftTreeDrawing.CanSee(Gift(), other));                                         // pendiente
        Assert.False(GiftTreeDrawing.CanSee(Gift(g => g.DrawingStatus = "approved"), anon));           // aprobado pero sin abrir
        Assert.True(GiftTreeDrawing.CanSee(Gift(g => { g.DrawingStatus = "approved"; g.Status = GiftStatus.Opened; }), anon));
        Assert.False(GiftTreeDrawing.CanSee(Gift(g => { g.DrawingStatus = "approved"; g.Status = GiftStatus.Opened; g.Hidden = true; }), anon));
        Assert.False(GiftTreeDrawing.CanSee(Gift(g => g.DrawingPath = null), owner));
    }

    [Fact(DisplayName = "Árbol A4d: el dibujo se cambia con el pago en curso o antes del desbloqueo")]
    public void CanChange()
    {
        var ev = Ev();
        Assert.True(GiftTreeDrawing.CanChange(Gift(g => g.Status = GiftStatus.PendingPayment), ev, Now));
        Assert.True(GiftTreeDrawing.CanChange(Gift(), ev, Now));                      // día 20, todavía cerrado
        Assert.False(GiftTreeDrawing.CanChange(Gift(g => g.Day = 1), ev, Now));      // ya desbloqueado
        Assert.False(GiftTreeDrawing.CanChange(Gift(g => g.Status = GiftStatus.Cancelled), ev, Now));
    }

    [Fact(DisplayName = "Árbol A4d: el árbol de la vista previa cae dentro de la escena en todas las combinaciones")]
    public void OgLayout()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "ClientApp", "src", "components", "gift-tree", "layout.json"))) dir = dir.Parent;
        Assert.NotNull(dir);
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir!.FullName, "ClientApp", "src", "components", "gift-tree", "layout.json")));
        foreach (var tree in GiftTreeCatalog.Trees)
            foreach (var scene in GiftTreeCatalog.Scenes)
            {
                var p = GiftTreeOgLayout.Place(doc.RootElement, tree, scene);
                Assert.NotNull(p);
                var (left, top, width, height) = p!.Value;
                Assert.InRange(width, 0.15, 1.2);
                Assert.InRange(left + width / 2, 0.3, 0.9);
                Assert.True(height > 0.5 && top < 0.5, $"{tree}/{scene}");
            }
        Assert.Null(GiftTreeOgLayout.Place(doc.RootElement, "nada", "cabin"));
    }
}
