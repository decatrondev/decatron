using System.Security.Claims;
using System.Text.Json;
using Decatron.Core.Interfaces;
using Decatron.Data;
using Decatron.Discord;
using Decatron.Discord.Models;
using Decatron.Services.DiscordServer;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Decatron.Tests;

/// <summary>Pasar el borrador a Discord: contra un Discord en memoria con sus reglas de jerarquía, límites y posiciones.</summary>
public class DiscordServerApplyTests
{
    private const string G = "900";
    private static DesignOverwrite Ow(string target, string allow, string deny) => new() { Target = target, Allow = allow, Deny = deny };
    private static ServerDesign Edit(ServerDesign d, Action<ServerDesign> change) { d = ServerDesign.Parse(d.ToJson()); change(d); return d; }
    private static DesignChannel Channel(ServerDesign d, string key) => d.Categories.SelectMany(c => c.Channels).Single(c => c.Key == key);
    private static DesignCategory Cat(ServerDesign d, string key) => d.Categories.Single(c => c.Key == key);
    private static DesignRole Role(ServerDesign d, string key) => d.Roles.Single(r => r.Key == key);

    private static (ServerDesignApplier Applier, ApplyState State) Prepare(FakeDiscord discord, ServerDesign was, ServerDesign design, ApplyState? state = null)
    {
        state ??= new ApplyState { Steps = ServerDesignPlan.Steps(was, design), Locked = discord.Locked.ToList() };
        return (new ServerDesignApplier(discord, discord, G, "Decatron: Prueba ñ", DateTime.UtcNow, was, design, state, () => { discord.Saved = state.ToJson(); return Task.CompletedTask; }, _ => Task.CompletedTask), state);
    }

    private static ServerDesign BigChange(ServerDesign d) => Edit(d, x =>
    {
        x.Roles.Insert(2, new DesignRole { Key = "nrole1", Name = "Equipo", Color = "#00ff00", Permissions = "1024", Hoist = true });
        Role(x, "10").Name = "Comunidad";
        Cat(x, "100").Overwrites = new() { Ow(G, "0", "1024"), Ow("nrole1", "1024", "0") }; // los canales sincronizados deben cambiar con ella
        x.Categories.Insert(1, new DesignCategory { Key = "ncat1", Name = "NUEVA", Overwrites = { Ow("nrole1", "1024", "0") } });
        var moved = Channel(x, "103");
        Cat(x, "loose").Channels.Remove(moved);
        moved.Topic = "Nuevo tema"; moved.Sync = true; moved.Overwrites = new();
        x.Categories[1].Channels.AddRange(new[] { new DesignChannel { Key = "nchan1", Name = "Sala Nueva", Type = 0, Sync = true, Slowmode = 10 }, moved, new DesignChannel { Key = "nchan2", Name = "voz", Type = 2, Sync = true } });
    });

    [Fact]
    public async Task AppliesEverythingAndLeavesTheServerAsDesigned()
    {
        var discord = new FakeDiscord();
        var was = discord.Design();
        var design = BigChange(was);
        var (applier, state) = Prepare(discord, was, design);
        Assert.Contains(state.Steps, s => s.Key == "101" && s.Fields.SequenceEqual(new[] { "inherits" }));
        await applier.RunAsync(default);
        var (live, next) = await applier.FinishAsync();
        Assert.All(state.Steps, s => Assert.Equal(("ok", (string?)null), (s.Status, s.Error)));
        Assert.Empty(state.Left);
        Assert.Equal(live.ToJson(), next.ToJson());
        Assert.Equal(new[] { "loose", state.Ids["ncat1"], "100", "110" }, live.Categories.Select(c => c.Key));
        Assert.Equal(new[] { "sala-nueva", "suelto", "voz" }, live.Categories[1].Channels.Select(c => c.Name));
        Assert.True(Channel(live, "101").Sync);
        Assert.Equal(new[] { "50", "40", state.Ids["nrole1"], "20", "10", G }, live.Roles.Select(r => r.Key));
        Assert.Equal("Decatron: Prueba ñ", discord.LastReason);

        Assert.Empty(ServerDesignPlan.Steps(was, was));
        Assert.Equal(new[] { "channel_opened" }, ServerDesignPlan.Warnings(was, Edit(was, x => Cat(x, "100").Overwrites.Clear())).Select(w => w.Code).Distinct());
        Assert.Equal(new[] { "role_admin", "everyone_power" }, ServerDesignPlan.Warnings(was, Edit(was, x => { Role(x, "10").Permissions = "8"; x.Roles[^1].Permissions = "1028"; })).Select(w => w.Code));
    }

