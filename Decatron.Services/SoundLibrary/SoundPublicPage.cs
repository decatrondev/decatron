using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Core.Helpers;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.Accounts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.SoundLibrary
{
    /// <summary>
    /// Ajustes de la página pública /sonidos/{canal} (sound_board_channels.settings → "page"). Base decidida 2026-12-21:
    /// encendida y con los +18 del tablero a la vista (con etiqueta y confirmación para escucharlos).
    /// </summary>
    public record BoardPageSettings(bool Enabled, bool ShowAdult)
    {
        public static readonly BoardPageSettings Default = new(true, true);

        public static BoardPageSettings Parse(string? settingsJson)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(settingsJson)) return Default;
                using var doc = JsonDocument.Parse(settingsJson);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("page", out var p) || p.ValueKind != JsonValueKind.Object) return Default;
                bool Flag(string key, bool fallback) => p.TryGetProperty(key, out var v)
                    ? v.ValueKind == JsonValueKind.True || (v.ValueKind != JsonValueKind.False && fallback) : fallback;
                return new(Flag("enabled", Default.Enabled), Flag("showAdult", Default.ShowAdult));
            }
            catch (JsonException) { return Default; }
        }

        public Dictionary<string, object> ToJson() => new() { ["enabled"] = Enabled, ["showAdult"] = ShowAdult };
    }

    /// <summary>Una recompensa tal como está hoy en Twitch o Kick. Available = false: apagada, en pausa o sin existencias.</summary>
    public sealed record LiveReward(string Id, string Title, int Cost, bool Available);

    /// <summary>
    /// Una forma de pedir un sonido. Kind: reward | command | tip | free (al tocarlo en la extensión de Twitch). Limited = respeta las esperas y el límite del botón (lo pagado,
    /// de base, no). Cost null = no se pudo leer el costo.
    /// </summary>
    public sealed record SoundWay(string Kind, string? Platform, string? Title, int? Cost, string? Command, string? Role, decimal? TipMin, bool Limited);

    public sealed record PublicSoundMedia(string Url, string Type);

    public sealed record PublicSound(long Id, string Name, bool Adult, string? Author, string? ImageUrl, List<PublicSoundMedia> Media, List<SoundWay> Ways,
        int CooldownS, int UserCooldownS, int? PerStreamLimit);

    public sealed record PublicSoundChannel(string Login, string DisplayName, string? AvatarUrl);

    /// <summary>Lo que ve el visitante. Enabled = false: sin biblioteca, sin armar o página apagada (no se distingue).</summary>
    public sealed record PublicSoundPage(bool Enabled, PublicSoundChannel Channel, bool SoundsOff, bool Paused, string? TipUrl, string? TipCurrency, List<PublicSound> Sounds, bool English, BoardRankingSettings? Ranking = null);

    /// <summary>F6.1 — Reglas puras de la página pública.</summary>
    public static class SoundPublicPageRules
    {
        /// <summary>El botón solo se pide con puntos de canal: en la extensión no se muestra, porque ahí no se puede canjear.</summary>
        public static bool OnlyRewards(IReadOnlyCollection<SoundWay> ways) => ways.Count > 0 && ways.All(w => w.Kind == "reward");

        /// <summary>
        /// Cómo se escribe en el chat para que suene ESTE botón, probado con las mismas reglas que lee el chat: su comando propio si
        /// no choca con uno existente (gana el existente), si no «!sonido …». Null = el chat no lo puede pedir.
        /// </summary>
        public static string? ChatCommand(IReadOnlyList<SoundBoardButton> boardButtons, SoundBoardButton b, BoardCommandSettings s, Func<string, bool> isTaken)
        {
            if (!s.Enabled || !b.Enabled || !b.CommandEnabled) return null;
            bool Works(string text)
            {
                if (isTaken(text.Split(' ')[0][1..].ToLowerInvariant())) return false;
                var intent = SoundBoardChat.Parse(text, s);
                if (intent.Kind != BoardChatKind.Play) return false;
                if (intent.ByName && SoundBoardQueueRules.ParseAction(intent.Word) != null) return false; // palabra reservada de la cola
                return SoundBoardChat.Find(boardButtons, intent)?.Id == b.Id;
            }
            var options = new List<string>();
            if (b.Command != null) options.Add("!" + b.Command);
            foreach (var name in s.Aliases.Prepend(s.Name))
            {
                if (b.Command != null) options.Add($"!{name} {b.Command}");
                options.Add($"!{name} {b.Name}");
            }
            return options.FirstOrDefault(Works);
        }

        /// <summary>
        /// Formas de pedir un botón, en el orden en que se muestran. liveRewards: por plataforma, null = no se pudo preguntar (se
        /// muestra con el título guardado y sin costo). Una recompensa que ya no existe o está apagada no cuenta como forma de pedir.
        /// </summary>
        public static List<SoundWay> Ways(SoundBoardButton b, IEnumerable<SoundBoardButtonReward> rewards, Func<string, IReadOnlyDictionary<string, LiveReward>?> liveRewards,
            Func<string, bool> platformOn, string? chatCommand, bool tipsAvailable, BoardTriggerSettings trigger)
        {
            var ways = new List<SoundWay>();
            foreach (var r in rewards.OrderBy(r => r.Platform == "twitch" ? 0 : 1).ThenBy(r => r.Id))
            {
                if (!platformOn(r.Platform)) continue;
                var live = liveRewards(r.Platform);
                if (live == null) { ways.Add(new("reward", r.Platform, r.RewardTitle, null, null, null, null, trigger.RewardsUseLimits)); continue; }
                if (!live.TryGetValue(r.RewardId, out var now) || !now.Available) continue;
                ways.Add(new("reward", r.Platform, now.Title, now.Cost, null, null, null, trigger.RewardsUseLimits));
            }
            if (chatCommand != null) ways.Add(new("command", null, null, null, chatCommand, b.AllowedRole, null, true));
            if (tipsAvailable && b.TipMin is decimal min && min > 0) ways.Add(new("tip", null, null, null, null, null, min, trigger.TipsUseLimits));
            return ways;
        }

        /// <summary>El enlace de la página en el idioma del canal (es: /sonidos, en: /sounds; es la misma página).</summary>
        public static string Url(string baseUrl, string channel, bool english) =>
            $"{baseUrl.TrimEnd('/')}/{(english ? "sounds" : "sonidos")}/{Uri.EscapeDataString(channel.ToLowerInvariant())}";

        public static string ChatLink(string url, bool english) => english
            ? $"🔊 Listen to the sounds and see how to request each one: {url}"
            : $"🔊 Escucha los sonidos y mira cómo pedir cada uno: {url}";

        public static bool IsEnglish(string? language) => language != null && language.StartsWith("en", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Costo y estado de las recompensas de un canal, leídos de Twitch o Kick con el token del streamer y guardados 5 min. Si la
    /// plataforma tarda o falla devuelve null: la página sale igual, sin costos.
    /// </summary>
    public sealed class SoundRewardCosts
    {
        private static readonly TimeSpan OkFor = TimeSpan.FromMinutes(5), FailFor = TimeSpan.FromMinutes(1), MaxWait = TimeSpan.FromSeconds(3);
        private readonly IServiceScopeFactory _scopes;
        private readonly IMemoryCache _cache;
        private readonly ILogger<SoundRewardCosts> _logger;

        public SoundRewardCosts(IServiceScopeFactory scopes, IMemoryCache cache, ILogger<SoundRewardCosts> logger)
        {
            _scopes = scopes; _cache = cache; _logger = logger;
        }

        public async Task<IReadOnlyDictionary<string, LiveReward>?> GetAsync(string platform, long channelUserId)
        {
            var key = $"sound-reward-costs|{TenantAmbient.Current ?? 1}|{platform}|{channelUserId}";
            if (_cache.TryGetValue(key, out IReadOnlyDictionary<string, LiveReward>? hit)) return hit;
            // En un scope propio: si se deja de esperar, la consulta termina sola sin compartir el DbContext del pedido.
            var load = Task.Run(async () =>
            {
                IReadOnlyDictionary<string, LiveReward>? value = null;
                try { value = await LoadAsync(platform, channelUserId); }
                catch (Exception ex) { _logger.LogWarning(ex, "[SoundBoard] No se pudieron leer las recompensas de {Platform} del canal {Id}", platform, channelUserId); }
                _cache.Set(key, value, value != null ? OkFor : FailFor);
                return value;
            });
            try { return await load.WaitAsync(MaxWait); }
            catch (TimeoutException) { return null; }
        }

        private async Task<IReadOnlyDictionary<string, LiveReward>?> LoadAsync(string platform, long channelUserId)
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<DecatronDbContext>();
            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == channelUserId && u.IsActive);
            if (user == null) return null;
            if (platform == "kick")
            {
                if (string.IsNullOrEmpty(user.KickAccessToken)) return null;
                var list = await scope.ServiceProvider.GetRequiredService<IKickApiService>().GetChannelRewardsAsync(user.KickAccessToken);
                // Kick devuelve lista vacía también cuando falla: con recompensas vinculadas, vacía = no se sabe.
                return list.Count == 0 ? null : list.DistinctBy(r => r.Id).ToDictionary(r => r.Id, r => new LiveReward(r.Id, r.Title, r.Cost, true));
            }
            if (string.IsNullOrEmpty(user.TwitchId)) return null;
            var rewards = await scope.ServiceProvider.GetRequiredService<TwitchApiService>().GetCustomRewardsAsync(user.TwitchId);
            return rewards?.DistinctBy(r => r.Id).ToDictionary(r => r.Id);
        }
    }

    /// <summary>F6.1 — Arma la página pública de sonidos de un canal. La usan la API pública, el comando !sonidos y la vista previa al compartir.</summary>
    public class SoundPublicPageService
    {
        private readonly DecatronDbContext _db;
        private readonly AccountChannelResolver _accounts;
        private readonly SoundRewardCosts _costs;
        private readonly CommandService? _commands; // null solo en las pruebas
        private readonly ITenantResolver _tenants;
        private readonly IConfiguration _config;

        public SoundPublicPageService(DecatronDbContext db, AccountChannelResolver accounts, SoundRewardCosts costs,
            ITenantResolver tenants, IConfiguration config, CommandService? commands = null)
        {
            _db = db; _accounts = accounts; _costs = costs; _commands = commands; _tenants = tenants; _config = config;
        }

        private string BaseUrl()
        {
            // Un tenant de la plataforma da su enlace con su subdominio; el bot propio (#1) sigue con decatron.net.
            var slug = TenantAmbient.Current is long tid && tid != 1 ? _tenants.SlugOf(tid) : null;
            return slug != null ? $"https://{slug}.{Decatron.Services.Tenancy.TenantResolver.PlatformDomain}"
                : (_config["SoundLibrary:PublicBaseUrl"] ?? "https://decatron.net").TrimEnd('/');
        }

        /// <summary>La cuenta de la URL: login de Twitch, kick_{id} o el nombre de Kick (gana el login si los dos existen).</summary>
        public async Task<AccountChannels?> ResolveAsync(string? channel)
        {
            var key = channel?.Trim().TrimStart('@').ToLowerInvariant();
            if (string.IsNullOrEmpty(key) || key.Length > 60) return null;
            if (await _accounts.ResolveAliasAsync(key) is ResolvedAlias alias) return alias.Account;
            var id = await _db.Users.AsNoTracking().Where(u => u.IsActive && u.KickId != null && u.KickUsername != null && u.KickUsername.ToLower() == key)
                .OrderBy(u => u.Id).Select(u => (long?)u.Id).FirstOrDefaultAsync();
            return id == null ? null : await _accounts.ResolveByUserIdAsync(id.Value);
        }

        /// <summary>El nombre que va en el enlace: el login de Twitch; en un canal solo de Kick, su nombre salvo que choque con un login.</summary>
        public async Task<string> SlugAsync(AccountChannels account)
        {
            var p = account.Principal;
            if (p.Platform != "kick" || string.IsNullOrWhiteSpace(p.KickUsername)) return p.Login;
            var name = p.KickUsername.Trim().ToLowerInvariant();
            return (await ResolveAsync(name))?.Principal.UserId == p.UserId ? name : p.Login;
        }

        public async Task<string> UrlAsync(AccountChannels account, bool english) => SoundPublicPageRules.Url(BaseUrl(), await SlugAsync(account), english);

        /// <summary>Null = el canal no existe.</summary>
        public async Task<PublicSoundPage?> GetAsync(string? channelName)
        {
            var account = await ResolveAsync(channelName);
            return account == null ? null : await BuildAsync(account, false);
        }

        /// <summary>
        /// F8.3 — El mismo tablero para el overlay de OBS: no depende de que la página esté encendida, tiene su propio +18 y con
        /// source = twitch | kick solo muestra lo que se puede pedir en esa plataforma.
        /// </summary>
        public Task<PublicSoundPage> GetForOverlayAsync(AccountChannels account, bool showAdult, string? source) => BuildAsync(account, false, new(true, showAdult), source);

        /// <summary>
        /// F7.1 — El mismo tablero para la extensión de Twitch: su propio interruptor en vez del de la página, sin +18, solo lo de Twitch
        /// (nada de Kick ni de propinas, por las reglas de Twitch) y con los botones gratis desde la extensión.
        /// </summary>
        public Task<PublicSoundPage> GetForExtensionAsync(AccountChannels account) => BuildAsync(account, true);

        private async Task<PublicSoundPage> BuildAsync(AccountChannels account, bool ext, BoardPageSettings? overlay = null, string? source = null)
        {
            var ownerId = account.Principal.UserId;
            var user = await _db.Users.AsNoTracking().Where(u => u.Id == ownerId)
                .Select(u => new { u.Login, u.DisplayName, u.ProfileImageUrl, u.KickId, u.TwitchId, u.KickUsername, u.KickProfilePic, u.PreferredLanguage }).FirstAsync();
            var onlyKick = string.IsNullOrEmpty(user.TwitchId) && user.KickId != null;
            string? First(params string?[] v) => v.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
            var who = new PublicSoundChannel(await SlugAsync(account),
                (onlyKick ? First(user.KickUsername, user.DisplayName, user.Login) : First(user.DisplayName, user.Login))!,
                onlyKick ? First(user.KickProfilePic, user.ProfileImageUrl) : First(user.ProfileImageUrl));
            var english = SoundPublicPageRules.IsEnglish(user.PreferredLanguage);

            var channel = await _db.SoundBoardChannels.AsNoTracking()
                .FirstOrDefaultAsync(c => c.ChannelOwnerId == ownerId && c.Enabled && c.MigratedAt != null && c.ActiveBoardId != null);
            var page = overlay ?? BoardPageSettings.Parse(channel?.Settings);
            if (channel == null || !(ext ? Decatron.Services.TwitchExtension.BoardExtensionSettings.Parse(channel.Settings).Enabled : page.Enabled)) return new PublicSoundPage(false, who, false, false, null, null, new(), english);

            var buttons = await _db.SoundBoardButtons.AsNoTracking().Where(b => b.ChannelOwnerId == ownerId && b.BoardId == channel.ActiveBoardId)
                .OrderBy(b => b.SortOrder).ThenBy(b => b.Id).ToListAsync();
            var on = buttons.Where(b => b.Enabled).ToList();
            var ids = on.Select(b => b.Id).ToList();
            var media = await (from bm in _db.SoundBoardButtonMedia
                               join snd in _db.SoundLibrarySounds.Include(x => x.MediaFile) on bm.SoundId equals snd.Id
                               where ids.Contains(bm.ButtonId) && snd.Status != "removed" // retiro firme: no suena (F5.2)
                               orderby bm.SortOrder, bm.Id
                               select new { bm.ButtonId, Sound = snd }).AsNoTracking().ToListAsync();
            var effects = await SoundButtonEffects.FactsAsync(_db, ids); // F10
            var rewards = await _db.SoundBoardButtonRewards.AsNoTracking().Where(r => ids.Contains(r.ButtonId)).ToListAsync();

            var members = account.Members.Select(m => m.UserId).ToList();
            var offIds = await _db.SoundAlertConfigs.AsNoTracking().Where(c => members.Contains(c.UserId) && !c.GlobalEnabled).Select(c => c.UserId).ToListAsync();
            var platforms = account.Members.Where(m => (m.Platform == "twitch" || (m.Platform == "kick" && !ext)) && (source == null || m.Platform == source)).ToList();
            bool PlatformOn(string p) => platforms.Any(m => m.Platform == p && !offIds.Contains(m.UserId));

            var live = new Dictionary<string, IReadOnlyDictionary<string, LiveReward>?>();
            foreach (var p in rewards.Select(r => r.Platform).Distinct().Where(PlatformOn))
                live[p] = await _costs.GetAsync(p, platforms.First(m => m.Platform == p).UserId);

            var command = BoardCommandSettings.Parse(channel.Settings);
            var trigger = BoardTriggerSettings.Parse(channel.Settings);
            var custom = (await _db.CustomCommands.AsNoTracking().Where(c => members.Contains(c.UserId) && c.IsActive).Select(c => c.CommandName).ToListAsync())
                .Select(c => c.Trim().TrimStart('!').ToLowerInvariant()).ToHashSet();
            bool Taken(string word) => custom.Contains(word) || _commands?.IsReservedCommandName("!" + word) == true;

            var tipsRows = await _db.TipsConfigs.AsNoTracking().Where(c => members.Contains(c.UserId)).ToListAsync();
            var tips = tipsRows.FirstOrDefault(c => c.UserId == ownerId) ?? tipsRows.FirstOrDefault();
            var tipsOn = !ext && tips is { IsEnabled: true };

            var authorIds = media.Where(m => m.Sound.Origin != "decatron" && m.Sound.OwnerUserId != null && m.Sound.OwnerUserId != ownerId)
                .Select(m => m.Sound.OwnerUserId!.Value)
                .Concat(effects.Values.Where(e => e.Origin != "decatron" && e.OwnerUserId != null && e.OwnerUserId != ownerId).Select(e => e.OwnerUserId!.Value)).Distinct().ToList();
            var authors = await _db.Users.AsNoTracking().Where(u => authorIds.Contains(u.Id)).Select(u => new { u.Id, Name = u.DisplayName ?? u.Login })
                .ToDictionaryAsync(u => u.Id, u => u.Name);

            var sounds = new List<PublicSound>();
            foreach (var b in on)
            {
                var files = media.Where(m => m.ButtonId == b.Id).Select(m => m.Sound).Where(s => s.MediaFile != null || !string.IsNullOrEmpty(s.FilePath)).ToList();
                if (files.Count == 0) continue; // sin archivo no suena
                var effect = effects.GetValueOrDefault(b.Id);
                var adult = files.Any(s => s.Adult) || effect?.Adult == true;
                if (adult && (ext || !page.ShowAdult)) continue;
                var ways = SoundPublicPageRules.Ways(b, rewards.Where(r => r.ButtonId == b.Id), p => live.GetValueOrDefault(p), PlatformOn,
                    platforms.Any(m => PlatformOn(m.Platform)) ? SoundPublicPageRules.ChatCommand(buttons, b, command, Taken) : null, tipsOn, trigger);
                if (ext && b.ExtensionFree && PlatformOn("twitch")) ways.Insert(0, new("free", "twitch", null, null, null, b.AllowedRole, null, true));
                // F7.6 — Con Bits: solo en la extensión, y solo si Twitch permite cobrar por ese sonido
                else if (ext && b.BitsAmount is int bits && PlatformOn("twitch") && effect?.Music != true && SoundBitsRules.Block(bits, files.Select(s => s.Category).ToList()) == null)
                    ways.Insert(0, new("bits", "twitch", SoundBitsRules.Sku(bits), bits, null, b.AllowedRole, null, true));
                if (ext && SoundPublicPageRules.OnlyRewards(ways)) continue; // Twitch no deja canjear puntos desde una extensión (decidido 2026-12-22)
                if (ways.Count == 0) continue; // no se puede pedir de ninguna forma (decidido 2026-12-21)
                var list = files.Select(s => new PublicSoundMedia(MediaPathHelpers.ToPublicPath(s.MediaFile?.FilePath ?? s.FilePath!), s.MediaFile?.FileType ?? s.MediaType)).ToList();
                // La miniatura del botón manda; si no hay, su imagen propia o la del archivo
                var image = (string.IsNullOrEmpty(b.ThumbnailPath) ? null : b.ThumbnailPath) ?? SoundBoardTrigger.Visual(b.Settings, "sound").ImageUrl ?? list.FirstOrDefault(m => m.Type is "image" or "gif")?.Url;
                // Crédito al autor (decisión 5): solo cuando el sonido no es del propio canal.
                var credit = files.Select(s => (s.Origin, s.OwnerUserId)).Concat(effect == null ? [] : [(effect.Origin, effect.OwnerUserId)])
                    .Select(s => s.Origin == "decatron" ? "Decatron" : s.OwnerUserId is long a ? authors.GetValueOrDefault(a) : null)
                    .Where(n => n != null).Distinct().ToList();
                sounds.Add(new PublicSound(b.Id, b.Name, adult, credit.Count == 0 ? null : string.Join(", ", credit), image, list, ways,
                    b.CooldownS, b.UserCooldownS, b.PerStreamLimit));
            }
            var soundsOff = platforms.Count > 0 && platforms.All(m => offIds.Contains(m.UserId));
            return new PublicSoundPage(true, who, soundsOff, channel.QueuePaused, tipsOn ? $"/tip/{Uri.EscapeDataString(tips!.ChannelName)}" : null,
                tipsOn ? tips!.Currency : null, sounds, english,
                BoardRankingSettings.Parse(channel.Settings) is { Enabled: true } ranking ? ranking : null);
        }

        /// <summary>F6.2 — El ranking de la página. Null = canal inexistente, página apagada, ranking apagado o período no permitido.</summary>
        public async Task<SoundRankingResult?> RankingAsync(string? channelName, string? period, SoundRankingService service, DateTime nowUtc)
        {
            var account = await ResolveAsync(channelName);
            if (account == null) return null;
            var ownerId = account.Principal.UserId;
            var settings = await _db.SoundBoardChannels.AsNoTracking()
                .Where(c => c.ChannelOwnerId == ownerId && c.Enabled && c.MigratedAt != null && c.ActiveBoardId != null).Select(c => c.Settings).FirstOrDefaultAsync();
            if (settings == null || !BoardPageSettings.Parse(settings).Enabled) return null;
            var ranking = BoardRankingSettings.Parse(settings);
            var wanted = string.IsNullOrEmpty(period) ? ranking.DefaultPeriod : period;
            if (!ranking.Enabled || !ranking.Periods.Contains(wanted)) return null;
            string? currency = null;
            if (ranking.Tips)
            {
                var members = account.Members.Select(m => m.UserId).ToList();
                var rows = await _db.TipsConfigs.AsNoTracking().Where(c => members.Contains(c.UserId)).Select(c => new { c.UserId, c.Currency }).ToListAsync();
                currency = (rows.FirstOrDefault(c => c.UserId == ownerId) ?? rows.FirstOrDefault())?.Currency;
            }
            return await service.GetAsync(account, ranking, wanted, currency, nowUtc);
        }
    }
}
