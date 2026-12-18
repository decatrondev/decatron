using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Decatron.Services.Payments.MercadoPago
{
    /// <summary>
    /// Reglas puras de Mercado Pago (sin red, sin base, reloj por parámetro). Fuentes leídas el 2026-12-11:
    /// OAuth y referencia /oauth/token (mercadopago.com.pe/developers) y el validador de firmas del SDK oficial
    /// (mercadopago/sdk-python, mercadopago/webhook/validator.py).
    /// </summary>
    public static class MercadoPagoRules
    {
        public const string AuthorizationBase = "https://auth.mercadopago.com/authorization";
        public const string ApiBase = "https://api.mercadopago.com";

        /// <summary>Se renueva el token cuando le quedan menos de estos días (dura 180).</summary>
        public static readonly TimeSpan RefreshWindow = TimeSpan.FromDays(30);

        private static readonly Dictionary<string, string> SiteCurrencies = new(StringComparer.OrdinalIgnoreCase)
        {
            ["MPE"] = "PEN", // Perú
            ["MLC"] = "CLP", // Chile
            ["MLA"] = "ARS", // Argentina
            ["MLM"] = "MXN", // México
            ["MLB"] = "BRL", // Brasil
            ["MCO"] = "COP", // Colombia
            ["MLU"] = "UYU", // Uruguay
        };

        /// <summary>Moneda local del sitio de la cuenta. Vacío si el sitio no se conoce.</summary>
        public static string CurrencyForSite(string? siteId)
            => siteId != null && SiteCurrencies.TryGetValue(siteId.Trim(), out var c) ? c : "";

        /// <summary>Los usuarios de prueba de Mercado Pago tienen nickname TESTUSER… Un canal en modo prueba conectado con otra
        /// cuenta (la real, por la sesión abierta en el navegador) no puede pagar en el checkout de prueba.</summary>
        public static bool LooksLikeTestUser(string? nickname) =>
            !string.IsNullOrWhiteSpace(nickname) && nickname.Trim().StartsWith("TESTUSER", StringComparison.OrdinalIgnoreCase);

        /// <summary>Monedas sin decimales en Mercado Pago (los montos se redondean a entero).</summary>
        /// <summary>
        /// Si una cuenta de este país puede cobrar con nuestra aplicación. Mercado Pago rechaza en el checkout
        /// («La cuenta del vendedor es de otro país») cuando la cuenta y la aplicación son de países distintos.
        /// Lista vacía = sin restricción.
        /// </summary>
        public static bool SiteAllowed(IEnumerable<string> allowedSites, string? siteId)
        {
            var list = allowedSites.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).ToList();
            if (list.Count == 0) return true;
            return !string.IsNullOrWhiteSpace(siteId) && list.Contains(siteId.Trim(), StringComparer.OrdinalIgnoreCase);
        }

        public static bool IsZeroDecimal(string currency)
            => currency is "CLP" or "COP";

        // ---------------------------------------------------------------- PKCE

        /// <summary>code_verifier de 64 caracteres BASE64URL (la doc pide entre 43 y 128).</summary>
        public static string CreateCodeVerifier()
            => Base64Url(RandomNumberGenerator.GetBytes(48));

        /// <summary>code_challenge S256 = BASE64URL(SHA256(verifier)).</summary>
        public static string CodeChallenge(string verifier)
            => Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

        public static string CreateState() => Base64Url(RandomNumberGenerator.GetBytes(24));

        public static string BuildAuthorizationUrl(string clientId, string redirectUri, string state, string codeChallenge)
            => $"{AuthorizationBase}?client_id={Uri.EscapeDataString(clientId)}" +
               "&response_type=code&platform_id=mp" +
               $"&state={Uri.EscapeDataString(state)}" +
               $"&redirect_uri={Uri.EscapeDataString(redirectUri)}" +
               $"&code_challenge={Uri.EscapeDataString(codeChallenge)}&code_challenge_method=S256";

        // ---------------------------------------------------------------- Tokens

        public static DateTime ExpiresAt(DateTime nowUtc, long expiresInSeconds)
            => nowUtc.AddSeconds(expiresInSeconds > 0 ? expiresInSeconds : 15552000);

        public static bool NeedsRefresh(DateTime expiresAtUtc, DateTime nowUtc)
            => expiresAtUtc - nowUtc < RefreshWindow;

        // ---------------------------------------------------------------- Credenciales propias (auth_mode = own)

        public const string AuthOAuth = "oauth";
        public const string AuthOwn = "own";

        /// <summary>
        /// El token de client_credentials dura horas (6 h) y no trae refresh_token: se pide otro cuando le quedan menos de 10 minutos.
        /// </summary>
        public static readonly TimeSpan OwnRefreshWindow = TimeSpan.FromMinutes(10);

        public static bool NeedsRefresh(string? authMode, DateTime expiresAtUtc, DateTime nowUtc)
            => IsOwn(authMode) ? expiresAtUtc - nowUtc < OwnRefreshWindow : NeedsRefresh(expiresAtUtc, nowUtc);

        public static bool IsOwn(string? authMode) => string.Equals(authMode, AuthOwn, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Si la cuenta puede cobrar. Con la aplicación propia del streamer, la aplicación es del país de su cuenta y no hay
        /// regla de país; con OAuth (aplicación de Decatron) la cuenta tiene que ser de un país de <paramref name="allowedSites"/>.
        /// </summary>
        public static bool CanCharge(string? authMode, IEnumerable<string> allowedSites, string? siteId)
            => IsOwn(authMode) || SiteAllowed(allowedSites, siteId);

        /// <summary>Client ID de Mercado Pago: solo dígitos (entre 6 y 30). Se recorta antes de validar.</summary>
        public static bool ValidClientId(string? clientId)
        {
            var v = (clientId ?? "").Trim();
            return v.Length is >= 6 and <= 30 && v.All(char.IsAsciiDigit);
        }

        /// <summary>
        /// Client Secret: letras y números ASCII, entre 16 y 100 caracteres. Rechaza lo que se suele pegar por error
        /// (Access Token APP_USR-… o TEST-…, Public Key), que traen guiones.
        /// </summary>
        public static bool ValidClientSecret(string? clientSecret)
        {
            var v = (clientSecret ?? "").Trim();
            return v.Length is >= 16 and <= 100 && v.All(char.IsAsciiLetterOrDigit);
        }

        // ---------------------------------------------------------------- Pagos

        /// <summary>
        /// Estado de /v1/payments a nuestro estado: approved, pending, rejected, cancelled, refunded, charged_back.
        /// authorized, in_process e in_mediation quedan como pending (todavía no es dinero confirmado).
        /// </summary>
        public static string MapPaymentStatus(string? mpStatus) => (mpStatus ?? "").ToLowerInvariant() switch
        {
            "approved" => "approved",
            "rejected" => "rejected",
            "cancelled" => "cancelled",
            "refunded" => "refunded",
            "charged_back" => "charged_back",
            _ => "pending",
        };

        /// <summary>El pago aprobado coincide con lo que pedimos (misma moneda y monto, con 1 unidad de margen por redondeo).</summary>
        public static bool AmountMatches(decimal expected, string expectedCurrency, decimal paid, string paidCurrency)
            => string.Equals(expectedCurrency, paidCurrency, StringComparison.OrdinalIgnoreCase)
               && paid >= expected - (IsZeroDecimal(expectedCurrency) ? 1m : 0.01m);

        // ---------------------------------------------------------------- Firma de webhooks

        /// <summary>Lee "ts=...,v1=..." del header x-signature. Null si falta alguna parte.</summary>
        public static (string Ts, string V1)? ParseSignature(string? header)
        {
            if (string.IsNullOrWhiteSpace(header)) return null;
            string? ts = null, v1 = null;
            foreach (var part in header.Split(','))
            {
                var i = part.IndexOf('=');
                if (i <= 0) continue;
                var key = part[..i].Trim().ToLowerInvariant();
                var val = part[(i + 1)..].Trim();
                if (key == "ts") ts = val;
                else if (key == "v1" && v1 == null) v1 = val;
            }
            return string.IsNullOrEmpty(ts) || string.IsNullOrEmpty(v1) ? null : (ts, v1);
        }

        /// <summary>
        /// Manifiesto igual al SDK oficial: "id:{data.id};request-id:{x-request-id};ts:{ts};".
        /// Las partes vacías se omiten (salvo ts); los valores van tal cual llegan, recortados.
        /// </summary>
        public static string BuildManifest(string? dataId, string? requestId, string ts)
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(dataId)) parts.Add($"id:{dataId.Trim()}");
            if (!string.IsNullOrWhiteSpace(requestId)) parts.Add($"request-id:{requestId.Trim()}");
            parts.Add($"ts:{ts.Trim()}");
            return string.Join(";", parts) + ";";
        }

        public static string Sign(string secret, string manifest)
            => Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(manifest))).ToLowerInvariant();

        /// <summary>
        /// Comprueba la firma de un aviso. ts puede venir en segundos o en milisegundos (el SDK lo trata como segundos,
        /// su documentación dice milisegundos): se acepta cualquiera de los dos para la tolerancia.
        /// </summary>
        public static bool VerifySignature(string? secret, string? signatureHeader, string? requestId, string? dataId,
            DateTime nowUtc, int toleranceSeconds = 300)
        {
            if (string.IsNullOrEmpty(secret)) return false;
            var sig = ParseSignature(signatureHeader);
            if (sig == null) return false;
            var expected = Sign(secret, BuildManifest(dataId, requestId, sig.Value.Ts));
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(sig.Value.V1.ToLowerInvariant())))
                return false;
            if (!long.TryParse(sig.Value.Ts, out var ts)) return false;
            var tsMs = ts > 100_000_000_000 ? ts : ts * 1000;
            var nowMs = new DateTimeOffset(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
            return Math.Abs(nowMs - tsMs) <= toleranceSeconds * 1000L;
        }

        private static string Base64Url(byte[] bytes)
            => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