    [Fact]
    public async Task ResumesAfterARestartWithoutDuplicating()
    {
        for (var crash = 1; crash <= 14; crash++) foreach (var lost in new[] { false, true }) // lost: Discord lo hizo, pero la respuesta no llegó a guardarse
        {
            var discord = new FakeDiscord();
            var was = discord.Design();
            var design = BigChange(was);
            var (applier, state) = Prepare(discord, was, design);
            (discord.CrashAt, discord.CrashAfter) = (crash, lost);
            try { await applier.RunAsync(default); } catch (InvalidOperationException) { /* el proceso «muere» aquí */ }
            discord.CrashAt = 0;
            (applier, state) = Prepare(discord, was, design, ApplyState.Parse(discord.Saved)); // lo único que queda es lo guardado
            await applier.RunAsync(default);
            await applier.FinishAsync();
            Assert.All(state.Steps, s => Assert.Equal("ok", s.Status));
            Assert.Empty(state.Left);
            Assert.Equal((4 + 1 + 2 + 1, 5 + 1), (discord.Channels.Count, discord.Roles.Count));
        }
    }

    [Fact]
    public async Task ANetworkCutDoesNotCreateTwice()
    {
        var discord = new FakeDiscord { Lose = 2 }; // crea, pero se pierde la respuesta
        var was = discord.Design();
        var (applier, state) = Prepare(discord, was, BigChange(was));
        await applier.RunAsync(default);
        await applier.FinishAsync();
        Assert.Empty(state.Left);
        Assert.Equal(8, discord.Channels.Count);
    }

    [Fact]
    public async Task WhatFailsStaysInTheDraftAndCanBeRetried()
    {
        var discord = new FakeDiscord();
        var was = discord.Design();
        var design = BigChange(was);
        discord.Refuse = (what, body) => what == "channel.create" && body.Contains("NUEVA") ? new DiscordApiException(400, 50035, "no") : null;
        var (applier, state) = Prepare(discord, was, design);
        await applier.RunAsync(default);
        var (live, next) = await applier.FinishAsync();
        Assert.Equal("rejected", state.Steps.Single(s => s.Kind == "category" && s.Op == "create").Error);
        Assert.Equal(3, state.Steps.Count(s => s.Error == "category_missing"));
        Assert.Null(ServerDesignRules.Validate(live, next, discord.Locked));
        Assert.Contains(next.Categories, c => c.Key == "ncat1" && c.Channels.Count == 3);
        Assert.NotEmpty(state.Left);

        discord.Refuse = null;
        (applier, state) = Prepare(discord, live, next);
        Assert.DoesNotContain(state.Steps, s => s.Kind == "role"); // lo ya hecho no se repite
        await applier.RunAsync(default);
        await applier.FinishAsync();
        Assert.Empty(state.Left);

        // Topes largos de Discord: el de un canal no frena a los demás; el de crear roles solo frena a otros roles nuevos.
        design = Edit(design, d => d.Roles.Insert(3, new DesignRole { Key = "nrole2", Name = "Otro" }));
        discord = new FakeDiscord { Refuse = (what, body) => what == "role.create" || body.Contains("Nuevo tema") ? new DiscordApiException(429, 0, "mucho") : null };
        (applier, state) = Prepare(discord, was, design);
        await applier.RunAsync(default);
        Assert.Equal(new[] { "nrole1:failed", "nrole2:skipped", "103:failed" }, state.Steps.Where(s => s.Error == "wait").Select(s => $"{s.Key}:{s.Status}"));
        Assert.All(state.Steps.Where(s => s.Error != "wait"), s => Assert.Equal("ok", s.Status));
        (live, next) = await applier.FinishAsync();
        Assert.Null(ServerDesignRules.Validate(live, next, discord.Locked));
        Assert.Equal(new[] { "nrole1", "nrole2" }, next.Roles.Where(r => r.Id == null).Select(r => r.Key));
    }

    [Fact]
    public void BringsChangesFromDiscordAndReportsClashes()
    {
        var was = new FakeDiscord().Design();
        var mine = Edit(was, d => { Role(d, "10").Name = "Mío"; Channel(d, "101").Topic = "Mío"; Cat(d, "100").Channels.Add(new DesignChannel { Key = "nchan1", Name = "nuevo", Sync = true }); });
        var other = new FakeDiscord();
        other.Roles["10"] = other.Roles["10"] with { Name = "Suyo", Color = 255 };
        other.Channels["102"] = other.Channels["102"] with { Name = "voz-2" };
        other.Channels["120"] = new("120", "de-otro", 0, "100", 9, null, false);
        var live = other.Design();

        var r = ServerDesignMerge.Run(was, mine, live, other.Locked);
        Assert.Equal(new MergeConflict("role", "10", "Suyo", "name", "Mío", "Suyo"), Assert.Single(r.Conflicts));
        Assert.Equal(("Mío", "#0000ff"), (Role(r.Design, "10").Name, Role(r.Design, "10").Color));
        Assert.Equal(("Mío", "voz-2"), (Channel(r.Design, "101").Topic, Channel(r.Design, "102").Name));
        Assert.Equal(new[] { "101", "nchan1", "120", "102" }.Order(), Cat(r.Design, "100").Channels.Select(c => c.Key).Order());
        Assert.Null(ServerDesignRules.Validate(live, r.Design, other.Locked));
        Assert.Equal("Suyo", Role(ServerDesignMerge.Run(was, mine, live, other.Locked, new HashSet<string> { "10:name" }).Design, "10").Name);

        // Borran en Discord la categoría y un rol que el borrador usa: lo nuevo queda suelto, con los permisos que tenía.
        other.Channels.Remove("100"); other.Roles.Remove("10");
        foreach (var id in new[] { "101", "102", "120" }) other.Channels[id] = other.Channels[id] with { ParentId = null };
        live = other.Design();
        r = ServerDesignMerge.Run(was, mine, live, other.Locked);
        Assert.Equal(new[] { "category", "role" }, r.Gone.Select(g => g.Kind).Order());
        Assert.Contains(Cat(r.Design, "loose").Channels, c => c.Key == "nchan1" && !c.Sync && c.Overwrites.Count > 0);
        Assert.Null(ServerDesignRules.Validate(live, r.Design, other.Locked));
    }

