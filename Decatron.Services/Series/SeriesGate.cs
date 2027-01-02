using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Decatron.Core.Models;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Services.Series
{
    /// <summary>Lo que cuenta el servidor de Minecraft al pedir la lista.</summary>
    public sealed record SeriesGateReport(string? Mod, string? Minecraft, string? Loader, int Online);

    /// <summary>
    /// Puerta del servidor: el complemento que el streamer instala en su servidor pide cada pocos segundos quién puede entrar.
    /// La clave se muestra una sola vez; aquí se guarda su huella.
    /// </summary>
    public static class SeriesGate
    {
        /// <summary>Cada cuánto pide la lista el servidor.</summary>
        public const int PollSeconds = 10;
        /// <summary>Sin noticias en este tiempo, el panel la da por desconectada.</summary>
        public static readonly TimeSpan OnlineWindow = TimeSpan.FromSeconds(75);

        private const string Prefix = "dsg_";
        private const string Chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789";
        private static readonly Regex KeyRx = new("^dsg_[A-Za-z0-9]{40}$", RegexOptions.Compiled);

        public static string NewKey() => Prefix + RandomNumberGenerator.GetString(Chars, 40);
        public static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();

        /// <summary>«Bearer dsg_…» → la clave; null si no lo es.</summary>
        public static string? ReadKey(string? authorization)
        {
            var key = authorization?.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) == true ? authorization[7..].Trim() : null;
            return key != null && KeyRx.IsMatch(key) ? key : null;
        }

        public static bool IsConnected(GameSeriesGate g, DateTime now) => g.LastSeenAt != null && now - g.LastSeenAt.Value < OnlineWindow;

        private static string? Short(string? s, int max)
        {
            var clean = new string((s ?? "").Where(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '+' or '_').Take(max).ToArray());
            return clean.Length == 0 ? null : clean;
        }

        public static Task<GameSeriesGate?> FindAsync(DecatronDbContext db, long seriesId) =>
            db.GameSeriesGates.AsNoTracking().FirstOrDefaultAsync(g => g.SeriesId == seriesId);

        /// <summary>Clave nueva; si había otra, deja de valer en el acto.</summary>
        public static async Task<(string Key, GameSeriesGate Gate)> RenewAsync(DecatronDbContext db, long seriesId, DateTime now)
        {
            var key = NewKey();
            var g = await db.GameSeriesGates.FirstOrDefaultAsync(x => x.SeriesId == seriesId);
            if (g == null) db.GameSeriesGates.Add(g = new GameSeriesGate { SeriesId = seriesId });
            (g.KeyHash, g.KeyHint, g.CreatedAt, g.LastSeenAt, g.ModVersion, g.McVersion, g.Loader, g.Online) = (Hash(key), key[^4..], now, null, null, null, null, 0);
            await db.SaveChangesAsync();
            return (key, g);
        }

        public static async Task RemoveAsync(DecatronDbContext db, long seriesId) =>
            await db.GameSeriesGates.Where(g => g.SeriesId == seriesId).ExecuteDeleteAsync();

        public static async Task<GameSeries?> FindSeriesAsync(DecatronDbContext db, string key)
        {
            var hash = Hash(key);
            return await (from g in db.GameSeriesGates.AsNoTracking() join s in db.GameSeries.AsNoTracking() on g.SeriesId equals s.Id where g.KeyHash == hash select s).FirstOrDefaultAsync();
        }

        /// <summary>Cuentas de Minecraft que pueden entrar ahora. En borrador o terminada, ninguna: solo los administradores del servidor.</summary>
        public static async Task<List<string>> PlayersAsync(DecatronDbContext db, GameSeries s) => (await MembersAsync(db, s)).Select(m => m.McUuid).ToList();

        /// <summary>Los aceptados sin bloqueo de una serie activa.</summary>
        public static async Task<List<GameSeriesMember>> MembersAsync(DecatronDbContext db, GameSeries s)
        {
            if (!SeriesRules.IsActive(s.Status)) return new();
            var blocks = await db.GameSeriesBlocks.AsNoTracking().Where(b => b.ChannelOwnerId == s.ChannelOwnerId && (b.SeriesId == null || b.SeriesId == s.Id)).ToListAsync();
            var members = await db.GameSeriesMembers.AsNoTracking().Where(m => m.SeriesId == s.Id && m.Status == SeriesRules.Accepted).OrderBy(m => m.Id).ToListAsync();
            return members.Where(m => !SeriesRules.IsBlocked(blocks, s.Id, SeriesStore.PersonOf(m))).ToList();
        }

        public static Task<int> SeenAsync(DecatronDbContext db, long seriesId, SeriesGateReport r, DateTime now)
        {
            var (mod, mc, loader, online) = (Short(r.Mod, 20), Short(r.Minecraft, 20), Short(r.Loader, 10), (short)Math.Clamp(r.Online, 0, 9999));
            return db.GameSeriesGates.Where(g => g.SeriesId == seriesId).ExecuteUpdateAsync(u => u
                .SetProperty(g => g.LastSeenAt, now).SetProperty(g => g.ModVersion, mod).SetProperty(g => g.McVersion, mc)
                .SetProperty(g => g.Loader, loader).SetProperty(g => g.Online, online));
        }
    }
}
