using System.Text.RegularExpressions;
using Decatron.Core.Models.Integrations;

namespace Decatron.Services;

/// <summary>Reglas puras de los pedidos de /integraciones (validación y normalización), separadas del controlador para poder probarlas.</summary>
public static class IntegrationRequestRules
{
    public const int TitleMin = 8, TitleMax = 120, BodyMax = 1000, NoteMax = 500;
    private static readonly Regex CatalogIdRx = new(@"^[a-z0-9._-]{1,120}$", RegexOptions.Compiled);
    private static readonly Regex ControlRx = new(@"[\u0000-\u0008\u000B\u000C\u000E-\u001F\u007F]", RegexOptions.Compiled);
    private static readonly Regex SpacesRx = new(@"[ \t]+", RegexOptions.Compiled);
    private static readonly Regex LinkRx = new(@"https?://|www\.", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>Quita caracteres de control, junta espacios y recorta. El título va en una línea; la descripción conserva saltos.</summary>
    public static string CleanLine(string? s) => SpacesRx.Replace(ControlRx.Replace((s ?? "").Replace('\n', ' ').Replace('\r', ' '), ""), " ").Trim();
    public static string CleanBody(string? s) => string.Join("\n", ControlRx.Replace((s ?? "").Replace("\r", ""), "").Split('\n').Select(l => SpacesRx.Replace(l, " ").TrimEnd())).Trim();

    /// <summary>Clave para detectar el mismo título repetido: sin mayúsculas ni signos.</summary>
    public static string TitleKey(string title) => new string(title.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    /// <summary>Devuelve un código de error estable o null si el pedido es válido.</summary>
    public static string? Validate(string title, string body, string platform, string? catalogId)
    {
        if (title.Length < TitleMin) return "title_short";
        if (title.Length > TitleMax) return "title_long";
        if (body.Length > BodyMax) return "body_long";
        if (!IntegrationRequest.Platforms.Contains(platform)) return "platform_invalid";
        if (catalogId != null && !CatalogIdRx.IsMatch(catalogId)) return "catalog_invalid";
        // Sin enlaces: es el vector de spam más común y aquí no hacen falta (el catálogo ya enlaza a la fuente oficial).
        if (LinkRx.IsMatch(title) || LinkRx.IsMatch(body)) return "links_not_allowed";
        return null;
    }
}
