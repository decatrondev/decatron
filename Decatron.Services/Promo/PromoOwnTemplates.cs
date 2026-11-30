using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Decatron.Core.Models.Promo;

namespace Decatron.Services.Promo
{
    /// <summary>
    /// Plantillas propias del streamer (etapa 2, F11a; PLAN.md §14.1.3 y §14.8), sin base de datos para poder probarlas: cantidades por tier, reglas del
    /// editor (topes que fija el dueño), validación al guardar y qué diseño sale para una de sus promos. Solo salen en SU canal y nunca en piezas de terceros.
    /// </summary>
    public static class PromoOwnTemplates
    {
        public const int MaxName = 60;

        /// <summary>Cuántas plantillas propias puede tener una cuenta por tier (solo cantidades; bajar de tier no borra, solo impide crear más).</summary>
        public static int MaxTemplates(string? tier) => tier switch
        {
            "supporter" => 20,
            "premium" => 40,
            "patrocinador" => 80,
            "fundador" or "admin" => 200,
            _ => 10,
        };

        /// <summary>Reglas del validador de diseño para el streamer: los topes del dueño, sin ajustes personalizables, con su galería y sus variables propias.</summary>
        public static PromoDesignValidator.Rules RulesFor(PromoOverlayLimits limits, IReadOnlyCollection<string>? customVariables) =>
            new(limits.OwnTplMaxWidth, limits.OwnTplMaxHeight, limits.OwnTplMaxElements, limits.OwnTplMaxKb * 1024,
                AllowSlots: false, AllowMedia: true, CustomVariables: customVariables ?? Array.Empty<string>());

        private static readonly Regex ControlRx = new(@"[\p{Cc}]", RegexOptions.Compiled);
        public static string CleanName(string? s) => ControlRx.Replace((s ?? "").Trim(), "");

        /// <summary>
        /// Códigos de error al guardar. <paramref name="ownedMediaIds"/> = imágenes de SU galería; <paramref name="allowedAssets"/> = imágenes de la biblioteca
        /// del dueño que puede conservar (las que vienen en alguna plantilla del dueño o ya estaban en esta). Las incorporadas (<c>builtin:</c>) siempre valen.
        /// </summary>
        public static List<string> Validate(string name, string zone, string? design, PromoOverlayLimits limits, IReadOnlyCollection<PromoZone> zones,
            IReadOnlyCollection<string>? customVariables, IReadOnlySet<int> ownedMediaIds, IReadOnlySet<string> allowedAssets)
        {
            var e = new List<string>();
            if (name.Length == 0) e.Add("tplNameRequired");
            if (name.Length > MaxName) e.Add("tplNameTooLong");
            if (name.Contains('<') || name.Contains('>')) e.Add("noAngleBrackets");
            if (!zones.Any(z => z.Key == zone && z.IsEnabled)) e.Add("zoneInvalid");
            e.AddRange(PromoDesignValidator.Validate(design, RulesFor(limits, customVariables)));
            foreach (var r in PromoDesignValidator.ImageRefs(design))
            {
                var m = PromoDesignValidator.MediaRefRx.Match(r);
                if (m.Success) { if (!int.TryParse(m.Groups[1].Value, out var id) || !ownedMediaIds.Contains(id)) e.Add("designMediaNotOwned"); }
                else if (r.StartsWith("asset:", StringComparison.Ordinal) && !allowedAssets.Contains(r)) e.Add("designAssetNotAllowed");
            }
            return e.Distinct().ToList();
        }

