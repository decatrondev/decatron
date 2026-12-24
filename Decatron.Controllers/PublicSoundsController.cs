using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Core.Interfaces;
using Decatron.Services.SoundLibrary;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace Decatron.Controllers
{
    /// <summary>
    /// Página pública de sonidos /sonidos/{canal} y /sounds/{canal} (F6.1): qué sonidos hay en el perfil activo y cómo se pide cada
    /// uno. Plan: .dev/plans/biblioteca-sonidos/PLAN.md §«Decisiones de F6».
    /// </summary>
    [ApiController]
    [AllowAnonymous]
    [RequiresModule("module.ov_sound_alerts")]
    public class PublicSoundsController : ControllerBase
    {
        private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(15);
        private readonly SoundPublicPageService _pages;
        private readonly IMemoryCache _cache;
        private readonly ILogger<PublicSoundsController> _logger;

        public PublicSoundsController(SoundPublicPageService pages, IMemoryCache cache, ILogger<PublicSoundsController> logger)
        {
            _pages = pages; _cache = cache; _logger = logger;
        }

        [EnableRateLimiting("sounds-public")]
        [HttpGet("api/public/sounds/{channel}")]
        public async Task<IActionResult> Get(string channel)
        {
            try
            {
                var login = channel.Trim().TrimStart('@').ToLowerInvariant();
                if (login.Length is 0 or > 60) return NotFound(new { success = false });
                var page = await _cache.GetOrCreateAsync($"sounds-public|{TenantAmbient.Current ?? 1}|{login}", async entry =>
                {
                    entry.AbsoluteExpirationRelativeToNow = CacheFor;
                    return await _pages.GetAsync(login);
                });
                if (page == null) return NotFound(new { success = false });
                var who = new { login = page.Channel.Login, displayName = page.Channel.DisplayName, avatarUrl = page.Channel.AvatarUrl };
                if (!page.Enabled) return Ok(new { success = true, enabled = false, channel = who });
                return Ok(new
                {
                    success = true, enabled = true, channel = who,
                    soundsOff = page.SoundsOff, paused = page.Paused, tipUrl = page.TipUrl, tipCurrency = page.TipCurrency, sounds = page.Sounds,
                    ranking = page.Ranking == null ? null : new { periods = page.Ranking.Periods, defaultPeriod = page.Ranking.DefaultPeriod },
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[SoundBoard] Error en la página pública de sonidos");
                return StatusCode(500, new { success = false });
            }
        }

        /// <summary>F6.2 — Ranking: period = stream | week | month | all (solo los que permite el streamer; sin valor, el inicial).</summary>
        [EnableRateLimiting("sounds-public")]
        [HttpGet("api/public/sounds/{channel}/ranking")]
        public async Task<IActionResult> Ranking(string channel, [FromServices] SoundRankingService service, [FromQuery] string? period = null)
        {
            try
            {
                var login = channel.Trim().TrimStart('@').ToLowerInvariant();
                if (login.Length is 0 or > 60 || (!string.IsNullOrEmpty(period) && !BoardRankingSettings.AllPeriods.Contains(period))) return NotFound(new { success = false });
                var result = await _cache.GetOrCreateAsync($"sounds-ranking|{TenantAmbient.Current ?? 1}|{login}|{period}", async entry =>
                {
                    entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(30);
                    return await _pages.RankingAsync(login, period, service, DateTime.UtcNow);
                });
                if (result == null) return NotFound(new { success = false });
                return Ok(new { success = true, period = result.Period, live = result.Live, from = result.From, lists = result.Lists, tips = result.Tips, currency = result.Currency });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[SoundBoard] Error en el ranking público de sonidos");
                return StatusCode(500, new { success = false });
            }
        }

        /// <summary>
        /// F8 — Overlays de OBS de la biblioteca: la clave del grupo, la apariencia y lo que se muestra. source = twitch | kick muestra solo
        /// esa plataforma. No dependen de la página pública.
        /// </summary>
        private async Task<IActionResult> OverlayAsync(string alias, string? source, Func<Decatron.Services.Accounts.AccountChannels, string?, Task<object?>> state)
        {
            try
            {
                var login = alias.Trim().TrimStart('@').ToLowerInvariant();
                var account = login.Length is 0 or > 60 ? null : await _pages.ResolveAsync(login);
                if (account == null) return Ok(new { success = true, found = false });
                var body = await state(account, source is "twitch" or "kick" ? source : null);
                return Ok(body ?? new { success = true, found = false, overlayKey = account.OverlayKey });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[SoundBoard] Error en un overlay de la biblioteca");
                return StatusCode(500, new { success = false });
            }
        }

        /// <summary>F8.1 — Ranking. Caché de 1 s: el overlay espera más que eso después de cada aviso.</summary>
        [EnableRateLimiting("sounds-public")]
        [HttpGet("api/public/sound-overlays/{alias}/rank")]
        public Task<IActionResult> RankOverlay(string alias, [FromServices] SoundOverlayService overlays, [FromQuery] string? source = null) =>
            OverlayAsync(alias, source, async (account, only) =>
            {
                var st = await _cache.GetOrCreateAsync($"sound-overlay-rank|{TenantAmbient.Current ?? 1}|{account.Principal.UserId}|{only}", async entry =>
                {
                    entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(1);
                    return await overlays.RankAsync(account, only, DateTime.UtcNow);
                });
                return st == null ? null : new
                {
                    success = true, found = true, overlayKey = account.OverlayKey, lang = st.Lang, design = st.Settings.Design,
                    period = st.Ranking.Period, live = st.Ranking.Live, lists = st.Ranking.Lists,
                };
            });

        /// <summary>F8.2 — Último sonido. Sin caché: se pide justo cuando empieza a sonar.</summary>
        [EnableRateLimiting("sounds-public")]
        [HttpGet("api/public/sound-overlays/{alias}/last")]
        public Task<IActionResult> LastOverlay(string alias, [FromServices] SoundOverlayService overlays, [FromQuery] string? source = null) =>
            OverlayAsync(alias, source, async (account, only) =>
            {
                var st = await overlays.LastAsync(account, only, DateTime.UtcNow);
                return st == null ? null : new
                {
                    success = true, found = true, overlayKey = account.OverlayKey, lang = st.Lang, design = st.Settings.Design,
                    hideAfterS = st.Settings.HideAfterS, sound = st.Sound,
                };
            });

        /// <summary>F8.3 — Tablero en pantalla: lo del perfil activo que se puede pedir y cómo. Con los sonidos apagados sale vacío (el overlay se esconde).</summary>
        [EnableRateLimiting("sounds-public")]
        [HttpGet("api/public/sound-overlays/{alias}/board")]
        public Task<IActionResult> BoardOverlay(string alias, [FromServices] SoundOverlayService overlays, [FromQuery] string? source = null) =>
            OverlayAsync(alias, source, (account, only) => _cache.GetOrCreateAsync($"sound-overlay-board|{TenantAmbient.Current ?? 1}|{account.Principal.UserId}|{only}", async entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(1);
                if (await overlays.BoardAsync(account) is not var (lang, s)) return null;
                var page = await _pages.GetForOverlayAsync(account, s.ShowAdult, only);
                return (object?)new
                {
                    success = true, found = true, overlayKey = account.OverlayKey, lang, design = s.Design, perPage = s.PerPage, rotateS = s.RotateS, currency = page.TipCurrency,
                    sounds = page.SoundsOff ? new() : page.Sounds.Select(x => new
                    {
                        id = x.Id, name = x.Name, imageUrl = x.ImageUrl,
                        ways = x.Ways.Select(w => new { kind = w.Kind, platform = w.Platform, title = w.Title, cost = w.Cost, command = w.Command, role = w.Role, tipMin = w.TipMin }),
                    }).Cast<object>().ToList(),
                };
            }));
    }

    /// <summary>
    /// Vista previa al compartir la página de sonidos (Discord, X, WhatsApp), mismo patrón que /sr y /tree: nginx manda la ruta acá y
    /// se devuelve el index.html con las meta tags. Un canal sin página devuelve las generales (no revela nada).
    /// </summary>
    [AllowAnonymous]
    [ApiExplorerSettings(IgnoreApi = true)]
    public class SoundsSharePageController : Controller
    {
        private static readonly TimeSpan MetaTtl = TimeSpan.FromSeconds(60);
        private static readonly Regex HeadTags = new(
            @"[ \t]*<title>.*?</title>[ \t]*\r?\n?|[ \t]*<meta\s+(?:name=""description""|property=""og:[a-z:_]+""|name=""twitter:[a-z:_]+"")[^>]*>[ \t]*\r?\n?",
            RegexOptions.Compiled | RegexOptions.Singleline | RegexOptions.IgnoreCase);
        private readonly SoundPublicPageService _pages;
        private readonly IWebHostEnvironment _env;
        private readonly IMemoryCache _cache;
        private readonly ILogger<SoundsSharePageController> _logger;

        public SoundsSharePageController(SoundPublicPageService pages, IWebHostEnvironment env, IMemoryCache cache, ILogger<SoundsSharePageController> logger)
        {
            _pages = pages; _env = env; _cache = cache; _logger = logger;
        }

        private sealed record ShareMeta(string Title, string Description, string Url, string? Image);

        [HttpGet("sonidos/{channel}")]
        [HttpGet("sounds/{channel}")]
        public async Task<IActionResult> Page(string channel, CancellationToken ct)
        {
            var indexPath = Path.Combine(_env.ContentRootPath, "ClientApp", "dist", "index.html");
            if (!System.IO.File.Exists(indexPath)) return NotFound();
            ShareMeta? meta = null;
            try
            {
                var login = (channel ?? "").Trim().TrimStart('@').ToLowerInvariant();
                meta = await _cache.GetOrCreateAsync($"sounds-share|{TenantAmbient.Current ?? 1}|{login}", async entry =>
                {
                    entry.AbsoluteExpirationRelativeToNow = MetaTtl;
                    return await BuildAsync(login);
                });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[SoundBoard] No se pudo armar la vista previa de {Channel}", channel);
            }
            var html = await System.IO.File.ReadAllTextAsync(indexPath, ct);
            if (meta != null) html = Inject(html, meta);
            Response.Headers["Cache-Control"] = "no-cache, no-store, must-revalidate";
            return Content(html, "text/html; charset=utf-8", Encoding.UTF8);
        }

        private async Task<ShareMeta?> BuildAsync(string login)
        {
            var page = await _pages.GetAsync(login);
            var account = page is { Enabled: true } ? await _pages.ResolveAsync(login) : null;
            if (page == null || account == null) return null;
            var name = page.Channel.DisplayName;
            var n = page.Sounds.Count;
            var (title, text) = page.English
                ? ($"{name}'s sounds", n == 0 ? $"The sounds of {name}'s stream." : $"{n} sound{(n == 1 ? "" : "s")} to listen to and request on {name}'s stream.")
                : ($"Sonidos de {name}", n == 0 ? $"Los sonidos del stream de {name}." : $"{n} sonido{(n == 1 ? "" : "s")} para escuchar y pedir en el stream de {name}.");
            return new ShareMeta(title, text, await _pages.UrlAsync(account, page.English), page.Channel.AvatarUrl);
        }

        private static string Inject(string html, ShareMeta meta)
        {
            // Solo se escapa lo que rompe el HTML: las tildes y los emojis van tal cual en UTF-8
            static string E(string v) => v.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;");
            var sb = new StringBuilder();
            sb.AppendLine($"    <title>{E(meta.Title)}</title>");
            sb.AppendLine($"    <meta name=\"description\" content=\"{E(meta.Description)}\" />");
            foreach (var (key, value) in new[] { ("og:site_name", "Decatron"), ("og:type", "website"), ("og:title", meta.Title), ("og:description", meta.Description), ("og:url", meta.Url), ("og:image", meta.Image) })
                if (!string.IsNullOrEmpty(value)) sb.AppendLine($"    <meta property=\"{key}\" content=\"{E(value)}\" />");
            foreach (var (key, value) in new[] { ("card", "summary"), ("title", meta.Title), ("description", meta.Description), ("image", meta.Image) })
                if (!string.IsNullOrEmpty(value)) sb.AppendLine($"    <meta name=\"twitter:{key}\" content=\"{E(value)}\" />");
            var stripped = HeadTags.Replace(html, "");
            var close = stripped.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
            return close < 0 ? stripped : stripped.Insert(close, sb.ToString());
        }
    }
}
