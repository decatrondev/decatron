using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.Payments.MercadoPago
{
    /// <summary>
    /// Renueva una vez al día las conexiones de Mercado Pago que vencen en menos de 30 días (duran 180), aunque nadie haya cobrado.
    /// Mercado Pago está solo en el tenant 1 (decatron.net), que es el ambiente de las tareas de fondo.
    /// </summary>
    public class MercadoPagoTokenRefreshService : BackgroundService
    {
        private readonly IServiceProvider _sp;
        private readonly ILogger<MercadoPagoTokenRefreshService> _logger;

        public MercadoPagoTokenRefreshService(IServiceProvider sp, ILogger<MercadoPagoTokenRefreshService> logger) { _sp = sp; _logger = logger; }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try { await Task.Delay(TimeSpan.FromMinutes(3), stoppingToken); } catch (OperationCanceledException) { return; }
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = _sp.CreateScope();
                    var mp = scope.ServiceProvider.GetRequiredService<MercadoPagoService>();
                    if (mp.IsConfigured)
                    {
                        var n = await mp.RefreshDueAsync(stoppingToken);
                        if (n > 0) _logger.LogInformation("[MercadoPago] Renovadas {Count} conexión(es)", n);
                    }
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    _logger.LogError(ex, "[MercadoPago] Error renovando conexiones");
                }
                try { await Task.Delay(TimeSpan.FromHours(24), stoppingToken); } catch (OperationCanceledException) { return; }
            }
        }
    }
}
