using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Decatron.Data;
using Decatron.Services.Accounts;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.SoundLibrary
{
    /// <summary>F8 — Dónde se guardan los overlays de OBS de la biblioteca: sound_board_channels.settings → "overlays" → clave.</summary>
    public static class SoundOverlayJson
    {
        public const int DesignMaxChars = 8000;

        /// <summary>El objeto guardado de ese overlay, o null.</summary>
        public static JsonElement? Read(string? settingsJson, string key)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(settingsJson)) return null;
                using var doc = JsonDocument.Parse(settingsJson);
                return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("overlays", out var all) && all.ValueKind == JsonValueKind.Object
                    && all.TryGetProperty(key, out var o) && o.ValueKind == JsonValueKind.Object ? o.Clone() : null;
            }
            catch (JsonException) { return null; }
        }

        /// <summary>Escribe un overlay en el JSON del canal sin tocar las demás claves ni los otros overlays.</summary>
        public static string Save(string? settingsJson, string key, object value)
        {
            static Dictionary<string, JsonElement> Dict(string? raw) =>
                JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(string.IsNullOrWhiteSpace(raw) ? "{}" : raw) ?? new();
            var root = Dict(settingsJson);
            var overlays = root.TryGetValue("overlays", out var o) && o.ValueKind == JsonValueKind.Object ? Dict(o.GetRawText()) : new();
            overlays[key] = JsonSerializer.SerializeToElement(value);
            root["overlays"] = JsonSerializer.SerializeToElement(overlays);
            return JsonSerializer.Serialize(root);
        }

        public static bool BadDesign(JsonElement? design) => design is JsonElement d && d.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)
            && (d.ValueKind != JsonValueKind.Object || d.GetRawText().Length > DesignMaxChars);

        public static JsonElement? Design(JsonElement? o) => o is JsonElement e && e.ValueKind == JsonValueKind.Object ? e : null;
        public static JsonElement? DesignOf(JsonElement o) => o.TryGetProperty("design", out var d) ? Design(d) : null;
        public static int Int(JsonElement o, string key, int fallback) =>
            o.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : fallback;
        public static bool Bool(JsonElement o, string key) => o.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;
    }

    /// <summary>
    /// F8.1 — Overlay «Ranking». Sus ajustes no dependen de la página pública. Base: directo actual, 5 personas, Twitch y Kick juntos, sin
    /// el propio canal (CountOwn) ni los bots (CountBots). La apariencia (Design) se guarda tal cual: sus valores por defecto viven en
    /// components/sound-overlays/model.ts. Las personas ocultas son las del ranking.
    /// </summary>
    public sealed record RankOverlaySettings(string Period, int Size, bool Split, JsonElement? Design, bool CountOwn = false, bool CountBots = false)
    {
        public const string Key = "rank";
        public const int SizeMin = 1, SizeMax = 25;
        public static readonly RankOverlaySettings Default = new("stream", 5, false, null);

        public static RankOverlaySettings Parse(string? settingsJson)
        {
            if (SoundOverlayJson.Read(settingsJson, Key) is not JsonElement r) return Default;
            var period = r.TryGetProperty("period", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString()! : Default.Period;
            return new(BoardRankingSettings.AllPeriods.Contains(period) ? period : Default.Period,
                Math.Clamp(SoundOverlayJson.Int(r, "size", Default.Size), SizeMin, SizeMax), SoundOverlayJson.Bool(r, "split"),
                SoundOverlayJson.DesignOf(r), SoundOverlayJson.Bool(r, "countOwn"), SoundOverlayJson.Bool(r, "countBots"));
        }

        /// <summary>Código de error o null.</summary>
        public static string? Validate(string? period, int size, JsonElement? design) =>
            period == null || !BoardRankingSettings.AllPeriods.Contains(period) ? "bad_period"
            : size is < SizeMin or > SizeMax ? "bad_size" : SoundOverlayJson.BadDesign(design) ? "bad_design" : null;

        public Dictionary<string, object?> ToJson() => new() { ["period"] = Period, ["size"] = Size, ["split"] = Split, ["countOwn"] = CountOwn, ["countBots"] = CountBots, ["design"] = Design };
        public string SaveInto(string? settingsJson) => SoundOverlayJson.Save(settingsJson, Key, ToJson());
    }

    /// <summary>F8.2 — Overlay «Último sonido». HideAfterS = 0: queda fijo hasta el siguiente (base).</summary>
    public sealed record LastOverlaySettings(int HideAfterS, JsonElement? Design)
    {
        public const string Key = "last";
        public const int HideAfterMaxS = 3600;
        public static readonly LastOverlaySettings Default = new(0, null);

        public static LastOverlaySettings Parse(string? settingsJson) => SoundOverlayJson.Read(settingsJson, Key) is not JsonElement r ? Default
            : new(Math.Clamp(SoundOverlayJson.Int(r, "hideAfterS", 0), 0, HideAfterMaxS), SoundOverlayJson.DesignOf(r));

        public static string? Validate(int hideAfterS, JsonElement? design) =>
            hideAfterS is < 0 or > HideAfterMaxS ? "bad_seconds" : SoundOverlayJson.BadDesign(design) ? "bad_design" : null;

        public Dictionary<string, object?> ToJson() => new() { ["hideAfterS"] = HideAfterS, ["design"] = Design };
        public string SaveInto(string? settingsJson) => SoundOverlayJson.Save(settingsJson, Key, ToJson());
    }

    /// <summary>F8.3 — Overlay «Tablero en pantalla»: de a cuántos botones, cada cuántos segundos cambia y si salen los +18 (de base no).</summary>
    public sealed record BoardOverlaySettings(int PerPage, int RotateS, bool ShowAdult, JsonElement? Design)
    {
        public const string Key = "board";
        public const int PerPageMin = 1, PerPageMax = 24, RotateMinS = 3, RotateMaxS = 300;
        public static readonly BoardOverlaySettings Default = new(6, 10, false, null);

        public static BoardOverlaySettings Parse(string? settingsJson) => SoundOverlayJson.Read(settingsJson, Key) is not JsonElement r ? Default
            : new(Math.Clamp(SoundOverlayJson.Int(r, "perPage", Default.PerPage), PerPageMin, PerPageMax), Math.Clamp(SoundOverlayJson.Int(r, "rotateS", Default.RotateS), RotateMinS, RotateMaxS),
                SoundOverlayJson.Bool(r, "showAdult"), SoundOverlayJson.DesignOf(r));

        public static string? Validate(int perPage, int rotateS, JsonElement? design) =>
            perPage is < PerPageMin or > PerPageMax ? "bad_size" : rotateS is < RotateMinS or > RotateMaxS ? "bad_seconds" : SoundOverlayJson.BadDesign(design) ? "bad_design" : null;

        public Dictionary<string, object?> ToJson() => new() { ["perPage"] = PerPage, ["rotateS"] = RotateS, ["showAdult"] = ShowAdult, ["design"] = Design };
        public string SaveInto(string? settingsJson) => SoundOverlayJson.Save(settingsJson, Key, ToJson());
    }

    /// <summary>Lo que recibe OBS. Ranking.Live = false: período «directo actual» sin directo en curso (el overlay se oculta).</summary>
    public sealed record RankOverlayState(string Lang, RankOverlaySettings Settings, SoundRankingResult Ranking);

    /// <summary>Viewer null = persona oculta o anónima: se muestra el sonido sin nombre. AgeMs = hace cuánto empezó.</summary>
    public sealed record LastSound(string Name, string? Viewer, string? Platform, long StartedAt, long AgeMs);
    public sealed record LastOverlayState(string Lang, LastOverlaySettings Settings, LastSound? Sound);

    public class SoundOverlayService
    {
        /// <summary>Tipo con el que se registra en OverlayHub.</summary>
        public const string RankType = "sounds_rank", LastType = "sounds_last", BoardType = "sounds_board";
        /// <summary>Aviso sin datos al grupo overlay_{clave}: los overlays de la biblioteca vuelven a pedir su estado.</summary>
        public const string ChangedEvent = "SoundOverlaysChanged";

        /// <summary>Pedidos del panel que cambian lo que muestra el tablero en pantalla (no probar un botón, subir una imagen ni mover la cola).</summary>
        public static bool ChangesBoard(string method, string? path)
        {
            const string root = "/api/sound-library/board/";
            if (method == "GET" || path == null || !path.StartsWith(root, StringComparison.OrdinalIgnoreCase) || path.EndsWith("/test", StringComparison.OrdinalIgnoreCase)) return false;
            return path[root.Length..].Split('/')[0].ToLowerInvariant() is "settings" or "profiles" or "buttons" or "add-sound" or "rewards";
        }

        private readonly DecatronDbContext _db;
        private readonly SoundRankingService _ranking;
        public SoundOverlayService(DecatronDbContext db, SoundRankingService ranking) { _db = db; _ranking = ranking; }

        /// <summary>Null = el canal no tiene la biblioteca prendida. source = twitch | kick muestra solo esa plataforma.</summary>
        public async Task<RankOverlayState?> RankAsync(AccountChannels account, string? source, DateTime nowUtc)
        {
            var ownerId = account.Principal.UserId;
            var raw = await SettingsAsync(ownerId);
            if (raw == null) return null;
            var s = RankOverlaySettings.Parse(raw);
            var rules = BoardRankingSettings.Parse(raw) with { Split = s.Split && source == null, Size = s.Size, Tips = false, TipAmounts = false, CountOwn = s.CountOwn, CountBots = s.CountBots };
            var ranking = await _ranking.GetAsync(account, rules, s.Period, null, nowUtc, source);
            return new(await LangAsync(ownerId), s, ranking);
        }

        /// <summary>F8.3 — Ajustes del tablero en pantalla; los botones los da SoundPublicPageService.GetForOverlayAsync.</summary>
        public async Task<(string Lang, BoardOverlaySettings Settings)?> BoardAsync(AccountChannels account) =>
            await SettingsAsync(account.Principal.UserId) is string raw ? (await LangAsync(account.Principal.UserId), BoardOverlaySettings.Parse(raw)) : null;

        private Task<string?> SettingsAsync(long ownerId) => _db.SoundBoardChannels.AsNoTracking()
            .Where(c => c.ChannelOwnerId == ownerId && c.Enabled && c.MigratedAt != null).Select(c => (string?)c.Settings).FirstOrDefaultAsync();

        private async Task<string> LangAsync(long ownerId) => SoundPublicPageRules.IsEnglish(
            await _db.Users.AsNoTracking().Where(u => u.Id == ownerId).Select(u => u.PreferredLanguage).FirstOrDefaultAsync()) ? "en" : "es";

        /// <summary>
        /// F8.2 — El último sonido que empezó a sonar (lo avisa el overlay de Sound Alerts). Si el servidor se reinició, el último registrado.
        /// Incluye propinas y Bits; las pruebas, la Rueda y la API pública no pasan por el tablero. Null = biblioteca apagada.
        /// </summary>
        public async Task<LastOverlayState?> LastAsync(AccountChannels account, string? source, DateTime nowUtc)
        {
            var ownerId = account.Principal.UserId;
            var raw = await SettingsAsync(ownerId);
            if (raw == null) return null;
            string? name = null, viewer = null, platform = null;
            DateTime at = default;
            if (Decatron.Hubs.SoundStarts.Last(account.OverlayKey, source) is { } hit)
                (name, viewer, platform, at) = (hit.Sound.ButtonName, hit.Sound.Viewer, hit.Sound.Platform, hit.At);
            else if (await _db.SoundBoardPlays.AsNoTracking().Where(p => p.ChannelOwnerId == ownerId && p.Status == "played" && p.Via != "test"
                         && (source == null || p.Platform == source)).OrderByDescending(p => p.Id)
                         .Select(p => new { p.ButtonName, p.ViewerLogin, p.Platform, p.CreatedAt }).FirstOrDefaultAsync() is { } row)
                (name, viewer, platform, at) = (row.ButtonName, row.ViewerLogin, row.Platform, row.CreatedAt);
            var lang = await LangAsync(ownerId);
            var s = LastOverlaySettings.Parse(raw);
            if (name == null) return new(lang, s, null);
            var hidden = SoundRankingRules.IsAnonymous(viewer) || BoardRankingSettings.Parse(raw).Hidden.Contains(BoardRankingSettings.Name(viewer));
            var utc = DateTime.SpecifyKind(at, DateTimeKind.Utc);
            return new(lang, s, new(name, hidden ? null : viewer!.Trim(), platform is "twitch" or "kick" ? platform : null,
                new DateTimeOffset(utc).ToUnixTimeMilliseconds(), Math.Max(0, (long)(nowUtc - utc).TotalMilliseconds)));
        }
    }

    /// <summary>
    /// Avisa a los overlays de la biblioteca que empezó o terminó el directo, para que nadie tenga que refrescar la fuente en OBS.
    /// Repite el aviso porque la API de Twitch puede tardar en reflejar el cambio después de mandar el evento.
    /// </summary>
    public sealed class SoundOverlayNotifier
    {
        private static readonly int[] DelaysS = { 1, 14, 30 };
        private readonly AccountChannelResolver _accounts;
        private readonly IHubContext<Decatron.Hubs.OverlayHub> _hub;
        private readonly ILogger<SoundOverlayNotifier> _logger;

        public SoundOverlayNotifier(AccountChannelResolver accounts, IHubContext<Decatron.Hubs.OverlayHub> hub,
            ILogger<SoundOverlayNotifier> logger)
        {
            _accounts = accounts; _hub = hub; _logger = logger;
        }

        /// <summary>channel = login de Twitch o id de Kick. No espera ni lanza.</summary>
        public void StreamChanged(string platform, string channel) => _ = Task.Run(async () =>
        {
            try
            {
                var resolved = platform == "kick" ? await _accounts.ResolveKickIdAsync(channel) : await _accounts.ResolveLoginAsync(channel);
                if (resolved == null) return;
                foreach (var s in DelaysS)
                {
                    await Task.Delay(TimeSpan.FromSeconds(s));
                    await _hub.Clients.Group($"overlay_{resolved.Account.OverlayKey}").SendCoreAsync(SoundOverlayService.ChangedEvent, Array.Empty<object>());
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[SoundBoard] No se pudo avisar a los overlays del cambio de directo en {Channel}", channel);
            }
        });
    }
}
