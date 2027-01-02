using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.Accounts;
using Decatron.Services.DiscordServer;
using Decatron.Services.Platforms.Kick;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.Series
{
    /// <summary>Un chat del canal. Name: lo que pide el envío (login de Twitch o id de Kick). Live null = no se sabe.</summary>
    public sealed record NoticeChat(string Platform, string Name, bool BotEnabled, bool? Live);

    /// <summary>El dueño de la serie para los avisos. Logins: sus nombres en todas las plataformas, en minúsculas.</summary>
    public sealed record NoticeOwner(string Channel, IReadOnlyList<string> Logins, string Language);

    /// <summary>Lo que los avisos preguntan al resto del bot.</summary>
    public interface ISeriesNoticeChannels
    {
        /// <summary>null si ese canal no puede usar las series.</summary>
        Task<NoticeOwner?> OwnerAsync(DecatronDbContext db, long ownerId);
        Task<List<NoticeChat>> ChatsAsync(long ownerId);
    }

    public sealed class SeriesNoticeChannels : ISeriesNoticeChannels
    {
        private readonly AccountChannelResolver _accounts;
        private readonly SeriesService _series;
        private readonly IStreamStatusService _status;
        private readonly KickLiveStatus _kick;
        private readonly IServiceScopeFactory _scopes;

        public SeriesNoticeChannels(AccountChannelResolver accounts, SeriesService series, IStreamStatusService status, KickLiveStatus kick, IServiceScopeFactory scopes)
        {
            _accounts = accounts; _series = series; _status = status; _kick = kick; _scopes = scopes;
        }

        public async Task<NoticeOwner?> OwnerAsync(DecatronDbContext db, long ownerId)
        {
            var account = await _accounts.ResolveByUserIdAsync(ownerId);
            if (account == null || !_series.IsAvailable(account.Principal.Login)) return null;
            var lang = await db.Users.AsNoTracking().Where(u => u.Id == ownerId).Select(u => u.PreferredLanguage).FirstOrDefaultAsync() ?? "es";
            return new(account.Principal.Login, account.Members.Select(m => m.Login.ToLowerInvariant()).ToList(), lang);
        }

        public async Task<List<NoticeChat>> ChatsAsync(long ownerId)
        {
            var list = new List<NoticeChat>();
            if (await _accounts.ResolveByUserIdAsync(ownerId) is not { } account) return list;
            using var scope = _scopes.CreateScope();
            var settings = scope.ServiceProvider.GetRequiredService<ISettingsService>();
            if (account.ForPlatform("twitch") is { } tw)
                list.Add(new(NoticeTargets.Twitch, tw.Login.ToLowerInvariant(), await settings.IsBotEnabledForChannelAsync(tw.Login), _status.IsLive(tw.TwitchId!)));
            if (account.ForPlatform("kick") is { } kk)
                list.Add(new(NoticeTargets.Kick, kk.KickId!, await settings.IsBotEnabledForUserAsync(kk.UserId), (await _kick.GetAsync(kk.KickId!))?.Live));
            return list;
        }
    }

    /// <summary>
    /// Manda los avisos de las series cada minuto: los previos a un evento y lo que espera en la cola. Las series y el bot de Discord son del tenant 1
    /// (decatron.net), que es el ambiente de las tareas de fondo. Un fallo de Discord o del chat no toca la serie: queda apuntado y se ve en el panel.
    /// </summary>
    public sealed class SeriesNoticeService : BackgroundService
    {
        private const string PublicBase = "https://decatron.net";
        private static readonly TimeSpan KeepDone = TimeSpan.FromDays(30);

        private readonly IServiceScopeFactory _scopes;
        private readonly IDiscordRest _discord;
        private readonly IMessageSender _chat;
        private readonly ISeriesNoticeChannels _channels;
        private readonly ILogger<SeriesNoticeService> _logger;

        public SeriesNoticeService(IServiceScopeFactory scopes, IDiscordRest discord, IMessageSender chat, ISeriesNoticeChannels channels, ILogger<SeriesNoticeService> logger)
        {
            _scopes = scopes; _discord = discord; _chat = chat; _channels = channels; _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(90), stoppingToken); } catch (OperationCanceledException) { return; }
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = _scopes.CreateScope();
                    await TickAsync(scope.ServiceProvider.GetRequiredService<DecatronDbContext>(), DateTime.UtcNow, stoppingToken);
                }
                // Un tiempo agotado de HttpClient también es OperationCanceledException: solo se deja pasar el apagado real.
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested) { _logger.LogError(ex, "[Series] Error al mandar los avisos"); }
                try { await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken); } catch (OperationCanceledException) { return; }
            }
        }

        public async Task TickAsync(DecatronDbContext db, DateTime now, CancellationToken ct = default)
        {
            var old = now - KeepDone;
            await db.GameSeriesNotices.Where(n => n.DoneAt < old).ExecuteDeleteAsync(ct);
            var list = await db.GameSeries.AsNoTracking().Where(s => s.Notices != null && (s.Status == "open" || s.Status == "closed")).ToListAsync(ct);
            // Lo que esperaba una serie que ya no está activa no sale
            var ids = list.Select(s => s.Id).ToList();
            await db.GameSeriesNotices.Where(n => n.State == "pending" && !ids.Contains(n.SeriesId)).ExecuteDeleteAsync(ct);
            foreach (var s in list)
            {
                try { await SeriesAsync(db, s, now, ct); }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    db.ChangeTracker.Clear();
                    _logger.LogError(ex, "[Series] Error en los avisos de la serie {Id}", s.Id);
                }
            }
        }

        private async Task SeriesAsync(DecatronDbContext db, GameSeries s, DateTime now, CancellationToken ct)
        {
            var set = SeriesNotices.Read(s.Notices);
            var d = set.Discord;
            var events = await SeriesEvents.ListAsync(db, s.Id);
            var soon = d is { Before: true, ChannelId: not null } ? SeriesNotices.Due(events, d.Minutes, now) : new();
            var soonChat = set.Chat.Twitch || set.Chat.Kick ? SeriesNotices.Due(events, set.Chat.Minutes, now) : new();
            var rows = await db.GameSeriesNotices.Where(n => n.SeriesId == s.Id).ToListAsync(ct);
            if (soon.Count == 0 && soonChat.Count == 0 && !rows.Any(n => n.State == "pending" && n.DueAt <= now)) return;
            if (await _channels.OwnerAsync(db, s.ChannelOwnerId) is not { } owner) return;

            bool Known(string target, string key) => rows.Any(n => n.Target == target && n.Kind == NoticeKinds.Before && n.RefKey == key);
            GameSeriesNotice Add(string target, EventDate e)
            {
                var n = new GameSeriesNotice { SeriesId = s.Id, Target = target, Kind = NoticeKinds.Before, RefKey = SeriesNotices.BeforeKey(e), Title = e.Title, DueAt = now, CreatedAt = now };
                db.GameSeriesNotices.Add(n); rows.Add(n);
                return n;
            }
            string Zone(EventDate e) => events.First(x => x.Id == e.EventId).TimeZone;
            NoticeData Data(EventDate e, DateTime at) => new(s.Name, owner.Channel, e.Title, at, Zone(e), SeriesNotices.MinutesLeft(at, now));

            foreach (var e in soon.Where(e => !Known(NoticeTargets.Discord, SeriesNotices.BeforeKey(e)))) Add(NoticeTargets.Discord, e);
            await db.SaveChangesAsync(ct);

            foreach (var n in rows.Where(n => n.Target == NoticeTargets.Discord && n.State == "pending" && n.DueAt <= now).OrderBy(n => n.DueAt).ThenBy(n => n.Id).ToList())
            {
                object? body = null;
                string Text(string kind, NoticeData data) => SeriesNotices.Render(SeriesNotices.Template(set, kind, owner.Language), data, true);
                object Body(string kind, NoticeData data, string? detail, string? image = null) =>
                    SeriesNotices.DiscordBody(Text(kind, data), d.RoleId, data.Title, detail, data.At, kind == NoticeKinds.Canceled, s.Accent, s.Name, Absolute(s.LogoUrl), Absolute(image));

                if (n.Kind == NoticeKinds.Before && soon.FirstOrDefault(e => SeriesNotices.BeforeKey(e) == n.RefKey) is { } e)
                    body = Body(NoticeKinds.Before, Data(e, e.StartsAt), e.Note);
                else if (n.Kind == NoticeKinds.Change && d is { Changes: true, ChannelId: not null } && SeriesNotices.Change(n, events, now) is { } c)
                    body = Body(c.Kind, Data(c.Date, c.At), c.Date.Note);
                else if (n.Kind == NoticeKinds.News && d is { News: true, ChannelId: not null } && long.TryParse(n.RefKey.Split(':')[^1], out var id)
                    && await db.GameSeriesNews.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.SeriesId == s.Id, ct) is { } news)
                    body = Body(NoticeKinds.News, new(s.Name, owner.Channel, news.Title, null, "UTC", 0), news.Body, news.ImageUrl);

                // Se deshizo, se borró, ya empezó o se apagó: no hay nada que decir
                if (body == null) { db.GameSeriesNotices.Remove(n); await db.SaveChangesAsync(ct); continue; }

                // Se apunta antes de mandarlo: un corte a mitad no lo repite
                (n.State, n.Error, n.DoneAt) = ("sent", null, now);
                await db.SaveChangesAsync(ct);
                var (error, fatal) = await PostAsync(db, d, owner, body, s.Id);
                if (error == null) continue;
                var give = fatal || (n.Kind != NoticeKinds.Before && now - n.CreatedAt >= SeriesNotices.RetryFor);
                (n.State, n.Error, n.DoneAt, n.DueAt) = (give ? "failed" : "pending", error, give ? now : null, now.AddMinutes(1));
                await db.SaveChangesAsync(CancellationToken.None);
            }

            if (soonChat.Count == 0) return;
            var wanted = new[] { (NoticeTargets.Twitch, set.Chat.Twitch), (NoticeTargets.Kick, set.Chat.Kick) }.Where(x => x.Item2).Select(x => x.Item1).ToList();
            if (wanted.All(t => soonChat.All(e => Known(t, SeriesNotices.BeforeKey(e))))) return;
            foreach (var chat in (await _channels.ChatsAsync(s.ChannelOwnerId)).Where(x => wanted.Contains(x.Platform) && x.BotEnabled && x.Live == true))
                foreach (var e in soonChat.Where(e => !Known(chat.Platform, SeriesNotices.BeforeKey(e))))
                {
                    var n = Add(chat.Platform, e);
                    (n.State, n.DoneAt) = ("sent", now);
                    await db.SaveChangesAsync(ct);
                    await _chat.SendMessageAsync(chat.Name, SeriesNotices.Render(SeriesNotices.Template(set, NoticeKinds.Chat, owner.Language), Data(e, e.StartsAt), false));
                }
        }

        private static string? Absolute(string? url) => string.IsNullOrEmpty(url) ? null : PublicBase + url;

        /// <summary>El servidor tiene que seguir vinculado al canal: si el streamer lo desvincula, los avisos dejan de salir. Error null = salió.</summary>
        private async Task<(string? Error, bool Fatal)> PostAsync(DecatronDbContext db, SeriesDiscordNotices d, NoticeOwner owner, object body, long seriesId)
        {
            if (!await LinkedAsync(db, owner.Logins, d.GuildId)) return ("notice_not_linked", true);
            try { await _discord.PostMessageAsync(d.ChannelId!, body); return (null, false); }
            catch (Exception ex)
            {
                _logger.LogWarning("[Series] No salió un aviso de la serie {Id} en Discord: {Error}", seriesId, ex.Message);
                return SeriesNotices.Failure(ex);
            }
        }

        public static Task<bool> LinkedAsync(DecatronDbContext db, IReadOnlyList<string> logins, string? guildId) =>
            db.DiscordGuildConfigs.AsNoTracking().AnyAsync(g => g.GuildId == guildId && g.IsActive && logins.Contains(g.ChannelName));

        // ── Prueba desde el panel ──

        /// <summary>
        /// Manda un ejemplo con los ajustes del panel, aunque no estén guardados. No menciona a nadie y en el chat sale aunque el canal no esté en directo.
        /// Code: ok | not_found | notice_channel | notice_bot_off | el motivo de Discord.
        /// </summary>
        public async Task<string> TestAsync(GameSeries s, SeriesNoticeSettings set, string target, string kind)
        {
            using var scope = _scopes.CreateScope();
            return await TestAsync(scope.ServiceProvider.GetRequiredService<DecatronDbContext>(), s, set, target, kind, DateTime.UtcNow);
        }

        public async Task<string> TestAsync(DecatronDbContext db, GameSeries s, SeriesNoticeSettings set, string target, string kind, DateTime now)
        {
            if (await _channels.OwnerAsync(db, s.ChannelOwnerId) is not { } owner) return "not_found";
            var english = SeriesNotices.IsEnglish(owner.Language);
            var mark = english ? "[Test] " : "[Prueba] ";
            var events = await SeriesEvents.ListAsync(db, s.Id);
            // Con el próximo evento de verdad, si hay
            var next = SeriesEvents.Next(events, now, 20).FirstOrDefault(x => !x.Canceled && x.StartsAt > now);
            var at = next?.StartsAt ?? now.AddDays(1);
            var title = kind == NoticeKinds.News ? (english ? "Example news" : "Noticia de ejemplo") : next?.Title ?? (english ? "Example event" : "Evento de ejemplo");
            var minutes = target == NoticeTargets.Discord ? set.Discord.Minutes : set.Chat.Minutes;
            var data = new NoticeData(s.Name, owner.Channel, title, kind == NoticeKinds.News ? null : at, events.FirstOrDefault(e => e.Id == next?.EventId)?.TimeZone ?? "UTC", minutes);
            if (target == NoticeTargets.Discord)
            {
                if (set.Discord.ChannelId == null) return "notice_channel";
                var text = mark + SeriesNotices.Render(SeriesNotices.Template(set, kind, owner.Language), data, true);
                var body = SeriesNotices.DiscordBody(text, null, title, kind == NoticeKinds.News ? null : next?.Note, data.At, kind == NoticeKinds.Canceled, s.Accent, s.Name, Absolute(s.LogoUrl), null);
                return (await PostAsync(db, set.Discord, owner, body, s.Id)).Error ?? "ok";
            }
            var chat = (await _channels.ChatsAsync(s.ChannelOwnerId)).FirstOrDefault(c => c.Platform == target);
            if (chat == null) return "not_found";
            if (!chat.BotEnabled) return "notice_bot_off";
            await _chat.SendMessageAsync(chat.Name, mark + SeriesNotices.Render(SeriesNotices.Template(set, NoticeKinds.Chat, owner.Language), data, false));
            return "ok";
        }
    }
}
