using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Discord;
using Decatron.Discord.Models;
using Decatron.Services.AI;
using Decatron.Services.DiscordServer;
using Decatron.Services.Finance;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using static Decatron.Tests.DiscordServerApplyTests;

namespace Decatron.Tests;

/// <summary>Propuestas de la IA del diseñador: qué se acepta, con qué permisos sale y a quién se le cobra. Nunca llama a una IA real.</summary>
public class DiscordServerAiTests
{
    private const string G = "900";
    private static readonly DesignAiTierLimits Free = DesignAiTierLimits.ForTier("free");
    private static DesignProposal? Parse(string json, out string? error, ServerDesign? d = null, DesignAiTierLimits? limits = null) => DesignProposal.Parse(json, d ?? new FakeDiscord().Design(), limits ?? Free, out error);

    private const string Good = """
        Claro: {"roles":[{"name":"Suscriptores","color":"#9B6BD6","moderator":false},{"name":"Guardia","color":"rojo","moderator":true},{"name":"miembro"},{"name":"@everyone","moderator":true}],
        "categories":[{"name":"SUBS","access":"private","roles":["suscriptores","Miembro"],"channels":[{"name":"Voz","type":"voice","topic":"x"},{"name":"Charla de Subs","type":"text","topic":"Hola"}]},
        {"name":"AVISOS","access":"readonly","roles":["Guardia","inventado"],"channels":[{"name":"noticias","type":"news"},{"name":"dudas","type":"forum"}]},
        {"name":"LIBRE","access":"public","roles":["Guardia"],"channels":[{"name":"general","type":"raro"}]},{"name":"VACÍA","access":"public","channels":[]}]}
        """;

    [Fact]
    public void ProposalBecomesDraftPiecesWithPermissionsChosenByUs()
    {
        var d = new FakeDiscord().Design();
        var p = Parse(Good, out _, d)!;
        Assert.Equal(new[] { "Suscriptores", "Guardia" }, p.Roles.Select(r => r.Name)); // «miembro» ya existe y @everyone no se crea
        Assert.Equal(new[] { "10" }, p.Reused.Select(r => r.Key));
        Assert.Equal(new[] { "#9b6bd6", null }, p.Roles.Select(r => r.Color));
        Assert.Equal("0", p.Roles[0].Permissions);
        Assert.Equal(0ul, ulong.Parse(p.Roles[1].Permissions) & (1ul << 3 | 1ul << 4 | 1ul << 5 | 1ul << 28 | 1ul << 2)); // ni administrador, ni gestionar canales, servidor o roles, ni vetar
        Assert.Equal(new[] { "SUBS", "AVISOS", "LIBRE" }, p.Categories.Select(c => c.Name)); // la vacía no se añade
        Assert.Equal(new[] { "charla-de-subs", "Voz" }, p.Categories[0].Channels.Select(c => c.Name));
        Assert.Null(p.Categories[0].Channels[1].Topic);
        Assert.Equal(new[] { (G, "0", "1024"), (p.Roles[0].Key, "1024", "0"), ("10", "1024", "0") }, p.Categories[0].Overwrites.Select(o => (o.Target, o.Allow, o.Deny)));
        Assert.Equal(new[] { (G, "0", "1050624"), (p.Roles[1].Key, "1050624", "0") }, p.Categories[1].Overwrites.Select(o => (o.Target, o.Allow, o.Deny)));
        Assert.Empty(p.Categories[2].Overwrites);
        Assert.All(p.Categories.SelectMany(c => c.Channels), c => Assert.True(c.Sync && c.Type is 0 or 2)); // sin Comunidad no hay anuncios ni foros
        Assert.Null(ServerDesignRules.Validate(d, p.AddTo(d), new HashSet<string> { "40", "50" }));
        Assert.Equal(G, p.AddTo(d).Roles[^1].Key);

        var community = new FakeDiscord().Design(); community.Community = true;
        Assert.Equal(new[] { 5, 15 }, Parse(Good, out _, community)!.Categories[1].Channels.Select(c => c.Type));
    }

    [Theory]
    [InlineData("No puedo ayudarte con eso", "json")]
    [InlineData("""{"roles":[],"categories":[{"name":"A","access":"public","channels":[{"name":"b","type":"te""", "json")]
    [InlineData("""{"roles":"x","categories":3}""", "json")]
    [InlineData("""{"roles":[],"categories":[]}""", "empty")]
    [InlineData("{}", "empty")]
    [InlineData("""{"categories":[null,{"name":"A","access":"admin","channels":[{"name":"b"}]}]}""", "access")]
    [InlineData("""{"categories":[{"name":"A","access":"private","roles":["Nadie"],"channels":[{"name":"b"}]}]}""", "private_without_roles")]
    public void UselessAnswersAreRejected(string answer, string why) { Assert.Null(Parse(answer, out var error)); Assert.Equal(why, error); }

