using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Attributes;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Services.Accounts;
using Decatron.Services.LiveTranslation;
using Decatron.Services.Series;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.Processing;

namespace Decatron.Controllers
{
    /// <summary>
    /// Panel de las Series de Minecraft (/features/series): crear y editar la serie, quién entra, solicitudes, jugadores y bloqueos.
    /// Streamer, moderadores y Lead Moderators (nivel «moderación» del panel). Las series son de la fila principal de la cuenta.
    /// El rol de cada persona nunca se devuelve: solo si el requisito no se pudo comprobar.
    /// </summary>
    [ApiController]
    [Authorize]
    [Route("api/series")]
    [RequiresModule("module.series")]
    [RequirePermission("moderation")]
    public partial class SeriesController : ControllerBase
    {
        private const long MaxImageBytes = 8 * 1024 * 1024;

        private readonly SeriesService _series;
        private readonly ModrinthPacks _packs;
        private readonly AccountChannelResolver _accounts;
        private readonly StreamerRoleService _roles;
        private readonly IConfiguration _config;
        private readonly ILogger<SeriesController> _logger;

        public SeriesController(SeriesService series, ModrinthPacks packs, AccountChannelResolver accounts, StreamerRoleService roles, IConfiguration config, ILogger<SeriesController> logger)
        {
            _series = series; _packs = packs; _accounts = accounts; _roles = roles; _config = config; _logger = logger;
        }

        private string AssetsPath => _config["Series:AssetsPath"] ?? "/var/www/html/decatron/series-assets";
        private long UserId => long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var n) ? n : 0;

        private long SessionChannelId()
        {
            var sessionChannelId = HttpContext.Session.GetString("ActiveChannelId");
            if (!string.IsNullOrEmpty(sessionChannelId) && long.TryParse(sessionChannelId, out var sessionId)) return sessionId;
            if (long.TryParse(User.FindFirst("ChannelOwnerId")?.Value, out var claimId)) return claimId;
            return UserId;
        }

        private IActionResult Fail(string code) => code switch
        {
            "not_found" => NotFound(new { success = false, error = code }),
            "owner_only" => StatusCode(403, new { success = false, error = code }),
            "modrinth_down" or "discord_down" => StatusCode(503, new { success = false, error = code }),
            _ => BadRequest(new { success = false, error = code }),
        };

        private IActionResult Result(string code) => code == "ok" ? Ok(new { success = true }) : Fail(code);

        /// <summary>Cuenta del canal activo, o null si las series todavía no están abiertas para él.</summary>
        private async Task<AccountChannels?> OwnerAsync()
        {
            var account = await _accounts.ResolveByUserIdAsync(SessionChannelId());
            return account != null && _series.IsAvailable(account.Principal.Login) ? account : null;
        }

        private async Task<IActionResult> With(Func<AccountChannels, SeriesContext, Task<IActionResult>> work)
        {
            var account = await OwnerAsync();
            if (account == null) return Fail("not_found");
            return await _series.RunAsync(account.Principal.UserId, c => work(account, c));
        }

        private Task<IActionResult> WithSeries(long id, Func<AccountChannels, SeriesContext, GameSeries, Task<IActionResult>> work) => With(async (a, c) =>
        {
            var s = await SeriesStore.FindAsync(c.Db, c.OwnerId, id);
            return s == null ? Fail("not_found") : await work(a, c, s);
        });

        // La base guarda UTC sin zona: se marca para que el navegador muestre la hora de cada persona
        private static DateTime? Utc(DateTime? d) => d == null ? null : DateTime.SpecifyKind(d.Value, DateTimeKind.Utc);
        private static DateTime? ToUtc(DateTime? d) => d?.Kind == DateTimeKind.Local ? d.Value.ToUniversalTime() : Utc(d);

        private static object SummaryDto(GameSeries s, IReadOnlyDictionary<(long, string), int> counts) => new
        {
            s.Id, s.Code, s.Name, s.ImageUrl, s.Status, s.Visibility, s.MaxPlayers, s.McVersion, s.Loader, s.PackTitle,
            startsAt = Utc(s.StartsAt), endsAt = Utc(s.EndsAt), hasAddress = s.ServerAddress != null,
            accepted = counts.GetValueOrDefault((s.Id, SeriesRules.Accepted)), pending = counts.GetValueOrDefault((s.Id, SeriesRules.Pending)),
        };

