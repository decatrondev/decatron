using System;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Services.Tenancy;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.PlayerQueue
{
    /// <summary>
    /// Cumple o devuelve los canjes de puntos de la Cola de jugadores (F3). Se despierta enseguida cuando la cola cambia
    /// y, si no, da una vuelta cada 15 s para reintentar lo que falló (hasta PlayerQueueRewards.MaxTries veces).
    /// </summary>
    public sealed class PlayerQueueRedemptionWorker : BackgroundService
    {
        private readonly PlayerQueueRewards _rewards;
        private readonly TenantTaskRunner _tenants;
        private readonly ILogger<PlayerQueueRedemptionWorker> _logger;

        public PlayerQueueRedemptionWorker(PlayerQueueRewards rewards, TenantTaskRunner tenants, ILogger<PlayerQueueRedemptionWorker> logger)
        { _rewards = rewards; _tenants = tenants; _logger = logger; }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken); } catch (OperationCanceledException) { return; }
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await _tenants.ForEachTenantAsync("player-queue-redemptions", async _ =>
                    {
                        var n = await _rewards.ProcessDueAsync(stoppingToken);
                        if (n > 0) _logger.LogInformation("[PlayerQueue] Canjes cumplidos o devueltos: {Count}", n);
                    }, stoppingToken, module: "module.player_queue");
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    _logger.LogError(ex, "[PlayerQueue] Error cumpliendo o devolviendo canjes");
                }
                await _rewards.WaitForWorkAsync(TimeSpan.FromSeconds(15), stoppingToken);
                // Un respiro corto para juntar varios cambios seguidos en una sola vuelta.
                try { await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken); } catch (OperationCanceledException) { return; }
            }
        }
    }
}
