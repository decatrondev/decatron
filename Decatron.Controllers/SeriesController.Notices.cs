using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Services;
using Decatron.Services.Accounts;
using Decatron.Services.DiscordServer;
using Decatron.Services.Series;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Controllers
{
    /// <summary>
    /// Avisos de la serie (pestaña «Avisos»). Los del chat y del launcher, quien maneja la serie. Los de Discord, solo quien tiene control total en el canal, como las
    /// alertas de directo: eligen dónde escribe el bot y a quién menciona. A los demás se les conserva lo que hay.
    /// </summary>
    public partial class SeriesController
    {
        private async Task<bool> CanDiscordAsync(IPermissionService permissions, AccountChannels a) =>
            IsOwner(a) || await permissions.HasPermissionLevelAsync(UserId, SessionChannelId(), "control_total");

        private static List<string> Logins(AccountChannels a) => a.Members.Select(m => m.Login.ToLowerInvariant()).ToList();

        /// <summary>Lo que hace falta para elegir: servidores vinculados, chats, textos de fábrica en el idioma del canal y el último aviso de cada sitio.</summary>
        [HttpGet("{id:long}/notices")]
        public async Task<IActionResult> Notices(long id, [FromServices] IPermissionService permissions, [FromServices] ISeriesNoticeChannels channels)
        {
            if (await OwnerAsync() is not { } a) return Fail("not_found");
            var can = await CanDiscordAsync(permissions, a);
            var logins = Logins(a);
            var chats = await channels.ChatsAsync(a.Principal.UserId); // pregunta a Kick: sin tomar el turno del canal
            return await WithSeries(id, async (_, c, s) =>
            {
                var guilds = !can ? new() : (await c.Db.DiscordGuildConfigs.AsNoTracking().Where(g => g.IsActive && logins.Contains(g.ChannelName)).OrderBy(g => g.CreatedAt).ToListAsync())
                    .GroupBy(g => g.GuildId).Select(g => new { id = g.Key, name = g.First().GuildName }).ToList();
                var lang = (await channels.OwnerAsync(c.Db, c.OwnerId))?.Language;
                var last = await c.Db.GameSeriesNotices.AsNoTracking().Where(n => n.SeriesId == s.Id && (n.State != "pending" || n.Error != null)).OrderByDescending(n => n.DoneAt ?? n.DueAt).ThenByDescending(n => n.Id).Take(50).ToListAsync();
                return Ok(new
                {
                    success = true, canDiscord = can, guilds,
                    chats = chats.Select(x => new { x.Platform, x.BotEnabled }),
                    defaults = new[] { NoticeKinds.Before, NoticeKinds.Moved, NoticeKinds.Canceled, NoticeKinds.News, NoticeKinds.Chat }.ToDictionary(k => k, k => SeriesNotices.Default(k, lang)),
                    launcher = new { es = SeriesNotices.Default(NoticeKinds.Launcher, "es"), en = SeriesNotices.Default(NoticeKinds.Launcher, "en") },
                    last = last.GroupBy(n => n.Target).Select(g => g.First()).Select(n => new { n.Target, n.Title, n.State, n.Error, at = Utc(n.DoneAt ?? n.DueAt) }),
                });
            });
        }

        /// <summary>Canales y roles de un servidor vinculado. canPost y canMention: si el bot puede, hoy.</summary>
        [HttpGet("{id:long}/notices/guilds/{guildId}")]
        public async Task<IActionResult> NoticeGuild(long id, string guildId, [FromServices] IPermissionService permissions, [FromServices] IDiscordGuildReader discord)
        {
            // Se pregunta a Discord sin tomar el turno del canal
            if (await OwnerAsync() is not { } account || !await CanDiscordAsync(permissions, account)) return Fail("owner_only");
            if (!await _series.RunAsync(account.Principal.UserId, c => SeriesNoticeService.LinkedAsync(c.Db, Logins(account), guildId))) return Fail("notice_not_linked");
            try
            {
                var (channels, roles, bot) = (await discord.GetChannelsAsync(guildId), await discord.GetRolesAsync(guildId), await discord.GetBotAsync(guildId));
                var groups = GuildChannelTree.Build(channels);
                var everywhere = roles.Where(r => r.Id == guildId || bot.RoleIds.Contains(r.Id)).Aggregate(0UL, (v, r) => v | r.Permissions);
                if ((everywhere & DiscordPermissionBits.Administrator) != 0) everywhere = ulong.MaxValue;
                return Ok(new
                {
                    success = true,
                    channels = groups.SelectMany(g => g.Channels.Where(SeriesNotices.IsTextChannel).Select(x => new { x.Id, x.Name, group = g.Name, x.Private, canPost = SeriesNotices.CanPost(SeriesNotices.PermissionsIn(x, guildId, bot, roles)) })),
                    roles = roles.Where(r => SeriesNotices.IsRole(r, guildId)).OrderByDescending(r => r.Position).Select(r => new { r.Id, r.Name, canMention = SeriesNotices.CanMention(r, everywhere) }),
                });
            }
            catch (Exception ex) when (ex is DiscordApiException or HttpRequestException or TaskCanceledException) { return Fail(ex is DiscordApiException { Status: 403 or 404 } ? "notice_bot_missing" : "discord_down"); }
        }

        /// <summary>Comprueba en Discord el canal y el rol elegidos y toma sus nombres de ahí. Code: ok | el motivo.</summary>
        private async Task<string> CheckDiscordAsync(IDiscordGuildReader discord, AccountChannels a, SeriesDiscordNotices d)
        {
            if (d.GuildId == null) return "ok";
            if (!await _series.RunAsync(a.Principal.UserId, c => SeriesNoticeService.LinkedAsync(c.Db, Logins(a), d.GuildId))) return "notice_not_linked";
            try
            {
                d.GuildName = (await discord.GetGuildAsync(d.GuildId)).Name;
                if (d.ChannelId != null)
                {
                    if ((await discord.GetChannelsAsync(d.GuildId)).FirstOrDefault(x => x.Id == d.ChannelId && SeriesNotices.IsTextChannel(x)) is not { } channel) return "notice_channel_gone";
                    d.ChannelName = channel.Name;
                }
                if (d.RoleId != null)
                {
                    if ((await discord.GetRolesAsync(d.GuildId)).FirstOrDefault(x => x.Id == d.RoleId && SeriesNotices.IsRole(x, d.GuildId)) is not { } role) return "notice_role_gone";
                    d.RoleName = role.Name;
                }
                return "ok";
            }
            catch (Exception ex) when (ex is DiscordApiException or HttpRequestException or TaskCanceledException) { return ex is DiscordApiException { Status: 403 or 404 } ? "notice_bot_missing" : "discord_down"; }
        }

        /// <summary>Limpia lo que llega del panel y, si cambió el sitio de Discord, lo comprueba. Quien no puede tocar Discord conserva lo guardado.</summary>
        private async Task<(string Code, SeriesNoticeSettings Set)> ReadNoticesAsync(long id, AccountChannels a, SeriesNoticeSettings body, IPermissionService permissions, IDiscordGuildReader discord)
        {
            var saved = SeriesNotices.Read(await _series.RunAsync(a.Principal.UserId, async c => (await SeriesStore.FindAsync(c.Db, c.OwnerId, id))?.Notices)).Discord;
            var set = SeriesNotices.Clean(body);
            if (!await CanDiscordAsync(permissions, a)) { set.Discord = saved; return ("ok", set); }
            var d = set.Discord;
            if (d.ChannelId == null && SeriesNotices.AnyDiscord(d)) return ("notice_channel", set);
            if ((d.GuildId, d.ChannelId, d.RoleId) != (saved.GuildId, saved.ChannelId, saved.RoleId)) return (await CheckDiscordAsync(discord, a, d), set);
            (d.GuildName, d.ChannelName, d.RoleName) = (saved.GuildName, saved.ChannelName, saved.RoleName);
            return ("ok", set);
        }

        [HttpPut("{id:long}/notices")]
        public async Task<IActionResult> SaveNotices(long id, [FromBody] SeriesNoticeSettings body, [FromServices] IPermissionService permissions, [FromServices] IDiscordGuildReader discord)
        {
            if (await OwnerAsync() is not { } account) return Fail("not_found");
            var (code, set) = await ReadNoticesAsync(id, account, body, permissions, discord);
            if (code != "ok") return Fail(code);
            return await WithSeries(id, async (_, c, s) =>
            {
                s.Notices = SeriesNotices.Write(set);
                await c.Db.SaveChangesAsync();
                return Ok(new { success = true, notices = SeriesNotices.Read(s.Notices) });
            });
        }

        public sealed class NoticeTestBody
        {
            /// <summary>discord | twitch | kick</summary>
            public string Target { get; set; } = "";
            /// <summary>before | moved | canceled | news | chat</summary>
            public string Kind { get; set; } = "";
            public SeriesNoticeSettings Notices { get; set; } = new();
        }

        [HttpPost("{id:long}/notices/test")]
        public async Task<IActionResult> TestNotice(long id, [FromBody] NoticeTestBody body, [FromServices] IPermissionService permissions, [FromServices] IDiscordGuildReader discord, [FromServices] SeriesNoticeService sender)
        {
            var toDiscord = body.Target == NoticeTargets.Discord;
            if (!(toDiscord ? body.Kind is NoticeKinds.Before or NoticeKinds.Moved or NoticeKinds.Canceled or NoticeKinds.News : body is { Target: NoticeTargets.Twitch or NoticeTargets.Kick, Kind: NoticeKinds.Chat })) return Fail("failed");
            if (await OwnerAsync() is not { } account) return Fail("not_found");
            if (toDiscord && !await CanDiscordAsync(permissions, account)) return Fail("owner_only");
            var (code, set) = ("ok", SeriesNotices.Clean(body.Notices));
            if (toDiscord) (code, set) = await ReadNoticesAsync(id, account, body.Notices, permissions, discord);
            if (code != "ok") return Fail(code);
            var series = await _series.RunAsync(account.Principal.UserId, c => SeriesStore.FindAsync(c.Db, c.OwnerId, id));
            return series == null ? Fail("not_found") : Result(await sender.TestAsync(series, set, body.Target, body.Kind));
        }

        // ── Lo que pone avisos en la cola ──

        /// <summary>Hace un cambio en el calendario y, si sale bien, apunta el aviso.</summary>
        private static async Task<string> ChangingAsync(SeriesContext c, GameSeries s, long eventId, string key, Func<Task<string>> work)
        {
            var was = SeriesNotices.StateOf(key, await SeriesEvents.ListAsync(c.Db, s.Id), c.Now);
            var code = await work();
            if (code != "ok" || was == null) return code;
            var events = await SeriesEvents.ListAsync(c.Db, s.Id);
            // Cambiar solo el título o el detalle no avisa
            if (SeriesNotices.StateOf(key, events, c.Now) == was && !await c.Db.GameSeriesNotices.AnyAsync(n => n.SeriesId == s.Id && n.RefKey == key && n.State == "pending")) return code;
            await SeriesNotices.QueueAsync(c.Db, s, NoticeKinds.Change, key, was, events.First(e => e.Id == eventId).Title, c.Now);
            await c.Db.SaveChangesAsync();
            return code;
        }
    }
}