        /// <summary>La dirección del servidor solo la ve y la cambia el dueño del canal, con cualquiera de sus cuentas. Los moderadores no.</summary>
        private bool IsOwner(AccountChannels a) => a.Members.Any(m => m.UserId == UserId);

        private static object DetailDto(GameSeries s, bool owner) => new
        {
            s.Id, s.Code, s.Name, s.Description, s.ImageUrl, s.BannerUrl, bannerDesign = SeriesBanner.Read(s.BannerDesign, s.Id),
            s.LogoUrl, s.BackgroundUrl, accent = s.Accent ?? "", links = SeriesLook.Read(s.Links), sponsors = SeriesSponsors.Read(s.Sponsors, s.Id),
            s.Status, s.Visibility, s.MaxPlayers, startsAt = Utc(s.StartsAt), endsAt = Utc(s.EndsAt),
            s.McVersion, s.Loader, s.PackProjectId, s.PackVersionId, s.PackTitle, s.PackVersionName, s.OwnPackId, serverAddress = owner ? s.ServerAddress : null, hasAddress = s.ServerAddress != null, canSeeAddress = owner, s.Rules, s.Question,
            entry = SeriesRules.ReadEntry(s.Entry), gateMessages = SeriesGateMessages.Read(s.GateMessages), gameLook = SeriesGameLook.Read(s.GameLook),
            s.PublicPlayers, livesAt = Utc(s.LivesAt), notices = SeriesNotices.Read(s.Notices),
        };

        private static object MemberDto(GameSeriesMember m) => new
        {
            m.Id, m.Platform, m.Login, m.DisplayName, m.McName, m.Answer, m.NeedsCheck, m.Status, m.Lives, m.Deaths, outSince = Utc(m.OutSince), m.Recovered, m.HideChannel, requestedAt = Utc(m.RequestedAt), decidedAt = Utc(m.DecidedAt),
        };

        private static object NewsDto(GameSeriesNews n) => new { n.Id, n.Title, n.Body, n.ImageUrl, n.Pinned, createdAt = Utc(n.CreatedAt) };

        private static object? GateDto(GameSeriesGate? g, DateTime now) => g == null ? null : new
        {
            g.KeyHint, createdAt = Utc(g.CreatedAt), lastSeenAt = Utc(g.LastSeenAt), connected = SeriesGate.IsConnected(g, now), g.ModVersion, g.McVersion, g.Loader, g.Online,
        };

        // ── Lectura ──

        /// <summary>¿Se muestran las series en este canal? (tarjeta de Funciones)</summary>
        [HttpGet("available")]
        public async Task<IActionResult> Available() => Ok(new { success = true, available = await OwnerAsync() != null });

        /// <summary>Series del canal, límites del plan, bloqueos y qué roles se pueden comprobar hoy en Twitch.</summary>
        [HttpGet]
        public async Task<IActionResult> List()
        {
            var account = await OwnerAsync();
            if (account == null) return Fail("not_found");
            var levels = await _roles.GetAvailabilityAsync(account.Principal.UserId);
            return await _series.RunAsync<IActionResult>(account.Principal.UserId, async c =>
            {
                var list = await SeriesStore.ListAsync(c.Db, c.OwnerId);
                var counts = await SeriesStore.CountsAsync(c.Db, list.Select(s => s.Id).ToList());
                var blocks = await SeriesStore.BlocksAsync(c.Db, c.OwnerId);
                return Ok(new
                {
                    success = true,
                    channel = account.Principal.Login, hasTwitch = account.HasTwitch, hasKick = account.HasKick,
                    limits = new { c.Limits.Tier, c.Limits.MaxActive, c.Limits.MaxSaved, c.Limits.MaxSponsors, c.Limits.MaxPackMb, c.Limits.MaxEvents, maxPlayers = SeriesTierLimits.MaxPlayers, maxNews = SeriesNews.Max },
                    twitchLevels = new { tokenValid = levels.TokenValid, missing = levels.Missing.Where(m => m.Value.Length > 0).Select(m => m.Key) },
                    series = list.Select(s => SummaryDto(s, counts)),
                    blocks = blocks.Select(b => new { b.Id, b.SeriesId, b.Login, b.McName, b.Note, createdAt = Utc(b.CreatedAt) }),
                });
            });
        }

