using Decatron.Core.Helpers;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.Watchtime;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Decatron.Services.Commands
{
    /// <summary>
    /// !watchtime — Muestra cuánto tiempo lleva un viewer viendo el canal (histórico, watchtime_totals).
    /// Lo cuenta WatchtimeTickService. Plan: .dev/plans/watchtime/PLAN.md
    /// </summary>
    public class WatchtimeCommand : ICommand
    {
        private readonly ILogger<WatchtimeCommand> _logger;
        private readonly IServiceScopeFactory _serviceScopeFactory;

        // Cooldown tracking: key = "channel:global" o "channel:username" — mismo patrón que GachaCommand
        private static readonly ConcurrentDictionary<string, DateTime> _cooldowns = new();

        public string Name => "!watchtime";
        public string Description => "Muestra cuánto tiempo llevas viendo el canal";

        public WatchtimeCommand(ILogger<WatchtimeCommand> logger, IServiceScopeFactory serviceScopeFactory)
        {
            _logger = logger;
            _serviceScopeFactory = serviceScopeFactory;
        }

        public async Task ExecuteAsync(CommandContext context, IMessageSender messageSender)
        {
            try
            {
                using var scope = _serviceScopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<DecatronDbContext>();
                var streamStatusService = scope.ServiceProvider.GetRequiredService<IStreamStatusService>();
                var twitchApiService = scope.ServiceProvider.GetRequiredService<TwitchApiService>();

                var channelInfo = await ChannelResolver.ResolveChannelInfoAsync(db, context.Channel);
                if (channelInfo == null)
                {
                    _logger.LogWarning($"[Watchtime] Canal {context.Channel} no resuelto");
                    return;
                }

                // El watchtime se cuenta solo en Twitch (WatchtimeTickService: chat por EventSub + lista de
                // chatters). Kick no tiene lista de chatters; sin este chequeo la consulta de más abajo
                // (ChannelId == TwitchId, null en Kick) respondería siempre "primera vez, 0 minutos".
                // Misma card marcada "No disponible en Kick" en el dashboard.
                if (string.IsNullOrEmpty(channelInfo.TwitchId))
                {
                    var lang = channelInfo.PreferredLanguage ?? "es";
                    var msg = lang == "en"
                        ? "Watch time isn't available on this platform yet."
                        : "El tiempo de visualización todavía no está disponible en esta plataforma.";
                    await messageSender.SendMessageAsync(context.Channel, msg);
                    return;
                }

                var config = await db.WatchtimeCommandConfigs
                    .FirstOrDefaultAsync(c => c.UserId == channelInfo.UserId)
                    ?? new WatchtimeCommandConfig();

                if (!config.Enabled)
                {
                    _logger.LogDebug($"[Watchtime] {context.Channel}: comando deshabilitado");
                    return;
                }

                // Permisos jerárquicos: everyone < subscriber < vip < moderator < lead_moderator < broadcaster
                var userLevel = GetUserLevel(context);
                if (!HasPermission(userLevel, config.Permission))
                {
                    _logger.LogDebug($"[Watchtime] {context.Channel}: {context.Username} sin permiso ({userLevel} < {config.Permission})");
                    return;
                }

                var language = channelInfo.PreferredLanguage ?? "es";
                var ranks = config.RanksEnabled ? WatchtimeRanks.Parse(config.Ranks, language) : null;
                // Cada mensaje sobre el tiempo de alguien, con su rango puesto
                string Ranked(string template, long seconds) => WatchtimeRanks.Fill(template, WatchtimeRanks.For(ranks, seconds));
                var (mode, target) = WatchtimeText.ParseArgs(context.Message, context.Username);

                // Cooldowns: el global es del canal; el de usuario va aparte por modo (yo / top / otra persona),
                // para que consultar el top o a otra persona no bloquee tu propia consulta.
                var now = DateTime.UtcNow;
                var channelKey = context.Channel.ToLower();
                if (config.CooldownGlobal > 0)
                {
                    var globalKey = $"{channelKey}:watchtime:global";
                    if (_cooldowns.TryGetValue(globalKey, out var lastGlobal) && (now - lastGlobal).TotalSeconds < config.CooldownGlobal)
                    {
                        _logger.LogDebug($"[Watchtime] {context.Channel}: cooldown global activo");
                        return;
                    }
                }
                var userKey = $"{channelKey}:watchtime:{mode.ToString().ToLowerInvariant()}:{context.Username.ToLower()}";
                if (config.CooldownUser > 0 && _cooldowns.TryGetValue(userKey, out var lastUser) && (now - lastUser).TotalSeconds < config.CooldownUser)
                {
                    _logger.LogDebug($"[Watchtime] {context.Channel}: cooldown de usuario ({mode}) activo para {context.Username}");
                    return;
                }
                if (config.CooldownGlobal > 0) _cooldowns[$"{channelKey}:watchtime:global"] = now;
                if (config.CooldownUser > 0) _cooldowns[userKey] = now;

                // Stream offline
                // IStreamStatusService solo se actualiza vía webhooks (stream.online/offline) — si el webhook
                // no llega el estado en memoria queda desactualizado: se confirma con Twitch (los cooldowns limitan la llamada).
                if (config.OnlyWhenLive)
                {
                    var isLive = streamStatusService.IsLive(channelInfo.TwitchId);
                    if (!isLive)
                    {
                        var liveStream = await twitchApiService.GetStreamAsync(channelInfo.TwitchId);
                        isLive = liveStream != null;
                        _logger.LogInformation($"[Watchtime] {context.Channel}: caché decía offline, verificación directa con Twitch = {(isLive ? "EN VIVO" : "offline")}");
                    }

                    if (!isLive)
                    {
                        if (config.UseOfflineMessage)
                            await messageSender.SendMessageAsync(context.Channel,
                                WatchtimeText.Apply(config.OfflineMessage, context.Username, 0, 0, null, null, config.TimeFormat, language));
                        return;
                    }
                }

                var channelId = channelInfo.TwitchId;
                var tenant = Decatron.Core.Interfaces.TenantAmbient.Current ?? 1;
                var currentStreamId = WatchtimeTickService.CurrentStreamId(tenant, channelId);

                var excluded = await WatchtimeRanking.ExcludedLoginsAsync(scope.ServiceProvider.GetService<IBotListService>(), channelInfo.UserId, channelInfo.Login);

                // ── !watchtime top ──
                if (mode == WatchtimeText.Mode.Top)
                {
                    var rows = await WatchtimeRanking.Query(db, channelId, excluded)
                        .OrderByDescending(w => w.TotalSeconds).ThenBy(w => w.Id)
                        .Take(WatchtimeText.TopCount)
                        .Select(w => new { w.Username, w.TotalSeconds })
                        .ToListAsync();
                    var top = rows.Select(r => (r.Username, r.TotalSeconds)).ToList();
                    await messageSender.SendMessageAsync(context.Channel, WatchtimeText.Top(config.TopMessage, config.TopEmptyMessage, context.Username, top, config.TimeFormat, language));
                    return;
                }

                // ── !watchtime usuario ──
                if (mode == WatchtimeText.Mode.Other)
                {
                    var row = await db.WatchtimeTotals.AsNoTracking()
                        .Where(w => w.Platform == "twitch" && w.ChannelId == channelId && w.Username.ToLower() == target)
                        .OrderByDescending(w => w.TotalSeconds)
                        .Select(w => new { w.Username, w.TotalSeconds })
                        .FirstOrDefaultAsync();
                    if (row == null || row.TotalSeconds <= 0)
                    {
                        await messageSender.SendMessageAsync(context.Channel, WatchtimeText.NotFound(config.NotFoundMessage, context.Username, target!, language));
                        return;
                    }
                    int? otherPosition = config.ShowPosition ? await WatchtimeRanking.PositionAsync(db, channelId, excluded, row.TotalSeconds) : null;
                    await messageSender.SendMessageAsync(context.Channel,
                        WatchtimeText.Other(Ranked(config.OtherMessage, row.TotalSeconds), context.Username, row.Username, row.TotalSeconds, otherPosition, config.TimeFormat, language));
                    return;
                }

                // ── !watchtime (yo) ── histórico + directo en curso
                var totalSeconds = await db.WatchtimeTotals.AsNoTracking()
                    .Where(w => w.Platform == "twitch" && w.ChannelId == channelId && w.UserId == context.UserId)
                    .Select(w => (long?)w.TotalSeconds)
                    .FirstOrDefaultAsync() ?? 0;
                long streamSeconds = 0;
                if (currentStreamId != null)
                    streamSeconds = await db.WatchtimeStreams.AsNoTracking()
                        .Where(w => w.Platform == "twitch" && w.ChannelId == channelId && w.StreamId == currentStreamId && w.UserId == context.UserId)
                        .Select(w => (long?)w.Seconds)
                        .FirstOrDefaultAsync() ?? 0;
                var totalMinutes = totalSeconds / 60;

                // Tiempo mínimo para responder (sobre el histórico)
                if (config.MinMinutesToRespond > 0 && totalMinutes < config.MinMinutesToRespond)
                {
                    if (config.UseNotEnoughTimeMessage)
                        await messageSender.SendMessageAsync(context.Channel,
                            WatchtimeText.Apply(Ranked(config.NotEnoughTimeMessage, totalSeconds), context.Username, totalSeconds, streamSeconds, null, null, config.TimeFormat, language));
                    return;
                }

                // Primera vez en el canal: no tiene tiempo de directos anteriores (todo lo que lleva es de este, o nada).
                if (config.UseFirstTimeMessage && totalSeconds - streamSeconds < 60)
                {
                    await messageSender.SendMessageAsync(context.Channel,
                        WatchtimeText.Apply(Ranked(config.FirstTimeMessage, totalSeconds), context.Username, totalSeconds, streamSeconds, null, null, config.TimeFormat, language));
                    return;
                }

                int? position = null, positionStream = null;
                if (config.ShowPosition)
                {
                    position = await WatchtimeRanking.PositionAsync(db, channelId, excluded, totalSeconds);
                    if (currentStreamId != null)
                        positionStream = await db.WatchtimeStreams.AsNoTracking()
                            .CountAsync(w => w.Platform == "twitch" && w.ChannelId == channelId && w.StreamId == currentStreamId && w.Seconds > streamSeconds) + 1;
                }

                await messageSender.SendMessageAsync(context.Channel,
                    WatchtimeText.Apply(Ranked(config.CustomMessage, totalSeconds), context.Username, totalSeconds, streamSeconds, position, positionStream, config.TimeFormat, language));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"[Watchtime] Error ejecutando comando para {context.Username} en {context.Channel}");
            }
        }

        // ── Helpers ───────────────────────────────────────────────────────────────

        private static string GetUserLevel(CommandContext context)
        {
            if (context.IsBroadcaster) return "broadcaster";
            if (context.IsLeadModerator) return "lead_moderator";
            if (context.IsModerator) return "moderator";
            if (context.IsVip) return "vip";
            if (context.IsSubscriber) return "subscriber";
            return "everyone";
        }

        private static bool HasPermission(string userLevel, string requiredPermission)
        {
            var levels = new[] { "everyone", "subscriber", "vip", "moderator", "lead_moderator", "broadcaster" };
            var userIdx = Array.IndexOf(levels, userLevel);
            var reqIdx = Array.IndexOf(levels, requiredPermission);
            if (userIdx < 0 || reqIdx < 0) return true;
            return userIdx >= reqIdx;
        }
    }
}
