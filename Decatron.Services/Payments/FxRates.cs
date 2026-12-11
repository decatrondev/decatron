using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.Payments
{
    /// <summary>
    /// Tipo de cambio del día para cobrar con Mercado Pago en la moneda local del streamer (CLP, PEN, ARS...).
    /// Fuente: ExchangeRate-API, acceso abierto sin clave (https://www.exchangerate-api.com/docs/free), base USD,
    /// se actualiza una vez al día; pide atribución donde se muestre. Se guarda en memoria 6 h; si falla se usa el último bueno.
    /// </summary>
    public class FxRates
    {
        private const string Url = "https://open.er-api.com/v6/latest/USD";
        private static readonly TimeSpan Ttl = TimeSpan.FromHours(6);
        private readonly IHttpClientFactory _http;
        private readonly ILogger<FxRates> _logger;
        private readonly SemaphoreSlim _gate = new(1, 1);
        private IReadOnlyDictionary<string, decimal>? _perUsd;
        private DateTime _loadedAt = DateTime.MinValue;

        public FxRates(IHttpClientFactory http, ILogger<FxRates> logger) { _http = http; _logger = logger; }

        /// <summary>Cuántas unidades de <paramref name="to"/> vale 1 de <paramref name="from"/>. Null si no hay datos.</summary>
        public async Task<decimal?> RateAsync(string from, string to, CancellationToken ct = default)
        {
            if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase)) return 1m;
            var rates = await GetAsync(ct);
            return rates == null ? null : PaymentMath.Rate(rates, from, to);
        }

        private async Task<IReadOnlyDictionary<string, decimal>?> GetAsync(CancellationToken ct)
        {
            if (_perUsd != null && DateTime.UtcNow - _loadedAt < Ttl) return _perUsd;
            await _gate.WaitAsync(ct);
            try
            {
                if (_perUsd != null && DateTime.UtcNow - _loadedAt < Ttl) return _perUsd;
                try
                {
                    using var client = _http.CreateClient();
                    client.Timeout = TimeSpan.FromSeconds(10);
                    using var doc = JsonDocument.Parse(await client.GetStringAsync(Url, ct));
                    var root = doc.RootElement;
                    if (root.GetProperty("result").GetString() != "success") throw new InvalidOperationException("result != success");
                    var dict = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
                    foreach (var p in root.GetProperty("rates").EnumerateObject())
                        if (p.Value.TryGetDecimal(out var v) && v > 0) dict[p.Name] = v;
                    _perUsd = dict;
                    _loadedAt = DateTime.UtcNow;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Se reintenta en 10 minutos; mientras, se usa el último bueno (si hay).
                    _logger.LogWarning("[FxRates] No se pudo actualizar el tipo de cambio: {Type}", ex.GetType().Name);
                    _loadedAt = DateTime.UtcNow - Ttl + TimeSpan.FromMinutes(10);
                }
                return _perUsd;
            }
            finally { _gate.Release(); }
        }
    }

    /// <summary>Cuentas puras de pagos (sin red).</summary>
    public static class PaymentMath
    {
        /// <summary>Tasa from→to a partir de tasas por USD. Null si falta alguna moneda.</summary>
        public static decimal? Rate(IReadOnlyDictionary<string, decimal> perUsd, string from, string to)
        {
            decimal f = string.Equals(from, "USD", StringComparison.OrdinalIgnoreCase) ? 1m : perUsd.TryGetValue(from, out var a) ? a : 0m;
            decimal t = string.Equals(to, "USD", StringComparison.OrdinalIgnoreCase) ? 1m : perUsd.TryGetValue(to, out var b) ? b : 0m;
            if (f <= 0 || t <= 0) return null;
            return t / f;
        }

        /// <summary>Monto convertido y redondeado como lo cobra Mercado Pago (entero en CLP/COP, 2 decimales en el resto).</summary>
        public static decimal ToLocal(decimal amount, decimal rate, string localCurrency)
        {
            var v = amount * rate;
            return MercadoPago.MercadoPagoRules.IsZeroDecimal(localCurrency)
                ? Math.Round(v, 0, MidpointRounding.AwayFromZero)
                : Math.Round(v, 2, MidpointRounding.AwayFromZero);
        }
    }
}
