using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Decatron.Core.Interfaces;
using Decatron.Data;
using Decatron.Services.Accounts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.SoundLibrary
{
    /// <summary>
    /// Ajustes del ranking (sound_board_channels.settings → "ranking"). Base decidida 2026-12-21: encendido, mes actual, Twitch y Kick
    /// juntos, 10 personas; la lista de propinas y sus montos, apagados.
    /// </summary>
    public sealed record BoardRankingSettings(bool Enabled, IReadOnlyList<string> Periods, string DefaultPeriod, bool Split, int Size,
        IReadOnlyList<string> Hidden, bool Tips, bool TipAmounts, bool CountOwn = false, bool CountBots = false)
    {
        public static readonly string[] AllPeriods = { "stream", "week", "month", "all" };
        public static readonly int[] Sizes = { 5, 10, 25, 50 };
        public const int HiddenMax = 100, NameMax = 60;
        public static readonly BoardRankingSettings Default = new(true, AllPeriods, "month", false, 10, Array.Empty<string>(), false, false);

        /// <summary>Deja los ajustes válidos: períodos conocidos en su orden, el inicial entre ellos y nombres limpios.</summary>
        public static BoardRankingSettings Clean(bool enabled, IEnumerable<string>? periods, string? defaultPeriod, bool split, int size,
            IEnumerable<string>? hidden, bool tips, bool tipAmounts, bool countOwn = false, bool countBots = false)
        {
            var chosen = AllPeriods.Where(p => periods?.Contains(p) ?? true).ToArray();
            if (chosen.Length == 0) chosen = AllPeriods;
            var first = defaultPeriod != null && chosen.Contains(defaultPeriod) ? defaultPeriod : chosen.Contains(Default.DefaultPeriod) ? Default.DefaultPeriod : chosen[0];
            var names = (hidden ?? Array.Empty<string>()).Select(Name).Where(n => n.Length is > 0 and <= NameMax).Distinct().Take(HiddenMax).ToArray();
            return new(enabled, chosen, first, split, Sizes.Contains(size) ? size : Default.Size, names, tips, tipAmounts, countOwn, countBots);
        }

        /// <summary>Nombre comparable: sin @, sin espacios alrededor y en minúsculas.</summary>
        public static string Name(string? s) => (s ?? "").Trim().TrimStart('@').Trim().ToLowerInvariant();

        public static BoardRankingSettings Parse(string? settingsJson)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(settingsJson)) return Default;
                using var doc = JsonDocument.Parse(settingsJson);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("ranking", out var r) || r.ValueKind != JsonValueKind.Object) return Default;
                bool Flag(string key, bool fallback) => r.TryGetProperty(key, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False
                    ? v.ValueKind == JsonValueKind.True : fallback;
                string[]? List(string key) => r.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Array
                    ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToArray() : null;
                return Clean(Flag("enabled", true), List("periods"),
                    r.TryGetProperty("defaultPeriod", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null,
                    Flag("split", false), r.TryGetProperty("size", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out var n) ? n : Default.Size,
                    List("hidden"), Flag("tips", false), Flag("tipAmounts", false), Flag("countOwn", false), Flag("countBots", false));
            }
            catch (JsonException) { return Default; }
        }

        public Dictionary<string, object> ToJson() => new()
        {
            ["enabled"] = Enabled, ["periods"] = Periods, ["defaultPeriod"] = DefaultPeriod, ["split"] = Split, ["size"] = Size,
            ["hidden"] = Hidden, ["tips"] = Tips, ["tipAmounts"] = TipAmounts, ["countOwn"] = CountOwn, ["countBots"] = CountBots,
        };
    }

    /// <summary>Una fila: puesto, nombre, plataforma y cantidad. Nunca el rol ni el id. Amount solo si el streamer muestra los montos.</summary>
    public sealed record RankingEntry(int Position, string Name, string? Platform, int Count, decimal? Amount);

    /// <summary>Una lista. Platform null = Twitch y Kick juntos.</summary>
    public sealed record RankingList(string? Platform, List<RankingEntry> Rows);

    /// <summary>Un ranking completo. Live = false en «directo» sin directo en curso. Tips null = lista apagada.</summary>
    public sealed record SoundRankingResult(string Period, bool Live, DateTime? From, List<RankingList> Lists, List<RankingEntry>? Tips, string? Currency)
    {
        /// <summary>Sonidos del período que quedaron fuera por ser del propio canal o de un bot. Solo para el panel del streamer: no se publica.</summary>
        [System.Text.Json.Serialization.JsonIgnore] public int SkippedOwn { get; init; }
        [System.Text.Json.Serialization.JsonIgnore] public int SkippedBots { get; init; }
    }

    /// <summary>F6.2 — Reglas puras del ranking.</summary>
    public static class SoundRankingRules
    {
        /// <summary>Formas de pedir que cuentan: las de una persona identificada. Fuera: propinas (nombre libre), pruebas, API y Rueda.</summary>
        public static readonly string[] CountedVias = { "reward", "command", "bits", "extension", "page" };

        private static readonly HashSet<string> Anonymous = new() { "", "anonymous", "anónimo", "anonimo" };
        public static bool IsAnonymous(string? name) => Anonymous.Contains(BoardRankingSettings.Name(name));

        /// <summary>Desde cuándo cuenta, en UTC: semana desde el lunes, mes desde el día 1; null en «siempre».</summary>
        public static DateTime? From(string period, DateTime nowUtc) => period switch
        {
            "week" => nowUtc.Date.AddDays(-(((int)nowUtc.DayOfWeek + 6) % 7)),
            "month" => new DateTime(nowUtc.Year, nowUtc.Month, 1),
            _ => null,
        };

        /// <summary>Ordena de más a menos, con el mismo puesto en los empates, y corta en size.</summary>
        public static List<RankingEntry> Rank(IEnumerable<(string Name, string? Platform, int Count, decimal? Amount)> people, bool byAmount, bool showAmount, int size)
        {
            decimal Score((string Name, string? Platform, int Count, decimal? Amount) p) => byAmount ? p.Amount ?? 0 : p.Count;
            var sorted = people.OrderByDescending(Score).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Take(size).ToList();
            var rows = new List<RankingEntry>();
            for (var i = 0; i < sorted.Count; i++)
            {
                var position = i > 0 && Score(sorted[i]) == Score(sorted[i - 1]) ? rows[i - 1].Position : i + 1;
                rows.Add(new(position, sorted[i].Name, sorted[i].Platform, sorted[i].Count, showAmount ? sorted[i].Amount : null));
            }
            return rows;
        }
    }

    /// <summary>F6.2 — Calcula el ranking de una cuenta. Lo usa la página pública (y después el overlay de OBS).</summary>
    public class SoundRankingService
    {
        // Se leen más de las que se muestran para que sigan quedando suficientes al sacar bots y personas ocultas
        private const int ReadTop = 500;
        private readonly DecatronDbContext _db;
        private readonly IBotListService? _bots;
        private readonly TwitchApiService? _twitch;
        private readonly Decatron.Services.Platforms.Kick.KickLiveStatus? _kick;
        private readonly ILogger<SoundRankingService> _logger;

        public SoundRankingService(DecatronDbContext db, ILogger<SoundRankingService> logger, IBotListService? bots = null, TwitchApiService? twitch = null,
            Decatron.Services.Platforms.Kick.KickLiveStatus? kick = null)
        {
            _db = db; _logger = logger; _bots = bots; _twitch = twitch; _kick = kick;
        }

        /// <summary>Desde cuándo está en directo en esa plataforma (UTC), o null.</summary>
        public async Task<DateTime?> LiveSinceAsync(AccountChannels account, string platform)
        {
            try
            {
                if (platform == "kick")
                {
                    if (_kick == null || account.KickId == null) return null;
                    return await _kick.GetAsync(account.KickId) is { Live: true } info ? info.StartedAtUtc : null;
                }
                if (_twitch == null || account.TwitchId == null) return null;
                var stream = await _twitch.GetStreamAsync(account.TwitchId);
                return stream != null && DateTimeOffset.TryParse(stream.started_at, out var start) ? start.UtcDateTime : null;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[SoundBoard] No se pudo saber si el canal está en vivo para el ranking ({Platform})", platform);
                return null;
            }
        }

        public async Task<SoundRankingResult> GetAsync(AccountChannels account, BoardRankingSettings s, string period, string? tipCurrency, DateTime nowUtc, string? onlyPlatform = null, DateTime? fromUtc = null)
        {
            var ownerId = account.Principal.UserId;
            var platforms = new List<string>();
            if (account.HasTwitch && onlyPlatform != "kick") platforms.Add("twitch");
            if (account.HasKick && onlyPlatform != "twitch") platforms.Add("kick");

            // created_at es "timestamp without time zone" en UTC: se compara sin zona
            var since = new Dictionary<string, DateTime?>();
            foreach (var p in platforms) since[p] = period == "stream" ? await LiveSinceAsync(account, p) : fromUtc ?? SoundRankingRules.From(period, nowUtc);
            var active = period == "stream" ? platforms.Where(p => since[p] != null).ToList() : platforms;
            DateTime? from = period == "stream" ? active.Select(p => since[p]).Min() : fromUtc ?? SoundRankingRules.From(period, nowUtc);
            var live = period != "stream" || active.Count > 0;

            var out_ = new HashSet<string>(s.Hidden);
            // CountOwn: el streamer eligió salir en su propio ranking (si se ocultó a mano, sigue oculto)
            foreach (var m in account.Members.Where(_ => !s.CountOwn))
            {
                out_.Add(BoardRankingSettings.Name(m.Login));
                if (m.KickUsername != null) out_.Add(BoardRankingSettings.Name(m.KickUsername));
            }
            var ownIds = account.Members.SelectMany(m => new[] { m.TwitchId, m.KickId }).Where(id => !string.IsNullOrEmpty(id)).ToHashSet();
            var bots = new HashSet<string>();
            if (_bots != null)
                foreach (var m in account.Members)
                    foreach (var kv in await _bots.GetChannelBotsAsync(m.UserId))
                        if (kv.Value.SkipCounting) bots.Add(kv.Key.ToLowerInvariant());

            int skippedOwn = 0, skippedBots = 0;
            var people = new List<(string Name, string? Platform, int Count, decimal? Amount)>();
            foreach (var p in active)
            {
                var q = _db.SoundBoardPlays.AsNoTracking().Where(x => x.ChannelOwnerId == ownerId && x.Platform == p && x.Status == "played"
                    && SoundRankingRules.CountedVias.Contains(x.Via) && x.ViewerId != null && x.ViewerId != "" && x.ViewerLogin != null);
                if (since[p] is DateTime start) { var t = DateTime.SpecifyKind(start, DateTimeKind.Unspecified); q = q.Where(x => x.CreatedAt >= t); }
                // Por id: quien cambia de nombre sigue siendo una sola persona, con su nombre más nuevo
                var top = await q.GroupBy(x => x.ViewerId!).Select(g => new { g.Key, N = g.Count(), Last = g.Max(x => x.Id) })
                    .OrderByDescending(g => g.N).ThenBy(g => g.Last).Take(ReadTop).ToListAsync();
                var lastIds = top.Select(x => x.Last).ToList();
                var names = await _db.SoundBoardPlays.AsNoTracking().Where(x => lastIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.ViewerLogin!);
                foreach (var x in top)
                {
                    var name = names[x.Last];
                    var key = BoardRankingSettings.Name(name);
                    if (!s.CountOwn && ownIds.Contains(x.Key)) { skippedOwn += x.N; continue; }
                    if (out_.Contains(key)) continue;
                    // CountBots: el streamer eligió que sus bots también salgan (los que ocultó a mano siguen ocultos)
                    if (!s.CountBots && bots.Contains($"{p}:{key}")) { skippedBots += x.N; continue; }
                    people.Add((name, p, x.N, null));
                }
            }
            var lists = s.Split
                ? platforms.Select(p => new RankingList(p, SoundRankingRules.Rank(people.Where(x => x.Platform == p), false, false, s.Size))).ToList()
                : new List<RankingList> { new(null, SoundRankingRules.Rank(people, false, false, s.Size)) };

            List<RankingEntry>? tips = null;
            if (s.Tips && tipCurrency != null)
            {
                tips = new();
                if (live)
                {
                    // Solo la moneda actual del Tips: montos de monedas distintas no se pueden sumar
                    var q = _db.SoundBoardPlays.AsNoTracking().Where(x => x.ChannelOwnerId == ownerId && x.Via == "tip" && x.Status == "played" && (x.Provider == null || x.Provider != "test")
                        && x.Amount != null && x.Currency == tipCurrency && x.ViewerLogin != null);
                    if (from is DateTime start) { var t = DateTime.SpecifyKind(start, DateTimeKind.Unspecified); q = q.Where(x => x.CreatedAt >= t); }
                    var rows = await q.GroupBy(x => x.ViewerLogin!.Trim().ToLower()).Select(g => new { g.Key, N = g.Count(), Sum = g.Sum(x => x.Amount!.Value), Name = g.Max(x => x.ViewerLogin!) })
                        .OrderByDescending(g => g.Sum).Take(ReadTop).ToListAsync();
                    tips = SoundRankingRules.Rank(rows.Where(r => !SoundRankingRules.IsAnonymous(r.Key) && !out_.Contains(BoardRankingSettings.Name(r.Key)))
                        .Select(r => (r.Name.Trim(), (string?)null, r.N, (decimal?)r.Sum)), true, s.TipAmounts, s.Size);
                }
            }
            return new SoundRankingResult(period, live, from is DateTime f ? DateTime.SpecifyKind(f, DateTimeKind.Utc) : null, lists, tips, tips != null && s.TipAmounts ? tipCurrency : null) { SkippedOwn = skippedOwn, SkippedBots = skippedBots };
        }
    }
}