    private static ServerDesign Deletions(ServerDesign d) => Edit(d, x =>
    {
        Cat(x, "100").Delete = Channel(x, "102").Delete = Role(x, "10").Delete = true;
        Channel(x, "101").Topic = "Otro tema";
        x.Categories.Add(new DesignCategory { Key = "ncat1", Name = "NUEVA", Overwrites = { Ow("10", "1024", "0") } });
    });

    [Fact]
    public async Task DeletesWhatIsMarkedAtTheVeryEnd()
    {
        var discord = new FakeDiscord();
        var was = discord.Design();
        var (applier, state) = Prepare(discord, was, Deletions(was));
        Assert.Equal(new[] { "channel:102", "category:100", "role:10" }, state.Steps.SkipWhile(s => s.Op != "delete").Select(s => $"{s.Kind}:{s.Key}"));
        await applier.RunAsync(default);
        var (live, _) = await applier.FinishAsync();
        Assert.All(state.Steps, s => Assert.Equal("ok", s.Status));
        Assert.Empty(state.Left);
        Assert.Equal(new[] { "101", "103" }, Cat(live, "loose").Channels.Select(c => c.Key).Order());
        Assert.Contains(Channel(live, "101").Overwrites, o => o.Target == G && o.Deny == "1024"); // era privado por su categoría y lo sigue siendo
        Assert.DoesNotContain(live.Roles, r => r.Key == "10");
    }

    [Fact]
    public async Task DeletesNothingIfSomethingElseFailed()
    {
        var discord = new FakeDiscord { Refuse = (_, body) => body.Contains("Otro tema") ? new DiscordApiException(400, 50035, "no") : null };
        var was = discord.Design();
        var (applier, state) = Prepare(discord, was, Deletions(was));
        await applier.RunAsync(default);
        var (live, next) = await applier.FinishAsync();
        Assert.Equal(3, state.Steps.Count(s => s is { Op: "delete", Status: "skipped", Error: "kept" }));
        Assert.True(discord.Channels.ContainsKey("100") && discord.Channels.ContainsKey("102") && discord.Roles.ContainsKey("10"));
        Assert.True(Cat(next, "100").Delete && Channel(next, "102").Delete && Role(next, "10").Delete); // sigue marcado para otro intento
        discord.Refuse = (what, _) => what == "channel.delete" ? new DiscordApiException(403, 50013, "no") : null;
        (applier, state) = Prepare(discord, live, next);
        await applier.RunAsync(default);
        Assert.Equal(new[] { "no_permission", "kept", "kept" }, state.Steps.Where(s => s.Op == "delete").Select(s => s.Error)); // el primer borrado que falla para los demás
        Assert.True(discord.Roles.ContainsKey("10"));
    }

    [Fact]
    public async Task DeletionsSurviveARestartAndWhatIsAlreadyGone()
    {
        for (var crash = 1; crash <= 8; crash++) foreach (var lost in new[] { false, true })
        {
            var discord = new FakeDiscord();
            var was = discord.Design();
            var (applier, state) = Prepare(discord, was, Deletions(was));
            (discord.CrashAt, discord.CrashAfter) = (crash, lost);
            try { await applier.RunAsync(default); } catch (InvalidOperationException) { /* el proceso «muere» aquí */ }
            discord.CrashAt = 0;
            (applier, state) = Prepare(discord, was, Deletions(was), ApplyState.Parse(discord.Saved));
            await applier.RunAsync(default);
            await applier.FinishAsync();
            Assert.All(state.Steps, s => Assert.Equal("ok", s.Status));
            Assert.Empty(state.Left);
        }
    }

    [Fact]
    public void OnlyMarksWhatCanBeDeleted()
    {
        var was = new FakeDiscord().Design();
        string? Check(Action<ServerDesign> change) => ServerDesignRules.Validate(was, Edit(was, change), new HashSet<string> { "40", "50" }, new HashSet<string> { "103" })?.Code;
        Assert.Null(Check(d => { Role(d, "10").Delete = Channel(d, "101").Delete = Cat(d, "100").Delete = true; }));
        foreach (var role in new[] { G, "20", "40", "50" }) Assert.Equal("cannot_delete", Check(d => Role(d, role).Delete = true));
        Assert.Equal("cannot_delete", Check(d => Channel(d, "103").Delete = true));
        Assert.Equal("cannot_delete", Check(d => Cat(d, "loose").Delete = true));
        Assert.Equal("cannot_delete", Check(d => Cat(d, "100").Channels.Add(new DesignChannel { Key = "nchan1", Name = "x", Sync = true, Delete = true })));
        Assert.Equal("missing_item", Check(d => Cat(d, "100").Channels.RemoveAt(0))); // quitarlo del borrador nunca equivale a borrarlo

        // Una categoría llena sigue llena hasta el final, aunque se marque uno de sus canales o se lleve antes a otra.
        void Fill(ServerDesign d) { while (Cat(d, "100").Channels.Count < 50) Cat(d, "100").Channels.Insert(0, new DesignChannel { Key = $"nfill{Cat(d, "100").Channels.Count}", Name = "x", Sync = true }); }
        Assert.Null(Check(d => { Channel(d, "102").Delete = true; Fill(d); }));
        Assert.Equal("category_full", Check(d => { var c = Channel(d, "102"); c.Delete = true; Cat(d, "100").Channels.Remove(c); Cat(d, "110").Channels.Add(c); Fill(d); }));
    }

