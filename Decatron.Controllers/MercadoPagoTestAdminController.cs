using System;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Attributes;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.Payments.MercadoPago;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Decatron.Controllers
{
    /// <summary>
    /// Modo prueba de Mercado Pago por canal (no global: el dinero de tips y regalos va a la cuenta de cada streamer).
    /// Un canal en prueba conecta Mercado Pago con test_token=true; sus tips quedan con estado «test» y sus regalos marcados.
    /// Al quitarlo se borran sus regalos y cobros de prueba y se desconecta la cuenta de prueba (tiene que volver a conectar la real).
    /// </summary>
    [ApiController]
    [Route("api/admin/mercadopago/test-channels")]
    [Authorize]
    [RequireSystemOwner]
    public class MercadoPagoTestAdminController : ControllerBase
    {
        private const long MainTenant = 1;
        private readonly DecatronDbContext _db;
        private readonly ITenantContext _tenant;
        private readonly ILogger<MercadoPagoTestAdminController> _logger;

        public MercadoPagoTestAdminController(DecatronDbContext db, ITenantContext tenant, ILogger<MercadoPagoTestAdminController> logger)
        {
            _db = db; _tenant = tenant; _logger = logger;
        }

        private long UserId => long.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : 0;

        [HttpGet]
        public async Task<IActionResult> List(CancellationToken ct)
        {
            if (_tenant.TenantId != MainTenant) return NotFound();
            var rows = await _db.MercadoPagoTestChannels.AsNoTracking().OrderBy(t => t.CreatedAt).ToListAsync(ct);
            var ids = rows.Select(r => r.ChannelOwnerId).ToList();
            var users = await _db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).Select(u => new { u.Id, u.Login, u.DisplayName }).ToListAsync(ct);
            var conns = await _db.MercadoPagoConnections.AsNoTracking().Where(c => ids.Contains(c.ChannelOwnerId))
                .Select(c => new { c.ChannelOwnerId, c.Status, c.TestMode, c.SiteId, c.Nickname }).ToListAsync(ct);
            var gifts = await _db.GiftTreeGifts.AsNoTracking().Where(g => g.TestMode)
                .Join(_db.GiftTreeEvents.AsNoTracking(), g => g.EventId, e => e.Id, (g, e) => e.ChannelOwnerId)
                .Where(o => ids.Contains(o)).GroupBy(o => o).Select(g => new { Owner = g.Key, Count = g.Count() }).ToListAsync(ct);
            return Ok(rows.Select(r =>
            {
                var u = users.FirstOrDefault(x => x.Id == r.ChannelOwnerId);
                var c = conns.FirstOrDefault(x => x.ChannelOwnerId == r.ChannelOwnerId);
                return new
                {
                    channelOwnerId = r.ChannelOwnerId, login = u?.Login, display = u?.DisplayName, r.CreatedAt,
                    connection = c == null ? null : new { c.Status, c.TestMode, c.SiteId, c.Nickname, notTestUser = !MercadoPagoRules.LooksLikeTestUser(c.Nickname) },
                    testGifts = gifts.FirstOrDefault(g => g.Owner == r.ChannelOwnerId)?.Count ?? 0,
                };
            }));
        }

        public sealed class AddInput { public string Login { get; set; } = ""; }

        /// <summary>Pone un canal en prueba. Si ya tenía Mercado Pago conectado en real, hay que desconectarlo antes.</summary>
        [HttpPost]
        public async Task<IActionResult> Add([FromBody] AddInput body, CancellationToken ct)
        {
            if (_tenant.TenantId != MainTenant) return NotFound();
            var login = (body.Login ?? "").Trim().TrimStart('@').ToLowerInvariant();
            if (login.Length == 0 || login.Length > 50) return BadRequest(new { error = "invalid_login" });
            var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Login.ToLower() == login, ct);
            if (user == null) return NotFound(new { error = "channel_not_found" });
            if (await _db.MercadoPagoTestChannels.AnyAsync(t => t.ChannelOwnerId == user.Id, ct)) return Ok(new { success = true });
            var conn = await _db.MercadoPagoConnections.AsNoTracking().FirstOrDefaultAsync(c => c.ChannelOwnerId == user.Id, ct);
            if (conn != null && !conn.TestMode) return Conflict(new { error = "live_connected" });
            _db.MercadoPagoTestChannels.Add(new MercadoPagoTestChannel { ChannelOwnerId = user.Id, CreatedBy = UserId, CreatedAt = DateTime.UtcNow });
            await _db.SaveChangesAsync(ct);
            _logger.LogInformation("[MercadoPago] Canal {Owner} en modo prueba (por {By})", user.Id, UserId);
            return Ok(new { success = true });
        }

        /// <summary>Saca un canal del modo prueba: borra sus regalos y cobros de prueba y desconecta la cuenta de prueba.</summary>
        [HttpDelete("{channelOwnerId:long}")]
        public async Task<IActionResult> Remove(long channelOwnerId, CancellationToken ct)
        {
            if (_tenant.TenantId != MainTenant) return NotFound();
            var row = await _db.MercadoPagoTestChannels.FirstOrDefaultAsync(t => t.ChannelOwnerId == channelOwnerId, ct);
            if (row == null) return NotFound(new { error = "not_in_test" });

            var events = _db.GiftTreeEvents.Where(e => e.ChannelOwnerId == channelOwnerId).Select(e => e.Id);
            var gifts = await _db.GiftTreeGifts.Where(g => g.TestMode && events.Contains(g.EventId)).ExecuteDeleteAsync(ct);
            var payments = await _db.MercadoPagoPayments.Where(p => p.TestMode && p.ChannelOwnerId == channelOwnerId).ExecuteDeleteAsync(ct);
            var conns = await _db.MercadoPagoConnections.Where(c => c.ChannelOwnerId == channelOwnerId && c.TestMode).ExecuteDeleteAsync(ct);
            _db.MercadoPagoTestChannels.Remove(row);
            await _db.SaveChangesAsync(ct);
            _logger.LogInformation("[MercadoPago] Canal {Owner} sale del modo prueba: {Gifts} regalos, {Payments} cobros y {Conns} conexión de prueba borrados",
                channelOwnerId, gifts, payments, conns);
            return Ok(new { success = true, gifts, payments, connections = conns });
        }
    }
}
