using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.Watchtime
{
    /// <summary>Cálculo puro del tick (sin base ni red), para poder probarlo.</summary>
    public static class WatchtimeTickMath
    {
        public const int IntervalSeconds = 60;
        public const int MaxTickSeconds = 2 * IntervalSeconds;
        public const int ChattersRefreshSeconds = 120;
        /// <summary>Sin lista de chatters, quien escribe se considera presente este tiempo desde su último mensaje.</summary>
        public const int ChatGraceMinutes = 15;

        /// <summary>
        /// Quién está presente según el chat. <paramref name="seen"/> guarda el último mensaje de cada persona en el directo y se
        /// actualiza aquí. Con lista de chatters solo cuentan los mensajes de este tick (la lista ya dice quién sigue ahí); sin ella,
        /// todos los que escribieron en los últimos <see cref="ChatGraceMinutes"/> minutos.
        /// </summary>
        public static Dictionary<string, string> ChatPresent(Dictionary<string, (string Login, DateTime LastUtc)> seen,
            IReadOnlyDictionary<string, string> fresh, bool hasChatters, DateTime nowUtc)
        {
            foreach (var kv in fresh) seen[kv.Key] = (kv.Value, nowUtc);
            var limit = nowUtc.AddMinutes(-ChatGraceMinutes);
            foreach (var id in seen.Where(kv => kv.Value.LastUtc <= limit).Select(kv => kv.Key).ToList()) seen.Remove(id);
            return hasChatters ? new Dictionary<string, string>(fresh) : seen.ToDictionary(kv => kv.Key, kv => kv.Value.Login);
        }

        /// <summary>
        /// Segundos que suma este tick. Mismo directo: el tiempo real desde el tick anterior, con tope de 2 intervalos
        /// (un reinicio o una pausa no regalan horas). Directo nuevo o primer tick: hasta un intervalo, sin pasar
        /// del tiempo que lleva el directo.
        /// </summary>
        public static int SecondsFor(DateTime? lastTickUtc, string? lastStreamId, string streamId, DateTime streamStartedAtUtc, DateTime nowUtc)
        {
            if (lastTickUtc is DateTime last && lastStreamId == streamId)
                return (int)Math.Clamp(Math.Round((nowUtc - last).TotalSeconds), 0, MaxTickSeconds);
            var sinceStart = (nowUtc - streamStartedAtUtc).TotalSeconds;
            return (int)Math.Clamp(Math.Round(sinceStart), 0, IntervalSeconds);
        }

        /// <summary>
        /// Presentes del tick: quienes escribieron más (si se cuentan lurkers) la lista de chatters, sin el propio canal ni bots.
        /// </summary>
        public static Dictionary<string, string> Present(IReadOnlyDictionary<string, string> chat,
            IEnumerable<(string Id, string Login)>? chatters, string broadcasterId, Func<string, bool> isBot)
        {
            var present = new Dictionary<string, string>();
            if (chatters != null)
                foreach (var (id, login) in chatters)
                    if (!string.IsNullOrWhiteSpace(id)) present[id] = login ?? "";
            foreach (var kv in chat) present[kv.Key] = kv.Value; // el nombre del chat es el más reciente
            present.Remove(broadcasterId);
            foreach (var id in present.Where(kv => isBot(kv.Value)).Select(kv => kv.Key).ToList()) present.Remove(id);
            return present;
        }

        public static DateTime ParseStartedAt(string? startedAt, DateTime fallbackUtc)
            => DateTime.TryParse(startedAt, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d)
                ? DateTime.SpecifyKind(d, DateTimeKind.Utc) : fallbackUtc;
    }

    /// <summary>
    /// Cuenta el watchtime por ticks de 60 s: confirma con Twitch qué canales del bot están en vivo y suma el tiempo real
    /// transcurrido a quienes escribieron (WatchtimePresence) y, si el canal cuenta lurkers, a la lista de chatters
    /// (token del streamer o, si no, de la cuenta del bot; se relee cada 2 min). No depende de que el streamer haya
    /// guardado la config de !watchtime. Plan: .dev/plans/watchtime/PLAN.md (F2).
    /// </summary>
    public class WatchtimeTickService : BackgroundService
    {
        private sealed class ChannelState
        {
            public string StreamId = "";
            public DateTime LastTickUtc;
            public DateTime? ChattersAtUtc;
            public List<(string Id, string Login)>? Chatters;
            public readonly Dictionary<string, (string Login, DateTime LastUtc)> ChatSeen = new();
            public readonly Queue<(string Username, long TotalSeconds, WatchtimeMilestones.Milestone Milestone)> Milestones = new(); // avisos por enviar
            public string? ChattersSource; // streamer | bot | null (ninguna credencial sirvió)
        }

        private static readonly ConcurrentDictionary<string, ChannelState> _state = new();

        /// <summary>Con qué credencial se leyó la última lista de chatters del canal en vivo (null: ninguna sirvió o no está en vivo).</summary>
        public static string? LastChattersSource(long tenant, string channelId)
            => _state.TryGetValue(tenant + "|" + channelId, out var s) ? s.ChattersSource : null;

        /// <summary>Directo en curso según el último tick (null: el canal no está en vivo o el servicio aún no lo vio).</summary>
        public static string? CurrentStreamId(long tenant, string channelId)
            => _state.TryGetValue(tenant + "|" + channelId, out var s) ? s.StreamId : null;

        private readonly IServiceScopeFactory _scopes;
        private readonly ILogger<WatchtimeTickService> _logger;
        private readonly Decatron.Services.Tenancy.TenantTaskRunner _tenants;

        public WatchtimeTickService(IServiceScopeFactory scopes, ILogger<WatchtimeTickService> logger, Decatron.Services.Tenancy.TenantTaskRunner tenants)
        {
            _scopes = scopes;
            _logger = logger;
            _tenants = tenants;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("⏱️ WatchtimeTickService iniciado (tick {Seconds} s)", WatchtimeTickMath.IntervalSeconds);
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await _tenants.ForEachTenantAsync("watchtime-ticks", TickTenantAsync, stoppingToken, "module.cmd_watchtime");
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error en WatchtimeTickService");
                }
                await Task.Delay(TimeSpan.FromSeconds(WatchtimeTickMath.IntervalSeconds), stoppingToken);
            }
        }

        private async Task TickTenantAsync(long tenant)
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Decatron.Data.DecatronDbContext>();
            var twitch = scope.ServiceProvider.GetRequiredService<TwitchApiService>();
            var store = scope.ServiceProvider.GetRequiredService<WatchtimeStore>();
            var botList = scope.ServiceProvider.GetRequiredService<Decatron.Core.Interfaces.IBotListService>();
            var tenantShadow = scope.ServiceProvider.GetService<Decatron.Services.Tenancy.TenantShadow>();

            var channels = await (from u in db.Users.AsNoTracking()
                                  join s in db.SystemSettings.AsNoTracking() on u.Id equals s.UserId
                                  where u.IsActive && s.BotEnabled && u.TwitchId != null && u.TwitchId != ""
                                  select new { u.Id, TwitchId = u.TwitchId!, u.Login, u.PreferredLanguage }).ToListAsync();
            if (channels.Count == 0) return;

            // Sin fila de config se usan los valores por defecto (cuenta lurkers), igual que el comando.
            var noLurkers = (await db.WatchtimeCommandConfigs.AsNoTracking()
                    .Where(c => !c.TrackLurkers).Select(c => c.UserId).ToListAsync()).ToHashSet();

            var milestones = await db.WatchtimeCommandConfigs.AsNoTracking().Where(c => c.MilestonesEnabled).ToDictionaryAsync(c => c.UserId);

            var live = await twitch.GetLiveStreamsAsync(channels.Select(c => c.TwitchId).ToList());
            if (live == null) return; // Twitch no respondió: no se cuenta ni se descarta nada; el próximo tick recupera hasta 2 min
            var liveById = live.GroupBy(s => s.user_id).ToDictionary(g => g.Key, g => g.First());
            var now = DateTime.UtcNow;

            foreach (var ch in channels)
            {
                var key = tenant + "|" + ch.TwitchId;
                if (!liveById.TryGetValue(ch.TwitchId, out var stream) || string.IsNullOrEmpty(stream.id))
                {
                    WatchtimePresence.Drain(tenant, ch.TwitchId); // mensajes fuera de directo no suman
                    _state.TryRemove(key, out _);
                    continue;
                }

                using var userScope = tenantShadow?.EnterUser("Bg.WatchtimeTicks", ch.Id);
                try
                {
                    var startedAt = WatchtimeTickMath.ParseStartedAt(stream.started_at, now);
                    _state.TryGetValue(key, out var st);
                    var seconds = WatchtimeTickMath.SecondsFor(st?.LastTickUtc, st?.StreamId, stream.id, startedAt, now);
                    if (st == null || st.StreamId != stream.id)
                    {
                        st = new ChannelState { StreamId = stream.id };
                        _state[key] = st;
                    }
                    st.LastTickUtc = now;

                    var chat = WatchtimePresence.Drain(tenant, ch.TwitchId);

                    List<(string Id, string Login)>? chatters = null;
                    if (!noLurkers.Contains(ch.Id))
                    {
                        if (st.ChattersAtUtc == null || (now - st.ChattersAtUtc.Value).TotalSeconds >= WatchtimeTickMath.ChattersRefreshSeconds)
                        {
                            var (list, source) = await twitch.GetAllChattersAsync(ch.TwitchId);
                            st.ChattersAtUtc = now;
                            if (source != st.ChattersSource)
                                _logger.LogInformation("⏱️ [Watchtime] {Channel}: lurkers por {Source}", ch.Login, source ?? "ninguna credencial (solo chat)");
                            st.ChattersSource = source;
                            st.Chatters = list?.Select(c => (c.user_id, c.user_login)).ToList();
                        }
                        chatters = st.Chatters;
                    }
                    else st.ChattersSource = null;

                    var bots = await botList.GetChannelBotsAsync(ch.Id);
                    var chatPresent = WatchtimeTickMath.ChatPresent(st.ChatSeen, chat, chatters != null, now);
                    var present = WatchtimeTickMath.Present(chatPresent, chatters, ch.TwitchId,
                        login => bots.TryGetValue(Decatron.Services.BotList.BotListService.Key("twitch", login ?? ""), out var b) && b.SkipCounting);

                    var added = await store.AddSecondsAsync("twitch", ch.TwitchId, stream.id, startedAt, present, seconds);
                    _logger.LogDebug("⏱️ [Watchtime] {Channel}: +{Seconds}s a {Count} (chat {Chat}, chatters {Chatters})",
                        ch.Login, seconds, present.Count, chatPresent.Count, chatters?.Count ?? 0);

                    if (milestones.TryGetValue(ch.Id, out var config))
                        await AnnounceMilestonesAsync(scope.ServiceProvider, db, botList, config, st, added, seconds, ch.Id, ch.TwitchId, ch.Login, ch.PreferredLanguage);
                    else st.Milestones.Clear();
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Error contando watchtime de {Channel}", ch.Login);
                }
            }
        }

        /// <summary>
        /// Avisa en el chat de quienes acaban de cruzar un hito. Sin «milestone_lurkers» solo de quien escribió en los últimos
        /// <see cref="WatchtimeTickMath.ChatGraceMinutes"/> minutos. Pocos por tick, para no llenar el chat.
        /// </summary>
        private static async Task AnnounceMilestonesAsync(IServiceProvider services, Decatron.Data.DecatronDbContext db,
            Decatron.Core.Interfaces.IBotListService botList, Decatron.Core.Models.WatchtimeCommandConfig config, ChannelState st,
            List<WatchtimeStore.Added> added, int seconds, long ownerId, string channelId, string login, string? language)
        {
            var list = WatchtimeMilestones.Parse(config.Milestones);
            foreach (var a in added)
                if ((config.MilestoneLurkers || st.ChatSeen.ContainsKey(a.UserId)) && !string.IsNullOrEmpty(a.Username)
                    && WatchtimeMilestones.Crossed(a.TotalSeconds - seconds, a.TotalSeconds, list, config.MilestoneEveryHours) is { } milestone)
                    st.Milestones.Enqueue((a.Username, a.TotalSeconds, milestone));
            if (st.Milestones.Count == 0) return;

            var sender = services.GetRequiredService<Decatron.Core.Interfaces.IMessageSender>();
            var lang = language == "en" ? "en" : "es";
            var ranks = config.RanksEnabled ? WatchtimeRanks.Parse(config.Ranks, lang) : null;
            List<string>? excluded = null;
            for (var i = 0; i < WatchtimeMilestones.PerTick && st.Milestones.TryDequeue(out var m); i++)
            {
                var template = WatchtimeRanks.Fill(WatchtimeMilestones.Template(m.Milestone, config.MilestoneMessage, lang), WatchtimeRanks.For(ranks, m.TotalSeconds));
                int? position = null;
                if (template.Contains("{position}"))
                {
                    excluded ??= await WatchtimeRanking.ExcludedLoginsAsync(botList, ownerId, login);
                    position = await WatchtimeRanking.PositionAsync(db, channelId, excluded, m.TotalSeconds);
                }
                await sender.SendMessageAsync(login, WatchtimeMilestones.Text(template, m.Milestone, m.Username, m.TotalSeconds, position, config.TimeFormat, lang));
            }
        }
    }
}
