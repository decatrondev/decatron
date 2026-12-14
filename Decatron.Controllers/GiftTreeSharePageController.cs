using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Data;
using Decatron.Services.GiftTree;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace Decatron.Controllers
{
    /// <summary>
    /// Vista previa al compartir decatron.net/tree/{canal} (Discord, X, WhatsApp…), mismo patrón que la página personal:
    /// nginx manda la ruta acá, se devuelve el index.html con las meta tags y el navegador carga la app igual.
    /// La imagen es la escena del canal con su árbol encima (ImageSharp), una por combinación árbol + escena, guardada en disco.
    /// Un árbol en borrador o inexistente devuelve las meta tags generales (no revela que existe). Si el backend cae, nginx sirve el index.
    /// </summary>
    [AllowAnonymous]
    [ApiExplorerSettings(IgnoreApi = true)]
    public class GiftTreeSharePageController : Controller
    {
        private const int OgWidth = 1200, OgHeight = 675;
        private static readonly TimeSpan MetaTtl = TimeSpan.FromSeconds(60);
        private static readonly SemaphoreSlim RenderLock = new(1, 1);
        private static readonly Regex HeadTags = new(
            @"[ \t]*<title>.*?</title>[ \t]*\r?\n?|[ \t]*<meta\s+(?:name=""description""|property=""og:[a-z:_]+""|name=""twitter:[a-z:_]+"")[^>]*>[ \t]*\r?\n?",
            RegexOptions.Compiled | RegexOptions.Singleline | RegexOptions.IgnoreCase);

        private readonly DecatronDbContext _db;
        private readonly IWebHostEnvironment _env;
        private readonly IMemoryCache _cache;
        private readonly ILogger<GiftTreeSharePageController> _logger;
        private readonly string _baseUrl;
        private readonly IConfiguration _config;

        /// <summary>Lanzamiento por etapas (GiftTree:Enabled / PreviewUserIds), igual que la página pública.</summary>
        private bool Available(long ownerId)
        {
            var s = _config.GetSection("GiftTree");
            return s.GetValue<bool>("Enabled") || s.GetSection("PreviewUserIds").GetChildren().Any(c => long.TryParse(c.Value, out var id) && id == ownerId);
        }

        public GiftTreeSharePageController(DecatronDbContext db, IWebHostEnvironment env, IMemoryCache cache, IConfiguration configuration,
            ILogger<GiftTreeSharePageController> logger)
        {
            _db = db; _env = env; _cache = cache; _logger = logger; _config = configuration;
            _baseUrl = (configuration["SongRequest:PublicBaseUrl"] ?? "https://decatron.net").TrimEnd('/');
        }

        private sealed record ShareMeta(string Title, string Description, string Url, string Image);

        [HttpGet("tree/{channel}")]
        public async Task<IActionResult> Page(string channel, CancellationToken ct)
        {
            var indexPath = Path.Combine(_env.ContentRootPath, "ClientApp", "dist", "index.html");
            if (!System.IO.File.Exists(indexPath)) return NotFound();

            ShareMeta? meta = null;
            try
            {
                var login = (channel ?? "").Trim().TrimStart('@').ToLowerInvariant();
                var key = $"gt-share:{login}";
                if (!_cache.TryGetValue(key, out meta))
                {
                    meta = await BuildAsync(login, ct);
                    _cache.Set(key, meta, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = MetaTtl });
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "[GiftTree] No se pudo armar la vista previa de {Channel}", channel);
                meta = null;
            }

            var html = await System.IO.File.ReadAllTextAsync(indexPath, ct);
            if (meta != null) html = Inject(html, meta);
            Response.Headers["Cache-Control"] = "no-cache, no-store, must-revalidate";
            return Content(html, "text/html; charset=utf-8", Encoding.UTF8);
        }

        private async Task<ShareMeta?> BuildAsync(string login, CancellationToken ct)
        {
            if (login.Length == 0 || login.Length > 50 || !Regex.IsMatch(login, "^[a-z0-9_]+$")) return null;
            var ev = await GiftTreeStore.CurrentByChannelAsync(_db, login, 0, allowDraft: false, tracking: false, ct);
            if (ev == null || !Available(ev.ChannelOwnerId)) return null;
            var display = await _db.Users.AsNoTracking().Where(u => u.Id == ev.ChannelOwnerId)
                .Select(u => u.DisplayName ?? u.Login).FirstOrDefaultAsync(ct) ?? login;
            var gifts = await _db.GiftTreeGifts.AsNoTracking()
                .CountAsync(g => g.EventId == ev.Id && !g.TestMode && (g.Status == GiftStatus.Paid || g.Status == GiftStatus.Opened), ct);

            var title = $"Árbol de regalos de {display}";
            var description = gifts switch
            {
                0 => $"Deja el primer regalo en el árbol de {display}, para un día del 1 al 25 de diciembre.",
                1 => $"Ya hay 1 regalo en el árbol de {display}. Deja el tuyo para un día del 1 al 25 de diciembre.",
                _ => $"Ya hay {gifts} regalos en el árbol de {display}. Deja el tuyo para un día del 1 al 25 de diciembre.",
            };
            var tree = GiftTreeCatalog.Trees.Contains(ev.TreeVariant) ? ev.TreeVariant : "classic";
            var scene = GiftTreeCatalog.Scenes.Contains(ev.Scene) ? ev.Scene : "cabin";
            return new ShareMeta(title, description, $"{_baseUrl}/tree/{login}", $"{_baseUrl}/api/gift-tree/og/{tree}/{scene}.jpg");
        }

        /// <summary>Imagen de la vista previa: escena + árbol, 1200×675 JPEG. Se genera una vez por combinación y queda en disco.</summary>
        [HttpGet("api/gift-tree/og/{tree}/{scene}.jpg")]
        public async Task<IActionResult> Image(string tree, string scene, CancellationToken ct)
        {
            if (!GiftTreeCatalog.Trees.Contains(tree) || !GiftTreeCatalog.Scenes.Contains(scene)) return NotFound();
            var dir = Path.Combine(_env.ContentRootPath, "gift-tree-og");
            var file = Path.Combine(dir, $"{tree}-{scene}.jpg");
            if (!System.IO.File.Exists(file))
            {
                await RenderLock.WaitAsync(ct);
                try
                {
                    if (!System.IO.File.Exists(file))
                    {
                        Directory.CreateDirectory(dir);
                        var bytes = await RenderAsync(tree, scene, ct);
                        if (bytes == null) return NotFound();
                        var tmp = file + ".tmp";
                        await System.IO.File.WriteAllBytesAsync(tmp, bytes, ct);
                        System.IO.File.Move(tmp, file, true);
                    }
                }
                finally { RenderLock.Release(); }
            }
            Response.Headers["Cache-Control"] = "public, max-age=86400";
            return PhysicalFile(file, "image/jpeg");
        }

        private async Task<byte[]?> RenderAsync(string tree, string scene, CancellationToken ct)
        {
            var art = Path.Combine(_env.ContentRootPath, "ClientApp", "public", "gift-tree");
            var layoutPath = Path.Combine(_env.ContentRootPath, "ClientApp", "src", "components", "gift-tree", "layout.json");
            var scenePath = Path.Combine(art, "scenes", $"{scene}.webp");
            var treePath = Path.Combine(art, "trees", $"{tree}.webp");
            if (!System.IO.File.Exists(scenePath) || !System.IO.File.Exists(treePath) || !System.IO.File.Exists(layoutPath)) return null;

            using var layoutDoc = JsonDocument.Parse(await System.IO.File.ReadAllTextAsync(layoutPath, ct));
            var root = layoutDoc.RootElement;
            var place = GiftTreeOgLayout.Place(root, tree, scene);
            if (place == null) return null;

            using var canvas = await SixLabors.ImageSharp.Image.LoadAsync<Rgba32>(scenePath, ct);
            canvas.Mutate(x => x.Resize(OgWidth, OgHeight));
            using var treeImg = await SixLabors.ImageSharp.Image.LoadAsync<Rgba32>(treePath, ct);
            var (left, top, width, height) = place.Value;
            var w = (int)Math.Round(width * OgWidth);
            var h = (int)Math.Round(height * OgHeight);
            treeImg.Mutate(x => x.Resize(w, h));
            canvas.Mutate(x => x.DrawImage(treeImg, new Point((int)Math.Round(left * OgWidth), (int)Math.Round(top * OgHeight)), 1f));
            using var ms = new MemoryStream();
            await canvas.SaveAsJpegAsync(ms, new JpegEncoder { Quality = 84 }, ct);
            return ms.ToArray();
        }

        private static string Inject(string html, ShareMeta meta)
        {
            static string E(string value) => value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;");
            var sb = new StringBuilder();
            sb.AppendLine($"    <title>{E(meta.Title)}</title>");
            sb.AppendLine($"    <meta name=\"description\" content=\"{E(meta.Description)}\" />");
            sb.AppendLine("    <meta property=\"og:site_name\" content=\"Decatron\" />");
            sb.AppendLine("    <meta property=\"og:type\" content=\"website\" />");
            sb.AppendLine($"    <meta property=\"og:title\" content=\"{E(meta.Title)}\" />");
            sb.AppendLine($"    <meta property=\"og:description\" content=\"{E(meta.Description)}\" />");
            sb.AppendLine($"    <meta property=\"og:url\" content=\"{E(meta.Url)}\" />");
            sb.AppendLine($"    <meta property=\"og:image\" content=\"{E(meta.Image)}\" />");
            sb.AppendLine($"    <meta property=\"og:image:width\" content=\"{OgWidth}\" />");
            sb.AppendLine($"    <meta property=\"og:image:height\" content=\"{OgHeight}\" />");
            sb.AppendLine("    <meta name=\"twitter:card\" content=\"summary_large_image\" />");
            sb.AppendLine($"    <meta name=\"twitter:title\" content=\"{E(meta.Title)}\" />");
            sb.AppendLine($"    <meta name=\"twitter:description\" content=\"{E(meta.Description)}\" />");
            sb.AppendLine($"    <meta name=\"twitter:image\" content=\"{E(meta.Image)}\" />");
            var stripped = HeadTags.Replace(html, "");
            var close = stripped.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
            return close < 0 ? stripped : stripped.Insert(close, sb.ToString());
        }
    }
}
