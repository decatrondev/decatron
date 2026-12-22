using System;
using System.Linq;
using System.Threading.Tasks;
using Decatron.Core.Interfaces;
using Decatron.Services.SoundLibrary;
using Decatron.Services.TwitchExtension;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace Decatron.Controllers
{
    /// <summary>
    /// Extensión oficial de Twitch (F7.1), modular: «sounds» es el primer módulo. Cada pedido trae el JWT de Twitch en x-extension-jwt.
    /// Sin secreto configurado responde 404. Plan: .dev/plans/biblioteca-sonidos/F7_EXTENSION_PROPUESTA.md.
    /// </summary>
    [ApiController]
    [AllowAnonymous]
    [EnableCors("TwitchExtension")]
    [EnableRateLimiting("twitch-extension")]
    [RequiresModule("module.ov_sound_alerts")]
    [Route("api/twitch-extension")]
    public class TwitchExtensionController : ControllerBase
    {
        private const string Origin = "https://decatron.net";
        private readonly TwitchExtensionAuth _auth;
        private readonly SoundExtensionService _sounds;
        private readonly IMemoryCache _cache;
        private readonly ILogger<TwitchExtensionController> _logger;

        public TwitchExtensionController(TwitchExtensionAuth auth, SoundExtensionService sounds, IMemoryCache cache, ILogger<TwitchExtensionController> logger)
        {
            _auth = auth; _sounds = sounds; _cache = cache; _logger = logger;
        }

        private ExtensionViewer? Viewer() => _auth.Validate(Request.Headers["x-extension-jwt"].ToString());
        private static string? Absolute(string? url) => url != null && url.StartsWith('/') ? Origin + url : url;

        /// <summary>Qué módulos tiene el canal y sus datos. Un canal sin nada encendido responde modules vacío.</summary>
        [HttpGet("board")]
        public async Task<IActionResult> Board()
        {
            if (!_auth.Configured) return NotFound(new { success = false });
            if (Viewer() is not ExtensionViewer viewer) return Unauthorized(new { success = false, reason = "bad_token" });
            try
            {
                var page = await _cache.GetOrCreateAsync($"twitch-ext-board|{TenantAmbient.Current ?? 1}|{viewer.ChannelId}", async entry =>
                {
                    entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(15);
                    return await _sounds.BoardAsync(viewer.ChannelId);
                });
                return Ok(new
                {
                    success = true,
                    viewer = new { identified = viewer.UserId != null },
                    modules = page == null ? Array.Empty<string>() : new[] { "sounds" },
                    sounds = page == null ? null : new
                    {
                        channel = page.Channel.DisplayName, off = page.SoundsOff, paused = page.Paused,
                        items = page.Sounds.Select(s => new
                        {
                            s.Id, s.Name, s.Author, imageUrl = Absolute(s.ImageUrl), media = s.Media.Select(m => new { url = Absolute(m.Url), type = m.Type }),
                            ways = s.Ways.Select(w => new { w.Kind, w.Title, w.Cost, w.Command, w.Role }), s.CooldownS, s.UserCooldownS, s.PerStreamLimit,
                        }),
                    },
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[TwitchExtension] Error armando el tablero del canal {Channel}", viewer.ChannelId);
                return StatusCode(500, new { success = false });
            }
        }

        /// <summary>Pide gratis un botón. played = false trae el motivo; no es un error HTTP para que el front lo explique.</summary>
        [HttpPost("sounds/{buttonId:long}/play")]
        public async Task<IActionResult> Play(long buttonId)
        {
            if (!_auth.Configured) return NotFound(new { success = false });
            if (Viewer() is not ExtensionViewer viewer) return Unauthorized(new { success = false, reason = "bad_token" });
            try
            {
                var reason = await _sounds.PlayAsync(viewer, buttonId);
                return Ok(new { success = true, played = reason == null, reason });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[TwitchExtension] Error pidiendo el botón {Button} en {Channel}", buttonId, viewer.ChannelId);
                return StatusCode(500, new { success = false });
            }
        }

        /// <summary>F7.6 — Antes de cobrar Bits. allowed = false trae el motivo y no se cobra nada.</summary>
        [HttpPost("sounds/{buttonId:long}/bits/check")]
        public async Task<IActionResult> CheckBits(long buttonId)
        {
            if (!_auth.Configured) return NotFound(new { success = false });
            if (Viewer() is not ExtensionViewer viewer) return Unauthorized(new { success = false, reason = "bad_token" });
            try
            {
                var (reason, sku) = await _sounds.CheckBitsAsync(viewer, buttonId);
                return Ok(new { success = true, allowed = sku != null, reason, sku, pass = sku == null ? null : _auth.SignPass(new BitsPass(viewer.ChannelId, buttonId, sku)) });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[TwitchExtension] Error revisando el botón {Button} con Bits en {Channel}", buttonId, viewer.ChannelId);
                return StatusCode(500, new { success = false });
            }
        }

        public sealed record PaidRequest(string? Pass, string? Receipt);

        /// <summary>F7.6 — Después de cobrar: comprueba el recibo de Twitch y suena una sola vez. Repetirlo es seguro.</summary>
        [HttpPost("sounds/bits/play")]
        public async Task<IActionResult> PlayPaid([FromBody] PaidRequest request)
        {
            if (!_auth.Configured) return NotFound(new { success = false });
            if (Viewer() is not ExtensionViewer viewer) return Unauthorized(new { success = false, reason = "bad_token" });
            var pass = _auth.ReadPass(request.Pass); var receipt = _auth.ReadReceipt(request.Receipt);
            if (pass == null || receipt == null)
            {
                _logger.LogWarning("[TwitchExtension] Pago con Bits sin comprobar en {Channel}: permiso {Pass}, recibo {Receipt}", viewer.ChannelId, pass != null, receipt != null);
                return Ok(new { success = true, played = false, reason = "bad_receipt" });
            }
            try
            {
                var reason = await _sounds.PlayPaidAsync(viewer, pass, receipt);
                if (reason != null) _logger.LogWarning("[TwitchExtension] Pago {Transaction} de {Bits} Bits en {Channel} no sonó: {Reason}", receipt.TransactionId, receipt.Bits, viewer.ChannelId, reason);
                return Ok(new { success = true, played = reason == null, reason });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[TwitchExtension] Error con el pago {Transaction} en {Channel}", receipt.TransactionId, viewer.ChannelId);
                return StatusCode(500, new { success = false });
            }
        }
    }
}
