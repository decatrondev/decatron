using System.Text.Json;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.SoundLibrary;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Decatron.Tests;

/// <summary>Biblioteca de sonidos F3.2: reglas del tablero y store sobre decatron_schema (revierte).</summary>
public class SoundBoardStoreTests
{
    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
    private static readonly DateTime T0 = new(2026, 12, 18, 23, 0, 0, DateTimeKind.Utc);

    private static ButtonInput Btn(string name, bool on = true, string? cmd = null, List<ButtonMediaInput>? media = null, List<ButtonRewardInput>? rewards = null)
        => new(name, on, "everyone", cmd, true, null, 30, 120, null, null, null, media, rewards);

    [Fact(DisplayName = "Biblioteca F3.2: reglas de botón, palabra de !sonido, topes por plan y duración")]
    public void Rules()
    {
        Assert.Null(SoundBoardRules.ButtonBlock(Btn("Risa")));
        Assert.Equal("name_required", SoundBoardRules.ButtonBlock(Btn("   ")));
        Assert.Equal("bad_role", SoundBoardRules.ButtonBlock(Btn("x") with { AllowedRole = "admins" }));
        Assert.Equal("bad_cooldown", SoundBoardRules.ButtonBlock(Btn("x") with { CooldownS = -1 }));
        Assert.Equal("bad_cooldown", SoundBoardRules.ButtonBlock(Btn("x") with { UserCooldownS = 86_401 }));
        Assert.Null(SoundBoardRules.ButtonBlock(Btn("x") with { CooldownS = 0, UserCooldownS = 0 })); // los migrados nacen en 0
        Assert.Equal("bad_limit", SoundBoardRules.ButtonBlock(Btn("x") with { PerStreamLimit = 0 }));
        Assert.Equal("bad_volume", SoundBoardRules.ButtonBlock(Btn("x") with { Volume = 101 }));
        Assert.Equal("bad_volume", SoundBoardRules.ButtonBlock(Btn("x", media: new() { new(1, 120) })));
        Assert.Equal("duplicate_media", SoundBoardRules.ButtonBlock(Btn("x", media: new() { new(1, 50), new(1, 60) })));
        Assert.Equal("bad_reward", SoundBoardRules.ButtonBlock(Btn("x", rewards: new() { new("youtube", "a", null) })));
        Assert.Equal("duplicate_reward", SoundBoardRules.ButtonBlock(Btn("x", rewards: new() { new("twitch", "a", null), new("twitch", "a", "b") })));
        Assert.Null(SoundBoardRules.ButtonBlock(Btn("x", rewards: new() { new("twitch", "a", null), new("kick", "a", null) })));
        Assert.Equal("bad_settings", SoundBoardRules.ButtonBlock(Btn("x") with { Settings = JsonDocument.Parse("[1]").RootElement }));
        Assert.Null(SoundBoardRules.ButtonBlock(Btn("x") with { Settings = JsonDocument.Parse("{\"visual\":\"none\"}").RootElement }));

        Assert.Equal("bocina_2", SoundBoardRules.CleanCommand("  !Bocina_2 "));
        Assert.Equal("risañ", SoundBoardRules.CleanCommand("risa ñ!?"));
        Assert.Null(SoundBoardRules.CleanCommand("!!"));
        Assert.Equal(40, SoundBoardRules.CleanCommand(new string('a', 60))!.Length);

        Assert.True(SoundBoardRules.CanEnableAnother(29, 30));
        Assert.False(SoundBoardRules.CanEnableAnother(30, 30));
        Assert.True(SoundBoardRules.CanEnableAnother(500, -1));
        Assert.False(SoundBoardRules.CanEnableAnother(SoundBoardRules.ButtonsPerProfileHardMax, -1));
        Assert.False(SoundBoardRules.CanAddProfile(3, 3));
        Assert.True(SoundBoardRules.CanAddProfile(40, -1));
        Assert.Equal(new[] { null, "short", "medium", "medium", "long" },
            new int?[] { null, 1999, 2000, 7000, 7001 }.Select(SoundBoardRules.DurationBucket).ToArray());

        // Topes confirmados (por perfil y perfiles por cuenta).
        Assert.Equal(new long[] { 30, 60, 100, 200, -1 }, new[] { "free", "supporter", "premium", "patrocinador", "fundador" }
            .Select(t => Decatron.Core.Helpers.TierResolver.DefaultSoundBoardButtonLimits[t]).ToArray());
        Assert.Equal(new long[] { 3, 5, 15, 40, -1 }, new[] { "free", "supporter", "premium", "patrocinador", "fundador" }
            .Select(t => Decatron.Core.Helpers.TierResolver.DefaultSoundBoardProfileLimits[t]).ToArray());
    }

