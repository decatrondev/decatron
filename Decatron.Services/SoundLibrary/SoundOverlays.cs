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
    /// <summary>
    /// F8.1 — Ajustes del overlay de OBS «Ranking» (sound_board_channels.settings → "overlays" → "rank"). Son propios del overlay:
    /// no dependen de la página pública. Base: directo actual, 5 personas, Twitch y Kick juntos. La apariencia (Design) se guarda tal
    /// cual y sus valores por defecto viven en el front (components/sound-overlays/model.ts). Las personas ocultas son las del ranking.
    /// </summary>
    public sealed record RankOverlaySettings(string Period, int Size, bool Split, JsonElement? Design)
    {
        public const int SizeMin = 1, SizeMax = 25, DesignMaxChars = 8000;
        public static readonly RankOverlaySettings Default = new("stream", 5, false, null);

        public static RankOverlaySettings Parse(string? settingsJson)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(settingsJson)) return Default;
                using var doc = JsonDocument.Parse(settingsJson);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("overlays", out var all) || all.ValueKind != JsonValueKind.Object
                    || !all.TryGetProperty("rank", out var r) || r.ValueKind != JsonValueKind.Object) return Default;
                var period = r.TryGetProperty("period", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString()! : Default.Period;
                var size = r.TryGetProperty("size", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out var n) ? n : Default.Size;
                return new(BoardRankingSettings.AllPeriods.Contains(period) ? period : Default.Period, Math.Clamp(size, SizeMin, SizeMax),
                    r.TryGetProperty("split", out var x) && x.ValueKind == JsonValueKind.True,
                    r.TryGetProperty("design", out var d) && d.ValueKind == JsonValueKind.Object ? d.Clone() : null);
            }
            catch (JsonException) { return Default; }
        }

        /// <summary>Código de error o null.</summary>
        public static string? Validate(string? period, int size, JsonElement? design)
        {
            if (period == null || !BoardRankingSettings.AllPeriods.Contains(period)) return "bad_period";
            if (size is < SizeMin or > SizeMax) return "bad_size";
            if (design is JsonElement d && d.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)
                && (d.ValueKind != JsonValueKind.Object || d.GetRawText().Length > DesignMaxChars)) return "bad_design";
            return null;
        }

        public Dictionary<string, object?> ToJson() => new() { ["period"] = Period, ["size"] = Size, ["split"] = Split, ["design"] = Design };

        /// <summary>Escribe estos ajustes en el JSON del canal sin tocar las demás claves ni los otros overlays.</summary>
        public string SaveInto(string? settingsJson)
        {
            static Dictionary<string, JsonElement> Read(string? raw) =>
                JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(string.IsNullOrWhiteSpace(raw) ? "{}" : raw) ?? new();
            var root = Read(settingsJson);
            var overlays = root.TryGetValue("overlays", out var o) && o.ValueKind == JsonValueKind.Object ? Read(o.GetRawText()) : new();
            overlays["rank"] = JsonSerializer.SerializeToElement(ToJson());
            root["overlays"] = JsonSerializer.SerializeToElement(overlays);
            return JsonSerializer.Serialize(root);
        }
    }

    /// <summary>Lo que recibe OBS. Ranking.Live = false: período «directo actual» sin directo en curso (el overlay se oculta).</summary>
    public sealed record RankOverlayState(string Lang, RankOverlaySettings Settings, SoundRankingResult Ranking);

    public class SoundOverlayService
    {
        /// <summary>Tipo con el que se registra en OverlayHub.</summary>
        public const string RankType = "sounds_rank";
        /// <summary>Aviso sin datos al grupo overlay_{clave}: los overlays de la biblioteca vuelven a pedir su estado.</summary>
        public const string ChangedEvent = "SoundOverlaysChanged";

        private readonly DecatronDbContext _db;
        private readonly SoundRankingService _ranking;
        public SoundOverlayService(DecatronDbContext db, SoundRankingService ranking) { _db = db; _ranking = ranking; }

        /// <summary>Null = el canal no tiene la biblioteca prendida. source = twitch | kick muestra solo esa plataforma.</summary>
        public async Task<RankOverlayState?> RankAsync(AccountChannels account, string? source, DateTime nowUtc)
        {
            var ownerId = account.Principal.UserId;
            var raw = await _db.SoundBoardChannels.AsNoTracking().Where(c => c.ChannelOwnerId == ownerId && c.Enabled && c.MigratedAt != null)
                .Select(c => c.Settings).FirstOrDefaultAsync();
            if (raw == null) return null;
            var s = RankOverlaySettings.Parse(raw);
            var rules = BoardRankingSettings.Parse(raw) with { Split = s.Split && source == null, Size = s.Size, Tips = false, TipAmounts = false };
            var ranking = await _ranking.GetAsync(account, rules, s.Period, null, nowUtc, source);
            var lang = await _db.Users.AsNoTracking().Where(u => u.Id == ownerId).Select(u => u.PreferredLanguage).FirstOrDefaultAsync();
            return new(SoundPublicPageRules.IsEnglish(lang) ? "en" : "es", s, ranking);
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
