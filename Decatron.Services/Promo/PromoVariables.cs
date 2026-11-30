using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Decatron.Services.Promo
{
    /// <summary>
    /// Variables propias del streamer ({{discord}}, {{horario}}…) para sus promos (etapa 2, F10; plan §14.4). Se guardan como JSON {nombre: valor} en
    /// promo_channel_settings.custom_variables. Solo llegan a Mis promos (y, en la F11, a sus plantillas propias), nunca a piezas del bot ni de terceros.
    /// El servidor las reemplaza antes de mandar la promo al overlay; una variable propia que ya no existe sale vacía, nunca como {{x}} en OBS.
    /// </summary>
    public static class PromoVariables
    {
        public const int MaxValue = 120;
        public static readonly Regex NameRx = new(@"^[a-z][a-z0-9_]{1,23}$", RegexOptions.Compiled);

        /// <summary>Las del sistema: las reemplaza el overlay y no se pueden usar como nombre propio.</summary>
        public static readonly string[] System = { "title", "body", "channel", "commands", "link" };

        /// <summary>Cuántas variables puede tener una cuenta por tier (solo cantidades; bajar de tier no borra, solo impide agregar más).</summary>
        public static int MaxCount(string? tier) => tier switch
        {
            "supporter" => 20,
            "premium" => 40,
            "patrocinador" => 80,
            "fundador" or "admin" => 200,
            _ => 10,
        };

        private static readonly Regex ControlRx = new(@"[\p{Cc}]", RegexOptions.Compiled);

        public static Dictionary<string, string> Parse(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return new(StringComparer.Ordinal);
            try
            {
                var d = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
                return d == null ? new(StringComparer.Ordinal) : new(d.Where(kv => NameRx.IsMatch(kv.Key) && kv.Value != null), StringComparer.Ordinal);
            }
            catch (JsonException) { return new(StringComparer.Ordinal); }
        }

        public static string ToJson(IReadOnlyDictionary<string, string> vars) => JsonSerializer.Serialize(vars);

        /// <summary>Limpia y valida lo que manda el panel. Devuelve los errores (vacío = se puede guardar) y las variables limpias en <paramref name="clean"/>.</summary>
        public static List<string> Validate(IReadOnlyDictionary<string, string?>? input, int max, out Dictionary<string, string> clean)
        {
            clean = new(StringComparer.Ordinal);
            var e = new List<string>();
            if (input == null) return e;
            if (input.Count > max) e.Add("varTooMany");
            foreach (var (rawName, rawValue) in input)
            {
                var name = (rawName ?? "").Trim().ToLowerInvariant();
                var value = ControlRx.Replace(rawValue ?? "", "").Trim();
                if (!NameRx.IsMatch(name)) { e.Add("varNameInvalid"); continue; }
                if (System.Contains(name)) { e.Add("varNameReserved"); continue; }
                if (value.Length == 0) { e.Add("varValueEmpty"); continue; }
                if (value.Length > MaxValue) { e.Add("varValueTooLong"); continue; }
                if (value.Contains('<') || value.Contains('>')) { e.Add("noAngleBrackets"); continue; }
                if (PromoValidator.VariableRx.IsMatch(value)) { e.Add("varValueHasVariable"); continue; }
                clean[name] = value;
            }
            return e.Distinct().ToList();
        }

        /// <summary>Reemplaza las variables propias; las del sistema quedan para el overlay y una desconocida se borra.</summary>
        public static string Apply(string? text, IReadOnlyDictionary<string, string> vars) =>
            PromoValidator.VariableRx.Replace(text ?? "", m =>
            {
                var k = m.Groups[1].Value.ToLowerInvariant();
                if (System.Contains(k)) return m.Value;
                return vars.TryGetValue(k, out var v) ? v : "";
            });

        /// <summary>Nombres de variables (no del sistema) que aparecen en estos textos.</summary>
        public static HashSet<string> Used(IEnumerable<string?> texts) =>
            texts.SelectMany(t => PromoValidator.VariableRx.Matches(t ?? "").Select(m => m.Groups[1].Value.ToLowerInvariant()))
                .Where(k => !System.Contains(k)).ToHashSet();
    }
}
