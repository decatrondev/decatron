using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Decatron.Core.Helpers;

/// <summary>
/// Reglas puras de la configuración de Kick en Event Alerts. Cada plataforma tiene siempre su propia configuración; lo que une o
/// separa las plataformas son los enlaces del overlay. Kick sin configuración guardada usa los valores por defecto (en Kicks, sin
/// voz ni mensaje al chat, así no gasta créditos ni escribe en el chat). Generados con .dev/tools/gen_kick_alert_defaults.mjs.
/// </summary>
public static class EventAlertsKickConfig
{
    private static readonly Lazy<string> Defaults = new(() =>
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Decatron.Core.Resources.event-alerts-kick-defaults.json")
            ?? throw new InvalidOperationException("Faltan los valores por defecto de las alertas de Kick");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    });

    public static string DefaultsJson => Defaults.Value;

    /// <summary>
    /// ¿Salen las alertas de Kick con los valores por defecto? Sí, salvo que el streamer haya apagado las alertas en su configuración
    /// principal. Si nunca configuró nada, salen.
    /// </summary>
    public static bool CanUseDefaults(bool? principalEnabled, string? principalConfigJson)
    {
        if (principalEnabled == false) return false;
        if (string.IsNullOrWhiteSpace(principalConfigJson)) return true;
        try
        {
            using var doc = JsonDocument.Parse(principalConfigJson);
            return !(doc.RootElement.ValueKind == JsonValueKind.Object &&
                     doc.RootElement.TryGetProperty("global", out var g) && g.ValueKind == JsonValueKind.Object &&
                     g.TryGetProperty("enabled", out var e) && e.ValueKind == JsonValueKind.False);
        }
        catch (JsonException) { return true; }
    }

    /// <summary>Quita los campos del modo Unificada, ya eliminado, al guardar desde el panel. El resto queda igual.</summary>
    public static string StripRemovedFields(string configJson)
    {
        try
        {
            if (JsonNode.Parse(configJson) is not JsonObject root || root["global"] is not JsonObject global) return configJson;
            if (!global.Remove("platformMode") & !global.Remove("kickBitsPerKick")) return configJson;
            return root.ToJsonString();
        }
        catch (JsonException) { return configJson; }
    }

    /// <summary>Fila a la que se cobran los créditos de voz: siempre la principal de la cuenta; si no se conoce, la dueña de la configuración.</summary>
    public static long CreditUserId(long? principalUserId, long configUserId) => principalUserId ?? configUserId;
}
