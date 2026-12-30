using System.Security.Cryptography;
using Decatron.Core.Models;
using Microsoft.Extensions.Caching.Memory;

namespace Decatron.Services.Accounts
{
    /// <summary>Una cuenta de Twitch, Kick o Discord que acaba de demostrar que es suya iniciando sesión.</summary>
    public sealed record ExternalIdentity(string Platform, string Id, string Name, string? Avatar, string? Email,
        string AccessToken, string? RefreshToken, int ExpiresIn, TwitchUser? Twitch = null, TokenResponse? TwitchToken = null);

    public sealed record PendingConnection(long UserId, ExternalIdentity Identity);

    /// <summary>
    /// Conectar una cuenta tiene dos mitades. La vuelta del inicio de sesión NUNCA une nada: solo guarda la identidad aquí con un código.
    /// La unión la confirma desde el panel, con su sesión, la misma persona que la empezó. Así, ni una cookie cambiada a mano ni un enlace
    /// enviado a otra persona sirven para colgar una cuenta de otra.
    /// </summary>
    public static class ConnectFlow
    {
        private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(10);

        public static string Start(IMemoryCache cache, long userId)
        {
            var nonce = NewCode();
            cache.Set($"connect_start:{nonce}", userId, Ttl);
            return nonce;
        }

        public static long? TakeStart(IMemoryCache cache, string? nonce)
        {
            if (string.IsNullOrEmpty(nonce) || !cache.TryGetValue($"connect_start:{nonce}", out long userId)) return null;
            cache.Remove($"connect_start:{nonce}");
            return userId;
        }

        public static string Save(IMemoryCache cache, long userId, ExternalIdentity identity)
        {
            var code = NewCode();
            cache.Set($"connect_ready:{code}", new PendingConnection(userId, identity), Ttl);
            return code;
        }

        /// <summary>Devuelve null también cuando el código es de otra persona, y en ese caso no lo gasta.</summary>
        public static PendingConnection? Get(IMemoryCache cache, string? code, long userId, bool consume = false)
        {
            if (string.IsNullOrEmpty(code) || !cache.TryGetValue($"connect_ready:{code}", out PendingConnection? p) || p?.UserId != userId) return null;
            if (consume) cache.Remove($"connect_ready:{code}");
            return p;
        }

        public static string ReadyUrl(string front, string code) => $"{front}/settings?tab=account&connect={code}";
        public static string ErrorUrl(string front, string reason) => $"{front}/settings?tab=account&connect_error={Uri.EscapeDataString(reason)}";

        private static string NewCode() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
    }
}
