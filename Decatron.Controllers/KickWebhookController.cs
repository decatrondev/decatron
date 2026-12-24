using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Decatron.Core.Helpers;
using Decatron.Core.Interfaces;
using Decatron.Data;
using Decatron.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Decatron.Controllers
{
    /// <summary>
    /// Recibe los webhooks reales de Kick. Ver
    /// .dev/plans/UNIFICACION_MULTIPLATAFORMA_PLAN.md seccion 8.8.
    ///
    /// A diferencia de DecatronKick (el proyecto viejo), este endpoint SI verifica
    /// la firma — DecatronKick no lo hacia, cualquiera podia mandar un POST
    /// fingiendo ser Kick y hacerle decir lo que sea al bot.
    /// </summary>
    // La app de Kick ya tenia esta URL cargada como webhook (de antes, del
    // proyecto viejo DecatronKick) — se hace coincidir la ruta en vez de pedir
    // que cambien algo en el panel de Kick.
    [Route("api/webhooks/kick")]
    [ApiController]
    public class KickWebhookController : ControllerBase
    {
        private readonly DecatronDbContext _db;
        private readonly CommandService _commandService;
        private readonly Services.Platforms.Kick.KickConnector _kickConnector;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly ISoundAlertTriggerService _soundAlertTriggerService;
        private readonly ILogger<KickWebhookController> _logger;

        // La clave publica de Kick no rota seguido — se cachea en memoria del
        // proceso en vez de pedirla en cada webhook.
        private static string? _cachedPublicKeyPem;
        private static readonly SemaphoreSlim _publicKeyLock = new(1, 1);

        private readonly Services.ChatOverlay.ChatOverlayService _chatOverlay;

        private readonly Services.Tenancy.TenantShadow _tenantShadow;
        private readonly ISpeakChatService _speakChat;
        private readonly Services.Accounts.AccountChannelResolver _accounts;
        private readonly IBotListService _botList;
        private readonly Services.Platforms.PlatformEventDeduper _deduper;
        private readonly Services.Platforms.Kick.KickAlertDispatcher _alertDispatcher;
        private readonly Services.Platforms.Kick.KickFollowRecorder _followRecorder;

        public KickWebhookController(
            DecatronDbContext db,
            CommandService commandService,
            Services.Platforms.Kick.KickConnector kickConnector,
            IHttpClientFactory httpClientFactory,
            ISoundAlertTriggerService soundAlertTriggerService,
            Services.ChatOverlay.ChatOverlayService chatOverlay,
            ILogger<KickWebhookController> logger,
            Services.Tenancy.TenantShadow tenantShadow,
            ISpeakChatService speakChat,
            Services.Accounts.AccountChannelResolver accounts,
            IBotListService botList,
            Services.Platforms.PlatformEventDeduper deduper,
            Services.Platforms.Kick.KickAlertDispatcher alertDispatcher,
            Services.Platforms.Kick.KickFollowRecorder followRecorder)
        {
            _alertDispatcher = alertDispatcher;
            _followRecorder = followRecorder;
            _deduper = deduper;
            _speakChat = speakChat;
            _accounts = accounts;
            _botList = botList;
            _tenantShadow = tenantShadow;
            _chatOverlay = chatOverlay;
            _db = db;
            _commandService = commandService;
            _kickConnector = kickConnector;
            _httpClientFactory = httpClientFactory;
            _soundAlertTriggerService = soundAlertTriggerService;
            _logger = logger;
        }

        [HttpPost("events")]
        public async Task<IActionResult> Webhook()
        {
            Request.EnableBuffering();
            using var reader = new StreamReader(Request.Body, Encoding.UTF8, leaveOpen: true);
            var rawBody = await reader.ReadToEndAsync();
            Request.Body.Position = 0;

            if (!await VerifySignatureAsync(rawBody))
            {
                _logger.LogWarning("[Kick Webhook] Firma invalida — posible intento de spoofing");
                return Unauthorized();
            }

            if (!Request.Headers.TryGetValue("Kick-Event-Type", out var eventType))
                return BadRequest("Missing Kick-Event-Type header");

            JsonElement payload;
            try
            {
                payload = JsonSerializer.Deserialize<JsonElement>(rawBody);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[Kick Webhook] Payload invalido");
                return BadRequest();
            }

            // Plataforma Fase 2 (sombra): tenant del canal que originó el evento (cualquier tipo de evento de Kick)
            try
            {
                string? kickBroadcaster = null;
                if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("broadcaster", out var bc) &&
                    bc.ValueKind == JsonValueKind.Object && bc.TryGetProperty("user_id", out var bid))
                    kickBroadcaster = bid.ToString();
                _tenantShadow.Observe("Kick." + eventType.ToString(), kickBroadcaster);
            }
            catch { /* la sombra nunca rompe el webhook */ }

            // Eventos de alertas (follows, subs, regalos, Kicks, estado del directo). Se traducen al formato común, se descartan
            // los repetidos, se registran y se llevan a Event Alerts. El Timer y los demás consumidores se conectan en las fases siguientes.
            if (KickEventTranslator.IsAlertEvent(eventType.ToString()))
            {
                try
                {
                    var evt = KickEventTranslator.Translate(eventType.ToString(), payload, Request.Headers["Kick-Event-Message-Id"].ToString());
                    if (evt == null)
                    {
                        _logger.LogWarning("[Kick Webhook] {Type} sin los datos minimos, ignorado", eventType.ToString());
                    }
                    else if (_deduper.TryMarkNew(evt.Platform, evt.Id))
                    {
                        _logger.LogInformation("[Kick Evento] {Type} canal={Channel} usuario={User} anonimo={Anon} cantidad={Amount} meses={Months} envivo={Live}",
                            evt.Type, evt.BroadcasterId, evt.UserName, evt.IsAnonymous, evt.Amount, evt.Months, evt.IsLive);
                        // Event Alerts (sin esperar: la voz y el sonido pueden tardar y Kick reintenta si no respondemos a tiempo)
                        _ = _alertDispatcher.DispatchAsync(evt);
                        // Seguidores: el follow se guarda con platform = kick (rápido; nunca lanza)
                        if (evt.Type == PlatformEventType.Follow) await _followRecorder.RecordAsync(evt);
                        // En directo o no (Árbol de regalos A7: el chat solo con el directo en vivo)
                        if (evt.Type == PlatformEventType.StreamStatus && evt.IsLive is bool live)
                        {
                            HttpContext.RequestServices.GetService<Services.Platforms.Kick.KickLiveStatus>()?.Set(evt.BroadcasterId, live, evt.OccurredAtUtc);
                            HttpContext.RequestServices.GetService<Services.SoundLibrary.SoundOverlayNotifier>()?.StreamChanged("kick", evt.BroadcasterId);
                            // Cola de jugadores: vaciar y/o cerrar al terminar el directo (si no sigue en vivo en Twitch). Sin esperar.
                            if (!live)
                                _ = HttpContext.RequestServices.GetRequiredService<Decatron.Services.PlayerQueue.PlayerQueueAutomation>().OnStreamEndedAsync("kick", evt.BroadcasterId);
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "[Kick Webhook] Error procesando {Type}", eventType.ToString());
                }
                return Ok();
            }

            if (eventType == "chat.message.sent")
            {
                var msg = _kickConnector.ParseChatMessage(payload);
                if (msg == null)
                {
                    _logger.LogWarning("[Kick Webhook] chat.message.sent sin broadcaster_id, ignorado");
                    return Ok();
                }

                // Overlay de chat (no espera: si no hay overlay conectado no hace nada)
                _ = _chatOverlay.PublishKickAsync(payload);

                // Roles de los espectadores (Biblioteca de sonidos F4.5a): la API de Kick no lista roles, se toman de las insignias.
                var viewerRoles = HttpContext?.RequestServices.GetService<Services.ViewerRoles.ViewerRoleTracker>();
                if (viewerRoles != null)
                    _ = viewerRoles.SeenInChatAsync(Services.ViewerRoles.ViewerRoleRules.Kick, msg.Channel, msg.UserId, msg.Username,
                        msg.IsActiveSubscriber ? (short)1 : (short)0, msg.IsVip, msg.IsModerator);

                // channel = kick_id numerico del broadcaster — ChannelResolver ya
                // sabe resolver esto (seccion 8.8).
                await _commandService.ProcessMessageAsync(
                    msg.Username, msg.Channel, msg.Message, msg.UserId, msg.MessageId,
                    isModerator: msg.IsModerator, isLeadModerator: false, isVip: msg.IsVip,
                    isSubscriber: msg.IsSubscriber, isBroadcaster: msg.IsBroadcaster,
                    metadata: KickMessageMetadata(msg.Message));

                await SpeakChatFromKickAsync(msg);
            }

            if (eventType == "channel.reward.redemption.updated")
            {
                await HandleRewardRedemptionAsync(payload);
            }

            return Ok();
        }

        /// <summary>
        /// Speak Chat con los mensajes de Kick. La cuenta se resuelve por el id de Kick y se lee con la configuración y
        /// los créditos de su fila principal, igual que en Twitch; el audio sale al grupo del overlay de la cuenta.
        /// Nunca rompe el webhook.
        /// </summary>
        private async Task SpeakChatFromKickAsync(IncomingChatMessage msg)
        {
            try
            {
                var resolved = await _accounts.ResolveKickIdAsync(msg.Channel);
                if (resolved == null) return;
                var account = resolved.Account;

                var botFx = await _botList.GetEffectsAsync("kick", resolved.Matched.UserId, msg.Username);
                if (botFx is { SkipSpeech: true }) return;

                await _speakChat.ProcessChatMessageAsync(
                    channelName: account.OverlayKey,
                    username: msg.Username,
                    userId: msg.UserId,
                    message: msg.Message,
                    isBroadcaster: msg.IsBroadcaster,
                    isModerator: msg.IsModerator,
                    isVip: msg.IsVip,
                    isSubscriber: msg.IsSubscriber,
                    bitsAmount: 0,
                    channelPointsRewardId: null,
                    metadata: KickMessageMetadata(msg.Message),
                    platform: "kick",
                    replyChannel: msg.Channel);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[Kick Webhook] Error en Speak Chat");
            }
        }

        // Kick escribe los emotes dentro del texto como [emote:37226:KEKW]
        private static readonly System.Text.RegularExpressions.Regex KickEmote =
            new(@"\[emote:\d+:[^\]]*\]", System.Text.RegularExpressions.RegexOptions.Compiled);

        /// <summary>
        /// Plataforma y emotes para la moderación: cuántos hay y el texto sin ellos, así un
        /// "KEKW KEKW" no cuenta como gritar en mayúsculas (igual que en Twitch).
        /// </summary>
        private static Dictionary<string, object> KickMessageMetadata(string text)
        {
            var metadata = new Dictionary<string, object> { ["platform"] = "kick" };
            var emotes = KickEmote.Matches(text).Count;
            if (emotes > 0)
            {
                metadata["emote-count"] = emotes;
                metadata["text-without-emotes"] = KickEmote.Replace(text, "");
            }
            return metadata;
        }

        /// <summary>
        /// Kick no manda un evento "fulfilled" aparte (confirmado probando
        /// contra una cuenta real, 7 ago 2026) — se dispara la alerta con este
        /// mismo evento, igual que Twitch dispara con "...redemption.add" sin
        /// esperar ningun cambio de estado. Ver plan seccion 8, item 3.
        /// </summary>
        private async Task HandleRewardRedemptionAsync(JsonElement payload)
        {
            try
            {
                if (!payload.TryGetProperty("broadcaster", out var broadcaster) ||
                    !broadcaster.TryGetProperty("user_id", out var broadcasterIdProp))
                {
                    _logger.LogWarning("[Kick Webhook] channel.reward.redemption.updated sin broadcaster, ignorado");
                    return;
                }

                var broadcasterId = broadcasterIdProp.ToString();
                var user = await _db.Users.FirstOrDefaultAsync(u => u.KickId == broadcasterId);
                if (user == null)
                {
                    _logger.LogWarning("[Kick Webhook] Canje para broadcaster {BroadcasterId} sin canal registrado", broadcasterId);
                    return;
                }

                var reward = payload.GetProperty("reward");
                var redeemer = payload.GetProperty("redeemer");

                // Cola de jugadores: solo el canje recién hecho («pending»). Kick vuelve a avisar cuando el canje se acepta o
                // rechaza (accepted / rejected), y eso no es un canje nuevo.
                var status = payload.TryGetProperty("status", out var statusProp) ? statusProp.GetString() : null;
                if (status == "pending" && payload.TryGetProperty("id", out var redemptionIdProp))
                {
                    try
                    {
                        await HttpContext.RequestServices.GetRequiredService<Decatron.Services.PlayerQueue.PlayerQueueRewards>().OnRedemptionAsync(
                            "kick", broadcasterId, reward.GetProperty("id").GetString() ?? "", redemptionIdProp.ToString(),
                            redeemer.TryGetProperty("user_id", out var rid) ? rid.ToString() : "",
                            redeemer.TryGetProperty("username", out var run) ? run.GetString() ?? "" : "",
                            redeemer.TryGetProperty("username", out var rdn) ? rdn.GetString() : null,
                            payload.TryGetProperty("user_input", out var ui) ? ui.GetString() : null);
                    }
                    catch (Exception queueEx)
                    {
                        _logger.LogError(queueEx, "[Kick Webhook] Error en la cola de jugadores con un canje");
                    }
                }

                var redeemedAt = payload.TryGetProperty("redeemed_at", out var redeemedAtProp)
                    && DateTimeOffset.TryParse(redeemedAtProp.GetString(), out var parsedDate)
                        ? parsedDate
                        : DateTimeOffset.UtcNow;

                await _soundAlertTriggerService.TriggerAsync(new SoundAlertRedemption(
                    ChannelUserId: user.Id,
                    OverlayGroupKey: user.KickId!,
                    RewardId: reward.GetProperty("id").GetString() ?? "",
                    RewardTitle: reward.GetProperty("title").GetString() ?? "",
                    RedeemerUsername: redeemer.GetProperty("username").GetString() ?? "",
                    RedeemerId: redeemer.TryGetProperty("user_id", out var redeemerIdProp) ? redeemerIdProp.ToString() : null,
                    RedeemedAt: redeemedAt,
                    RedemptionId: payload.TryGetProperty("id", out var canjeId) ? canjeId.ToString() : null));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[Kick Webhook] Error procesando channel.reward.redemption.updated");
            }
        }

        private async Task<bool> VerifySignatureAsync(string rawBody)
        {
            if (!Request.Headers.TryGetValue("Kick-Event-Message-Id", out var messageId) ||
                !Request.Headers.TryGetValue("Kick-Event-Message-Timestamp", out var timestamp) ||
                !Request.Headers.TryGetValue("Kick-Event-Signature", out var signatureHeader))
            {
                return false;
            }

            byte[] signatureBytes;
            try
            {
                signatureBytes = Convert.FromBase64String(signatureHeader!);
            }
            catch
            {
                return false;
            }

            var signedString = $"{messageId}.{timestamp}.{rawBody}";
            var publicKeyPem = await GetPublicKeyAsync();

            using var rsa = RSA.Create();
            rsa.ImportFromPem(publicKeyPem);

            return rsa.VerifyData(
                Encoding.UTF8.GetBytes(signedString),
                signatureBytes,
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1);
        }

        private async Task<string> GetPublicKeyAsync()
        {
            if (_cachedPublicKeyPem != null)
                return _cachedPublicKeyPem;

            await _publicKeyLock.WaitAsync();
            try
            {
                if (_cachedPublicKeyPem != null)
                    return _cachedPublicKeyPem;

                var client = _httpClientFactory.CreateClient();
                var response = await client.GetStringAsync("https://api.kick.com/public/v1/public-key");
                using var doc = JsonDocument.Parse(response);
                _cachedPublicKeyPem = doc.RootElement.GetProperty("data").GetProperty("public_key").GetString();
                return _cachedPublicKeyPem!;
            }
            finally
            {
                _publicKeyLock.Release();
            }
        }
    }
}
