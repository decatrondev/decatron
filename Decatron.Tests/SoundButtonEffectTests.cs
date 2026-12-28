using System.Reflection;
using System.Text.Json;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Core.Services;
using Decatron.Data;
using Decatron.Hubs;
using Decatron.Services;
using Decatron.Services.Accounts;
using Decatron.Services.SoundLibrary;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Decatron.Tests;

/// <summary>Biblioteca F10: efecto de pantalla completa de un botón, sobre decatron_schema (revierte).</summary>
public class SoundButtonEffectTests
{
    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
    private static readonly DateTime T0 = new(2026, 12, 27, 12, 0, 0, DateTimeKind.Unspecified);

    private static ButtonInput Btn(string name, ButtonEffectInput? fx, List<ButtonMediaInput>? media = null, int? bits = null)
        => new(name, true, "everyone", name.ToLowerInvariant(), true, null, 0, 0, null, 50, null, media, null, BitsAmount: bits, Effect: fx);

    [Fact(DisplayName = "Biblioteca F10: reglas del efecto (volumen, capa, ajuste y quitarlo)")]
    public void Rules()
    {
        Assert.Null(SoundButtonEffects.Block(new(5)));
        Assert.Null(SoundButtonEffects.Block(new(0)));
        Assert.Null(SoundButtonEffects.Block(new(5, true, 0, "front", "contain")));
        Assert.Equal("bad_effect", SoundButtonEffects.Block(new(-1)));
        Assert.Equal("bad_effect", SoundButtonEffects.Block(new(5, Layer: "top")));
        Assert.Equal("bad_effect", SoundButtonEffects.Block(new(5, Fit: "fill")));
        Assert.Equal("bad_volume", SoundBoardRules.ButtonBlock(Btn("x", new(5, true, 101))));
    }

    [Fact(DisplayName = "Biblioteca F10: guardar, emitir, duplicar, +18, Bits, retiro y aviso, y quitar el efecto")]
    public async Task Flow()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        async Task<User> NewUser()
        {
            var n = "sbfx" + Guid.NewGuid().ToString("N")[..12];
            var u = new User { Login = n, DisplayName = n, TwitchId = n, Email = "private@example.org", ProfileImageUrl = "", OfflineImageUrl = "", BroadcasterType = "", ViewCount = 0,
                Description = "", AccessToken = "", RefreshToken = "", TokenExpiration = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow, UniqueId = Guid.NewGuid().ToString("N"), IsActive = true };
            db.Users.Add(u); await db.SaveChangesAsync(); return u;
        }
        var me = await NewUser(); var author = await NewUser();
        SoundLibrarySound S(string n, string type, User owner, string visibility = "private", string? category = null) => new()
        {
            Origin = "user", OwnerUserId = owner.Id, FilePath = $"/system-files/sounds/{me.Login}-{n}", MediaType = type, Name = n, Visibility = visibility, Category = category,
            Status = "active", CreatedAt = T0, UpdatedAt = T0,
        };
        var horn = S("bocina.mp3", "sound", me); var clip = S("fuego.webm", "video", author, "public"); var gif = S("nieve.gif", "gif", me);
        var secret = S("ajeno.mp4", "video", author); var song = S("cancion.mp4", "video", me, category: "music");
        db.SoundLibrarySounds.AddRange(horn, clip, gif, secret, song);
        var channel = new SoundBoardChannel { ChannelOwnerId = me.Id, Enabled = true, MigratedAt = T0, CreatedAt = T0, UpdatedAt = T0 };
        db.SoundBoardChannels.Add(channel);
        await db.SaveChangesAsync();
        var limits = await SoundBoardStore.LimitsAsync(db, me.Id);
        var board = (await SoundBoardStore.CreateProfileAsync(db, me.Id, "Principal", limits, T0)).Board!;
        Task<ButtonResult> Save(long? id, ButtonInput i) => SoundBoardStore.SaveButtonAsync(db, me.Id, board.Id, id, i, limits, T0);
        Task<SoundBoardButtonEffect?> Row(long id) => db.SoundBoardButtonEffects.AsNoTracking().FirstOrDefaultAsync(e => e.ButtonId == id);
        var media = new List<ButtonMediaInput> { new(horn.Id, 100) };