    private static async Task<User> NewUser(DecatronDbContext db)
    {
        var name = "sbst" + Guid.NewGuid().ToString("N")[..12];
        var user = new User { Login = name, DisplayName = name, TwitchId = name, Email = "private@example.org", ProfileImageUrl = "",
            OfflineImageUrl = "", BroadcasterType = "", ViewCount = 0, Description = "", AccessToken = "", RefreshToken = "", TokenExpiration = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow, UniqueId = Guid.NewGuid().ToString("N") };
        db.Users.Add(user); await db.SaveChangesAsync(); return user;
    }

    private static SoundLibrarySound Sound(long? owner, string name, string visibility, string status = "active", bool adult = false,
        string tags = "[]", string moods = "[]", int? ms = 1500, int plays = 0, string origin = "user") => new()
    {
        Origin = origin, OwnerUserId = owner, FilePath = owner == null ? "/system-files/sounds/" + Guid.NewGuid().ToString("N") + ".mp3" : null,
        MediaType = "sound", Name = name, Visibility = visibility, Status = status, Adult = adult, Tags = tags, Moods = moods,
        DurationMs = ms, PlaysCount = plays, PublishedAt = visibility == "public" ? T0 : null, CreatedAt = T0, UpdatedAt = T0,
    };

    [Fact(DisplayName = "Biblioteca F3.2: perfiles, botones, recompensas por perfil, duplicar, favoritos y explorar sobre la base")]
    public async Task Flow()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        var me = await NewUser(db);
        var other = await NewUser(db);
        var tag = "sbst" + Guid.NewGuid().ToString("N")[..6]; // etiqueta única para que Explorar solo vea lo de esta prueba
        // Sonidos: los míos privados, uno público de otro, uno privado de otro, uno retirado y uno +18. Todos con MediaFileId null:
        // se usa FilePath (como los de Decatron) para no crear archivos de galería.
        var mine = Sound(null, "Mi risa", "private"); mine.OwnerUserId = me.Id;
        var pub = Sound(null, "Bocina", "public", tags: $"[\"{tag}\",\"fiesta\"]", moods: "[\"party\"]", ms: 5000, plays: 3); pub.OwnerUserId = other.Id;
        var priv = Sound(null, "Secreto", "private"); priv.OwnerUserId = other.Id;
        var gone = Sound(null, "Retirado", "public", status: "removed", tags: $"[\"{tag}\"]"); gone.OwnerUserId = other.Id;
        var adult = Sound(null, "Grosero", "public", adult: true, tags: $"[\"{tag}\"]", ms: 9000, plays: 10); adult.OwnerUserId = other.Id;
        var deca = Sound(null, "Campana " + tag, "public", origin: "decatron", ms: 800, plays: 1);
        db.SoundLibrarySounds.AddRange(mine, pub, priv, gone, adult, deca);
        db.SoundBoardChannels.Add(new SoundBoardChannel { ChannelOwnerId = me.Id, Enabled = true, CreatedAt = T0, UpdatedAt = T0 });
        await db.SaveChangesAsync();

        var free = await SoundBoardStore.LimitsAsync(db, me.Id);
        Assert.Equal((30L, 3L), (free.ButtonsPerProfile, free.Profiles));

        // Perfiles: el primero queda activo; tope de 3 en el plan gratis; no se borra el último.
        var (p1, e1) = await SoundBoardStore.CreateProfileAsync(db, me.Id, " Jugando ", free, T0);
        Assert.Null(e1);
        Assert.Equal("Jugando", p1!.Name);
        Assert.Equal(p1.Id, (await db.SoundBoardChannels.SingleAsync(x => x.ChannelOwnerId == me.Id)).ActiveBoardId);
        var p2 = (await SoundBoardStore.CreateProfileAsync(db, me.Id, "Charlando", free, T0)).Board!;
        var p3 = (await SoundBoardStore.CreateProfileAsync(db, me.Id, "Otro", free, T0)).Board!;
        Assert.Equal("profile_limit", (await SoundBoardStore.CreateProfileAsync(db, me.Id, "Cuarto", free, T0)).Error);
        Assert.Equal("name_required", await SoundBoardStore.RenameProfileAsync(db, me.Id, p3.Id, "  ", T0));
        Assert.Equal("not_found", await SoundBoardStore.ActivateProfileAsync(db, other.Id, p3.Id, T0)); // perfil ajeno

