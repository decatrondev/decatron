using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Decatron.Core.Models;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Services.Series
{
    /// <summary>Plantillas propias del canal para las pantallas de Minecraft: se guardan de una serie y sirven en cualquiera de las suyas.</summary>
    public static class SeriesTemplates
    {
        public const int MaxName = 40;

        public static Task<List<GameSeriesTemplate>> ListAsync(DecatronDbContext db, long ownerId) =>
            db.GameSeriesTemplates.AsNoTracking().Where(t => t.ChannelOwnerId == ownerId).OrderByDescending(t => t.CreatedAt).ThenByDescending(t => t.Id).ToListAsync();

        public static Task<GameSeriesTemplate?> FindAsync(DecatronDbContext db, long ownerId, long id) =>
            db.GameSeriesTemplates.FirstOrDefaultAsync(t => t.Id == id && t.ChannelOwnerId == ownerId);

        /// <summary>Code: ok | invalid_template_name | templates_limit.</summary>
        public static async Task<(string Code, GameSeriesTemplate? Template)> AddAsync(DecatronDbContext db, long ownerId, string? name, GameLookDesign design, DateTime now)
        {
            var clean = SeriesRules.CleanLine(name, MaxName);
            if (clean.Length == 0) return ("invalid_template_name", null);
            if (await db.GameSeriesTemplates.CountAsync(t => t.ChannelOwnerId == ownerId) >= SeriesGameLook.MaxTemplates) return ("templates_limit", null);
            var t = new GameSeriesTemplate { ChannelOwnerId = ownerId, Name = clean, Design = SeriesGameLook.Write(design), CreatedAt = now };
            db.GameSeriesTemplates.Add(t);
            await db.SaveChangesAsync();
            return ("ok", t);
        }

        public static async Task<bool> DeleteAsync(DecatronDbContext db, long ownerId, long id)
        {
            var t = await FindAsync(db, ownerId, id);
            if (t == null) return false;
            db.GameSeriesTemplates.Remove(t);
            await db.SaveChangesAsync();
            return true;
        }
    }
}
