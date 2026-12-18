using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.Accounts;
using Decatron.Services.Platforms.Kick;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.PlayerQueue
{
    /// <summary>
    /// Puntos de canal de la Cola de jugadores (F3). El bot crea la recompensa en Twitch y en Kick porque las dos plataformas
    /// solo dejan cumplir o devolver canjes de recompensas creadas por la misma app. Un canje que entra queda pendiente hasta que la
    /// persona juega (se cumple) o sale sin jugar (se devuelven los puntos); uno que no puede entrar se devuelve enseguida.
    /// </summary>
    public sealed class PlayerQueueRewards
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly PlayerQueueService _queue;
        private readonly AccountChannelResolver _accounts;
        private readonly TwitchApiService _twitch;
        private readonly ILogger<PlayerQueueRewards> _logger;
        private readonly SemaphoreSlim _wake = new(0);

        public const int MaxTries = 5;

        public PlayerQueueRewards(IServiceScopeFactory scopes, PlayerQueueService queue, AccountChannelResolver accounts, TwitchApiService twitch, ILogger<PlayerQueueRewards> logger)
        {
            _scopes = scopes; _queue = queue; _accounts = accounts; _twitch = twitch; _logger = logger;
            // Cada cambio de la cola puede dejar canjes por cumplir o devolver: despertar al proceso.
            _queue.Changed += _ => { Wake(); return Task.CompletedTask; };
        }

        /// <summary>Despierta al proceso de canjes (sin esperar su vuelta de 15 s).</summary>
        public void Wake() { if (_wake.CurrentCount == 0) _wake.Release(); }

        /// <summary>Espera hasta que haya trabajo o pase el tiempo.</summary>
        public async Task WaitForWorkAsync(TimeSpan max, CancellationToken ct)
        {
            try { await _wake.WaitAsync(max, ct); } catch (OperationCanceledException) { }
        }

        // ── Crear, editar, pausar y borrar la recompensa ──

        /// <summary>
        /// Deja la recompensa como dicen los ajustes en cada plataforma vinculada: la crea, la edita, la pausa con la cola cerrada,
        /// o la borra si la entrada por puntos está apagada. Devuelve un código por plataforma:
        /// ok | removed | off | not_linked | not_affiliate | reauth | duplicate_title | limit | error.
        /// </summary>
        public async Task<Dictionary<string, string>> SyncAsync(long ownerId)
        {
            var result = new Dictionary<string, string>();
            var account = await _accounts.ResolveByUserIdAsync(ownerId);
            using var scope = _scopes.CreateScope();
            var messages = scope.ServiceProvider.GetRequiredService<ICommandMessagesService>();
            var kick = scope.ServiceProvider.GetRequiredService<IKickApiService>();
            await _queue.RunAsync(ownerId, true, async qc =>
            {
                var s = qc.Settings;
                var lang = await LangAsync(qc.Db, ownerId);
                var title = Title(s.Reward, messages, lang);
                var prompt = Prompt(s.Reward, messages, lang);
                result["twitch"] = await SyncTwitchAsync(qc, account, s, title, prompt);
                result["kick"] = await SyncKickAsync(qc, account, s, title, prompt, kick);
                await qc.Db.SaveChangesAsync();
                return true;
            }, notify: false);
            return result;
        }

        /// <summary>Al abrir o cerrar la cola: pausar u ocultar la recompensa si el ajuste lo pide. No avisa nada si falla.</summary>
        public async Task OnOpenChangedAsync(long ownerId)
        {
            try
            {
                var cfg = await _queue.ChatConfigAsync(ownerId);
                if (cfg == null || !cfg.Settings.PointsEnabled || !cfg.Settings.Reward.PauseWhenClosed) return;
                await SyncAsync(ownerId);
            }
            catch (Exception ex) { _logger.LogWarning(ex, "[PlayerQueue] No se pudo pausar/reanudar la recompensa de {Owner}", ownerId); }
        }

        private static string Title(PlayerQueueRewardSettings r, ICommandMessagesService m, string lang)
            => r.Title != "" ? r.Title : m.GetMessage("playerqueue_reward", "title", lang);
        private static string Prompt(PlayerQueueRewardSettings r, ICommandMessagesService m, string lang)
            => r.Prompt != "" ? r.Prompt : m.GetMessage("playerqueue_reward", "prompt", lang);

        private async Task<string> LangAsync(DecatronDbContext db, long ownerId)
        {
            var pref = await db.Users.AsNoTracking().Where(u => u.Id == ownerId).Select(u => u.PreferredLanguage).FirstOrDefaultAsync();
            return pref != null && pref.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "en" : "es";
        }

        /// <summary>Campos de Helix para la recompensa de Twitch.</summary>
        public static Dictionary<string, object> TwitchBody(PlayerQueueRewardSettings r, string title, string prompt, bool paused) => new()
        {
            ["title"] = title,
            ["cost"] = r.Cost,
            ["prompt"] = prompt,
            ["is_user_input_required"] = r.RequireInput,
            ["background_color"] = r.Color,
            ["is_enabled"] = true,
            ["is_paused"] = paused,
            // Sin esto el canje nace cumplido y ya no se pueden devolver los puntos.
            ["should_redemptions_skip_request_queue"] = false,
            ["is_max_per_stream_enabled"] = r.MaxPerStream > 0,
            ["max_per_stream"] = Math.Max(1, r.MaxPerStream),
            ["is_max_per_user_per_stream_enabled"] = r.MaxPerUserPerStream > 0,
            ["max_per_user_per_stream"] = Math.Max(1, r.MaxPerUserPerStream),
            ["is_global_cooldown_enabled"] = r.GlobalCooldownSeconds > 0,
            ["global_cooldown_seconds"] = Math.Max(1, r.GlobalCooldownSeconds),
        };

        /// <summary>Campos de Kick. Kick no tiene pausa: con la cola cerrada la recompensa se desactiva.</summary>
        public static Dictionary<string, object> KickBody(PlayerQueueRewardSettings r, string title, string prompt, bool paused) => new()
        {
            ["title"] = title,
            ["cost"] = r.Cost,
            ["description"] = prompt,
            ["is_user_input_required"] = r.RequireInput,
            ["background_color"] = r.Color,
            ["is_enabled"] = !paused,
            ["should_redemptions_skip_request_queue"] = false,
        };

        /// <summary>Error de la plataforma → código para el panel.</summary>
        public static string MapError(int status, string? message)
        {
            var m = message ?? "";
            if (status == 0) return m == "no_token" ? "reauth" : "error";
            if (status == 401) return "reauth";
            if (m.Contains("DUPLICATE", StringComparison.OrdinalIgnoreCase)) return "duplicate_title";
            if (m.Contains("maximum", StringComparison.OrdinalIgnoreCase) || m.Contains("limit", StringComparison.OrdinalIgnoreCase)) return "limit";
            if (status == 403) return "not_affiliate";
            return "error";
        }

        private async Task<string> SyncTwitchAsync(QueueContext qc, AccountChannels? account, PlayerQueueSettings s, string title, string prompt)
        {
            var ch = qc.Channel;
            var broadcasterId = account?.TwitchId;
            var want = s.Enabled && s.PointsEnabled && s.Reward.OnTwitch;
            if (broadcasterId == null) return want ? "not_linked" : "off";

            if (!want)
            {
                if (ch.TwitchRewardId == null) return "off";
                var del = await _twitch.DeleteCustomRewardAsync(broadcasterId, ch.TwitchRewardId);
                if (del is 204 or 404) { ch.TwitchRewardId = null; return "removed"; }
                return MapError(del, null);
            }

            var body = TwitchBody(s.Reward, title, prompt, paused: s.Reward.PauseWhenClosed && !ch.IsOpen);
            var r = await _twitch.UpsertCustomRewardAsync(broadcasterId, ch.TwitchRewardId, body);
            if (!r.Ok && ch.TwitchRewardId != null && r.Status == 404)
                r = await _twitch.UpsertCustomRewardAsync(broadcasterId, null, body); // el streamer la borró a mano: se vuelve a crear
            if (!r.Ok) return MapError(r.Status, r.Error);
            ch.TwitchRewardId = r.RewardId;
            return "ok";
        }

        private async Task<string> SyncKickAsync(QueueContext qc, AccountChannels? account, PlayerQueueSettings s, string title, string prompt, IKickApiService kick)
        {
            var ch = qc.Channel;
            var member = account?.Members.FirstOrDefault(m => !string.IsNullOrEmpty(m.KickId));
            var want = s.Enabled && s.PointsEnabled && s.Reward.OnKick;
            if (member == null) return want ? "not_linked" : "off";
            if (!want && ch.KickRewardId == null) return "off";

            var token = await KickTokenAsync(qc.Db, member.UserId);
            if (token == null) return "reauth";

            if (!want)
            {
                var del = await kick.DeleteRewardAsync(token, ch.KickRewardId!);
                if (del is 204 or 200 or 404) { ch.KickRewardId = null; return "removed"; }
                return MapError(del, null);
            }

            var body = KickBody(s.Reward, title, prompt, paused: s.Reward.PauseWhenClosed && !ch.IsOpen);
            var r = await kick.UpsertRewardAsync(token, ch.KickRewardId, body);
            if (r.Status == 404 && ch.KickRewardId != null)
                r = await kick.UpsertRewardAsync(token, null, body); // el streamer la borró a mano: se vuelve a crear
            if (r.Status is < 200 or >= 300 || r.RewardId == null) return r.Status == 403 ? "reauth" : MapError(r.Status, r.Error);
            ch.KickRewardId = r.RewardId;
            return "ok";
        }

        private async Task<string?> KickTokenAsync(DecatronDbContext db, long kickRowUserId)
        {
            var user = await db.Users.FirstOrDefaultAsync(u => u.Id == kickRowUserId);
            if (user == null) return null;
            using var scope = _scopes.CreateScope();
            return await KickChannelTokens.GetValidAsync(scope.ServiceProvider, user, _logger);
        }

        // ── Llega un canje ──

        /// <summary>
        /// Canje de Twitch o Kick. Si es la recompensa de la cola del canal, intenta entrar con lo que escribió la persona.
        /// Si no pudo entrar, los puntos quedan para devolver. Devuelve false si no era la recompensa de la cola.
        /// </summary>
        public async Task<bool> OnRedemptionAsync(string platform, string broadcasterKey, string rewardId, string redemptionId,
            string userId, string login, string? displayName, string? input)
        {
            try
            {
                var resolved = platform == "kick" ? await _accounts.ResolveKickIdAsync(broadcasterKey) : await _accounts.ResolveLoginAsync(broadcasterKey);
                if (resolved == null) return false;
                var ownerId = resolved.Account.Principal.UserId;

                using var scope = _scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<DecatronDbContext>();
                var ids = await db.PlayerQueueChannels.AsNoTracking().Where(c => c.ChannelOwnerId == ownerId)
                    .Select(c => new { c.TwitchRewardId, c.KickRewardId }).FirstOrDefaultAsync();
                var mine = platform == "kick" ? ids?.KickRewardId : ids?.TwitchRewardId;
                if (mine == null || mine != rewardId) return false;

                var chat = scope.ServiceProvider.GetRequiredService<PlayerQueueChatHandler>();
                var code = await chat.HandleRedemptionAsync(resolved.Account, ownerId, platform, userId, login, displayName ?? login, input ?? "", redemptionId, rewardId);
                if (code is not ("ok" or "duplicate"))
                {
                    var req = new JoinRequest(platform, userId, login, displayName ?? login, input, Source: "points", RedemptionId: redemptionId, RewardId: rewardId);
                    await _queue.RunAsync(ownerId, false, qc => PlayerQueueStore.RecordRejectedRedemptionAsync(qc.Db, ownerId, req, qc.Now));
                }
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[PlayerQueue] Error con el canje {Redemption} ({Platform})", redemptionId, platform);
                return false;
            }
        }

        // ── Cumplir o devolver (proceso en segundo plano, por tenant) ──

        /// <summary>Cumple o devuelve los canjes pendientes del tenant actual. Devuelve cuántos se resolvieron.</summary>
        public async Task<int> ProcessDueAsync(CancellationToken ct)
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<DecatronDbContext>();
            var due = await PlayerQueueStore.RedemptionsDueAsync(db, MaxTries, 100);
            if (due.Count == 0) return 0;
            var done = 0;
            var kick = scope.ServiceProvider.GetRequiredService<IKickApiService>();

            foreach (var owner in due.GroupBy(e => e.ChannelOwnerId))
            {
                var account = await _accounts.ResolveByUserIdAsync(owner.Key);

                foreach (var e in owner.Where(x => x.Platform == "twitch"))
                {
                    var broadcasterId = account?.TwitchId;
                    var status = broadcasterId == null || e.RedemptionRewardId == null ? 0
                        : await _twitch.UpdateRedemptionStatusAsync(broadcasterId, e.RedemptionRewardId, e.RedemptionId!, e.RedemptionState == RedemptionStates.Fulfill ? "FULFILLED" : "CANCELED");
                    // 404/400: el canje ya no está pendiente (lo resolvió el streamer a mano o la recompensa ya no existe): no insistir.
                    Settle(e, ok: status is >= 200 and < 300, final: status is 400 or 404 or 403);
                    if (status is >= 200 and < 300) done++;
                }

                var kickEntries = owner.Where(x => x.Platform == "kick").ToList();
                if (kickEntries.Count > 0)
                {
                    var member = account?.Members.FirstOrDefault(m => !string.IsNullOrEmpty(m.KickId));
                    var token = member == null ? null : await KickTokenAsync(db, member.UserId);
                    foreach (var batch in kickEntries.GroupBy(x => x.RedemptionState).SelectMany(g => g.Chunk(25).Select(c => (Accept: g.Key == RedemptionStates.Fulfill, Items: c))))
                    {
                        if (token == null) { foreach (var e in batch.Items) Settle(e, ok: false, final: false); continue; }
                        var (status, failed) = await kick.ResolveRedemptionsAsync(token, batch.Items.Select(x => x.RedemptionId!).ToList(), batch.Accept);
                        foreach (var e in batch.Items)
                        {
                            var ok = status is >= 200 and < 300 && (!failed.TryGetValue(e.RedemptionId!, out var why) || why == "NOT_PENDING");
                            var final = status is >= 200 and < 300 && failed.TryGetValue(e.RedemptionId!, out var why2) && why2 is "NOT_FOUND" or "NOT_OWNED";
                            Settle(e, ok, final);
                            if (ok) done++;
                        }
                    }
                }
            }
            await db.SaveChangesAsync(ct);
            return done;
        }

        /// <summary>Hecho → fulfilled/refunded. Falla definitiva o demasiados intentos → failed. Si no, se reintenta en la próxima vuelta.</summary>
        public static void Settle(PlayerQueueEntry e, bool ok, bool final)
        {
            e.UpdatedAt = DateTime.UtcNow;
            if (ok) { e.RedemptionState = e.RedemptionState == RedemptionStates.Fulfill ? RedemptionStates.Fulfilled : RedemptionStates.Refunded; return; }
            e.RedemptionTries++;
            if (final || e.RedemptionTries >= MaxTries) e.RedemptionState = RedemptionStates.Failed;
        }
    }
}
