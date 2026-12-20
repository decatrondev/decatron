using Decatron.Data;
using Decatron.Services.Tenancy;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.SoundLibrary
{
    /// <summary>
    /// F5.2 — Cada hora, en cada tenant: los pedidos de retiro abiertos cuyo plazo de 14 días venció sin apelación quedan firmes
    /// (SoundTakedownReview.FirmExpiredAsync) y se avisa al Discord de admins.
    /// Config: SoundLibrary:TakedownSweepEnabled (true), SoundLibrary:TakedownSweepMinutes (60, mínimo 10).
    /// </summary>
    public sealed class SoundTakedownBackgroundService : BackgroundService
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly TenantTaskRunner _tenants;
        private readonly IConfiguration _config;
        private readonly SoundTakedownNotifier _notifier;
        private readonly ILogger<SoundTakedownBackgroundService> _logger;

        public SoundTakedownBackgroundService(IServiceScopeFactory scopes, TenantTaskRunner tenants, IConfiguration config,
            SoundTakedownNotifier notifier, ILogger<SoundTakedownBackgroundService> logger)
        {
            _scopes = scopes; _tenants = tenants; _config = config; _notifier = notifier; _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (!_config.GetValue("SoundLibrary:TakedownSweepEnabled", true))
            {
                _logger.LogInformation("[SoundTakedown] Revisión de plazos apagada por configuración");
                return;
            }
            var minutes = Math.Max(10, _config.GetValue("SoundLibrary:TakedownSweepMinutes", 60));
            try { await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken); } catch (OperationCanceledException) { return; }

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await _tenants.ForEachTenantAsync("sound-takedowns", async tenantId => await SweepAsync(tenantId), stoppingToken);
                }
                // Un tiempo agotado de HttpClient también es OperationCanceledException: solo se deja pasar el apagado real.
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    _logger.LogError(ex, "[SoundTakedown] Error en la revisión de plazos");
                }
                try { await Task.Delay(TimeSpan.FromMinutes(minutes), stoppingToken); } catch (OperationCanceledException) { break; }
            }
        }

        private async Task SweepAsync(long tenantId)
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<DecatronDbContext>();
            var firmed = await SoundTakedownReview.FirmExpiredAsync(db, DateTime.UtcNow);
            foreach (var f in firmed)
            {
                _logger.LogInformation("[SoundTakedown] Retiro firme por plazo (tenant {Tenant}): sonido {Sound} «{Name}», {Reports} pedido(s)",
                    tenantId, f.SoundId, f.SoundName, f.Reports);
                await _notifier.FirmedAsync(f.SoundName, f.Author);
            }
        }
    }
}
