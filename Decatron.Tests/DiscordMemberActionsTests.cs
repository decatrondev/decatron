using System.Security.Claims;
using System.Text.Json;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Core.Interfaces;
using Decatron.Discord;
using Decatron.Discord.Models;
using Decatron.Services.DiscordServer;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using static Decatron.Tests.DiscordServerApplyTests;

namespace Decatron.Tests;

/// <summary>Acciones sobre miembros: a quién se puede tocar, qué se manda a Discord y qué queda en el historial. Nunca llama a Discord.</summary>
public class DiscordMemberActionsTests
{
    private const string G = "900", Actor = "5";
    private const ulong Admin = 1UL << 3;
    private static readonly GuildSummary Guild = new(G, "Prueba", null, "1", false, 10);
    private static GuildMember M(string id, string name, bool bot = false, params string[] roles) => new(id, name, null, null, "", roles.ToList(), null, bot, null);

    [Fact]
    public void WhoCanBeTouched()
    {
        var d = new Fake();
        var roles = d.Roles;
        GuildPerson P(string id) => GuildPerson.From(Guild, roles, d.Members[id]);
        var (actor, bot) = (P(Actor), P("99"));
        string? No(string id, GuildPerson? who = null, GuildPerson? theBot = null) => DiscordMemberRules.Locked(Guild, roles, d.Members[id], who ?? actor, theBot ?? bot, new[] { "6" });
        Assert.Equal("owner", No("1"));
        Assert.Equal("self", No(Actor));
        Assert.Equal("self", No("6")); // otra cuenta de Discord de la misma persona
        Assert.Equal("bot", No("99"));
        Assert.Equal("bot", No("98"));
        Assert.Equal("above_you", No("7")); // mismo rol que quien actúa
        Assert.Equal("above_bot", No("8"));
        Assert.Null(No("10"));
        var owner = new GuildPerson("1", true, ulong.MaxValue, int.MaxValue);
        Assert.Null(No("7", owner)); // el dueño sí, pero nadie pasa por encima del bot
        Assert.Equal("above_bot", No("8", owner));
    }

    [Theory]
    [InlineData("10", true, null)]
    [InlineData("nada", true, "role_missing")]
    [InlineData(G, true, "role_missing")]
    [InlineData("15", true, "role_managed")]
    [InlineData("20", true, "role_admin")]
    [InlineData("20", false, null)] // quitar un rol con administrador sí se puede
    [InlineData("30", false, "role_above_you")]
    [InlineData("50", true, "role_above_bot")]
    public void WhichRolesCanBeGiven(string role, bool add, string? expected)
    {
        var d = new Fake();
        GuildPerson P(string id) => GuildPerson.From(Guild, d.Roles, d.Members[id]);
        Assert.Equal(expected, DiscordMemberRules.RoleError(Guild, d.Roles.FirstOrDefault(r => r.Id == role), P(Actor), P("99"), add));
    }

