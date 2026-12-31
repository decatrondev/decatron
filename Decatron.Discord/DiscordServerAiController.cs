using Decatron.Core.Helpers;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.AI;
using Decatron.Services.DiscordServer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Decatron.Discord;

/// <summary>
/// Propuestas de la IA para el diseñador (.dev/plans/DISCORD_SERVIDORES_PLAN.md, parte 6). Solo devuelve algo que añadir: ni guarda el borrador ni
/// escribe en Discord. Paga y pone el límite de tamaño quien la pide con su cuenta, aunque esté administrando el canal de otra persona.
/// </summary>
[ApiController]
[Route("api/discord/server/{guildId}/draft/ai")]
[Authorize]
[RequiresModule("module.discord")]
[RequireGuildManager]
[DiscordErrors]
public class DiscordServerAiController : ControllerBase
{
    public const string Module = "discord-design";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(50); // nginx corta a los 60

    private readonly IDiscordGuildReader _reader;
    private readonly DecatronDbContext _db;
    private readonly OpenRouterClient _ai;
    private readonly AiSettingsCache _settings;
    private readonly AiCreditGate _gate;
    private readonly ITtsCreditService _credits;
    private readonly DesignAiGuard _guard;
    private readonly ILogger<DiscordServerAiController> _logger;

    public DiscordServerAiController(IDiscordGuildReader reader, DecatronDbContext db, OpenRouterClient ai, AiSettingsCache settings, AiCreditGate gate, ITtsCreditService credits, DesignAiGuard guard, ILogger<DiscordServerAiController> logger)
    { _reader = reader; _db = db; _ai = ai; _settings = settings; _gate = gate; _credits = credits; _guard = guard; _logger = logger; }

    /// <summary>Lo que hace falta saber antes de pedir: el máximo por propuesta, lo que suele costar y el saldo de quien pide.</summary>
    [HttpGet("")]
    public async Task<IActionResult> Info(string guildId)
    {
        await _settings.EnsureFreshAsync();
        var limits = await LimitsAsync();
        var info = new { success = true, available = _ai.IsConfigured, limits = new { limits.Categories, limits.Channels, limits.Roles }, maxRequest = DesignProposal.MaxRequest };
        if (!PaysCredits) return Ok(new { info.success, info.available, info.limits, info.maxRequest, credits = (object?)null });
        var balance = await _credits.GetBalanceAsync(UserId);
        return Ok(new
        {
            info.success, info.available, info.limits, info.maxRequest,
            credits = new { low = await EstimateAsync(250), high = await EstimateAsync(150 + 45 * limits.Channels), balance = balance.IsUnlimited ? (long?)null : balance.TotalAvailable }
        });
    }

    [HttpPost("")]
    [RequestSizeLimit(20_000)]
    public async Task<IActionResult> Propose(string guildId, [FromBody] DesignAiRequest request)
    {
        var text = request?.Text?.Trim() ?? "";
        if (text.Length is 0 or > DesignProposal.MaxRequest) return BadRequest(new { success = false, code = "ai_text" });
        if (!_ai.IsConfigured) return Refuse("ai_off");
        if (await DiscordServerDrafts.ApplyingAsync(_db, guildId)) return Refuse("applying");
        var draft = await _db.DiscordServerDrafts.AsNoTracking().FirstOrDefaultAsync(d => d.GuildId == guildId);
        if (draft == null) return Refuse("no_draft");
        ServerDesign start = ServerDesign.Parse(draft.Base), design = ServerDesign.Parse(draft.Design);
        var locked = await DiscordServerDrafts.LockedAsync(_reader, guildId, HttpContext);
        var required = await DiscordServerDrafts.RequiredAsync(_reader, guildId);
        // Si el borrador ya tiene un problema, ninguna propuesta pasaría: se avisa antes de gastar.
        if (ServerDesignRules.Validate(start, design, locked, required) is { } wrong) return Refuse(wrong.Code);
        if (!await _gate.HasCreditsAsync(UserId)) return Refuse("no_credits");

        var user = UserId;
        if (_guard.Enter(user) is { } wait) return Refuse(wait);
        try
        {
            await _settings.EnsureFreshAsync();
            var limits = await LimitsAsync();
            DesignProposal? proposal = null;
            string? reason = null, full = null;
            // Se comprueba antes de cobrar: una respuesta que no sirve no le cuesta nada a la persona.
            var ctx = new AiCallContext(Module, user)
            {
                Accept = answer =>
                {
                    proposal = DesignProposal.Parse(answer, design, limits, out reason);
                    if (proposal == null) return false;
                    if (ServerDesignRules.Validate(start, proposal.AddTo(design), locked, required) is not { } error) return true;
                    if (error.Code is "too_many_channels" or "too_many_roles") full = error.Code;
                    (proposal, reason) = (null, error.Code);
                    return false;
                }
            };
            OpenRouterCompletion r;
            try { r = await _ai.ChatAsync(_settings.DiscordDesignModel, DesignProposal.SystemPrompt(limits), DesignProposal.UserPrompt(design, text), ctx, DesignProposal.MaxTokens(limits), 0.4, Timeout, false, HttpContext.RequestAborted); }
            catch (OperationCanceledException) when (HttpContext.RequestAborted.IsCancellationRequested) { _guard.Failed(user); return new EmptyResult(); }
            catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
            {
                _logger.LogWarning("[Discord] La IA del diseñador no respondió: {Error}", ex.Message);
                return StatusCode(502, new { success = false, code = "ai_failed" });
            }
            if (proposal == null)
            {
                _guard.Failed(user);
                _logger.LogWarning("[Discord] Propuesta de IA descartada ({Reason}) de {Model}, {Out} tokens", reason, r.Model, r.CompletionTokens);
                return StatusCode(502, new { success = false, code = full ?? "ai_invalid" });
            }
            var charged = await r.Charged;
            long? balance = null;
            if (PaysCredits) { var b = await _credits.GetBalanceAsync(user); if (!b.IsUnlimited) balance = b.TotalAvailable; }
            return Ok(new { success = true, categories = proposal.Categories, roles = proposal.Roles, reused = proposal.Reused, charged = PaysCredits ? charged : (long?)null, balance });
        }
        finally { _guard.Leave(user); }
    }

    /// <summary>Un tenant usa su propia llave de IA y le cobra su proveedor: ahí no hay créditos de Decatron.</summary>
    private static bool PaysCredits => (TenantAmbient.Current ?? 1) == 1;
    private async Task<DesignAiTierLimits> LimitsAsync() => DesignAiTierLimits.ForTier(await TierResolver.GetEffectiveTierAsync(_db, UserId));

    private Task<long> EstimateAsync(int outTokens)
    {
        var (input, output) = _settings.PriceFor(_settings.DiscordDesignModel) ?? (0.30m, 1.20m);
        return _gate.CreditsForAsync((800 * input + outTokens * output) / 1_000_000m);
    }
    private IActionResult Refuse(string code) => Conflict(new { success = false, code });
    private long UserId => DiscordGuildAccess.UserId(User)!.Value;
}

public class DesignAiRequest { public string? Text { get; set; } }
