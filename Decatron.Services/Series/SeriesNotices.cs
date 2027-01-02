using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.DiscordServer;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Services.Series
{
    /// <summary>Avisos en Discord. Los nombres se guardan para mostrarlos sin preguntar a Discord. Texto vacío = el de fábrica.</summary>
    public sealed class SeriesDiscordNotices
    {
        public string? GuildId { get; set; }
        public string GuildName { get; set; } = "";
        public string? ChannelId { get; set; }
        public string ChannelName { get; set; } = "";
        /// <summary>Rol que se menciona; null = a nadie.</summary>
        public string? RoleId { get; set; }
        public string RoleName { get; set; } = "";
        public bool Before { get; set; }
        public bool Changes { get; set; }
        public bool News { get; set; }
        public int Minutes { get; set; } = 30;
        public string BeforeText { get; set; } = "";
        public string MovedText { get; set; } = "";
        public string CanceledText { get; set; } = "";
        public string NewsText { get; set; } = "";
    }

    /// <summary>Aviso en el chat antes de un evento, solo con el canal en directo.</summary>
    public sealed class SeriesChatNotices
    {
        public bool Twitch { get; set; }
        public bool Kick { get; set; }
        public int Minutes { get; set; } = 30;
        public string Text { get; set; } = "";
    }

    /// <summary>Aviso en el launcher de los aceptados antes de un evento, mientras lo tienen abierto. Un texto por idioma; vacío = el de fábrica.</summary>
    public sealed class SeriesLauncherNotices
    {
        public bool On { get; set; }
        public int Minutes { get; set; } = 30;
        public string TextEs { get; set; } = "";
        public string TextEn { get; set; } = "";
    }

    /// <summary>Ajustes de los avisos de una serie (game_series.notices). Todo nace apagado.</summary>
    public sealed class SeriesNoticeSettings
    {
        public SeriesDiscordNotices Discord { get; set; } = new();
        public SeriesChatNotices Chat { get; set; } = new();
        public SeriesLauncherNotices Launcher { get; set; } = new();
    }

    public static class NoticeTargets { public const string Discord = "discord", Twitch = "twitch", Kick = "kick"; }

    /// <summary>Qué mensaje es. En la cola, «moved» y «canceled» van juntos como Change: se decide al mandarlo.</summary>
    public static class NoticeKinds { public const string Before = "before", Moved = "moved", Canceled = "canceled", News = "news", Chat = "chat", Launcher = "launcher", Change = "change"; }

    /// <summary>Lo que se pone en los textos. At: la hora del evento, en UTC.</summary>
    public sealed record NoticeData(string Series, string Channel, string Title, DateTime? At, string TimeZone, int Minutes);

    /// <summary>
    /// Avisos de una serie: antes de un evento, al moverlo o cancelarlo y con cada noticia. Los cambios y las noticias esperan un minuto en la cola,
    /// así una corrección rápida no manda dos mensajes y deshacer el cambio no manda ninguno.
    /// </summary>
    public static class SeriesNotices
    {
        public const int MaxText = 300, MaxChat = 480;
        public static readonly int[] MinuteOptions = { 10, 30, 60 };
        public static readonly TimeSpan Grace = TimeSpan.FromMinutes(1);
        /// <summary>Un cambio o una noticia que no se pudo mandar se reintenta hasta aquí; un aviso previo, hasta que empieza el evento.</summary>
        public static readonly TimeSpan RetryFor = TimeSpan.FromHours(1);
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
        private static readonly Regex TokenRx = new(@"\{(\w+)\}", RegexOptions.Compiled);
        private static readonly Regex IdRx = new(@"^\d{15,21}$", RegexOptions.Compiled);

        private static readonly Dictionary<string, (string Es, string En)> Defaults = new()
        {
            [NoticeKinds.Before] = ("⏰ «{evento}» empieza en {minutos} min.", "⏰ “{event}” starts in {minutes} min."),
            [NoticeKinds.Moved] = ("🔄 «{evento}» cambia de hora. Ahora es: {fecha}", "🔄 “{event}” has a new time. It is now: {date}"),
            [NoticeKinds.Canceled] = ("❌ Se cancela «{evento}» ({fecha}).", "❌ “{event}” ({date}) is canceled."),
            [NoticeKinds.News] = ("📢 Hay una noticia de {serie}.", "📢 There is news from {series}."),
            [NoticeKinds.Chat] = ("⏰ «{evento}» empieza en {minutos} min. Es parte de la serie {serie}.", "⏰ “{event}” starts in {minutes} min. It is part of the {series} series."),
            [NoticeKinds.Launcher] = ("Empieza en {minutos} min, a las {hora}.", "Starts in {minutes} min, at {time}."),
        };

        // ── Ajustes ──

        public static SeriesNoticeSettings Read(string? json)
        {
            try { return Clean(string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<SeriesNoticeSettings>(json, Json)); }
            catch (JsonException) { return new(); }
        }

        public static string Write(SeriesNoticeSettings s) => JsonSerializer.Serialize(Clean(s), Json);

        public static SeriesNoticeSettings Clean(SeriesNoticeSettings? s)
        {
            static string Text(string? t) => SeriesRules.CleanText(t, MaxText);
            static string? Id(string? id) => id != null && IdRx.IsMatch(id) ? id : null;
            static int Minutes(int m) => MinuteOptions.Contains(m) ? m : 30;
            var d = s?.Discord ?? new();
            var c = s?.Chat ?? new();
            var l = s?.Launcher ?? new();
            var guild = Id(d.GuildId);
            var channel = guild == null ? null : Id(d.ChannelId);
            var role = channel == null ? null : Id(d.RoleId);
            return new()
            {
                Discord = new()
                {
                    GuildId = guild, GuildName = guild == null ? "" : SeriesRules.CleanLine(d.GuildName, 100),
                    ChannelId = channel, ChannelName = channel == null ? "" : SeriesRules.CleanLine(d.ChannelName, 100),
                    RoleId = role, RoleName = role == null ? "" : SeriesRules.CleanLine(d.RoleName, 100),
                    Before = d.Before, Changes = d.Changes, News = d.News, Minutes = Minutes(d.Minutes),
                    BeforeText = Text(d.BeforeText), MovedText = Text(d.MovedText), CanceledText = Text(d.CanceledText), NewsText = Text(d.NewsText),
                },
                Chat = new() { Twitch = c.Twitch, Kick = c.Kick, Minutes = Minutes(c.Minutes), Text = SeriesRules.CleanLine(c.Text, MaxText) },
                Launcher = new() { On = l.On, Minutes = Minutes(l.Minutes), TextEs = SeriesRules.CleanLine(l.TextEs, MaxText), TextEn = SeriesRules.CleanLine(l.TextEn, MaxText) },
            };
        }

        public static bool AnyDiscord(SeriesDiscordNotices d) => d.Before || d.Changes || d.News;

        // ── Textos ──

        public static bool IsEnglish(string? lang) => (lang ?? "").StartsWith("en", StringComparison.OrdinalIgnoreCase);
        public static string Default(string kind, string? lang) => IsEnglish(lang) ? Defaults[kind].En : Defaults[kind].Es;

        public static string Template(SeriesNoticeSettings s, string kind, string? lang)
        {
            var own = kind switch
            {
                NoticeKinds.Before => s.Discord.BeforeText, NoticeKinds.Moved => s.Discord.MovedText, NoticeKinds.Canceled => s.Discord.CanceledText,
                NoticeKinds.News => s.Discord.NewsText, _ => s.Chat.Text,
            };
            return string.IsNullOrWhiteSpace(own) ? Default(kind, lang) : own;
        }

        /// <summary>
        /// El texto del launcher en cada idioma, con {minutos} y {hora} sin poner: eso lo sabe el equipo de cada persona. El que el streamer no escribió es el de fábrica.
        /// </summary>
        public static (string Es, string En) LauncherTexts(SeriesLauncherNotices l, string series, string channel, string title)
        {
            string Put(string own, string lang) => TokenRx.Replace(own.Length > 0 ? own : Default(NoticeKinds.Launcher, lang), t => t.Groups[1].Value.ToLowerInvariant() switch
            {
                "serie" or "series" => series, "canal" or "channel" => channel, "evento" or "event" => title,
                "minutos" or "minutes" => "{minutes}", "hora" or "time" => "{time}", _ => t.Value,
            });
            return (Put(l.TextEs, "es"), Put(l.TextEn, "en"));
        }

        private static long Unix(DateTime utc) => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds();

        /// <summary>Pone los datos entre llaves. En Discord la hora va en su formato, que cada persona ve en la de su país; en el chat, en la del evento.</summary>
        public static string Render(string template, NoticeData d, bool discord)
        {
            string hour = "", date = "";
            if (d.At is { } at)
            {
                if (discord) (hour, date) = ($"<t:{Unix(at)}:t>", $"<t:{Unix(at)}:F>");
                else
                {
                    var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(at, DateTimeKind.Utc), SeriesEvents.Zone(d.TimeZone) ?? TimeZoneInfo.Utc);
                    var place = d.TimeZone.Split('/')[^1].Replace('_', ' ');
                    hour = $"{local.ToString("HH:mm", CultureInfo.InvariantCulture)} ({place})";
                    date = $"{local.ToString("dd/MM HH:mm", CultureInfo.InvariantCulture)} ({place})";
                }
            }
            var text = TokenRx.Replace(template, t => t.Groups[1].Value.ToLowerInvariant() switch
            {
                "serie" or "series" => d.Series,
                "canal" or "channel" => d.Channel,
                "evento" or "event" or "noticia" or "news" => d.Title,
                "hora" or "time" => hour,
                "fecha" or "date" => date,
                "minutos" or "minutes" => d.Minutes.ToString(CultureInfo.InvariantCulture),
                _ => t.Value,
            });
            if (discord) return text.Trim();
            text = SeriesRules.CleanLine(text, MaxChat);
            // Con «/» o «.» delante, el chat lo tomaría por una orden
            return text.TrimStart('/', '.').TrimStart();
        }

        /// <summary>Minutos que faltan de verdad: un evento agregado a última hora no dice «en 30 minutos».</summary>
        public static int MinutesLeft(DateTime startsAt, DateTime now) => Math.Max(1, (int)Math.Ceiling((startsAt - now).TotalMinutes));

        /// <summary>El mensaje de Discord. Solo puede mencionar al rol elegido, aunque el texto traiga otras menciones.</summary>
        public static object DiscordBody(string text, string? roleId, string title, string? body, DateTime? at, bool canceled, string? accent, string series, string? logo, string? image)
        {
            var when = at is { } a ? (canceled ? $"~~<t:{Unix(a)}:F>~~" : $"<t:{Unix(a)}:F> · <t:{Unix(a)}:R>") : null;
            var embed = new Dictionary<string, object>
            {
                ["author"] = logo == null ? new { name = series } : new { name = series, icon_url = logo },
                ["title"] = title,
                ["description"] = string.Join("\n\n", new[] { when, body }.Where(x => !string.IsNullOrWhiteSpace(x))),
                ["color"] = Convert.ToInt32((SeriesLook.Accent(accent) ?? "#5b8cff")[1..], 16),
            };
            if (image != null) embed["image"] = new { url = image };
            return new
            {
                content = roleId == null ? text : $"<@&{roleId}> {text}",
                embeds = new[] { embed },
                allowed_mentions = new { parse = Array.Empty<string>(), roles = roleId == null ? Array.Empty<string>() : new[] { roleId } },
            };
        }

        // ── Qué toca ──

        public static bool IsActive(GameSeries s) => s.Status is "open" or "closed";

        /// <summary>Fechas que empiezan dentro del tiempo elegido, sin las canceladas ni las que ya empezaron.</summary>
        public static List<EventDate> Due(IEnumerable<GameSeriesEvent> events, int minutes, DateTime now) => events
            .SelectMany(e => SeriesEvents.Dates(e, now, 6)).Where(d => !d.Canceled && d.StartsAt > now && d.StartsAt <= now.AddMinutes(minutes)).OrderBy(d => d.StartsAt).ToList();

        /// <summary>Con la hora dentro: si la fecha se mueve, vuelve a avisar.</summary>
        public static string BeforeKey(EventDate d) => $"{d.EventId}:{d.Date}:{d.StartsAt.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture)}";
        public static string DateKey(long eventId, string date) => $"date:{eventId}:{date}";
        public static string EventKey(long eventId) => $"event:{eventId}";
        public static string NewsKey(long newsId) => $"news:{newsId}";

        private const string Off = "canceled";
        private static string Stamp(DateTime utc) => utc.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture);
        private static DateTime? Stamped(string? s) => DateTime.TryParseExact(s, "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d) ? d : null;

        /// <summary>La fecha de la que habla una clave, como está ahora; null si ya no está por venir.</summary>
        private static EventDate? Find(string key, IEnumerable<GameSeriesEvent> events, DateTime now)
        {
            var p = key.Split(':');
            if (p.Length < 2 || !long.TryParse(p[1], out var id) || events.FirstOrDefault(e => e.Id == id) is not { } e) return null;
            return p[0] == "event" ? SeriesEvents.Dates(e, now, 20).FirstOrDefault(d => !d.Canceled && d.StartsAt > now)
                : SeriesEvents.Dates(e, now, 60).FirstOrDefault(d => d.Date == p[2] && d.StartsAt > now);
        }

        /// <summary>Cómo está lo que dice la clave, para saber después si cambió.</summary>
        public static string? StateOf(string key, IEnumerable<GameSeriesEvent> events, DateTime now) => Find(key, events, now) is { } d ? d.Canceled ? Off : Stamp(d.StartsAt) : null;

        /// <summary>Qué decir de un cambio en cola; null si quedó como estaba o ya no importa. At de una cancelada: la hora que la gente conocía.</summary>
        public static (string Kind, EventDate Date, DateTime At)? Change(GameSeriesNotice n, IEnumerable<GameSeriesEvent> events, DateTime now)
        {
            if (Find(n.RefKey, events, now) is not { } d || StateOf(n.RefKey, events, now) == n.Was) return null;
            return d.Canceled ? (NoticeKinds.Canceled, d, Stamped(n.Was) ?? d.StartsAt) : (NoticeKinds.Moved, d, d.StartsAt);
        }

        // ── Cola ──

        /// <summary>
        /// Apunta un cambio o una noticia para Discord. Was: cómo estaba; null = no había nada que cambiar. Si ya esperaba uno de lo mismo, conserva el estado del principio y
        /// vuelve a esperar. No guarda: lo hace quien llama.
        /// </summary>
        public static async Task QueueAsync(DecatronDbContext db, GameSeries s, string kind, string key, string? was, string title, DateTime now)
        {
            var d = Read(s.Notices).Discord;
            if (!IsActive(s) || d.ChannelId == null || !(kind == NoticeKinds.News ? d.News : d.Changes) || (kind == NoticeKinds.Change && was == null)) return;
            var n = await db.GameSeriesNotices.FirstOrDefaultAsync(x => x.SeriesId == s.Id && x.Target == NoticeTargets.Discord && x.Kind == kind && x.RefKey == key);
            if (n == null) db.GameSeriesNotices.Add(n = new() { SeriesId = s.Id, Target = NoticeTargets.Discord, Kind = kind, RefKey = key, Was = was });
            else if (n.State != "pending") n.Was = was;
            (n.Title, n.State, n.Error, n.DueAt, n.CreatedAt, n.DoneAt) = (title, "pending", null, now + Grace, now, null);
        }

        // ── Discord ──

        private const ulong EmbedLinks = 1UL << 14, MentionEveryone = 1UL << 17;
        private const ulong Needed = DiscordPermissionBits.ViewChannel | DiscordPermissionBits.SendMessages | EmbedLinks;

        /// <summary>Lo que alguien puede hacer en un canal: sus roles y, encima, los permisos propios del canal (todos, roles y persona, en ese orden).</summary>
        public static ulong PermissionsIn(GuildChannel channel, string guildId, GuildMember who, IEnumerable<GuildRole> roles)
        {
            var mine = who.RoleIds.Append(guildId).ToHashSet(); // el rol @everyone lleva el id del servidor
            var bits = roles.Where(r => mine.Contains(r.Id)).Aggregate(0UL, (v, r) => v | r.Permissions);
            if ((bits & DiscordPermissionBits.Administrator) != 0) return ulong.MaxValue;
            static ulong Bits(string s) => ulong.TryParse(s, out var v) ? v : 0;
            void Apply(Func<string, bool> which)
            {
                var list = channel.Overwrites.Where(o => which(o.Target)).ToList();
                bits = (bits & ~list.Aggregate(0UL, (v, o) => v | Bits(o.Deny))) | list.Aggregate(0UL, (v, o) => v | Bits(o.Allow));
            }
            Apply(t => t == guildId);
            Apply(t => t != guildId && mine.Contains(t));
            Apply(t => t == "m:" + who.Id);
            return bits;
        }

        public static bool CanPost(ulong permissions) => (permissions & Needed) == Needed;
        /// <summary>Discord solo avisa a un rol si deja mencionarlo o si el bot puede mencionar a todos.</summary>
        public static bool CanMention(GuildRole role, ulong permissions) => role.Mentionable || (permissions & MentionEveryone) != 0;
        /// <summary>De texto y de anuncios.</summary>
        public static bool IsTextChannel(GuildChannel c) => c.Type is 0 or 5;
        /// <summary>Ni @everyone ni los de otros bots.</summary>
        public static bool IsRole(GuildRole r, string guildId) => r.Id != guildId && !r.Managed;

        /// <summary>Por qué no salió. Fatal: reintentar no sirve.</summary>
        public static (string Code, bool Fatal) Failure(Exception ex) => ex switch
        {
            DiscordApiException { Code: 10003 } or DiscordApiException { Status: 404 } => ("notice_channel_gone", true),
            DiscordApiException { IsMissingPermissions: true } => ("notice_no_permission", true),
            DiscordApiException { Status: 400 } => ("notice_rejected", true),
            _ => ("discord_down", false),
        };
    }
}
