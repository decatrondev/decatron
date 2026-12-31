using System.Security.Claims;
using System.Text.Json;
using Decatron.Core.Models;
using Decatron.Core.Interfaces;
using Decatron.Data;
using Decatron.Discord;
using Decatron.Discord.Models;
using Decatron.Services.DiscordServer;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static Decatron.Tests.DiscordServerApplyTests;

namespace Decatron.Tests;

/// <summary>Plantillas propias del diseñador: qué se guarda, qué no sale nunca del servidor y con qué permisos llega a otro.</summary>
public class DiscordTemplatesTests
{
    private const string G = "900";
    private static readonly HashSet<string> Locked = new() { "40", "50" };
    private static HashSet<string> Keys(params string[] keys) => keys.ToHashSet();
    private static ServerDesign Take(ServerDesign d, params string[] keys) => DesignTemplates.Extract(d, Keys(keys), out var e) ?? throw new Xunit.Sdk.XunitException(e);

    [Fact]
    public void SavesOnlyWhatWasChosenAndNothingThatIdentifiesTheServer()
    {
        var d = new FakeDiscord().Design();
        d.Categories.Single(c => c.Key == "100").Overwrites.Add(new() { Target = "20", Allow = "1024" }); // rol de una integración
        d.Categories.Single(c => c.Key == "100").Overwrites.Add(new() { Target = "10", Allow = (1024 | 8).ToString() });
        d.Categories.Single(c => c.Key == "100").Channels[0].Topic = "Normas en <#101>, dudas a <@123456789012345678> <:hola:987654321098765432>";
        var t = Take(d, "10", "50", "100", "101", "103");
        Assert.Equal(new[] { "Dirección", "Miembro", "@everyone" }, t.Roles.Select(r => r.Name));
        Assert.Equal(new[] { "", "SALA" }, t.Categories.Select(c => c.Name));
        Assert.Equal(new[] { "suelto" }, t.Categories[0].Channels.Select(c => c.Name));
        Assert.Equal(new[] { "charla" }, t.Categories[1].Channels.Select(c => c.Name)); // la voz no se eligió
        Assert.Equal(new[] { ("everyone", "0", "1024"), ("r2", "1024", "0") }, t.Categories[1].Overwrites.Select(o => (o.Target, o.Allow, o.Deny)));
        var json = t.ToJson();
        foreach (var x in new[] { "m:", "\"id\"", "900", "101", "987654321098765432", "123456789012345678", "Integración" }) Assert.DoesNotContain(x, json);
        Assert.Contains(":hola:", t.Categories[1].Channels[0].Topic);
        Assert.Equal("0", t.Roles[^1].Permissions);
    }

    [Theory]
    [InlineData("template_empty")]
    [InlineData("template_items", "20")]       // integración
    [InlineData("template_items", G)]          // @everyone
    [InlineData("template_items", "101")]      // canal sin su categoría
    [InlineData("template_items", "100", "no-existe")]
    [InlineData("template_items", "110")]      // marcada para borrar
    public void RejectsWhatCannotBeInATemplate(string why, params string[] keys)
    {
        var d = new FakeDiscord().Design();
        d.Categories.Single(c => c.Key == "110").Delete = true;
        Assert.Null(DesignTemplates.Extract(d, Keys(keys), out var error));
        Assert.Equal(why, error);
    }

    [Theory]
    [InlineData("Ve a <id:customize> o https://discord.com/channels/1/2/3 ya", "Ve a o ya")]
    [InlineData("<#1>", null)]
    [InlineData("Usa </rango:123456> y <@&55>", "Usa y")]
    [InlineData("a < b y c > d", "a < b y c > d")]
    [InlineData(null, null)]
    public void TopicsLoseReferencesToTheServer(string? topic, string? expected) => Assert.Equal(expected, DesignTemplates.Topic(topic));

