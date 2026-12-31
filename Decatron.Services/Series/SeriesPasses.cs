using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Caching.Memory;

namespace Decatron.Services.Series
{
    /// <summary>
    /// Pases para entrar al servidor de una serie: el launcher pide uno al pulsar «Jugar» y lo renueva mientras el juego está abierto; al cerrarlo, lo devuelve.
    /// La puerta solo deja pasar a quien tiene uno, así que conocer la dirección no alcanza. Viven en memoria: si el bot se reinicia,
    /// el launcher los renueva en su siguiente vuelta.
    /// </summary>
    public sealed class SeriesPasses
    {
        /// <summary>Alcanza para abrir un modpack pesado y para dos renovaciones fallidas.</summary>
        public static readonly TimeSpan Ttl = TimeSpan.FromMinutes(10);
        /// <summary>Cada cuánto lo renueva el launcher.</summary>
        public const int RenewSeconds = 180;

        private readonly IMemoryCache _cache;
        public SeriesPasses(IMemoryCache cache) => _cache = cache;

        private static (string, long, string) Key(long seriesId, string uuid) => ("series-pass", seriesId, uuid);

        public void Give(long seriesId, string uuid) => _cache.Set(Key(seriesId, uuid), true, Ttl);

        /// <summary>Cerró el juego: ya no entra hasta volver a pulsar «Jugar».</summary>
        public void Drop(long seriesId, string uuid) => _cache.Remove(Key(seriesId, uuid));

        /// <summary>De estas cuentas, las que tienen un pase vigente.</summary>
        public List<string> Among(long seriesId, IEnumerable<string> players) => players.Where(p => _cache.TryGetValue(Key(seriesId, p), out _)).ToList();
    }
}
