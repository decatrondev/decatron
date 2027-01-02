using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Decatron.Core.Models;
using Decatron.Services.Series;
using Decatron.Services.SoundLibrary;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SixLabors.ImageSharp;

namespace Decatron.Controllers
{
    /// <summary>Pestaña «Dentro de Minecraft»: el diseño de las pantallas del juego, sus imágenes y las plantillas propias del canal.</summary>
    public partial class SeriesController
    {
        private string TemplatePath(long id) => Path.Combine(AssetsPath, "templates", id.ToString());

        private static object TemplateDto(GameSeriesTemplate t) => new { t.Id, t.Name, createdAt = Utc(t.CreatedAt) };

        /// <summary>Sube una imagen o una animación: queda en PNG, con los GIF como hoja de cuadros. Se usa al guardar el diseño.</summary>
        [HttpPost("{id:long}/game-look/images"), Consumes("multipart/form-data"), RequestSizeLimit(MaxImageBytes + 64 * 1024)]
        public async Task<IActionResult> UploadGameImage(long id, IFormFile file, [FromForm] bool background)
        {
            if (file == null || file.Length == 0) return Fail("file_empty");
            if (file.Length > MaxImageBytes) return Fail("file_too_big");
            // Antes de convertir nada: que la serie sea de este canal
            if (await WithSeries(id, (_, _, _) => Task.FromResult(Result("ok"))) is not OkObjectResult) return Fail("not_found");
            await using var input = file.OpenReadStream();
            var (error, image) = await SeriesGameImages.ConvertAsync(input, background);
            if (image == null) return Fail(error);
            return await WithSeries(id, async (_, _, s) =>
            {
                CleanGameImages(s);
                if (Images(s.Id).Count(f => SeriesGameLook.IsUpload(f.Name)) >= SeriesGameLook.MaxFiles) return Fail("too_many_game_images");
                var dir = Path.Combine(AssetsPath, s.Id.ToString());
                Directory.CreateDirectory(dir);
                var name = $"game-{Guid.NewGuid():N}.png";
                await System.IO.File.WriteAllBytesAsync(Path.Combine(dir, name), image.Png);
                return Ok(new { success = true, src = name, image.Width, image.Height, image.Frames, image.Columns, image.FrameMs });
            });
        }

        private const long MaxSongBytes = 20 * 1024 * 1024;
        /// <summary>De a una: convertir una canción ocupa un procesador varios segundos.</summary>
        private static readonly System.Threading.SemaphoreSlim OneSong = new(1);

        /// <summary>Sube la canción: queda en OGG, con el volumen igualado y sin sus datos. rights: confirmó que puede usarla. Se usa al guardar el diseño.</summary>
        [HttpPost("{id:long}/game-look/music"), Consumes("multipart/form-data"), RequestSizeLimit(MaxSongBytes + 64 * 1024)]
        public async Task<IActionResult> UploadGameSong(long id, IFormFile file, [FromForm] bool rights, [FromServices] SoundMediaProcessor sounds)
        {
            if (!rights) return Fail("rights_required");
            if (file == null || file.Length == 0) return Fail("file_empty");
            if (file.Length > MaxSongBytes) return Fail("song_too_big");
            if (!SoundMediaProcessor.IsSong(file.FileName)) return Fail("file_not_song");
            if (await WithSeries(id, (_, _, _) => Task.FromResult(Result("ok"))) is not OkObjectResult) return Fail("not_found");
            var temp = Path.Combine(Path.GetTempPath(), $"series-song-{Guid.NewGuid():N}");
            var (source, ready) = (temp + Path.GetExtension(file.FileName).ToLowerInvariant(), temp + ".out.ogg");
            try
            {
                await using (var to = System.IO.File.Create(source)) await file.CopyToAsync(to);
                string error;
                int seconds;
                await OneSong.WaitAsync(HttpContext.RequestAborted);
                try { (error, seconds) = await sounds.ConvertSongAsync(source, ready); }
                finally { OneSong.Release(); }
                if (error != "ok") return Fail(error);
                return await WithSeries(id, async (_, _, s) =>
                {
                    CleanGameImages(s);
                    if (Images(s.Id).Count(f => SeriesGameLook.IsSong(f.Name)) >= SeriesGameLook.MaxSongs) return Fail("too_many_songs");
                    var dir = Path.Combine(AssetsPath, s.Id.ToString());
                    Directory.CreateDirectory(dir);
                    var name = $"game-{Guid.NewGuid():N}.ogg";
                    await using (var from = System.IO.File.OpenRead(ready))
                    await using (var to = System.IO.File.Create(Path.Combine(dir, name))) await from.CopyToAsync(to);
                    _logger.LogInformation("[Series] Canción nueva en la serie {Id}: {File}; la persona {User} confirmó que puede usarla", s.Id, name, UserId);
                    return Ok(new { success = true, src = name, name = Path.GetFileNameWithoutExtension(file.FileName), seconds });
                });
            }
            finally
            {
                foreach (var f in new[] { source, ready })
                    try { System.IO.File.Delete(f); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _logger.LogWarning(ex, "[Series] No se pudo borrar {File}", f); }
            }
        }

        /// <summary>Lo que no quedó en el diseño guardado se borra al día siguiente: mientras tanto «Deshacer» lo puede necesitar.</summary>
        private void CleanGameImages(GameSeries s)
        {
            var used = SeriesGameLook.Files(SeriesGameLook.Read(s.GameLook));
            DeleteImages(s.Id, f => f.Name.StartsWith("game-") && !used.Contains(f.Name) && f.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-1));
        }

