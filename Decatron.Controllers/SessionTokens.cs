using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Decatron.Attributes;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Core.Settings;
using Microsoft.IdentityModel.Tokens;

namespace Decatron.Services.Accounts
{
    /// <summary>El JWT del panel. Uno solo para Twitch, Kick y Discord: la fila de users decide qué nombre y qué foto lleva.</summary>
    public static class SessionTokens
    {
        public static string Create(User user, JwtSettings settings)
        {
            var twitch = !string.IsNullOrEmpty(user.TwitchId);
            var kick = !twitch && !string.IsNullOrEmpty(user.KickId);
            var discord = !twitch && !kick && !string.IsNullOrEmpty(user.DiscordId);
            var name = kick ? user.KickUsername ?? user.Login : discord ? user.DiscordUsername ?? user.Login : user.Login;
            var image = kick ? user.KickProfilePic : discord ? user.DiscordAvatar : null;
            var now = DateTime.UtcNow;
            var claims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new Claim(ClaimTypes.Name, name),
                new Claim(ClaimTypes.GivenName, user.DisplayName ?? name),
                new Claim("AuthProvider", user.AuthProvider ?? "twitch"),
                new Claim("TwitchId", user.TwitchId ?? ""),
                new Claim("KickId", user.KickId ?? ""),
                new Claim("DiscordId", user.DiscordId ?? ""),
                new Claim("ProfileImage", image ?? user.ProfileImageUrl ?? ""),
                new Claim("Email", (discord ? user.DiscordEmail : null) ?? user.Email ?? ""),
                new Claim(BuyerClaims.Tenant, (TenantAmbient.Current ?? 1).ToString()) // la sesión vale solo en el subdominio de su tenant
            };
            var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(settings.SecretKey));
            var token = new JwtSecurityToken(claims: claims, notBefore: now, expires: now.AddMinutes(settings.ExpiryMinutes),
                signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
            return new JwtSecurityTokenHandler().WriteToken(token);
        }
    }
}
