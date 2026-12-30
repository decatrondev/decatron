using System;
using System.IO;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Tasks;
using Decatron.Core.Interfaces;
using Decatron.Services;
using Decatron.Services.Payments.MercadoPago;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Decatron.Controllers
{
    /// <summary>
    /// Mercado Pago (MP1): el dueño del canal conecta su propia cuenta por OAuth para recibir pagos a su nombre.
    /// Solo el dueño (no editores): la cuenta conectada decide a dónde va el dinero. Solo en decatron.net (tenant 1) por ahora.
    /// </summary>
    [ApiController]
    [Route("api/tips/mercadopago")]
    public class MercadoPagoController : ControllerBase
    {
        private const long MainTenant = 1;
        private readonly MercadoPagoService _mp;
        private readonly MercadoPagoCheckoutService _checkout;
        private readonly ITipsService _tips;
        private readonly ITenantContext _tenant;
        private readonly ILogger<MercadoPagoController> _logger;

        public MercadoPagoController(MercadoPagoService mp, MercadoPagoCheckoutService checkout, ITipsService tips, ITenantContext tenant, ILogger<MercadoPagoController> logger)
        {
            _mp = mp; _checkout = checkout; _tips = tips; _tenant = tenant; _logger = logger;
        }

        private long UserId => long.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : 0;

        /// <summary>Canal activo: el mismo criterio que TipsController (sesión tras cambiar de canal, luego claim, luego el propio).</summary>
        private long ChannelOwnerId
        {
            get
            {
                var s = HttpContext.Session.GetString("ActiveChannelId");
                if (!string.IsNullOrEmpty(s) && long.TryParse(s, out var sid)) return sid;
                if (long.TryParse(User.FindFirst("ChannelOwnerId")?.Value, out var cid)) return cid;
                return UserId;
            }
        }

        private bool Available => _tenant.TenantId == MainTenant && _mp.IsAvailableFor(UserId);

        [Authorize]
        [HttpGet("status")]
        [Decatron.Attributes.RequirePermission("settings", "control_total")]
        public async Task<IActionResult> Status()
        {
            if (!Available) return Ok(new { available = false });
            var owner = ChannelOwnerId;
            var isOwner = owner == UserId;
            var c = await _mp.GetConnectionAsync(owner, HttpContext.RequestAborted);
            return Ok(new
            {
                available = true,
                isOwner,
                connected = c != null,
                status = c?.Status,
                siteId = c?.SiteId,
                siteSupported = c == null || _mp.CanCharge(c),
                authMode = c?.AuthMode,
                currency = c?.Currency,
                nickname = c?.Nickname,
                liveMode = c?.LiveMode ?? false,
                testMode = c?.TestMode ?? false,
                testChannel = await _mp.IsTestChannelAsync(owner, HttpContext.RequestAborted),
                notTestUser = c != null && c.TestMode && !MercadoPagoRules.LooksLikeTestUser(c.Nickname),
                connectedAt = c?.ConnectedAt,
            });
        }

        [Authorize]
        [HttpGet("connect")]
        [Decatron.Attributes.RequirePermission("settings", "control_total")]
        public IActionResult Connect()
        {
            if (!Available) return NotFound(new { error = "not_available" });
            if (ChannelOwnerId != UserId) return StatusCode(StatusCodes.Status403Forbidden, new { error = "owner_only" });
            return Ok(new { authUrl = _mp.StartConnect(UserId) });
        }

        /// <summary>Vuelta de Mercado Pago. Sin sesión obligatoria: el state (un solo uso, 10 min) dice de qué canal es.</summary>
        [AllowAnonymous]
        [HttpGet("callback")]
        public async Task<IActionResult> Callback([FromQuery] string? code, [FromQuery] string? state, [FromQuery] string? error)
        {
            if (!string.IsNullOrEmpty(error))
                return Redirect("/features/tips?mp=error&reason=denied");
            var r = await _mp.CompleteConnectAsync(code, state, HttpContext.RequestAborted);
            return Redirect(r.Ok ? "/features/tips?mp=success" : $"/features/tips?mp=error&reason={Uri.EscapeDataString(r.Error ?? "unknown")}");
        }

        public sealed class ConnectOwnRequest
        {
            public string? ClientId { get; set; }
            public string? ClientSecret { get; set; }
        }

        /// <summary>Conectar con el Client ID y Client Secret de la aplicación propia del streamer (para cuentas de cualquier país).</summary>
        [Authorize]
        [HttpPost("connect-own")]
        [Decatron.Attributes.RequirePermission("settings", "control_total")]
        public async Task<IActionResult> ConnectOwn([FromBody] ConnectOwnRequest req)
        {
            if (!Available) return NotFound(new { error = "not_available" });
            if (ChannelOwnerId != UserId) return StatusCode(StatusCodes.Status403Forbidden, new { error = "owner_only" });
            var r = await _mp.ConnectOwnAsync(UserId, req?.ClientId, req?.ClientSecret, HttpContext.RequestAborted);
            return r.Ok ? Ok(new { success = true }) : BadRequest(new { error = r.Error });
        }

        [Authorize]
        [HttpPost("disconnect")]
        [Decatron.Attributes.RequirePermission("settings", "control_total")]
        public async Task<IActionResult> Disconnect()
        {
            if (!Available) return NotFound(new { error = "not_available" });
            if (ChannelOwnerId != UserId) return StatusCode(StatusCodes.Status403Forbidden, new { error = "owner_only" });
            await _mp.DisconnectAsync(UserId, HttpContext.RequestAborted);
            return Ok(new { success = true });
        }

        // ------------------------------------------------------------------ MP2: cobrar tips

        public sealed class CreateMpTipRequest
        {
            public string ChannelName { get; set; } = "";
            public string? DonorName { get; set; }
            public decimal Amount { get; set; }
            public string? Message { get; set; }
            /// <summary>Biblioteca de sonidos F4.4: botón elegido (opcional).</summary>
            public long? SoundButtonId { get; set; }
        }

        /// <summary>Página pública de tips: crea el cobro y devuelve la URL de Mercado Pago a la que se manda al espectador.</summary>
        [AllowAnonymous]
        [HttpPost("create")]
        public async Task<IActionResult> Create([FromBody] CreateMpTipRequest req, [FromServices] Decatron.Services.Payments.TipsRequestGuard guard)
        {
            if (_tenant.TenantId != MainTenant) return NotFound(new { error = "mp_unavailable" });
            var config = await _tips.GetConfigByChannel(req.ChannelName ?? "");
            if (config == null || !config.IsEnabled) return BadRequest(new { error = "tips_disabled" });
            var donor = (req.DonorName ?? "").Trim();
            var message = (req.Message ?? "").Trim();
            if (donor.Length == 0 || donor.Length > 50) return BadRequest(new { error = "donor_name" });
            if (config.RequireMessage && message.Length == 0) return BadRequest(new { error = "message_required" });
            if (message.Length > Math.Min(config.MaxMessageLength, 500)) return BadRequest(new { error = "message_too_long" });
            if (req.Amount < config.MinAmount || req.Amount > config.MaxAmount) return BadRequest(new { error = "amount" });
            var blocked = await guard.CheckAsync(config, donor, message, Decatron.Services.Payments.TipsRequestGuard.ClientIp(HttpContext));
            if (blocked != null) return BadRequest(new { error = blocked });
            var amount = Math.Round(req.Amount, 2);
            var r = await _checkout.CreateTipAsync(config, config.UserId, donor.Replace("|", ""), message.Replace("|", ""), amount, HttpContext.RequestAborted,
                req.SoundButtonId is > 0 ? req.SoundButtonId : null);
            if (!r.Ok) return BadRequest(new { error = r.Error });
            return Ok(new { initPoint = r.InitPoint, reference = r.Reference });
        }

        /// <summary>Estado de un cobro al volver de Mercado Pago. Con payment_id se consulta el pago para no depender del aviso.</summary>
        [AllowAnonymous]
        [HttpGet("payment/{reference}")]
        public async Task<IActionResult> Payment(string reference, [FromQuery(Name = "payment_id")] long? paymentId,
            [FromServices] Decatron.Services.Payments.TipsRequestGuard guard)
        {
            if (_tenant.TenantId != MainTenant || string.IsNullOrEmpty(reference) || reference.Length > 64) return NotFound();
            var row = paymentId is > 0
                ? await _checkout.SyncFromReturnAsync(reference, paymentId.Value, HttpContext.RequestAborted)
                : await _checkout.GetByReferenceAsync(reference, HttpContext.RequestAborted);
            if (row == null) return NotFound();
            // La espera entre donaciones empieza cuando quien dona vuelve con el pago aprobado (el aviso de Mercado Pago no trae su IP).
            if (row.Status == "approved" && paymentId is > 0 && row.Purpose != "gift")
                guard.MarkCompleted(await _tips.GetConfigByChannel(row.ChannelName), Decatron.Services.Payments.TipsRequestGuard.ClientIp(HttpContext));
            return Ok(new
            {
                status = row.Status,
                channelName = row.ChannelName,
                amount = row.Amount,
                currency = row.Currency,
                localAmount = row.LocalAmount,
                localCurrency = row.LocalCurrency,
            });
        }

        /// <summary>
        /// Avisos de Mercado Pago. Se comprueba la firma (x-signature) y se responde 200 rápido.
        /// MP1 atiende la desvinculación (mp-connect); los pagos se procesan en MP2.
        /// </summary>
        [AllowAnonymous]
        [HttpPost("webhook")]
        public async Task<IActionResult> Webhook()
        {
            string body;
            using (var reader = new StreamReader(Request.Body))
                body = await reader.ReadToEndAsync();
            var dataId = Request.Query["data.id"].ToString();
            var type = Request.Query["type"].ToString();
            if (string.IsNullOrEmpty(type)) type = Request.Query["topic"].ToString();

            JsonElement root = default;
            var parsed = false;
            try { using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body); root = doc.RootElement.Clone(); parsed = true; } catch { }
            if (parsed)
            {
                if (string.IsNullOrEmpty(type) && root.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String) type = t.GetString() ?? "";
                if (string.IsNullOrEmpty(dataId) && root.TryGetProperty("data", out var d) && d.TryGetProperty("id", out var di)) dataId = di.ToString();
            }

            var signed = MercadoPagoRules.VerifySignature(_mp.WebhookSecret, Request.Headers["x-signature"].ToString(),
                Request.Headers["x-request-id"].ToString(), Request.Query["data.id"].ToString(), DateTime.UtcNow);
            if (!signed)
            {
                // Cuenta conectada con su propia aplicación: Mercado Pago firma el aviso con el secreto de ESA aplicación, que no
                // tenemos. Se acepta solo un aviso de pago de esa cuenta, y no se confía en su contenido: el pago se lee de
                // Mercado Pago con el token del streamer y se exige nuestra referencia y el monto (SyncAsync).
                if (type == "payment" && long.TryParse(dataId, out var ownPayment) && parsed
                    && root.TryGetProperty("user_id", out var ou) && long.TryParse(ou.ToString(), out var ownUser)
                    && await _mp.IsOwnCredentialsUserAsync(ownUser, HttpContext.RequestAborted))
                {
                    _logger.LogInformation("[MercadoPago] Aviso de pago {Payment} sin nuestra firma de una cuenta con aplicación propia: se consulta el pago", ownPayment);
                    await _checkout.SyncFromWebhookAsync(ownPayment, ownUser, HttpContext.RequestAborted);
                    return Ok();
                }
                _logger.LogWarning("[MercadoPago] Aviso con firma inválida (tipo {Type})", type);
                return Unauthorized();
            }

            var action = parsed && root.TryGetProperty("action", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() : null;
            _logger.LogInformation("[MercadoPago] Aviso {Type} {Action} data {DataId}", type, action, dataId);

            if (type == "payment" && long.TryParse(dataId, out var paymentId) && parsed
                && root.TryGetProperty("user_id", out var pu) && long.TryParse(pu.ToString(), out var payUser))
            {
                await _checkout.SyncFromWebhookAsync(paymentId, payUser, HttpContext.RequestAborted);
                return Ok();
            }

            if (type == "mp-connect" && action == "application.deauthorized" && parsed
                && root.TryGetProperty("user_id", out var u) && long.TryParse(u.ToString(), out var mpUser))
            {
                await _mp.MarkRevokedAsync(mpUser, HttpContext.RequestAborted);
            }
            return Ok();
        }
    }
}
