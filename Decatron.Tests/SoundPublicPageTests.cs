using System.Reflection;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.Accounts;
using Decatron.Services.SoundLibrary;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Decatron.Tests;

/// <summary>Biblioteca de sonidos F6.1: página pública /sonidos/{canal} (qué se ve y cómo se pide cada sonido).</summary>
public class SoundPublicPageTests
{
    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
    private static readonly DateTime T0 = new(2026, 12, 21, 1, 0, 0, DateTimeKind.Utc);

    public class NoTenants : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? m, object?[]? args) => null;
    }

    private static SoundBoardButton B(long id, string name, string? cmd, bool cmdOn = true, bool on = true) => new() { Id = id, Name = name, Command = cmd, CommandEnabled = cmdOn, Enabled = on };

    [Fact(DisplayName = "Biblioteca F6.1: ajustes de la página (base encendida y con +18) y enlace por idioma")]
    public void SettingsAndLinks()
    {
        Assert.Equal(new BoardPageSettings(true, true), BoardPageSettings.Parse(null));
        Assert.Equal(BoardPageSettings.Default, BoardPageSettings.Parse("no es json"));
        Assert.Equal(BoardPageSettings.Default, BoardPageSettings.Parse("{\"page\":5}"));
        Assert.Equal(new BoardPageSettings(false, true), BoardPageSettings.Parse("{\"page\":{\"enabled\":false}}"));
        Assert.Equal(new BoardPageSettings(true, false), BoardPageSettings.Parse("{\"page\":{\"showAdult\":false}}"));
        Assert.Equal("https://decatron.net/sonidos/canal_demo", SoundPublicPageRules.Url("https://decatron.net/", "Canal_Demo", false));
        Assert.Equal("https://decatron.net/sounds/canal_demo", SoundPublicPageRules.Url("https://decatron.net", "canal_demo", true));
    }

    [Fact(DisplayName = "Biblioteca F6.1: el comando que se muestra es uno que de verdad hace sonar ese botón")]
    public void ChatCommand()
    {
        var s = BoardCommandSettings.Default;
        var list = new List<SoundBoardButton>
        {
            B(1, "Risa", "risa"), B(2, "Aplausos fuertes", null), B(3, "Pausar", null), B(4, "Bocina", "so"),
            B(5, "Apagado", "x", on: false), B(6, "Sin comando", "y", cmdOn: false), B(7, "Risa", null),
        };
        string? C(int id, BoardCommandSettings? cfg = null, params string[] taken) => SoundPublicPageRules.ChatCommand(list, list.Single(b => b.Id == id), cfg ?? s, taken.Contains);
        Assert.Equal("!risa", C(1));
        Assert.Equal("!sonido Aplausos fuertes", C(2));
        Assert.Null(C(3));                                  // «pausar» es una orden de la cola
        Assert.Equal("!sonido so", C(4, null, "so"));       // !so ya existe en el bot: gana el existente
        Assert.Equal("!sound so", C(4, null, "so", "sonido"));
        Assert.Null(C(5));
        Assert.Null(C(6));
        Assert.Null(C(7));                                  // «!sonido risa» suena el otro botón
        Assert.Null(C(1, s with { Enabled = false }));
    }

    [Fact(DisplayName = "Biblioteca F6.1: formas de pedir según recompensas vivas, propinas y límites")]
    public void Ways()
    {
        var b = B(1, "Risa", "risa"); b.AllowedRole = "subs"; b.TipMin = 2m;
        var rewards = new[]
        {
            new SoundBoardButtonReward { Id = 1, Platform = "kick", RewardId = "k1", RewardTitle = "Risa K" },
            new SoundBoardButtonReward { Id = 2, Platform = "twitch", RewardId = "t1", RewardTitle = "Vieja" },
        };
        IReadOnlyDictionary<string, LiveReward> Live(bool available) => new Dictionary<string, LiveReward> { ["t1"] = new("t1", "Risa", 500, available) };
        List<SoundWay> W(IReadOnlyDictionary<string, LiveReward>? twitch, bool kickOn = true, bool tips = true, string? cmd = "!risa", BoardTriggerSettings? tr = null)
            => SoundPublicPageRules.Ways(b, rewards, p => p == "twitch" ? twitch : null, p => p == "twitch" || kickOn, cmd, tips, tr ?? BoardTriggerSettings.Default);

        var all = W(Live(true));
        Assert.Equal(new[] { "reward", "reward", "command", "tip" }, all.Select(w => w.Kind));
        Assert.Equal(("twitch", "Risa", 500, false), (all[0].Platform, all[0].Title, all[0].Cost!.Value, all[0].Limited)); // título y costo de hoy
        Assert.Equal(("kick", "Risa K", (int?)null), (all[1].Platform, all[1].Title, all[1].Cost));                          // no se pudo preguntar
        Assert.Equal(("!risa", "subs", true), (all[2].Command, all[2].Role, all[2].Limited));
        Assert.Equal((2m, false), (all[3].TipMin!.Value, all[3].Limited));

        Assert.Equal(new[] { "command" }, W(Live(false), kickOn: false, tips: false).Select(w => w.Kind)); // recompensa apagada en Twitch
        Assert.Empty(W(new Dictionary<string, LiveReward>(), kickOn: false, tips: false, cmd: null));      // recompensa borrada: de ninguna forma
        Assert.All(W(Live(true), tr: new BoardTriggerSettings(true, true)), w => Assert.True(w.Limited));
        b.TipMin = 0m;
        Assert.DoesNotContain(W(Live(true)), w => w.Kind == "tip");
    }

    [Fact(DisplayName = "Biblioteca F8.3: ajustes del tablero en pantalla y qué cambios del panel lo actualizan")]
    public void BoardOverlay()
    {
        Assert.Equal((6, 10, false), (BoardOverlaySettings.Parse(null).PerPage, BoardOverlaySettings.Parse("{}").RotateS, BoardOverlaySettings.Parse("roto").ShowAdult));
        var saved = new BoardOverlaySettings(8, 20, true, null).SaveInto(new LastOverlaySettings(20, null).SaveInto("{\"chat\":{\"enabled\":true}}"));
        Assert.Equal(new BoardOverlaySettings(8, 20, true, null), BoardOverlaySettings.Parse(saved));
        Assert.Equal(20, LastOverlaySettings.Parse(saved).HideAfterS); Assert.True(BoardChatMessage.Parse(saved).Enabled);
        Assert.Equal((24, 3), (BoardOverlaySettings.Parse("{\"overlays\":{\"board\":{\"perPage\":900,\"rotateS\":0}}}").PerPage, BoardOverlaySettings.Parse("{\"overlays\":{\"board\":{\"rotateS\":0}}}").RotateS));
        Assert.Equal(("bad_size", "bad_seconds", null), (BoardOverlaySettings.Validate(0, 10, null), BoardOverlaySettings.Validate(6, 1, null), BoardOverlaySettings.Validate(24, 300, null)));

        const string p = "/api/sound-library/board/";
        foreach (var yes in new[] { "settings", "profiles/1/buttons/2", "profiles/1/activate", "buttons/3", "add-sound", "rewards" }) Assert.True(SoundOverlayService.ChangesBoard("POST", p + yes), yes);
        foreach (var no in new[] { "buttons/3/test", "queue/skip", "images", "roles/sync" }) Assert.False(SoundOverlayService.ChangesBoard("POST", p + no), no);
        Assert.False(SoundOverlayService.ChangesBoard("GET", p + "settings")); Assert.False(SoundOverlayService.ChangesBoard("PUT", "/api/sound-library/overlays/board"));
    }

    [Fact(DisplayName = "Biblioteca F6.1: la página muestra solo lo del perfil activo que se puede pedir y no revela nada si está apagada")]
    public async Task Page()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        User U(string login, string? twitch, string? kick, string? kickName) => new()
        {
            Login = login, DisplayName = login + "_D", TwitchId = twitch, KickId = kick, KickUsername = kickName, Email = "private@example.org", ProfileImageUrl = "",
            OfflineImageUrl = "", BroadcasterType = "", ViewCount = 0, Description = "", AccessToken = "", RefreshToken = "", TokenExpiration = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow, UniqueId = Guid.NewGuid().ToString("N"), IsActive = true,
        };
        var name = "sndpg" + Guid.NewGuid().ToString("N")[..10];
        var me = U(name, name, null, null);
        var author = U(name + "a", name + "a", null, null);
        var kicker = U("kick_" + name, null, name + "k", "Kicker" + name);
        db.Users.AddRange(me, author, kicker);
        await db.SaveChangesAsync();

        SoundLibrarySound S(string n, long? owner, bool adult = false, string status = "active") => new()
        {
            Origin = owner == null ? "decatron" : "user", OwnerUserId = owner, FilePath = $"/system-files/sounds/{name}-{n}.mp3", MediaType = "sound", Name = n, Adult = adult,
            Visibility = "private", Status = status, CreatedAt = T0, UpdatedAt = T0,
        };
        var mine = S("mio", me.Id); var other = S("ajeno", author.Id); var adult = S("adulto", me.Id, true); var removed = S("retirado", me.Id, status: "removed");
        db.SoundLibrarySounds.AddRange(mine, other, adult, removed);
        var board = new SoundBoard { ChannelOwnerId = me.Id, Name = "Principal", CreatedAt = T0, UpdatedAt = T0 };
        var second = new SoundBoard { ChannelOwnerId = me.Id, Name = "Otro", CreatedAt = T0, UpdatedAt = T0 };
        db.SoundBoards.AddRange(board, second);
        await db.SaveChangesAsync();
        var channel = new SoundBoardChannel { ChannelOwnerId = me.Id, Enabled = false, MigratedAt = T0, ActiveBoardId = board.Id, CreatedAt = T0, UpdatedAt = T0 };
        db.SoundBoardChannels.Add(channel);
        var order = 0;
        async Task<SoundBoardButton> Btn(string n, long boardId, SoundLibrarySound? snd, string? cmd, bool on = true)
        {
            var b = new SoundBoardButton { ChannelOwnerId = me.Id, BoardId = boardId, Name = n, Enabled = on, Command = cmd, CommandEnabled = cmd != null, SortOrder = order++, CreatedAt = T0, UpdatedAt = T0 };
            db.SoundBoardButtons.Add(b); await db.SaveChangesAsync();
            if (snd != null) db.SoundBoardButtonMedia.Add(new SoundBoardButtonMedia { ButtonId = b.Id, SoundId = snd.Id, Volume = 100 });
            await db.SaveChangesAsync();
            return b;
        }
        await Btn("Uno", board.Id, mine, "uno");
        await Btn("Dos", board.Id, other, "dos");
        await Btn("Tres", board.Id, adult, "tres");
        await Btn("Apagado", board.Id, mine, "cuatro", on: false);
        await Btn("Sin archivo", board.Id, null, "cinco");
        await Btn("Retirado", board.Id, removed, "seis");
        await Btn("Sin forma", board.Id, mine, null);
        await Btn("Otro perfil", second.Id, mine, "siete");

        await using var provider = new ServiceCollection().AddSingleton(db).BuildServiceProvider();
        var scopes = provider.GetRequiredService<IServiceScopeFactory>();
        AccountChannelResolver Accounts() => new(scopes, NullLogger<AccountChannelResolver>.Instance);
        var cache = new MemoryCache(new MemoryCacheOptions());
        var svc = new SoundPublicPageService(db, Accounts(), new SoundRewardCosts(scopes, cache, NullLogger<SoundRewardCosts>.Instance),
            DispatchProxy.Create<ITenantResolver, NoTenants>(), new ConfigurationBuilder().Build());

        Assert.Null(await svc.GetAsync("no_existe_" + name));

        // Biblioteca apagada o página apagada: la misma respuesta, sin datos.
        foreach (var (enabled, json) in new[] { (false, "{}"), (true, "{\"page\":{\"enabled\":false}}") })
        {
            channel.Enabled = enabled; channel.Settings = json; await db.SaveChangesAsync();
            var off = (await svc.GetAsync(name))!;
            Assert.False(off.Enabled); Assert.Empty(off.Sounds); Assert.False(off.Paused);
        }

        channel.Settings = "{}"; channel.QueuePaused = true; await db.SaveChangesAsync();
        var page = (await svc.GetAsync("@" + name.ToUpperInvariant()))!;
        Assert.True(page.Enabled); Assert.True(page.Paused); Assert.False(page.SoundsOff); Assert.Null(page.TipUrl);
        Assert.Equal(new[] { "Uno", "Dos", "Tres" }, page.Sounds.Select(s => s.Name));
        Assert.Equal(new[] { null, author.DisplayName, null }, page.Sounds.Select(s => s.Author)); // crédito solo si es de otra persona
        Assert.True(page.Sounds[2].Adult);
        Assert.Equal("!uno", Assert.Single(page.Sounds[0].Ways).Command);

        // Sin +18 y con propinas encendidas
        channel.Settings = "{\"page\":{\"showAdult\":false}}";
        db.TipsConfigs.Add(new TipsConfig { UserId = me.Id, ChannelName = name, IsEnabled = true, Currency = "PEN" });
        (await db.SoundBoardButtons.FirstAsync(b => b.BoardId == board.Id && b.Name == "Sin forma")).TipMin = 3m;
        await db.SaveChangesAsync();
        page = (await svc.GetAsync(name))!;
        Assert.Equal(new[] { "Uno", "Dos", "Sin forma" }, page.Sounds.Select(s => s.Name));
        Assert.Equal(("tip", 3m, "PEN", "/tip/" + name), (page.Sounds[2].Ways[0].Kind, page.Sounds[2].Ways[0].TipMin!.Value, page.TipCurrency, page.TipUrl));

        // F8.3 — Tablero en pantalla: con la página apagada también sale, con su propio +18 y filtrado por plataforma
        channel.Settings = "{\"page\":{\"enabled\":false}}"; await db.SaveChangesAsync();
        var acc = (await svc.ResolveAsync(name))!;
        Assert.Equal(new[] { "Uno", "Dos", "Sin forma" }, (await svc.GetForOverlayAsync(acc, false, null)).Sounds.Select(s => s.Name));
        Assert.Contains("Tres", (await svc.GetForOverlayAsync(acc, true, "twitch")).Sounds.Select(s => s.Name));
        Assert.Equal(new[] { "Sin forma" }, (await svc.GetForOverlayAsync(acc, true, "kick")).Sounds.Select(s => s.Name)); // sin Kick no hay comando: queda la propina
        channel.Enabled = false; await db.SaveChangesAsync();
        Assert.False((await svc.GetForOverlayAsync(acc, true, null)).Enabled);
        channel.Enabled = true; channel.Settings = "{}"; await db.SaveChangesAsync();

        // Sound Alerts apagado en el canal: lo dice y no ofrece comandos
        db.SoundAlertConfigs.Add(new SoundAlertConfig { UserId = me.Id, Username = name, GlobalEnabled = false });
        await db.SaveChangesAsync();
        Assert.True((await svc.GetAsync(name))!.SoundsOff);
        Assert.True((await svc.GetForOverlayAsync(acc, false, null)).SoundsOff);

        // Canal solo de Kick: se encuentra por su nombre y ese nombre va en el enlace
        var kick = await svc.ResolveAsync(kicker.KickUsername);
        Assert.Equal(kicker.Id, kick!.Principal.UserId);
        Assert.Equal("https://decatron.net/sonidos/" + kicker.KickUsername!.ToLowerInvariant(), await svc.UrlAsync(kick, false));
    }
}
