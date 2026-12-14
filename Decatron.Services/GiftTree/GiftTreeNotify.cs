using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Core.Models;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.GiftTree
{
    /// <summary>
    /// A5e — aviso por correo a quien regaló cuando se abre su regalo (a mano o solo). Un solo correo por regalo: se toma con
    /// notify_status = 'sending' antes de enviar. Solo si marcó el aviso y el canal lo permite; nunca de un regalo oculto.
    /// </summary>
    public static class GiftTreeNotify
    {
        public const string Sending = "sending", Sent = "sent", Failed = "failed", Skipped = "skipped";
        /// <summary>Pasado este tiempo desde la apertura ya no se avisa (p. ej. si el tope diario lo retuvo varios días).</summary>
        public static readonly TimeSpan MaxDelay = TimeSpan.FromDays(3);
        public const int DefaultMaxPerDay = 150;

        /// <summary>null = se envía; si no, el motivo para darlo por saltado.</summary>
        public static string? SkipReason(GiftTreeGift g, GiftTreeSettings s, DateTime nowUtc)
        {
            if (string.IsNullOrWhiteSpace(g.NotifyEmail)) return "no_email";
            if (!s.AllowEmailNotify) return "disabled";
            if (g.Hidden) return "hidden";
            if (g.OpenedAt == null || nowUtc - g.OpenedAt.Value > MaxDelay) return "too_late";
            return null;
        }

        public static (string subject, string html) Build(string streamer, string channelLogin, GiftTreeGift g, string publicBase)
        {
            var name = WebUtility.HtmlEncode(streamer);
            var url = $"{publicBase.TrimEnd('/')}/tree/{Uri.EscapeDataString(channelLogin.ToLowerInvariant())}?gift={g.Id}";
            var link = WebUtility.HtmlEncode(url);
            var subject = $"{streamer} abrió tu regalo · opened your gift";
            var html = $@"<!DOCTYPE html><html><body style=""margin:0;background:#0f1115;font-family:Arial,Helvetica,sans-serif;color:#e5e7eb"">
<div style=""max-width:520px;margin:0 auto;padding:32px 24px"">
<p style=""font-size:13px;letter-spacing:.08em;text-transform:uppercase;color:#7aa2ff;margin:0 0 8px"">Árbol de regalos · Gift tree</p>
<h1 style=""font-size:22px;margin:0 0 16px;color:#fff"">{name} abrió tu regalo del día {g.Day}</h1>
<p style=""font-size:15px;line-height:1.5;margin:0 0 20px"">Tu regalo ya se abrió. Puedes verlo en el árbol del canal.</p>
<p style=""margin:0 0 28px""><a href=""{link}"" style=""display:inline-block;background:#2f6bff;color:#fff;text-decoration:none;font-weight:bold;padding:12px 20px;border-radius:8px"">Ver mi regalo</a></p>
<hr style=""border:none;border-top:1px solid #2a2f3a;margin:0 0 20px"">
<p style=""font-size:14px;line-height:1.5;margin:0 0 8px;color:#cbd5e1"">{name} opened your gift for day {g.Day}. <a href=""{link}"" style=""color:#7aa2ff"">See my gift</a>.</p>
<p style=""font-size:12px;line-height:1.5;color:#8b93a3;margin:20px 0 0"">Recibes este correo porque pediste el aviso al dejar tu regalo. Es el único. · You get this email because you asked for it when leaving your gift. It's the only one.</p>
</div></body></html>";
            return (subject, html);
        }

        /// <summary>Envía los avisos pendientes. send(to, subject, html) devuelve si salió. Respeta el tope de correos por 24 h.</summary>
        public static async Task<int> SendDueAsync(DecatronDbContext db, Func<string, string, string, Task<bool>> send, string publicBase,
            int maxPerDay, DateTime nowUtc, ILogger? log = null, CancellationToken ct = default)
        {
            var due = await db.GiftTreeGifts.AsNoTracking()
                .Where(g => g.Status == GiftStatus.Opened && g.NotifyEmail != null && g.NotifyStatus == null && g.OpenedAt != null)
                .OrderBy(g => g.OpenedAt).ThenBy(g => g.Id).Take(50).ToListAsync(ct);
            if (due.Count == 0) return 0;

            var since = nowUtc.AddHours(-24);
            var sentToday = await db.GiftTreeGifts.CountAsync(g => g.NotifyStatus == Sent && g.NotifiedAt > since, ct);
            var eventIds = due.Select(g => g.EventId).Distinct().ToList();
            var events = await db.GiftTreeEvents.AsNoTracking().Where(e => eventIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);
            var ownerIds = events.Values.Select(e => e.ChannelOwnerId).Distinct().ToList();
            var names = await db.Users.AsNoTracking().Where(u => ownerIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);

            var sent = 0;
            var capped = false;
            foreach (var g in due)
            {
                if (!events.TryGetValue(g.EventId, out var ev)) continue;
                var skip = SkipReason(g, GiftTreeSettingsRules.Parse(ev.Settings), nowUtc);
                if (skip != null) { await FinishAsync(db, g.Id, Skipped, nowUtc, ct); continue; }
                // Con el tope alcanzado se sigue recorriendo: los que no se van a mandar (ocultos, tarde, apagado) quedan saltados igual
                if (sentToday >= maxPerDay)
                {
                    if (!capped) log?.LogWarning("[GiftTree] Tope diario de avisos por correo alcanzado ({Max}); quedan pendientes", maxPerDay);
                    capped = true;
                    continue;
                }
                // Se toma el regalo antes de enviar: si otra instancia ya lo tomó, no se envía dos veces.
                var claimed = await db.GiftTreeGifts.Where(x => x.Id == g.Id && x.NotifyStatus == null)
                    .ExecuteUpdateAsync(u => u.SetProperty(x => x.NotifyStatus, Sending), ct) == 1;
                if (!claimed) continue;
                var streamer = names.TryGetValue(ev.ChannelOwnerId, out var n) && !string.IsNullOrWhiteSpace(n) ? n : ev.ChannelName;
                var (subject, html) = Build(streamer, ev.ChannelName, g, publicBase);
                bool ok;
                try { ok = await send(g.NotifyEmail!.Trim(), subject, html); }
                catch (Exception ex) { log?.LogError(ex, "[GiftTree] Fallo el aviso por correo del regalo {Id}", g.Id); ok = false; }
                await FinishAsync(db, g.Id, ok ? Sent : Failed, nowUtc, ct);
                if (ok) { sent++; sentToday++; }
            }
            return sent;
        }

        private static Task<int> FinishAsync(DecatronDbContext db, long id, string status, DateTime nowUtc, CancellationToken ct)
            => db.GiftTreeGifts.Where(x => x.Id == id)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.NotifyStatus, status).SetProperty(x => x.NotifiedAt, nowUtc), ct);
    }
}
