using System;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Data;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.GiftTree
{
    /// <summary>
    /// Apertura automática del Árbol de regalos (A5): cada minuto abre los regalos pagados de los días ya desbloqueados en los eventos
    /// con «Se abren solos», y envía los avisos por correo de los regalos abiertos (A5e). El árbol está solo en el tenant 1 (decatron.net),
    /// que es el ambiente de las tareas de fondo.
    /// </summary>
    public sealed class GiftTreeAutoOpenService : BackgroundService
    {
        private readonly IServiceProvider _sp;
        private readonly ILogger<GiftTreeAutoOpenService> _logger;

        public GiftTreeAutoOpenService(IServiceProvider sp, ILogger<GiftTreeAutoOpenService> logger) { _sp = sp; _logger = logger; }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try { await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken); } catch (OperationCanceledException) { return; }
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = _sp.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<DecatronDbContext>();
                    var opened = await GiftTreeStore.AutoOpenDueAsync(db, DateTime.UtcNow, stoppingToken);
                    if (opened.Count > 0)
                    {
                        _logger.LogInformation("[GiftTree] Abiertos solos {Count} regalo(s)", opened.Count);
                        scope.ServiceProvider.GetRequiredService<GiftTreeOverlayService>().Opened(opened, auto: true);
                    }
                    await SendNoticesAsync(scope.ServiceProvider, db, stoppingToken);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    _logger.LogError(ex, "[GiftTree] Error en la apertura automática");
                }
                try { await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken); } catch (OperationCanceledException) { return; }
            }
        }

        // Avisos por correo: solo por el correo propio (SMTP), sin pasar a Resend, para no gastar su cuota compartida.
        private async Task SendNoticesAsync(IServiceProvider sp, DecatronDbContext db, CancellationToken ct)
        {
            var config = sp.GetRequiredService<IConfiguration>();
            var max = Math.Max(0, config.GetValue<int?>("GiftTree:MaxEmailsPerDay") ?? GiftTreeNotify.DefaultMaxPerDay);
            if (max == 0) return;
            var email = sp.GetRequiredService<EmailService>();
            var publicBase = config["GiftTree:PublicBaseUrl"] ?? "https://decatron.net";
            var sent = await GiftTreeNotify.SendDueAsync(db, async (to, subject, html) =>
                (await email.SendEmailAsync(to, subject, html, "Decatron <support@decatron.net>", allowFallback: false)).success,
                publicBase, max, DateTime.UtcNow, _logger, ct);
            if (sent > 0) _logger.LogInformation("[GiftTree] Avisos por correo enviados: {Count}", sent);
        }
    }
}