    [Fact]
    public void SizeDependsOnTheTier()
    {
        static string Of(int categories, int channels, int roles) => JsonSerializer.Serialize(new
        {
            roles = Enumerable.Range(0, roles).Select(i => new { name = $"r{i}" }),
            categories = Enumerable.Range(0, categories).Select(i => new { name = $"c{i}", access = "public", channels = Enumerable.Range(0, i == 0 ? channels - categories + 1 : 1).Select(n => new { name = $"x{i}-{n}" }) })
        });
        Assert.NotNull(Parse(Of(5, 20, 6), out _));
        foreach (var (c, h, r) in new[] { (6, 20, 6), (5, 21, 6), (5, 20, 7) }) { Assert.Null(Parse(Of(c, h, r), out var error)); Assert.Equal("limits", error); Assert.NotNull(Parse(Of(c, h, r), out _, limits: DesignAiTierLimits.ForTier("supporter"))); }
        var tiers = new[] { "free", "supporter", "premium", "patrocinador", "fundador" }.Select(DesignAiTierLimits.ForTier).ToList();
        Assert.All(tiers.Zip(tiers.Skip(1)), p => Assert.True(p.First.Categories < p.Second.Categories && p.First.Channels < p.Second.Channels && p.First.Roles < p.Second.Roles));
        Assert.Equal(Free, DesignAiTierLimits.ForTier(null));
    }

    [Fact]
    public void OnlyNamesLeaveDecatron()
    {
        var d = new FakeDiscord().Design();
        d.Roles.Single(r => r.Key == "10").Delete = true;
        var sent = DesignProposal.UserPrompt(d, "un torneo \"grande\"");
        Assert.Contains("charla", sent); Assert.Contains("SALA", sent); Assert.Contains("Dirección", sent);
        foreach (var secret in new[] { "Tema", "everyone", "Miembro", "101", "1024", "m:7" }) Assert.DoesNotContain(secret, sent); // ni temas, ni ids, ni permisos, ni lo marcado para borrar
        Assert.Contains("at most 5 categories, 20 channels in total, 6 new roles", DesignProposal.SystemPrompt(Free));
        Assert.Contains("{\"roles\":[{\"name\":string", DesignProposal.SystemPrompt(Free));
    }

    [Fact]
    public void GuardAllowsOneAtATimeAndPausesAfterRepeatedFailures()
    {
        var guard = new DesignAiGuard();
        Assert.Null(guard.Enter(1)); Assert.Equal("ai_busy", guard.Enter(1)); Assert.Null(guard.Enter(2));
        guard.Leave(1);
        for (var i = 0; i < DesignAiGuard.MaxFailures; i++) { Assert.Null(guard.Enter(1)); guard.Failed(1); guard.Leave(1); }
        Assert.Equal("ai_wait", guard.Enter(1));
        guard.Leave(2); Assert.Null(guard.Enter(2));
    }