    [Fact(DisplayName = "Acciones sobre miembros en la base: resultado por persona, historial, deshacer y accesos")]
    public async Task ActionsEndToEnd()
    {
        var conn = Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
        if (string.IsNullOrWhiteSpace(conn)) return;
        await using var c = TenantNpgsql.Create(conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        var d = new Fake();
        var access = new GuildAccessResult(null, null, GuildPerson.From(Guild, d.Roles, d.Members[Actor]), true);
        var ctx = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "987654"), new Claim("ChannelOwnerId", "1") }, "test")) };
        ctx.Features.Set<Microsoft.AspNetCore.Http.Features.ISessionFeature>(new SessionFeature { Session = new NoSession() });
        ctx.Items[RequireGuildManagerAttribute.ItemKey] = access;
        var api = new DiscordMemberActionsController(d, db, new DiscordMemberActionQueue(), d) { ControllerContext = new ControllerContext { HttpContext = ctx } };
        static JsonElement Json(IActionResult r) => JsonSerializer.SerializeToElement(((ObjectResult)r).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        static string? Code(IActionResult r) => Json(r).TryGetProperty("code", out var v) ? v.GetString() : null;
        Task<IActionResult> Ask(string action, string[] members, string? role = null, string? nick = null, int? minutes = null, string? reason = null, bool notify = false, int days = 0, int? confirm = null)
            => api.Start(G, new() { Action = action, Members = members.ToList(), RoleId = role, Nick = nick, Minutes = minutes, Reason = reason, Notify = notify, DeleteDays = days, Confirm = confirm });
        var sent = new List<(string To, string Text)>();
        Task Work(long id, GuildAccessResult? now = null, CancellationToken stop = default) => DiscordMemberActionWorker.RunAsync(id, db, d, d, (_, _, _, _) => Task.FromResult(now ?? access), _ => Task.FromResult(new List<string> { Actor, "6" }),
            (to, text) => { sent.Add((to, text)); return Task.FromResult(true); }, NullLogger.Instance, stop, _ => Task.CompletedTask);
        async Task<long> Begin(Task<IActionResult> ask) { var r = await ask; Assert.Null(Code(r)); return Json(r).GetProperty("id").GetInt64(); }
        async Task<JsonElement> Item(long id) => Json(await api.One(G, id)).GetProperty("item");
        async Task<JsonElement> Run(Task<IActionResult> ask) { var id = await Begin(ask); await Work(id); return await Item(id); }
        static string Results(JsonElement i) => string.Join(" ", i.GetProperty("targets").EnumerateArray().Select(t => t.GetProperty("id").GetString() + ":" + t.GetProperty("status").GetString() + (t.GetProperty("error").GetString() is { } e ? "/" + e : "")));

        // Lo que se rechaza antes de empezar
        Assert.Equal("invalid", Code(await Ask("borrar", new[] { "10" })));
        Assert.Equal("invalid", Code(await Ask("nick", new[] { "no-es-un-id" })));
        Assert.Equal("too_many", Code(await Ask("untimeout", Enumerable.Range(1000, 51).Select(x => x.ToString()).ToArray())));
        Assert.Equal("nick_one", Code(await Ask("nick", new[] { "10", "11" }, nick: "x")));
        Assert.Equal("nick_long", Code(await Ask("nick", new[] { "10" }, nick: new string('a', 33))));
        Assert.Equal("reason_long", Code(await Ask("untimeout", new[] { "10" }, reason: new string('a', 301))));
        foreach (var bad in new int?[] { null, 0, 28 * 1440 + 1 }) Assert.Equal("minutes", Code(await Ask("timeout", new[] { "10" }, minutes: bad)));
        Assert.Equal("role_admin", Code(await Ask("role_add", new[] { "10" }, "20")));
        Assert.Equal(0, d.Writes);

        // Dar un rol a varias personas: cada una con su resultado
        var give = await Run(Ask("role_add", new[] { "10", "11", "1", "7", "404", "10" }, "10", reason: " Bienvenida "));
        Assert.Equal("10:ok 11:same 1:skipped/owner 7:skipped/above_you 404:skipped/left", Results(give));
        Assert.Equal(("partial", "Miembro", "Bienvenida", 5, 2, true), (give.GetProperty("status").GetString(), give.GetProperty("role").GetString(), give.GetProperty("reason").GetString(), give.GetProperty("total").GetInt32(), give.GetProperty("done").GetInt32(), give.GetProperty("canUndo").GetBoolean()));
        Assert.EndsWith(" · Bienvenida", d.LastReason);
        Assert.Contains("10", d.Members["10"].RoleIds);

        // Deshacer solo toca a quien cambió, y una vez
        var id = give.GetProperty("id").GetInt64();
        var undo = await Run(api.Undo(G, id));
        Assert.Equal("10:ok", Results(undo));
        Assert.Empty(d.Members["10"].RoleIds);
        Assert.Contains("10", d.Members["11"].RoleIds);
        Assert.False(undo.GetProperty("canUndo").GetBoolean());
        Assert.True((await Item(id)).GetProperty("undone").GetBoolean());
        Assert.Equal("cannot_undo", Code(await api.Undo(G, id)));

        // Apodo: poner, repetir y quitar
        Assert.Equal("10:ok", Results(await Run(Ask("nick", new[] { "10" }, nick: " Ana "))));
        Assert.Equal("Ana", d.Members["10"].Nick);
        Assert.Equal("10:same", Results(await Run(Ask("nick", new[] { "10" }, nick: "Ana"))));
        var clear = await Run(Ask("nick", new[] { "10" }));
        Assert.Null(d.Members["10"].Nick);
        Assert.Equal("Ana", clear.GetProperty("targets")[0].GetProperty("before").GetString());
        Assert.False(clear.GetProperty("canUndo").GetBoolean());

        // Silenciar: el máximo no pasa de 28 días, un administrador no se puede y el aviso solo sale si se pide
        var mute = await Run(Ask("timeout", new[] { "10", "12" }, minutes: 28 * 1440, reason: "Spam", notify: true));
        Assert.Equal("10:ok 12:skipped/target_admin", Results(mute));
        Assert.InRange(d.Members["10"].TimeoutUntil!.Value, DateTimeOffset.UtcNow.AddDays(27.9), DateTimeOffset.UtcNow.AddDays(28));
        Assert.Equal("10", Assert.Single(sent).To);
        Assert.Contains("Motivo: Spam", sent[0].Text);
        // Si alguien cambió el silencio en Discord después, deshacer no se lo quita
        d.Members["10"] = d.Members["10"] with { TimeoutUntil = DateTimeOffset.UtcNow.AddDays(3) };
        Assert.Equal("10:skipped/changed", Results(await Run(api.Undo(G, mute.GetProperty("id").GetInt64()))));
        Assert.Equal("10:ok 11:same", Results(await Run(Ask("untimeout", new[] { "10", "11" }))));
        Assert.Null(d.Members["10"].TimeoutUntil);
        await Run(Ask("timeout", new[] { "10" }, minutes: 1));
        Assert.Single(sent);

        // Expulsar y vetar: con varias personas hay que escribir cuántas son
        foreach (var x in new int?[] { null, 1 }) Assert.Equal("confirm_count", Code(await Ask("kick", new[] { "20", "21" }, confirm: x)));
        Assert.Equal("confirm_count", Code(await Ask("ban", new[] { "20", "21" })));
        Assert.Equal("delete_days", Code(await Ask("ban", new[] { "20" }, days: 3)));
        sent.Clear();
        var inside = true;
        d.Before = () => inside = d.Members.ContainsKey("20") && sent.Count == 1; // el aviso sale antes de que se vaya
        var kick = await Run(Ask("kick", new[] { "20", "404", "1", "7", "98" }, reason: "Insultos", notify: true, confirm: 5));
        d.Before = null;
        Assert.True(inside);
        Assert.Equal("20:ok 404:same/left 1:skipped/owner 7:skipped/above_you 98:skipped/bot", Results(kick));
        Assert.False(kick.GetProperty("canUndo").GetBoolean());
        Assert.False(d.Members.ContainsKey("20"));
        Assert.Contains("Te expulsaron de **Prueba**", Assert.Single(sent).Text);
        // Un corte después de avisar no manda el aviso dos veces, y a quien ya se fue también se le puede vetar
        d.Fail = u => u == "21" && d.Fails++ < 4 ? new HttpRequestException("corte") : null; d.Fails = 3;
        var ban = await Run(Ask("ban", new[] { "21", "20", "8", "6" }, notify: true, days: 7, confirm: 4));
        d.Fail = null; d.Fails = 0;
        Assert.Equal("21:ok 20:ok 8:skipped/above_bot 6:skipped/self", Results(ban));
        Assert.Equal((7, 2, 7), (d.Bans["21"], sent.Count, ban.GetProperty("deleteDays").GetInt32()));
        Assert.Equal("20:same", Results(await Run(Ask("ban", new[] { "20" }))));
        Assert.True(ban.GetProperty("canUndo").GetBoolean());
        Assert.Equal("20:ok", Results(await Run(Ask("unban", new[] { "20" }))));
        Assert.Equal("21:ok 20:same", Results(await Run(api.Undo(G, ban.GetProperty("id").GetInt64())))); // a quien ya se le quitó no se le toca
        Assert.Empty(d.Bans);

        // Discord falla: un error suyo se reintenta, uno definitivo se apunta y se sigue con la siguiente persona
        foreach (var x in new[] { "10", "13" }) d.Members[x] = d.Members[x] with { RoleIds = new() { "10" } };
        d.Fail = u => u == "10" && d.Fails++ < 2 ? new HttpRequestException("corte") : u == "11" ? new DiscordApiException(403, 50013, "jerarquía") : null;
        Assert.Equal("10:ok 11:failed/forbidden 13:ok", Results(await Run(Ask("role_remove", new[] { "10", "11", "13" }, "10"))));
        d.Fail = _ => new DiscordApiException(503, 0, "caído");
        Assert.Equal("10:failed/unreachable", Results(await Run(Ask("role_add", new[] { "10" }, "10"))));
        d.Fail = null;

        // Una a la vez por servidor; si se corta a la mitad se retoma sin repetir a quien ya estaba
        var half = await Begin(Ask("role_add", new[] { "10", "13" }, "10"));
        Assert.Equal("action_running", Code(await Ask("nick", new[] { "10" }, nick: "x")));
        using (var cut = new CancellationTokenSource())
        {
            d.After = () => cut.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Work(half, stop: cut.Token));
            d.After = null;
        }
        Assert.Equal(("running", "10:ok 13:pending"), ((await Item(half)).GetProperty("status").GetString(), Results(await Item(half))));
        var writes = d.Writes;
        await Work(half);
        Assert.Equal((writes + 1, "10:ok 13:ok", "done"), (d.Writes, Results(await Item(half)), (await Item(half)).GetProperty("status").GetString()));

        // Quien pierde el acceso antes de que empiece no llega a tocar nada
        var lost = await Begin(Ask("role_remove", new[] { "10" }, "10"));
        await Work(lost, new GuildAccessResult("no_control"));
        Assert.Equal((writes + 1, "10:skipped/no_access", "stopped"), (d.Writes, Results(await Item(lost)), (await Item(lost)).GetProperty("status").GetString()));

        // Canal de registro
        async Task<string?> Log(string? channel, bool everything = false, bool confirm = false, string lang = "es") => Code(await api.SetLog(G, new() { ChannelId = channel, Everything = everything, ConfirmPublic = confirm, Lang = lang }));
        Assert.Empty(d.Posts); // apagado, no se publica nada
        Assert.Equal("log_channel", await Log("202")); // de voz
        Assert.Equal("log_channel", await Log("999"));
        Assert.Equal("log_public", await Log("201"));
        d.PostFail = new DiscordApiException(403, 50001, "sin acceso");
        Assert.Equal("log_no_access", await Log("200"));
        Assert.False(Json(await api.Log(G)).GetProperty("channelId").ValueKind == JsonValueKind.String); // no se guarda lo que no funciona
        d.PostFail = null;
        Assert.Null(await Log("200"));
        Assert.Contains("eligió este canal", Assert.Single(d.Posts).Text);
        d.Members["10"] = d.Members["10"] with { Nick = "A*na" };
        var logged = await Run(Ask("timeout", new[] { "10", "12" }, minutes: 120, reason: "[spam](x)"));
        Assert.False(logged.GetProperty("logFailed").GetBoolean());
        Assert.Equal(("200", "**987654** aisló a **A\\*na** (<@10>) durante 2 horas.\nMotivo: \\[spam\\]\\(x\\)"), d.Posts[^1]);
        await Run(api.Undo(G, logged.GetProperty("id").GetInt64()));
        Assert.Contains("quitó el aislamiento a", d.Posts[^1].Text);
        await Run(Ask("role_add", new[] { "10" }, "10"));
        await Run(Ask("untimeout", new[] { "10" })); // no cambió nada
        Assert.Equal(3, d.Posts.Count);
        Assert.Null(await Log("201", everything: true, confirm: true, lang: "en"));
        await Run(Ask("role_remove", new[] { "10", "11", "13" }, "10"));
        Assert.StartsWith("**987654** removed the role **Miembro** from ", d.Posts[^1].Text);
        Assert.Null(await Log("201", confirm: true)); // mismo canal: no se repite el mensaje
        Assert.Equal(5, d.Posts.Count);
        d.PostFail = new DiscordApiException(404, 10003, "canal borrado");
        var broken = await Run(Ask("timeout", new[] { "10" }, minutes: 1)); // la acción vale aunque el registro falle
        Assert.Equal(("done", true), (broken.GetProperty("status").GetString(), broken.GetProperty("logFailed").GetBoolean()));
        Assert.Null(await Log(null));
        Assert.False(Json(await api.Log(G)).GetProperty("channelId").ValueKind == JsonValueKind.String);
        d.PostFail = null;
        lost = (await Run(Ask("untimeout", new[] { "10" }))).GetProperty("id").GetInt64();
        Assert.Equal(5, d.Posts.Count);

        // El bot sin permiso
        d.Roles[d.Roles.FindIndex(r => r.Id == "40")] = d.Roles.First(r => r.Id == "40") with { Permissions = 1UL << 28 };
        Assert.Equal("bot_permission", Code(await Ask("timeout", new[] { "10" }, minutes: 5)));

        var history = Json(await api.History(G));
        var first = history.GetProperty("items").EnumerateArray().First().GetProperty("id").GetInt64();
        Assert.Equal(lost, first);
        Assert.Equal(id, Json(await api.History(G, id + 1)).GetProperty("items")[0].GetProperty("id").GetInt64());
        Assert.IsType<NotFoundObjectResult>(await api.One("901", id)); // el historial de otro servidor no se ve
        Assert.IsType<NotFoundObjectResult>(await api.Undo("901", id));
        ctx.Items[RequireGuildManagerAttribute.ItemKey] = access with { CanEdit = false };
        Assert.False((await Item(half)).GetProperty("canUndo").GetBoolean()); // un canal secundario mira, pero no deshace
        await tx.RollbackAsync();
    }

    /// <summary>Un servidor en memoria: 5 actúa (rol 30), 99 es el bot (rol 40).</summary>
    private sealed class Fake : IDiscordGuildReader, IDiscordMemberWriter
    {
        public readonly List<GuildRole> Roles = new()
        {
            new(G, "@everyone", 0, 0, 1024, false, false, false), new("10", "Miembro", 0, 1, 0, false, false, false), new("15", "Integración", 0, 2, 0, true, false, false),
            new("20", "Jefes", 0, 3, Admin, false, false, false), new("30", "Moderación", 0, 4, Admin, false, false, false), new("40", "Bot", 0, 5, Admin, true, false, false), new("50", "Dirección", 0, 6, 0, false, false, false)
        };
        public readonly Dictionary<string, GuildMember> Members = new[]
        {
            M("1", "dueño"), M(Actor, "actúa", false, "30"), M("6", "su otra cuenta"), M("7", "igual", false, "30"), M("8", "por encima", false, "50"), M("10", "ana"), M("11", "beto", false, "10"),
            M("12", "carla", false, "20"), M("13", "dani", false), M("20", "eva"), M("21", "fran"), M("98", "otro bot", true), M("99", "bot", true, "40")
        }.ToDictionary(m => m.Id);
        public int Writes, Fails; public string LastReason = ""; public Func<string, Exception?>? Fail; public Action? After, Before;
        public readonly Dictionary<string, int> Bans = new();

        private Task Write(string user, string reason, Func<GuildMember, GuildMember> change)
        {
            if (Fail?.Invoke(user) is { } no) return Task.FromException(no);
            Writes++; LastReason = reason; Members[user] = change(Members[user]); After?.Invoke();
            return Task.CompletedTask;
        }
        public Task AddRoleAsync(string g, string u, string r, string reason) => Write(u, reason, m => m with { RoleIds = m.RoleIds.Append(r).ToList() });
        public Task RemoveRoleAsync(string g, string u, string r, string reason) => Write(u, reason, m => m with { RoleIds = m.RoleIds.Where(x => x != r).ToList() });
        public Task SetNickAsync(string g, string u, string? nick, string reason) => Write(u, reason, m => m with { Nick = nick });
        public Task SetTimeoutAsync(string g, string u, DateTimeOffset? until, string reason) => Write(u, reason, m => m with { TimeoutUntil = until });

        private Task Leave(string user, string reason, Action done)
        {
            Before?.Invoke();
            if (Fail?.Invoke(user) is { } no) return Task.FromException(no);
            Writes++; LastReason = reason; done();
            return Task.CompletedTask;
        }
        public Task KickAsync(string g, string u, string reason) => Leave(u, reason, () => Members.Remove(u));
        public Task BanAsync(string g, string u, int days, string reason) => Leave(u, reason, () => { Members.Remove(u); Bans[u] = days; });
        public Task UnbanAsync(string g, string u, string reason) => Leave(u, reason, () => Bans.Remove(u));
        public Task<bool> IsBannedAsync(string g, string u) => Task.FromResult(Bans.ContainsKey(u));
        public Task<GuildBanList> GetBansAsync(string g, bool fresh) => Task.FromResult(new GuildBanList(Bans.Keys.Select(k => new GuildBan(k, "vetada " + k, "", "", null)).ToList(), false));

        public Task<GuildSummary> GetGuildAsync(string g, bool fresh) => Task.FromResult(Guild);
        public Task<List<GuildRole>> GetRolesAsync(string g, bool fresh) => Task.FromResult(Roles);
        public Task<GuildMember?> GetMemberAsync(string g, string u, bool fresh) => Task.FromResult(Members.GetValueOrDefault(u));
        public Task<GuildMember> GetBotAsync(string g, bool fresh) => Task.FromResult(Members["99"]);
        public Task<GuildMemberList> GetMembersAsync(string g, bool fresh) => Task.FromResult(new GuildMemberList(Members.Values.ToList(), false));
        public readonly List<(string Channel, string Text)> Posts = new(); public Exception? PostFail;
        public Task PostAsync(string channel, string text) { if (PostFail != null) return Task.FromException(PostFail); Posts.Add((channel, text)); return Task.CompletedTask; }
        public Task<List<GuildChannel>> GetChannelsAsync(string g, bool fresh) => Task.FromResult(new List<GuildChannel> { new("200", "registro", 0, null, 0, null, true), new("201", "general", 0, null, 1, null, false), new("202", "voz", 2, null, 2, null, true) });
        public Task<Dictionary<string, int>> GetRoleCountsAsync(string g, bool fresh) => throw new NotSupportedException();
        public Task<List<GuildMember>> SearchMembersAsync(string g, string q) => throw new NotSupportedException();
    }
}
