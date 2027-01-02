using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Core.Models;
using Decatron.Services.Accounts;
using Decatron.Services.Series;
using Microsoft.AspNetCore.Mvc;

namespace Decatron.Controllers
{
    /// <summary>
    /// Modpack propio (pestaña «Juego»). El panel lee el archivo en el navegador y sube solo un paquete liviano, por partes. Lo maneja únicamente
    /// el dueño del canal: son programas que correrán en la PC de cada jugador.
    /// </summary>
    public partial class SeriesController
    {
        private const int PartBytes = 8 * 1024 * 1024;
        /// <summary>De a uno: revisar un paquete grande lee todo el archivo.</summary>
        private static readonly SemaphoreSlim OnePack = new(1);

        private static object PackDto(GameSeriesPack p) => new
        {
            p.Id, p.Number, p.Name, p.Note, p.McVersion, p.Loader, p.LoaderVersion, p.Size, p.Blocking, problems = SeriesPacks.Problems(p), mods = SeriesPacks.Files(p).Count, own = SeriesPacks.Files(p).Where(f => f.Own).Select(f => f.Path),
            testedAt = Utc(p.TestedAt), publishedAt = Utc(p.PublishedAt), createdAt = Utc(p.CreatedAt),
        };

        private Task<IActionResult> WithOwnSeries(long id, Func<SeriesContext, GameSeries, Task<IActionResult>> work) =>
            WithSeries(id, (a, c, s) => IsOwner(a) ? work(c, s) : Task.FromResult(Fail("owner_only")));

        private async Task<IActionResult> PacksAsync(SeriesContext c, GameSeries s) =>
            Ok(new { success = true, packs = (await SeriesPacks.ListAsync(c.Db, s.Id)).Select(PackDto), s.OwnPackId, s.PackProjectId, s.PackVersionId, s.PackTitle, s.PackVersionName, s.McVersion, s.Loader });

        private void DeletePackFiles(long seriesId, IEnumerable<string> files)
        {
            foreach (var f in files)
                try { System.IO.File.Delete(SeriesPackDisk.PathOf(_config, seriesId, f)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _logger.LogWarning(ex, "[Series] No se pudo borrar el modpack {File} de la serie {Id}", f, seriesId); }
        }

        private void DeletePacks(long seriesId)
        {
            var dir = SeriesPackDisk.Folder(_config, seriesId);
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _logger.LogWarning(ex, "[Series] No se pudieron borrar los modpacks de la serie {Id}", seriesId); }
        }

        public sealed record LookupBody(List<string>? Hashes);

        /// <summary>Qué archivos conoce Modrinth, por su huella: esos no se suben.</summary>
        [HttpPost("{id:long}/pack/lookup"), RequestSizeLimit(256 * 1024)]
        public async Task<IActionResult> LookupMods(long id, [FromBody] LookupBody body, CancellationToken ct)
        {
            var hashes = (body.Hashes ?? new()).Where(h => h is { Length: 40 } && h.All(char.IsAsciiHexDigitLower)).Distinct().ToList();
            if (hashes.Count > ModrinthPacks.MaxHashes) return Fail("pack_too_many");
            var allowed = await WithOwnSeries(id, (_, _) => Task.FromResult(Result("ok")));
            if (allowed is not OkObjectResult) return allowed;
            var files = hashes.Count == 0 ? new() : await _packs.LookupAsync(hashes, ct);
            return files == null ? Fail("modrinth_down") : Ok(new { success = true, files });
        }

        /// <summary>Recibe el archivo por partes. offset 0 empieza de nuevo; cada parte va justo después de la anterior.</summary>
        [HttpPost("{id:long}/pack/upload"), Consumes("application/octet-stream"), RequestSizeLimit(PartBytes + 1024)]
        public async Task<IActionResult> UploadPack(long id, [FromQuery] Guid upload, [FromQuery] long offset, CancellationToken ct)
        {
            if (upload == Guid.Empty || offset < 0) return Fail("upload_lost");
            var allowed = await WithOwnSeries(id, (_, _) => Task.FromResult(Result("ok")));
            if (allowed is not OkObjectResult) return allowed;
            // Se recibe entera antes de tomar el turno del canal: una conexión lenta no detiene lo demás
            using var part = new MemoryStream();
            await Request.Body.CopyToAsync(part, ct);
            part.Position = 0;
            return await WithOwnSeries(id, async (c, s) =>
            {
                if (SeriesPackDisk.IsFull(_config)) return Fail("server_full");
                if (offset == 0) SeriesPackDisk.Begin(_config, s.Id);
                var path = SeriesPackDisk.PartPath(_config, s.Id, upload);
                var have = System.IO.File.Exists(path) ? new FileInfo(path).Length : 0;
                if (have != offset) return Fail("upload_lost");
                if (have + part.Length > c.Limits.MaxPackMb * 1024L * 1024) { System.IO.File.Delete(path); return Fail("pack_too_big"); }
                await using (var to = new FileStream(path, FileMode.Append, FileAccess.Write)) await part.CopyToAsync(to);
                return Ok(new { success = true, received = have + part.Length });
            });
        }

