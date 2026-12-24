using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Hubs;
using Decatron.Services.Accounts;
using Decatron.Services.Platforms.Kick;
using Decatron.Services.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.SoundLibrary
{
    /// <summary>
    /// Qué pasa con los puntos de un canje. manual = no se tocan, el streamer los resuelve en Twitch o Kick (base, como siempre);
    /// charge = se cobran siempre; played = se cobran si sonó y se devuelven si no.
    /// </summary>
    public static class SoundPointsRules
    {
        public const string Manual = "manual", Charge = "charge", Played = "played";
        public static readonly string[] All = { Manual, Charge, Played };

        public const string None = "none", Fulfill = "fulfill", Refund = "refund", Fulfilled = "fulfilled", Refunded = "refunded", Failed = "failed";
        public const int MaxTries = 5;

        /// <summary>Lo que hay que hacer con los puntos cuando ya se sabe si sonó.</summary>
        public static string After(string rule, bool played) => rule switch
        {
            Charge => Fulfill,
            Played => played ? Fulfill : Refund,
            _ => None,
        };

        /// <summary>Hecho, falla definitiva o demasiados intentos → se cierra. Si no, se reintenta cada vez más tarde.</summary>
        public static void Settle(SoundBoardRedemption r, bool ok, string? finalError, DateTime nowUtc)
        {
            r.UpdatedAt = nowUtc;
            if (ok) { r.Points = r.Points == Refund ? Refunded : Fulfilled; r.PointsError = null; return; }
            r.Tries++;
            r.DueAt = nowUtc.AddSeconds(30 * r.Tries);
            if (finalError == null && r.Tries < MaxTries) return;
            r.Points = Failed;
            r.PointsError = finalError ?? "error";
        }
    }

    /// <summary>Una vuelta sobre los canjes abiertos del tenant actual: hace sonar los que esperaban, confirma los mandados y resuelve los puntos.</summary>
    public sealed class SoundRedemptionProcessor
    {
        /// <summary>Sin noticias del overlay pasado este tiempo, se decide con lo que se sabe.</summary>
        public static readonly TimeSpan ConfirmTimeout = TimeSpan.FromMinutes(10);
        private static readonly TimeSpan LostGrace = TimeSpan.FromSeconds(5);

        private readonly DecatronDbContext _db;
        private readonly SoundAlertTriggerService _trigger;
        private readonly AccountChannelResolver _accounts;
        private readonly Func<SoundBoardRedemption, AccountChannels?, Task<(bool Ok, string? FinalError)>> _points;
        private readonly ILogger _logger;

        public SoundRedemptionProcessor(DecatronDbContext db, SoundAlertTriggerService trigger, AccountChannelResolver accounts,
            Func<SoundBoardRedemption, AccountChannels?, Task<(bool, string?)>> points, ILogger logger)
        {
            _db = db; _trigger = trigger; _accounts = accounts; _points = points; _logger = logger;
        }

        /// <summary>true = queda algo abierto: conviene volver pronto.</summary>
        public async Task<bool> RunAsync(DateTime nowUtc, CancellationToken ct = default)
        {
            var due = await _db.SoundBoardRedemptions.Where(r => r.DueAt <= nowUtc
                    && (r.State == "waiting" || r.State == "sent" || r.Points == SoundPointsRules.Fulfill || r.Points == SoundPointsRules.Refund))
                .OrderBy(r => r.Id).Take(200).ToListAsync(ct);
            foreach (var r in due)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var account = await _accounts.ResolveByUserIdAsync(r.ChannelUserId);
                    if (r.State == "waiting") await _trigger.PlayWaitingAsync(r, nowUtc);
                    if (r.State == "sent") await ConfirmAsync(r, account, nowUtc);
                    if (r.Points is SoundPointsRules.Fulfill or SoundPointsRules.Refund)
                    {
                        var (ok, final) = await _points(r, account);
                        SoundPointsRules.Settle(r, ok, final, nowUtc);
                    }
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    _logger.LogError(ex, "[SoundBoard] Error con el canje {Id}", r.Id);
                    r.DueAt = nowUtc.AddSeconds(30);
                }
                await _db.SaveChangesAsync(ct);
            }
            return await _db.SoundBoardRedemptions.AnyAsync(r => r.State == "waiting" || r.State == "sent", ct);
        }

        private async Task ConfirmAsync(SoundBoardRedemption r, AccountChannels? account, DateTime nowUtc)
        {
            var sent = DateTime.SpecifyKind(r.SentAt ?? r.CreatedAt, DateTimeKind.Utc);
            if (r.AlertId == null || SoundStarts.WasStarted(r.AlertId)) { Finish(r, true, null, nowUtc); return; }
            var last = account == null ? null : SoundStarts.Last(account.OverlayKey, r.Platform);
            // El overlay va en orden: si ya empezó uno mandado después, este se perdió (archivo que no carga, OBS recargado…).
            var lost = last is { } l && l.Sound.SentAtUtc > sent.AddMilliseconds(1) && nowUtc - l.At > LostGrace;
            if (!lost)
            {
                if (nowUtc - sent < ConfirmTimeout) { r.DueAt = nowUtc; return; }
                if (await _db.SoundBoardChannels.AsNoTracking().AnyAsync(c => c.ChannelOwnerId == r.ChannelOwnerId && c.QueuePaused, default)) { r.DueAt = nowUtc.AddSeconds(30); return; }
                // Con un overlay abierto (o tras un reinicio, que borra lo avisado) se da por sonado.
                if (_trigger.OverlayOpen(account, r.Platform)) { Finish(r, true, null, nowUtc); return; }
            }
            await MarkNotHeardAsync(_db, r, "not_heard", nowUtc);
        }

        public static void Finish(SoundBoardRedemption r, bool played, string? reason, DateTime nowUtc)
        {
            r.State = played ? "played" : "not_played";
            r.Reason = reason;
            r.UpdatedAt = nowUtc;
            r.DueAt = nowUtc;
            if (r.Points == SoundPointsRules.None) r.Points = SoundPointsRules.After(r.PointsRule, played);
        }

        /// <summary>Se mandó pero no llegó a sonar: el uso deja de contar como sonado (ranking, esperas y Actividad).</summary>
        public static async Task MarkNotHeardAsync(DecatronDbContext db, SoundBoardRedemption r, string reason, DateTime nowUtc)
        {
            if (r.PlayId is long id && await db.SoundBoardPlays.FirstOrDefaultAsync(p => p.Id == id) is { } play) { play.Status = "skipped"; play.Reason = reason; }
            Finish(r, false, reason, nowUtc);
        }

        /// <summary>«Vaciar la cola»: también lo que espera turno y lo mandado que no empezó a sonar. Devuelve cuántos esperaban turno.</summary>
        public static async Task<int> ClearAsync(DecatronDbContext db, long ownerId, DateTime nowUtc)
        {
            var open = await db.SoundBoardRedemptions.Where(r => r.ChannelOwnerId == ownerId && (r.State == "waiting" || r.State == "sent")).ToListAsync();
            var waiting = 0;
            foreach (var r in open)
            {
                if (r.State == "sent" && (r.AlertId == null || SoundStarts.WasStarted(r.AlertId))) { Finish(r, true, null, nowUtc); continue; }
                if (r.State == "waiting")
                {
                    waiting++;
                    db.SoundBoardPlays.Add(new SoundBoardPlay
                    {
                        ChannelOwnerId = ownerId, ButtonId = r.ButtonId, ButtonName = r.ButtonName, Platform = r.Platform, Via = "reward",
                        ViewerId = r.ViewerId, ViewerLogin = r.ViewerLogin, Status = "skipped", Reason = "cleared", CreatedAt = nowUtc,
                    });
                }
                await MarkNotHeardAsync(db, r, "cleared", nowUtc);
            }
            await db.SaveChangesAsync();
            return waiting;
        }
    }

    /// <summary>
    /// Proceso de los canjes de la biblioteca: cada segundo mientras haya alguno abierto; si no, cada 15 s o cuando llega uno.
    /// </summary>
    public sealed class SoundRedemptionWorker : BackgroundService
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly TenantTaskRunner _tenants;
        private readonly TwitchApiService _twitch;
        private readonly ILogger<SoundRedemptionWorker> _logger;
        private static readonly SemaphoreSlim _wake = new(0, 1);

        public SoundRedemptionWorker(IServiceScopeFactory scopes, TenantTaskRunner tenants, TwitchApiService twitch, ILogger<SoundRedemptionWorker> logger)
        {
            _scopes = scopes; _tenants = tenants; _twitch = twitch; _logger = logger;
        }

        public static void Wake() { try { _wake.Release(); } catch (SemaphoreFullException) { } }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken); } catch (OperationCanceledException) { return; }
            while (!stoppingToken.IsCancellationRequested)
            {
                var open = false;
                try
                {
                    await _tenants.ForEachTenantAsync("sound-redemptions", async _ =>
                    {
                        using var scope = _scopes.CreateScope();
                        var sp = scope.ServiceProvider;
                        var db = sp.GetRequiredService<DecatronDbContext>();
                        var processor = new SoundRedemptionProcessor(db, (SoundAlertTriggerService)sp.GetRequiredService<ISoundAlertTriggerService>(),
                            sp.GetRequiredService<AccountChannelResolver>(), (r, a) => PointsAsync(sp, db, r, a), _logger);
                        open |= await processor.RunAsync(DateTime.UtcNow, stoppingToken);
                    }, stoppingToken);
                }
                // Un tiempo agotado de HttpClient también es OperationCanceledException: solo se sale con el apagado real.
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    _logger.LogError(ex, "[SoundBoard] Error procesando canjes");
                }
                catch (OperationCanceledException) { return; }
                try { await _wake.WaitAsync(open ? TimeSpan.FromSeconds(1) : TimeSpan.FromSeconds(15), stoppingToken); } catch (OperationCanceledException) { return; }
            }
        }

        /// <summary>Cumple o devuelve el canje en la plataforma. FinalError = no tiene sentido insistir.</summary>
        private async Task<(bool Ok, string? FinalError)> PointsAsync(IServiceProvider sp, DecatronDbContext db, SoundBoardRedemption r, AccountChannels? account)
        {
            var accept = r.Points == SoundPointsRules.Fulfill;
            if (r.Platform == "kick")
            {
                var user = await db.Users.FirstOrDefaultAsync(u => u.Id == r.ChannelUserId);
                var token = user == null ? null : await KickChannelTokens.GetValidAsync(sp, user, _logger);
                if (token == null) return (false, null);
                var (code, failed) = await sp.GetRequiredService<IKickApiService>().ResolveRedemptionsAsync(token, new[] { r.RedemptionId }, accept);
                if (code is < 200 or >= 300) return (false, code == 403 ? "not_ours" : null);
                if (!failed.TryGetValue(r.RedemptionId, out var why)) return (true, null);
                return (false, why switch { "NOT_PENDING" => "already", "NOT_OWNED" => "not_ours", "NOT_FOUND" => "already", _ => null });
            }
            if (account?.TwitchId == null) return (false, "error");
            var status = await _twitch.UpdateRedemptionStatusAsync(account.TwitchId, r.RewardId, r.RedemptionId, accept ? "FULFILLED" : "CANCELED");
            return (status is >= 200 and < 300, status switch { 403 => "not_ours", 400 or 404 => "already", _ => null });
        }
    }
}