        // Lo que no se puede: un sonido, un clip privado ajeno, música con sonido y Bits
        Assert.Equal("effect_not_visual", (await Save(null, Btn("A", new(horn.Id), media))).Error);
        Assert.Equal("sound_not_available", (await Save(null, Btn("A", new(secret.Id), media))).Error);
        Assert.Equal("bits_music", (await Save(null, Btn("A", new(song.Id, true), media, 10))).Error);
        Assert.Equal(0, await db.SoundBoardButtons.CountAsync(b => b.BoardId == board.Id));
        var muted = await Save(null, Btn("Mudo", new(song.Id, false), media, 10)); // en silencio no es música
        Assert.Null(muted.Error);
        Assert.Equal("bits_music", (await Save(muted.Button!.Id, Btn("Mudo", new(song.Id, true)))).Error); // tampoco al editar
        Assert.False((await Row(muted.Button.Id))!.WithSound);

        var b1 = (await Save(null, Btn("Bocina", new(clip.Id), media))).Button!;
        var row = (await Row(b1.Id))!;
        Assert.Equal((clip.Id, false, "behind", "cover"), (row.SoundId, row.WithSound, row.Layer, row.Fit));
        await db.Entry(clip).ReloadAsync(); Assert.Equal(1, clip.AddsCount);
        Assert.Null((await Save(b1.Id, Btn("Bocina", null))).Error); // un panel viejo abierto no lo borra
        Assert.NotNull(await Row(b1.Id));

        // Lo que recibe OBS: el sonido de siempre y el efecto aparte
        var hub = DispatchProxy.Create<IHubContext<OverlayHub>, Hub>(); var calls = ((Hub)(object)hub).Calls;
        await using var provider = new ServiceCollection().AddSingleton(db).BuildServiceProvider();
        var scopes = provider.GetRequiredService<IServiceScopeFactory>();
        var svc = new SoundAlertTriggerService(db, hub, new AccountChannelResolver(scopes, NullLogger<AccountChannelResolver>.Instance), NullLogger<SoundAlertTriggerService>.Instance, provider);
        async Task<JsonElement> Play(long id)
        {
            calls.Clear();
            Assert.Null(await svc.PlayBoardButtonAsync(new BoardButtonPlay(me.Id, me.Login, me.Id, id, "twitch", "command", "7", "ana", "x", ApplyButtonLimits: false)));
            return JsonSerializer.SerializeToElement(calls.First(x => x.Method == "ShowSoundAlert").Arg);
        }
        var a = await Play(b1.Id);
        Assert.EndsWith("bocina.mp3", a.GetProperty("fileUrl").GetString());
        var fx = a.GetProperty("effect");
        Assert.EndsWith("fuego.webm", fx.GetProperty("fileUrl").GetString());
        Assert.Equal(("video", 0, "behind", "cover"), (fx.GetProperty("fileType").GetString(), fx.GetProperty("volume").GetInt32(), fx.GetProperty("layer").GetString(), fx.GetProperty("fit").GetString()));
        await db.Entry(clip).ReloadAsync(); Assert.Equal(0, clip.PlaysCount); // el efecto no suma usos

        Assert.Null((await Save(b1.Id, Btn("Bocina", new(clip.Id, true, 60, "front", "contain")))).Error);
        fx = (await Play(b1.Id)).GetProperty("effect");
        Assert.Equal((30, "front", "contain"), (fx.GetProperty("volume").GetInt32(), fx.GetProperty("layer").GetString(), fx.GetProperty("fit").GetString())); // 50 del botón × 60 %