    [Fact]
    public void SomeoneElsesTemplateNeverGivesAdministratorAndWarnsAboutTheRest()
    {
        var t = new ServerDesign
        {
            Community = true,
            Roles = new() { new() { Key = "r1", Name = "Jefes", Permissions = (8 | 4 | 1024).ToString() }, new() { Key = "r2", Name = " MIEMBRO ", Permissions = "8" }, new() { Key = "r3", Name = "Miembro" }, new() { Key = "everyone", Name = "@everyone" } },
            Categories = new()
            {
                new() { Key = "loose", Channels = new() { new() { Key = "h1", Name = "avisos", Type = 5 } } },
                new() { Key = "c1", Name = "ZONA", Overwrites = new() { new() { Target = "everyone", Allow = "8", Deny = "1024" }, new() { Target = "r2", Allow = (1024 | 8192).ToString() }, new() { Target = "r3", Deny = (1024 | 2048).ToString() } },
                    Channels = new() { new() { Key = "h2", Name = "foro", Type = 15, Topic = new string('x', 3000), Sync = true }, new() { Key = "h3", Name = "tarima", Type = 13, Sync = true } } }
            }
        };
        var d = new FakeDiscord().Design();
        var p = DesignTemplates.For(t, d, false);
        Assert.Equal((4 | 1024).ToString(), Assert.Single(p.Roles).Permissions);
        Assert.Equal(new[] { "Jefes" }, p.AdminRemoved);
        Assert.Equal(new[] { "10" }, p.Reused.Select(r => r.Key)); // dos roles de la plantilla caen en el mismo del servidor
        Assert.Equal(new[] { (G, "0", "1024"), ("10", "9216", "2048") }, p.Categories[0].Overwrites.Select(o => (o.Target, o.Allow, o.Deny)));
        Assert.Equal(new[] { 0, 2 }, p.Categories[0].Channels.Select(c => c.Type)); // sin Comunidad no hay foros ni escenarios
        Assert.Equal(ServerDesignRules.MaxTopic, p.Categories[0].Channels[0].Topic!.Length);
        Assert.Equal(0, Assert.Single(p.Loose).Type);
        Assert.Equal(new[] { "Jefes:BAN_MEMBERS", "Miembro:MANAGE_MESSAGES" }, p.Delicate.Select(x => $"{x.Name}:{string.Join(',', x.Permissions)}"));
        Assert.Null(ServerDesignRules.Validate(d, p.AddTo(d), Locked));
        Assert.Contains(p.AddTo(d).Categories[0].Channels, c => c.Name == "avisos");

        var own = DesignTemplates.For(t, d, true);
        Assert.Equal((8 | 4 | 1024).ToString(), own.Roles[0].Permissions);
        Assert.Empty(own.AdminRemoved);
    }

    [Fact]
    public void AWholeServerCanBeCopiedOntoItself()
    {
        var d = new FakeDiscord().Design();
        var t = Take(d, "10", "50", "100", "101", "102", "103", "110");
        var p = DesignTemplates.For(ServerDesign.Parse(t.ToJson()), d, true);
        Assert.Empty(p.Roles); // ya existen todos con ese nombre
        Assert.Null(ServerDesignRules.Validate(d, p.AddTo(d), Locked));
        Assert.Equal(new[] { 5, 15, 30, 60, 100, 5 }, new[] { "free", "supporter", "premium", "patrocinador", "fundador", null }.Select(DesignTemplateTierLimits.ForTier));
    }