        // Botones: sonidos que puedo usar (míos, públicos, de Decatron); no los privados ajenos ni los retirados.
        var b1 = await SoundBoardStore.SaveButtonAsync(db, me.Id, p1.Id, null, Btn("Risa", cmd: "!Risa", media: new() { new(mine.Id, 80), new(pub.Id, 50) },
            rewards: new() { new("twitch", "rw1", "Reírse") }), free, T0);
        Assert.Null(b1.Error);
        Assert.Equal("risa", b1.Button!.Command);
        Assert.Equal("sound_not_available", (await SoundBoardStore.SaveButtonAsync(db, me.Id, p1.Id, null, Btn("X", media: new() { new(priv.Id, 80) }), free, T0)).Error);
        Assert.Equal("sound_not_available", (await SoundBoardStore.SaveButtonAsync(db, me.Id, p1.Id, null, Btn("X", media: new() { new(gone.Id, 80) }), free, T0)).Error);
        Assert.Null((await SoundBoardStore.SaveButtonAsync(db, me.Id, p1.Id, null, Btn("Campana", media: new() { new(deca.Id, 80) }), free, T0)).Error);

        // Palabra y recompensa: no se repiten en el mismo perfil, sí en otro perfil (suena el del activo).
        Assert.Equal("command_taken", (await SoundBoardStore.SaveButtonAsync(db, me.Id, p1.Id, null, Btn("Otra", cmd: "risa"), free, T0)).Error);
        Assert.Equal("reward_taken", (await SoundBoardStore.SaveButtonAsync(db, me.Id, p1.Id, null, Btn("Otra", rewards: new() { new("twitch", "rw1", null) }), free, T0)).Error);
        Assert.Null((await SoundBoardStore.SaveButtonAsync(db, me.Id, p1.Id, null, Btn("Otra Kick", rewards: new() { new("kick", "rw1", null) }), free, T0)).Error);
        var b2 = await SoundBoardStore.SaveButtonAsync(db, me.Id, p2.Id, null, Btn("Risa charla", cmd: "risa", media: new() { new(pub.Id, 70) },
            rewards: new() { new("twitch", "rw1", "Reírse") }), free, T0);
        Assert.Null(b2.Error);
        Assert.Equal(p2.Id, (await db.SoundBoardButtonRewards.SingleAsync(r => r.ButtonId == b2.Button!.Id)).BoardId);

        // Editar: conserva un sonido que el autor hizo privado después (decisión 4), pero no deja agregar uno privado nuevo.
        pub.Visibility = "private"; await db.SaveChangesAsync();
        Assert.Null((await SoundBoardStore.SaveButtonAsync(db, me.Id, p1.Id, b1.Button!.Id, Btn("Risa", cmd: "risa", media: new() { new(mine.Id, 90), new(pub.Id, 40) }), free, T0)).Error);
        Assert.Equal(new short[] { 90, 40 }, await db.SoundBoardButtonMedia.Where(m => m.ButtonId == b1.Button.Id).OrderBy(m => m.SortOrder).Select(m => m.Volume).ToArrayAsync());
        Assert.Single(await db.SoundBoardButtonRewards.Where(r => r.ButtonId == b1.Button.Id).ToListAsync()); // rewards null: no se tocan
        pub.Visibility = "public"; await db.SaveChangesAsync();

        // En cuántos tableros está: «Bocina» está en dos perfiles de la misma cuenta → 1.
        await db.Entry(pub).ReloadAsync();
        Assert.Equal(1, pub.AddsCount);

        // Tope de 30 encendidos POR PERFIL: el 31.º encendido no; apagado sí; en otro perfil sí.
        var enabledNow = await db.SoundBoardButtons.CountAsync(b => b.BoardId == p1.Id && b.Enabled);
        for (var i = enabledNow; i < 30; i++)
            Assert.Null((await SoundBoardStore.SaveButtonAsync(db, me.Id, p1.Id, null, Btn("Relleno " + i), free, T0)).Error);
        Assert.Equal("button_limit", (await SoundBoardStore.SaveButtonAsync(db, me.Id, p1.Id, null, Btn("El 31"), free, T0)).Error);
        var off = await SoundBoardStore.SaveButtonAsync(db, me.Id, p1.Id, null, Btn("Apagado", on: false), free, T0);
        Assert.Null(off.Error);
        Assert.Equal("button_limit", (await SoundBoardStore.SaveButtonAsync(db, me.Id, p1.Id, off.Button!.Id, Btn("Apagado", on: true), free, T0)).Error);
        Assert.Null((await SoundBoardStore.SaveButtonAsync(db, me.Id, p3.Id, null, Btn("En otro perfil"), free, T0)).Error);

