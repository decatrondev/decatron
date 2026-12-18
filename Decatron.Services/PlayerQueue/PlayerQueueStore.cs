using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Decatron.Core.Models;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Services.PlayerQueue
{
    public sealed record JoinRequest(
        string Platform, string PlatformUserId, string Login, string DisplayName, string? Args,
        bool IsFollower = true, bool IsSubOrVip = false, string Source = "command", string? RedemptionId = null, string? RewardId = null);

    /// <summary>
    /// Code: ok | updated | already | duplicate (ese canje ya se procesó) | closed | command_disabled | points_disabled | followers_only | full | wait |
    /// need_game_account | invalid_game_account | need_role | need_role_and_account | invalid_role | no_mode.
    /// Position: puesto en la fila (1 = el próximo); 0 si ya está en el grupo que juega.
    /// </summary>
    public sealed record JoinResult(string Code, PlayerQueueEntry? Entry = null, int Position = 0, int WaitMatchesLeft = 0, string? Role = null);

    /// <summary>Lo que pasó al terminar una partida: quiénes dejaron el grupo y a quiénes se llamó.</summary>
    public sealed record AdvanceResult(List<PlayerQueueEntry> Finished, List<PlayerQueueEntry> Called);

    public sealed record QueueSnapshot(PlayerQueueChannel Channel, PlayerQueueMode? Mode, List<PlayerQueueEntry> Group, List<PlayerQueueEntry> Waiting, List<string> MissingRoles);

    public sealed record ModeInput(string Name, short Slots, bool UsesRoles, List<string>? Roles, bool AsksGameAccount, string Game = PlayerQueueRules.GameOther);

    /// <summary>
    /// Operaciones de la Cola de jugadores sobre la base. Todas reciben la hora (pruebas deterministas) y guardan al final.
    /// No bloquean: quien las llama (servicio de F2) serializa por canal.
    /// </summary>
    public static class PlayerQueueStore
    {
        private static List<string> ReadList(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return new();
            try { return JsonSerializer.Deserialize<List<string>>(json) ?? new(); } catch (JsonException) { return new(); }
        }

        private static string WriteList(IEnumerable<string> list) => JsonSerializer.Serialize(list.ToList());

        public static List<string> RolesOf(PlayerQueueMode? m) => m == null ? new() : ReadList(m.Roles);
        public static List<string> MissingOf(PlayerQueueChannel c) => ReadList(c.MissingRoles);

        // ── Canal y modos ──

        /// <summary>La cola del canal; la primera vez la crea con las plantillas de LoL y SoloQ/Dúo como modo activo.</summary>
        public static async Task<PlayerQueueChannel> GetOrCreateChannelAsync(DecatronDbContext db, long ownerId, DateTime now)
        {
            var ch = await db.PlayerQueueChannels.FirstOrDefaultAsync(c => c.ChannelOwnerId == ownerId);
            if (ch != null) return ch;

            ch = new PlayerQueueChannel { ChannelOwnerId = ownerId, CreatedAt = now, UpdatedAt = now };
            db.PlayerQueueChannels.Add(ch);
            short order = 0;
            var modes = PlayerQueueRules.LolTemplates.Select(t => new PlayerQueueMode
            {
                ChannelOwnerId = ownerId, Game = PlayerQueueRules.GameLol, TemplateKey = t.Key, Name = t.Name, Slots = t.Slots,
                UsesRoles = t.UsesRoles, Roles = WriteList(t.UsesRoles ? PlayerQueueRules.LolRoles : Array.Empty<string>()),
                AsksGameAccount = t.AsksGameAccount, SortOrder = order++, CreatedAt = now, UpdatedAt = now,
            }).ToList();
            db.PlayerQueueModes.AddRange(modes);
            await db.SaveChangesAsync();
            ch.ActiveModeId = modes[0].Id;
            await db.SaveChangesAsync();
            return ch;
        }

        public static Task<List<PlayerQueueMode>> ModesAsync(DecatronDbContext db, long ownerId)
            => db.PlayerQueueModes.Where(m => m.ChannelOwnerId == ownerId).OrderBy(m => m.SortOrder).ThenBy(m => m.Id).ToListAsync();

        public static async Task<PlayerQueueMode?> ActiveModeAsync(DecatronDbContext db, PlayerQueueChannel ch)
            => ch.ActiveModeId == null ? null : await db.PlayerQueueModes.FirstOrDefaultAsync(m => m.Id == ch.ActiveModeId && m.ChannelOwnerId == ch.ChannelOwnerId);

        private static string? ValidateMode(ModeInput input)
        {
            var name = (input.Name ?? "").Trim();
            if (name.Length is < 1 or > PlayerQueueRules.MaxNameLength) return "invalid_name";
            if (input.Slots < 1 || input.Slots > PlayerQueueRules.MaxModeSlots) return "invalid_slots";
            if (input.UsesRoles && PlayerQueueRules.CleanRoles(input.Roles).Count == 0) return "need_roles";
            return null;
        }

        /// <summary>Code: ok | limit | invalid_name | invalid_slots | need_roles.</summary>
        public static async Task<(string Code, PlayerQueueMode? Mode)> CreateModeAsync(DecatronDbContext db, long ownerId, ModeInput input, PlayerQueueTierLimits limits, DateTime now)
        {
            var err = ValidateMode(input);
            if (err != null) return (err, null);
            var custom = await db.PlayerQueueModes.CountAsync(m => m.ChannelOwnerId == ownerId && m.TemplateKey == null);
            if (custom >= limits.MaxCustomModes) return ("limit", null);
            var maxOrder = await db.PlayerQueueModes.Where(m => m.ChannelOwnerId == ownerId).MaxAsync(m => (short?)m.SortOrder) ?? 0;
            var mode = new PlayerQueueMode
            {
                ChannelOwnerId = ownerId, Game = input.Game == PlayerQueueRules.GameLol ? PlayerQueueRules.GameLol : PlayerQueueRules.GameOther,
                Name = input.Name.Trim(), Slots = input.Slots, UsesRoles = input.UsesRoles,
                Roles = WriteList(input.UsesRoles ? PlayerQueueRules.CleanRoles(input.Roles) : new List<string>()),
                AsksGameAccount = input.AsksGameAccount, SortOrder = (short)(maxOrder + 1), CreatedAt = now, UpdatedAt = now,
            };
            db.PlayerQueueModes.Add(mode);
            await db.SaveChangesAsync();
            return ("ok", mode);
        }

        /// <summary>Editar un modo (también las plantillas). Code: ok | not_found | invalid_name | invalid_slots | need_roles.</summary>
        public static async Task<string> UpdateModeAsync(DecatronDbContext db, long ownerId, long modeId, ModeInput input, DateTime now)
        {
            var mode = await db.PlayerQueueModes.FirstOrDefaultAsync(m => m.Id == modeId && m.ChannelOwnerId == ownerId);
            if (mode == null) return "not_found";
            var err = ValidateMode(input);
            if (err != null) return err;
            mode.Name = input.Name.Trim();
            mode.Slots = input.Slots;
            mode.UsesRoles = input.UsesRoles;
            if (input.UsesRoles) mode.Roles = WriteList(PlayerQueueRules.CleanRoles(input.Roles));
            mode.AsksGameAccount = input.AsksGameAccount;
            if (mode.TemplateKey == null) mode.Game = input.Game == PlayerQueueRules.GameLol ? PlayerQueueRules.GameLol : PlayerQueueRules.GameOther;
            mode.UpdatedAt = now;
            await db.SaveChangesAsync();
            return "ok";
        }

        /// <summary>Solo modos propios. Si era el activo, pasa a ser activo el primero de la lista. Code: ok | not_found | template.</summary>
        public static async Task<string> DeleteModeAsync(DecatronDbContext db, PlayerQueueChannel ch, long modeId, DateTime now)
        {
            var mode = await db.PlayerQueueModes.FirstOrDefaultAsync(m => m.Id == modeId && m.ChannelOwnerId == ch.ChannelOwnerId);
            if (mode == null) return "not_found";
            if (mode.TemplateKey != null) return "template";
            db.PlayerQueueModes.Remove(mode);
            if (ch.ActiveModeId == modeId)
            {
                ch.ActiveModeId = await db.PlayerQueueModes.Where(m => m.ChannelOwnerId == ch.ChannelOwnerId && m.Id != modeId)
                    .OrderBy(m => m.SortOrder).ThenBy(m => m.Id).Select(m => (long?)m.Id).FirstOrDefaultAsync();
                ch.MissingRoles = "[]";
            }
            ch.UpdatedAt = now;
            await db.SaveChangesAsync();
            return "ok";
        }

        /// <summary>Cambiar el modo activo en pleno directo. Nadie sale del grupo; si hay más cupos se llama a más gente.</summary>
        public static async Task<(string Code, List<PlayerQueueEntry> Called)> SetModeAsync(DecatronDbContext db, PlayerQueueChannel ch, PlayerQueueSettings s, long modeId, DateTime now)
        {
            var mode = await db.PlayerQueueModes.FirstOrDefaultAsync(m => m.Id == modeId && m.ChannelOwnerId == ch.ChannelOwnerId);
            if (mode == null) return ("not_found", new());
            ch.ActiveModeId = mode.Id;
            ch.MissingRoles = "[]";
            ch.UpdatedAt = now;
            var called = await FillAsync(db, ch, s, mode, now);
            await db.SaveChangesAsync();
            return ("ok", called);
        }

        /// <summary>Roles que el streamer marca como faltantes (solo los del modo activo).</summary>
        public static async Task<List<PlayerQueueEntry>> SetMissingRolesAsync(DecatronDbContext db, PlayerQueueChannel ch, PlayerQueueSettings s, IEnumerable<string> roles, DateTime now)
        {
            var mode = await ActiveModeAsync(db, ch);
            var modeRoles = RolesOf(mode);
            var clean = roles.Select(r => PlayerQueueRules.NormalizeRole(r, mode?.Game ?? PlayerQueueRules.GameOther, modeRoles))
                .Where(r => r != null).Select(r => r!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            ch.MissingRoles = WriteList(clean);
            ch.UpdatedAt = now;
            var called = mode == null ? new List<PlayerQueueEntry>() : await FillAsync(db, ch, s, mode, now);
            await db.SaveChangesAsync();
            return called;
        }

        // ── Abrir / cerrar ──

        public static async Task OpenAsync(DecatronDbContext db, PlayerQueueChannel ch, DateTime now)
        {
            if (!ch.IsOpen) { ch.IsOpen = true; ch.OpenedAt = now; }
            ch.UpdatedAt = now;
            await db.SaveChangesAsync();
        }

        /// <summary>Cerrar no vacía: quien está sigue en su lugar, solo que nadie más puede entrar.</summary>
        public static async Task CloseAsync(DecatronDbContext db, PlayerQueueChannel ch, DateTime now)
        {
            ch.IsOpen = false;
            ch.UpdatedAt = now;
            await db.SaveChangesAsync();
        }

        // ── Lectura ──

        private static Task<List<PlayerQueueEntry>> ActiveEntriesAsync(DecatronDbContext db, long ownerId)
            => db.PlayerQueueEntries.Where(e => e.ChannelOwnerId == ownerId && QueueStatus.Active.Contains(e.Status)).ToListAsync();

        public static async Task<QueueSnapshot> SnapshotAsync(DecatronDbContext db, PlayerQueueChannel ch)
        {
            var mode = await ActiveModeAsync(db, ch);
            var active = await ActiveEntriesAsync(db, ch.ChannelOwnerId);
            var group = active.Where(e => QueueStatus.InGroup(e.Status)).OrderBy(e => e.CalledAt).ThenBy(e => e.Id).ToList();
            return new QueueSnapshot(ch, mode, group, PlayerQueueRules.Ordered(active), MissingOf(ch));
        }

        public static Task<PlayerQueueEntry?> FindActiveAsync(DecatronDbContext db, long ownerId, string platform, string platformUserId)
            => db.PlayerQueueEntries.FirstOrDefaultAsync(e => e.ChannelOwnerId == ownerId && e.Platform == platform
                && e.PlatformUserId == platformUserId && QueueStatus.Active.Contains(e.Status));

        /// <summary>Puesto en la fila (1 = el próximo). 0 = está en el grupo. -1 = no está.</summary>
        public static async Task<int> PositionAsync(DecatronDbContext db, long ownerId, string platform, string platformUserId)
        {
            var active = await ActiveEntriesAsync(db, ownerId);
            var me = active.FirstOrDefault(e => e.Platform == platform && e.PlatformUserId == platformUserId);
            if (me == null) return -1;
            if (QueueStatus.InGroup(me.Status)) return 0;
            return PlayerQueueRules.Ordered(active).FindIndex(e => e.Id == me.Id) + 1;
        }

        /// <summary>Partidas jugadas por espectador desde una fecha (por ejemplo, el inicio del stream). Clave: plataforma:id.</summary>
        public static async Task<Dictionary<string, int>> PlaysSinceAsync(DecatronDbContext db, long ownerId, DateTime since)
            => (await db.PlayerQueuePlays.Where(p => p.ChannelOwnerId == ownerId && p.PlayedAt >= since)
                    .GroupBy(p => new { p.Platform, p.PlatformUserId }).Select(g => new { g.Key.Platform, g.Key.PlatformUserId, N = g.Count() }).ToListAsync())
               .ToDictionary(x => $"{x.Platform}:{x.PlatformUserId}", x => x.N);

        /// <summary>Borra el historial más viejo que lo que permite el plan.</summary>
        public static async Task<int> PurgePlaysAsync(DecatronDbContext db, long ownerId, PlayerQueueTierLimits limits, DateTime now)
        {
            if (limits.UnlimitedHistory) return 0;
            var cutoff = now.AddDays(-limits.HistoryDays);
            return await db.PlayerQueuePlays.Where(p => p.ChannelOwnerId == ownerId && p.PlayedAt < cutoff).ExecuteDeleteAsync();
        }

        // ── Entrar / salir ──

        public static async Task<JoinResult> JoinAsync(DecatronDbContext db, PlayerQueueChannel ch, PlayerQueueSettings s, PlayerQueueTierLimits limits, JoinRequest req, DateTime now)
        {
            // El mismo canje puede llegar dos veces (Twitch y Kick reintentan): si ya se procesó, no se toca nada.
            if (req.RedemptionId != null)
            {
                var seen = await db.PlayerQueueEntries.FirstOrDefaultAsync(e => e.ChannelOwnerId == ch.ChannelOwnerId && e.Platform == req.Platform && e.RedemptionId == req.RedemptionId);
                if (seen != null) return new JoinResult("duplicate", seen);
            }

            var mode = await ActiveModeAsync(db, ch);
            if (mode == null) return new JoinResult("no_mode");

            var roles = RolesOf(mode);
            var args = PlayerQueueRules.ParseJoinArgs(req.Args, mode.Game, roles, mode.UsesRoles);
            if (args.UnknownWord != null) return new JoinResult(mode.UsesRoles ? "invalid_role" : "invalid_game_account");

            string? account = null;
            if (args.GameAccount != null)
            {
                if (mode.Game == PlayerQueueRules.GameLol)
                {
                    if (!PlayerQueueRules.IsValidRiotId(args.GameAccount)) return new JoinResult("invalid_game_account");
                    account = PlayerQueueRules.CleanRiotId(args.GameAccount);
                }
                else account = args.GameAccount.Trim();
            }

            // Ya está: puede cambiar su rol o su cuenta sin perder el lugar.
            var existing = await FindActiveAsync(db, ch.ChannelOwnerId, req.Platform, req.PlatformUserId);
            if (existing != null)
            {
                var changed = false;
                if (args.Role != null && args.Role != existing.Role) { existing.Role = args.Role; changed = true; }
                if (account != null && account != existing.GameAccount) { existing.GameAccount = account; changed = true; await SaveProfileAsync(db, ch.ChannelOwnerId, req, mode.Game, account, now); }
                if (changed) { existing.UpdatedAt = now; await db.SaveChangesAsync(); }
                return new JoinResult(changed ? "updated" : "already", existing, await PositionAsync(db, ch.ChannelOwnerId, req.Platform, req.PlatformUserId));
            }

            if (!ch.IsOpen) return new JoinResult("closed");
            if (req.Source == "command" && !s.CommandEnabled) return new JoinResult("command_disabled");
            if (req.Source == "points" && !s.PointsEnabled) return new JoinResult("points_disabled");
            if (s.FollowersOnly && !req.IsFollower) return new JoinResult("followers_only");

            var lastMatch = await db.PlayerQueuePlays.Where(p => p.ChannelOwnerId == ch.ChannelOwnerId && p.Platform == req.Platform && p.PlatformUserId == req.PlatformUserId)
                .MaxAsync(p => (int?)p.MatchNumber);
            var wait = PlayerQueueRules.WaitMatchesLeft(ch.MatchCounter, lastMatch, s);
            if (wait > 0) return new JoinResult("wait", WaitMatchesLeft: wait);

            var active = await ActiveEntriesAsync(db, ch.ChannelOwnerId);
            var ordered = PlayerQueueRules.Ordered(active);
            var max = Math.Min(s.MaxSize, limits.MaxQueueSize);
            if (ordered.Count >= max) return new JoinResult("full");

            // Si faltan el rol y la cuenta, se piden juntos en un solo mensaje (no de a uno).
            var needRole = mode.UsesRoles && s.RoleRequired && args.Role == null;
            if (account == null && mode.AsksGameAccount)
            {
                account = await db.PlayerQueueProfiles.Where(p => p.ChannelOwnerId == ch.ChannelOwnerId && p.Platform == req.Platform
                    && p.PlatformUserId == req.PlatformUserId && p.Game == mode.Game).Select(p => p.GameAccount).FirstOrDefaultAsync();
                if (account == null) return new JoinResult(needRole ? "need_role_and_account" : "need_game_account", Role: args.Role);
            }
            else if (account != null && !needRole) await SaveProfileAsync(db, ch.ChannelOwnerId, req, mode.Game, account, now);
            if (needRole) return new JoinResult("need_role");

            var prioritized = (req.Source == "points" && s.PointsGivePriority) || (s.SubsVipPriority && req.IsSubOrVip);
            var entry = new PlayerQueueEntry
            {
                ChannelOwnerId = ch.ChannelOwnerId, Platform = req.Platform, PlatformUserId = req.PlatformUserId,
                Login = req.Login, DisplayName = string.IsNullOrWhiteSpace(req.DisplayName) ? req.Login : req.DisplayName,
                GameAccount = account, Role = args.Role, Prioritized = prioritized, Source = req.Source,
                RedemptionId = req.RedemptionId, RedemptionRewardId = req.RewardId, RedemptionState = req.RedemptionId != null ? RedemptionStates.Pending : null,
                Status = QueueStatus.Waiting, JoinedAt = now, CreatedAt = now, UpdatedAt = now,
            };
            ordered.Insert(PlayerQueueRules.InsertIndex(ordered, prioritized), entry);
            Renumber(ordered);
            db.PlayerQueueEntries.Add(entry);
            await db.SaveChangesAsync();

            // Si hay cupo libre en el grupo, entra directo a la llamada.
            await FillAsync(db, ch, s, mode, now);
            await db.SaveChangesAsync();
            return new JoinResult("ok", entry, await PositionAsync(db, ch.ChannelOwnerId, req.Platform, req.PlatformUserId));
        }

        private static async Task SaveProfileAsync(DecatronDbContext db, long ownerId, JoinRequest req, string game, string account, DateTime now)
        {
            var p = await db.PlayerQueueProfiles.FirstOrDefaultAsync(x => x.ChannelOwnerId == ownerId && x.Platform == req.Platform && x.PlatformUserId == req.PlatformUserId && x.Game == game);
            if (p == null) db.PlayerQueueProfiles.Add(new PlayerQueueProfile { ChannelOwnerId = ownerId, Platform = req.Platform, PlatformUserId = req.PlatformUserId, Game = game, GameAccount = account, UpdatedAt = now });
            else { p.GameAccount = account; p.UpdatedAt = now; }
        }

        /// <summary>El espectador sale (!salir). Code: ok | not_in_queue. Si estaba en el grupo, se llama al siguiente.</summary>
        public static Task<(string Code, PlayerQueueEntry? Entry, List<PlayerQueueEntry> Called)> LeaveAsync(DecatronDbContext db, PlayerQueueChannel ch, PlayerQueueSettings s, string platform, string platformUserId, DateTime now)
            => EndByUserAsync(db, ch, s, platform, platformUserId, QueueStatus.Left, now);

        private static async Task<(string, PlayerQueueEntry?, List<PlayerQueueEntry>)> EndByUserAsync(DecatronDbContext db, PlayerQueueChannel ch, PlayerQueueSettings s, string platform, string platformUserId, string status, DateTime now)
        {
            var e = await FindActiveAsync(db, ch.ChannelOwnerId, platform, platformUserId);
            if (e == null) return ("not_in_queue", null, new());
            return await EndEntryAsync(db, ch, s, e, status, now);
        }

        private static async Task<(string, PlayerQueueEntry?, List<PlayerQueueEntry>)> EndEntryAsync(DecatronDbContext db, PlayerQueueChannel ch, PlayerQueueSettings s, PlayerQueueEntry e, string status, DateTime now)
        {
            var wasInGroup = QueueStatus.InGroup(e.Status);
            Close(e, status, now);
            await db.SaveChangesAsync();
            var called = new List<PlayerQueueEntry>();
            if (wasInGroup)
            {
                var mode = await ActiveModeAsync(db, ch);
                if (mode != null) called = await FillAsync(db, ch, s, mode, now);
                await db.SaveChangesAsync();
            }
            return ("ok", e, called);
        }

        private static void Close(PlayerQueueEntry e, string status, DateTime now)
        {
            e.RedemptionState = PlayerQueueRules.RedemptionOutcome(e);
            e.Status = status;
            e.EndedAt = now;
            e.CallDeadline = null;
            e.UpdatedAt = now;
        }

        /// <summary>
        /// Un canje de puntos que no pudo entrar (cola cerrada, llena, ya estaba...): queda anotado como «rejected» con los puntos
        /// por devolver, para que el proceso de canjes los devuelva (y reintente si la plataforma falla). Si ya existía, no se repite.
        /// </summary>
        public static async Task<PlayerQueueEntry?> RecordRejectedRedemptionAsync(DecatronDbContext db, long ownerId, JoinRequest req, DateTime now)
        {
            if (req.RedemptionId == null) return null;
            if (await db.PlayerQueueEntries.AnyAsync(e => e.ChannelOwnerId == ownerId && e.Platform == req.Platform && e.RedemptionId == req.RedemptionId)) return null;
            var e = new PlayerQueueEntry
            {
                ChannelOwnerId = ownerId, Platform = req.Platform, PlatformUserId = req.PlatformUserId, Login = req.Login,
                DisplayName = string.IsNullOrWhiteSpace(req.DisplayName) ? req.Login : req.DisplayName, Source = "points",
                RedemptionId = req.RedemptionId, RedemptionRewardId = req.RewardId, RedemptionState = RedemptionStates.Refund,
                Status = QueueStatus.Rejected, JoinedAt = now, EndedAt = now, CreatedAt = now, UpdatedAt = now,
            };
            db.PlayerQueueEntries.Add(e);
            await db.SaveChangesAsync();
            return e;
        }

        /// <summary>Canjes que hay que cumplir o devolver (todas las colas del tenant), los más viejos primero.</summary>
        public static Task<List<PlayerQueueEntry>> RedemptionsDueAsync(DecatronDbContext db, int maxTries, int take)
            => db.PlayerQueueEntries.Where(e => (e.RedemptionState == RedemptionStates.Fulfill || e.RedemptionState == RedemptionStates.Refund) && e.RedemptionTries < maxTries)
                .OrderBy(e => e.UpdatedAt).Take(take).ToListAsync();

        // ── Llamada y grupo ──

        /// <summary>Llena los cupos libres del grupo con la fila. Con !listo activo, los llamados tienen plazo; si no, juegan directo.</summary>
        private static async Task<List<PlayerQueueEntry>> FillAsync(DecatronDbContext db, PlayerQueueChannel ch, PlayerQueueSettings s, PlayerQueueMode mode, DateTime now)
        {
            var active = await ActiveEntriesAsync(db, ch.ChannelOwnerId);
            var groupCount = active.Count(e => QueueStatus.InGroup(e.Status));
            var ordered = PlayerQueueRules.Ordered(active);
            var missing = MissingOf(ch);
            var called = new List<PlayerQueueEntry>();

            while (groupCount < mode.Slots)
            {
                var next = PlayerQueueRules.PickNext(ordered, missing, mode.UsesRoles, s.RoleStrict);
                if (next == null) break;
                ordered.Remove(next);
                next.CalledAt = now;
                next.UpdatedAt = now;
                if (s.ReadyCheckEnabled)
                {
                    next.Status = QueueStatus.Called;
                    next.CallDeadline = now.AddMinutes(s.ReadyTimeoutMinutes);
                }
                else
                {
                    next.Status = QueueStatus.Playing;
                    next.StartedAt = now;
                }
                if (next.Role != null && missing.RemoveAll(r => string.Equals(r, next.Role, StringComparison.OrdinalIgnoreCase)) > 0)
                    ch.MissingRoles = WriteList(missing);
                called.Add(next);
                groupCount++;
            }
            return called;
        }

        /// <summary>!listo del espectador llamado. Code: ok | not_called.</summary>
        public static async Task<(string Code, PlayerQueueEntry? Entry)> ReadyAsync(DecatronDbContext db, PlayerQueueChannel ch, string platform, string platformUserId, DateTime now)
        {
            var e = await FindActiveAsync(db, ch.ChannelOwnerId, platform, platformUserId);
            if (e == null || e.Status != QueueStatus.Called) return ("not_called", e);
            MarkPlaying(e, now);
            await db.SaveChangesAsync();
            return ("ok", e);
        }

        /// <summary>El streamer o un mod lo marca listo desde el panel. Code: ok | not_called.</summary>
        public static async Task<string> MarkReadyAsync(DecatronDbContext db, PlayerQueueChannel ch, long entryId, DateTime now)
        {
            var e = await db.PlayerQueueEntries.FirstOrDefaultAsync(x => x.Id == entryId && x.ChannelOwnerId == ch.ChannelOwnerId);
            if (e == null || e.Status != QueueStatus.Called) return "not_called";
            MarkPlaying(e, now);
            await db.SaveChangesAsync();
            return "ok";
        }

        private static void MarkPlaying(PlayerQueueEntry e, DateTime now)
        {
            e.Status = QueueStatus.Playing;
            e.StartedAt = now;
            e.CallDeadline = null;
            e.UpdatedAt = now;
        }

        /// <summary>
        /// Llamados que no respondieron a tiempo: vuelven al final de la fila (sin prioridad) o, si llegaron al tope de turnos perdidos,
        /// salen de la cola. Después se llama a los siguientes. Devuelve (los que perdieron el turno, los llamados nuevos).
        /// </summary>
        public static async Task<(List<PlayerQueueEntry> Missed, List<PlayerQueueEntry> Called)> ExpireCallsAsync(DecatronDbContext db, PlayerQueueChannel ch, PlayerQueueSettings s, DateTime now)
        {
            var active = await ActiveEntriesAsync(db, ch.ChannelOwnerId);
            var late = active.Where(e => e.Status == QueueStatus.Called && e.CallDeadline != null && e.CallDeadline <= now).OrderBy(e => e.CalledAt).ToList();
            if (late.Count == 0) return (late, new());

            var ordered = PlayerQueueRules.Ordered(active);
            foreach (var e in late)
            {
                e.MissedCalls++;
                if (s.MaxMissedCalls > 0 && e.MissedCalls >= s.MaxMissedCalls) { Close(e, QueueStatus.Expired, now); continue; }
                SendToBack(e, ordered, now);
            }
            Renumber(ordered);
            await db.SaveChangesAsync();

            var mode = await ActiveModeAsync(db, ch);
            var called = mode == null ? new List<PlayerQueueEntry>() : await FillAsync(db, ch, s, mode, now);
            await db.SaveChangesAsync();
            return (late, called);
        }

        private static void SendToBack(PlayerQueueEntry e, List<PlayerQueueEntry> ordered, DateTime now)
        {
            ordered.Remove(e);
            e.Status = QueueStatus.Waiting;
            e.Prioritized = false;
            e.CalledAt = null;
            e.CallDeadline = null;
            e.StartedAt = null;
            e.UpdatedAt = now;
            ordered.Add(e);
        }

        /// <summary>
        /// Terminó una partida (!siguiente, botón o fin de partida de LoL). Quien jugaba suma la partida al historial;
        /// quien completó sus partidas del turno deja el grupo (con el turno apagado se queda hasta salir o que lo saquen). Luego se llena con la fila.
        /// <paramref name="matchStartedAt"/> (fin de partida de LoL detectado solo): quien entró al grupo después de esa hora no suma
        /// la partida y sigue en el grupo para la siguiente. Avanzar a mano (null) cuenta para todos.
        /// </summary>
        public static async Task<AdvanceResult> MatchFinishedAsync(DecatronDbContext db, PlayerQueueChannel ch, PlayerQueueSettings s, DateTime now, DateTime? matchStartedAt = null)
        {
            var mode = await ActiveModeAsync(db, ch);
            var active = await ActiveEntriesAsync(db, ch.ChannelOwnerId);
            var playing = active.Where(e => e.Status == QueueStatus.Playing && PlayerQueueRules.CountsForMatch(e.StartedAt, matchStartedAt))
                .OrderBy(e => e.CalledAt).ThenBy(e => e.Id).ToList();

            ch.MatchCounter++;
            ch.UpdatedAt = now;
            var finished = new List<PlayerQueueEntry>();
            foreach (var e in playing)
            {
                e.GamesThisTurn++;
                e.UpdatedAt = now;
                db.PlayerQueuePlays.Add(new PlayerQueuePlay
                {
                    ChannelOwnerId = ch.ChannelOwnerId, Platform = e.Platform, PlatformUserId = e.PlatformUserId, Login = e.Login,
                    DisplayName = e.DisplayName, ModeName = mode?.Name ?? "", MatchNumber = ch.MatchCounter, PlayedAt = now,
                });
                if (s.GamesPerTurnEnabled && e.GamesThisTurn >= s.GamesPerTurn)
                {
                    Close(e, QueueStatus.Done, now);
                    finished.Add(e);
                }
            }
            await db.SaveChangesAsync();

            var called = mode == null ? new List<PlayerQueueEntry>() : await FillAsync(db, ch, s, mode, now);
            await db.SaveChangesAsync();
            return new AdvanceResult(finished, called);
        }

        // ── Acciones de streamer y mods ──

        /// <summary>Sacar a alguien. Code: ok | not_found.</summary>
        public static async Task<(string Code, PlayerQueueEntry? Entry, List<PlayerQueueEntry> Called)> RemoveAsync(DecatronDbContext db, PlayerQueueChannel ch, PlayerQueueSettings s, long entryId, DateTime now)
        {
            var e = await db.PlayerQueueEntries.FirstOrDefaultAsync(x => x.Id == entryId && x.ChannelOwnerId == ch.ChannelOwnerId && QueueStatus.Active.Contains(x.Status));
            if (e == null) return ("not_found", null, new());
            return await EndEntryAsync(db, ch, s, e, QueueStatus.Removed, now);
        }

        /// <summary>Sacar a alguien por su nombre (!sacar @usuario).</summary>
        public static async Task<(string Code, PlayerQueueEntry? Entry, List<PlayerQueueEntry> Called)> RemoveByLoginAsync(DecatronDbContext db, PlayerQueueChannel ch, PlayerQueueSettings s, string login, DateTime now)
        {
            var l = login.Trim().TrimStart('@').ToLowerInvariant();
            var e = await db.PlayerQueueEntries.FirstOrDefaultAsync(x => x.ChannelOwnerId == ch.ChannelOwnerId && QueueStatus.Active.Contains(x.Status) && x.Login.ToLower() == l);
            if (e == null) return ("not_found", null, new());
            return await EndEntryAsync(db, ch, s, e, QueueStatus.Removed, now);
        }

        /// <summary>Saltar el turno: el de la fila o el llamado pasa al final. Code: ok | not_found.</summary>
        public static async Task<(string Code, List<PlayerQueueEntry> Called)> SkipAsync(DecatronDbContext db, PlayerQueueChannel ch, PlayerQueueSettings s, long entryId, DateTime now)
        {
            var active = await ActiveEntriesAsync(db, ch.ChannelOwnerId);
            var e = active.FirstOrDefault(x => x.Id == entryId && x.Status is QueueStatus.Waiting or QueueStatus.Called);
            if (e == null) return ("not_found", new());
            var wasCalled = e.Status == QueueStatus.Called;
            var ordered = PlayerQueueRules.Ordered(active);
            SendToBack(e, ordered, now);
            Renumber(ordered);
            await db.SaveChangesAsync();
            var called = new List<PlayerQueueEntry>();
            if (wasCalled)
            {
                var mode = await ActiveModeAsync(db, ch);
                if (mode != null) called = await FillAsync(db, ch, s, mode, now);
                await db.SaveChangesAsync();
            }
            return ("ok", called);
        }

        /// <summary>Mover a alguien de la fila a otro puesto (0 = primero). Code: ok | not_found.</summary>
        public static async Task<string> MoveAsync(DecatronDbContext db, PlayerQueueChannel ch, long entryId, int newIndex, DateTime now)
        {
            var ordered = PlayerQueueRules.Ordered(await ActiveEntriesAsync(db, ch.ChannelOwnerId));
            var e = ordered.FirstOrDefault(x => x.Id == entryId);
            if (e == null) return "not_found";
            ordered.Remove(e);
            ordered.Insert(Math.Clamp(newIndex, 0, ordered.Count), e);
            e.UpdatedAt = now;
            Renumber(ordered);
            await db.SaveChangesAsync();
            return "ok";
        }

        /// <summary>Vaciar la cola (botón, !vaciarcola o fin del stream). Devuelve cuántos salieron.</summary>
        public static async Task<int> ClearAsync(DecatronDbContext db, PlayerQueueChannel ch, DateTime now)
        {
            var active = await ActiveEntriesAsync(db, ch.ChannelOwnerId);
            foreach (var e in active) Close(e, QueueStatus.Cleared, now);
            ch.MissingRoles = "[]";
            ch.UpdatedAt = now;
            await db.SaveChangesAsync();
            return active.Count;
        }

        /// <summary>Terminó el stream: vaciar y cerrar según los ajustes.</summary>
        public static async Task StreamEndedAsync(DecatronDbContext db, PlayerQueueChannel ch, PlayerQueueSettings s, DateTime now)
        {
            if (s.ClearOnStreamEnd) await ClearAsync(db, ch, now);
            if (s.CloseOnStreamEnd) await CloseAsync(db, ch, now);
        }

        private static void Renumber(List<PlayerQueueEntry> ordered)
        {
            for (var i = 0; i < ordered.Count; i++) ordered[i].SortKey = (i + 1) * 10L;
        }
    }
}
