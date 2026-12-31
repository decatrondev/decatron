using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Decatron.Core.Models;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Services.Series
{
    /// <summary>Lo que se escribe de una noticia. Image: la nueva ya guardada, o null para dejar la que hay.</summary>
    public sealed record SeriesNewsInput(string? Title, string? Body, bool Pinned, string? Image = null, bool RemoveImage = false);

    /// <summary>Noticias de una serie. Se publican al momento, sin el botón «Guardar» de la serie. Como mucho una fijada.</summary>
    public static class SeriesNews
    {
        /// <summary>Igual en todos los planes: es para que la ficha no crezca sin fin.</summary>
        public const int Max = 30;
        public const int MaxTitle = 80, MaxBody = 1500;

        /// <summary>La fijada primero; después, de la más nueva a la más vieja.</summary>
        public static Task<List<GameSeriesNews>> ListAsync(DecatronDbContext db, long seriesId) =>
            db.GameSeriesNews.AsNoTracking().Where(n => n.SeriesId == seriesId)
                .OrderByDescending(n => n.Pinned).ThenByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id).ToListAsync();

        /// <summary>
        /// Publica (id null) o edita. La fecha es la de publicación y no cambia al editar. OldImage: la que ya no se usa.
        /// Code: ok | invalid_news | news_limit | not_found.
        /// </summary>
        public static async Task<(string Code, GameSeriesNews? News, string? OldImage)> SaveAsync(DecatronDbContext db, long seriesId, long? id, SeriesNewsInput input, DateTime now)
        {
            var title = SeriesRules.CleanLine(input.Title, MaxTitle);
            if (title.Length < 3) return ("invalid_news", null, null);
            var all = await db.GameSeriesNews.Where(n => n.SeriesId == seriesId).ToListAsync();
            var news = id == null ? null : all.FirstOrDefault(n => n.Id == id);
            if (id != null && news == null) return ("not_found", null, null);
            if (news == null)
            {
                if (all.Count >= Max) return ("news_limit", null, null);
                db.GameSeriesNews.Add(news = new GameSeriesNews { SeriesId = seriesId, CreatedAt = now });
            }
            var before = news.ImageUrl;
            news.Title = title;
            news.Body = SeriesRules.CleanText(input.Body, MaxBody);
            news.ImageUrl = input.Image ?? (input.RemoveImage ? null : before);
            news.UpdatedAt = now;
            news.Pinned = input.Pinned;
            if (input.Pinned) foreach (var other in all.Where(n => n != news)) other.Pinned = false;
            await db.SaveChangesAsync();
            return ("ok", news, before != news.ImageUrl ? before : null);
        }

        /// <summary>La borrada, o null si ya no estaba.</summary>
        public static async Task<GameSeriesNews?> DeleteAsync(DecatronDbContext db, long seriesId, long id)
        {
            var news = await db.GameSeriesNews.FirstOrDefaultAsync(n => n.SeriesId == seriesId && n.Id == id);
            if (news == null) return null;
            db.GameSeriesNews.Remove(news);
            await db.SaveChangesAsync();
            return news;
        }
    }
}
