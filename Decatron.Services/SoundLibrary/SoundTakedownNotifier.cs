using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.SoundLibrary
{
    /// <summary>
    /// F5.2 — Aviso al Discord de admins de la biblioteca de sonidos: pedido confirmado, apelación nueva, retiro firme por plazo y (F5.3) reporte de contenido ofensivo.
    /// Webhook DiscordSettings:SoundReportsWebhookUrl; vacío = DiscordSettings:AlertWebhookUrl (decisión 2026-12-19). Se lee en cada
    /// envío (recarga en caliente) y nunca lanza: un aviso perdido no frena el pedido.
    /// </summary>
    public sealed class SoundTakedownNotifier
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
        private readonly IConfiguration _config;
        private readonly ILogger<SoundTakedownNotifier> _log;

        public SoundTakedownNotifier(IConfiguration config, ILogger<SoundTakedownNotifier> log) { _config = config; _log = log; }

        private string AdminUrl => (_config["SoundLibrary:PublicBaseUrl"] ?? "https://decatron.net").TrimEnd('/') + "/admin/biblioteca-sonidos";

        /// <summary>Quita lo que Discord interpretaría como mención o formato en un texto que escribió otra persona.</summary>
        public static string Plain(string? s, int max = 120)
        {
            var t = (s ?? "").Replace("\r", " ").Replace("\n", " ").Replace("@", "@\u200b").Replace("`", "'").Replace("*", "").Replace("_", " ").Replace("~", "").Replace("|", "/").Trim();
            return t.Length > max ? t[..max] + "…" : t;
        }

        public Task ConfirmedAsync(long reportId, string soundName)
            => SendAsync($"🔔 Pedido de retiro confirmado (#{reportId}) del sonido «{Plain(soundName)}». Quedó oculto de la biblioteca; el autor tiene 14 días para apelar. {AdminUrl}");

        public Task AppealedAsync(string soundName, string? author)
            => SendAsync($"📝 Apelación nueva de {Plain(author ?? "un autor")} por el sonido «{Plain(soundName)}». Decide un admin: {AdminUrl}");

        private static readonly Dictionary<string, string> ReasonEs = new()
        {
            ["hate"] = "odio o discriminación", ["sexual"] = "sexual o +18 sin marcar", ["violence"] = "violencia", ["spam"] = "spam o engaño", ["other"] = "otro motivo",
        };

        /// <summary>F5.3: primer reporte abierto de contenido ofensivo de un sonido (los siguientes del mismo sonido no avisan).</summary>
        public Task ReportedAsync(string soundName, string reason)
            => SendAsync($"🚩 Reporte de contenido ofensivo del sonido «{Plain(soundName)}» ({ReasonEs.GetValueOrDefault(reason, reason)}). Sigue visible hasta que decida un admin: {AdminUrl}");

        public Task FirmedAsync(string soundName, string? author)
            => SendAsync($"⛔ Retiro firme por plazo vencido sin apelación: «{Plain(soundName)}» ({Plain(author ?? "sin autor")}). Ya no suena en ningún tablero. {AdminUrl}");

        private async Task SendAsync(string message)
        {
            try
            {
                var url = _config["DiscordSettings:SoundReportsWebhookUrl"];
                if (string.IsNullOrWhiteSpace(url)) url = _config["DiscordSettings:AlertWebhookUrl"];
                if (string.IsNullOrWhiteSpace(url))
                {
                    _log.LogWarning("[SoundTakedown] Sin webhook de Discord (SoundReportsWebhookUrl ni AlertWebhookUrl): no se envía el aviso");
                    return;
                }
                var body = JsonSerializer.Serialize(new { content = message, allowed_mentions = new { parse = Array.Empty<string>() } });
                using var response = await Http.PostAsync(url, new StringContent(body, Encoding.UTF8, "application/json"));
                if (!response.IsSuccessStatusCode)
                    _log.LogWarning("[SoundTakedown] Discord respondió {Status} al enviar el aviso", (int)response.StatusCode);
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "[SoundTakedown] No se pudo enviar el aviso a Discord");
            }
        }
    }
}