        // Duplicar a un perfil lleno: nace apagado, sin recompensas; la palabra solo si está libre.
        var dup = await SoundBoardStore.DuplicateButtonAsync(db, me.Id, b2.Button!.Id, p1.Id, free, T0);
        Assert.Null(dup.Error);
        Assert.Equal((false, (string?)null), (dup.Button!.Enabled, dup.Button.Command)); // «risa» ya existe en p1
        Assert.Empty(await db.SoundBoardButtonRewards.Where(r => r.ButtonId == dup.Button.Id).ToListAsync());
        Assert.Single(await db.SoundBoardButtonMedia.Where(m => m.ButtonId == dup.Button.Id).ToListAsync());

        // Agregar desde la biblioteca a varios perfiles a la vez: p1 lleno → tope; p2 y p3 sí.
        var add = await SoundBoardStore.AddSoundToProfilesAsync(db, me.Id, deca.Id, new[] { p1.Id, p2.Id, p3.Id }, free, T0);
        Assert.Equal(("button_limit", "ok", "ok"), (add[p1.Id], add[p2.Id], add[p3.Id]));
        var added = await db.SoundBoardButtons.FirstAsync(b => b.BoardId == p2.Id && b.Name == deca.Name);
        Assert.Equal((30, 120), (added.CooldownS, added.UserCooldownS));

        // Reordenar.
        var ids = await db.SoundBoardButtons.Where(b => b.BoardId == p2.Id).OrderBy(b => b.SortOrder).Select(b => b.Id).ToListAsync();
        ids.Reverse();
        Assert.Null(await SoundBoardStore.ReorderAsync(db, me.Id, p2.Id, ids, T0));
        Assert.Equal(ids, await db.SoundBoardButtons.Where(b => b.BoardId == p2.Id).OrderBy(b => b.SortOrder).Select(b => b.Id).ToListAsync());

        // Borrar el perfil activo: pasa a activo otro y se recuentan los usos de sus sonidos.
        Assert.Null(await SoundBoardStore.DeleteProfileAsync(db, me.Id, p1.Id));
        Assert.Equal(p2.Id, (await db.SoundBoardChannels.SingleAsync(x => x.ChannelOwnerId == me.Id)).ActiveBoardId);
        await db.Entry(mine).ReloadAsync();
        Assert.Equal(0, mine.AddsCount); // solo estaba en p1
        Assert.Null(await SoundBoardStore.DeleteProfileAsync(db, me.Id, p3.Id));
        Assert.Equal("last_profile", await SoundBoardStore.DeleteProfileAsync(db, me.Id, p2.Id));

        // Favoritos: públicos sí, privados ajenos no; el contador se mantiene.
        Assert.Null(await SoundBoardStore.SetFavoriteAsync(db, me.Id, pub.Id, true, T0));
        Assert.Null(await SoundBoardStore.SetFavoriteAsync(db, me.Id, pub.Id, true, T0)); // dos veces no duplica
        Assert.Equal("not_found", await SoundBoardStore.SetFavoriteAsync(db, me.Id, priv.Id, true, T0));
        await db.Entry(pub).ReloadAsync();
        Assert.Equal(1, pub.FavoritesCount);
        Assert.Null(await SoundBoardStore.SetFavoriteAsync(db, me.Id, pub.Id, false, T0));
        await db.Entry(pub).ReloadAsync();
        Assert.Equal(0, pub.FavoritesCount);

