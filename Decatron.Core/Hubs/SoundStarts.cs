using System;
using System.Collections.Concurrent;
using System.Linq;

namespace Decatron.Hubs
{
    /// <summary>Un sonido de la biblioteca mandado al overlay. Platform = twitch | kick | web (propinas). ChatText = lo que
    /// escribe el bot en ChatChannel cuando empieza (null = nada).</summary>
    public sealed record SoundStart(string OverlayKey, string LegacyKey, string ButtonName, string? Viewer, string Platform, DateTime SentAtUtc,
        string? ChatChannel = null, string? ChatText = null);

    /// <summary>
    /// F8.2 — Qué sonido empezó a sonar por última vez en cada cuenta. La cola vive en el navegador de OBS: el servidor anota cada sonido
    /// que manda con su id y el overlay de Sound Alerts avisa el id cuando de verdad empieza. En memoria: tras reiniciar se usa el
    /// último registrado en la base. El overlay solo manda un id, nunca nombres.
    /// </summary>
    public static class SoundStarts
    {
        public const int MaxPending = 5000;
        /// <summary>Una cola en pausa puede esperar mucho; pasado esto se olvida.</summary>
        public static readonly TimeSpan Ttl = TimeSpan.FromHours(6);
        private static readonly ConcurrentDictionary<string, SoundStart> _pending = new();
        private static readonly ConcurrentDictionary<(string Key, string Platform), (SoundStart Sound, DateTime At)> _last = new();

        private static readonly ConcurrentDictionary<string, DateTime> _started = new();

        /// <summary>El overlay ya avisó que empezó (solo lo de las últimas horas y desde que arrancó el servidor).</summary>
        public static bool WasStarted(string id) => _started.ContainsKey(id);

        public static void Sent(string id, SoundStart s)
        {
            if (_pending.Count >= MaxPending)
            {
                foreach (var kv in _pending) if (s.SentAtUtc - kv.Value.SentAtUtc > Ttl) _pending.TryRemove(kv.Key, out _);
                foreach (var kv in _pending.OrderBy(x => x.Value.SentAtUtc).Take(Math.Max(0, _pending.Count - MaxPending + MaxPending / 10))) _pending.TryRemove(kv.Key, out _);
            }
            _pending[id] = s;
        }

        /// <summary>
        /// El overlay conectado a <paramref name="channel"/> avisa que empezó. Devuelve la clave de la cuenta, o null si el id no existe,
        /// es de otro canal o ya se había avisado (dos overlays de la misma cuenta).
        /// </summary>
        public static string? Started(string id, string channel, DateTime nowUtc) => Started(id, channel, nowUtc, out _);

        public static string? Started(string id, string channel, DateTime nowUtc, out SoundStart? sound)
        {
            sound = null;
            if (string.IsNullOrEmpty(id) || !_pending.TryGetValue(id, out var s)) return null;
            var key = channel.StartsWith("v2:", StringComparison.OrdinalIgnoreCase) ? channel[3..] : channel;
            if (!string.Equals(key, s.OverlayKey, StringComparison.OrdinalIgnoreCase) && !string.Equals(key, s.LegacyKey, StringComparison.OrdinalIgnoreCase)) return null;
            if (!_pending.TryRemove(id, out _)) return null;
            if (_started.Count >= MaxPending)
                foreach (var kv in _started) if (nowUtc - kv.Value > Ttl) _started.TryRemove(kv.Key, out _);
            _started[id] = nowUtc;
            sound = s;
            _last[(s.OverlayKey.ToLowerInvariant(), s.Platform)] = (s, nowUtc);
            return s.OverlayKey;
        }

        /// <summary>El último que empezó; con platform, solo los de esa plataforma. Null = ninguno desde que arrancó el servidor.</summary>
        public static (SoundStart Sound, DateTime At)? Last(string overlayKey, string? platform = null)
        {
            var key = overlayKey.ToLowerInvariant();
            (SoundStart, DateTime)? best = null;
            foreach (var p in platform != null ? new[] { platform } : new[] { "twitch", "kick", "web" })
                if (_last.TryGetValue((key, p), out var x) && (best == null || x.At > best.Value.Item2)) best = x;
            return best;
        }
    }
}
