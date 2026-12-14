using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Decatron.Core.Models;

namespace Decatron.Services.GiftTree
{
    /// <summary>
    /// Overlay de OBS del Árbol de regalos (A6): bloques sobre un lienzo de 1920×1080, tema y textos (los mismos controles que
    /// Giveaway y Song Request), animaciones, sonidos generados en el navegador y el tope de voces seguidas.
    /// Se guarda dentro de gift_tree_events.settings (jsonb), en <see cref="GiftTreeSettings.Overlay"/>.
    /// El QR y la marca se prenden con <see cref="GiftTreeSettings.ShowQrOnOverlay"/> y <see cref="GiftTreeSettings.ShowBrandOnOverlay"/>
    /// (pestaña Promoción): sus bloques aquí solo guardan posición y tamaño.
    /// </summary>
    public sealed class GiftTreeOverlaySettings
    {
        public const int CanvasWidth = 1920;
        public const int CanvasHeight = 1080;

        /// <summary>La escena completa (fondo, árbol, regalos, estrella, decoraciones).</summary>
        public OverlayBlock Scene { get; set; } = new() { X = 1180, Y = 620, Width = 720, Height = 405 };
        /// <summary>Avisos: regalo nuevo, robo de estrella y meta alcanzada.</summary>
        public OverlayBlock Alert { get; set; } = new() { X = 560, Y = 40, Width = 800, Height = 200 };
        /// <summary>Apertura de un regalo: caja, estallido, mensaje y dibujo.</summary>
        public OverlayBlock Opening { get; set; } = new() { X = 200, Y = 170, Width = 940, Height = 720 };
        /// <summary>Barra de la meta siguiente del salón.</summary>
        public OverlayBlock Goal { get; set; } = new() { X = 40, Y = 960, Width = 560, Height = 80 };
        public OverlayBlock Qr { get; set; } = new() { X = 40, Y = 720, Width = 200, Height = 220 };
        public OverlayBlock Brand { get; set; } = new() { X = 1700, Y = 20, Width = 200, Height = 60 };

        /// <summary>Cómo se ve la escena: completa, solo el árbol o la escena de nieve hecha para OBS.</summary>
        public GiftTreeSceneStyle SceneStyle { get; set; } = new();
        /// <summary>Aviso de regalo nuevo (con monto mínimo para avisar).</summary>
        public GiftTreeAlertStyle GiftAlert { get; set; } = new();
        /// <summary>Aviso de robo de estrella.</summary>
        public GiftTreeAlertStyle StarAlert { get; set; } = new();
        /// <summary>Aviso de meta alcanzada.</summary>
        public GiftTreeAlertStyle GoalAlert { get; set; } = new();
        /// <summary>La apertura: fases, disposición, tamaños y datos visibles.</summary>
        public GiftTreeOpeningStyle OpeningStyle { get; set; } = new();

        /// <summary>Cuánto se queda un aviso en pantalla.</summary>
        public int AlertSeconds { get; set; } = 7;
        /// <summary>Cuánto se queda abierto un regalo después de que termina la voz (o desde que se abre, sin voz).</summary>
        public int OpeningSeconds { get; set; } = 10;
        /// <summary>Con muchas aperturas seguidas (apertura automática), cuántas llevan voz; las demás salen sin voz. 0 = ninguna.</summary>
        public int MaxVoicesInRow { get; set; } = 10;

        public OverlayTheme Theme { get; set; } = new()
        {
            PanelBackground = "rgba(12, 14, 20, 0.86)", PanelBorderColor = "rgba(250, 204, 21, 0.40)",
            PanelBorderWidth = 1, PanelRadius = 18, PanelBlur = 8, PanelShadow = true, Accent = "#facc15",
        };
        public string Font { get; set; } = "Inter";
        public string TextColor { get; set; } = "#ffffff";
        public string SecondaryColor { get; set; } = "#d4d4d8";
        /// <summary>none | soft | strong | glow</summary>
        public string TextShadow { get; set; } = "soft";
        /// <summary>Entrada y salida de los avisos y de la apertura.</summary>
        public ShowHideAnimation Enter { get; set; } = new() { Type = "bounce", Direction = "top", DurationMs = 700, Easing = "ease-out" };
        public ShowHideAnimation Exit { get; set; } = new() { Type = "fade", Direction = "top", DurationMs = 500, Easing = "ease-in" };

