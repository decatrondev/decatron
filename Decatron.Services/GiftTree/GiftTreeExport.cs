using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Decatron.Core.Models;

namespace Decatron.Services.GiftTree
{
    /// <summary>
    /// Descarga de mensajes (A8c): un ZIP con mensajes.csv y los dibujos aprobados, solo para el dueño del canal.
    /// Entran los regalos cobrados (pagados o abiertos), también los ocultos marcados como ocultos.
    /// No lleva el correo de aviso: es para avisar al donador, no para el streamer.
    /// </summary>
    public static class GiftTreeExport
    {
        public sealed record Row(GiftTreeGift Gift, string? DrawingFile);

        private static readonly string[] HeadersEs =
            { "Id", "Día", "Fecha del regalo", "Nombre", "Usuario", "Plataforma", "Anónimo", "Oculto", "Estado", "Lugar", "Mensaje", "Dibujo", "Monto", "Moneda", "Monto (US$)" };
        private static readonly string[] HeadersEn =
            { "Id", "Day", "Gift date", "Name", "Username", "Platform", "Anonymous", "Hidden", "Status", "Place", "Message", "Drawing", "Amount", "Currency", "Amount (US$)" };

        private static readonly Dictionary<string, (string Es, string En)> Words = new()
        {
            ["yes"] = ("Sí", "Yes"), ["no"] = ("No", "No"),
            ["paid"] = ("Sin abrir", "Not opened"), ["opened"] = ("Abierto", "Opened"),
            ["tree"] = ("Árbol", "Tree"), ["under"] = ("Bajo el árbol", "Under the tree"), ["room"] = ("Salón", "Room"), ["sack"] = ("Saco", "Sack"),
            ["pending"] = ("Pendiente de revisar", "Waiting for review"), ["rejected"] = ("Rechazado", "Rejected"), ["approved"] = ("Aprobado", "Approved"),
        };

        public static bool IsEnglish(string? lang) => lang != null && lang.StartsWith("en", StringComparison.OrdinalIgnoreCase);

        private static string W(string key, bool en) => Words.TryGetValue(key, out var w) ? (en ? w.En : w.Es) : key;

        /// <summary>Regalos que entran a la descarga, en el orden del árbol: por día y por hora de pago.</summary>
        public static List<GiftTreeGift> Select(IEnumerable<GiftTreeGift> gifts, bool testMode)
            => gifts.Where(g => GiftStatus.Counts(g.Status) && g.TestMode == testMode)
                .OrderBy(g => g.Day).ThenBy(g => g.PaidAt ?? g.CreatedAt).ThenBy(g => g.Id).ToList();

        /// <summary>Solo los dibujos aprobados van al ZIP (los pendientes o rechazados se nombran en la columna).</summary>
        public static bool IncludesDrawing(GiftTreeGift g) => g.DrawingPath != null && g.DrawingStatus == "approved";

        /// <summary>Nombre del dibujo dentro del ZIP: ordena igual que la planilla.</summary>
        public static string DrawingEntry(GiftTreeGift g, bool en)
            => $"{(en ? "drawings" : "dibujos")}/{(en ? "day" : "dia")}-{g.Day:00}-{g.Id}.webp";

        public static string FileName(string channel, int year, bool en)
        {
            var safe = new string((channel ?? "").ToLowerInvariant().Where(c => char.IsAsciiLetterOrDigit(c) || c == '_').ToArray());
            return $"{(en ? "gift-tree" : "arbol")}-{(safe.Length > 0 ? safe : "canal")}-{year}.zip";
        }

        /// <summary>
        /// Celda de CSV: siempre entre comillas. Si empieza con = + - @ (o tabulador / retorno) se antepone una comilla simple
        /// para que Excel o Sheets no la tomen como fórmula: los mensajes los escribe el público.
        /// </summary>
        public static string Cell(string? value)
        {
            var v = value ?? string.Empty;
            if (v.Length > 0 && v[0] is '=' or '+' or '-' or '@' or '\t' or '\r') v = "'" + v;
            return $"\"{v.Replace("\"", "\"\"")}\"";
        }

        public static string Csv(IReadOnlyList<Row> rows, GiftTreeEvent ev, bool en)
        {
            var tz = GiftTreeRules.Zone(ev);
            var sb = new StringBuilder();
            sb.Append(string.Join(",", (en ? HeadersEn : HeadersEs).Select(Cell))).Append("\r\n");
            foreach (var (g, file) in rows)
            {
                var when = g.PaidAt ?? g.CreatedAt;
                var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(when, DateTimeKind.Utc), tz);
                var drawing = g.DrawingPath == null ? "" : file ?? W(g.DrawingStatus, en);
                var cells = new[]
                {
                    g.Id.ToString(CultureInfo.InvariantCulture),
                    g.Day.ToString(CultureInfo.InvariantCulture),
                    local.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                    g.DonorDisplay,
                    g.DonorLogin,
                    g.DonorPlatform == "kick" ? "Kick" : "Twitch",
                    W(g.Anonymous ? "yes" : "no", en),
                    W(g.Hidden ? "yes" : "no", en),
                    W(g.Status, en),
                    g.Zone == null ? "" : W(g.Zone, en),
                    g.Message ?? "",
                    drawing,
                    g.Amount.ToString("0.00", CultureInfo.InvariantCulture),
                    g.Currency,
                    g.AmountUsd.ToString("0.00", CultureInfo.InvariantCulture),
                };
                sb.Append(string.Join(",", cells.Select(Cell))).Append("\r\n");
            }
            return sb.ToString();
        }

        /// <summary>
        /// Arma el ZIP. <paramref name="readDrawing"/> devuelve los bytes del dibujo o null si el archivo ya no está
        /// (en ese caso la columna queda con el estado y no se rompe la descarga).
        /// </summary>
        public static byte[] Zip(IReadOnlyList<GiftTreeGift> gifts, GiftTreeEvent ev, bool en, Func<GiftTreeGift, byte[]?> readDrawing)
        {
            using var ms = new MemoryStream();
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
            {
                var rows = new List<Row>(gifts.Count);
                foreach (var g in gifts)
                {
                    string? entryName = null;
                    if (IncludesDrawing(g) && readDrawing(g) is { } bytes)
                    {
                        entryName = DrawingEntry(g, en);
                        var entry = zip.CreateEntry(entryName, CompressionLevel.NoCompression); // WebP ya viene comprimido
                        using var s = entry.Open();
                        s.Write(bytes, 0, bytes.Length);
                    }
                    rows.Add(new Row(g, entryName));
                }
                var csv = zip.CreateEntry(en ? "messages.csv" : "mensajes.csv", CompressionLevel.Optimal);
                using var cs = csv.Open();
                // Con BOM para que Excel lea bien tildes y emojis
                var data = new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(Csv(rows, ev, en))).ToArray();
                cs.Write(data, 0, data.Length);
            }
            return ms.ToArray();
        }
    }
}
