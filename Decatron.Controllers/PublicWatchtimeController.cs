using Decatron.Core.Interfaces;
using Decatron.Data;
using Decatron.Services.Watchtime;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Decatron.Controllers
{
    /// <summary>
    /// Ranking público de watchtime (/watchtime/{canal}). Solo existe si el streamer lo activa en su panel: sin eso no dice
    /// ni cuánta gente hay. Plan: .dev/plans/watchtime/PLAN.md (F6).
    /// </summary>
    [ApiController]
    [AllowAnonymous]
    [RequiresModule("module.cmd_watchtime")]
    public class PublicWatchtimeController : ControllerBase
    {
        private const int PageSize = 25;
        // El conteo avanza una vez por minuto: recalcular más seguido no mostraría nada nuevo
        private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(30);

        private readonly DecatronDbContext _db;
        private readonly IBotListService _botList;
        private readonly IMemoryCache _cache;
        private readonly ILogger<PublicWatchtimeController> _logger;

        public PublicWatchtimeController(DecatronDbContext db, IBotListService botList, IMemoryCache cache, ILogger<PublicWatchtimeController> logger)
        {
            _db = db;
            _botList = botList;
            _cache = cache;
            _logger = logger;
        }

        /// <summary>view: total (histórico), month (directos que empezaron este mes, UTC) o stream (el actual o, si no hay, el último).</summary>
        [EnableRateLimiting("watchtime-public")]
        [HttpGet("api/public/watchtime/{channel}")]
        public async Task<IActionResult> Get(string channel, [FromQuery] string view = "total", [FromQuery] string? search = null, [FromQuery] int page = 1)
        {
            try
            {
                var login = channel.Trim().ToLowerInvariant();
                if (login.Length is 0 or > 60) return NotFound(new { success = false });
                if (view != "month" && view != "stream") view = "total";
                page = Math.Clamp(page, 1, 100_000);
                if (search?.Length > 50) search = search[..50];

                var user = await _db.Users.AsNoTracking().Where(u => u.IsActive && u.Login == login)
                    .Select(u => new { u.Id, u.Login, u.DisplayName, u.ProfileImageUrl, u.TwitchId, u.PreferredLanguage }).FirstOrDefaultAsync();
                if (user == null) return NotFound(new { success = false });

                var who = new { login = user.Login, displayName = user.DisplayName ?? user.Login, avatarUrl = user.ProfileImageUrl };
                var config = string.IsNullOrEmpty(user.TwitchId) ? null
                    : await _db.WatchtimeCommandConfigs.AsNoTracking().FirstOrDefaultAsync(c => c.UserId == user.Id && c.PublicRanking);
                if (config == null) return Ok(new { success = true, enabled = false, channel = who });

                var tenant = TenantAmbient.Current ?? 1;
                var liveStream = WatchtimeTickService.CurrentStreamId(tenant, user.TwitchId!);
                var board = await _cache.GetOrCreateAsync($"watchtime-public|{tenant}|{user.Id}|{view}|{liveStream}", async entry =>
                {
                    entry.AbsoluteExpirationRelativeToNow = CacheFor;
                    var excluded = await WatchtimeRanking.ExcludedLoginsAsync(_botList, user.Id, user.Login);
                    return await WatchtimeRanking.BoardAsync(_db, user.TwitchId!, excluded, view, liveStream, DateTime.UtcNow);
                });

                var (rows, total) = WatchtimeRanking.Slice(board!.Rows, search, page, PageSize);
                var ranks = config.RanksEnabled ? WatchtimeRanks.Parse(config.Ranks, user.PreferredLanguage) : null;
                return Ok(new
                {
                    success = true,
                    enabled = true,
                    channel = who,
                    view,
                    live = liveStream != null,
                    from = board.From,
                    people = board.Rows.Count,
                    total,
                    page,
                    pageSize = PageSize,
                    items = rows.Select(r => new { position = r.Position, username = r.Username, seconds = r.Seconds, rank = WatchtimeRanks.For(ranks, r.TotalSeconds) }),
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "⏱️ [Watchtime] Error en el ranking público");
                return StatusCode(500, new { success = false });
            }
        }
    }
}