        /// <summary>Texto bajo el QR; vacío = el texto por defecto del idioma del streamer.</summary>
        public string QrCaption { get; set; } = "";

        public int Volume { get; set; } = 60;
        public bool DropSound { get; set; } = true;
        public bool OpenSound { get; set; } = true;
        public bool StarSound { get; set; } = true;
        public bool GoalSound { get; set; } = true;
        public bool Confetti { get; set; } = true;

        [JsonIgnore] public static readonly string[] Shadows = { "none", "soft", "strong", "glow" };
        [JsonIgnore] public static readonly string[] AnimTypes = { "none", "fade", "slide", "bounce", "zoom" };
        [JsonIgnore] public static readonly string[] Directions = { "left", "right", "top", "bottom" };
        [JsonIgnore] public static readonly string[] Easings = { "ease", "ease-in", "ease-out", "ease-in-out", "linear" };
        /// <summary>Las mismas fuentes que ofrece el editor (FONT_FAMILIES del front).</summary>
        public const int MaxText = 80;
        [JsonIgnore] public static readonly string[] SceneModes = { "full", "tree", "snow" };
        [JsonIgnore] public static readonly string[] AlertLayouts = { "row", "column" };
        [JsonIgnore] public static readonly string[] OpeningLayouts = { "side", "top", "message", "drawing" };
        public const int MaxColor = 40;
        public const int MaxFont = 40;
    }

    /// <summary>
    /// Escena del overlay. full = el salón pintado completo; tree = sin fondo y recortado al árbol (el bloque se llena con el árbol);
    /// snow = escena navideña hecha para OBS, dibujada en el navegador (suelo nevado, nieve que cae, luces), con fondo transparente.
    /// </summary>
    public sealed class GiftTreeSceneStyle
    {
        public string Mode { get; set; } = "full";
        /// <summary>Cajas bajo el árbol.</summary>
        public bool ShowUnder { get; set; } = true;
        /// <summary>Pila del salón (cuando bajo el árbol ya no hay lugar).</summary>
        public bool ShowRoom { get; set; } = true;
        public bool ShowSack { get; set; } = true;
        /// <summary>Decoraciones que se ganan con las metas (guirnalda, calcetines…).</summary>
        public bool ShowDecorations { get; set; } = true;
        // Escena de nieve
        public bool SnowGround { get; set; } = true;
        public string GroundColor { get; set; } = "#eef4ff";
        public bool Snowfall { get; set; } = true;
        /// <summary>Copos en pantalla (10-200).</summary>
        public int SnowDensity { get; set; } = 60;
        public string SnowColor { get; set; } = "#ffffff";
        public bool Lights { get; set; } = true;
        public bool Glow { get; set; } = true;
        public string GlowColor { get; set; } = "rgba(250, 204, 21, 0.30)";
    }

    /// <summary>Un tipo de aviso (regalo nuevo, estrella o meta). El título admite {username}, {amount}, {day}, {threshold}, {decoration}.</summary>
    public sealed class GiftTreeAlertStyle
    {
        public bool Enabled { get; set; } = true;
        public string Title { get; set; } = "";
        /// <summary>row = icono a la izquierda; column = icono arriba, centrado.</summary>
        public string Layout { get; set; } = "row";
        public bool ShowName { get; set; } = true;
        public bool ShowAmount { get; set; } = true;
        public bool ShowDay { get; set; } = true;
        public bool ShowAvatar { get; set; } = true;
        /// <summary>Tamaño del icono en px (0 = sin icono).</summary>
        public int IconSize { get; set; } = 150;
        public int TitleSize { get; set; } = 24;
        public int NameSize { get; set; } = 40;
        /// <summary>Solo regalo nuevo: los regalos por debajo de este monto (en US$) entran al árbol sin aviso. 0 = todos.</summary>
        public decimal MinUsd { get; set; } = 0m;
    }

