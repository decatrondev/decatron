using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Decatron.Core.Models;
using Decatron.Services.GiftTree;
using Xunit;

namespace Decatron.Tests;

/// <summary>Árbol de regalos A8c: descarga de mensajes (ZIP con CSV y dibujos aprobados).</summary>
public class GiftTreeExportTests
{
    private static GiftTreeEvent Ev() => new() { Id = 1, Year = 2026, Month = 12, FirstDay = 1, LastDay = 25, TimeZone = "America/Lima", ChannelName = "Canal_Prueba" };

    private static GiftTreeGift Gift(long id, short day, Action<GiftTreeGift>? f = null)
    {
        var g = new GiftTreeGift
        {
            Id = id, EventId = 1, Day = day, Zone = "tree", Status = GiftStatus.Paid, DonorPlatform = "twitch", DonorUserId = $"u{id}",
            DonorLogin = $"persona{id}", DonorDisplay = $"Persona{id}", Amount = 5m, Currency = "PEN", AmountUsd = 1.35m,
            PaidAt = new DateTime(2026, 12, day, 15, 0, 0, DateTimeKind.Utc), CreatedAt = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
        };
        f?.Invoke(g);
        return g;
    }

    [Fact(DisplayName = "Árbol A8c: entran solo los cobrados del modo actual, ordenados por día y hora; ocultos incluidos")]
    public void SelectRows()
    {
        var gifts = new[]
        {
            Gift(1, 5), Gift(2, 3, g => g.Status = GiftStatus.Opened), Gift(3, 3, g => { g.Hidden = true; g.PaidAt = g.PaidAt!.Value.AddHours(-2); }),
            Gift(4, 2, g => g.Status = GiftStatus.Refunded), Gift(5, 2, g => g.Status = GiftStatus.PendingPayment), Gift(6, 2, g => g.TestMode = true),
        };
        Assert.Equal(new long[] { 3, 2, 1 }, GiftTreeExport.Select(gifts, false).Select(g => g.Id));
        Assert.Equal(new long[] { 6 }, GiftTreeExport.Select(gifts, true).Select(g => g.Id));
    }

    [Fact(DisplayName = "Árbol A8c: celdas de CSV entrecomilladas y sin fórmulas")]
    public void Cells()
    {
        Assert.Equal("\"hola, \"\"mundo\"\"\"", GiftTreeExport.Cell("hola, \"mundo\""));
        Assert.Equal("\"'=HYPERLINK(1)\"", GiftTreeExport.Cell("=HYPERLINK(1)"));
        Assert.Equal("\"'+1\"", GiftTreeExport.Cell("+1"));
        Assert.Equal("\"'-1\"", GiftTreeExport.Cell("-1"));
        Assert.Equal("\"'@a\"", GiftTreeExport.Cell("@a"));
        Assert.Equal("\"\"", GiftTreeExport.Cell(null));
        Assert.Equal("\"línea\nnueva\"", GiftTreeExport.Cell("línea\nnueva"));
    }

    [Fact(DisplayName = "Árbol A8c: CSV con hora local, ocultos y anónimos marcados, dibujo por estado")]
    public void CsvContent()
    {
        var ev = Ev();
        var rows = new[]
        {
            new GiftTreeExport.Row(Gift(1, 3, g => { g.Anonymous = true; g.Hidden = true; g.Message = "Feliz navidad"; g.DrawingPath = "x"; g.DrawingStatus = "approved"; }), "dibujos/dia-03-1.webp"),
            new GiftTreeExport.Row(Gift(2, 4, g => { g.DrawingPath = "y"; g.DrawingStatus = "pending"; g.NotifyEmail = "secreto@ejemplo.com"; g.DonorPlatform = "kick"; }), null),
        };
        var es = GiftTreeExport.Csv(rows, ev, false);
        var lines = es.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length);
        Assert.StartsWith("\"Id\",\"Día\",\"Fecha del regalo\"", lines[0]);
        // 15:00 UTC = 10:00 en Lima
        Assert.Equal("\"1\",\"3\",\"2026-12-03 10:00\",\"Persona1\",\"persona1\",\"Twitch\",\"Sí\",\"Sí\",\"Sin abrir\",\"Árbol\",\"Feliz navidad\",\"dibujos/dia-03-1.webp\",\"5.00\",\"PEN\",\"1.35\"", lines[1]);
        Assert.Contains("\"Kick\",\"No\",\"No\"", lines[2]);
        Assert.Contains("\"Pendiente de revisar\"", lines[2]);
        Assert.DoesNotContain("secreto@ejemplo.com", es);

        var en = GiftTreeExport.Csv(rows, ev, true);
        Assert.StartsWith("\"Id\",\"Day\",\"Gift date\"", en);
        Assert.Contains("\"Yes\",\"Yes\",\"Not opened\",\"Tree\"", en);
        Assert.Contains("\"Waiting for review\"", en);
    }

    [Fact(DisplayName = "Árbol A8c: el ZIP lleva el CSV con BOM y solo los dibujos aprobados que existen")]
    public void ZipContent()
    {
        var gifts = new[]
        {
            Gift(1, 3, g => { g.DrawingPath = "a"; g.DrawingStatus = "approved"; }),
            Gift(2, 3, g => { g.DrawingPath = "b"; g.DrawingStatus = "rejected"; }),
            Gift(3, 4, g => { g.DrawingPath = "c"; g.DrawingStatus = "approved"; }), // aprobado pero el archivo ya no está
            Gift(4, 5),
        };
        var bytes = GiftTreeExport.Zip(gifts, Ev(), false, g => g.Id == 1 ? new byte[] { 1, 2, 3 } : null);
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        Assert.Equal(new[] { "dibujos/dia-03-1.webp", "mensajes.csv" }, zip.Entries.Select(e => e.FullName).OrderBy(x => x, StringComparer.Ordinal));
        using var ms = new MemoryStream();
        zip.GetEntry("mensajes.csv")!.Open().CopyTo(ms);
        var raw = ms.ToArray();
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, raw.Take(3));
        var csv = Encoding.UTF8.GetString(raw, 3, raw.Length - 3);
        Assert.Contains("\"dibujos/dia-03-1.webp\"", csv);
        Assert.Contains("\"Rechazado\"", csv);
        Assert.Contains("\"3\",\"4\"", csv); // fila del 3 sigue, sin archivo: la columna dice el estado
        Assert.Equal(5, csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);

        Assert.Equal("arbol-canal_prueba-2026.zip", GiftTreeExport.FileName("Canal_Prueba", 2026, false));
        Assert.Equal("gift-tree-canal_prueba-2026.zip", GiftTreeExport.FileName("Canal_Prueba", 2026, true));
        Assert.Equal("arbol-canal-2026.zip", GiftTreeExport.FileName("../", 2026, false));
    }
}