        [HttpGet("{id:long}")]
        public Task<IActionResult> Get(long id) => WithSeries(id, async (a, c, s) =>
            Ok(new { success = true, series = DetailDto(s, IsOwner(a)), members = (await SeriesStore.MembersAsync(c.Db, s.Id)).Select(MemberDto),
                news = (await SeriesNews.ListAsync(c.Db, s.Id)).Select(NewsDto), events = await EventsAsync(c, s.Id), packs = (await SeriesPacks.ListAsync(c.Db, s.Id)).Select(PackDto), gate = GateDto(await SeriesGate.FindAsync(c.Db, s.Id), c.Now) }));

        // ── Serie ──

        [HttpPost]
        public Task<IActionResult> Create([FromBody] SeriesInput body) => With(async (a, c) =>
        {
            if (!IsOwner(a)) body.ServerAddress = null;
            // Se crea con lo básico; el modpack se elige después, al editar
            (body.PackProjectId, body.PackVersionId, body.StartsAt, body.EndsAt) = (null, null, ToUtc(body.StartsAt), ToUtc(body.EndsAt));
            var (code, s) = await SeriesStore.CreateAsync(c.Db, c.OwnerId, body, c.Limits, c.Now);
            return s == null ? Fail(code) : Ok(new { success = true, series = DetailDto(s, IsOwner(a)) });
        });

        [HttpPut("{id:long}")]
        public async Task<IActionResult> Update(long id, [FromBody] SeriesInput body, CancellationToken ct)
        {
            if (await OwnerAsync() == null) return Fail("not_found");
            SeriesPack? pack = null;
            var packCode = "ok";
            var wantsPack = !string.IsNullOrEmpty(body.PackProjectId) || !string.IsNullOrEmpty(body.PackVersionId);
            // Se pregunta a Modrinth antes de tomar el turno del canal
            if (wantsPack) (packCode, pack) = await _packs.ResolveAsync(body.PackProjectId, body.PackVersionId, ct);
            (body.StartsAt, body.EndsAt) = (ToUtc(body.StartsAt), ToUtc(body.EndsAt));

            return await WithSeries(id, async (a, c, s) =>
            {
                // A un moderador no le llegó la dirección: lo que mande no cuenta y se conserva la que hay
                if (!IsOwner(a)) body.ServerAddress = s.ServerAddress;
                if (packCode == "modrinth_down" && s.PackProjectId == body.PackProjectId && s.PackVersionId == body.PackVersionId)
                {
                    // Modrinth caído y el mismo modpack de antes: se conserva lo ya comprobado
                    pack = new SeriesPack(s.PackProjectId!, s.PackVersionId!, s.PackTitle ?? "", s.PackVersionName ?? "", new[] { s.McVersion }, s.Loader);
                }
                else if (packCode != "ok") return Fail(packCode);
                if (pack != null)
                {
                    // Con modpack, la versión y el loader los manda el modpack
                    if (!pack.McVersions.Contains(body.McVersion ?? "")) body.McVersion = pack.McVersions[^1];
                    body.Loader = pack.Loader;
                }
                if (body.Sponsors != null)
                {
                    var next = SeriesSponsors.Clean(body.Sponsors, s.Id, out _);
                    if (SeriesSponsors.Over(next.Count, SeriesSponsors.Read(s.Sponsors, s.Id).Count, c.Limits)) return Fail("sponsors_limit");
                }
                var code = await SeriesStore.UpdateAsync(c.Db, s, body, pack, c.Now);
                if (code == "ok" && body.Sponsors != null)
                {
                    var used = SeriesSponsors.Files(SeriesSponsors.Read(s.Sponsors, s.Id));
                    DeleteImages(s.Id, f => f.Name.StartsWith("sponsor-") && !used.Contains(f.Name));
                }
                return code == "ok" ? Ok(new { success = true, series = DetailDto(s, IsOwner(a)) }) : Fail(code);
            });
        }

        public sealed record StatusBody(string? Status);