    /// <summary>La apertura de un regalo. Título y texto de espera admiten {username}, {amount}, {day}.</summary>
    public sealed class GiftTreeOpeningStyle
    {
        public string Title { get; set; } = "";
        /// <summary>Texto bajo la caja mientras se sacude; vacío = «Regalo de {username}».</summary>
        public string WaitingText { get; set; } = "";
        public bool ShakeEnabled { get; set; } = true;
        public int ShakeMs { get; set; } = 1600;
        public bool BurstEnabled { get; set; } = true;
        public int BurstMs { get; set; } = 700;
        /// <summary>side = dibujo al lado del mensaje; top = dibujo arriba; message = solo mensaje; drawing = solo dibujo.</summary>
        public string Layout { get; set; } = "side";
        /// <summary>Letra del mensaje en px; 0 = automática según el largo.</summary>
        public int MessageSize { get; set; } = 0;
        /// <summary>Espacio del dibujo, en % del bloque (20-80).</summary>
        public int DrawingSize { get; set; } = 46;
        /// <summary>Tamaño de la caja que se abre, en px (0 = sin caja en el contenido).</summary>
        public int IconSize { get; set; } = 120;
        /// <summary>Tamaño de la caja mientras se sacude, en % del bloque (15-80).</summary>
        public int BoxSize { get; set; } = 38;
        public int TitleSize { get; set; } = 24;
        public int NameSize { get; set; } = 42;
        public bool ShowName { get; set; } = true;
        public bool ShowAmount { get; set; } = true;
        public bool ShowDay { get; set; } = true;
        public bool ShowAvatar { get; set; } = true;
    }

    /// <summary>Reglas puras del overlay: validación, plantilla de voz, texto a leer y tope de voces.</summary>
    public static class GiftTreeOverlayRules
    {
        /// <summary>Corrige lo que se puede corregir (bloques dentro del lienzo, números en rango) y devuelve la clave del error si algo no vale.</summary>
        public static string? Validate(GiftTreeOverlaySettings o)
        {
            if (o == null) return null;
            if (new[] { o.Scene, o.Alert, o.Opening, o.Goal, o.Qr, o.Brand }.Any(b => b == null)) return "invalid_overlay";
            if (o.Theme == null || o.Enter == null || o.Exit == null) return "invalid_overlay";
            if (o.SceneStyle == null || o.GiftAlert == null || o.StarAlert == null || o.GoalAlert == null || o.OpeningStyle == null) return "invalid_overlay";
            if (!GiftTreeOverlaySettings.SceneModes.Contains(o.SceneStyle.Mode)) return "invalid_overlay";
            if (new[] { o.GiftAlert, o.StarAlert, o.GoalAlert }.Any(x => !GiftTreeOverlaySettings.AlertLayouts.Contains(x.Layout))) return "invalid_overlay";
            if (!GiftTreeOverlaySettings.OpeningLayouts.Contains(o.OpeningStyle.Layout)) return "invalid_overlay";
            if (!GiftTreeOverlaySettings.Shadows.Contains(o.TextShadow)) return "invalid_overlay";
            foreach (var a in new[] { o.Enter, o.Exit })
                if (!GiftTreeOverlaySettings.AnimTypes.Contains(a.Type) || !GiftTreeOverlaySettings.Directions.Contains(a.Direction)
                    || !GiftTreeOverlaySettings.Easings.Contains(a.Easing)) return "invalid_overlay";
            var texts = new[] { o.GiftAlert.Title, o.StarAlert.Title, o.GoalAlert.Title, o.OpeningStyle.Title, o.OpeningStyle.WaitingText, o.QrCaption };
            if (texts.Any(t => (t ?? "").Length > GiftTreeOverlaySettings.MaxText)) return "overlay_text_too_long";
            var colors = new[] { o.TextColor, o.SecondaryColor, o.Theme.PanelBackground, o.Theme.PanelBorderColor, o.Theme.Accent,
                o.SceneStyle.GroundColor, o.SceneStyle.SnowColor, o.SceneStyle.GlowColor };
            if (colors.Any(c => string.IsNullOrWhiteSpace(c) || c.Length > GiftTreeOverlaySettings.MaxColor || c.IndexOfAny(new[] { ';', '{', '}', '<', '>' }) >= 0))
                return "invalid_overlay";
            if (string.IsNullOrWhiteSpace(o.Font) || o.Font.Length > GiftTreeOverlaySettings.MaxFont || !Regex.IsMatch(o.Font, @"^[A-Za-z0-9 \-]+$"))
                return "invalid_overlay";
            return null;
        }

