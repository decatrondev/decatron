using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Decatron.Data;
using Decatron.Services.Accounts;
using Decatron.Services.Series;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Caching.Memory;

namespace Decatron.Controllers
{
    /// <summary>
    /// Lo que puede leer la web propia de una serie, sin sesión y desde cualquier dominio. Solo si el streamer lo activó.
    /// Nunca lleva el identificador de Minecraft, solicitudes, respuestas ni la dirección del servidor.
    /// </summary>
    [ApiController]
    [AllowAnonymous]
    [EnableCors("PublicRead")]
    [EnableRateLimiting("series-public")]
    [Route("api/public/series")]
    public class SeriesPublicController : ControllerBase
    {
        /// <summary>Una web muy visitada no debe traducirse en consultas a la base.</summary>
        private const int CacheSeconds = 30;
        // Los datos que faltan van como null, no se omiten: así la web siempre recibe los mismos campos
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        private readonly DecatronDbContext _db;
        private readonly SeriesService _series;
        private readonly AccountChannelResolver _accounts;
        private readonly IMemoryCache _cache;

        public SeriesPublicController(DecatronDbContext db, SeriesService series, AccountChannelResolver accounts, IMemoryCache cache) { _db = db; _series = series; _accounts = accounts; _cache = cache; }

        [HttpGet("{code}/players")]
        public async Task<IActionResult> Players(string code)
        {
            var key = ("series-public-players", code);
            if (code.Length > 16) return NotFound(new { success = false, error = "not_found" });
            if (!_cache.TryGetValue(key, out object? data))
            {
                var s = await SeriesLives.FindPublicAsync(_db, code);
                var owner = s == null ? null : await _accounts.ResolveByUserIdAsync(s.ChannelOwnerId);
                if (owner == null || !_series.IsAvailable(owner.Principal.Login)) return NotFound(new { success = false, error = "not_found" });
                var gate = await SeriesGate.FindAsync(_db, s!.Id);
                var online = gate != null && SeriesGate.IsConnected(gate, DateTime.UtcNow);
                data = new
                {
                    success = true,
                    maxLives = SeriesLives.MaxLives,
                    updatedAt = Utc(s.LivesAt),
                    server = new { online, players = online ? gate!.Online : 0 },
                    players = (await SeriesGate.MembersAsync(_db, s)).OrderBy(m => m.McName, StringComparer.OrdinalIgnoreCase).Select(m => new
                    {
                        name = m.McName,
                        channel = m.HideChannel || SeriesLives.ChannelUrl(m.Platform, m.Login) is not { } url ? null : new { platform = m.Platform, login = m.Login, url },
                        lives = m.Lives, deaths = m.Deaths, marked = m.Lives == 0, outSince = Utc(m.OutSince), recovered = m.Recovered,
                    }).ToList(),
                };
                _cache.Set(key, data, TimeSpan.FromSeconds(CacheSeconds));
            }
            Response.Headers.CacheControl = $"public, max-age={CacheSeconds}";
            return new JsonResult(data, Json);
        }

        private static DateTime? Utc(DateTime? d) => d == null ? null : DateTime.SpecifyKind(d.Value, DateTimeKind.Utc);
    }
}