    [Fact(DisplayName = "Plantillas en la base: privadas por defecto, enlace que se cambia y se apaga, tope por plan y nadie toca las de otro")]
    public async Task OwnershipLinksAndLimits()
    {
        var conn = Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
        if (string.IsNullOrWhiteSpace(conn)) return;
        await using var c = TenantNpgsql.Create(conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        var discord = new FakeDiscord();
        DiscordTemplatesController As(long user)
        {
            var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.ToString()) }, "test")) };
            http.Items[RequireGuildManagerAttribute.ItemKey] = new GuildAccessResult(null, null, new GuildPerson("1", true, ulong.MaxValue, int.MaxValue), true);
            return new DiscordTemplatesController(discord, db) { ControllerContext = new ControllerContext { HttpContext = http } };
        }
        static JsonElement Json(IActionResult r) => JsonSerializer.SerializeToElement(((ObjectResult)r).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        static string? Code(IActionResult r) => Json(r).TryGetProperty("code", out var v) ? v.GetString() : null;
        static List<JsonElement> Items(IActionResult r) => Json(r).GetProperty("items").EnumerateArray().ToList();
        const long author = 987654, other = 987655;
        SaveTemplateRequest New(string name) => new() { Name = name, Keys = new() { "10", "50", "100", "101" } };

        Assert.Equal("template_name", Code(await As(author).Save(G, New("  "))));
        Assert.Equal("template_name", Code(await As(author).Save(G, New(new string('a', 61)))));
        Assert.Equal("no_draft", Code(await As(author).Save(G, new() { Name = "x", Revision = 1, Keys = new() { "10" } })));
        var id = Json(await As(author).Save(G, New(" Mi servidor "))).GetProperty("id").GetInt64();
        var item = Assert.Single(Items(await As(author).List()));
        Assert.Equal(("Mi servidor", 1, 1, 2), (item.GetProperty("name").GetString(), item.GetProperty("categories").GetInt32(), item.GetProperty("channels").GetInt32(), item.GetProperty("roles").GetInt32()));

        // Privada: otra persona ni la ve, ni la usa por id, ni la cambia
        Assert.Empty(Items(await As(other).List()));
        Assert.Equal("template_gone", Code(await As(other).Preview(G, id, null)));
        Assert.Equal("template_gone", Code(await As(other).Preview(G, null, null)));
        Assert.Equal("template_gone", Code(await As(other).Rename(id, new() { Name = "mía" })));
        Assert.Equal("template_gone", Code(await As(other).Share(id)));
        Assert.Equal("template_gone", Code(await As(other).Unshare(id)));
        Assert.Equal("template_gone", Code(await As(other).Delete(id)));
        var steal = New("x"); steal.Replace = id;
        Assert.Equal("template_gone", Code(await As(other).Save(G, steal)));

        // Con enlace, sin administrador para los demás; el autor sí conserva el de su rol
        var boss = discord.Roles["50"]; discord.Roles.Remove("50"); // en otro servidor ese rol no existe
        var first = Code(await As(author).Share(id))!;
        var seen = Json(await As(other).Preview(G, null, first));
        Assert.False(seen.GetProperty("own").GetBoolean());
        Assert.Equal("Dirección", Assert.Single(seen.GetProperty("adminRemoved").EnumerateArray()).GetString());
        Assert.Equal("0", seen.GetProperty("roles")[0].GetProperty("permissions").GetString());
        Assert.Equal(JsonValueKind.Null, seen.GetProperty("problem").ValueKind);
        Assert.Equal("8", Json(await As(author).Preview(G, null, first)).GetProperty("roles")[0].GetProperty("permissions").GetString());

        discord.Roles["50"] = boss;

        // Sustituir conserva el enlace; cambiarlo o apagarlo deja sin efecto el anterior
        var replace = new SaveTemplateRequest { Name = "Solo voz", Keys = new() { "100", "102" }, Replace = id };
        Assert.Equal(id, Json(await As(author).Save(G, replace)).GetProperty("id").GetInt64());
        Assert.Equal("Solo voz", Json(await As(other).Preview(G, null, first)).GetProperty("name").GetString());
        var second = Code(await As(author).Share(id))!;
        Assert.NotEqual(first, second);
        Assert.Equal("template_gone", Code(await As(other).Preview(G, null, first)));
        Assert.True(Json(await As(author).Unshare(id)).GetProperty("success").GetBoolean());
        Assert.Equal("template_gone", Code(await As(other).Preview(G, null, second)));

        // Del borrador, con su revisión; usarla no lo cambia
        var json = discord.Design().ToJson();
        db.DiscordServerDrafts.Add(new DiscordServerDraft { GuildId = G, Base = json, Design = json, UpdatedByUserId = author, Revision = 4 });
        await db.SaveChangesAsync();
        Assert.Equal("draft_changed", Code(await As(author).Save(G, new() { Name = "x", Revision = 3, Keys = new() { "10" } })));
        Assert.True(Json(await As(author).Save(G, new() { Name = "Del borrador", Revision = 4, Keys = new() { "10" } })).GetProperty("success").GetBoolean());
        await As(author).Preview(G, id, null);
        Assert.Equal(4, await db.DiscordServerDrafts.Where(x => x.GuildId == G).Select(x => x.Revision).FirstAsync());

        // Tope del plan gratis: 5. Con el tope lleno se puede sustituir y, al borrar una, guardar otra
        for (var i = 0; i < 3; i++) Assert.True(Json(await As(author).Save(G, New($"n{i}"))).GetProperty("success").GetBoolean());
        Assert.Equal("template_limit", Code(await As(author).Save(G, New("una más"))));
        Assert.True(Json(await As(author).Save(G, replace)).GetProperty("success").GetBoolean());
        Assert.True(Json(await As(other).Save(G, New("la suya"))).GetProperty("success").GetBoolean());
        Assert.True(Json(await As(author).Delete(id)).GetProperty("success").GetBoolean());
        Assert.True(Json(await As(author).Save(G, New("una más"))).GetProperty("success").GetBoolean());

        // Las cuentas unidas de una persona comparten plantillas
        var account = await db.Users.Where(u => u.AccountId != null).GroupBy(u => u.AccountId).Where(g => g.Count() > 1).Select(g => g.Min(u => u.Id)).FirstOrDefaultAsync();
        if (account != 0)
        {
            var twin = await db.Users.Where(u => u.Id != account && u.AccountId == db.Users.Where(x => x.Id == account).Select(x => x.AccountId).First()).Select(u => u.Id).FirstAsync();
            await As(account).Save(G, New("compartida"));
            Assert.Contains(Items(await As(twin).List()), x => x.GetProperty("name").GetString() == "compartida");
        }
        await tx.RollbackAsync();
    }
}
