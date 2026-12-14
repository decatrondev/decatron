using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Decatron.Core.Models;

namespace Decatron.Services.GiftTree
{
    /// <summary>Quién mira la página pública: define qué datos de cada regalo se muestran.</summary>
    /// <summary>
    /// Quién mira la página pública: define qué datos de cada regalo se muestran. <paramref name="IsModerator"/> = editor del
    /// dashboard o mod reconocido (A5): ve lo mismo que el streamer (cuenta real de los anónimos, mensajes y dibujos por revisar).
    /// </summary>
    public sealed record GiftViewer(bool IsOwner, string? DonorKey, bool IsModerator = false)
    {
        public bool IsStaff => IsOwner || IsModerator;
    }

    /// <summary>Lo que manda el modal del regalo (A4).</summary>
    /// <summary>Quien dejó un regalo en una imagen para compartir: sin nombre ni foto si es anónimo u oculto.</summary>
    public sealed record SharedDonorView(bool Anonymous, string? Display, string? Avatar);

    public sealed class GiftTreeGiftInput
    {
        public int Day { get; set; }
        public string Zone { get; set; } = "tree";
        public short? Slot { get; set; }
        public string OrnamentKey { get; set; } = "";
        public bool Anonymous { get; set; }
        public string? Email { get; set; }
        public string? Message { get; set; }
        public decimal Amount { get; set; }
        public string Provider { get; set; } = "";
    }

    /// <summary>Reglas puras de la página pública /tree/{canal} (sin red ni base; reloj por parámetro).</summary>
    public static class GiftTreePublic
    {
        public const int MaxEmail = 320;
        public const int MaxReportReason = 300;
        /// <summary>Pagos abiertos a la vez por cuenta (cada uno aparta un lugar 20 min).</summary>
        public const int MaxPendingPerDonor = 3;
        private static readonly Regex EmailRx = new(@"^[^@\s]{1,64}@[^@\s]+\.[^@\s]{2,}$", RegexOptions.Compiled);

        /// <summary>Clave de quien regala según su sesión: plataforma con la que entró + su id en esa plataforma.</summary>
        public static (string Platform, string UserId)? DonorIdentity(string? authProvider, string? twitchId, string? kickId)
        {
            if (string.Equals(authProvider, "kick", StringComparison.OrdinalIgnoreCase))
                return string.IsNullOrWhiteSpace(kickId) ? null : ("kick", kickId.Trim());
            return string.IsNullOrWhiteSpace(twitchId) ? null : ("twitch", twitchId.Trim());
        }

        /// <summary>
        /// Limpia el mensaje: sin caracteres de control (salvo saltos de línea), máximo dos líneas vacías seguidas, recortado.
        /// El formato (negrita, cursiva, listas, citas) va como texto y lo dibuja el front sin HTML.
        /// </summary>
        public static string? CleanMessage(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var sb = new StringBuilder(text.Length);
            foreach (var ch in text.Replace("\r\n", "\n").Replace('\r', '\n'))
                if (ch == '\n' || ch == '\t' || !char.IsControl(ch)) sb.Append(ch == '\t' ? ' ' : ch);
            var s = Regex.Replace(sb.ToString(), "\n{4,}", "\n\n\n").Trim();
            return s.Length == 0 ? null : s;
        }

        /// <summary>
        /// Valida lo que manda el modal. Devuelve la clave del error o null. El monto mínimo y el lugar libre se revisan después
        /// (necesitan el tipo de cambio y la base).
        /// </summary>
        public static string? Validate(GiftTreeGiftInput i, GiftTreeEvent ev, GiftTreeSettings s, string? cleanMessage)
        {
            if (!GiftTreeRules.IsValidDay(ev, i.Day)) return "invalid_day";
            if (!GiftZones.IsRequestable(i.Zone)) return "invalid_zone";
            if (!GiftTreeRules.IsValidSlot(ev, i.Zone, i.Slot)) return "invalid_slot";
            if (!GiftTreeCatalog.ValidOrnament(i.Zone, i.OrnamentKey)) return "invalid_ornament";
            if (i.Anonymous && !s.AllowAnonymous) return "anonymous_disabled";
            if (!string.IsNullOrWhiteSpace(i.Email))
            {
                if (!s.AllowEmailNotify) return "email_disabled";
                if (i.Email.Trim().Length > MaxEmail || !EmailRx.IsMatch(i.Email.Trim())) return "invalid_email";
            }
            if (cleanMessage != null && cleanMessage.Length > GiftTreeRules.MaxMessageText) return "message_too_long";
            if (i.Amount <= 0 || i.Amount > 1_000_000m) return "amount";
            if (i.Provider is not ("paypal" or "mercadopago")) return "invalid_provider";
            return null;
        }

        /// <summary>Monto mínimo en la moneda del evento, redondeado hacia arriba. rateToUsd = USD por 1 unidad.</summary>
        public static decimal MinInCurrency(GiftTreeEvent ev, decimal rateToUsd, bool zeroDecimals)
        {
            if (rateToUsd <= 0) return decimal.MaxValue;
            var raw = GiftTreeRules.MinUsd(ev) / rateToUsd;
            return zeroDecimals ? Math.Ceiling(raw) : Math.Ceiling(raw * 100m) / 100m;
        }

        /// <summary>El mensaje y el dibujo los ven: el streamer y sus mods, quien lo dejó, o todos cuando ya se abrió y no está oculto.</summary>
        public static bool CanSeeContent(GiftTreeGift g, GiftViewer v)
            => v.IsStaff || IsMine(g, v) || (g.Status == GiftStatus.Opened && !g.Hidden);