        [HttpPost("{id:long}/status")]
        public Task<IActionResult> Status(long id, [FromBody] StatusBody body) => WithSeries(id, async (_, c, s) =>
            Result(await SeriesStore.MoveAsync(c.Db, s, body.Status ?? "", c.Limits, c.Now)));

        [HttpDelete("{id:long}")]
        public Task<IActionResult> Delete(long id) => WithSeries(id, async (_, c, s) =>
        {
            var code = await SeriesStore.DeleteAsync(c.Db, s);
            if (code == "ok") { DeleteImages(id, _ => true); DeletePacks(id); }
            return Result(code);
        });

        // ── Imagen ──

        /// <summary>Sube la imagen: se vuelve a codificar como WEBP (comprueba que sea imagen, quita metadatos, máximo 1280×720).</summary>
        [HttpPost("{id:long}/image"), Consumes("multipart/form-data"), RequestSizeLimit(MaxImageBytes + 64 * 1024)]
        public async Task<IActionResult> UploadImage(long id, IFormFile file)
        {
            var (error, image) = await ReadImageAsync(file);
            if (image == null) return Fail(error);
            using (image)
                return await WithSeries(id, async (_, c, s) =>
                {
                    Fit(image, 1280, 720);
                    var previous = s.ImageUrl;
                    s.ImageUrl = await SaveImageAsync(s.Id, "cover", image);
                    s.UpdatedAt = c.Now;
                    await c.Db.SaveChangesAsync();
                    DeleteImage(s.Id, previous);
                    return Ok(new { success = true, imageUrl = s.ImageUrl });
                });
        }

        /// <summary>Lee la imagen y le quita los metadatos. Mira las medidas antes de abrirla: una imagen chica en disco puede ocupar gigas en memoria.</summary>
        private static async Task<(string Error, Image? Image)> ReadImageAsync(IFormFile? file)
        {
            if (file == null || file.Length == 0) return ("file_empty", null);
            if (file.Length > MaxImageBytes) return ("file_too_big", null);
            await using var input = file.OpenReadStream();
            try
            {
                var info = await Image.IdentifyAsync(input);
                if ((long)info.Width * info.Height > 40_000_000) return ("file_too_big", null);
                input.Position = 0;
                var image = await Image.LoadAsync(input);
                image.Metadata.ExifProfile = null;
                image.Metadata.XmpProfile = null;
                return ("ok", image);
            }
            catch (Exception ex) when (ex is ImageFormatException or NotSupportedException) { return ("file_not_image", null); }
        }

        private static void Fit(Image image, int width, int height)
        {
            if (image.Width > width || image.Height > height)
                image.Mutate(x => x.Resize(new ResizeOptions { Size = new Size(width, height), Mode = ResizeMode.Max }));
        }

        private async Task<string> SaveImageAsync(long id, string kind, Image image)
        {
            var dir = Path.Combine(AssetsPath, id.ToString());
            Directory.CreateDirectory(dir);
            var name = $"{kind}-{Guid.NewGuid():N}.webp";
            await image.SaveAsWebpAsync(Path.Combine(dir, name), new WebpEncoder { Quality = 85 });
            return SeriesBanner.AssetUrl(id, name);
        }

        [HttpDelete("{id:long}/image")]
        public Task<IActionResult> RemoveImage(long id) => WithSeries(id, async (_, c, s) =>
        {
            var previous = s.ImageUrl;
            s.ImageUrl = null;
            s.UpdatedAt = c.Now;
            await c.Db.SaveChangesAsync();
            DeleteImage(s.Id, previous);
            return Result("ok");
        });

        // ── Logo y fondo del Inicio (pestaña «Aspecto») ──

        /// <summary>Sube el logo (hasta 512×512) o el fondo del Inicio del launcher (hasta 2560×1440). Conserva la transparencia.</summary>
        [HttpPost("{id:long}/{kind:regex(^(logo|background)$)}"), Consumes("multipart/form-data"), RequestSizeLimit(MaxImageBytes + 64 * 1024)]
        public async Task<IActionResult> UploadLookImage(long id, string kind, IFormFile file)
        {
            var (error, image) = await ReadImageAsync(file);
            if (image == null) return Fail(error);
            using (image)
                return await WithSeries(id, async (_, c, s) =>
                {
                    if (kind == "logo") Fit(image, 512, 512); else Fit(image, 2560, 1440);
                    var url = await SaveImageAsync(s.Id, kind, image);
                    await SetLookImageAsync(c, s, kind, url);
                    return Ok(new { success = true, imageUrl = url });
                });
        }

