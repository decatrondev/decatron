using System.Security.Claims;
using Decatron.Data;
using Decatron.Discord;
using Decatron.Core.Interfaces;
using Decatron.Services;
using Decatron.Services.DiscordServer;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Decatron.Tests;

/// <summary>Diseñador de servidores de Discord: el borrador parte de lo que hay, no puede perder nada y respeta la jerarquía de roles.</summary>
public class DiscordServerDesignTests
{
    private const string G = "900";
    private static readonly GuildSummary Guild = new(G, "Prueba", null, "1", false, 3);
    private static readonly List<GuildRole> Roles = new()
    {
        new(G, "@everyone", 0, 0, 1024, false, false, false), new("10", "Miembro", 0, 1, 0, false, false, false), new("20", "Integración", 0, 2, 0, true, false, false),
        new("30", "Moderación", 0xff0000, 3, 2, false, true, false), new("40", "Bot", 0, 4, 8, true, false, false), new("50", "Dirección", 0, 5, 8, false, true, false),
    };
    private static DesignOverwrite Ow(string target, string allow, string deny) => new() { Target = target, Allow = allow, Deny = deny };
    private static readonly List<GuildChannel> Channels = new()
    {
        new("100", "SALA", 4, null, 0, null, true) { Overwrites = new() { Ow(G, "0", "1024"), Ow("m:7", "1024", "0") } },
        new("101", "charla", 0, "100", 0, "Tema", true) { Overwrites = new() { Ow("m:7", "1024", "0"), Ow(G, "0", "1024") }, Slowmode = 5 },
        new("102", "voz", 2, "100", 0, null, false), new("103", "suelto", 0, null, 0, null, false),
    };
    private static ServerDesign Now() => ServerDesignRules.FromGuild(Guild, Roles, Channels);
    private static readonly HashSet<string> Locked = ServerDesignRules.LockedRoles(Guild, Roles, int.MaxValue, true, 4);
    private static string? Check(Action<ServerDesign> change, HashSet<string>? locked = null) { var d = Now(); change(d); return ServerDesignRules.Validate(Now(), d, locked ?? Locked)?.Code; }

    [Fact]
    public void StartsFromTheServerAsItIs()
    {
        var d = Now();
        Assert.Equal(new[] { "50", "40", "30", "20", "10", G }, d.Roles.Select(r => r.Key));
        Assert.Equal(new[] { "loose", "100" }, d.Categories.Select(c => c.Key));
        var (chat, voice) = (d.Categories[1].Channels[0], d.Categories[1].Channels[1]);
        Assert.Equal((true, 0, 5), (chat.Sync, chat.Overwrites.Count, chat.Slowmode)); // mismos permisos que la categoría, aunque lleguen en otro orden
        Assert.False(voice.Sync);
        Assert.Null(Check(_ => { }));
        Assert.Equal(d.ToJson(), ServerDesign.Parse(d.ToJson()).ToJson());
        Assert.Equal(new[] { "40", "50" }, Locked.Order());
        Assert.Equal(new[] { "30", "40", "50" }, ServerDesignRules.LockedRoles(Guild, Roles, 3, false, 4).Order()); // quien no es dueño tampoco toca su altura
    }

    [Fact]
    public void AcceptsNormalChanges() => Assert.Null(Check(d =>
    {
        d.Roles.Insert(2, new DesignRole { Key = "nabcd1", Name = "Nuevo", Color = "#00ff00", Permissions = "1024" });
        (d.Roles[3], d.Roles[4]) = (d.Roles[4], d.Roles[3]); // un rol de integración por debajo del bot sí se puede mover
        d.Roles[^1].Permissions = "0";
        d.Categories.Add(new DesignCategory { Key = "nabcd2", Name = "NUEVA", Overwrites = { Ow("nabcd1", "1024", "0") } });
        var chat = d.Categories[1].Channels[0];
        d.Categories[1].Channels.RemoveAt(0);
        chat.Sync = false; chat.Overwrites = new() { Ow("m:7", "1024", "0") }; // al soltarse de la categoría conserva a la persona
        d.Categories[2].Channels.AddRange(new[] { chat, new DesignChannel { Key = "nabcd3", Name = "sala", Type = 2, Sync = true } });
    }));

