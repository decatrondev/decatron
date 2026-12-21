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

        /// <summary>null = token inválido, vencido o de otro emisor.</summary>
        public ExtensionViewer? Validate(string? token)
        {
            var keys = Keys();
            if (keys.Count == 0 || string.IsNullOrWhiteSpace(token) || token.Length > 4096) return null;
            try
            {
                var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
                var principal = handler.ValidateToken(token, new TokenValidationParameters
                {
                    ValidateIssuer = false, ValidateAudience = false, // Twitch no los manda
                    ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 },
                    IssuerSigningKeys = keys, TryAllIssuerSigningKeys = true, ValidateIssuerSigningKey = true,
                    RequireSignedTokens = true, RequireExpirationTime = true, ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(30),
                }, out _);
                string? Claim(string type) => principal.Claims.FirstOrDefault(c => c.Type == type)?.Value;
                static bool IsId(string? v) => !string.IsNullOrEmpty(v) && v.Length <= 20 && v.All(char.IsAsciiDigit);
                var channel = Claim("channel_id"); var role = Claim("role"); var user = Claim("user_id");
                if (!IsId(channel) || role == null || !Roles.Contains(role)) return null; // «external» son los tokens de servidor
                return new ExtensionViewer(channel!, Claim("opaque_user_id") ?? "", IsId(user) ? user : null, role);
            }
            catch (Exception ex) when (ex is SecurityTokenException or ArgumentException) { return null; }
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
