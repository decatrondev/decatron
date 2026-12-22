using System.Text.Json;
using System.Security.Claims;
using System.Globalization;
using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using Decatron.Services.TwitchExtension;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;

namespace Decatron.Controllers
{
    /// <summary>
    /// F7.1 — Valida el JWT de la extensión oficial de Twitch con el secreto compartido. El canal, la persona y el rol salen solo de
    /// aquí, nunca de lo que diga el front. Configuración (appsettings.Secrets.json, se lee en caliente): TwitchExtension:ClientId,
    /// Secret (base64, el de la consola), PreviousSecret (al rotarlo: el anterior sigue valiendo un rato) y AllowLocalTest.
    /// </summary>
    public sealed class TwitchExtensionAuth
    {
        private static readonly string[] Roles = { "broadcaster", "moderator", "viewer" };
        private readonly IConfiguration _config;
        public TwitchExtensionAuth(IConfiguration config) { _config = config; }

        private List<SecurityKey> Keys()
        {
            var keys = new List<SecurityKey>();
            foreach (var name in new[] { "TwitchExtension:Secret", "TwitchExtension:PreviousSecret" })
            {
                var raw = _config[name];
                if (string.IsNullOrWhiteSpace(raw)) continue;
                try { var bytes = Convert.FromBase64String(raw.Trim()); if (bytes.Length >= 32) keys.Add(new SymmetricSecurityKey(bytes)); }
                catch (FormatException) { } // secreto mal copiado: como si no estuviera
            }
            return keys;
        }

        /// <summary>Sin secreto la extensión no existe todavía: sus rutas responden 404.</summary>
        public bool Configured => Keys().Count > 0;

        private ClaimsPrincipal? Read(string? token, int maxLength)
        {
            var keys = Keys();
            if (keys.Count == 0 || string.IsNullOrWhiteSpace(token) || token.Length > maxLength) return null;
            try
            {
                return new JwtSecurityTokenHandler { MapInboundClaims = false }.ValidateToken(token, new TokenValidationParameters
                {
                    ValidateIssuer = false, ValidateAudience = false, // Twitch no los manda
                    ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 },
                    IssuerSigningKeys = keys, TryAllIssuerSigningKeys = true, ValidateIssuerSigningKey = true,
                    RequireSignedTokens = true, RequireExpirationTime = true, ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(30),
                }, out _);
            }
            catch (Exception ex) when (ex is SecurityTokenException or ArgumentException) { return null; }
        }

        private static string? Claim(ClaimsPrincipal p, string type) => p.Claims.FirstOrDefault(c => c.Type == type)?.Value;
        private static bool IsId(string? v) => !string.IsNullOrEmpty(v) && v.Length <= 20 && v.All(char.IsAsciiDigit);

        /// <summary>null = token inválido, vencido o de otro emisor.</summary>
        public ExtensionViewer? Validate(string? token)
        {
            if (Read(token, 4096) is not ClaimsPrincipal p) return null;
            var channel = Claim(p, "channel_id"); var role = Claim(p, "role"); var user = Claim(p, "user_id");
            if (!IsId(channel) || role == null || !Roles.Contains(role)) return null; // «external» son los tokens de servidor
            return new ExtensionViewer(channel!, Claim(p, "opaque_user_id") ?? "", IsId(user) ? user : null, role);
        }

        private const string PassTopic = "decatron_bits_pass";

        /// <summary>F7.6 — Permiso para cobrar, firmado por nosotros con el mismo secreto. Sin rol ni canal de Twitch: no sirve como token de espectador.</summary>
        public string SignPass(BitsPass pass)
        {
            var payload = new JwtPayload
            {
                ["topic"] = PassTopic, ["ch"] = pass.ChannelId, ["btn"] = pass.ButtonId.ToString(CultureInfo.InvariantCulture), ["sku"] = pass.Sku,
                ["exp"] = DateTimeOffset.UtcNow.AddHours(2).ToUnixTimeSeconds(), // comprar Bits en medio puede tardar
            };
            return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(new JwtHeader(new SigningCredentials(Keys()[0], SecurityAlgorithms.HmacSha256)), payload));
        }

        public BitsPass? ReadPass(string? token)
        {
            if (Read(token, 4096) is not ClaimsPrincipal p || Claim(p, "topic") != PassTopic) return null;
            var channel = Claim(p, "ch"); var sku = Claim(p, "sku");
            return IsId(channel) && sku != null && long.TryParse(Claim(p, "btn"), NumberStyles.None, CultureInfo.InvariantCulture, out var button) ? new(channel!, button, sku) : null;
        }

        /// <summary>F7.6 — Recibo de Bits de Twitch. null = no lo firmó Twitch, venció o no trae lo necesario.</summary>
        public BitsReceipt? ReadReceipt(string? token)
        {
            if (Read(token, 16384) is not ClaimsPrincipal p || Claim(p, "topic") != "bits_transaction_receipt" || Claim(p, "data") is not string json) return null;
            try
            {
                using var doc = JsonDocument.Parse(json);
                var d = doc.RootElement; var product = d.GetProperty("product"); var cost = product.GetProperty("cost");
                var amount = cost.GetProperty("amount"); // la documentación lo muestra como texto; se acepta también como número
                var bits = amount.ValueKind == JsonValueKind.Number ? amount.GetInt32() : int.Parse(amount.GetString()!, NumberStyles.None, CultureInfo.InvariantCulture);
                var id = d.GetProperty("transactionId").GetString(); var user = d.GetProperty("userId").GetString(); var sku = product.GetProperty("sku").GetString();
                if (string.IsNullOrEmpty(id) || id.Length > 100 || !IsId(user) || string.IsNullOrEmpty(sku) || bits <= 0 || cost.GetProperty("type").GetString() != "bits") return null;
                return new(id, user!, sku, bits);
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException or ArgumentNullException) { return null; }
        }

        /// <summary>Desde dónde puede llamar el navegador: el dominio propio de la extensión en Twitch y, solo si se activa, la prueba local.</summary>
        public static bool OriginAllowed(IConfiguration config, string origin)
        {
            var id = config["TwitchExtension:ClientId"]?.Trim().ToLowerInvariant();
            if (!string.IsNullOrEmpty(id) && origin == $"https://{id}.ext-twitch.tv") return true;
            return string.Equals(config["TwitchExtension:AllowLocalTest"], "true", StringComparison.OrdinalIgnoreCase)
                && Uri.TryCreate(origin, UriKind.Absolute, out var u) && u.Host == "localhost";
        }
    }
}
