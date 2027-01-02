using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Decatron.Core.Models;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Services.Series
{
    /// <summary>
    /// Operaciones de las Series sobre la base. Reciben la hora (pruebas deterministas) y guardan al final. No bloquean: quien las
    /// llama (SeriesService) hace una operación a la vez por canal, así dos aceptaciones juntas no pasan del cupo.
    /// </summary>
    public static class SeriesStore
    {
        /// <summary>Nombres bloqueados por canal, como máximo.</summary>
        public const int MaxBlocks = 500;

        private const string CodeChars = "abcdefghjkmnpqrstuvwxyz23456789";

        public static string NewCode() => RandomNumberGenerator.GetString(CodeChars, 10);

        public static Task<GameSeries?> FindAsync(DecatronDbContext db, long ownerId, long id) =>
            db.GameSeries.FirstOrDefaultAsync(s => s.Id == id && s.ChannelOwnerId == ownerId);

        public static Task<List<GameSeries>> ListAsync(DecatronDbContext db, long ownerId) =>
            db.GameSeries.AsNoTracking().Where(s => s.ChannelOwnerId == ownerId).OrderByDescending(s => s.CreatedAt).ThenByDescending(s => s.Id).ToListAsync();

        /// <summary>Personas por serie y estado.</summary>
        public static async Task<Dictionary<(long Series, string Status), int>> CountsAsync(DecatronDbContext db, IReadOnlyCollection<long> ids)
        {
            var rows = await db.GameSeriesMembers.AsNoTracking().Where(m => ids.Contains(m.SeriesId))
                .GroupBy(m => new { m.SeriesId, m.Status }).Select(g => new { g.Key.SeriesId, g.Key.Status, N = g.Count() }).ToListAsync();
            return rows.ToDictionary(r => (r.SeriesId, r.Status), r => r.N);
        }

        /// <summary>Code: ok | saved_limit | los de SeriesRules.Apply.</summary>
        public static async Task<(string Code, GameSeries? Series)> CreateAsync(DecatronDbContext db, long ownerId, SeriesInput input, SeriesTierLimits limits, DateTime now)
        {
            if (await db.GameSeries.CountAsync(s => s.ChannelOwnerId == ownerId) >= limits.MaxSaved) return ("saved_limit", null);
            var s = new GameSeries { ChannelOwnerId = ownerId, Code = NewCode(), CreatedAt = now, UpdatedAt = now };
            var err = SeriesRules.Apply(s, input);
            if (err != null) return (err, null);
            db.GameSeries.Add(s);
            await db.SaveChangesAsync();
            return ("ok", s);
        }

        /// <summary>
        /// Guardar cambios. pack null = sin modpack. Una serie abierta o cerrada no puede quedarse sin versión de Minecraft.
        /// Code: ok | below_accepted | need_version | los de SeriesRules.Apply.
        /// </summary>
        public static async Task<string> UpdateAsync(DecatronDbContext db, GameSeries s, SeriesInput input, SeriesPack? pack, DateTime now)
        {
            // Con modpack propio, la versión y el loader los manda el modpack
            if (pack == null && s.OwnPackId != null) (input.McVersion, input.Loader) = (s.McVersion, s.Loader);
            if (SeriesRules.IsActive(s.Status) && string.IsNullOrWhiteSpace(input.McVersion)) return "need_version";
            var accepted = await AcceptedAsync(db, s.Id);
            if (Math.Clamp(input.MaxPlayers, 1, SeriesTierLimits.MaxPlayers) < accepted) return "below_accepted";
            var err = SeriesRules.Apply(s, input);
            if (err != null) return err;
            // Elegir uno de Modrinth deja de usar el propio; sus versiones siguen guardadas
            if (pack != null) s.OwnPackId = null;
            if (s.OwnPackId == null) (s.PackProjectId, s.PackVersionId, s.PackTitle, s.PackVersionName) = (pack?.ProjectId, pack?.VersionId, pack?.Title, pack?.VersionName);
            s.UpdatedAt = now;
            await db.SaveChangesAsync();
            return "ok";
        }

        public static async Task<string> MoveAsync(DecatronDbContext db, GameSeries s, string to, SeriesTierLimits limits, DateTime now)
        {
            var others = await db.GameSeries.CountAsync(x => x.ChannelOwnerId == s.ChannelOwnerId && x.Id != s.Id && (x.Status == SeriesRules.Open || x.Status == SeriesRules.Closed));
            var code = SeriesRules.CanMove(s, to, others, limits);
            if (code != "ok") return code;
            s.Status = to;
            s.UpdatedAt = now;
            await db.SaveChangesAsync();
            return "ok";
        }

        /// <summary>Borrar la serie con sus personas y bloqueos propios. Code: ok | active (primero hay que terminarla).</summary>
        public static async Task<string> DeleteAsync(DecatronDbContext db, GameSeries s)
        {
            if (SeriesRules.IsActive(s.Status)) return "active";
            // Las personas y los bloqueos de la serie se van con ella (ON DELETE CASCADE)
            db.GameSeries.Remove(s);
            await db.SaveChangesAsync();
            return "ok";
        }

        // ── Personas ──

        public static Task<int> AcceptedAsync(DecatronDbContext db, long seriesId) =>
            db.GameSeriesMembers.CountAsync(m => m.SeriesId == seriesId && m.Status == SeriesRules.Accepted);

        public static Task<List<GameSeriesMember>> MembersAsync(DecatronDbContext db, long seriesId) =>
            db.GameSeriesMembers.AsNoTracking().Where(m => m.SeriesId == seriesId).OrderBy(m => m.RequestedAt).ThenBy(m => m.Id).ToListAsync();

        /// <summary>
        /// Pedir entrar. Code: accepted | pending | not_open | full | not_eligible | blocked | rejected | removed | mc_taken | invalid_mc.
        /// Quien ya está recibe su estado actual; quien fue rechazado o expulsado no puede volver a pedir (el streamer sí puede aceptarlo);
        /// quien se fue sí puede.
        /// </summary>
        public static async Task<(string Code, GameSeriesMember? Member)> RequestAsync(DecatronDbContext db, GameSeries s, SeriesPerson p, SeriesCheck check, string? answer, DateTime now)
        {
            var uuid = SeriesRules.NormalizeUuid(p.McUuid);
            if (uuid == null || !SeriesRules.IsMcName(p.McName)) return ("invalid_mc", null);
            p = p with { McUuid = uuid };

            var blocks = await db.GameSeriesBlocks.AsNoTracking().Where(b => b.ChannelOwnerId == s.ChannelOwnerId && (b.SeriesId == null || b.SeriesId == s.Id)).ToListAsync();
            if (SeriesRules.IsBlocked(blocks, s.Id, p)) return ("blocked", null);

            var mine = await db.GameSeriesMembers.FirstOrDefaultAsync(m => m.SeriesId == s.Id && m.PersonId == p.PersonId);
            if (mine != null && mine.Status != SeriesRules.Left) return (mine.Status, mine);
            if (await db.GameSeriesMembers.AnyAsync(m => m.SeriesId == s.Id && m.McUuid == uuid && m.PersonId != p.PersonId)) return ("mc_taken", null);

            var entry = SeriesRules.ReadEntry(s.Entry);
            var (code, needsCheck) = SeriesRules.Decide(s, entry, p.IsOwner || SeriesRules.IsNamed(entry, p.InviteLogins ?? p.Logins), check, await AcceptedAsync(db, s.Id));
            if (code is not (SeriesRules.Accepted or SeriesRules.Pending)) return (code, null);

            if (mine == null)
            {
                mine = new GameSeriesMember { SeriesId = s.Id, PersonId = p.PersonId };
                db.GameSeriesMembers.Add(mine);
            }
            mine.Platform = p.Platform;
            mine.Login = p.Login;
            mine.DisplayName = p.DisplayName;
            mine.McUuid = uuid;
            mine.McName = p.McName;
            mine.Answer = SeriesRules.CleanAnswer(answer);
            mine.NeedsCheck = needsCheck;
            mine.Status = code;
            mine.RequestedAt = now;
            mine.DecidedAt = code == SeriesRules.Accepted ? now : null;
            mine.DecidedBy = null;
            mine.UpdatedAt = now;
            await db.SaveChangesAsync();
            return (code, mine);
        }

        /// <summary>Salir de la serie: aceptado o pendiente. Code: ok | not_found | invalid_status (rechazado o expulsado: no borra esa decisión).</summary>
        public static async Task<string> LeaveAsync(DecatronDbContext db, GameSeries s, long personId, DateTime now)
        {
            var m = await db.GameSeriesMembers.FirstOrDefaultAsync(x => x.SeriesId == s.Id && x.PersonId == personId);
            if (m == null) return "not_found";
            if (m.Status == SeriesRules.Left) return "ok";
            if (m.Status is not (SeriesRules.Accepted or SeriesRules.Pending)) return "invalid_status";
            (m.Status, m.DecidedAt, m.DecidedBy, m.UpdatedAt) = (SeriesRules.Left, now, null, now);
            await db.SaveChangesAsync();
            return "ok";
        }

        // ── Lo que pide el launcher ──

        /// <summary>El código es la llave del enlace: 10 letras y números en minúsculas.</summary>
        public static Task<GameSeries?> FindByCodeAsync(DecatronDbContext db, string? code)
        {
            var c = (code ?? "").Trim().ToLowerInvariant();
            return c.Length is < 6 or > 16 ? Task.FromResult<GameSeries?>(null) : db.GameSeries.FirstOrDefaultAsync(s => s.Code == c);
        }

        public static Task<List<GameSeries>> PublicAsync(DecatronDbContext db, int max) =>
            db.GameSeries.AsNoTracking().Where(s => s.Visibility == "public" && s.Status == SeriesRules.Open).OrderByDescending(s => s.UpdatedAt).Take(max).ToListAsync();

        /// <summary>Las series de una persona (no las que dejó), lo más nuevo primero.</summary>
        public static async Task<List<(GameSeries Series, GameSeriesMember Me)>> MineAsync(DecatronDbContext db, long personId, int max)
        {
            var rows = await (from m in db.GameSeriesMembers.AsNoTracking()
                              join s in db.GameSeries.AsNoTracking() on m.SeriesId equals s.Id
                              where m.PersonId == personId && m.Status != SeriesRules.Left && s.Status != SeriesRules.Draft
                              orderby m.UpdatedAt descending
                              select new { s, m }).Take(max).ToListAsync();
            return rows.Select(r => (r.s, r.m)).ToList();
        }

        public static async Task<Dictionary<long, int>> AcceptedCountsAsync(DecatronDbContext db, IReadOnlyCollection<long> ids) =>
            await db.GameSeriesMembers.Where(m => ids.Contains(m.SeriesId) && m.Status == SeriesRules.Accepted)
                .GroupBy(m => m.SeriesId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);

        /// <summary>Canales con una serie activa que pide un rol: su tabla de roles tiene que estar al día (sobre todo en Kick, que no se puede consultar).</summary>
        public static async Task<List<long>> OwnersNeedingRolesAsync(DecatronDbContext db)
        {
            var rows = await db.GameSeries.AsNoTracking().Where(s => s.Status == SeriesRules.Open || s.Status == SeriesRules.Closed)
                .Select(s => new { s.ChannelOwnerId, s.Entry }).ToListAsync();
            return rows.Where(r => SeriesRules.ByRole(SeriesRules.ReadEntry(r.Entry))).Select(r => r.ChannelOwnerId).Distinct().ToList();
        }

        /// <summary>
        /// El streamer decide: accept | reject (pendiente) | remove (aceptado). También puede aceptar a alguien que rechazó o expulsó.
        /// Code: ok | not_found | invalid_status | full | blocked | ended.
        /// </summary>
        public static async Task<string> DecideAsync(DecatronDbContext db, GameSeries s, long memberId, string action, long by, DateTime now)
        {
            var m = await db.GameSeriesMembers.FirstOrDefaultAsync(x => x.Id == memberId && x.SeriesId == s.Id);
            if (m == null) return "not_found";
            if (s.Status == SeriesRules.Ended) return "ended";
            switch (action)
            {
                case "accept" when m.Status is SeriesRules.Pending or SeriesRules.Rejected or SeriesRules.Removed:
                    var blocks = await db.GameSeriesBlocks.AsNoTracking().Where(b => b.ChannelOwnerId == s.ChannelOwnerId).ToListAsync();
                    if (SeriesRules.IsBlocked(blocks, s.Id, PersonOf(m))) return "blocked";
                    if (await AcceptedAsync(db, s.Id) >= s.MaxPlayers) return "full";
                    m.Status = SeriesRules.Accepted;
                    m.NeedsCheck = false;
                    break;
                case "reject" when m.Status == SeriesRules.Pending: m.Status = SeriesRules.Rejected; break;
                case "remove" when m.Status == SeriesRules.Accepted: m.Status = SeriesRules.Removed; break;
                default: return "invalid_status";
            }
            (m.DecidedAt, m.DecidedBy, m.UpdatedAt) = (now, by, now);
            await db.SaveChangesAsync();
            return "ok";
        }

        internal static SeriesPerson PersonOf(GameSeriesMember m) => new(m.PersonId, m.Platform, m.Login, m.DisplayName, new[] { m.Login }, m.McUuid, m.McName);

        // ── Bloqueos ──

        public static Task<List<GameSeriesBlock>> BlocksAsync(DecatronDbContext db, long ownerId) =>
            db.GameSeriesBlocks.AsNoTracking().Where(b => b.ChannelOwnerId == ownerId).OrderByDescending(b => b.CreatedAt).ThenByDescending(b => b.Id).ToListAsync();

        /// <summary>
        /// Bloquear por nombre en una serie (seriesId) o en todas (null). Quien ya estaba en esas series sale: aceptado → expulsado,
        /// pendiente → rechazado, y se guarda también su cuenta de Decatron y su Minecraft para que no vuelva con otro nombre.
        /// Code: ok | invalid_login | owner | exists | blocks_limit.
        /// </summary>
        public static async Task<string> BlockAsync(DecatronDbContext db, long ownerId, IReadOnlyCollection<string> ownerLogins, long? seriesId, string? rawLogin, string? note, long by, DateTime now)
        {
            var login = SeriesRules.CleanLogin(rawLogin);
            if (login == null) return "invalid_login";
            if (ownerLogins.Contains(login, StringComparer.OrdinalIgnoreCase)) return "owner";
            if (await db.GameSeriesBlocks.AnyAsync(b => b.ChannelOwnerId == ownerId && b.SeriesId == seriesId && b.Login == login)) return "exists";
            if (await db.GameSeriesBlocks.CountAsync(b => b.ChannelOwnerId == ownerId) >= MaxBlocks) return "blocks_limit";

            var known = await (from m in db.GameSeriesMembers
                               join s in db.GameSeries on m.SeriesId equals s.Id
                               where s.ChannelOwnerId == ownerId && m.Login.ToLower() == login
                               orderby m.UpdatedAt descending
                               select m).FirstOrDefaultAsync();
            var block = new GameSeriesBlock
            {
                ChannelOwnerId = ownerId, SeriesId = seriesId, Login = login, PersonId = known?.PersonId, McUuid = known?.McUuid, McName = known?.McName,
                Note = SeriesRules.CleanNote(note), CreatedBy = by, CreatedAt = now,
            };
            db.GameSeriesBlocks.Add(block);

            var inside = await (from m in db.GameSeriesMembers
                                join s in db.GameSeries on m.SeriesId equals s.Id
                                where s.ChannelOwnerId == ownerId && (seriesId == null || s.Id == seriesId)
                                    && (m.Status == SeriesRules.Accepted || m.Status == SeriesRules.Pending)
                                    && (m.Login.ToLower() == login || (known != null && (m.PersonId == known.PersonId || m.McUuid == known.McUuid)))
                                select m).ToListAsync();
            foreach (var m in inside)
            {
                m.Status = m.Status == SeriesRules.Accepted ? SeriesRules.Removed : SeriesRules.Rejected;
                (m.DecidedAt, m.DecidedBy, m.UpdatedAt) = (now, by, now);
            }
            await db.SaveChangesAsync();
            return "ok";
        }

        /// <summary>Quitar un bloqueo. No devuelve a nadie a la serie: el streamer lo acepta aparte.</summary>
        public static async Task<bool> UnblockAsync(DecatronDbContext db, long ownerId, long id)
        {
            var b = await db.GameSeriesBlocks.FirstOrDefaultAsync(x => x.Id == id && x.ChannelOwnerId == ownerId);
            if (b == null) return false;
            db.GameSeriesBlocks.Remove(b);
            await db.SaveChangesAsync();
            return true;
        }
    }
}
