using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Decatron.Core.Helpers;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.Accounts;
using Decatron.Services.Moderation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.PlayerQueue
{
    /// <summary>
    /// Comandos de la Cola de jugadores en el chat de Twitch y Kick (F2). Los nombres son de cada canal; CommandService pregunta aquí
    /// antes de los comandos propios. Devuelve false si el canal no usa la cola o el mensaje no es uno de sus comandos, para que siga su camino.
    /// Una sola cola por cuenta: la de la fila principal, aunque se escriba desde el chat de Kick.
    /// </summary>
    public sealed class PlayerQueueChatHandler
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly PlayerQueueService _queue;
        private readonly AccountChannelResolver _accounts;
        private readonly ILogger<PlayerQueueChatHandler> _logger;
        private readonly ConcurrentDictionary<long, DateTime> _lastList = new();

        public PlayerQueueChatHandler(IServiceScopeFactory scopes, PlayerQueueService queue, AccountChannelResolver accounts, ILogger<PlayerQueueChatHandler> logger)
        {
            _scopes = scopes; _queue = queue; _accounts = accounts; _logger = logger;
        }

        public async Task<bool> TryHandleAsync(CommandContext ctx, IMessageSender sender)
        {
            var parts = ctx.Message.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || !parts[0].StartsWith('!') || parts[0].Length < 2 || ctx.ChannelUserId is not long rowUserId) return false;

            try
            {
                var account = await _accounts.ResolveByUserIdAsync(rowUserId);
                var ownerId = account?.Principal.UserId ?? rowUserId;
                var cfg = await _queue.ChatConfigAsync(ownerId);
                if (cfg == null || !cfg.Map.TryGetValue(parts[0][1..].ToLowerInvariant(), out var action)) return false;

                using var scope = _scopes.CreateScope();
                var run = new Run(ctx, sender, scope.ServiceProvider, _queue, account, ownerId, cfg.Settings,
                    PlatformOf(ctx), parts[0].ToLowerInvariant(), parts.Length > 1 ? parts[1].Trim() : "");

                if (PlayerQueueChat.IsManage(action) && !await run.CanManageAsync())
                {
                    await run.ReplyAsync("no_permission");
                    return true;
                }

                switch (action)
                {
                    case QueueAction.Join: await JoinAsync(run, "command", null, null); break;
                    case QueueAction.Leave: await LeaveAsync(run); break;
                    case QueueAction.List: await ListAsync(run); break;
                    case QueueAction.Ready: await ReadyAsync(run); break;
                    case QueueAction.Open: await OpenCloseAsync(run, true); break;
                    case QueueAction.Close: await OpenCloseAsync(run, false); break;
                    case QueueAction.Next: await NextAsync(run); break;
                    case QueueAction.Remove: await RemoveAsync(run); break;
                    case QueueAction.Clear: await ClearAsync(run); break;
                    case QueueAction.Mode: await ModeAsync(run); break;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[PlayerQueue] Error con {Command} de {User} en {Channel}", parts[0], ctx.Username, ctx.Channel);
            }
            return true;
        }

        private static string PlatformOf(CommandContext ctx)
            => ctx.Metadata != null && ctx.Metadata.TryGetValue("platform", out var p) && string.Equals(p?.ToString(), "kick", StringComparison.OrdinalIgnoreCase) ? "kick" : "twitch";

        // ── Acciones ──

        /// <summary>
        /// Canje de la recompensa de la cola (lo llama PlayerQueueRewards): entra igual que con el comando, con lo que escribió
        /// la persona, y responde en el chat de esa plataforma. Devuelve el código de JoinAsync («ok» = entró).
        /// </summary>
        public async Task<string> HandleRedemptionAsync(AccountChannels account, long ownerId, string platform, string userId, string login,
            string displayName, string input, string redemptionId, string rewardId)
        {
            var cfg = await _queue.ChatConfigAsync(ownerId);
            if (cfg == null) return "off";
            var chatKey = platform == "kick"
                ? account.Members.FirstOrDefault(m => !string.IsNullOrEmpty(m.KickId))?.KickId
                : account.Members.FirstOrDefault(m => !string.IsNullOrEmpty(m.TwitchId))?.Login;
            if (chatKey == null) return "off";

            var rowUserId = account.Members.FirstOrDefault(m => platform == "kick" ? !string.IsNullOrEmpty(m.KickId) : !string.IsNullOrEmpty(m.TwitchId))?.UserId ?? ownerId;
            var ctx = new CommandContext(login, chatKey, "", userId)
            {
                ChannelUserId = rowUserId, ChannelTwitchId = account.TwitchId,
                Metadata = new Dictionary<string, object> { ["platform"] = platform },
            };
            using var scope = _scopes.CreateScope();
            var join = PlayerQueueChat.Display(cfg.Settings.Commands.Join);
            var run = new Run(ctx, scope.ServiceProvider.GetRequiredService<IMessageSender>(), scope.ServiceProvider, _queue, account, ownerId, cfg.Settings,
                platform, join == "" ? "!unirse" : join, input.Trim());
            return await JoinAsync(run, "points", redemptionId, rewardId);
        }

        /// <summary>
        /// Avisos de los procesos automáticos (F4: fin de partida de LoL, plazo de !listo vencido). No hay comando de origen:
        /// el aviso general va a todos los chats vinculados si el ajuste lo pide, y si no al chat principal (Twitch si está vinculado).
        /// Lo personal (te toca, perdiste el turno) va al chat de la plataforma de cada persona.
        /// </summary>
        public async Task AnnounceSystemAsync(long ownerId, string? generalKey, Dictionary<string, string>? generalVars,
            IReadOnlyList<(string Key, PlayerQueueEntry Entry)> personal, List<PlayerQueueEntry> called)
        {
            if (generalKey == null && personal.Count == 0 && called.Count == 0) return;
            var cfg = await _queue.ChatConfigAsync(ownerId);
            if (cfg == null) return;
            var account = await _accounts.ResolveByUserIdAsync(ownerId);
            if (account == null) return;
            var twitch = account.Members.FirstOrDefault(m => !string.IsNullOrEmpty(m.TwitchId));
            var kick = account.Members.FirstOrDefault(m => !string.IsNullOrEmpty(m.KickId));
            var (platform, chatKey, rowUserId) = twitch != null ? ("twitch", twitch.Login, twitch.UserId) : kick != null ? ("kick", kick.KickId!, kick.UserId) : (null, null, 0L);
            if (platform == null || string.IsNullOrEmpty(chatKey)) return;

            var ctx = new CommandContext("", chatKey, "", "")
            {
                ChannelUserId = rowUserId, ChannelTwitchId = account.TwitchId,
                Metadata = new Dictionary<string, object> { ["platform"] = platform },
            };
            using var scope = _scopes.CreateScope();
            var run = new Run(ctx, scope.ServiceProvider.GetRequiredService<IMessageSender>(), scope.ServiceProvider, _queue, account, ownerId, cfg.Settings,
                platform, "", "");
            try
            {
                if (generalKey != null) await run.AnnounceAsync(generalKey, generalVars);
                foreach (var (key, e) in personal)
                    await run.SendToPlatformAsync(e.Platform, key, new Dictionary<string, string> { ["user"] = e.DisplayName });
                await AnnounceCalledAsync(run, called);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[PlayerQueue] No se pudo avisar en el chat de {Owner}", ownerId);
            }
        }

        /// <summary>Entrar a la cola por comando o por canje. Devuelve el código del resultado.</summary>
        private async Task<string> JoinAsync(Run run, string source, string? redemptionId, string? rewardId)
        {
            var s = run.Settings;
            // El rol mínimo es para el comando; quien canjea puntos ya pagó por entrar.
            if (source == "command" && !PlayerQueueChat.Reaches(PlayerQueueChat.RoleLevel(run.Ctx), s.JoinRole) && !await run.HasControlTotalAsync())
            {
                await run.ReplyAsync("role_required");
                return "role_required";
            }
            // Con la entrada solo por puntos, el comando igual sirve a quien ya está (ver su puesto, cambiar rol o cuenta):
            // JoinAsync atiende primero a quien ya está y recién después responde «command_disabled».
            var follower = !s.FollowersOnly || await run.IsFollowerAsync();
            var req = new JoinRequest(run.Platform, run.Ctx.UserId, run.Ctx.Username, run.Ctx.Username, run.Args,
                follower, run.Ctx.IsSubscriber || run.Ctx.IsVip, source, redemptionId, rewardId);

            var outcome = await _queue.RunAsync(run.OwnerId, false, async qc =>
            {
                var r = await PlayerQueueStore.JoinAsync(qc.Db, qc.Channel, qc.Settings, qc.Limits, req, qc.Now);
                var mode = await PlayerQueueStore.ActiveModeAsync(qc.Db, qc.Channel);
                var waiting = (await PlayerQueueStore.SnapshotAsync(qc.Db, qc.Channel)).Waiting.Count;
                return (r, mode, waiting, Math.Min(qc.Settings.MaxSize, qc.Limits.MaxQueueSize));
            });
            if (outcome.r == null) return "off";
            var (res, mode, total, max) = outcome;
            if (res.Code == "duplicate") return res.Code;

            var vars = new Dictionary<string, string>
            {
                ["position"] = res.Position.ToString(), ["total"] = total.ToString(), ["max"] = max.ToString(),
                ["matches"] = res.WaitMatchesLeft.ToString(), ["mode"] = mode?.Name ?? "",
                ["roles"] = string.Join(", ", PlayerQueueStore.RolesOf(mode)),
                ["role"] = res.Role ?? "",
            };
            switch (res.Code)
            {
                case "ok":
                case "updated":
                case "already":
                    if (res.Entry is { } e && QueueStatus.InGroup(e.Status))
                    {
                        if (res.Code == "ok") await AnnounceCalledAsync(run, new List<PlayerQueueEntry> { e });
                        else await run.ReplyAsync("in_group", vars);
                    }
                    else await run.ReplyAsync(res.Code switch { "ok" => "joined", "updated" => "updated", _ => "position" }, vars);
                    break;
                case "invalid_game_account":
                    await run.ReplyAsync(mode?.Game == PlayerQueueRules.GameLol ? "invalid_riot_id" : "need_game_account", vars);
                    break;
                case "need_game_account":
                    await run.ReplyAsync(mode?.Game == PlayerQueueRules.GameLol ? "need_riot_id" : "need_game_account", vars);
                    break;
                case "need_role_and_account":
                    await run.ReplyAsync(mode?.Game == PlayerQueueRules.GameLol ? "need_riot_id_role" : "need_game_account_role", vars);
                    break;
                case "command_disabled":
                    await run.ReplyAsync("points_only", vars);
                    break;
                default:
                    // closed, full, wait, followers_only, need_role, invalid_role, no_mode, points_disabled
                    await run.ReplyAsync(res.Code == "points_disabled" ? "closed" : res.Code, vars);
                    break;
            }
            if (source == "points" && res.Code != "ok") await run.ReplyAsync("points_refunded", vars);
            return res.Code;
        }

        private async Task LeaveAsync(Run run)
        {
            var r = await _queue.RunAsync(run.OwnerId, false, qc => PlayerQueueStore.LeaveAsync(qc.Db, qc.Channel, qc.Settings, run.Platform, run.Ctx.UserId, qc.Now));
            if (r.Code == null) return;
            await run.ReplyAsync(r.Code == "ok" ? "left" : "not_in_queue");
            await AnnounceCalledAsync(run, r.Called);
        }

        private async Task ListAsync(Run run)
        {
            var now = DateTime.UtcNow;
            if (_lastList.TryGetValue(run.OwnerId, out var last) && (now - last).TotalSeconds < run.Settings.ListCooldownSeconds) return;
            _lastList[run.OwnerId] = now;

            var snap = await _queue.RunAsync(run.OwnerId, false, qc => PlayerQueueStore.SnapshotAsync(qc.Db, qc.Channel), notify: false);
            if (snap == null) return;
            if (snap.Group.Count == 0 && snap.Waiting.Count == 0) { await run.ReplyAsync("list_empty", new() { ["mode"] = snap.Mode?.Name ?? "" }); return; }
            var more = await run.TemplateAsync("list_more");
            await run.ReplyAsync("list", new()
            {
                ["mode"] = snap.Mode?.Name ?? "",
                ["group"] = snap.Group.Count == 0 ? "—" : string.Join(", ", snap.Group.Select(PlayerQueueChat.Name)),
                ["waiting"] = snap.Waiting.Count == 0 ? "—" : PlayerQueueChat.FormatWaiting(snap.Waiting, run.Settings.ListMaxNames, more),
                ["total"] = snap.Waiting.Count.ToString(),
                ["slots"] = (snap.Mode?.Slots ?? 0).ToString(),
            });
        }

        private async Task ReadyAsync(Run run)
        {
            var r = await _queue.RunAsync(run.OwnerId, false, qc => PlayerQueueStore.ReadyAsync(qc.Db, qc.Channel, run.Platform, run.Ctx.UserId, qc.Now));
            if (r.Code == null) return;
            await run.ReplyAsync(r.Code == "ok" ? "ready_ok" : "not_called");
        }

        private async Task OpenCloseAsync(Run run, bool open)
        {
            var r = await _queue.RunAsync(run.OwnerId, false, async qc =>
            {
                var was = qc.Channel.IsOpen;
                if (open) await PlayerQueueStore.OpenAsync(qc.Db, qc.Channel, qc.Now);
                else await PlayerQueueStore.CloseAsync(qc.Db, qc.Channel, qc.Now);
                return (ok: true, was, mode: await PlayerQueueStore.ActiveModeAsync(qc.Db, qc.Channel));
            });
            if (!r.ok) return;
            var vars = new Dictionary<string, string> { ["mode"] = r.mode?.Name ?? "", ["slots"] = (r.mode?.Slots ?? 0).ToString() };
            if (r.was == open) await run.ReplyAsync(open ? "already_open" : "already_closed", vars);
            else
            {
                await run.AnnounceAsync(open ? "opened" : "closed_now", vars);
                // Pausar o reanudar la recompensa de puntos (si el canal la usa); no frena el aviso.
                _ = run.Services.GetRequiredService<PlayerQueueRewards>().OnOpenChangedAsync(run.OwnerId);
            }
        }

        private async Task NextAsync(Run run)
        {
            var r = await _queue.RunAsync(run.OwnerId, false, qc => PlayerQueueStore.MatchFinishedAsync(qc.Db, qc.Channel, qc.Settings, qc.Now));
            if (r == null) return;
            await run.ReplyAsync(r.Finished.Count == 0 ? "next_none" : "next_done", new() { ["finished"] = string.Join(", ", r.Finished.Select(e => e.DisplayName)) });
            await AnnounceCalledAsync(run, r.Called);
        }

        private async Task RemoveAsync(Run run)
        {
            var target = run.Args.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.TrimStart('@');
            if (string.IsNullOrEmpty(target)) { await run.ReplyAsync("remove_usage"); return; }
            var r = await _queue.RunAsync(run.OwnerId, false, qc => PlayerQueueStore.RemoveByLoginAsync(qc.Db, qc.Channel, qc.Settings, target, qc.Now));
            if (r.Code == null) return;
            await run.ReplyAsync(r.Code == "ok" ? "removed" : "remove_not_found", new() { ["target"] = r.Entry?.DisplayName ?? target });
            await AnnounceCalledAsync(run, r.Called);
        }

        private async Task ClearAsync(Run run)
        {
            var count = await _queue.RunAsync(run.OwnerId, false, qc => PlayerQueueStore.ClearAsync(qc.Db, qc.Channel, qc.Now));
            await run.AnnounceAsync("cleared", new() { ["count"] = count.ToString() });
        }

        private async Task ModeAsync(Run run)
        {
            var r = await _queue.RunAsync(run.OwnerId, false, async qc =>
            {
                var modes = await PlayerQueueStore.ModesAsync(qc.Db, run.OwnerId);
                var list = string.Join(", ", modes.Select(m => m.Name));
                if (run.Args == "") return ("usage", (PlayerQueueMode?)null, list, new List<PlayerQueueEntry>());
                var wanted = Simplify(run.Args);
                var mode = modes.FirstOrDefault(m => Simplify(m.Name) == wanted || (m.TemplateKey != null && m.TemplateKey == wanted));
                if (mode == null) return ("not_found", null, list, new List<PlayerQueueEntry>());
                var (_, called) = await PlayerQueueStore.SetModeAsync(qc.Db, qc.Channel, qc.Settings, mode.Id, qc.Now);
                return ("ok", mode, list, called);
            });
            if (r.Item1 == null) return;
            var vars = new Dictionary<string, string> { ["modes"] = r.Item3, ["arg"] = run.Args, ["mode"] = r.Item2?.Name ?? "", ["slots"] = (r.Item2?.Slots ?? 0).ToString() };
            switch (r.Item1)
            {
                case "usage": await run.ReplyAsync("mode_usage", vars); break;
                case "not_found": await run.ReplyAsync("mode_not_found", vars); break;
                default:
                    await run.AnnounceAsync("mode_set", vars);
                    await AnnounceCalledAsync(run, r.Item4);
                    break;
            }
        }

        /// <summary>«SoloQ / Dúo» → «soloqduo»: sin espacios, barras ni tildes. !modo acepta el nombre así simplificado o la clave de la plantilla (soloq, flex, aram...).</summary>
        public static string Simplify(string s)
        {
            var norm = s.Normalize(System.Text.NormalizationForm.FormD);
            var chars = norm.Where(c => char.IsLetterOrDigit(c) && System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark);
            return new string(chars.ToArray()).ToLowerInvariant();
        }

        /// <summary>Avisa a quienes les toca, cada uno en el chat de su plataforma (uno solo o todos juntos).</summary>
        private static async Task AnnounceCalledAsync(Run run, List<PlayerQueueEntry> called)
        {
            if (called.Count == 0) return;
            var ready = PlayerQueueChat.Display(run.Settings.Commands.Ready);
            foreach (var group in called.GroupBy(e => e.Platform))
            {
                var list = group.ToList();
                var direct = list.All(e => e.Status == QueueStatus.Playing);
                var vars = new Dictionary<string, string>
                {
                    ["user"] = list[0].DisplayName,
                    ["users"] = string.Join(", ", list.Select(e => "@" + e.DisplayName)),
                    ["minutes"] = run.Settings.ReadyTimeoutMinutes.ToString(),
                    ["ready"] = ready,
                };
                var key = list.Count == 1 ? (direct ? "called_direct" : "called") : (direct ? "called_group_direct" : "called_group");
                await run.SendToPlatformAsync(group.Key, key, vars);
            }
        }

        // ── Contexto de un comando ──

        private sealed class Run
        {
            public CommandContext Ctx { get; }
            public IMessageSender Sender { get; }
            public IServiceProvider Services { get; }
            public PlayerQueueService Queue { get; }
            public AccountChannels? Account { get; }
            public long OwnerId { get; }
            public PlayerQueueSettings Settings { get; }
            public string Platform { get; }
            public string CommandName { get; }
            public string Args { get; }
            private bool? _controlTotal;
            private string? _lang;

            public Run(CommandContext ctx, IMessageSender sender, IServiceProvider services, PlayerQueueService queue, AccountChannels? account,
                long ownerId, PlayerQueueSettings settings, string platform, string commandName, string args)
            {
                Ctx = ctx; Sender = sender; Services = services; Queue = queue; Account = account; OwnerId = ownerId;
                Settings = settings; Platform = platform; CommandName = commandName; Args = args;
            }

            public async Task<bool> HasControlTotalAsync()
            {
                if (_controlTotal != null) return _controlTotal.Value;
                var channel = await Services.GetRequiredService<ChatModeratorFactory>().ResolveAsync(Ctx.Channel);
                _controlTotal = channel != null && await ModerationPermissions.HasControlTotalAsync(Services, channel, Ctx.UserId);
                return _controlTotal.Value;
            }

            /// <summary>Rol de manejo (por defecto moderador; Lead Moderator y streamer también) o control total del panel.</summary>
            public async Task<bool> CanManageAsync()
                => PlayerQueueChat.Reaches(PlayerQueueChat.RoleLevel(Ctx), Settings.ManageRole) || await HasControlTotalAsync();

            /// <summary>
            /// Twitch: la lista de seguidores guardada y, si no aparece, la API de Twitch (si no se puede saber, deja entrar).
            /// Kick: no hay API; según el ajuste entra cualquiera o solo quien Decatron vio seguir el canal.
            /// </summary>
            public async Task<bool> IsFollowerAsync()
            {
                if (Ctx.IsBroadcaster || Ctx.IsModerator) return true;
                var db = Services.GetRequiredService<DecatronDbContext>();
                if (Platform == "kick")
                {
                    if (Settings.KickFollowersMode != "known") return true;
                    var kickId = Account?.KickId;
                    return kickId != null && await db.ChannelFollowers.AnyAsync(f => f.Platform == FollowerPlatforms.Kick && f.BroadcasterId == kickId && f.UserId == Ctx.UserId && f.IsFollowing == 0);
                }
                var twitchId = Account?.TwitchId ?? Ctx.ChannelTwitchId;
                if (twitchId == null) return true;
                if (await db.ChannelFollowers.AnyAsync(f => f.Platform == FollowerPlatforms.Twitch && f.BroadcasterId == twitchId && f.UserId == Ctx.UserId && f.IsFollowing == 0)) return true;
                var live = await Services.GetRequiredService<TwitchApiService>().IsFollowerAsync(twitchId, Ctx.UserId);
                return live ?? true;
            }

            private async Task<string> LangAsync()
            {
                if (_lang != null) return _lang;
                var pref = await Services.GetRequiredService<DecatronDbContext>().Users.AsNoTracking().Where(u => u.Id == OwnerId).Select(u => u.PreferredLanguage).FirstOrDefaultAsync();
                _lang = pref != null && pref.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "en" : "es";
                return _lang;
            }

            /// <summary>Lo que editó el streamer; si no, el texto por defecto en el idioma del canal.</summary>
            public async Task<string> TemplateAsync(string key)
            {
                if (Settings.Messages.TryGetValue(key, out var custom)) return custom;
                return Services.GetRequiredService<ICommandMessagesService>().GetMessage("playerqueue", key, await LangAsync());
            }

            private Dictionary<string, string> BaseVars(Dictionary<string, string>? vars)
            {
                vars ??= new();
                vars.TryAdd("user", Ctx.Username);
                vars.TryAdd("command", CommandName);
                var c = Settings.Commands;
                vars.TryAdd("join", PlayerQueueChat.Display(c.Join));
                vars.TryAdd("leave", PlayerQueueChat.Display(c.Leave));
                vars.TryAdd("ready", PlayerQueueChat.Display(c.Ready));
                vars.TryAdd("list_cmd", PlayerQueueChat.Display(c.List));
                return vars;
            }

            /// <summary>Responde en el chat donde se escribió el comando.</summary>
            public async Task ReplyAsync(string key, Dictionary<string, string>? vars = null)
            {
                var text = PlayerQueueChat.Render(await TemplateAsync(key), BaseVars(vars));
                if (text != "") await Sender.SendMessageAsync(Ctx.Channel, text);
            }

            /// <summary>Aviso general (abrir, cerrar, vaciar, modo): en todos los chats vinculados o solo en este, según el ajuste.</summary>
            public async Task AnnounceAsync(string key, Dictionary<string, string>? vars = null)
            {
                if (!Settings.AnnounceAllPlatforms || Account == null) { await ReplyAsync(key, vars); return; }
                var text = PlayerQueueChat.Render(await TemplateAsync(key), BaseVars(vars));
                if (text == "") return;
                foreach (var target in ChatTargets()) await Sender.SendMessageAsync(target, text);
            }

            /// <summary>Manda un mensaje al chat de una plataforma de la cuenta (a quien le toca puede estar en el otro chat).</summary>
            public async Task SendToPlatformAsync(string platform, string key, Dictionary<string, string> vars)
            {
                var text = PlayerQueueChat.Render(await TemplateAsync(key), BaseVars(vars));
                if (text == "") return;
                var target = platform == Platform ? Ctx.Channel : ChatTarget(platform);
                if (target != null) await Sender.SendMessageAsync(target, text);
            }

            private string? ChatTarget(string platform) => platform == "kick"
                ? Account?.Members.FirstOrDefault(m => !string.IsNullOrEmpty(m.KickId))?.KickId
                : Account?.Members.FirstOrDefault(m => !string.IsNullOrEmpty(m.TwitchId))?.Login;

            private IEnumerable<string> ChatTargets()
            {
                // El chat de donde vino el comando con su clave tal cual; el otro con la suya.
                yield return Ctx.Channel;
                var other = ChatTarget(Platform == "kick" ? "twitch" : "kick");
                if (other != null) yield return other;
            }
        }
    }
}
