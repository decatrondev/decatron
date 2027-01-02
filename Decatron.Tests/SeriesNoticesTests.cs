using System.Text.Json;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Discord.Models;
using Decatron.Services.DiscordServer;
using Decatron.Services.Series;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Decatron.Tests;

/// <summary>Avisos de las series por Discord y por el chat. La de base corre sobre decatron_schema (DECATRON_APP_CONN) y revierte; no sale nada de verdad.</summary>
public class SeriesNoticesTests
{
    private const long Owner = -784;
    private const string Guild = "100000000000000001", Chan = "200000000000000001", Role = "300000000000000001";
    private static readonly DateTime T0 = new(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc);

    private sealed class FakeRest : IDiscordRest
    {
        public List<string> Sent = new(); public Exception? Fail;
        public Task<string> PostMessageAsync(string channelId, object body) { if (Fail != null) throw Fail; Sent.Add(JsonSerializer.Serialize(body, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping })); return Task.FromResult("1"); }
        public Task<GuildInfo> GetGuildAsync(string g) => throw new NotSupportedException();
        public Task<List<RoleInfo>> GetRolesAsync(string g) => throw new NotSupportedException();
        public Task<List<ChannelInfo>> GetChannelsAsync(string g) => throw new NotSupportedException();
        public Task<BotInfo> GetBotMemberAsync(string g) => throw new NotSupportedException();
        public Task<List<AutoModRuleInfo>> GetAutoModRulesAsync(string g) => throw new NotSupportedException();
        public Task<RoleInfo> CreateRoleAsync(string g, object b) => throw new NotSupportedException();
        public Task SetRolePositionsAsync(string g, IEnumerable<(string Id, int Position)> p) => throw new NotSupportedException();
        public Task<ChannelInfo> CreateChannelAsync(string g, object b) => throw new NotSupportedException();
        public Task ModifyChannelAsync(string c, object b) => throw new NotSupportedException();
        public Task ModifyGuildAsync(string g, object b) => throw new NotSupportedException();
        public Task<string> CreateMessageAsync(string c, string t) => throw new NotSupportedException();
        public Task PinMessageAsync(string c, string m) => throw new NotSupportedException();
        public Task<string> CreateAutoModRuleAsync(string g, object b) => throw new NotSupportedException();
    }
    private sealed class FakeChat : IMessageSender
    {
        public List<string> Sent = new();
        public Task SendMessageAsync(string channel, string message) { Sent.Add($"{channel}: {message}"); return Task.CompletedTask; }
        public void SendMessage(string channel, string message) => throw new NotSupportedException();
    }
    private sealed class FakeChannels : ISeriesNoticeChannels
    {
        public bool Live, Bot = true;
        public Task<NoticeOwner?> OwnerAsync(DecatronDbContext db, long ownerId) => Task.FromResult<NoticeOwner?>(new("ana", new[] { "ana" }, "es"));
        public Task<List<NoticeChat>> ChatsAsync(long ownerId) => Task.FromResult(new List<NoticeChat> { new("twitch", "ana", Bot, Live), new("kick", "55", Bot, null) });
    }

    private static SeriesNoticeSettings Set(Action<SeriesNoticeSettings>? edit = null)
    {
        var s = new SeriesNoticeSettings { Discord = new() { GuildId = Guild, ChannelId = Chan, Before = true, Changes = true, News = true } };
        edit?.Invoke(s);
        return s;
    }

    [Fact(DisplayName = "Avisos: todo nace apagado y lo raro se limpia")]
    public void Clean()
    {
        foreach (var json in new[] { null, "", "{", "{}", "{\"discord\":null}" })
        {
            var s = SeriesNotices.Read(json);
            Assert.False(SeriesNotices.AnyDiscord(s.Discord) || s.Chat.Twitch || s.Chat.Kick);
            Assert.Equal((30, 30), (s.Discord.Minutes, s.Chat.Minutes));
        }
        var bad = SeriesNotices.Clean(new() { Discord = new() { GuildId = "x", ChannelId = Chan, RoleId = Role, ChannelName = "a", Minutes = 7, BeforeText = new string('a', 900) }, Chat = new() { Minutes = 60, Text = "a\nb" } });
        Assert.Equal((null, null, null, "", 30, 300), (bad.Discord.GuildId, bad.Discord.ChannelId, bad.Discord.RoleId, bad.Discord.ChannelName, bad.Discord.Minutes, bad.Discord.BeforeText.Length));
        Assert.Equal((60, "a b"), (bad.Chat.Minutes, bad.Chat.Text));
        Assert.Equal(Role, SeriesNotices.Read(SeriesNotices.Write(Set(s => s.Discord.RoleId = Role))).Discord.RoleId);
    }

    [Fact(DisplayName = "Avisos en el launcher: nacen apagados, un texto por idioma, y los minutos y la hora los pone cada equipo")]
    public void Launcher()
    {
        var off = SeriesNotices.Read("{}").Launcher;
        Assert.Equal((false, 30, "", ""), (off.On, off.Minutes, off.TextEs, off.TextEn));
        var own = SeriesNotices.Read("""{"launcher":{"on":true,"minutes":11,"textEs":"¡{evento} en {minutos}!\n{SERIE} de {channel} a las {hora} {otro}"}}""").Launcher;
        Assert.Equal((true, 30), (own.On, own.Minutes));
        var (es, en) = SeriesNotices.LauncherTexts(own, "Deca", "Ana", "Final");
        Assert.Equal("¡Final en {minutes}! Deca de Ana a las {time} {otro}", es);
        // El idioma sin texto propio usa el de fábrica
        Assert.Equal("Starts in {minutes} min, at {time}.", en);
        Assert.Equal(60, SeriesNotices.Read(SeriesNotices.Write(new() { Launcher = new() { Minutes = 60 } })).Launcher.Minutes);
    }

    [Fact(DisplayName = "Avisos: textos con sus datos, hora de cada persona en Discord y la del evento en el chat")]
    public void Texts()
    {
        var d = new NoticeData("Deca", "ana", "Final {serie}", new(2027, 1, 10, 1, 0, 0, DateTimeKind.Utc), "America/Lima", 12);
        var unix = new DateTimeOffset(d.At!.Value).ToUnixTimeSeconds();
        // Lo que trae un dato no se vuelve a reemplazar; lo que no se conoce queda igual
        Assert.Equal($"Final {{serie}} <t:{unix}:t> 12 Deca ana {{otro}}", SeriesNotices.Render("{evento} {HORA} {minutes} {series} {canal} {otro}", d, true));
        Assert.Equal("20:00 (Lima) 09/01 20:00 (Lima)", SeriesNotices.Render("{hora}\n{fecha}", d, false));
        Assert.Equal("ban ana", SeriesNotices.Render("/ban {canal}", d, false));
        Assert.Equal(480, SeriesNotices.Render(new string('a', 900), d, false).Length);
        foreach (var k in new[] { "before", "moved", "canceled", "news", "chat" })
            foreach (var l in new[] { "es", "en-US" })
                Assert.DoesNotContain("{", SeriesNotices.Render(SeriesNotices.Template(new(), k, l), d with { Title = "x" }, k != "chat"));
        Assert.Equal((1, 30, 10), (SeriesNotices.MinutesLeft(T0.AddSeconds(5), T0), SeriesNotices.MinutesLeft(T0.AddMinutes(30), T0), SeriesNotices.MinutesLeft(T0.AddSeconds(541), T0)));

        // Solo puede mencionar al rol elegido, aunque el texto traiga otra cosa
        var body = JsonSerializer.SerializeToElement(SeriesNotices.DiscordBody("@everyone hola", Role, "T", null, null, false, null, "S", null, null));
        Assert.Equal($"<@&{Role}> @everyone hola", body.GetProperty("content").GetString());
        Assert.Equal((0, Role), (body.GetProperty("allowed_mentions").GetProperty("parse").GetArrayLength(), body.GetProperty("allowed_mentions").GetProperty("roles")[0].GetString()));
        Assert.Equal(0, JsonSerializer.SerializeToElement(SeriesNotices.DiscordBody("a", null, "T", null, null, false, null, "S", null, null)).GetProperty("allowed_mentions").GetProperty("roles").GetArrayLength());
    }

    [Fact(DisplayName = "Avisos: dónde puede escribir el bot y a quién puede mencionar")]
    public void Permissions()
    {
        const ulong view = 1 << 10, send = 1 << 11, embed = 1 << 14, all = view | send | embed;
        GuildRole R(string id, ulong p, bool mention = false, bool managed = false) => new(id, id, 0, 1, p, managed, false, mention);
        var bot = new GuildMember("9", "bot", null, null, "", new() { "r" }, null, true, null);
        bool Can(ulong everyone, ulong role, params (string, ulong, ulong)[] own) => SeriesNotices.CanPost(SeriesNotices.PermissionsIn(
            new GuildChannel("c", "c", 0, null, 0, null, false) { Overwrites = own.Select(o => new DesignOverwrite { Target = o.Item1, Allow = o.Item2.ToString(), Deny = o.Item3.ToString() }).ToList() }, Guild, bot, new[] { R(Guild, everyone), R("r", role), R("otro", 8) }));
        Assert.True(Can(all, 0));
        Assert.True(Can(view, send | embed));
        Assert.False(Can(view | send, 0));
        Assert.False(Can(all, 0, (Guild, 0, view)));
        Assert.True(Can(all, 0, (Guild, 0, view), ("r", view, 0)));
        Assert.False(Can(all, 0, ("r", view, 0), ("m:9", 0, send)));
        Assert.False(Can(all, 0, (Guild, 0, view), ("otro", view, 0)));
        Assert.True(Can(8, 0, (Guild, 0, view)));
        Assert.True(SeriesNotices.CanMention(R("a", 0, mention: true), 0));
        Assert.False(SeriesNotices.CanMention(R("a", 0), all));
        Assert.False(SeriesNotices.IsRole(R(Guild, 0), Guild) || SeriesNotices.IsRole(R("a", 0, managed: true), Guild));
        Assert.Equal(("notice_channel_gone", true), SeriesNotices.Failure(new DiscordApiException(404, 10003, "x")));
        Assert.Equal(("notice_no_permission", true), SeriesNotices.Failure(new DiscordApiException(403, 50013, "x")));
        Assert.Equal(("discord_down", false), SeriesNotices.Failure(new DiscordApiException(500, 0, "x")));
        Assert.Equal(("discord_down", false), SeriesNotices.Failure(new HttpRequestException()));
    }

    [Fact(DisplayName = "Avisos: antes, cambios, noticias, chat, reintentos y servidor desvinculado, sobre la base")]
    public async Task Flow()
    {
        var conn = Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
        if (string.IsNullOrWhiteSpace(conn)) return;
        await using var c = TenantNpgsql.Create(conn, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);
        var (rest, chat, channels) = (new FakeRest(), new FakeChat(), new FakeChannels());
        var sender = new SeriesNoticeService(null!, rest, chat, channels, NullLogger<SeriesNoticeService>.Instance);
        var free = SeriesTierLimits.ForTier("free");
        var s = (await SeriesStore.CreateAsync(db, Owner, new SeriesInput { Name = "Deca", MaxPlayers = 9, McVersion = "26.4.1" }, free, T0)).Series!;
        await SeriesStore.MoveAsync(db, s, "open", free, T0);
        db.DiscordGuildConfigs.Add(new DiscordGuildConfig { GuildId = Guild, GuildName = "G", ChannelName = "ana" });
        s.Notices = SeriesNotices.Write(Set(x => { x.Discord.RoleId = Role; x.Chat.Twitch = x.Chat.Kick = true; x.Chat.Minutes = 10; }));
        await db.SaveChangesAsync();
        async Task Tick(DateTime at) { db.ChangeTracker.Clear(); await sender.TickAsync(db, at); db.ChangeTracker.Clear(); }
        async Task<List<string>> Rows() => (await db.GameSeriesNotices.AsNoTracking().Where(n => n.SeriesId == s.Id).OrderBy(n => n.Id).ToListAsync()).Select(n => $"{n.Target} {n.Kind} {n.State} {n.Error}".Trim()).ToList();
        async Task<string> Save(string start, long? id = null, string title = "Episodio", bool weekly = false)
        {
            async Task<List<GameSeriesEvent>> All() { db.ChangeTracker.Clear(); return await SeriesEvents.ListAsync(db, s.Id); }
            var was = id == null ? null : SeriesNotices.StateOf(SeriesNotices.EventKey(id.Value), await All(), T0);
            var code = await SeriesEvents.SaveAsync(db, s.Id, id, new(title, "Nota", start, "UTC", 60, weekly, null), free, T0);
            if (id != null) { await SeriesNotices.QueueAsync(db, s, "change", SeriesNotices.EventKey(id.Value), was, title, T0); await db.SaveChangesAsync(); }
            return code;
        }
        async Task<long> Event() => (await SeriesEvents.ListAsync(db, s.Id)).Max(e => e.Id);

        // Antes de empezar: una sola vez, con el rol; el chat, solo en directo
        await Save("2027-01-02T13:00");
        var id = await Event();
        await Tick(T0.AddMinutes(29));
        Assert.Empty(rest.Sent);
        await Tick(T0.AddMinutes(30)); await Tick(T0.AddMinutes(31));
        Assert.Contains($"<@&{Role}> ⏰ «Episodio» empieza en 30 min.", Assert.Single(rest.Sent));
        await Tick(T0.AddMinutes(51));
        Assert.Empty(chat.Sent);
        channels.Live = true; channels.Bot = false; await Tick(T0.AddMinutes(52)); Assert.Empty(chat.Sent);
        channels.Bot = true; await Tick(T0.AddMinutes(53)); await Tick(T0.AddMinutes(54));
        Assert.Equal("ana: ⏰ «Episodio» empieza en 7 min. Es parte de la serie Deca.", Assert.Single(chat.Sent));
        Assert.Equal(new[] { "discord before sent", "twitch before sent" }, await Rows());

        // Mover espera un minuto; deshacer no manda nada
        rest.Sent.Clear();
        await Save("2027-01-02T20:00", id); await Tick(T0.AddSeconds(30)); Assert.Empty(rest.Sent);
        await Save("2027-01-02T13:00", id); await Tick(T0.AddMinutes(2)); Assert.Empty(rest.Sent);
        await Save("2027-01-02T20:00", id); await Save("2027-01-02T21:00", id); await Tick(T0.AddMinutes(2));
        Assert.Contains($"cambia de hora. Ahora es: <t:{new DateTimeOffset(T0.AddHours(9)).ToUnixTimeSeconds()}:F>", Assert.Single(rest.Sent));
        // Movido, vuelve a avisar antes de la hora nueva
        rest.Sent.Clear(); await Tick(T0.AddMinutes(516)); Assert.Contains("empieza en 24 min.", Assert.Single(rest.Sent));

        // Cancelar una fecha de uno semanal: dice la hora que la gente conocía, y ya no avisa antes
        rest.Sent.Clear();
        await Save("2027-01-03T18:00", weekly: true, title: "Semanal"); id = await Event();
        async Task Date(bool cancel, string? to)
        {
            var key = SeriesNotices.DateKey(id, "2027-01-10");
            db.ChangeTracker.Clear();
            var was = SeriesNotices.StateOf(key, await SeriesEvents.ListAsync(db, s.Id), T0);
            Assert.Equal("ok", await SeriesEvents.SaveDateAsync(db, s.Id, id, "2027-01-10", cancel, to, T0));
            await SeriesNotices.QueueAsync(db, s, "change", key, was, "Semanal", T0); await db.SaveChangesAsync();
        }
        await Date(false, "2027-01-11T10:00"); await Tick(T0.AddMinutes(1));
        await Date(true, null); await Tick(T0.AddMinutes(1));
        Assert.Equal(2, rest.Sent.Count);
        Assert.Contains($"Se cancela «Semanal» (<t:{new DateTimeOffset(2027, 1, 11, 10, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds()}:F>)", rest.Sent[1]);
        Assert.Contains("~~", rest.Sent[1]);
        rest.Sent.Clear(); await Tick(new(2027, 1, 10, 17, 40, 0, DateTimeKind.Utc)); Assert.Empty(rest.Sent);

        // Noticia: reintenta si Discord no responde y se rinde a la hora; sin permiso, a la primera
        async Task News(string title) { db.ChangeTracker.Clear(); var n = (await SeriesNews.SaveAsync(db, s.Id, null, new(title, "Cuerpo", false), T0)).News!; await SeriesNotices.QueueAsync(db, s, "news", SeriesNotices.NewsKey(n.Id), null, n.Title, T0); await db.SaveChangesAsync(); }
        async Task<string> Last() => (await Rows())[^1];
        rest.Fail = new HttpRequestException(); await News("Uno"); await Tick(T0.AddMinutes(1)); Assert.Equal("discord news pending discord_down", await Last());
        rest.Fail = null; await Tick(T0.AddMinutes(3)); Assert.Equal("discord news sent", await Last()); Assert.Contains("\"title\":\"Uno\"", Assert.Single(rest.Sent));
        rest.Fail = new HttpRequestException(); await News("Dos"); await Tick(T0.AddMinutes(1)); await Tick(T0.AddMinutes(61)); Assert.Equal("discord news failed discord_down", await Last());
        rest.Fail = new DiscordApiException(403, 50013, "x"); await News("Tres"); await Tick(T0.AddMinutes(1)); Assert.Equal("discord news failed notice_no_permission", await Last());
        rest.Fail = null; rest.Sent.Clear();

        // Borrada antes de salir: nada. Servidor desvinculado: no sale
        await News("Cuatro"); await SeriesNews.DeleteAsync(db, s.Id, (await SeriesNews.ListAsync(db, s.Id)).Max(n => n.Id)); await Tick(T0.AddMinutes(1)); Assert.Empty(rest.Sent);
        await db.DiscordGuildConfigs.Where(g => g.GuildId == Guild).ExecuteUpdateAsync(u => u.SetProperty(g => g.IsActive, false));
        await News("Cinco"); await Tick(T0.AddMinutes(1)); Assert.Empty(rest.Sent); Assert.Equal("discord news failed notice_not_linked", await Last());
        Assert.Equal("notice_not_linked", await sender.TestAsync(db, s, Set(), "discord", "before", T0));
        await db.DiscordGuildConfigs.Where(g => g.GuildId == Guild).ExecuteUpdateAsync(u => u.SetProperty(g => g.IsActive, true));

        // La prueba no menciona a nadie
        Assert.Equal("ok", await sender.TestAsync(db, s, Set(x => x.Discord.RoleId = Role), "discord", "before", T0));
        Assert.Contains("[Prueba]", Assert.Single(rest.Sent)); Assert.DoesNotContain(Role, rest.Sent[0]);
        Assert.Equal("notice_channel", await sender.TestAsync(db, s, new(), "discord", "before", T0));

        // Apagado no se apunta nada; en una serie terminada se olvida lo que esperaba; otro tenant no lo ve
        rest.Sent.Clear(); await News("Seis");
        s = (await SeriesStore.FindAsync(db, Owner, s.Id))!; await SeriesStore.MoveAsync(db, s, "ended", free, T0);
        await Tick(T0.AddMinutes(1)); Assert.Empty(rest.Sent); Assert.DoesNotContain(await Rows(), r => r.Contains("pending"));
        var count = (await Rows()).Count; s.Notices = null; s.Status = "open"; await News("Siete"); Assert.Equal(count, (await Rows()).Count);
        await db.Database.ExecuteSqlRawAsync("SELECT set_config('app.tenant_id', '2', false)");
        Assert.Empty(await Rows());
        await tx.RollbackAsync();
    }
}