        var dup = (await SoundBoardStore.DuplicateButtonAsync(db, me.Id, b1.Id, board.Id, limits, T0)).Button!;
        Assert.Equal((clip.Id, true, (short)60, "front"), ((await Row(dup.Id))!.SoundId, (await Row(dup.Id))!.WithSound, (await Row(dup.Id))!.Volume, (await Row(dup.Id))!.Layer));
        Assert.Null(await SoundBoardStore.DeleteButtonAsync(db, me.Id, dup.Id));
        Assert.Null(await Row(dup.Id));

        // Página: el efecto no es un archivo del botón, da crédito a su autor y hace +18 al botón
        var pages = new SoundPublicPageService(db, new AccountChannelResolver(scopes, NullLogger<AccountChannelResolver>.Instance),
            new SoundRewardCosts(scopes, new MemoryCache(new MemoryCacheOptions()), NullLogger<SoundRewardCosts>.Instance), DispatchProxy.Create<ITenantResolver, SoundPublicPageTests.NoTenants>(), new ConfigurationBuilder().Build());
        async Task<PublicSound> OnPage() => (await pages.GetAsync(me.Login))!.Sounds.Single(s => s.Name == "Bocina");
        var shown = await OnPage();
        Assert.Equal((false, author.DisplayName, 1), (shown.Adult, shown.Author, shown.Media.Count));
        clip.Adult = true; await db.SaveChangesAsync();
        Assert.True((await OnPage()).Adult);

        // Retiro firme: se avisa al canal, el botón sigue sonando y el efecto ya no sale. Se conserva al guardar, no se puede poner de nuevo.
        clip.Status = "removed"; await db.SaveChangesAsync();
        await SoundNotices.BoardsAsync(db, clip, null, T0);
        Assert.Contains("Bocina", (await db.SoundLibraryNotices.SingleAsync(n => n.ChannelOwnerId == me.Id && n.SoundId == clip.Id)).Detail);
        a = await Play(b1.Id);
        Assert.EndsWith("bocina.mp3", a.GetProperty("fileUrl").GetString());
        Assert.Equal(JsonValueKind.Null, a.GetProperty("effect").ValueKind);
        Assert.Null((await Save(b1.Id, Btn("Bocina", new(clip.Id)))).Error);
        Assert.Equal("sound_not_available", (await Save(muted.Button.Id, Btn("Mudo", new(clip.Id)))).Error);

        // Un GIF sale como imagen; quitarlo borra la fila y el conteo
        Assert.Null((await Save(b1.Id, Btn("Bocina", new(gif.Id)))).Error);
        Assert.Equal("image", (await Play(b1.Id)).GetProperty("effect").GetProperty("fileType").GetString());
        Assert.Null((await Save(b1.Id, Btn("Bocina", new(0)))).Error);
        Assert.Null(await Row(b1.Id));
        await db.Entry(gif).ReloadAsync(); Assert.Equal(0, gif.AddsCount);
        Assert.Equal(JsonValueKind.Null, (await Play(b1.Id)).GetProperty("effect").ValueKind);
    }

    /// <summary>Hub falso: anota lo que se emite a cualquier grupo.</summary>
    public class Hub : DispatchProxy
    {
        public List<(string Method, object? Arg)> Calls = new();
        protected override object? Invoke(MethodInfo? m, object?[]? args)
        {
            if (m!.Name == "SendCoreAsync") { Calls.Add(((string)args![0]!, ((object?[])args[1]!).FirstOrDefault())); return Task.CompletedTask; }
            var proxy = (Hub)typeof(DispatchProxy).GetMethods().First(x => x.Name == "Create" && x.GetGenericArguments().Length == 2)
                .MakeGenericMethod(m.ReturnType, typeof(Hub)).Invoke(null, null)!;
            proxy.Calls = Calls;
            return proxy;
        }
    }
}