        // Explorar: solo públicos activos, +18 oculto salvo que se active, filtros y orden.
        async Task<string[]> Explore(ExploreFilter f, bool showAdult = false)
            => await SoundBoardStore.ExploreQuery(db, f, showAdult, T0.AddDays(-7)).Ordered.Select(s => s.Name).ToArrayAsync();
        // Busca en etiquetas («Bocina») y en el nombre («Campana …»); el retirado y el privado no salen.
        Assert.Equal(new[] { "Bocina", "Campana " + tag }, await Explore(new(tag, null, null, null, null, "popular")));
        Assert.Equal(new[] { "Grosero", "Bocina", "Campana " + tag }, await Explore(new(tag, null, null, null, null, "popular"), showAdult: true));
        Assert.Equal(new[] { "Campana " + tag }, await Explore(new(tag.ToUpperInvariant(), null, null, null, "short", "popular"))); // por nombre, sin mayúsculas
        Assert.Equal(new[] { "Bocina" }, await Explore(new(tag, null, "party", null, null, null)));
        Assert.Empty(await Explore(new(tag, null, "sad", null, null, null)));
        Assert.Equal(new[] { "Bocina" }, await Explore(new(tag, null, null, "sound", "medium", "new")));
        Assert.Equal(new[] { "Grosero" }, await Explore(new(tag, null, null, null, "long", null), showAdult: true));
        Assert.Empty(await Explore(new(tag + "%", null, null, null, null, null))); // el % no es comodín
        // Tendencia: lo usado en la semana va primero aunque tenga menos usos totales.
        db.SoundBoardPlays.Add(new SoundBoardPlay { ChannelOwnerId = me.Id, SoundId = deca.Id, ButtonName = "x", Platform = "twitch", Via = "test", Status = "played", CreatedAt = T0 });
        await db.SaveChangesAsync();
        Assert.Equal(new[] { "Campana " + tag, "Bocina" }, (await Explore(new(null, null, null, null, null, "trending"))).Where(n => n.Contains(tag) || n == "Bocina").Take(2).ToArray());

        // F4.5b — Populares entre suscriptores / seguidores (usos de la semana por rol; el canal y lo que no se sabe no cuentan).
        void Play(long soundId, string? role, bool? exact) => db.SoundBoardPlays.Add(new SoundBoardPlay { ChannelOwnerId = me.Id, SoundId = soundId,
            ButtonName = "x", Platform = "twitch", Via = "test", Status = "played", ViewerRole = role, ViewerRoleExact = exact, CreatedAt = T0 });
        Play(pub.Id, "sub", true); Play(pub.Id, "sub", false);        // Bocina: 2 suscriptores (uno «al menos»)
        Play(deca.Id, "vip", true); Play(deca.Id, "mod", true); Play(deca.Id, "vip", false); // Campana: 3 de arriba, ningún suscriptor exacto
        Play(deca.Id, "owner", true); Play(deca.Id, null, null); Play(deca.Id, "follower", true);
        db.SoundBoardPlays.Add(new SoundBoardPlay { ChannelOwnerId = me.Id, SoundId = pub.Id, ButtonName = "x", Platform = "twitch", Via = "test",
            Status = "skipped", ViewerRole = "sub", ViewerRoleExact = true, CreatedAt = T0 }); // no sonó: no cuenta
        await db.SaveChangesAsync();
        var mine2 = new[] { "Bocina", "Campana " + tag };
        string[] Two(string[] all) => all.Where(mine2.Contains).ToArray();
        Assert.Equal(new[] { "Campana " + tag, "Bocina" }, Two(await Explore(new(tag, null, null, null, null, "subs"))));            // ese rol y arriba: 3 contra 2
        Assert.Equal(new[] { "Bocina", "Campana " + tag }, Two(await Explore(new(tag, null, null, null, null, "subs", BoardExploreSettings.Only)))); // solo: 1 contra 0
        Assert.Equal(new[] { "Campana " + tag, "Bocina" }, Two(await Explore(new(tag, null, null, null, null, "followers"))));       // 4 contra 2
        var recentQ = db.SoundBoardPlays.Where(p => p.ChannelOwnerId == me.Id && p.CreatedAt >= T0.AddDays(-7) && p.Status == "played");
        Assert.Equal(5, await SoundBoardStore.RolePlays(recentQ, "sub", BoardExploreSettings.AndUp).CountAsync());
        Assert.Equal(1, await SoundBoardStore.RolePlays(recentQ, "sub", BoardExploreSettings.Only).CountAsync());
        Assert.Equal(6, await SoundBoardStore.RolePlays(recentQ, "follower", BoardExploreSettings.AndUp).CountAsync());
        Assert.Equal(1, await SoundBoardStore.RolePlays(recentQ, "follower", BoardExploreSettings.Only).CountAsync());

        await tx.RollbackAsync();
    }
}