        /// <summary>
        /// Quien deja un regalo tal como puede salir en una imagen para compartir: lo ve cualquiera, así que el anónimo
        /// (o el regalo oculto) sale sin nombre ni foto aunque la imagen la genere el streamer, un mod o el mismo donante.
        /// </summary>
        public static SharedDonorView SharedDonor(GiftTreeGift g)
            => g.Anonymous || g.Hidden ? new SharedDonorView(true, null, null) : new SharedDonorView(false, g.DonorDisplay, g.DonorAvatar);

        public static bool IsMine(GiftTreeGift g, GiftViewer v) => v.DonorKey != null && GiftTreeRules.DonorKey(g) == v.DonorKey;

        /// <summary>Nombre público: vacío si es anónimo o está oculto por moderación (salvo para el streamer, sus mods y quien lo dejó).</summary>
        public static (string? Display, string? Avatar) PublicDonor(GiftTreeGift g, GiftViewer v)
            => (g.Anonymous || g.Hidden) && !v.IsStaff && !IsMine(g, v) ? (null, null) : (g.DonorDisplay, g.DonorAvatar);

        /// <summary>Lugares que no se pueden elegir: ocupados por regalos pagados o apartados (pago en curso, apartado vigente).</summary>
        public static bool BlocksSlot(GiftTreeGift g, DateTime nowUtc)
            => g.Slot != null && (GiftStatus.Counts(g.Status)
                || (g.Status is GiftStatus.Draft or GiftStatus.PendingPayment && g.HoldUntil != null && g.HoldUntil > nowUtc));

        /// <summary>Tamaño en minúsculas para el front (small, medium, large, giant).</summary>
        public static string SizeKey(GiftTreeEvent ev, decimal usd) => GiftTreeRules.Size(ev, usd).ToString().ToLowerInvariant();

        /// <summary>Texto del reporte limpio, o null si queda vacío.</summary>
        public static string? CleanReason(string? reason)
        {
            var c = CleanMessage(reason);
            if (c == null) return null;
            c = string.Join(' ', c.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));
            return c.Length > MaxReportReason ? c[..MaxReportReason] : c;
        }
    }

    /// <summary>
    /// Dibujo del regalo (A4d): lo hace quien regala en el lienzo propio (sin subir archivos), sale como PNG o WebP de 600×400
    /// y el servidor lo vuelve a codificar. Pasa por el streamer: queda «pending» hasta que lo aprueba (A5); mientras tanto
    /// lo ven quien lo hizo y el dueño del canal.
    /// </summary>
    public static class GiftTreeDrawing
    {
        public const int Width = 600;
        public const int Height = 400;
        /// <summary>Tope del texto data:URL que llega (≈1,5 MB de imagen).</summary>
        public const int MaxDataUrlChars = 2_000_000;
        public const int MaxStoredBytes = 600 * 1024;

        public static string? Decode(string? dataUrl, out byte[] bytes)
        {
            bytes = Array.Empty<byte>();
            if (string.IsNullOrWhiteSpace(dataUrl)) return "drawing_missing";
            if (dataUrl.Length > MaxDataUrlChars) return "drawing_too_big";
            string? payload = null;
            foreach (var prefix in new[] { "data:image/png;base64,", "data:image/webp;base64," })
                if (dataUrl.StartsWith(prefix, StringComparison.Ordinal)) { payload = dataUrl[prefix.Length..]; break; }
            if (payload == null) return "drawing_format";
            try { bytes = Convert.FromBase64String(payload); }
            catch (FormatException) { return "drawing_format"; }
            return bytes.Length == 0 ? "drawing_format" : null;
        }

        /// <summary>Tamaño exacto del lienzo: evita imágenes gigantes o ajenas al editor.</summary>
        public static bool SizeOk(int width, int height) => width == Width && height == Height;

        /// <summary>Se puede cambiar mientras el pago está en curso o, ya pagado, hasta que se desbloquea el día.</summary>
        public static bool CanChange(GiftTreeGift g, GiftTreeEvent ev, DateTime nowUtc)
            => g.Status is GiftStatus.Draft or GiftStatus.PendingPayment || GiftTreeRules.CanEdit(g, ev, nowUtc);

        public static bool CanSee(GiftTreeGift g, GiftViewer v)
            => g.DrawingPath != null && (v.IsStaff || GiftTreePublic.IsMine(g, v)
                || (g.DrawingStatus == "approved" && GiftTreePublic.CanSeeContent(g, v)));
    }

    /// <summary>Dónde va el árbol en la escena (fracciones), mismo cálculo que TreeScene.tsx.</summary>
    public static class GiftTreeOgLayout
    {
        public static (double Left, double Top, double Width, double Height)? Place(System.Text.Json.JsonElement layout, string tree, string scene)
        {
            if (!layout.TryGetProperty("scenes", out var scenes) || !scenes.TryGetProperty(scene, out var s)) return null;
            if (!layout.TryGetProperty("trees", out var trees) || !trees.TryGetProperty(tree, out var t)) return null;
            if (!t.TryGetProperty("box", out var box) || box.GetArrayLength() != 4) return null;
            var treeAspect = layout.GetProperty("treeAspect").GetDouble();
            var sx = s.GetProperty("x").GetDouble();
            var floor = s.GetProperty("floor").GetDouble();
            var height = s.GetProperty("height").GetDouble();
            var aspect = s.GetProperty("aspect").GetDouble();
            var y0 = box[1].GetDouble();
            var y1 = box[3].GetDouble();
            if (y1 <= y0) return null;
            var hC = height / (y1 - y0);
            var wC = hC * treeAspect / aspect;
            return (sx - wC / 2, floor - y1 * hC, wC, hC);
        }
    }
}
