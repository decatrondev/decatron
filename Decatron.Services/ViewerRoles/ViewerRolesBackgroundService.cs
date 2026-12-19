using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Services.Tenancy;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.ViewerRoles
{
    /// <summary>
    /// Revisión de los roles de los espectadores (Biblioteca de sonidos F4.5a), igual que la de seguidores: cada hora, en cada tenant,
    /// pone al día qué canales se siguen (los de la biblioteca prendida) y en Twitch baja las listas completas y crea los avisos que falten.
    /// Es la red de seguridad de los avisos perdidos (por ejemplo, mientras el bot se reiniciaba).
    /// Config: ViewerRoles:SyncEnabled (true), ViewerRoles:SyncMinutes (60, mínimo 15).
    /// </summary>
    public sealed class ViewerRolesBackgroundService : BackgroundService
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly TenantTaskRunner _tenants;
        private readonly IConfiguration _config;
        private readonly ILogger<ViewerRolesBackgroundService> _logger;

        public ViewerRolesBackgroundService(IServiceScopeFactory scopes, TenantTaskRunner tenants, IConfiguration config, ILogger<ViewerRolesBackgroundService> logger)
        {
            _scopes = scopes; _tenants = tenants; _config = config; _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (!_config.GetValue("ViewerRoles:SyncEnabled", true))
            {
                _logger.LogInformation("[ViewerRoles] Revisión apagada por configuración");
                return;
            }
            var minutes = Math.Max(15, _config.GetValue("ViewerRoles:SyncMinutes", 60));

            // Deja que el bot termine de arrancar (tokens, conduit) antes de la primera revisión
            try { await Task.Delay(TimeSpan.FromMinutes(3), stoppingToken); } catch (OperationCanceledException) { return; }

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await _tenants.ForEachTenantAsync("viewer-roles", async _ => await SweepTenantAsync(stoppingToken), stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "[ViewerRoles] Error en la revisión");
                }
                try { await Task.Delay(TimeSpan.FromMinutes(minutes), stoppingToken); } catch (OperationCanceledException) { break; }
            }
        }

        private async Task SweepTenantAsync(CancellationToken ct)
        {
            System.Collections.Generic.List<Decatron.Core.Models.ViewerRoleChannel> channels;
            using (var scope = _scopes.CreateScope())
                channels = await scope.ServiceProvider.GetRequiredService<ViewerRoleSyncService>().RefreshChannelsAsync(ct);

            int ok = 0, partial = 0;
            foreach (var channel in channels.Where(c => c.Platform == ViewerRoleRules.Twitch))
            {
                if (ct.IsCancellationRequested) return;
                try
                {
                    using var scope = _scopes.CreateScope();
                    var r = await scope.ServiceProvider.GetRequiredService<ViewerRoleSyncService>().SyncAsync(channel, ct);
                    if (r.Subs == ViewerRoleRules.StatusOk && r.Vips == ViewerRoleRules.StatusOk && r.Mods == ViewerRoleRules.StatusOk && r.Events == ViewerRoleRules.StatusOk) ok++;
                    else partial++;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    partial++;
                    _logger.LogWarning(ex, "[ViewerRoles] Falló el canal {Broadcaster}", channel.BroadcasterId);
                }
                try { await Task.Delay(TimeSpan.FromSeconds(2), ct); } catch (OperationCanceledException) { return; }
            }
            if (channels.Count > 0)
                _logger.LogInformation("[ViewerRoles] Revisión: {Total} canales seguidos, Twitch completos {Ok}, con algo pendiente {Partial}",
                    channels.Count, ok, partial);
        }
    }
}
