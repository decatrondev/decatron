using System;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace Decatron.Core.Helpers
{
    /// <summary>Twitch dijo que ese permiso ya no vale: solo se arregla cuando la persona vuelve a entrar con Twitch.</summary>
    public sealed class TwitchRefreshRejectedException : Exception
    {
        public TwitchRefreshRejectedException() : base("Twitch rechazó el refresh token: hace falta volver a entrar con Twitch") { }
    }

    /// <summary>
    /// Permisos que Twitch ya rechazó, para no volver a pedirlos cada media hora. Se guarda solo una huella; al volver a entrar, el token
    /// cambia y deja de estar rechazado. Vive en memoria: tras un reinicio se prueba una vez más.
    /// </summary>
    public static class RejectedRefreshTokens
    {
        private static readonly ConcurrentDictionary<string, string> Rejected = new();

        public static string UserKey(long userId) => $"user:{userId}";
        public static string BotKey(int botTokenId) => $"bot:{botTokenId}";

        public static void Add(string key, string refreshToken) => Rejected[key] = Print(refreshToken);
        public static bool Contains(string key, string? refreshToken) =>
            !string.IsNullOrEmpty(refreshToken) && Rejected.TryGetValue(key, out var p) && p == Print(refreshToken);

        /// <summary>¿Es un rechazo definitivo? Un fallo de red, del servidor de Twitch o de la app no lo es y se reintenta.</summary>
        public static bool IsRejection(int status, string? body) =>
            status is 400 or 401 && body?.Contains("invalid refresh token", StringComparison.OrdinalIgnoreCase) == true;

        private static string Print(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    }
}