        /// <summary>Deja todo en rango: bloques dentro del lienzo y con tamaño mínimo, tiempos y volumen acotados, textos recortados.</summary>
        public static GiftTreeOverlaySettings Normalize(GiftTreeOverlaySettings o)
        {
            foreach (var b in new[] { o.Scene, o.Alert, o.Opening, o.Goal, o.Qr, o.Brand }) Fit(b);
            o.AlertSeconds = Math.Clamp(o.AlertSeconds, 2, 60);
            o.OpeningSeconds = Math.Clamp(o.OpeningSeconds, 3, 120);
            o.MaxVoicesInRow = Math.Clamp(o.MaxVoicesInRow, 0, 50);
            o.Volume = Math.Clamp(o.Volume, 0, 100);
            o.Theme.PanelBorderWidth = Math.Clamp(o.Theme.PanelBorderWidth, 0, 8);
            o.Theme.PanelRadius = Math.Clamp(o.Theme.PanelRadius, 0, 80);
            o.Theme.PanelBlur = Math.Clamp(o.Theme.PanelBlur, 0, 30);
            o.Enter.DurationMs = Math.Clamp(o.Enter.DurationMs, 0, 5000);
            o.Exit.DurationMs = Math.Clamp(o.Exit.DurationMs, 0, 5000);
            o.QrCaption = (o.QrCaption ?? "").Trim();
            o.SceneStyle.SnowDensity = Math.Clamp(o.SceneStyle.SnowDensity, 10, 200);
            foreach (var x in new[] { o.GiftAlert, o.StarAlert, o.GoalAlert })
            {
                x.Title = (x.Title ?? "").Trim();
                x.IconSize = Math.Clamp(x.IconSize, 0, 400);
                x.TitleSize = Math.Clamp(x.TitleSize, 12, 80);
                x.NameSize = Math.Clamp(x.NameSize, 16, 120);
                x.MinUsd = Math.Clamp(Math.Round(x.MinUsd, 2), 0m, 10000m);
            }
            var op = o.OpeningStyle;
            op.Title = (op.Title ?? "").Trim();
            op.WaitingText = (op.WaitingText ?? "").Trim();
            op.ShakeMs = Math.Clamp(op.ShakeMs, 300, 8000);
            op.BurstMs = Math.Clamp(op.BurstMs, 200, 3000);
            op.MessageSize = op.MessageSize <= 0 ? 0 : Math.Clamp(op.MessageSize, 16, 96);
            op.DrawingSize = Math.Clamp(op.DrawingSize, 20, 80);
            op.IconSize = Math.Clamp(op.IconSize, 0, 300);
            op.BoxSize = Math.Clamp(op.BoxSize, 15, 80);
            op.TitleSize = Math.Clamp(op.TitleSize, 12, 80);
            op.NameSize = Math.Clamp(op.NameSize, 16, 120);
            return o;
        }

        private static void Fit(OverlayBlock b)
        {
            b.Width = Math.Clamp(b.Width, 40, GiftTreeOverlaySettings.CanvasWidth);
            b.Height = Math.Clamp(b.Height, 30, GiftTreeOverlaySettings.CanvasHeight);
            b.X = Math.Clamp(b.X, -b.Width + 20, GiftTreeOverlaySettings.CanvasWidth - 20);
            b.Y = Math.Clamp(b.Y, -b.Height + 20, GiftTreeOverlaySettings.CanvasHeight - 20);
        }

