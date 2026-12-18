using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Core.Models;
using Decatron.Core.Models.GameOverlays;
using Decatron.Data;
using Decatron.Services.Accounts;
using Decatron.Services.GameData;
using Decatron.Services.GameData.LolLive;
using Decatron.Services.Platforms.Kick;
using Decatron.Services.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.PlayerQueue
{
    /// <summary>
    /// Automatismos de la Cola de jugadores (F4), cada 15 s por tenant:
    /// <list type="bullet">
    /// <item>Plazo de !listo vencido: pasa al final (o sale si llegó al tope de turnos perdidos) y se llama al siguiente.</item>
    /// <item>Fin de partida de LoL (avance automático): Decatron Desktop al instante o la API de Riot cada 60 s, sobre las cuentas de LoL
    /// vinculadas en Game Overlays. Solo con la cola abierta, el modo activo de LoL y alguien jugando.</item>
    /// <item>Historial: borra lo más viejo que lo que permite el plan (una vez por hora).</item>
    /// </list>
    /// Fin del stream: lo llaman Twitch (stream.offline) y Kick (livestream.status.updated) por <see cref="OnStreamEndedAsync"/>.
    /// </summary>
    public sealed class PlayerQueueAutomation : BackgroundService
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly PlayerQueueService _queue;
        private readonly PlayerQueueChatHandler _chat;
        private readonly AccountChannelResolver _accounts;
        private readonly TenantTaskRunner _tenants;
        private readonly LolLiveStateStore _desktop;
        private readonly IGameDataProvider? _lol;
        private readonly ILogger<PlayerQueueAutomation> _logger;

        // Por (tenant, dueño): cada vuelta se limpian los de colas que ya no están abiertas en ese tenant.
        private readonly ConcurrentDictionary<(long Tenant, long Owner), LolMatchTracker> _trackers = new();
        private readonly ConcurrentDictionary<long, DateTime> _lastPurge = new();

        public static readonly TimeSpan Tick = TimeSpan.FromSeconds(15);
        public static readonly TimeSpan PurgeEvery = TimeSpan.FromHours(1);
        /// <summary>Tope de cuentas de LoL que se consultan por canal (las primeras activas).</summary>
        public const int MaxLolAccounts = 3;

        public PlayerQueueAutomation(IServiceScopeFactory scopes, PlayerQueueService queue, PlayerQueueChatHandler chat, AccountChannelResolver accounts,
            TenantTaskRunner tenants, LolLiveStateStore desktop, IEnumerable<IGameDataProvider> providers, ILogger<PlayerQueueAutomation> logger)
        {
            _scopes = scopes; _queue = queue; _chat = chat; _accounts = accounts; _tenants = tenants; _desktop = desktop; _logger = logger;
            _lol = providers.FirstOrDefault(p => p.Game == GameIds.Lol && p.Provider != "manual");
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(40), stoppingToken); } catch (OperationCanceledException) { return; }
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await _tenants.ForEachTenantAsync("player-queue-auto", async tenant =>
                    {
                        await ExpireCallsAsync();
                        await LolAutoAdvanceAsync(tenant, stoppingToken);
                        await PurgeAsync(tenant);
                    }, stoppingToken, module: "module.player_queue");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "[PlayerQueue] Error en los automatismos");
                }
                try { await Task.Delay(Tick, stoppingToken); } catch (OperationCanceledException) { return; }
            }
        }

        // ── Plazo de !listo ──

        private async Task ExpireCallsAsync()
        {
            List<long> owners;
            using (var scope = _scopes.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<DecatronDbContext>();
                var now = DateTime.UtcNow;
                owners = await db.PlayerQueueEntries.Where(e => e.Status == QueueStatus.Called && e.CallDeadline != null && e.CallDeadline <= now)
                    .Select(e => e.ChannelOwnerId).Distinct().ToListAsync();
            }
            foreach (var owner in owners)
            {
                var r = await _queue.RunAsync<(List<PlayerQueueEntry> Missed, List<PlayerQueueEntry> Called)?>(owner, false, async qc =>
                    !qc.Settings.Enabled ? null : await PlayerQueueStore.ExpireCallsAsync(qc.Db, qc.Channel, qc.Settings, qc.Now));
                if (r == null || r.Value.Missed.Count == 0) continue;
                var (missed, called) = r.Value;
                var personal = missed.Select(e => (e.Status == QueueStatus.Expired ? "expired" : "missed", e)).ToList();
                await _chat.AnnounceSystemAsync(owner, null, null, personal, called);
            }
        }

        // ── Fin de partida de LoL ──

        private async Task LolAutoAdvanceAsync(long tenant, CancellationToken ct)
        {
            List<(long Owner, int Counter, long? ModeId, string Settings)> open;
            using (var scope = _scopes.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<DecatronDbContext>();
                open = (await db.PlayerQueueChannels.AsNoTracking().Where(c => c.IsOpen)
                        .Select(c => new { c.ChannelOwnerId, c.MatchCounter, c.ActiveModeId, c.Settings }).ToListAsync(ct))
                    .Select(c => (c.ChannelOwnerId, c.MatchCounter, c.ActiveModeId, c.Settings)).ToList();
            }

            var seen = new HashSet<long>();
            foreach (var (owner, counter, modeId, settingsJson) in open)
            {
                seen.Add(owner);
                try { await CheckLolAsync((tenant, owner), counter, modeId, settingsJson, ct); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "[PlayerQueue] Error revisando la partida de LoL de {Owner}", owner);
                }
            }
            foreach (var key in _trackers.Keys.Where(k => k.Tenant == tenant && !seen.Contains(k.Owner)).ToList()) _trackers.TryRemove(key, out _);
        }

        private async Task CheckLolAsync((long Tenant, long Owner) key, int counter, long? modeId, string settingsJson, CancellationToken ct)
        {
            var owner = key.Owner;
            var s = PlayerQueueSettingsRules.Parse(settingsJson);
            if (!s.Enabled || !s.AutoAdvanceLol || modeId == null) { _trackers.TryRemove(key, out _); return; }

            List<LinkedGameAccount> accounts;
            List<long> memberIds;
            using (var scope = _scopes.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<DecatronDbContext>();
                var game = await db.PlayerQueueModes.AsNoTracking().Where(m => m.Id == modeId).Select(m => m.Game).FirstOrDefaultAsync(ct);
                if (game != PlayerQueueRules.GameLol) { _trackers.TryRemove(key, out _); return; }
                var playing = await db.PlayerQueueEntries.AsNoTracking()
                    .Where(e => e.ChannelOwnerId == owner && e.Status == QueueStatus.Playing).Select(e => e.StartedAt).ToListAsync(ct);
                if (playing.Count == 0) { _trackers.TryRemove(key, out _); return; }

                var account = await _accounts.ResolveByUserIdAsync(owner);
                memberIds = account?.Members.Select(m => m.UserId).Distinct().ToList() ?? new List<long> { owner };
                var accountIds = await db.Users.AsNoTracking().Where(u => memberIds.Contains(u.Id)).Select(u => u.AccountId ?? u.Id).Distinct().ToListAsync(ct);
                accounts = await db.LinkedGameAccounts.AsNoTracking()
                    .Where(a => accountIds.Contains(a.AccountId) && a.Game == GameIds.Lol && a.IsActive && a.ExternalId != "" && a.Region != null)
                    .OrderBy(a => a.SortOrder).Take(MaxLolAccounts).ToListAsync(ct);
            }
            if (accounts.Count == 0) return; // sin cuenta de LoL vinculada: el avance queda manual (la Guía lo explica)

            var tracker = _trackers.GetOrAdd(key, _ => new LolMatchTracker());
            var now = DateTime.UtcNow;
            bool ended;

            var phase = DesktopPhase(memberIds, accounts);
            if (phase != null) ended = tracker.OnDesktopPhase(phase, counter, now);
            else if (_lol != null && _lol.IsAvailable && tracker.RiotDue(now))
            {
                var (inGame, startedAt) = await RiotInGameAsync(accounts, ct);
                ended = tracker.OnRiotReading(inGame, now, counter, startedAt);
            }
            else return;

            if (!ended) return;
            _logger.LogInformation("[PlayerQueue] Fin de partida de LoL detectado ({Source}) en {Owner}", phase != null ? "Desktop" : "Riot", owner);
            await AdvanceAsync(owner, counter, tracker.MatchStartedAt);
        }

        /// <summary>Fase del Desktop para alguna de las cuentas vinculadas, o null si no está abierto o la fase no sirve («none»).</summary>
        private string? DesktopPhase(List<long> memberIds, List<LinkedGameAccount> accounts)
        {
            foreach (var id in memberIds)
                foreach (var a in accounts)
                {
                    var p = _desktop.PhaseFor(id, a.ExternalId)?.Phase;
                    if (!string.IsNullOrEmpty(p) && p != "none") return p;
                }
            return null;
        }

        /// <summary>true si alguna cuenta está en partida (con su hora de inicio si Riot la da), false si ninguna, null si no se pudo saber de ninguna.</summary>
        private async Task<(bool? InGame, DateTime? StartedAt)> RiotInGameAsync(List<LinkedGameAccount> accounts, CancellationToken ct)
        {
            var anyKnown = false;
            foreach (var a in accounts)
            {
                var live = await _lol!.GetLiveGameAsync(a, ct);
                if (live == null) continue;
                if (live.InGame) return (true, live.StartedAt);
                anyKnown = true;
            }
            return (anyKnown ? false : null, null);
        }

        private async Task AdvanceAsync(long owner, int counter, DateTime? matchStartedAt)
        {
            var r = await _queue.RunAsync(owner, false, async qc =>
            {
                // Otra vuelta o alguien a mano ya avanzó esta partida.
                if (!qc.Channel.IsOpen || qc.Channel.MatchCounter != counter) return null;
                return await PlayerQueueStore.MatchFinishedAsync(qc.Db, qc.Channel, qc.Settings, qc.Now, matchStartedAt);
            });
            if (r == null) return;
            await _chat.AnnounceSystemAsync(owner, r.Finished.Count == 0 ? "next_none" : "next_done",
                new Dictionary<string, string> { ["finished"] = string.Join(", ", r.Finished.Select(e => e.DisplayName)) },
                Array.Empty<(string, PlayerQueueEntry)>(), r.Called);
        }

        // ── Historial ──

        private async Task PurgeAsync(long tenant)
        {
            var now = DateTime.UtcNow;
            if (_lastPurge.TryGetValue(tenant, out var last) && now - last < PurgeEvery) return;
            _lastPurge[tenant] = now;
            List<long> owners;
            using (var scope = _scopes.CreateScope())
                owners = await scope.ServiceProvider.GetRequiredService<DecatronDbContext>().PlayerQueueChannels.AsNoTracking().Select(c => c.ChannelOwnerId).ToListAsync();
            var total = 0;
            foreach (var owner in owners)
                total += await _queue.RunAsync(owner, false, qc => PlayerQueueStore.PurgePlaysAsync(qc.Db, owner, qc.Limits, qc.Now), notify: false);
            if (total > 0) _logger.LogInformation("[PlayerQueue] Historial viejo borrado: {Count} partida(s) (tenant {Tenant})", total, tenant);
        }

        // ── Fin del stream ──

        /// <summary>
        /// Terminó el directo en una plataforma (Twitch: login, Kick: id numérico). Si la cuenta sigue en vivo en la otra plataforma
        /// no se toca nada; si no, se vacía y/o cierra la cola según los ajustes y se pausa la recompensa de puntos.
        /// </summary>
        public async Task OnStreamEndedAsync(string platform, string broadcasterKey)
        {
            try
            {
                var resolved = platform == "kick" ? await _accounts.ResolveKickIdAsync(broadcasterKey) : await _accounts.ResolveLoginAsync(broadcasterKey);
                if (resolved == null) return;
                var account = resolved.Account;
                var owner = account.Principal.UserId;

                using var scope = _scopes.CreateScope();
                var sp = scope.ServiceProvider;
                if (platform == "kick" && account.TwitchId is { } twitchId && sp.GetRequiredService<IStreamStatusService>().IsLive(twitchId)) return;
                if (platform == "twitch" && account.Members.FirstOrDefault(m => !string.IsNullOrEmpty(m.KickId))?.KickId is { } kickId
                    && (await sp.GetRequiredService<KickLiveStatus>().GetAsync(kickId))?.Live == true) return;

                var changed = await _queue.RunAsync(owner, false, async qc =>
                {
                    var s = qc.Settings;
                    if (!s.Enabled || (!s.ClearOnStreamEnd && !s.CloseOnStreamEnd)) return false;
                    var wasOpen = qc.Channel.IsOpen;
                    await PlayerQueueStore.StreamEndedAsync(qc.Db, qc.Channel, s, qc.Now);
                    return wasOpen != qc.Channel.IsOpen;
                });
                foreach (var k in _trackers.Keys.Where(k => k.Owner == owner).ToList()) _trackers.TryRemove(k, out _);
                if (changed) await sp.GetRequiredService<PlayerQueueRewards>().OnOpenChangedAsync(owner);
                _logger.LogInformation("[PlayerQueue] Fin del stream ({Platform}) en {Owner}", platform, owner);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[PlayerQueue] Error al terminar el stream ({Platform} {Key})", platform, broadcasterKey);
            }
        }
    }
}
