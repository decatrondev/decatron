using System;
using System.Threading.Tasks;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.Accounts;
using Decatron.Services.Series;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Decatron.Controllers
{
    /// <summary>
    /// Lo que pide la puerta del servidor (complemento «Decatron Gate») con la clave de la serie. Solo devuelve cuentas de Minecraft:
    /// ni nombres de Decatron, ni roles, ni la dirección del servidor.
    /// </summary>
    [ApiController]
    [AllowAnonymous]
    [EnableRateLimiting("series-gate")]
    [Route("api/series-gate")]
    public class SeriesGateController : ControllerBase
    {
        private readonly DecatronDbContext _db;
        private readonly SeriesService _series;
        private readonly AccountChannelResolver _accounts;
        private readonly SeriesPasses _passes;

        public SeriesGateController(DecatronDbContext db, SeriesService series, AccountChannelResolver accounts, SeriesPasses passes) { _db = db; _series = series; _accounts = accounts; _passes = passes; }

        /// <summary>De quién es la clave que trae la petición.</summary>
        private async Task<(GameSeries? Series, AccountChannels? Owner, string? Error)> EnterAsync()
        {
            var key = SeriesGate.ReadKey(Request.Headers.Authorization);
            var s = key == null ? null : await SeriesGate.FindSeriesAsync(_db, key);
            if (s == null) return (null, null, "invalid_key");
            var owner = await _accounts.ResolveByUserIdAsync(s.ChannelOwnerId);
            return owner == null || !_series.IsAvailable(owner.Principal.Login) ? (null, null, "not_available") : (s, owner, null);
        }

        /// <summary>Vidas de los jugadores. Las manda un complemento propio del servidor, con la clave de la puerta y siempre completas.</summary>
        [HttpPost("lives")]
        [RequestSizeLimit(128 * 1024)]
        public async Task<IActionResult> Lives([FromBody] LivesReport body)
        {
            var (s, _, error) = await EnterAsync();
            if (s == null) return Unauthorized(new { success = false, error });
            var (code, saved, ignored) = await _series.RunAsync(s.ChannelOwnerId, c => SeriesLives.SaveAsync(c.Db, s.Id, body, c.Now));
            Response.Headers.CacheControl = "no-store";
            return code switch
            {
                "ok" => Ok(new { success = true, saved, ignored }),
                // No es un fallo: ya hay uno más nuevo
                "late" => Ok(new { success = true, saved = 0, ignored, late = true }),
                _ => BadRequest(new { success = false, error = code }),
            };
        }

        [HttpPost("sync")]
        [RequestSizeLimit(4 * 1024)]
        public async Task<IActionResult> Sync([FromBody] SeriesGateReport body)
        {
            var (s, owner, error) = await EnterAsync();
            if (s == null || owner == null) return Unauthorized(new { success = false, error });

            var players = await SeriesGate.PlayersAsync(_db, s);
            await SeriesGate.SeenAsync(_db, s.Id, body, DateTime.UtcNow);
            Response.Headers.CacheControl = "no-store";
            return Ok(new
            {
                success = true,
                series = s.Name,
                active = SeriesRules.IsActive(s.Status),
                // El código de una serie «solo con enlace» no se le muestra a quien rebota en la puerta
                code = s.Visibility == "public" ? s.Code : null,
                pollSeconds = SeriesGate.PollSeconds,
                players,
                // Quién pulsó «Jugar» en el launcher. El complemento 0.1.0 no lo conoce y deja entrar a cualquier aceptado
                passes = _passes.Among(s.Id, players),
                // Textos propios del streamer. El complemento 0.2.0 y anteriores usan siempre los suyos
                messages = SeriesGateMessages.ForGate(s.GateMessages, s.Name, owner.Principal.Login, s.Code),
            });
        }
    }
}