        /// <summary>El diseño limpio, si sus imágenes están y ninguna pantalla pasa del límite de memoria.</summary>
        private (string Code, GameLookDesign? Design) CheckGameLook(JsonElement body, long seriesId)
        {
            var design = SeriesGameLook.Read(body.GetRawText());
            if (design == null) return ("invalid_game_look", null);
            var sizes = new Dictionary<string, (int, int)?>();
            foreach (var f in SeriesGameLook.Files(design))
            {
                var path = Path.Combine(AssetsPath, seriesId.ToString(), f);
                if (!System.IO.File.Exists(path)) return (SeriesGameLook.IsSong(f) ? "game_song_missing" : "game_image_missing", null);
                if (SeriesGameLook.IsSong(f)) continue;
                var info = Image.Identify(path);
                sizes[f] = (info.Width, info.Height);
            }
            return SeriesGameLook.Screens.Any(x => SeriesGameLook.Weight(design, x, f => sizes.GetValueOrDefault(f) ?? SeriesGameLook.KnownSize(f)) > SeriesGameLook.MaxScreenBytes) ? ("game_look_heavy", null) : ("ok", design);
        }

        [HttpPut("{id:long}/game-look"), RequestSizeLimit(SeriesGameLook.MaxJson * 2)]
        public Task<IActionResult> SaveGameLook(long id, [FromBody] JsonElement body) => WithSeries(id, async (_, c, s) =>
        {
            var (code, design) = CheckGameLook(body, s.Id);
            if (design == null) return Fail(code);
            s.GameLook = SeriesGameLook.Write(design);
            s.UpdatedAt = c.Now;
            await c.Db.SaveChangesAsync();
            CleanGameImages(s);
            return Ok(new { success = true, gameLook = design });
        });

        [HttpDelete("{id:long}/game-look")]
        public Task<IActionResult> RemoveGameLook(long id) => WithSeries(id, async (_, c, s) =>
        {
            s.GameLook = null;
            s.UpdatedAt = c.Now;
            await c.Db.SaveChangesAsync();
            DeleteImages(s.Id, f => f.Name.StartsWith("game-"));
            return Result("ok");
        });

        // ── Plantillas propias ──

        [HttpGet("game-templates")]
        public Task<IActionResult> GameTemplates() => With(async (_, c) =>
            Ok(new { success = true, max = SeriesGameLook.MaxTemplates, templates = (await SeriesTemplates.ListAsync(c.Db, c.OwnerId)).Select(TemplateDto) }));

        public sealed record TemplateBody(string? Name, JsonElement Design);

        /// <summary>Guarda el diseño que está en el editor como plantilla del canal, con una copia de sus imágenes.</summary>
        [HttpPost("{id:long}/game-templates"), RequestSizeLimit(SeriesGameLook.MaxJson * 2)]
        public Task<IActionResult> AddGameTemplate(long id, [FromBody] TemplateBody body) => WithSeries(id, async (_, c, s) =>
        {
            var (code, design) = CheckGameLook(body.Design, s.Id);
            if (design == null) return Fail(code);
            (code, var t) = await SeriesTemplates.AddAsync(c.Db, c.OwnerId, body.Name, design, c.Now);
            if (t == null) return Fail(code);
            CopyImages(SeriesGameLook.Files(design), Path.Combine(AssetsPath, s.Id.ToString()), TemplatePath(t.Id));
            return Ok(new { success = true, templates = (await SeriesTemplates.ListAsync(c.Db, c.OwnerId)).Select(TemplateDto) });
        });

        /// <summary>Trae una plantilla propia al editor de esta serie. No guarda el diseño: eso lo hace «Guardar».</summary>
        [HttpPost("{id:long}/game-templates/{templateId:long}/use")]
        public Task<IActionResult> UseGameTemplate(long id, long templateId) => WithSeries(id, async (_, c, s) =>
        {
            var t = await SeriesTemplates.FindAsync(c.Db, c.OwnerId, templateId);
            var design = SeriesGameLook.Read(t?.Design);
            if (design == null) return Fail("not_found");
            CleanGameImages(s);
            CopyImages(SeriesGameLook.Files(design), TemplatePath(templateId), Path.Combine(AssetsPath, s.Id.ToString()));
            return Ok(new { success = true, design });
        });

        [HttpDelete("game-templates/{templateId:long}")]
        public Task<IActionResult> DeleteGameTemplate(long templateId) => With(async (_, c) =>
        {
            if (!await SeriesTemplates.DeleteAsync(c.Db, c.OwnerId, templateId)) return Fail("not_found");
            try { if (Directory.Exists(TemplatePath(templateId))) Directory.Delete(TemplatePath(templateId), true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _logger.LogWarning(ex, "[Series] No se pudieron borrar las imágenes de la plantilla {Id}", templateId); }
            return Ok(new { success = true, templates = (await SeriesTemplates.ListAsync(c.Db, c.OwnerId)).Select(TemplateDto) });
        });

        /// <summary>El nombre es al azar y el contenido no cambia: si ya está, solo se renueva su fecha para que la limpieza no se la lleve.</summary>
        private static void CopyImages(IEnumerable<string> files, string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var f in files)
            {
                var (source, target) = (Path.Combine(from, f), Path.Combine(to, f));
                if (!System.IO.File.Exists(target) && System.IO.File.Exists(source)) System.IO.File.Copy(source, target);
                if (System.IO.File.Exists(target)) System.IO.File.SetLastWriteTimeUtc(target, DateTime.UtcNow);
            }
        }
    }
}
