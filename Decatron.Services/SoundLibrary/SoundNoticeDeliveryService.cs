using System.Net;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.SoundLibrary
{
    /// <summary>
    /// F5.4 — Entrega de avisos de la biblioteca, cada minuto y en cada tenant:
    /// - Mensaje directo de Discord: los avisos pendientes de cada cuenta van juntos en un solo mensaje (se espera 1 minuto desde el más
    ///   nuevo, para juntar los que se crean a la vez). Sin users.discord_id = skipped; si Discord no lo entrega = failed. El panel los
    ///   muestra igual. Pendientes de más de 7 días (bot caído mucho tiempo) se dan por skipped.
    /// - Correo a quien reclama con la decisión final del pedido de retiro (firme o el sonido se mantiene), en su idioma.
    /// - Limpieza: los avisos leídos hace más de 90 días se borran.
    /// Config: SoundLibrary:NoticeDeliveryEnabled (true), SoundLibrary:NoticeDeliverySeconds (60, mínimo 30).
    /// </summary>
    public sealed class SoundNoticeDeliveryService : BackgroundService
    {
        private static readonly TimeSpan GroupWait = TimeSpan.FromMinutes(1);
        private static readonly TimeSpan PendingMaxAge = TimeSpan.FromDays(7);
        private static readonly TimeSpan EmailMaxAge = TimeSpan.FromDays(30);
        private const int DmMaxChars = 1900;

        private readonly IServiceScopeFactory _scopes;
        private readonly TenantTaskRunner _tenants;
        private readonly IConfiguration _config;
        private readonly ILogger<SoundNoticeDeliveryService> _logger;
        private DateTime _lastCleanup = DateTime.MinValue;

        public SoundNoticeDeliveryService(IServiceScopeFactory scopes, TenantTaskRunner tenants, IConfiguration config, ILogger<SoundNoticeDeliveryService> logger)
        {
            _scopes = scopes; _tenants = tenants; _config = config; _logger = logger;
        }

        private string BaseUrl => (_config["SoundLibrary:PublicBaseUrl"] ?? "https://decatron.net").TrimEnd('/');

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (!_config.GetValue("SoundLibrary:NoticeDeliveryEnabled", true))
            {
                _logger.LogInformation("[SoundNotices] Entrega de avisos apagada por configuración");
                return;
            }
            var seconds = Math.Max(30, _config.GetValue("SoundLibrary:NoticeDeliverySeconds", 60));
            // El cliente de Discord tarda en conectarse después de arrancar
            try { await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken); } catch (OperationCanceledException) { return; }

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    var cleanup = DateTime.UtcNow - _lastCleanup > TimeSpan.FromHours(6);
                    await _tenants.ForEachTenantAsync("sound-notices", async tenantId => await SweepAsync(tenantId, cleanup, stoppingToken), stoppingToken);
                    if (cleanup) _lastCleanup = DateTime.UtcNow;
                }
                // Un tiempo agotado de HttpClient también es OperationCanceledException: solo se deja pasar el apagado real.
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    _logger.LogError(ex, "[SoundNotices] Error en la entrega de avisos");
                }
                try { await Task.Delay(TimeSpan.FromSeconds(seconds), stoppingToken); } catch (OperationCanceledException) { break; }
            }
        }

        private async Task SweepAsync(long tenantId, bool cleanup, CancellationToken ct)
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<DecatronDbContext>();
            var now = DateTime.UtcNow;
            await DeliverDmsAsync(db, scope.ServiceProvider, now, ct);
            await SendDecisionEmailsAsync(db, scope.ServiceProvider, now, ct);
            if (cleanup)
            {
                var removed = await SoundNotices.CleanupAsync(db, now);
                if (removed > 0) _logger.LogInformation("[SoundNotices] {Count} avisos leídos hace más de 90 días borrados (tenant {Tenant})", removed, tenantId);
            }
        }

        private async Task DeliverDmsAsync(DecatronDbContext db, IServiceProvider sp, DateTime now, CancellationToken ct)
        {
            var stale = now - PendingMaxAge;
            await db.SoundLibraryNotices.Where(n => n.DmStatus == "pending" && n.CreatedAt < stale)
                .ExecuteUpdateAsync(u => u.SetProperty(n => n.DmStatus, "skipped").SetProperty(n => n.DmAt, now), ct);

            var pending = await db.SoundLibraryNotices.Where(n => n.DmStatus == "pending").OrderBy(n => n.CreatedAt).Take(500).ToListAsync(ct);
            if (pending.Count == 0) return;
            var ready = pending.GroupBy(n => n.ChannelOwnerId).Where(g => now - g.Max(n => n.CreatedAt) >= GroupWait).ToList();
            if (ready.Count == 0) return;

            var ownerIds = ready.Select(g => g.Key).ToList();
            var users = await db.Users.AsNoTracking().Where(u => ownerIds.Contains(u.Id))
                .Select(u => new { u.Id, u.DiscordId, u.PreferredLanguage }).ToDictionaryAsync(u => u.Id, ct);
            var dm = sp.GetService<IDiscordDmSender>();
            var panelUrl = $"{BaseUrl}/features/sound-alerts-nuevo";
            foreach (var g in ready)
            {
                if (ct.IsCancellationRequested) return;
                users.TryGetValue(g.Key, out var user);
                string status;
                if (dm == null || string.IsNullOrWhiteSpace(user?.DiscordId)) status = "skipped";
                else
                {
                    var text = SoundNotices.DmText(g, user!.PreferredLanguage, panelUrl);
                    if (text.Length > DmMaxChars) text = text[..DmMaxChars] + "…";
                    bool sent;
                    try { sent = await dm.SendDmAsync(user.DiscordId!, text); }
                    catch (Exception ex) { _logger.LogWarning(ex, "[SoundNotices] Falló el mensaje directo a la cuenta {Owner}", g.Key); sent = false; }
                    status = sent ? "sent" : "failed";
                }
                foreach (var n in g) { n.DmStatus = status; n.DmAt = now; }
                await db.SaveChangesAsync(ct);
                if (status != "skipped")
                    _logger.LogInformation("[SoundNotices] Mensaje directo a la cuenta {Owner}: {Status} ({Count} avisos)", g.Key, status, g.Count());
            }
        }

        private async Task SendDecisionEmailsAsync(DecatronDbContext db, IServiceProvider sp, DateTime now, CancellationToken ct)
        {
            var since = now - EmailMaxAge;
            var finals = new[] { SoundTakedownReview.Accepted, SoundTakedownReview.Rejected, SoundTakedownReview.AppealAccepted, SoundTakedownReview.AppealRejected };
            var reports = await db.SoundLibraryReports
                .Where(r => r.Kind == SoundTakedownRules.Kind && r.ConfirmedAt != null && r.DecisionEmailAt == null && r.ClaimantEmail != null
                    && finals.Contains(r.Status) && r.DecidedAt != null && r.DecidedAt >= since)
                .OrderBy(r => r.DecidedAt).Take(20).ToListAsync(ct);
            if (reports.Count == 0) return;
            var email = sp.GetRequiredService<EmailService>();
            var ids = reports.Select(r => r.SoundId).Distinct().ToList();
            var names = await db.SoundLibrarySounds.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
            foreach (var r in reports)
            {
                if (ct.IsCancellationRequested) return;
                var removed = r.Status is SoundTakedownReview.Accepted or SoundTakedownReview.AppealRejected;
                var (subject, html) = DecisionEmail(r.Locale == "en" ? "en" : "es", names.GetValueOrDefault(r.SoundId, ""), removed);
                var (sent, _, error) = await email.SendEmailAsync(r.ClaimantEmail!, subject, html, "Decatron <support@decatron.net>");
                // Se marca aunque falle: un correo que no llega no se reintenta cada minuto durante 30 días
                r.DecisionEmailAt = now;
                await db.SaveChangesAsync(ct);
                if (sent) _logger.LogInformation("[SoundNotices] Correo de decisión del pedido {Id} enviado ({Result})", r.Id, removed ? "retirado" : "se mantiene");
                else _logger.LogWarning("[SoundNotices] No se pudo enviar el correo de decisión del pedido {Id} ({Error})", r.Id, error);
            }
        }

        public static (string Subject, string Html) DecisionEmail(string locale, string soundName, bool removed)
        {
            var sound = WebUtility.HtmlEncode(soundName);
            string Wrap(string title, string body, string foot)
                => $"<div style=\"font-family:Arial,sans-serif;max-width:480px;color:#12151c\"><h2 style=\"margin:0 0 12px\">{title}</h2><p>{body}</p><p style=\"color:#5b6475;font-size:13px\">{foot}</p></div>";
            if (locale == "en")
                return removed
                    ? ($"Your takedown request was resolved: {soundName}", Wrap("The sound was removed",
                        $"Your copyright takedown request for the sound <strong>«{sound}»</strong> was resolved: it was removed from the Decatron sound library and no longer plays on any board.",
                        "Thank you for letting us know."))
                    : ($"Your takedown request was resolved: {soundName}", Wrap("The sound stays",
                        $"We reviewed your copyright takedown request for the sound <strong>«{sound}»</strong> and it stays in the Decatron sound library.",
                        "If you have more information about the rights, you can send a new request with it."));
            return removed
                ? ($"Tu pedido de retiro se resolvió: {soundName}", Wrap("El sonido se retiró",
                    $"Tu pedido de retiro por derechos de autor del sonido <strong>«{sound}»</strong> se resolvió: se retiró de la biblioteca de sonidos de Decatron y ya no suena en ningún tablero.",
                    "Gracias por avisarnos."))
                : ($"Tu pedido de retiro se resolvió: {soundName}", Wrap("El sonido se mantiene",
                    $"Revisamos tu pedido de retiro por derechos de autor del sonido <strong>«{sound}»</strong> y se mantiene en la biblioteca de sonidos de Decatron.",
                    "Si tienes más información sobre los derechos, puedes enviar un pedido nuevo con ella."));
        }
    }
}