    public static IEnumerable<object[]> Bad() => new (string, Action<ServerDesign>)[]
    {
        ("missing_item", d => d.Categories[1].Channels.RemoveAt(0)),
        ("missing_item", d => d.Roles.RemoveAt(4)),
        ("duplicate_item", d => d.Categories[0].Channels.Add(d.Categories[1].Channels[0])),
        ("unknown_item", d => d.Roles.Insert(3, new DesignRole { Key = "77", Id = "77", Name = "Ajeno" })),
        ("unknown_item", d => d.Categories[1].Channels[0].Id = "103"),
        ("role_order", d => d.Roles.Insert(1, new DesignRole { Key = "nabcd1", Name = "Encima del bot" })),
        ("role_order", d => d.Roles.Reverse()),
        ("role_locked", d => d.Roles[0].Permissions = "0"),
        ("role_locked", d => d.Roles[3].Name = "Otra"), // de una integración
        ("role_locked", d => d.Roles[^1].Name = "todos"),
        ("name_empty", d => d.Categories[1].Name = " "),
        ("name_long", d => d.Roles[2].Name = new string('a', 101)),
        ("topic_long", d => d.Categories[1].Channels[0].Topic = new string('a', 1025)),
        ("channel_type", d => d.Categories[1].Channels[0].Type = 2),
        ("needs_community", d => d.Categories[0].Channels.Add(new DesignChannel { Key = "nabcd1", Name = "foro", Type = 15 })),
        ("invalid", d => { d.Community = true; d.Categories[0].Channels.Add(new DesignChannel { Key = "nabcd1", Name = "foro", Type = 15 }); }),
        ("unknown_role", d => d.Categories[1].Overwrites.Add(Ow("m:8", "1024", "0"))),
        ("invalid", d => d.Categories[1].Overwrites.Add(Ow("10", "1024", "1024"))),
        ("invalid", d => d.Categories[1].Overwrites.Add(Ow("10", "-1", "0"))),
        ("invalid", d => d.Categories[0].Channels[0].Sync = true),
        ("invalid", d => d.Categories.Reverse()),
        ("invalid", d => d.Roles[2].Color = "red"),
        ("invalid", d => d.Categories[1].Channels[0].Slowmode = 21601),
        ("invalid", d => d.Categories[1].Channels = null!),
        ("category_full", d => { for (var i = 0; i < 49; i++) d.Categories[1].Channels.Add(new DesignChannel { Key = $"nabcd{i}", Name = "x" }); }),
        ("too_many_roles", d => { for (var i = 0; i < 250; i++) d.Roles.Insert(3, new DesignRole { Key = $"nabcd{i}", Name = "x" }); }),
    }.Select((x, i) => new object[] { i, x.Item1, x.Item2 });

    [Theory]
    [MemberData(nameof(Bad), DisableDiscoveryEnumeration = true)]
    public void RejectsWhatDiscordWouldNotAllow(int _, string code, Action<ServerDesign> change) => Assert.Equal(code, Check(change));

    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");

    [Fact(DisplayName = "Borrador del servidor en la base: empezar, guardar, no pisar a otra persona y descartar")]
    public async Task DraftInDatabase()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        var reader = new Reader();
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "1") }, "test")) };
        http.Items[RequireGuildManagerAttribute.ItemKey] = new GuildAccessResult(null, null, new GuildPerson("1", true, ulong.MaxValue, int.MaxValue), true);
        var api = new DiscordServerDraftController(reader, db) { ControllerContext = new ControllerContext { HttpContext = http } };
        static T Read<T>(IActionResult r, string name) => (T)((ObjectResult)r).Value!.GetType().GetProperty(name)!.GetValue(((ObjectResult)r).Value)!;

        Assert.False(Read<bool>(await api.Get(G), "exists"));
        var design = Read<ServerDesign>(await api.Start(G), "design");
        design.Categories[1].Name = "RENOMBRADA";
        Assert.Equal(2, Read<int>(await api.Save(G, new() { Revision = 1, Design = design }), "revision"));
        Assert.IsType<ConflictObjectResult>(await api.Save(G, new() { Revision = 1, Design = Now() }));
        var bad = Now(); bad.Roles[0].Name = "x";
        Assert.Equal("role_locked", Read<string>(await api.Save(G, new() { Revision = 2, Design = bad }), "code"));

        var again = await api.Start(G); // empezar otra vez no borra el trabajo
        Assert.Equal(("RENOMBRADA", 2, false), (Read<ServerDesign>(again, "design").Categories[1].Name, Read<int>(again, "revision"), Read<bool>(again, "outdated")));
        reader.Extra = true;
        Assert.True(Read<bool>(await api.Get(G), "outdated"));
        await api.Discard(G);
        Assert.False(Read<bool>(await api.Get(G), "exists"));
        await tx.RollbackAsync();
    }

    sealed class Reader : IDiscordGuildReader
    {
        public bool Extra;
        public Task<GuildSummary> GetGuildAsync(string g, bool fresh) => Task.FromResult(Guild);
        public Task<List<GuildRole>> GetRolesAsync(string g, bool fresh) => Task.FromResult(Roles);
        public Task<List<GuildChannel>> GetChannelsAsync(string g, bool fresh) => Task.FromResult(Extra ? Channels.Append(new GuildChannel("104", "otro", 0, null, 1, null, false)).ToList() : Channels);
        public Task<GuildMember> GetBotAsync(string g, bool fresh) => Task.FromResult(new GuildMember("40", "bot", null, null, "", new() { "40" }, null, true, null));
        public Task<GuildMember?> GetMemberAsync(string g, string u, bool fresh) => throw new NotSupportedException();
        public Task<Dictionary<string, int>> GetRoleCountsAsync(string g, bool fresh) => throw new NotSupportedException();
        public Task<GuildMemberList> GetMembersAsync(string g, bool fresh) => throw new NotSupportedException();
        public Task<List<GuildMember>> SearchMembersAsync(string g, string q) => throw new NotSupportedException();
    }
}
