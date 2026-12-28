using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Decatron.Core.Helpers;
using Decatron.Core.Models;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Services.SoundLibrary
{
    /// <summary>Lo que el panel manda del efecto de un botón. SoundId 0 = quitarlo.</summary>
    public record ButtonEffectInput(long SoundId, bool WithSound = false, int Volume = SoundBoardRules.DefaultMediaVolume, string? Layer = null, string? Fit = null);

    /// <summary>Lo que recibe el overlay. Volume 0 = en silencio.</summary>
    public record EffectAlert(string fileUrl, string fileType, int volume, string layer, string fit);

    /// <summary>
    /// F10 — Efecto de pantalla completa: un clip extra (video, GIF o imagen) que ocupa todo el overlay mientras sale la alerta. No es un
    /// sonido del botón: no se sortea, no se lista en la página ni en la extensión y no suma usos. Si no se puede mostrar, la alerta sale sin él.
    /// </summary>
    public static class SoundButtonEffects
    {
        public static readonly string[] Layers = { "behind", "front" };
        public static readonly string[] Fits = { "cover", "contain" };

        public static string? Block(ButtonEffectInput e)
        {
            if (e.SoundId == 0) return null;
            if (e.SoundId < 0) return "bad_effect";
            if (e.Volume is < 0 or > 100) return "bad_volume";
            return (e.Layer == null || Layers.Contains(e.Layer)) && (e.Fit == null || Fits.Contains(e.Fit)) ? null : "bad_effect";
        }

        /// <summary>El efecto listo para emitir, o null (sin efecto, retirado o sin archivo).</summary>
        public static async Task<EffectAlert?> ForAlertAsync(DecatronDbContext db, SoundBoardButton button, int? globalVolume)
        {
            var row = await (from e in db.SoundBoardButtonEffects
                             join s in db.SoundLibrarySounds on e.SoundId equals s.Id
                             where e.ButtonId == button.Id && s.Status != "removed"
                             select new { Effect = e, s.FilePath, s.MediaType, File = s.MediaFile == null ? null : s.MediaFile.FilePath, FileType = s.MediaFile == null ? null : s.MediaFile.FileType })
                .AsNoTracking().FirstOrDefaultAsync();
            var path = row?.File ?? row?.FilePath;
            var type = row?.FileType ?? row?.MediaType;
            if (row == null || string.IsNullOrEmpty(path) || type == "sound") return null;
            return new EffectAlert(MediaPathHelpers.ToPublicPath(path), type == "video" ? "video" : "image",
                row.Effect.WithSound ? SoundBoardTrigger.Volume(button.Volume, globalVolume, row.Effect.Volume) : 0, row.Effect.Layer, row.Effect.Fit);
        }

        /// <summary>
        /// Los efectos que se verían, por botón. Un efecto +18 hace +18 al botón, y uno con música que suena no se puede cobrar con Bits:
        /// quien lo pide lo provoca igual que si fuera el sonido.
        /// </summary>
        public static async Task<Dictionary<long, EffectFacts>> FactsAsync(DecatronDbContext db, ICollection<long> buttonIds) =>
            await (from e in db.SoundBoardButtonEffects
                   join s in db.SoundLibrarySounds on e.SoundId equals s.Id
                   where buttonIds.Contains(e.ButtonId) && s.Status != "removed" && (s.MediaFileId != null || s.FilePath != null)
                   select new { e.ButtonId, Facts = new EffectFacts(s.Adult, e.WithSound && s.Category == "music", s.Origin, s.OwnerUserId) })
                .AsNoTracking().ToDictionaryAsync(x => x.ButtonId, x => x.Facts);
    }

    public record EffectFacts(bool Adult, bool Music, string Origin, long? OwnerUserId);
}
