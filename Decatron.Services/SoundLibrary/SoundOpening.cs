using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Decatron.Core.Models;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Services.SoundLibrary
{
    /// <summary>
    /// Apertura de la biblioteca a todas las cuentas. Con el interruptor general prendido, una cuenta pasa al panel nuevo la primera vez
    /// que lo abre (hasta entonces no cambia nada en su canal). Todo en una transacción: si algo falla, sigue lo de siempre. Apagarlo
    /// devuelve a las cuentas al Sound Alerts de siempre, cuyas filas nunca se tocan; el tablero queda guardado.
    /// </summary>
    public static class SoundOpening
    {
        public const string On = "on", Off = "off";
        public sealed record OpenResult(bool Enabled, bool JustOpened, int Buttons);
        public sealed record AccountRow(long OwnerId, string Login, bool Enabled, string? Access, DateTime? MigratedAt, int Buttons, int Assigned);

        /// <summary>Si la cuenta todavía no está en la biblioteca pero ya puede pasar.</summary>
        public static async Task<bool> CanOpenAsync(DecatronDbContext db, long ownerId)
        {
            if (!await db.SoundLibrarySettings.AsNoTracking().AnyAsync(s => s.OpenToAll)) return false;
            return !await db.SoundBoardChannels.AsNoTracking().AnyAsync(c => c.ChannelOwnerId == ownerId && (c.Enabled || c.Access == Off));
        }

        /// <summary>Pasa la cuenta. Dos peticiones a la vez no arman dos tableros (se bloquea la fila).</summary>
        public static async Task<OpenResult> OpenAsync(DecatronDbContext db, long ownerId, ICollection<long> memberIds, string? galleryName, DateTime nowUtc, string? access = null)
        {
            var tx = db.Database.CurrentTransaction == null ? await db.Database.BeginTransactionAsync() : null;
            try
            {
                if (access != On && !await db.SoundLibrarySettings.AsNoTracking().AnyAsync(s => s.OpenToAll)) return new(await SoundLibraryStore.IsEnabledAsync(db, ownerId), false, 0);
                await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO sound_board_channels (channel_owner_id) VALUES ({ownerId}) ON CONFLICT (tenant_id, channel_owner_id) DO NOTHING");
                var row = await db.SoundBoardChannels.FromSqlInterpolated($"SELECT * FROM sound_board_channels WHERE channel_owner_id = {ownerId} FOR UPDATE").FirstAsync();
                await db.Entry(row).ReloadAsync();
                if (access != On && row.Access == Off) return new(false, false, 0);
                var was = row.Enabled;
                row.Enabled = true;
                if (access == On) row.Access = On;
                row.UpdatedAt = nowUtc;
                await db.SaveChangesAsync();
                var built = await SoundBoardBootstrap.RunAsync(db, ownerId, memberIds, galleryName, nowUtc);
                if (tx != null) await tx.CommitAsync();
                return new(true, !was, built.Buttons);
            }
            catch
            {
                if (tx != null) await tx.RollbackAsync();
                db.ChangeTracker.Clear();
                throw;
            }
            finally { if (tx != null) await tx.DisposeAsync(); }
        }

        /// <summary>Las cuentas que se van a apagar con la cola en pausa: hay que reanudarla antes, o su overlay abierto quedaría mudo.</summary>
        public static Task<List<long>> PausedAsync(DecatronDbContext db, long? ownerId = null) => db.SoundBoardChannels.AsNoTracking()
            .Where(c => c.Enabled && c.QueuePaused && (ownerId == null ? c.Access == null : c.ChannelOwnerId == ownerId)).Select(c => c.ChannelOwnerId).ToListAsync();

        /// <summary>El interruptor general. Apagar devuelve ya a lo de siempre a las cuentas que lo siguen; prender recupera a las que ya habían pasado.</summary>
        public static async Task<int> SetOpenAsync(DecatronDbContext db, bool open, long by, DateTime nowUtc)
        {
            var row = await db.SoundLibrarySettings.OrderBy(s => s.Id).FirstOrDefaultAsync();
            if (row == null) { row = new SoundLibrarySettings { CreatedAt = nowUtc }; db.SoundLibrarySettings.Add(row); }
            row.OpenToAll = open; row.UpdatedBy = by; row.UpdatedAt = nowUtc;
            var accounts = await db.SoundBoardChannels.Where(c => c.Access == null && c.MigratedAt != null && c.Enabled != open).ToListAsync();
            foreach (var c in accounts) { c.Enabled = open; c.UpdatedAt = nowUtc; }
            await db.SaveChangesAsync(); // las dos cosas juntas o ninguna
            return accounts.Count;
        }

        /// <summary>Una cuenta a mano: off = siempre lo de antes; null = vuelve a seguir al interruptor general. Para on, OpenAsync.</summary>
        public static async Task<bool> SetAccessAsync(DecatronDbContext db, long ownerId, string? access, DateTime nowUtc)
        {
            var c = await db.SoundBoardChannels.FirstOrDefaultAsync(x => x.ChannelOwnerId == ownerId);
            if (c == null)
            {
                if (access == null) return true;
                c = new SoundBoardChannel { ChannelOwnerId = ownerId, CreatedAt = nowUtc };
                db.SoundBoardChannels.Add(c);
            }
            c.Access = access;
            c.Enabled = access != Off && c.MigratedAt != null && await db.SoundLibrarySettings.AnyAsync(s => s.OpenToAll);
            c.UpdatedAt = nowUtc;
            await db.SaveChangesAsync();
            return true;
        }

        /// <summary>Las cuentas que ya pasaron o tienen algo decidido, y las que tienen sonidos asignados en el Sound Alerts de siempre.</summary>
        public static async Task<List<AccountRow>> AccountsAsync(DecatronDbContext db)
        {
            var channels = await db.SoundBoardChannels.AsNoTracking().ToListAsync();
            var assigned = await db.SoundAlertRewardFiles.AsNoTracking().GroupBy(r => r.UserId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.N);
            var buttons = await db.SoundBoardButtons.AsNoTracking().GroupBy(b => b.ChannelOwnerId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.N);
            var ids = channels.Select(c => c.ChannelOwnerId).Union(assigned.Keys).ToList();
            var users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).Select(u => new { u.Id, u.Login }).ToDictionaryAsync(u => u.Id, u => u.Login);
            return ids.Select(id =>
            {
                var c = channels.FirstOrDefault(x => x.ChannelOwnerId == id);
                return new AccountRow(id, users.GetValueOrDefault(id, $"#{id}"), c?.Enabled ?? false, c?.Access, c?.MigratedAt, buttons.GetValueOrDefault(id), assigned.GetValueOrDefault(id));
            }).OrderByDescending(r => r.Enabled).ThenBy(r => r.Login, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }
}
