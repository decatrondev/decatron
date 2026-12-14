using System;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.Payments
{
    public sealed record PayPalCapture(bool Completed, string? Status, decimal Amount, string Currency, string? CaptureId, string? CustomId);

    /// <summary>
    /// Órdenes de PayPal con el dinero directo al streamer (payee = su correo), con las mismas credenciales y modo que Tips
    /// (sección PayPalSettings). Lo usa el Árbol de regalos; los tips siguen con su propio flujo en TipsController.
    /// </summary>
    public class PayPalOrders
    {
        private readonly IHttpClientFactory _http;
        private readonly IConfiguration _config;
        private readonly ILogger<PayPalOrders> _logger;

        public PayPalOrders(IHttpClientFactory http, IConfiguration config, ILogger<PayPalOrders> logger)
        {
            _http = http; _config = config; _logger = logger;
        }

        private IConfigurationSection S => _config.GetSection("PayPalSettings");
        private bool Live => (S["Mode"] ?? "sandbox") == "live";
        private string BaseUrl => Live ? "https://api-m.paypal.com" : "https://api-m.sandbox.paypal.com";

        /// <summary>Mismo criterio que TipsController.GetPayPalCredentials.</summary>
        public (string ClientId, string Secret) Credentials => Live
            ? (S["LiveClientId"] ?? S["ClientId"] ?? "", S["LiveClientSecret"] ?? S["ClientSecret"] ?? "")
            : (S["ClientId"] ?? "", S["ClientSecret"] ?? "");

        /// <summary>Monedas que acepta PayPal (lista vigente leída en MP0, 2026-12-11). No acepta PEN ni CLP.</summary>
        public static bool SupportsCurrency(string currency) => currency.ToUpperInvariant() is
            "AUD" or "BRL" or "CAD" or "CNY" or "CZK" or "DKK" or "EUR" or "HKD" or "HUF" or "ILS" or "JPY" or "MYR" or
            "MXN" or "TWD" or "NZD" or "NOK" or "PHP" or "PLN" or "GBP" or "SGD" or "SEK" or "CHF" or "THB" or "USD";

        private async Task<string?> TokenAsync(HttpClient client, CancellationToken ct)
        {
            var (id, secret) = Credentials;
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/v1/oauth2/token");
            req.Headers.Add("Accept", "application/json");
            req.Headers.Add("Authorization", "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{id}:{secret}")));
            req.Content = new StringContent("grant_type=client_credentials", Encoding.UTF8, "application/x-www-form-urlencoded");
            using var res = await client.SendAsync(req, ct);
            if (!res.IsSuccessStatusCode) { _logger.LogWarning("[PayPal] Token respondió {Status}", (int)res.StatusCode); return null; }
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
            return doc.RootElement.TryGetProperty("access_token", out var t) ? t.GetString() : null;
        }

        /// <summary>Crea la orden. Devuelve su id o null.</summary>
        public async Task<string?> CreateOrderAsync(string payeeEmail, string currency, decimal amount, string description, string customId, CancellationToken ct = default)
        {
            try
            {
                using var client = _http.CreateClient();
                client.Timeout = TimeSpan.FromSeconds(20);
                var token = await TokenAsync(client, ct);
                if (token == null) return null;
                var value = currency.ToUpperInvariant() is "JPY" or "HUF" or "TWD" ? Math.Round(amount, 0).ToString("F0") : amount.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
                var order = new
                {
                    intent = "CAPTURE",
                    purchase_units = new[]
                    {
                        new { amount = new { currency_code = currency, value }, payee = new { email_address = payeeEmail }, description, custom_id = customId },
                    },
                };
                using var req = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/v2/checkout/orders");
                req.Headers.Add("Accept", "application/json");
                req.Headers.Add("Authorization", $"Bearer {token}");
                req.Content = new StringContent(JsonSerializer.Serialize(order), Encoding.UTF8, "application/json");
                using var res = await client.SendAsync(req, ct);
                var text = await res.Content.ReadAsStringAsync(ct);
                if (!res.IsSuccessStatusCode) { _logger.LogWarning("[PayPal] Crear orden respondió {Status}", (int)res.StatusCode); return null; }
                using var doc = JsonDocument.Parse(text);
                return doc.RootElement.TryGetProperty("id", out var oid) ? oid.GetString() : null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "[PayPal] Error creando la orden");
                return null;
            }
        }

        /// <summary>Captura la orden y devuelve lo que PayPal cobró de verdad (monto, moneda y custom_id de la captura).</summary>
        public async Task<PayPalCapture?> CaptureAsync(string orderId, CancellationToken ct = default)
        {
            try
            {
                using var client = _http.CreateClient();
                client.Timeout = TimeSpan.FromSeconds(25);
                var token = await TokenAsync(client, ct);
                if (token == null) return null;
                using var req = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/v2/checkout/orders/{Uri.EscapeDataString(orderId)}/capture");
                req.Headers.Add("Accept", "application/json");
                req.Headers.Add("Authorization", $"Bearer {token}");
                req.Content = new StringContent("{}", Encoding.UTF8, "application/json");
                using var res = await client.SendAsync(req, ct);
                var text = await res.Content.ReadAsStringAsync(ct);
                if (!res.IsSuccessStatusCode) { _logger.LogWarning("[PayPal] Capturar orden respondió {Status}", (int)res.StatusCode); return new PayPalCapture(false, "failed", 0, "", null, null); }
                using var doc = JsonDocument.Parse(text);
                var r = doc.RootElement;
                var status = r.TryGetProperty("status", out var st) ? st.GetString() : null;
                var cap = r.GetProperty("purchase_units")[0].GetProperty("payments").GetProperty("captures")[0];
                var amount = cap.GetProperty("amount");
                decimal.TryParse(amount.GetProperty("value").GetString(), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var value);
                return new PayPalCapture(status == "COMPLETED", status, value, amount.GetProperty("currency_code").GetString() ?? "",
                    cap.TryGetProperty("id", out var cid) ? cid.GetString() : null,
                    cap.TryGetProperty("custom_id", out var cu) ? cu.GetString() : null);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "[PayPal] Error capturando la orden");
                return null;
            }
        }
    }
}