    [Fact(DisplayName = "IA del diseñador en la base: cobra a quien la pide, solo si sirve, y no toca el borrador")]
    public async Task ChargesThePersonWhoAsks()
    {
        var conn = Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
        if (string.IsNullOrWhiteSpace(conn)) return;
        await using var c = TenantNpgsql.Create(conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        const long person = 987654, owner = 1;
        var discord = new FakeDiscord();
        var credits = new Credits();
        var http = new Ai();
        var scopes = new ServiceCollection().AddSingleton<ITtsCreditService>(credits).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        var settings = new AiSettingsCache(scopes, NullLogger<AiSettingsCache>.Instance);
        var gate = new AiCreditGate(scopes, new CreditRates(scopes, NullLogger<CreditRates>.Instance), NullLogger<AiCreditGate>.Instance);
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["OpenRouterSettings:ApiKey"] = "x" }).Build();
        var ai = new OpenRouterClient(http, cfg, new AiUsageRecorder(scopes, settings, gate, NullLogger<AiUsageRecorder>.Instance), settings, NullLogger<OpenRouterClient>.Instance);
        // Una persona con control total sobre el canal de otra: ChannelOwnerId es el streamer, NameIdentifier es ella.
        var ctx = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, person.ToString()), new Claim("ChannelOwnerId", owner.ToString()) }, "test")) };
        ctx.Features.Set<Microsoft.AspNetCore.Http.Features.ISessionFeature>(new SessionFeature { Session = new NoSession() });
        ctx.Items[RequireGuildManagerAttribute.ItemKey] = new GuildAccessResult(null, null, new GuildPerson("1", true, ulong.MaxValue, int.MaxValue), true);
        var api = new DiscordServerAiController(discord, db, ai, settings, gate, credits, new DesignAiGuard(), NullLogger<DiscordServerAiController>.Instance) { ControllerContext = new ControllerContext { HttpContext = ctx } };
        static JsonElement Json(IActionResult r) => JsonSerializer.SerializeToElement(((ObjectResult)r).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        async Task<JsonElement> Ask(string text = "una zona para suscriptores") => Json(await api.Propose(G, new() { Text = text }));
        static string? Code(JsonElement e) => e.TryGetProperty("code", out var v) ? v.GetString() : null;

        Assert.Equal("no_draft", Code(await Ask()));
        var json = discord.Design().ToJson();
        db.DiscordServerDrafts.Add(new DiscordServerDraft { GuildId = G, Base = json, Design = json, UpdatedByUserId = owner });
        await db.SaveChangesAsync();

        Assert.Equal("ai_text", Code(await Ask("  ")));
        Assert.Equal("ai_text", Code(await Ask(new string('a', DesignProposal.MaxRequest + 1))));
        credits.Balance = 0;
        Assert.Equal("no_credits", Code(await Ask()));
        Assert.Equal(0, http.Calls); // sin saldo no se llega a llamar

        credits.Balance = 5000;
        var info = Json(await api.Info(G));
        Assert.Equal((5, 20, 6), (info.GetProperty("limits").GetProperty("categories").GetInt32(), info.GetProperty("limits").GetProperty("channels").GetInt32(), info.GetProperty("limits").GetProperty("roles").GetInt32()));
        Assert.True(info.GetProperty("credits").GetProperty("low").GetInt64() < info.GetProperty("credits").GetProperty("high").GetInt64());

        async Task<(string Design, int Revision)> Saved() { var x = await db.DiscordServerDrafts.AsNoTracking().Select(d => new { d.GuildId, d.Design, d.Revision }).FirstAsync(d => d.GuildId == G); return (x.Design, x.Revision); }
        var before = await Saved();
        http.Answer = Good;
        var ok = await Ask();
        Assert.True(ok.GetProperty("success").GetBoolean());
        Assert.Equal(3, ok.GetProperty("categories").GetArrayLength());
        Assert.True(ok.GetProperty("charged").GetInt64() > 0);
        Assert.Equal(5000 - ok.GetProperty("charged").GetInt64(), ok.GetProperty("balance").GetInt64());
        Assert.All(credits.Charges, x => Assert.Equal((person, "discord_design_ai"), x)); // jamás al dueño del canal
        Assert.Single(credits.Charges);
        Assert.Contains("deepseek/deepseek-v4.1-flash", http.Body);
        Assert.Equal((before.Design, before.Revision), await Saved());

        http.Answer = "Lo siento, no puedo";
        Assert.Equal("ai_invalid", Code(await Ask()));
        http.Answer = """{"categories":[]}""";
        Assert.Equal("ai_invalid", Code(await Ask()));
        http.Status = HttpStatusCode.PaymentRequired;
        Assert.Equal("ai_failed", Code(await Ask()));
        Assert.Single(credits.Charges); // nada de esto se cobró
        db.DiscordServerApplies.Add(new DiscordServerApply { GuildId = G, UserId = owner, Status = "running", Before = json });
        await db.SaveChangesAsync();
        Assert.Equal("applying", Code(await Ask()));
        await tx.RollbackAsync();
    }

    private sealed class Ai : HttpMessageHandler, IHttpClientFactory
    {
        public string Answer = "", Body = ""; public HttpStatusCode Status = HttpStatusCode.OK; public int Calls;
        public HttpClient CreateClient(string name) => new(this, false);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Calls++; Body = await r.Content!.ReadAsStringAsync(ct);
            return new(Status) { Content = new StringContent(JsonSerializer.Serialize(new { model = "deepseek/deepseek-v4.1-flash", choices = new[] { new { message = new { content = Answer } } }, usage = new { prompt_tokens = 500, completion_tokens = 800, cost = 0.0006 } }), Encoding.UTF8, "application/json") };
        }
    }

    private sealed class Credits : ITtsCreditService
    {
        public long Balance; public List<(long, string)> Charges = new();
        public Task<long> CalculateCostAsync(int units, string engine) => Task.FromResult((long)units);
        public Task<CreditConsumeResult> TryConsumeAsync(long userId, int chars, string engine, string feature, string? voice = null, string? language = null, bool allowPartial = false)
        { var cost = Math.Min(chars, Balance); Balance -= cost; Charges.Add((userId, feature)); return Task.FromResult(new CreditConsumeResult(true, cost, Balance)); }
        public Task<CreditBalanceInfo> GetBalanceAsync(long userId) => Task.FromResult(new CreditBalanceInfo(0, 0, 0, Balance, Balance, "free", false, DateTime.UtcNow, false, null));
        public Task<CreditConsumeResult> TryConsumeStandardAsync(long userId, int chars, string feature, string? voice = null, string? language = null, string? note = null) => throw new NotSupportedException();
        public Task RefundAsync(long userId, long credits, string feature, string note) => throw new NotSupportedException();
        public Task RecordCacheHitAsync(long userId, int chars, string feature, string? voice = null, string? language = null) => throw new NotSupportedException();
        public Task<bool> GrantAsync(long userId, long credits, string type, string bucket, string? note = null, long? grantedBy = null, string? gateway = null, string? externalId = null) => throw new NotSupportedException();
        public Task<string?> GenerateWithCreditsAsync(long userId, string text, string voice, string engine, string language, string feature, string? channelName = null, string provider = "polly") => throw new NotSupportedException();
        public Task<List<TtsCreditLedgerEntry>> GetHistoryAsync(long userId, int limit = 50, int offset = 0) => throw new NotSupportedException();
    }
}