        [HttpDelete("{id:long}/{kind:regex(^(logo|background)$)}")]
        public Task<IActionResult> RemoveLookImage(long id, string kind) => WithSeries(id, async (_, c, s) =>
        {
            await SetLookImageAsync(c, s, kind, null);
            return Result("ok");
        });

        private async Task SetLookImageAsync(SeriesContext c, GameSeries s, string kind, string? url)
        {
            var previous = kind == "logo" ? s.LogoUrl : s.BackgroundUrl;
            if (kind == "logo") s.LogoUrl = url; else s.BackgroundUrl = url;
            s.UpdatedAt = c.Now;
            await c.Db.SaveChangesAsync();
            DeleteImage(s.Id, previous);
        }

        // ── Patrocinadores (pestaña «Aspecto») ──

        /// <summary>Sube el logo de un patrocinador. Queda en la serie al pulsar «Guardar».</summary>
        [HttpPost("{id:long}/sponsors/images"), Consumes("multipart/form-data"), RequestSizeLimit(MaxImageBytes + 64 * 1024)]
        public async Task<IActionResult> UploadSponsorImage(long id, IFormFile file)
        {
            var (error, image) = await ReadImageAsync(file);
            if (image == null) return Fail(error);
            using (image)
                return await WithSeries(id, async (_, c, s) =>
                {
                    var used = SeriesSponsors.Files(SeriesSponsors.Read(s.Sponsors, s.Id));
                    DeleteImages(s.Id, f => f.Name.StartsWith("sponsor-") && !used.Contains(f.Name) && f.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-1));
                    if (Images(s.Id).Count(f => f.Name.StartsWith("sponsor-")) >= used.Count + c.Limits.MaxSponsors + 10) return Fail("too_many_images");
                    Fit(image, 512, 512);
                    return Ok(new { success = true, imageUrl = await SaveImageAsync(s.Id, "sponsor", image) });
                });
        }

        // ── Noticias ──

        public sealed class NewsForm
        {
            public string? Title { get; set; }
            public string? Body { get; set; }
            public bool Pinned { get; set; }
            public bool RemoveImage { get; set; }
            public IFormFile? File { get; set; }
        }

        [HttpPost("{id:long}/news"), Consumes("multipart/form-data"), RequestSizeLimit(MaxImageBytes + 64 * 1024)]
        public Task<IActionResult> AddNews(long id, [FromForm] NewsForm form) => SaveNewsAsync(id, null, form);

        [HttpPut("{id:long}/news/{newsId:long}"), Consumes("multipart/form-data"), RequestSizeLimit(MaxImageBytes + 64 * 1024)]
        public Task<IActionResult> EditNews(long id, long newsId, [FromForm] NewsForm form) => SaveNewsAsync(id, newsId, form);

        private async Task<IActionResult> SaveNewsAsync(long id, long? newsId, NewsForm form)
        {
            Image? image = null;
            if (form.File != null)
            {
                (var error, image) = await ReadImageAsync(form.File);
                if (image == null) return Fail(error);
            }
            using (image)
                return await WithSeries(id, async (_, c, s) =>
                {
                    string? url = null;
                    if (image != null) { Fit(image, 1280, 720); url = await SaveImageAsync(s.Id, "news", image); }
                    var (code, saved, old) = await SeriesNews.SaveAsync(c.Db, s.Id, newsId, new SeriesNewsInput(form.Title, form.Body, form.Pinned, url, form.RemoveImage), c.Now);
                    DeleteImage(s.Id, code == "ok" ? old : url);
                    if (newsId == null && saved != null)
                    {
                        await SeriesNotices.QueueAsync(c.Db, s, NoticeKinds.News, SeriesNotices.NewsKey(saved.Id), null, saved.Title, c.Now);
                        await c.Db.SaveChangesAsync();
                    }
                    return code == "ok" ? Ok(new { success = true, news = (await SeriesNews.ListAsync(c.Db, s.Id)).Select(NewsDto) }) : Fail(code);
                });
        }

        [HttpDelete("{id:long}/news/{newsId:long}")]
        public Task<IActionResult> DeleteNews(long id, long newsId) => WithSeries(id, async (_, c, s) =>
        {
            var gone = await SeriesNews.DeleteAsync(c.Db, s.Id, newsId);
            if (gone == null) return Fail("not_found");
            DeleteImage(s.Id, gone.ImageUrl);
            return Ok(new { success = true, news = (await SeriesNews.ListAsync(c.Db, s.Id)).Select(NewsDto) });
        });

        // ── Banner (pestaña «Aspecto») ──

        /// <summary>Sube una imagen para usarla en el banner (fondo o logo). Conserva la transparencia.</summary>
        [HttpPost("{id:long}/banner/images"), Consumes("multipart/form-data"), RequestSizeLimit(MaxImageBytes + 64 * 1024)]
        public async Task<IActionResult> UploadBannerImage(long id, IFormFile file)
        {
            var (error, image) = await ReadImageAsync(file);
            if (image == null) return Fail(error);
            using (image)
                return await WithSeries(id, async (_, c, s) =>
                {
                    // Lo que se subió hace más de un día y no quedó en el banner guardado ya no hace falta
                    var used = SeriesBanner.Files(SeriesBanner.Read(s.BannerDesign, s.Id));
                    DeleteImages(s.Id, f => f.Name.StartsWith("layer-") && !used.Contains(f.Name) && f.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-1));
                    if (Images(s.Id).Count(f => f.Name.StartsWith("layer-")) >= SeriesBanner.MaxLayerFiles) return Fail("too_many_images");
                    var (width, height) = (image.Width, image.Height);
                    Fit(image, 1920, 1920);
                    return Ok(new { success = true, imageUrl = await SaveImageAsync(s.Id, "layer", image), width, height });
                });
        }

        /// <summary>Guarda el banner: la imagen que dibujó el editor (1920×480) y el diseño para volver a editarlo.</summary>
        [HttpPost("{id:long}/banner"), Consumes("multipart/form-data"), RequestSizeLimit(MaxImageBytes + 128 * 1024)]
        public async Task<IActionResult> SaveBanner(long id, IFormFile file, [FromForm] string? design)
        {
            var clean = SeriesBanner.Read(design, id);
            if (clean == null) return Fail("invalid_banner");
            var (error, image) = await ReadImageAsync(file);
            if (image == null) return Fail(error);
            using (image)
            {
                if (image.Width != SeriesBanner.Width || image.Height != SeriesBanner.Height) return Fail("invalid_banner");
                return await WithSeries(id, async (_, c, s) =>
                {
                    var previous = s.BannerUrl;
                    s.BannerUrl = await SaveImageAsync(s.Id, "banner", image);
                    s.BannerDesign = SeriesBanner.Write(clean);
                    s.UpdatedAt = c.Now;
                    await c.Db.SaveChangesAsync();
                    DeleteImage(s.Id, previous);
                    var used = SeriesBanner.Files(clean);
                    DeleteImages(s.Id, f => f.Name.StartsWith("layer-") && !used.Contains(f.Name));
                    return Ok(new { success = true, bannerUrl = s.BannerUrl, bannerDesign = clean });
                });
            }
        }

        [HttpDelete("{id:long}/banner")]
        public Task<IActionResult> RemoveBanner(long id) => WithSeries(id, async (_, c, s) =>
        {
            s.BannerUrl = null;
            s.BannerDesign = null;
            s.UpdatedAt = c.Now;
            await c.Db.SaveChangesAsync();
            DeleteImages(s.Id, f => f.Name.StartsWith("banner-") || f.Name.StartsWith("layer-"));
            return Result("ok");
        });

        private List<FileInfo> Images(long id)
        {
            var dir = new DirectoryInfo(Path.Combine(AssetsPath, id.ToString()));
            return dir.Exists ? dir.GetFiles().Where(f => SeriesLook.IsAsset(f.Name)).ToList() : new();
        }

        private void DeleteImages(long id, Func<FileInfo, bool> which)
        {
            foreach (var f in Images(id).Where(which)) DeleteImage(id, f.Name);
        }

        private void DeleteImage(long id, string? url)
        {
            var name = url?.Split('/')[^1];
            if (name == null || !SeriesLook.IsAsset(name)) return;
            try { System.IO.File.Delete(Path.Combine(AssetsPath, id.ToString(), name)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _logger.LogWarning(ex, "[Series] No se pudo borrar la imagen de la serie {Id}", id); }
        }

        // ── Puerta del servidor ──

        /// <summary>Clave nueva para el complemento del servidor. Es la única vez que se ve completa.</summary>
        [HttpPost("{id:long}/gate")]
        public Task<IActionResult> RenewGate(long id) => WithSeries(id, async (_, c, s) =>
        {
            var (key, gate) = await SeriesGate.RenewAsync(c.Db, s.Id, c.Now);
            return Ok(new { success = true, key, gate = GateDto(gate, c.Now) });
        });

        [HttpDelete("{id:long}/gate")]
        public Task<IActionResult> RemoveGate(long id) => WithSeries(id, async (_, c, s) =>
        {
            await SeriesGate.RemoveAsync(c.Db, s.Id);
            return Result("ok");
        });

        // ── Modpacks de Modrinth ──

        [HttpGet("packs")]
        public async Task<IActionResult> SearchPacks([FromQuery] string? q, CancellationToken ct)
        {
            if (await OwnerAsync() == null) return Fail("not_found");
            var hits = await _packs.SearchAsync(q, ct);
            return hits == null ? Fail("modrinth_down") : Ok(new { success = true, packs = hits });
        }

        [HttpGet("packs/{projectId}/versions")]
        public async Task<IActionResult> PackVersions(string projectId, CancellationToken ct)
        {
            if (await OwnerAsync() == null) return Fail("not_found");
            var versions = await _packs.VersionsAsync(projectId, ct);
            return versions == null ? Fail("modrinth_down") : Ok(new { success = true, versions });
        }

        // ── Personas y bloqueos ──

        [HttpPost("{id:long}/members/{memberId:long}/{decision:regex(^(accept|reject|remove)$)}")]
        public Task<IActionResult> Decide(long id, long memberId, string decision) => WithSeries(id, async (_, c, s) =>
            Result(await SeriesStore.DecideAsync(c.Db, s, memberId, decision, UserId, c.Now)));

        public sealed record BlockBody(string? Login, long? SeriesId, string? Note);

        [HttpPost("blocks")]
        public Task<IActionResult> Block([FromBody] BlockBody body) => With(async (a, c) =>
        {
            if (body.SeriesId is { } sid && await SeriesStore.FindAsync(c.Db, c.OwnerId, sid) == null) return Fail("not_found");
            var own = a.Members.SelectMany(m => new[] { m.Login, m.KickUsername }).Where(x => !string.IsNullOrEmpty(x)).Select(x => x!).ToList();
            return Result(await SeriesStore.BlockAsync(c.Db, c.OwnerId, own, body.SeriesId, body.Login, body.Note, UserId, c.Now));
        });

        [HttpDelete("blocks/{blockId:long}")]
        public Task<IActionResult> Unblock(long blockId) => With(async (_, c) =>
            Result(await SeriesStore.UnblockAsync(c.Db, c.OwnerId, blockId) ? "ok" : "not_found"));
    }

    /// <summary>Imágenes de las series (públicas: el nombre del archivo es al azar).</summary>
    [ApiController]
    [AllowAnonymous]
    public class SeriesAssetsController : ControllerBase
    {
        private readonly IConfiguration _config;

        public SeriesAssetsController(IConfiguration config) { _config = config; }

        [HttpGet("api/public/series/assets/{seriesId:long}/{file}")]
        public IActionResult Asset(long seriesId, string file)
        {
            if (!SeriesLook.IsAsset(file)) return NotFound();
            var path = Path.Combine(_config["Series:AssetsPath"] ?? "/var/www/html/decatron/series-assets", seriesId.ToString(), file);
            if (!System.IO.File.Exists(path)) return NotFound();
            Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            // La canción se pide por partes: el reproductor del panel salta dentro de ella
            return PhysicalFile(path, file.EndsWith(".png") ? "image/png" : file.EndsWith(".ogg") ? "audio/ogg" : "image/webp", enableRangeProcessing: true);
        }
    }
}
