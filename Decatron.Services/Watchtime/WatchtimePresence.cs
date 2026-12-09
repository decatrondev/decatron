using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace Decatron.Services.Watchtime
{
    /// <summary>
    /// Quién escribió en el chat desde el último tick, por (tenant, canal). Lo llena el chat (EventSub e IRC, una vez por mensaje)
    /// y lo vacía WatchtimeTickService cada minuto. Se marca aunque el estado en memoria diga offline: el tick confirma con Twitch
    /// y descarta lo de canales que no están en vivo.
    /// </summary>
    public static class WatchtimePresence
    {
        private static readonly ConcurrentDictionary<string, ConcurrentDictionary<string, string>> _seen = new();

        private static string Key(long tenant, string channelId) => tenant + "|" + channelId;

        public static void Mark(long tenant, string channelId, string userId, string username)
        {
            if (string.IsNullOrWhiteSpace(channelId) || string.IsNullOrWhiteSpace(userId)) return;
            _seen.GetOrAdd(Key(tenant, channelId), _ => new ConcurrentDictionary<string, string>())[userId] = username ?? "";
        }

        /// <summary>Saca y devuelve los presentes del canal (user_id → login).</summary>
        public static Dictionary<string, string> Drain(long tenant, string channelId)
        {
            if (!_seen.TryRemove(Key(tenant, channelId), out var bag)) return new Dictionary<string, string>();
            return new Dictionary<string, string>(bag);
        }

        /// <summary>Solo para pruebas.</summary>
        internal static void Clear() => _seen.Clear();
    }
}