        /// <summary>Imágenes de la biblioteca del dueño (<c>asset:</c>) que aparecen en estos diseños.</summary>
        public static HashSet<string> AssetRefs(IEnumerable<string?> designs) =>
            designs.SelectMany(d => PromoDesignValidator.ImageRefs(d)).Where(r => r.StartsWith("asset:", StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);

        /// <summary>Topes del editor que fija el dueño en Topes (mismos rangos que la migración).</summary>
        public static List<string> ValidateLimits(PromoOverlayLimits l)
        {
            var e = new List<string>();
            if (l.OwnTplMaxWidth < 100 || l.OwnTplMaxWidth > 3840 || l.OwnTplMaxHeight < 40 || l.OwnTplMaxHeight > 2160) e.Add("ownTplCanvasRange");
            if (l.OwnTplMaxElements < 1 || l.OwnTplMaxElements > PromoDesignValidator.MaxElements) e.Add("ownTplElementsRange");
            if (l.OwnTplMaxKb < 8 || l.OwnTplMaxKb > PromoDesignValidator.MaxBytes / 1024) e.Add("ownTplKbRange");
            if (l.FreeLockCanvasPercent < 10 || l.FreeLockCanvasPercent > 100) e.Add("freeLockCanvasRange");
            if (l.FreeLockTitlePx < 6 || l.FreeLockTitlePx > 200 || l.FreeLockLinkPx < 6 || l.FreeLockLinkPx > 200) e.Add("freeLockTextRange");
            if (l.FreeLockQrPx < 16 || l.FreeLockQrPx > 600) e.Add("freeLockQrRange");
            return e;
        }

        /// <summary>Opacidad mínima de lo que el candado del plan gratis exige que se vea (fija, no la cambia el dueño).</summary>
        public const int FreeLockMinOpacity = 70;

        /// <summary>
        /// Candado del plan gratis (F11b, PLAN.md §14.8), solo para la pieza obligatoria con plantilla propia: tiene que verse el título (un texto encendido con
        /// {{title}}) y el enlace (un QR o un texto con {{link}}), dentro del lienzo, con opacidad visible y sin parpadeo, al tamaño mínimo del dueño, y el lienzo
        /// no puede ser más chico que el % fijado de la plantilla del bot de esa pieza. Devuelve los códigos de lo que falta (vacío = cumple).
        /// Lo revisa el panel al guardar la pieza y el servidor al servirla; si deja de cumplir, sale la plantilla del bot.
        /// Casos rebuscados (una forma opaca encima del título) quedan para «Ocultar» del dueño.
        /// </summary>
        public static List<string> FreeLock(string? design, int botCanvasWidth, int botCanvasHeight, PromoOverlayLimits l)
        {
            var e = new List<string>();
            try
            {
                using var doc = JsonDocument.Parse(design ?? "", new JsonDocumentOptions { MaxDepth = 16 });
                var root = doc.RootElement;
                double cw = 0, ch = 0;
                if (root.TryGetProperty("canvas", out var c) && c.ValueKind == JsonValueKind.Object)
                {
                    cw = c.TryGetProperty("width", out var w) && w.TryGetDouble(out var wv) ? wv : 0;
                    ch = c.TryGetProperty("height", out var h) && h.TryGetDouble(out var hv) ? hv : 0;
                }
                if (cw * 100 < botCanvasWidth * (double)l.FreeLockCanvasPercent - 0.5 || ch * 100 < botCanvasHeight * (double)l.FreeLockCanvasPercent - 0.5) e.Add("freeLockCanvas");
                bool title = false, link = false;
                if (root.TryGetProperty("elements", out var els) && els.ValueKind == JsonValueKind.Array)
                    foreach (var el in els.EnumerateArray())
                    {
                        if (!Visible(el, cw, ch)) continue;
                        var kind = el.TryGetProperty("kind", out var k) ? k.GetString() : null;
                        if (kind == "qr" && Num(el, "width") >= l.FreeLockQrPx && Num(el, "height") >= l.FreeLockQrPx) link = true;
                        if (kind != "text") continue;
                        var text = el.TryGetProperty("template", out var tp) && tp.ValueKind == JsonValueKind.String ? tp.GetString() ?? "" : "";
                        var size = Num(el, "fontSize");
                        if (Has(text, "title") && size >= l.FreeLockTitlePx) title = true;
                        if (Has(text, "link") && size >= l.FreeLockLinkPx) link = true;
                    }
                if (!title) e.Add("freeLockTitle");
                if (!link) e.Add("freeLockLink");
            }
            catch (JsonException) { e.Add("freeLockTitle"); e.Add("freeLockLink"); }
            return e;
        }

        private static double Num(JsonElement o, string name) => o.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetDouble(out var v) ? v : 0;
        private static bool Has(string text, string variable) => PromoValidator.VariableRx.Matches(text).Any(m => m.Groups[1].Value.Equals(variable, StringComparison.OrdinalIgnoreCase));

        /// <summary>Encendido, con opacidad visible, sin parpadeo y entero dentro del lienzo.</summary>
        private static bool Visible(JsonElement el, double cw, double ch)
        {
            if (!(el.TryGetProperty("enabled", out var en) && en.ValueKind == JsonValueKind.True)) return false;
            if (Num(el, "opacity") < FreeLockMinOpacity) return false;
            if (el.TryGetProperty("loop", out var lp) && lp.TryGetProperty("type", out var lt) && lt.GetString() == "blink") return false;
            double x = Num(el, "x"), y = Num(el, "y"), w = Num(el, "width"), h = Num(el, "height");
            return x >= 0 && y >= 0 && w > 0 && h > 0 && x + w <= cw + 0.5 && y + h <= ch + 0.5;
        }

        /// <summary>¿Esta plantilla propia puede dibujar algo en esta zona? Tiene que ser de la zona y no estar oculta por el dueño.</summary>
        public static bool Usable(PromoOwnTemplate? t, string zone) => t != null && !t.HiddenByAdmin && t.Zone == zone;

        /// <summary>La plantilla propia que usa una de sus promos, si sirve; si no (borrada, oculta, de otra zona), null y sale la plantilla del bot.</summary>
        public static PromoOwnTemplate? ForCard(PromoOwnCard card, IEnumerable<PromoOwnTemplate> templates) =>
            card.OwnTemplateId is long id ? templates.FirstOrDefault(t => t.Id == id && Usable(t, card.Zone)) : null;

        /// <summary>
        /// Reemplaza las variables propias en los textos fijos del diseño (las del sistema quedan para el overlay; una que ya no existe sale vacía).
        /// Si el JSON no se puede leer, lo devuelve tal cual (ya pasó el validador al guardarse).
        /// </summary>
        public static string ApplyCustomVariables(string design, IReadOnlyDictionary<string, string> vars)
        {
            if (!design.Contains("{{", StringComparison.Ordinal)) return design;
            try
            {
                var root = JsonNode.Parse(design);
                if (root?["elements"] is not JsonArray els) return design;
                foreach (var el in els)
                {
                    if (el is not JsonObject o || (string?)o["kind"] != "text" || o["template"] is not JsonValue v || !v.TryGetValue<string>(out var text)) continue;
                    o["template"] = PromoVariables.Apply(text, vars);
                }
                return root.ToJsonString();
            }
            catch (JsonException) { return design; }
        }
    }
}