        /// <summary>¿Sale el aviso de regalo nuevo? Apagado o por debajo del mínimo, el regalo entra al árbol sin aviso ni sonido.</summary>
        public static bool ShouldAlertGift(GiftTreeOverlaySettings o, decimal amountUsd)
            => o.GiftAlert.Enabled && amountUsd >= o.GiftAlert.MinUsd;

        /// <summary>¿Lleva voz esta apertura? Solo con un overlay conectado (sin nadie que la oiga no se gastan créditos) y dentro del tope seguido.</summary>
        public static bool ShouldSpeak(bool voiceEnabled, bool overlayConnected, int voicedInRow, int maxInRow)
            => voiceEnabled && overlayConnected && maxInRow > 0 && voicedInRow < maxInRow;

        /// <summary>Plantilla de voz: {username} / {userName}, {amount}, {day}, {channel}. Sin llaves sueltas que lea la voz.</summary>
        public static string FillTemplate(string? template, string donor, string amount, int day, string channel)
        {
            if (string.IsNullOrWhiteSpace(template)) return "";
            var s = Regex.Replace(template, @"\{(username|userName|user|amount|day|channel)\}", m => m.Groups[1].Value switch
            {
                "amount" => amount,
                "day" => day.ToString(CultureInfo.InvariantCulture),
                "channel" => channel,
                _ => donor,
            }, RegexOptions.IgnoreCase);
            return Regex.Replace(s, @"\s{2,}", " ").Trim();
        }

        /// <summary>
        /// El mensaje del regalo como texto para la voz: sin marcas de formato (**, *, __, listas, citas), sin enlaces y recortado a
        /// <paramref name="maxChars"/> en un espacio.
        /// </summary>
        public static string SpeakableMessage(string? message, int maxChars)
        {
            if (string.IsNullOrWhiteSpace(message) || maxChars <= 0) return "";
            var lines = message.Replace("\r", "").Split('\n')
                .Select(l => Regex.Replace(l, @"^\s*(?:[-•]|>)\s?", ""))
                .Select(l => Regex.Replace(l, @"https?://\S+", " "))
                .Select(l => l.Replace("**", "").Replace("__", "").Replace("*", ""))
                .Select(l => l.Trim())
                .Where(l => l.Length > 0);
            var text = Regex.Replace(string.Join(". ", lines), @"\s{2,}", " ").Trim();
            if (text.Length <= maxChars) return text;
            var cut = text[..maxChars];
            var space = cut.LastIndexOf(' ');
            return (space > maxChars / 2 ? cut[..space] : cut).TrimEnd(',', ';', ':', '.', ' ');
        }

        /// <summary>Monto para leer y mostrar: «5 USD», «4.500 CLP» (sin decimales si son cero).</summary>
        public static string FormatAmount(decimal amount, string currency)
        {
            var n = amount == Math.Truncate(amount) ? amount.ToString("0", CultureInfo.InvariantCulture) : amount.ToString("0.00", CultureInfo.InvariantCulture);
            return $"{n} {currency}".Trim();
        }

        /// <summary>Metas que se alcanzan justo con este pago (las que estaban por encima del conteo anterior y ya no).</summary>
        public static List<GiftTreeGoal> GoalsCrossed(IEnumerable<GiftTreeGoal> goals, int paidBefore, int paidAfter)
            => goals.Where(g => g.Threshold > paidBefore && g.Threshold <= paidAfter).OrderBy(g => g.Threshold).ToList();

        /// <summary>
        /// ¿Se puede mostrar en el overlay el contenido de un regalo abierto? Nunca uno oculto. El dibujo, solo aprobado
        /// (los pendientes o rechazados no salen en directo).
        /// </summary>
        public static (bool Show, bool Drawing) OpeningContent(GiftTreeGift g)
            => g.Hidden || g.Status != GiftStatus.Opened ? (false, false) : (true, g.DrawingPath != null && g.DrawingStatus == "approved");

        /// <summary>Cuánto retener el turno de voz si el overlay no avisa que terminó (cola visual + voz + margen).</summary>
        public static TimeSpan TurnHold(int spokenChars, int openingSeconds)
            => TimeSpan.FromSeconds(Math.Clamp(spokenChars / 12.0 + openingSeconds + 30, 30, 180));
    }
}
