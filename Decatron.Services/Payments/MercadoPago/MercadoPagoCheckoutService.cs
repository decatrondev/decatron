using System;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Core.Models;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.Payments.MercadoPago
{
    public sealed record MpCreateResult(bool Ok, string? Error = null, string? InitPoint = null, string? Reference = null);

    /// <summary>
    /// MP2: cobro de tips con Mercado Pago (Checkout Pro con el token del streamer). El monto se elige en la moneda del streamer
    /// y se cobra el equivalente en la moneda de su cuenta; el tip se registra en la moneda del streamer (timer y rankings no cambian).
    /// El tip se registra una sola vez: lo confirma el aviso de Mercado Pago o la vuelta del espectador, lo que llegue primero.
    /// </summary>
    public class MercadoPagoCheckoutService
    {
        private readonly DecatronDbContext _db;
        private readonly MercadoPagoService _mp;
        private readonly FxRates _fx;
        private readonly ITipsService _tips;
        private readonly IHttpClientFactory _http;
        private readonly IConfiguration _config;
        private readonly ILogger<MercadoPagoCheckoutService> _logger;

        public MercadoPagoCheckoutService(DecatronDbContext db, MercadoPagoService mp, FxRates fx, ITipsService tips,
            IHttpClientFactory http, IConfiguration config, ILogger<MercadoPagoCheckoutService> logger)
        {
            _db = db; _mp = mp; _fx = fx; _tips = tips; _http = http; _config = config; _logger = logger;
        }

        private string PublicBase => (_config["MercadoPagoSettings:PublicBaseUrl"] ?? "https://decatron.net").TrimEnd('/');

        /// <summary>Datos para la página pública: moneda local y tasa. Null si este canal no puede cobrar con Mercado Pago.</summary>
        public async Task<(string Currency, decimal Rate)?> QuoteAsync(long channelOwnerId, string streamerCurrency, CancellationToken ct = default)
        {
            if (!_mp.IsAvailableFor(channelOwnerId)) return null;
            var c = await _mp.GetConnectionAsync(channelOwnerId, ct);
            if (c == null || c.Status != "connected" || string.IsNullOrEmpty(c.Currency)) return null;
            var rate = await _fx.RateAsync(streamerCurrency, c.Currency, ct);
            return rate == null ? null : (c.Currency, rate.Value);
        }

        public async Task<MpCreateResult> CreateTipAsync(TipsConfig config, long channelOwnerId, string donorName, string? message, decimal amount, CancellationToken ct = default)
        {
            var quote = await QuoteAsync(channelOwnerId, config.Currency, ct);
            if (quote == null) return new(false, "mp_unavailable");
            var token = await _mp.GetValidAccessTokenAsync(channelOwnerId, ct);
            if (token == null) return new(false, "mp_unavailable");
            var conn = await _mp.GetConnectionAsync(channelOwnerId, ct);
            var test = conn?.TestMode == true;

            var local = PaymentMath.ToLocal(amount, quote.Value.Rate, quote.Value.Currency);
            if (local <= 0) return new(false, "amount");
            var now = DateTime.UtcNow;
            var row = new MercadoPagoPayment
            {
                ChannelOwnerId = channelOwnerId,
                ChannelName = config.ChannelName,
                ExternalReference = Guid.NewGuid().ToString("N"),
                Purpose = "tip",
                DonorName = donorName,
                Message = string.IsNullOrWhiteSpace(message) ? null : message,
                Amount = amount,
                Currency = config.Currency,
                LocalAmount = local,
                LocalCurrency = quote.Value.Currency,
                Rate = quote.Value.Rate,
                Status = "created",
                TestMode = test,
                CreatedAt = now,
                UpdatedAt = now,
            };
            _db.MercadoPagoPayments.Add(row);
            await _db.SaveChangesAsync(ct);

            var back = $"{PublicBase}/tip/{Uri.EscapeDataString(config.ChannelName)}?mp_ref={row.ExternalReference}";
            var pref = new
            {
                items = new[] { new { id = "tip", title = $"Tip para {config.ChannelName}", quantity = 1, unit_price = local, currency_id = row.LocalCurrency } },
                external_reference = row.ExternalReference,
                back_urls = new { success = back, pending = back, failure = back },
                auto_return = "approved",
                notification_url = $"{PublicBase}/api/tips/mercadopago/webhook?source_news=webhooks",
                statement_descriptor = "DECATRON",
            };
            try
            {
                using var client = _http.CreateClient();
                client.Timeout = TimeSpan.FromSeconds(20);
                using var req = new HttpRequestMessage(HttpMethod.Post, $"{MercadoPagoRules.ApiBase}/checkout/preferences")
                {
                    Content = new StringContent(JsonSerializer.Serialize(pref), Encoding.UTF8, "application/json")
                };
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                req.Headers.Add("X-Idempotency-Key", row.ExternalReference);
                using var res = await client.SendAsync(req, ct);
                var text = await res.Content.ReadAsStringAsync(ct);
                if (!res.IsSuccessStatusCode)
                {
                    _logger.LogWarning("[MercadoPago] Crear preferencia respondió {Status} para {Channel}: {Body}", (int)res.StatusCode, config.ChannelName, Trim(text));
                    row.Status = "cancelled"; row.UpdatedAt = DateTime.UtcNow; await _db.SaveChangesAsync(ct);
                    return new(false, "mp_error");
                }
                using var doc = JsonDocument.Parse(text);
                row.PreferenceId = doc.RootElement.TryGetProperty("id", out var id) ? id.GetString() : null;
                var init = doc.RootElement.TryGetProperty("init_point", out var ip) ? ip.GetString() : null;
                // Siempre init_point, también en modo prueba: con usuarios de prueba Mercado Pago pide el checkout normal.
                // El de sandbox_init_point (sandbox.mercadopago...) se quedaba con el botón Pagar sin hacer nada (2026-12-12).
                row.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync(ct);
                if (string.IsNullOrEmpty(init)) return new(false, "mp_error");
                return new(true, null, init, row.ExternalReference);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "[MercadoPago] Error creando la preferencia para {Channel}", config.ChannelName);
                return new(false, "mp_error");
            }
        }

        public Task<MercadoPagoPayment?> GetByReferenceAsync(string reference, CancellationToken ct = default)
            => _db.MercadoPagoPayments.AsNoTracking().FirstOrDefaultAsync(p => p.ExternalReference == reference, ct);

        /// <summary>Aviso de pago: la cuenta del streamer viene en user_id. Busca su token y sincroniza.</summary>
        public async Task SyncFromWebhookAsync(long mpPaymentId, long mpUserId, CancellationToken ct = default)
        {
            var conn = await _db.MercadoPagoConnections.AsNoTracking().FirstOrDefaultAsync(c => c.MpUserId == mpUserId, ct);
            if (conn == null) { _logger.LogInformation("[MercadoPago] Aviso de pago {Payment} de una cuenta no conectada ({MpUser})", mpPaymentId, mpUserId); return; }
            var token = await _mp.GetValidAccessTokenAsync(conn.ChannelOwnerId, ct);
            if (token == null) return;
            await SyncAsync(mpPaymentId, token, null, ct);
        }

        /// <summary>Vuelta del espectador con ?payment_id: se consulta el pago con el token del canal de esa referencia.</summary>
        public async Task<MercadoPagoPayment?> SyncFromReturnAsync(string reference, long mpPaymentId, CancellationToken ct = default)
        {
            var row = await GetByReferenceAsync(reference, ct);
            if (row == null) return null;
            if (!IsFinal(row.Status))
            {
                var token = await _mp.GetValidAccessTokenAsync(row.ChannelOwnerId, ct);
                if (token != null) await SyncAsync(mpPaymentId, token, reference, ct);
            }
            return await GetByReferenceAsync(reference, ct);
        }

        private static bool IsFinal(string status) => status is "approved" or "rejected" or "cancelled" or "refunded" or "charged_back";

        private async Task SyncAsync(long mpPaymentId, string token, string? expectedReference, CancellationToken ct)
        {
            JsonElement p;
            try
            {
                using var client = _http.CreateClient();
                client.Timeout = TimeSpan.FromSeconds(15);
                using var req = new HttpRequestMessage(HttpMethod.Get, $"{MercadoPagoRules.ApiBase}/v1/payments/{mpPaymentId}");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using var res = await client.SendAsync(req, ct);
                if (!res.IsSuccessStatusCode) { _logger.LogWarning("[MercadoPago] Consultar pago {Payment} respondió {Status}", mpPaymentId, (int)res.StatusCode); return; }
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
                p = doc.RootElement.Clone();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "[MercadoPago] Error consultando el pago {Payment}", mpPaymentId);
                return;
            }

            var reference = p.TryGetProperty("external_reference", out var er) ? er.GetString() : null;
            if (string.IsNullOrEmpty(reference) || (expectedReference != null && reference != expectedReference))
            {
                _logger.LogWarning("[MercadoPago] Pago {Payment} sin referencia nuestra o de otra referencia", mpPaymentId);
                return;
            }
            var mpStatus = p.TryGetProperty("status", out var s) ? s.GetString() ?? "" : "";
            var paid = p.TryGetProperty("transaction_amount", out var ta) && ta.TryGetDecimal(out var tav) ? tav : 0m;
            var currency = p.TryGetProperty("currency_id", out var cu) ? cu.GetString() ?? "" : "";
            var status = MercadoPagoRules.MapPaymentStatus(mpStatus);

            var row = await _db.MercadoPagoPayments.FirstOrDefaultAsync(x => x.ExternalReference == reference, ct);
            if (row == null) { _logger.LogWarning("[MercadoPago] Pago {Payment} con referencia desconocida", mpPaymentId); return; }

            if (status == "approved")
            {
                if (!MercadoPagoRules.AmountMatches(row.LocalAmount, row.LocalCurrency, paid, currency))
                {
                    _logger.LogWarning("[MercadoPago] Pago {Payment} aprobado con monto distinto ({Paid} {Cur} vs {Exp} {ExpCur}); no se registra", mpPaymentId, paid, currency, row.LocalAmount, row.LocalCurrency);
                    return;
                }
                // Solo uno gana: cambia a approved únicamente si todavía no tenía tip.
                var won = await _db.MercadoPagoPayments
                    .Where(x => x.Id == row.Id && x.TipId == null && x.Status != "approved")
                    .ExecuteUpdateAsync(u => u.SetProperty(x => x.Status, "approved").SetProperty(x => x.MpPaymentId, mpPaymentId).SetProperty(x => x.UpdatedAt, DateTime.UtcNow), ct);
                if (won == 0) return;
                var tip = await _tips.RecordTip(row.ChannelName, row.DonorName, null, row.Amount, row.Currency, row.Message, $"MP-{mpPaymentId}", "mercadopago");
                await _db.MercadoPagoPayments.Where(x => x.Id == row.Id)
                    .ExecuteUpdateAsync(u => u.SetProperty(x => x.TipId, tip.Id), ct);
                // Tip de prueba: la alerta sale igual (sirve para probar), pero no cuenta en historial, rankings ni estadísticas.
                if (row.TestMode)
                    await _db.TipsHistory.Where(t => t.Id == tip.Id).ExecuteUpdateAsync(u => u.SetProperty(t => t.Status, "test"), ct);
                _logger.LogInformation("[MercadoPago] Tip registrado: {Amount} {Cur} ({Local} {LocalCur}) de {Donor} a {Channel}", row.Amount, row.Currency, row.LocalAmount, row.LocalCurrency, row.DonorName, row.ChannelName);
                return;
            }

            if (row.Status == status) return;
            if (row.Status == "approved" && status == "pending") return; // nunca se retrocede
            row.Status = status;
            row.MpPaymentId ??= mpPaymentId;
            row.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);

            if ((status == "refunded" || status == "charged_back") && row.TipId != null)
            {
                await _db.TipsHistory.Where(t => t.Id == row.TipId)
                    .ExecuteUpdateAsync(u => u.SetProperty(t => t.Status, "refunded"), ct);
                _logger.LogInformation("[MercadoPago] Tip {Tip} marcado como devuelto ({Status})", row.TipId, status);
            }
        }

        private static string Trim(string s) => s.Length > 300 ? s[..300] : s;
    }
}
