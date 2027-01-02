using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Decatron.Core.Models;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Services.Series
{
    /// <summary>Un problema que encontró la revisión del panel. Level: block (no abre) | warn (puede que no).</summary>
    public sealed record PackProblem(string Level, string Code, string Mod, string? Other, string? Need, string? Has);

    /// <summary>
    /// Versiones del modpack propio de una serie: un borrador como máximo y las últimas publicadas, para poder volver a una anterior.
    /// Las operaciones devuelven los archivos de disco que ya no hacen falta; los borra quien las llama, después de guardar.
    /// </summary>
    public static class SeriesPacks
    {
        public const int Keep = 3, MaxProblems = 200;
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
        private static readonly HashSet<string> Codes = new() { "needs", "version", "breaks", "duplicate", "mc", "mc_maybe", "loader", "conflicts", "wrong_loader", "other_mc", "needs_maybe" };

        public static Task<List<GameSeriesPack>> ListAsync(DecatronDbContext db, long seriesId) =>
            db.GameSeriesPacks.AsNoTracking().Where(p => p.SeriesId == seriesId).OrderByDescending(p => p.Number).ToListAsync();

        public static Task<GameSeriesPack?> FindAsync(DecatronDbContext db, long seriesId, long id) =>
            db.GameSeriesPacks.FirstOrDefaultAsync(p => p.Id == id && p.SeriesId == seriesId);

        public static List<PackFile> Files(GameSeriesPack p) => Read<PackFile>(p.Files);
        public static List<PackProblem> Problems(GameSeriesPack p) => Read<PackProblem>(p.Problems);

        private static List<T> Read<T>(string json)
        {
            try { return JsonSerializer.Deserialize<List<T>>(json, Json) ?? new(); }
            catch (JsonException) { return new(); }
        }

        /// <summary>Los que impiden abrir, primero; lo desconocido se descarta.</summary>
        public static List<PackProblem> CleanProblems(IEnumerable<PackProblem?>? list)
        {
            static string? Line(string? s) => string.IsNullOrWhiteSpace(s) ? null : SeriesRules.CleanLine(s, 120);
            return (list ?? Array.Empty<PackProblem?>()).Where(p => p != null && p.Level is "block" or "warn" && Codes.Contains(p!.Code ?? "") && Line(p.Mod) != null)
                .OrderBy(p => p!.Level == "block" ? 0 : 1).Take(MaxProblems).Select(p => new PackProblem(p!.Level, p.Code, Line(p.Mod)!, Line(p.Other), Line(p.Need), Line(p.Has))).ToList();
        }

        /// <summary>¿Confirmó, uno por uno, que puede repartir todo lo que no está en Modrinth?</summary>
        public static bool HasRights(PackContent pack, IEnumerable<string>? rights)
        {
            var ok = new HashSet<string>(rights ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            return pack.Files.Where(f => f.Own).All(f => ok.Contains(f.Sha1));
        }

        /// <summary>Guarda el borrador; si había otro, lo reemplaza.</summary>
        public static async Task<(GameSeriesPack Pack, List<string> Gone)> SaveDraftAsync(DecatronDbContext db, GameSeries s, PackContent content, string? name, string? note,
            IReadOnlyCollection<PackProblem> problems, string file, long size, string sha1, long by, DateTime now)
        {
            var old = await db.GameSeriesPacks.Where(p => p.SeriesId == s.Id && p.PublishedAt == null).ToListAsync();
            var number = old.Count > 0 ? old.Min(p => p.Number) : 1 + (await db.GameSeriesPacks.Where(p => p.SeriesId == s.Id).MaxAsync(p => (int?)p.Number) ?? 0);
            db.GameSeriesPacks.RemoveRange(old);
            await db.SaveChangesAsync();
            var title = SeriesRules.CleanLine(name, 80);
            var pack = new GameSeriesPack
            {
                SeriesId = s.Id, Number = number, Name = title.Length > 0 ? title : content.Name.Length > 0 ? content.Name : s.Name, Note = SeriesRules.CleanText(note, 500),
                McVersion = content.McVersion, Loader = content.Loader, LoaderVersion = content.LoaderVersion, File = file, Size = size, Sha1 = sha1,
                Files = JsonSerializer.Serialize(content.Files, Json), Problems = JsonSerializer.Serialize(problems, Json), Blocking = problems.Count(p => p.Level == "block"), UploadedBy = by, CreatedAt = now,
            };
            db.GameSeriesPacks.Add(pack);
            await db.SaveChangesAsync();
            return (pack, old.Select(p => p.File).ToList());
        }

        /// <summary>Publica el borrador, o vuelve a una versión anterior. Code: ok | not_found | pack_not_tested (la revisión dice que no abre y nadie lo probó).</summary>
        public static async Task<(string Code, List<string> Gone)> PublishAsync(DecatronDbContext db, GameSeries s, long packId, DateTime now)
        {
            var all = await db.GameSeriesPacks.Where(p => p.SeriesId == s.Id).ToListAsync();
            var pack = all.FirstOrDefault(p => p.Id == packId);
            if (pack == null) return ("not_found", new());
            if (pack.PublishedAt == null && pack.Blocking > 0 && pack.TestedAt == null) return ("pack_not_tested", new());
            pack.PublishedAt = now;
            (s.OwnPackId, s.PackProjectId, s.PackVersionId, s.PackTitle, s.PackVersionName) = (pack.Id, null, null, pack.Name, $"v{pack.Number}");
            (s.McVersion, s.Loader, s.UpdatedAt) = (pack.McVersion, pack.Loader, now);
            var gone = all.Where(p => p.PublishedAt != null && p.Id != pack.Id).OrderByDescending(p => p.PublishedAt).ThenByDescending(p => p.Number).Skip(Keep - 1).ToList();
            db.GameSeriesPacks.RemoveRange(gone);
            await db.SaveChangesAsync();
            return ("ok", gone.Select(p => p.File).ToList());
        }

        /// <summary>Borra un borrador o una versión anterior. Code: ok | not_found | pack_in_use.</summary>
        public static async Task<(string Code, List<string> Gone)> DeleteAsync(DecatronDbContext db, GameSeries s, long packId)
        {
            var pack = await FindAsync(db, s.Id, packId);
            if (pack == null) return ("not_found", new());
            if (s.OwnPackId == pack.Id) return ("pack_in_use", new());
            db.GameSeriesPacks.Remove(pack);
            await db.SaveChangesAsync();
            return ("ok", new() { pack.File });
        }

        /// <summary>La serie deja de usar su modpack; las versiones siguen guardadas y se pueden volver a publicar.</summary>
        public static async Task StopAsync(DecatronDbContext db, GameSeries s, DateTime now)
        {
            if (s.OwnPackId == null) return;
            (s.OwnPackId, s.PackTitle, s.PackVersionName, s.UpdatedAt) = (null, null, null, now);
            await db.SaveChangesAsync();
        }

        /// <summary>El streamer la abrió en su launcher y llegó al juego.</summary>
        public static async Task<string> TestedAsync(DecatronDbContext db, long seriesId, long packId, DateTime now)
        {
            var pack = await FindAsync(db, seriesId, packId);
            if (pack == null) return "not_found";
            pack.TestedAt ??= now;
            await db.SaveChangesAsync();
            return "ok";
        }
    }
}