        /// <summary>rights: huellas de lo que no está en Modrinth y que confirmó, uno por uno, que puede repartir.</summary>
        public sealed record PackBody(Guid Upload, string? Name, string? Note, List<PackProblem?>? Problems, List<string>? Rights);

        /// <summary>Comprueba lo subido y lo guarda como borrador. Los jugadores no lo ven hasta publicarlo.</summary>
        [HttpPost("{id:long}/pack"), RequestSizeLimit(1024 * 1024)]
        public async Task<IActionResult> SavePack(long id, [FromBody] PackBody body, CancellationToken ct)
        {
            var allowed = await WithOwnSeries(id, (_, _) => Task.FromResult(Result("ok")));
            if (allowed is not OkObjectResult) return allowed;
            var temp = SeriesPackDisk.PartPath(_config, id, body.Upload);
            if (body.Upload == Guid.Empty || !System.IO.File.Exists(temp)) return Fail("upload_lost");
            string code, sha1;
            PackContent? content;
            long size;
            await OnePack.WaitAsync(ct);
            try
            {
                await using var file = System.IO.File.OpenRead(temp);
                size = file.Length;
                sha1 = Convert.ToHexString(await SHA1.HashDataAsync(file, ct)).ToLowerInvariant();
                file.Position = 0;
                (code, content) = await Task.Run(() => SeriesPackFile.Read(file), ct);
            }
            finally { OnePack.Release(); }
            if (content == null)
            {
                System.IO.File.Delete(temp);
                return Fail(code);
            }
            if (!SeriesPacks.HasRights(content, body.Rights)) return Fail("pack_rights");
            return await WithOwnSeries(id, async (c, s) =>
            {
                // Mientras se revisaba pudo empezar otra subida
                if (!System.IO.File.Exists(temp) || new FileInfo(temp).Length != size) return Fail("upload_lost");
                var name = $"{Guid.NewGuid():N}.mrpack";
                System.IO.File.Move(temp, SeriesPackDisk.PathOf(_config, s.Id, name));
                GameSeriesPack pack;
                List<string> gone;
                try { (pack, gone) = await SeriesPacks.SaveDraftAsync(c.Db, s, content, body.Name, body.Note, SeriesPacks.CleanProblems(body.Problems), name, size, sha1, UserId, c.Now); }
                catch { DeletePackFiles(s.Id, new[] { name }); throw; }
                DeletePackFiles(s.Id, gone);
                _logger.LogInformation("[Series] Modpack v{Number} en la serie {Id}: {Mods} archivos, {Own} fuera de Modrinth; la persona {User} confirmó que puede repartirlos", pack.Number, s.Id, content.Files.Count, content.Files.Count(f => f.Own), UserId);
                return await PacksAsync(c, s);
            });
        }

        /// <summary>Publica el borrador o vuelve a una versión anterior.</summary>
        [HttpPost("{id:long}/pack/{packId:long}/publish")]
        public Task<IActionResult> PublishPack(long id, long packId) => WithOwnSeries(id, async (c, s) =>
        {
            var (code, gone) = await SeriesPacks.PublishAsync(c.Db, s, packId, c.Now);
            DeletePackFiles(s.Id, gone);
            return code == "ok" ? await PacksAsync(c, s) : Fail(code);
        });

        [HttpDelete("{id:long}/pack/{packId:long}")]
        public Task<IActionResult> DeletePack(long id, long packId) => WithOwnSeries(id, async (c, s) =>
        {
            var (code, gone) = await SeriesPacks.DeleteAsync(c.Db, s, packId);
            DeletePackFiles(s.Id, gone);
            return code == "ok" ? await PacksAsync(c, s) : Fail(code);
        });

        /// <summary>La serie deja de usar su modpack. Las versiones siguen guardadas.</summary>
        [HttpPost("{id:long}/pack/stop")]
        public Task<IActionResult> StopPack(long id) => WithOwnSeries(id, async (c, s) =>
        {
            await SeriesPacks.StopAsync(c.Db, s, c.Now);
            return await PacksAsync(c, s);
        });

        [HttpGet("{id:long}/pack/{packId:long}/file")]
        public Task<IActionResult> DownloadPack(long id, long packId) => WithOwnSeries(id, async (c, s) =>
        {
            var p = await SeriesPacks.FindAsync(c.Db, s.Id, packId);
            var path = p == null ? null : SeriesPackDisk.PathOf(_config, s.Id, p.File);
            return path == null || !System.IO.File.Exists(path) ? Fail("not_found") : PhysicalFile(path, "application/x-modrinth-modpack+zip", $"{p!.Name} v{p.Number}.mrpack");
        });
    }
}