    [Fact]
    public void MarksSurviveBringingChangesFromDiscord()
    {
        var was = new FakeDiscord().Design();
        var mine = Edit(was, d => { Role(d, "10").Name = "Mío"; Role(d, "10").Delete = Cat(d, "100").Delete = Channel(d, "102").Delete = Channel(d, "103").Delete = true; });
        var other = new FakeDiscord();
        other.Roles["10"] = other.Roles["10"] with { Name = "Suyo" };
        other.Channels.Remove("103");
        var r = ServerDesignMerge.Run(was, mine, other.Design(), other.Locked);
        Assert.Empty(r.Conflicts); // da igual cómo se llame lo que se va a borrar
        Assert.Empty(r.Gone);
        Assert.True(Role(r.Design, "10") is { Name: "Suyo", Delete: true } && Cat(r.Design, "100").Delete && Channel(r.Design, "102").Delete);
        Assert.False(Role(ServerDesignMerge.Run(was, mine, other.Design(), new HashSet<string> { "10", "40", "50" }).Design, "10").Delete); // dejó de estar a su alcance

        // Un canal que iba a heredar de una categoría borrada en Discord no se abre a todo el mundo.
        mine = Edit(was, d => { var c = Channel(d, "103"); Cat(d, "loose").Channels.Remove(c); c.Sync = true; Cat(d, "100").Channels.Add(c); });
        other = new FakeDiscord();
        other.Channels.Remove("100");
        foreach (var id in new[] { "101", "102" }) other.Channels[id] = other.Channels[id] with { ParentId = null };
        Assert.Contains(Channel(ServerDesignMerge.Run(was, mine, other.Design(), other.Locked).Design, "103").Overwrites, o => o.Target == G && o.Deny == "1024");
    }

    [Fact]
    public async Task RandomDesignsAlwaysEndUpOnDiscord()
    {
        for (var seed = 0; seed < 400; seed++)
        {
            var rnd = new Random(seed);
            var discord = new FakeDiscord();
            var was = discord.Design();
            var mine = Mutate(was, rnd, "a");
            Assert.True(ServerDesignRules.Validate(was, mine, discord.Locked) is null, $"semilla {seed}");
            if (seed % 2 == 1) // a la vez, otra persona cambia el servidor
            {
                var (o, s) = Prepare(discord, was, Mutate(was, rnd, "b"));
                await o.RunAsync(default); await o.FinishAsync();
                Assert.True(s.Left.Count == 0, $"semilla {seed} otra persona: {s.ToJson()}");
            }
            var live = discord.Design();
            var design = ServerDesignMerge.Run(was, mine, live, discord.Locked).Design;
            var error = ServerDesignRules.Validate(live, design, discord.Locked);
            Assert.True(error is null, $"semilla {seed}: {error}");
            var same = ServerDesignMerge.Run(live, design, live, discord.Locked).Design.ToJson();
            Assert.True(design.ToJson() == same, $"semilla {seed}\n{live.ToJson()}\n{design.ToJson()}\n{same}"); // traer cambios cuando no los hay no toca nada
            var (applier, state) = Prepare(discord, live, design);
            await applier.RunAsync(default);
            await applier.FinishAsync();
            Assert.True(state.Left.Count == 0 && state.Steps.All(x => x.Status == "ok"), $"semilla {seed}: {state.ToJson()}");
            var (want, got) = (Expected(ServerDesignApplier.WithIds(design, state.Ids)), Expected(discord.Design()));
            Assert.True(want == got, $"semilla {seed} FINAL\n{want}\n{got}");
        }
    }

