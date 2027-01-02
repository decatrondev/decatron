using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Decatron.Core.Models;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Services.Series
{
    /// <summary>Un jugador en el envío. OutSince: milisegundos desde 1970, solo si no le quedan vidas.</summary>
    public sealed record LivesEntry(string? Uuid, string? Name, int Lives, int? Deaths, long? OutSince, bool Recovered);

    /// <summary>Lo que manda el servidor: siempre la lista completa, así que un envío perdido lo corrige el siguiente.</summary>
    public sealed record LivesReport(long SentAt, List<LivesEntry>? Players);

    /// <summary>
    /// Vidas de una serie. Las lleva un complemento propio del servidor de Minecraft, que es quien manda: aquí solo queda una copia para mostrarla.
    /// </summary>
    public static class SeriesLives
    {
        public const int MaxLives = 4, MaxPlayers = 500, MaxDeaths = 1_000_000;
        /// <summary>Un envío más viejo que el último se descarta, salvo que el último sea de hace rato: puede que corrigieran la hora del servidor.</summary>
        public static readonly TimeSpan LateWindow = TimeSpan.FromMinutes(10);

        /// <summary>UUID con o sin guiones → como se guarda (32 letras); null si no lo es.</summary>
        public static string? Uuid(string? s) => Guid.TryParse(s, out var g) ? g.ToString("N") : null;

        private static DateTime? Date(long? ms, DateTime now)
        {
            if (ms is not > 0 || ms > new DateTimeOffset(now).ToUnixTimeMilliseconds() + 86_400_000) return null;
            return DateTimeOffset.FromUnixTimeMilliseconds(ms.Value).UtcDateTime;
        }

        public static bool IsValid(LivesReport? r) => r is { SentAt: > 0, Players: { Count: <= MaxPlayers } p }
            && p.All(x => x != null && Uuid(x.Uuid) != null && x.Lives is >= 0 and <= MaxLives && x.Deaths is null or >= 0 and <= MaxDeaths);

        public static bool IsLate(GameSeries s, long sentAt, DateTime now) => sentAt < s.LivesSent && s.LivesAt != null && now - s.LivesAt.Value < LateWindow;

        /// <summary>Guarda el envío. Ignored: cuentas que no están aceptadas. Code: ok | invalid_lives | late | not_found.</summary>
        public static async Task<(string Code, int Saved, List<string> Ignored)> SaveAsync(DecatronDbContext db, long seriesId, LivesReport? report, DateTime now)
        {
            if (!IsValid(report)) return ("invalid_lives", 0, new());
            var s = await db.GameSeries.FirstOrDefaultAsync(x => x.Id == seriesId);
            if (s == null) return ("not_found", 0, new());
            if (IsLate(s, report!.SentAt, now)) return ("late", 0, new());
            var sent = new Dictionary<string, LivesEntry>();
            foreach (var p in report.Players!) sent[Uuid(p.Uuid)!] = p;
            var members = await db.GameSeriesMembers.Where(m => m.SeriesId == seriesId && m.Status == SeriesRules.Accepted).ToListAsync();
            var saved = 0;
            foreach (var m in members)
            {
                // Quien no viene en la lista todavía no ha entrado
                sent.Remove(m.McUuid, out var p);
                (m.Lives, m.Deaths, m.OutSince, m.Recovered) = ((short?)p?.Lives, p?.Deaths, p?.Lives == 0 ? Date(p.OutSince, now) : null, p?.Recovered == true);
                if (p != null) saved++;
            }
            (s.LivesAt, s.LivesSent) = (now, report.SentAt);
            await db.SaveChangesAsync();
            return ("ok", saved, sent.Keys.Select(k => Guid.ParseExact(k, "N").ToString()).ToList());
        }

        /// <summary>La serie, si quiere que su lista la lea cualquiera y está activa.</summary>
        public static async Task<GameSeries?> FindPublicAsync(DecatronDbContext db, string? code)
        {
            var s = await SeriesStore.FindByCodeAsync(db, code);
            return s is { PublicPlayers: true } && SeriesRules.IsActive(s.Status) ? s : null;
        }

        public static string? ChannelUrl(string platform, string login) => platform switch
        {
            "twitch" => "https://www.twitch.tv/" + Uri.EscapeDataString(login),
            "kick" => "https://kick.com/" + Uri.EscapeDataString(login),
            _ => null,
        };

        public static async Task<string> SetPublicAsync(DecatronDbContext db, GameSeries s, bool on)
        {
            s.PublicPlayers = on;
            await db.SaveChangesAsync();
            return "ok";
        }

        public static async Task<string> HideChannelAsync(DecatronDbContext db, long seriesId, long memberId, bool hide)
        {
            var m = await db.GameSeriesMembers.FirstOrDefaultAsync(x => x.SeriesId == seriesId && x.Id == memberId);
            if (m == null) return "not_found";
            m.HideChannel = hide;
            await db.SaveChangesAsync();
            return "ok";
        }
    }
}
