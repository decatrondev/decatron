using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.Series
{
    /// <summary>El modpack elegido, ya comprobado con Modrinth.</summary>
    public sealed record SeriesPack(string ProjectId, string VersionId, string Title, string VersionName, IReadOnlyList<string> McVersions, string Loader);

    public sealed record PackHit(string ProjectId, string Title, string Description, string? IconUrl, long Downloads);
    public sealed record PackVersion(string Id, string Name, string Channel, DateTime Published, IReadOnlyList<string> McVersions, string Loader);

    public sealed record ModDep(string ProjectId, string Type, string Title);

    /// <summary>Un archivo que Modrinth reconoce por su huella.</summary>
    public sealed record ModFile(string ProjectId, string VersionId, string Title, string Url, string FileName, long Size, string Sha512, string Client, string Server,
        IReadOnlyList<string> GameVersions, IReadOnlyList<string> Loaders, IReadOnlyList<ModDep> Deps);

    /// <summary>Busca modpacks en Modrinth (solo lectura, con caché). Devuelve null si Modrinth no responde.</summary>
    public sealed class ModrinthPacks
    {
        private const string Api = "https://api.modrinth.com/v2";
        private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(10);
        private readonly IHttpClientFactory _http;
        private readonly IMemoryCache _cache;
        private readonly ILogger<ModrinthPacks> _logger;

        public ModrinthPacks(IHttpClientFactory http, IMemoryCache cache, ILogger<ModrinthPacks> logger) { _http = http; _cache = cache; _logger = logger; }

        /// <summary>El primer loader del modpack que el launcher conoce; «vanilla» si no lleva ninguno.</summary>
        public static string LoaderOf(JsonElement version)
        {
            var known = Strings(version, "loaders").Concat(Strings(version, "mrpack_loaders")).FirstOrDefault(l => l != "vanilla" && SeriesRules.Loaders.Contains(l));
            return known ?? "vanilla";
        }

        private static IEnumerable<string> Strings(JsonElement e, string name) =>
            e.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0) : Array.Empty<string>();

        private static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

        public static PackVersion ReadVersion(JsonElement v) => new(Str(v, "id"), Cut(Str(v, "name").Length > 0 ? Str(v, "name") : Str(v, "version_number"), 120), Str(v, "version_type"),
            v.TryGetProperty("date_published", out var d) && d.TryGetDateTime(out var at) ? at.ToUniversalTime() : DateTime.MinValue,
            Strings(v, "game_versions").Where(SeriesRules.IsMcVersion).ToList(), LoaderOf(v));

        private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];

        private async Task<(bool Ok, JsonElement? Body)> GetAsync(string path, CancellationToken ct)
        {
            if (_cache.TryGetValue("series-modrinth:" + path, out JsonElement? hit)) return (true, hit);
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(10));
                using var req = new HttpRequestMessage(HttpMethod.Get, Api + path);
                req.Headers.TryAddWithoutValidation("User-Agent", "decatron-series/1.0");
                using var res = await _http.CreateClient().SendAsync(req, cts.Token);
                JsonElement? body = null;
                if (res.StatusCode != HttpStatusCode.NotFound)
                {
                    if (!res.IsSuccessStatusCode) { _logger.LogWarning("[Series] Modrinth respondió {Status}", (int)res.StatusCode); return (false, null); }
                    using var doc = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync(cts.Token), cancellationToken: cts.Token);
                    body = doc.RootElement.Clone();
                }
                _cache.Set("series-modrinth:" + path, body, Ttl);
                return (true, body);
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
            {
                _logger.LogWarning(ex, "[Series] Modrinth no respondió");
                return (false, null);
            }
        }

        public const int MaxHashes = 1500;

        /// <summary>De quién es cada archivo, por su SHA-1. Solo vuelven los que Modrinth conoce; null si Modrinth no responde.</summary>
        public async Task<Dictionary<string, ModFile>?> LookupAsync(IReadOnlyCollection<string> hashes, CancellationToken ct)
        {
            var versions = new Dictionary<string, JsonElement>();
            foreach (var part in hashes.Chunk(300))
            {
                var body = await SendAsync(new HttpRequestMessage(HttpMethod.Post, Api + "/version_files") { Content = JsonContent.Create(new { hashes = part, algorithm = "sha1" }) }, ct);
                if (body is not { ValueKind: JsonValueKind.Object } found) return null;
                foreach (var v in found.EnumerateObject()) versions[v.Name] = v.Value;
            }
            static IEnumerable<JsonElement> Deps(JsonElement v) => v.TryGetProperty("dependencies", out var d) && d.ValueKind == JsonValueKind.Array ? d.EnumerateArray().Where(x => Str(x, "project_id").Length > 0) : Array.Empty<JsonElement>();
            var projects = new Dictionary<string, JsonElement>();
            foreach (var part in versions.Values.SelectMany(v => Deps(v).Select(d => Str(d, "project_id")).Append(Str(v, "project_id"))).Where(SeriesRules.IsModrinthId).Distinct().Chunk(200))
            {
                var body = await SendAsync(new HttpRequestMessage(HttpMethod.Get, $"{Api}/projects?ids={Uri.EscapeDataString(JsonSerializer.Serialize(part))}"), ct);
                if (body is not { ValueKind: JsonValueKind.Array } list) return null;
                foreach (var p in list.EnumerateArray()) projects[Str(p, "id")] = p;
            }
            string Title(string id) => projects.TryGetValue(id, out var p) ? Cut(Str(p, "title"), 120) : id;
            var result = new Dictionary<string, ModFile>();
            foreach (var (hash, v) in versions)
            {
                var file = v.GetProperty("files").EnumerateArray().FirstOrDefault(f => f.TryGetProperty("hashes", out var h) && Str(h, "sha1") == hash);
                if (file.ValueKind != JsonValueKind.Object || !Str(file, "url").StartsWith("https://cdn.modrinth.com/data/")) continue;
                var id = Str(v, "project_id");
                projects.TryGetValue(id, out var project);
                string Side(string name) => project.ValueKind == JsonValueKind.Object ? Str(project, name) : "";
                result[hash] = new ModFile(id, Str(v, "id"), projects.ContainsKey(id) ? Title(id) : Str(file, "filename"), Str(file, "url"), Str(file, "filename"), file.GetProperty("size").GetInt64(), Str(file.GetProperty("hashes"), "sha512"),
                    Side("client_side"), Side("server_side"), Strings(v, "game_versions").ToList(), Strings(v, "loaders").ToList(),
                    Deps(v).Select(d => new ModDep(Str(d, "project_id"), Str(d, "dependency_type"), Title(Str(d, "project_id")))).ToList());
            }
            return result;
        }

        private async Task<JsonElement?> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            using (req)
                try
                {
                    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    cts.CancelAfter(TimeSpan.FromSeconds(25));
                    req.Headers.TryAddWithoutValidation("User-Agent", "decatron-series/1.0");
                    using var res = await _http.CreateClient().SendAsync(req, cts.Token);
                    if (!res.IsSuccessStatusCode) { _logger.LogWarning("[Series] Modrinth respondió {Status} al buscar mods", (int)res.StatusCode); return null; }
                    using var doc = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync(cts.Token), cancellationToken: cts.Token);
                    return doc.RootElement.Clone();
                }
                catch (Exception ex) when (ex is HttpRequestException or JsonException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
                {
                    _logger.LogWarning(ex, "[Series] Modrinth no respondió al buscar mods");
                    return null;
                }
        }

        public async Task<List<PackHit>?> SearchAsync(string? query, CancellationToken ct)
        {
            var q = Cut((query ?? "").Trim(), 80);
            var facets = Uri.EscapeDataString("[[\"project_type:modpack\"]]");
            var (ok, body) = await GetAsync($"/search?limit=12&facets={facets}&query={Uri.EscapeDataString(q)}", ct);
            if (!ok) return null;
            if (body is not { } root || !root.TryGetProperty("hits", out var hits)) return new();
            return hits.EnumerateArray().Select(h =>
            {
                var icon = Str(h, "icon_url");
                return new PackHit(Str(h, "project_id"), Str(h, "title"), Str(h, "description"), icon.StartsWith("https://cdn.modrinth.com/") ? icon : null,
                    h.TryGetProperty("downloads", out var d) && d.TryGetInt64(out var n) ? n : 0);
            }).Where(h => SeriesRules.IsModrinthId(h.ProjectId)).ToList();
        }

        /// <summary>Versiones de un modpack, la más nueva primero (máximo 60).</summary>
        public async Task<List<PackVersion>?> VersionsAsync(string projectId, CancellationToken ct)
        {
            if (!SeriesRules.IsModrinthId(projectId)) return new();
            var (ok, body) = await GetAsync($"/project/{projectId}/version", ct);
            if (!ok) return null;
            if (body is not { ValueKind: JsonValueKind.Array } list) return new();
            return list.EnumerateArray().Select(ReadVersion).Where(v => v.McVersions.Count > 0).OrderByDescending(v => v.Published).Take(60).ToList();
        }

        /// <summary>Comprueba el modpack elegido. Code: ok | pack_not_found | modrinth_down.</summary>
        public async Task<(string Code, SeriesPack? Pack)> ResolveAsync(string? projectId, string? versionId, CancellationToken ct)
        {
            if (!SeriesRules.IsModrinthId(projectId) || !SeriesRules.IsModrinthId(versionId)) return ("pack_not_found", null);
            var project = GetAsync($"/project/{projectId}", ct);
            var version = GetAsync($"/version/{versionId}", ct);
            await Task.WhenAll(project, version);
            if (!project.Result.Ok || !version.Result.Ok) return ("modrinth_down", null);
            if (project.Result.Body is not { } p || version.Result.Body is not { } v) return ("pack_not_found", null);
            if (Str(p, "project_type") != "modpack" || Str(v, "project_id") != Str(p, "id")) return ("pack_not_found", null);
            var read = ReadVersion(v);
            if (read.McVersions.Count == 0) return ("pack_not_found", null);
            return ("ok", new SeriesPack(Str(p, "id"), read.Id, Cut(Str(p, "title"), 120), read.Name, read.McVersions, read.Loader));
        }
    }
}