    /// <summary>Cómo debe quedar el servidor: sin lo marcado y con los canales de una categoría borrada sueltos, conservando sus permisos.</summary>
    private static string Expected(ServerDesign from) => Edit(from, d =>
    {
        var gone = d.Roles.Where(r => r.Delete).Select(r => r.Key).ToHashSet();
        foreach (var c in d.Categories)
        {
            c.Channels.RemoveAll(x => x.Delete);
            foreach (var x in c.Channels) { x.Overwrites = ServerDesignPlan.Effective(c, x).Where(o => !gone.Contains(o.Target)).ToList(); x.Sync = false; }
            c.Overwrites.RemoveAll(o => gone.Contains(o.Target));
        }
        foreach (var c in d.Categories.Where(c => c.Delete)) d.Categories[0].Channels.AddRange(c.Channels);
        d.Categories.RemoveAll(c => c.Delete);
        d.Roles.RemoveAll(r => r.Delete);
        d.Categories[0].Channels.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key)); // los que quedan sueltos conservan la posición que tuvieran
    }).ToJson();

    private static ServerDesign Mutate(ServerDesign from, Random rnd, string who) => Edit(from, d =>
    {
        var n = 0;
        string New() => $"n{who}key{n++}";
        List<DesignOverwrite> Perms() => d.Roles.Where(_ => rnd.Next(3) == 0).Select(r => rnd.Next(2) == 0 ? Ow(r.Key, "1024", "0") : Ow(r.Key, "0", "3072")).ToList();
        for (var i = rnd.Next(1, 9); i > 0; i--)
        {
            var cat = d.Categories[rnd.Next(d.Categories.Count)];
            var all = d.Categories.SelectMany(c => c.Channels).ToList();
            var ch = all[rnd.Next(all.Count)];
            switch (rnd.Next(12))
            {
                case 0: d.Roles.Insert(rnd.Next(2, d.Roles.Count), new DesignRole { Key = New(), Name = $"rol {who}{n}", Permissions = "1024", Color = rnd.Next(2) == 0 ? "#123456" : null }); break;
                case 1: var r = d.Roles[rnd.Next(2, d.Roles.Count - 1)]; d.Roles.Remove(r); d.Roles.Insert(rnd.Next(2, d.Roles.Count), r); break;
                case 2: Role(d, "10").Permissions = rnd.Next(1, 4).ToString(); break;
                case 3: d.Categories.Insert(rnd.Next(1, d.Categories.Count + 1), new DesignCategory { Key = New(), Name = $"CAT {who}{n}", Overwrites = Perms() }); break;
                case 4: if (cat.Key != "loose") cat.Overwrites = Perms(); break;
                case 5: var type = rnd.Next(2) * 2; cat.Channels.Insert(type == 0 ? 0 : cat.Channels.Count, new DesignChannel { Key = New(), Name = $"canal-{who}{n}", Type = type, Sync = cat.Key != "loose" && rnd.Next(2) == 0 }); break;
                case 6:
                    var old = d.Categories.Single(c => c.Channels.Contains(ch));
                    old.Channels.Remove(ch);
                    if (cat.Key == "loose" && ch.Sync) { ch.Sync = false; ch.Overwrites = old.Overwrites; }
                    cat.Channels.Insert(rnd.Next(cat.Channels.Count + 1), ch);
                    cat.Channels = cat.Channels.OrderBy(x => x.Type == 2).ToList();
                    break;
                case 7: ch.Name = $"nombre-{who}{n++}"; ch.Slowmode = rnd.Next(3) * 5; break;
                case 8: ch.Sync = false; ch.Overwrites = Perms(); break;
                case 9: ch.Delete = ch.Id != null; break;
                case 10: cat.Delete = cat.Id != null; break;
                case 11: Role(d, "10").Delete = true; break;
            }
        }
        // Un canal con los mismos permisos que su categoría ES un canal sincronizado: Discord no distingue.
        foreach (var c in d.Categories.Where(c => c.Key != "loose")) foreach (var x in c.Channels.Where(x => ServerDesignMerge.Text(x.Overwrites) == ServerDesignMerge.Text(c.Overwrites))) { x.Sync = true; x.Overwrites = new(); }
        foreach (var o in d.Categories.SelectMany(c => c.Channels.Select(x => x.Overwrites).Append(c.Overwrites))) o.Sort((a, b) => string.CompareOrdinal(a.Target, b.Target));
    });

    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");

    [Fact(DisplayName = "Aplicar en la base: revisar, bloquear el borrador, historial, traer cambios y perder el acceso")]
    public async Task ApplyInDatabase()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        var discord = new FakeDiscord();
        var queue = new DiscordApplyQueue();
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "1") }, "test")) };
        http.Features.Set<Microsoft.AspNetCore.Http.Features.ISessionFeature>(new SessionFeature { Session = new NoSession() });
        var granted = new GuildAccessResult(null, null, new GuildPerson("1", true, ulong.MaxValue, int.MaxValue), true);
        http.Items[RequireGuildManagerAttribute.ItemKey] = granted;
        var context = new ControllerContext { HttpContext = http };
        var draft = new DiscordServerDraftController(discord, db) { ControllerContext = context };
        var api = new DiscordServerApplyController(discord, db, queue) { ControllerContext = context };
        static T Read<T>(IActionResult r, string name) => (T)((ObjectResult)r).Value!.GetType().GetProperty(name)?.GetValue(((ObjectResult)r).Value)! ?? throw new InvalidOperationException($"sin {name}: {JsonSerializer.Serialize(((ObjectResult)r).Value)}");
        Task Work(GuildAccessResult access) { Assert.True(queue.Reader.TryRead(out var id)); return DiscordServerApplyWorker.RunAsync(id, db, discord, discord, (_, _, _, _) => Task.FromResult(access), NullLogger.Instance, default, _ => Task.CompletedTask); }

        var design = BigChange(Read<ServerDesign>(await draft.Start(G), "design"));
        Assert.Equal("nothing_to_apply", Read<string>(await api.Apply(G, new() { Revision = 1 }), "code"));
        await draft.Save(G, new() { Revision = 1, Design = design });
        Assert.Equal("draft_changed", Read<string>(await api.Apply(G, new() { Revision = 1 }), "code"));
        Assert.NotEmpty(Read<List<ApplyStep>>(await api.Review(G, new() { Revision = 2 }), "steps"));

        discord.Channels["102"] = discord.Channels["102"] with { Name = "cambiado" };
        Assert.Equal("server_changed", Read<string>(await api.Apply(G, new() { Revision = 2 }), "code")); // nunca se aplica sobre algo distinto de lo revisado
        Assert.True(Read<bool>(await api.Review(G, new() { Revision = 2 }), "outdated"));
        Assert.IsType<OkObjectResult>(await api.Rebase(G, new() { Revision = 2 }));

        var id = Read<long>(await api.Apply(G, new() { Revision = 3 }), "id");
        Assert.Equal(id, Read<long?>(await draft.Get(G), "applying"));
        foreach (var r in new[] { await api.Apply(G, new() { Revision = 3 }), await draft.Discard(G), await draft.Save(G, new() { Revision = 3, Design = design }), await draft.Start(G) }) Assert.Equal("applying", Read<string>(r, "code"));
        await Work(granted);
        var one = await api.One(G, id, true);
        Assert.Equal(("done", "cambiado"), (Read<string>(one, "Status"), Channel(Read<ServerDesign>(one, "before"), "102").Name));
        Assert.False(Read<bool>(await draft.Get(G), "exists")); // ya no queda nada pendiente
        Assert.IsType<NotFoundObjectResult>(await api.One("901", id)); // no se ve desde otro servidor

        // Borrar pide el nombre del servidor y avisa de lo que Decatron usa.
        design = Read<ServerDesign>(await draft.Start(G), "design");
        Role(design, "10").Delete = Channel(design, "101").Delete = true;
        await draft.Save(G, new() { Revision = 1, Design = design });
        var linked = new DiscordGuildConfig { GuildId = G, GuildName = "Prueba", ChannelName = "prueba" };
        db.DiscordGuildConfigs.Add(linked);
        await db.SaveChangesAsync();
        db.DiscordWelcomeConfigs.Add(new DiscordWelcomeConfig { GuildConfigId = linked.Id, GuildId = G, WelcomeEnabled = true, WelcomeChannelId = "101", WelcomeAutoRoleId = "10" });
        await db.SaveChangesAsync();
        var review = await api.Review(G, new() { Revision = 2 });
        Assert.Equal("Mi  Servidor ñ", Read<string>(review, "confirm"));
        Assert.Equal(new[] { "role_members:12", "uses_autorole:", "uses_welcome_role:" }, Read<List<ApplyWarning>>(review, "warnings").Select(w => $"{w.Code}:{w.Count}").Order(StringComparer.Ordinal));
        foreach (var typed in new[] { null, "", "Mi Servidor" }) Assert.Equal("confirm_name", Read<string>(await api.Apply(G, new() { Revision = 2, Confirm = typed }), "code"));
        Assert.True(Read<long>(await api.Apply(G, new() { Revision = 2, Confirm = " mi servidor ñ " }), "id") > id);
        await Work(granted);
        Assert.False(discord.Channels.ContainsKey("101") || discord.Roles.ContainsKey("10"));
        discord.Roles["10"] = new("10", "Miembro", 0, 1, 0, false, false, false);

        // Pierde el acceso antes de que le toque: no se escribe nada y el borrador sigue ahí.
        design = Read<ServerDesign>(await draft.Start(G), "design");
        Role(design, "10").Name = "Otro";
        await draft.Save(G, new() { Revision = 1, Design = design });
        id = Read<long>(await api.Apply(G, new() { Revision = 2 }), "id");
        var writes = discord.Writes;
        await Work(new GuildAccessResult("not_admin"));
        Assert.Equal((writes, "stopped"), (discord.Writes, Read<string>(await api.One(G, id), "Status")));
        var after = await draft.Get(G);
        Assert.Equal(("Otro", 3), (Role(Read<ServerDesign>(after, "design"), "10").Name, Read<int>(after, "revision")));
        discord.BotAdmin = false;
        await api.Rebase(G, new() { Revision = 3 }); // quitarle Administrador al bot también es un cambio en el servidor
        Assert.Equal(new[] { "MANAGE_ROLES" }, Read<List<string>>(await api.Review(G, new() { Revision = 4 }), "blocked"));
        Assert.Equal("bot_permissions", Read<string>(await api.Apply(G, new() { Revision = 4 }), "code"));
        await tx.RollbackAsync();
    }

    internal sealed class SessionFeature : Microsoft.AspNetCore.Http.Features.ISessionFeature { public ISession Session { get; set; } = null!; }
    internal sealed class NoSession : ISession
    {
        public bool IsAvailable => true; public string Id => "t"; public IEnumerable<string> Keys => Array.Empty<string>();
        public void Clear() { } public void Remove(string key) { } public void Set(string key, byte[] value) { }
        public Task CommitAsync(CancellationToken ct = default) => Task.CompletedTask; public Task LoadAsync(CancellationToken ct = default) => Task.CompletedTask;
        public bool TryGetValue(string key, out byte[] value) { value = null!; return false; }
    }

    /// <summary>Discord en memoria.</summary>
    internal sealed class FakeDiscord : IDiscordGuildReader, IDiscordGuildWriter
    {
        public Dictionary<string, GuildRole> Roles = new GuildRole[]
        {
            new(G, "@everyone", 0, 0, 1024, false, false, false), new("10", "Miembro", 0, 1, 0, false, false, false), new("20", "Integración", 0, 2, 0, true, false, false),
            new("40", "Bot", 0, 3, 8, true, false, false), new("50", "Dirección", 0, 4, 8, false, true, false)
        }.ToDictionary(r => r.Id);
        public Dictionary<string, GuildChannel> Channels = new GuildChannel[]
        {
            new("100", "SALA", 4, null, 0, null, true) { Overwrites = new() { Ow("900", "0", "1024"), Ow("m:7", "1024", "0") } },
            new("101", "charla", 0, "100", 0, "Tema", true) { Overwrites = new() { Ow("900", "0", "1024"), Ow("m:7", "1024", "0") } },
            new("102", "voz", 2, "100", 0, null, false), new("103", "suelto", 0, null, 0, null, false), new("110", "FIN", 4, null, 1, null, false)
        }.ToDictionary(c => c.Id);
        public readonly HashSet<string> Locked = new() { "40", "50" };
        public readonly HashSet<string> Required = new();
        public bool BotAdmin = true;
        public string Saved = "{}", LastReason = "";
        public int Writes, CrashAt, Lose;
        public bool CrashAfter;
        public Func<string, string, DiscordApiException?>? Refuse;
        private int _seq;

        public ServerDesign Design() => ServerDesignRules.FromGuild(GetGuildAsync(G, true).Result, Roles.Values.ToList(), Channels.Values.ToList());

        private T Write<T>(string what, object body, string reason, Func<JsonElement, T> work)
        {
            var json = JsonSerializer.Serialize(body);
            LastReason = reason;
            if (++Writes == CrashAt && !CrashAfter) throw new InvalidOperationException("muere antes");
            if (Refuse?.Invoke(what, System.Text.RegularExpressions.Regex.Unescape(json)) is { } no) throw no;
            var result = work(JsonDocument.Parse(json).RootElement);
            if (Writes == CrashAt && CrashAfter) throw new InvalidOperationException("muere después");
            if (what.EndsWith(".create") && Lose-- > 0) throw new HttpRequestException("se perdió la respuesta");
            return result;
        }
        private static DiscordApiException Bad(string why) => new(400, 50035, why);
        private string NewId() => (((ulong)(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 1420070400000) << 22) + (ulong)++_seq).ToString();
        private List<DesignOverwrite> Perms(JsonElement b) => b.GetProperty("permission_overwrites").EnumerateArray().Select(o =>
        {
            var id = o.GetProperty("id").GetString()!;
            if (o.GetProperty("type").GetInt32() == 0 && !Roles.ContainsKey(id)) throw Bad("rol desconocido " + id);
            return Ow((o.GetProperty("type").GetInt32() == 1 ? "m:" : "") + id, o.GetProperty("allow").GetString()!, o.GetProperty("deny").GetString()!);
        }).ToList();
        private static bool Hidden(List<DesignOverwrite> l) => l.Any(o => o.Target == G && (ulong.Parse(o.Deny) & 1024) != 0);
        private string? Parent(JsonElement b)
        {
            var id = b.TryGetProperty("parent_id", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
            if (id != null && Channels.GetValueOrDefault(id)?.Type != 4) throw Bad("categoría desconocida " + id);
            if (id != null && Channels.Values.Count(c => c.ParentId == id) >= 50) throw Bad("categoría llena");
            return id;
        }
        private GuildRole Apply(GuildRole r, JsonElement b)
        {
            if (b.TryGetProperty("name", out var n)) r = r with { Name = n.GetString()! };
            if (b.TryGetProperty("colors", out var c)) r = r with { Color = c.GetProperty("primary_color").GetInt32() };
            if (b.TryGetProperty("hoist", out var h)) r = r with { Hoist = h.GetBoolean() };
            if (b.TryGetProperty("mentionable", out var m)) r = r with { Mentionable = m.GetBoolean() };
            if (b.TryGetProperty("permissions", out var p)) r = r with { Permissions = ulong.Parse(p.GetString()!) };
            return r;
        }

        public Task<string> CreateRoleAsync(string g, object body, string reason) => Task.FromResult(Write("role.create", body, reason, b =>
        {
            var id = NewId();
            foreach (var r in Roles.Values.Where(r => r.Position >= 1).ToList()) Roles[r.Id] = r with { Position = r.Position + 1 };
            Roles[id] = Apply(new(id, "", 0, 1, 0, false, false, false), b);
            return id;
        }));
        public Task ModifyRoleAsync(string g, string id, object body, string reason) => Task.FromResult(Write("role.update", body, reason, b =>
        {
            if (Roles[id].Position >= Roles["40"].Position) throw new DiscordApiException(403, 50013, "jerarquía");
            Roles[id] = Apply(Roles[id], b);
            return 0;
        }));
        public Task DeleteRoleAsync(string g, string id, string reason) => Task.FromResult(Write("role.delete", new { id }, reason, _ =>
        {
            if (!Roles.TryGetValue(id, out var role)) throw new DiscordApiException(404, 10011, "rol desconocido");
            if (role.Managed || id == G || role.Position >= Roles["40"].Position) throw new DiscordApiException(403, 50013, "jerarquía");
            Roles.Remove(id);
            foreach (var c in Channels.Values.ToList()) Channels[c.Id] = c with { Overwrites = c.Overwrites.Where(o => o.Target != id).ToList() };
            return 0;
        }));
        public Task DeleteChannelAsync(string id, string reason) => Task.FromResult(Write("channel.delete", new { id }, reason, _ =>
        {
            if (Required.Contains(id)) throw new DiscordApiException(400, 50074, "canal obligatorio");
            if (!Channels.Remove(id)) throw new DiscordApiException(404, 10003, "canal desconocido");
            foreach (var c in Channels.Values.Where(c => c.ParentId == id).ToList()) Channels[c.Id] = c with { ParentId = null };
            return 0;
        }));
        public Task OrderRolesAsync(string g, List<(string Id, int Position)> positions, string reason) => Task.FromResult(Write("role.order", positions, reason, _ =>
        {
            foreach (var (id, position) in positions)
            {
                if (position >= Roles["40"].Position || Locked.Contains(id) || position < 1) throw new DiscordApiException(403, 50013, "jerarquía");
                Roles[id] = Roles[id] with { Position = position };
            }
            return 0;
        }));
        public Task<string> CreateChannelAsync(string g, object body, string reason) => Task.FromResult(Write("channel.create", body, reason, b =>
        {
            var type = b.GetProperty("type").GetInt32();
            var name = b.GetProperty("name").GetString()!;
            var perms = Perms(b);
            var id = NewId();
            Channels[id] = new GuildChannel(id, type == 0 ? name.ToLower().Replace(' ', '-') : name, type, Parent(b), Channels.Values.Max(c => c.Position) + 1, b.TryGetProperty("topic", out var t) ? t.GetString() : null, Hidden(perms))
            { Overwrites = perms, Slowmode = b.TryGetProperty("rate_limit_per_user", out var s) ? s.GetInt32() : 0 };
            return id;
        }));
        public Task ModifyChannelAsync(string id, object body, string reason) => Task.FromResult(Write("channel.update", body, reason, b =>
        {
            var c = Channels[id];
            if (b.TryGetProperty("name", out var n)) c = c with { Name = n.GetString()! };
            if (b.TryGetProperty("topic", out var t)) c = c with { Topic = t.GetString() };
            if (b.TryGetProperty("type", out var y)) c = c with { Type = y.GetInt32() };
            if (b.TryGetProperty("rate_limit_per_user", out var s)) c = c with { Slowmode = s.GetInt32() };
            if (b.TryGetProperty("parent_id", out _)) c = c with { ParentId = Parent(b) };
            if (b.TryGetProperty("permission_overwrites", out _)) { var perms = Perms(b); c = c with { Overwrites = perms, Private = Hidden(perms) }; }
            Channels[id] = c;
            return 0;
        }));
        public Task OrderChannelsAsync(string g, List<(string Id, int Position)> positions, string reason) => Task.FromResult(Write("channel.order", positions, reason, _ =>
        {
            foreach (var (id, position) in positions) Channels[id] = Channels[id] with { Position = position };
            return 0;
        }));

        public Task<GuildSummary> GetGuildAsync(string g, bool fresh) => Task.FromResult(new GuildSummary(G, "Mi  Servidor ñ", null, "1", false, 3) { RequiredChannels = Required });
        public Task<List<GuildRole>> GetRolesAsync(string g, bool fresh) => Task.FromResult(Roles.Values.Select(r => r.Id == "40" && !BotAdmin ? r with { Permissions = 16 } : r).ToList());
        public Task<List<GuildChannel>> GetChannelsAsync(string g, bool fresh) => Task.FromResult(Channels.Values.ToList());
        public Task<GuildMember> GetBotAsync(string g, bool fresh) => Task.FromResult(new GuildMember("40", "bot", null, null, "", new() { "40" }, null, true, null));
        public Task<GuildMember?> GetMemberAsync(string g, string u, bool fresh) => throw new NotSupportedException();
        public Task<Dictionary<string, int>> GetRoleCountsAsync(string g, bool fresh) => Task.FromResult(new Dictionary<string, int> { ["10"] = 12 });
        public Task<GuildMemberList> GetMembersAsync(string g, bool fresh) => throw new NotSupportedException();
        public Task<List<GuildMember>> SearchMembersAsync(string g, string q) => throw new NotSupportedException();
    }
}
