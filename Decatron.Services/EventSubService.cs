using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Decatron.Services
{
    /// <summary>
    /// Transporte usado al crear una suscripción EventSub. "Conduit" no lleva session_id:
    /// la asociación shard-sesión se hace aparte vía UpdateConduitShardsAsync.
    /// </summary>
    public enum EventSubTransportMode
    {
        Webhook,
        Conduit
    }

    public class EventSubService
    {
        private readonly IConfiguration _configuration;
        private readonly Decatron.Core.Interfaces.ICredentialProvider _credentials;
        private readonly ILogger<EventSubService> _logger;
        private readonly HttpClient _httpClient;
        private readonly Decatron.Services.Tenancy.TenantAppTokens? _tenantAppTokens;
        private readonly Decatron.Core.Interfaces.ITenantCredentialStore? _tenantStore;

        public EventSubService(
            IConfiguration configuration,
            ILogger<EventSubService> logger,
            HttpClient httpClient,
            Decatron.Core.Interfaces.ICredentialProvider credentials,
            Decatron.Services.Tenancy.TenantAppTokens? tenantAppTokens = null,
            Decatron.Core.Interfaces.ITenantCredentialStore? tenantStore = null)
        {
            _tenantAppTokens = tenantAppTokens;
            _tenantStore = tenantStore;
            _credentials = credentials;
            _configuration = configuration;
            _logger = logger;
            _httpClient = httpClient;
        }

        /// <summary>
        /// App Access Token con el que se llama a EventSub. Plataforma (Fase 4, paso 7a): el tenant #1 sigue leyendo bot_tokens como siempre;
        /// otro tenant usa el token de SU app. bot_tokens no filtra por tenant: un tenant ≠ 1 JAMAS debe llegar a esa consulta.
        /// </summary>
        private async Task<string> GetBotAppAccessTokenAsync()
        {
            var tenant = Decatron.Core.Interfaces.TenantAmbient.Current ?? 1;
            if (tenant == 1) return await GetLegacyBotAppAccessTokenAsync();
            var token = _tenantAppTokens is null ? null : await _tenantAppTokens.GetAsync();
            if (string.IsNullOrEmpty(token)) throw new Decatron.Core.Interfaces.CredentialsNotConfiguredException(tenant, "el token de app de Twitch");
            return token;
        }

        /// <summary>Obtiene el App Access Token del bot desde la tabla bot_tokens (tenant #1)</summary>
        private async Task<string> GetLegacyBotAppAccessTokenAsync()
        {
            try
            {
                var connectionString = _configuration.GetConnectionString("DefaultConnection");
                using var connection = Decatron.Core.Interfaces.TenantNpgsql.Create(connectionString);
                await connection.OpenAsync();

                const string query = @"
                    SELECT access_token, token_expiration
                    FROM bot_tokens
                    WHERE is_active = true
                    ORDER BY updated_at DESC
                    LIMIT 1";

                using var command = new NpgsqlCommand(query, connection);
                using var reader = await command.ExecuteReaderAsync();

                if (await reader.ReadAsync())
                {
                    var rawToken = reader.GetString(0);
                    var accessToken = Decatron.Data.Encryption.TokenEncryption.Decrypt(rawToken, Decatron.Data.Encryption.TokenEncryption.KeyFrom(_configuration));
                    var expiration = reader.IsDBNull(1) ? (DateTime?)null : reader.GetDateTime(1);

                    // OJO: token_expiration NO es la expiración del App Access Token.
                    // BotTokenRefreshService la pisa cada vez que renueva el ChatToken
                    // (user token de ~4h), así que acá refleja ese otro token. El App
                    // Access Token (client_credentials, ~60 días) se valida contra
                    // Twitch cada 30 min en RefreshExpiringTokensAsync. Antes esto
                    // tiraba excepción cuando el ChatToken vencía, y en esa ventana
                    // ningún shard del conduit podía re-asociarse tras una reconexión
                    // (incidente 2026-09-11: 20 de 30 shards muertos hasta reiniciar).
                    if (expiration.HasValue && expiration.Value <= DateTime.UtcNow)
                    {
                        _logger.LogDebug("bot_tokens.token_expiration ya pasó ({Expiration:u}); es la del ChatToken, se usa el App Access Token igual", expiration.Value);
                    }

                    return accessToken;
                }

                throw new InvalidOperationException("No se encontró App Access Token del bot en la base de datos");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error obteniendo App Access Token del bot");
                throw;
            }
        }

        /// <summary>
        /// Obtiene el User Access Token del broadcaster desde la tabla users
        /// </summary>
        private async Task<string> GetUserAccessTokenAsync(string broadcasterUserId)
        {
            try
            {
                var connectionString = _configuration.GetConnectionString("DefaultConnection");
                using var connection = Decatron.Core.Interfaces.TenantNpgsql.Create(connectionString);
                await connection.OpenAsync();

                const string query = @"
                    SELECT access_token, token_expiration
                    FROM users
                    WHERE twitch_id = @twitchId
                    AND is_active = true
                    LIMIT 1";

                using var command = new NpgsqlCommand(query, connection);
                command.Parameters.AddWithValue("@twitchId", broadcasterUserId);
                using var reader = await command.ExecuteReaderAsync();

                if (await reader.ReadAsync())
                {
                    var rawToken = reader.GetString(0);
                    var accessToken = Decatron.Data.Encryption.TokenEncryption.Decrypt(rawToken, Decatron.Data.Encryption.TokenEncryption.KeyFrom(_configuration));
                    var expiration = reader.IsDBNull(1) ? (DateTime?)null : reader.GetDateTime(1);

                    // Verificar si el token está expirado
                    if (expiration.HasValue && expiration.Value <= DateTime.UtcNow)
                    {
                        _logger.LogWarning($"User Access Token del broadcaster {broadcasterUserId} está expirado. Debe refrescarse.");
                        throw new InvalidOperationException("User Access Token expirado");
                    }

                    return accessToken;
                }

                throw new InvalidOperationException($"No se encontró User Access Token para broadcaster {broadcasterUserId} en la base de datos");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error obteniendo User Access Token para broadcaster {broadcasterUserId}");
                throw;
            }
        }

        /// <summary>
        /// Construye el payload y hace el POST a /helix/eventsub/subscriptions.
        /// Único punto donde se arma una suscripción, sea webhook o conduit — antes
        /// esto estaba duplicado en 10 métodos casi idénticos.
        /// </summary>
        private async Task<EventSubSubscriptionResult> CreateSubscriptionAsync(
            string type,
            string version,
            object condition,
            EventSubTransportMode transportMode,
            string conduitId = null)
        {
            try
            {
                var accessToken = await GetBotAppAccessTokenAsync();
                var clientId = _credentials.GetTwitchApp().ClientId;
                object transport;

                if (transportMode == EventSubTransportMode.Conduit)
                {
                    if (string.IsNullOrEmpty(conduitId))
                    {
                        throw new InvalidOperationException("conduitId es obligatorio para transporte conduit");
                    }

                    transport = new { method = "conduit", conduit_id = conduitId };
                }
                else
                {
                    var webhookUrl = _credentials.GetTwitchApp().WebhookCallbackUrl;
                    var webhookSecret = _credentials.GetTwitchApp().WebhookSecret;

                    if (string.IsNullOrEmpty(webhookUrl))
                    {
                        throw new InvalidOperationException("WebhookCallbackUrl no configurado en appsettings.json");
                    }

                    if (string.IsNullOrEmpty(webhookSecret))
                    {
                        throw new InvalidOperationException("WebhookSecret no configurado en appsettings.json");
                    }

                    transport = new { method = "webhook", callback = webhookUrl, secret = webhookSecret };
                }

                var payload = new { type, version, condition, transport };
                var jsonContent = JsonSerializer.Serialize(payload);
                var content = new StringContent(jsonContent, Encoding.UTF8, "application/json");

                var request = new HttpRequestMessage(HttpMethod.Post, "https://api.twitch.tv/helix/eventsub/subscriptions")
                {
                    Content = content
                };

                request.Headers.Add("Client-ID", clientId);
                request.Headers.Add("Authorization", $"Bearer {accessToken}");

                var response = await _httpClient.SendAsync(request);
                var responseBody = await response.Content.ReadAsStringAsync();

                if (response.IsSuccessStatusCode)
                {
                    _logger.LogInformation($"✅ Suscripción EventSub creada ({type}, transporte {transportMode}): {responseBody}");
                    return new EventSubSubscriptionResult
                    {
                        Success = true,
                        Message = "Suscripción creada exitosamente",
                        ResponseBody = responseBody
                    };
                }
                else
                {
                    _logger.LogError($"❌ Error al crear suscripción EventSub ({type}, transporte {transportMode}): {response.StatusCode} - {responseBody}");
                    return new EventSubSubscriptionResult
                    {
                        Success = false,
                        Message = $"Error: {response.StatusCode}",
                        ResponseBody = responseBody
                    };
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error al crear suscripción EventSub para {type}");
                return new EventSubSubscriptionResult
                {
                    Success = false,
                    Message = ex.Message,
                    ResponseBody = null
                };
            }
        }

        /// <summary>
        /// Registra una suscripción EventSub para channel.chat.message
        /// </summary>
        public async Task<EventSubSubscriptionResult> SubscribeToChatMessagesAsync(
            string broadcasterUserId,
            EventSubTransportMode transportMode = EventSubTransportMode.Webhook,
            string conduitId = null)
        {
            var accessToken = await GetBotAppAccessTokenAsync();
            var botUserId = await GetBotUserIdAsync(accessToken);

            return await CreateSubscriptionAsync(
                "channel.chat.message",
                "1",
                new { broadcaster_user_id = broadcasterUserId, user_id = botUserId },
                transportMode,
                conduitId);
        }

        /// <summary>
        /// Registra una suscripción EventSub para channel.channel_points_custom_reward_redemption.add
        /// </summary>
        public async Task<EventSubSubscriptionResult> SubscribeToChannelPointsRedemptionAsync(
            string broadcasterUserId,
            EventSubTransportMode transportMode = EventSubTransportMode.Webhook,
            string conduitId = null)
        {
            return await CreateSubscriptionAsync(
                "channel.channel_points_custom_reward_redemption.add",
                "1",
                new { broadcaster_user_id = broadcasterUserId },
                transportMode,
                conduitId);
        }

        /// <summary>
        /// Registra una suscripción EventSub para channel.follow
        /// </summary>
        public async Task<EventSubSubscriptionResult> SubscribeToFollowsAsync(
            string broadcasterUserId,
            string moderatorUserId,
            EventSubTransportMode transportMode = EventSubTransportMode.Webhook,
            string conduitId = null)
        {
            return await CreateSubscriptionAsync(
                "channel.follow",
                "2",
                new { broadcaster_user_id = broadcasterUserId, moderator_user_id = moderatorUserId },
                transportMode,
                conduitId);
        }

        /// <summary>
        /// Registra una suscripción EventSub para channel.cheer (Bits)
        /// El broadcaster debe tener scope bits:read autorizado, pero la suscripción se crea con App Access Token
        /// </summary>
        public async Task<EventSubSubscriptionResult> SubscribeToCheerAsync(
            string broadcasterUserId,
            EventSubTransportMode transportMode = EventSubTransportMode.Webhook,
            string conduitId = null)
        {
            return await CreateSubscriptionAsync(
                "channel.cheer",
                "1",
                new { broadcaster_user_id = broadcasterUserId },
                transportMode,
                conduitId);
        }

        /// <summary>
        /// Registra una suscripción EventSub para channel.subscribe (Subscriptions)
        /// </summary>
        public async Task<EventSubSubscriptionResult> SubscribeToSubscriptionsAsync(
            string broadcasterUserId,
            EventSubTransportMode transportMode = EventSubTransportMode.Webhook,
            string conduitId = null)
        {
            return await CreateSubscriptionAsync(
                "channel.subscribe",
                "1",
                new { broadcaster_user_id = broadcasterUserId },
                transportMode,
                conduitId);
        }

        /// <summary>
        /// Registra una suscripción EventSub para channel.subscription.message (Resubs).
        ///
        /// OJO: channel.subscribe NO cubre las resuscripciones, solo las suscripciones
        /// nuevas. Sin este tipo, un "se ha suscrito por 3 meses" nunca llega al bot y la
        /// alerta no salta. El manejador ya existía en TwitchWebhookController, pero nadie
        /// pedía el evento.
        /// </summary>
        public async Task<EventSubSubscriptionResult> SubscribeToResubMessagesAsync(
            string broadcasterUserId,
            EventSubTransportMode transportMode = EventSubTransportMode.Webhook,
            string conduitId = null)
        {
            return await CreateSubscriptionAsync(
                "channel.subscription.message",
                "1",
                new { broadcaster_user_id = broadcasterUserId },
                transportMode,
                conduitId);
        }

        /// <summary>
        /// Registra una suscripción EventSub para channel.subscription.gift (Gift Subscriptions)
        /// </summary>
        public async Task<EventSubSubscriptionResult> SubscribeToGiftSubsAsync(
            string broadcasterUserId,
            EventSubTransportMode transportMode = EventSubTransportMode.Webhook,
            string conduitId = null)
        {
            return await CreateSubscriptionAsync(
                "channel.subscription.gift",
                "1",
                new { broadcaster_user_id = broadcasterUserId },
                transportMode,
                conduitId);
        }

        /// <summary>
        /// Registra una suscripción EventSub para channel.raid
        /// </summary>
        public async Task<EventSubSubscriptionResult> SubscribeToRaidAsync(
            string toBroadcasterUserId,
            EventSubTransportMode transportMode = EventSubTransportMode.Webhook,
            string conduitId = null)
        {
            return await CreateSubscriptionAsync(
                "channel.raid",
                "1",
                new { to_broadcaster_user_id = toBroadcasterUserId },
                transportMode,
                conduitId);
        }

        /// <summary>
        /// Registra una suscripción EventSub para channel.hype_train.begin
        /// El broadcaster debe tener scope channel:read:hype_train autorizado, pero la suscripción se crea con App Access Token
        /// </summary>
        public async Task<EventSubSubscriptionResult> SubscribeToHypeTrainBeginAsync(
            string broadcasterUserId,
            EventSubTransportMode transportMode = EventSubTransportMode.Webhook,
            string conduitId = null)
        {
            return await CreateSubscriptionAsync(
                "channel.hype_train.begin",
                // Twitch retiró la versión 1: pedirla devolvía BadRequest y ningún
                // canal tenía hype trains registrados.
                "2",
                new { broadcaster_user_id = broadcasterUserId },
                transportMode,
                conduitId);
        }

        /// <summary>
        /// Registra channel.hype_train.progress o channel.hype_train.end (versión 2, como el begin). Sin progress las
        /// alertas de los niveles 2 a 5 nunca salían; sin end, la de "hype train completado" tampoco.
        /// </summary>
        public async Task<EventSubSubscriptionResult> EnsureHypeTrainStageSubscriptionAsync(
            string broadcasterUserId,
            string stage,
            EventSubTransportMode transportMode = EventSubTransportMode.Webhook,
            string conduitId = null)
        {
            var type = $"channel.hype_train.{stage}";
            try
            {
                if (await HasActiveSubscriptionAsync(broadcasterUserId, type))
                    return new EventSubSubscriptionResult { Success = true, Message = $"Suscripción {type} ya existe", ResponseBody = null };
                return await CreateSubscriptionAsync(type, "2", new { broadcaster_user_id = broadcasterUserId }, transportMode, conduitId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error asegurando suscripción {type} para broadcaster {broadcasterUserId}");
                return new EventSubSubscriptionResult { Success = false, Message = ex.Message, ResponseBody = null };
            }
        }

        /// <summary>
        /// Lista todas las suscripciones EventSub activas, recorriendo la paginación de Helix.
        /// Sin esto solo se ven las primeras 100 (el máximo por página) de las 400+ que ya
        /// existen — bug detectado el 6 de agosto de 2026, ver roadmap sección 2.1.
        /// </summary>
        public async Task<EventSubSubscriptionListResult> ListSubscriptionsAsync()
        {
            const int maxPages = 50; // 50 * 100 = 5000 suscripciones, tope de seguridad ante un cursor que no avance
            try
            {
                var accessToken = await GetBotAppAccessTokenAsync();
                var clientId = _credentials.GetTwitchApp().ClientId;

                var allData = new List<JsonElement>();
                string cursor = null;
                JsonElement? lastPage = null;
                var page = 0;

                do
                {
                    var url = "https://api.twitch.tv/helix/eventsub/subscriptions?first=100";
                    if (!string.IsNullOrEmpty(cursor))
                        url += $"&after={Uri.EscapeDataString(cursor)}";

                    var request = new HttpRequestMessage(HttpMethod.Get, url);
                    request.Headers.Add("Client-ID", clientId);
                    request.Headers.Add("Authorization", $"Bearer {accessToken}");

                    var response = await _httpClient.SendAsync(request);
                    var responseBody = await response.Content.ReadAsStringAsync();

                    if (!response.IsSuccessStatusCode)
                    {
                        _logger.LogError($"❌ Error al listar suscripciones EventSub: {response.StatusCode} - {responseBody}");
                        return new EventSubSubscriptionListResult
                        {
                            Success = false,
                            Message = $"Error: {response.StatusCode}",
                            ResponseBody = responseBody
                        };
                    }

                    var parsed = JsonSerializer.Deserialize<JsonElement>(responseBody);
                    lastPage = parsed;

                    foreach (var item in parsed.GetProperty("data").EnumerateArray())
                        allData.Add(item);

                    cursor = parsed.TryGetProperty("pagination", out var pagination)
                        && pagination.TryGetProperty("cursor", out var cursorProp)
                        ? cursorProp.GetString()
                        : null;

                    page++;
                } while (!string.IsNullOrEmpty(cursor) && page < maxPages);

                if (page >= maxPages && !string.IsNullOrEmpty(cursor))
                    _logger.LogWarning($"⚠️ ListSubscriptionsAsync cortó la paginación en {maxPages} páginas ({allData.Count} suscripciones) sin agotar el cursor");

                var merged = new
                {
                    total = lastPage.Value.TryGetProperty("total", out var totalProp) ? totalProp.GetInt32() : allData.Count,
                    data = allData,
                    total_cost = lastPage.Value.TryGetProperty("total_cost", out var costProp) ? costProp.GetInt32() : (int?)null,
                    max_total_cost = lastPage.Value.TryGetProperty("max_total_cost", out var maxCostProp) ? maxCostProp.GetInt32() : (int?)null
                };

                _logger.LogInformation($"✅ Lista de suscripciones EventSub obtenida exitosamente ({allData.Count} en {page} página(s))");
                return new EventSubSubscriptionListResult
                {
                    Success = true,
                    Message = "Lista obtenida exitosamente",
                    ResponseBody = JsonSerializer.Serialize(merged)
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al listar suscripciones EventSub");
                return new EventSubSubscriptionListResult
                {
                    Success = false,
                    Message = ex.Message,
                    ResponseBody = null
                };
            }
        }

        /// <summary>Avisos de Twitch que mantienen al día la tabla de roles de los espectadores (Biblioteca de sonidos F4.5a).</summary>
        public static readonly string[] ViewerRoleEventTypes =
        {
            "channel.subscribe", "channel.subscription.end",
            "channel.vip.add", "channel.vip.remove",
            "channel.moderator.add", "channel.moderator.remove",
        };

        /// <summary>
        /// Crea los avisos de roles que le falten a un canal (los que ya existen no se tocan). Lista solo las suscripciones de ese
        /// canal (filtro user_id de Twitch) y usa el conduit si hay; si no, webhook, igual que EventSubBackgroundService.
        /// Devuelve los tipos que no se pudieron crear (por ejemplo, el streamer no dio el permiso).
        /// </summary>
        public Task<(bool Ok, List<string> Missing, string? Error)> EnsureViewerRoleEventsAsync(string broadcasterUserId) =>
            EnsureTypesAsync(broadcasterUserId, ViewerRoleEventTypes, null, null, null);

        /// <summary>Borrados del chat (mensaje, persona expulsada o chat limpiado): el overlay de chat quita lo que Twitch quita.</summary>
        public static readonly string[] ChatRemovalEventTypes = { "channel.chat.message_delete", "channel.chat.clear_user_messages", "channel.chat.clear" };

        /// <summary>Crea los avisos de borrados que falten. Piden el mismo permiso que <c>channel.chat.message</c>: si ese existe, estos también se pueden crear.</summary>
        public async Task<EventSubSubscriptionResult> EnsureChatRemovalEventsAsync(string broadcasterUserId, EventSubTransportMode? transportMode = null, string? conduitId = null)
        {
            string? botUserId;
            try { botUserId = await GetBotUserIdAsync(await GetBotAppAccessTokenAsync()); }
            catch (Exception ex) { return new EventSubSubscriptionResult { Success = false, Message = ex.Message }; }
            var r = await EnsureTypesAsync(broadcasterUserId, ChatRemovalEventTypes, botUserId, transportMode, conduitId);
            return new EventSubSubscriptionResult { Success = r.Ok, Message = r.Ok ? "ok" : $"{r.Error}: {string.Join(",", r.Missing)}" };
        }

        /// <param name="chatUserId">El bot, para los tipos de chat (su condición lleva también user_id); null para los demás.</param>
        private async Task<(bool Ok, List<string> Missing, string? Error)> EnsureTypesAsync(string broadcasterUserId, string[] types, string? chatUserId, EventSubTransportMode? transportMode, string? conduitId)
        {
            var missing = new List<string>();
            try
            {
                var accessToken = await GetBotAppAccessTokenAsync();
                var clientId = _credentials.GetTwitchApp().ClientId;
                var existing = new HashSet<string>(StringComparer.Ordinal);
                string? cursor = null;
                for (var page = 0; page < 10; page++)
                {
                    var url = $"https://api.twitch.tv/helix/eventsub/subscriptions?user_id={Uri.EscapeDataString(broadcasterUserId)}&first=100";
                    if (!string.IsNullOrEmpty(cursor)) url += $"&after={Uri.EscapeDataString(cursor)}";
                    using var request = new HttpRequestMessage(HttpMethod.Get, url);
                    request.Headers.Add("Client-ID", clientId);
                    request.Headers.Add("Authorization", $"Bearer {accessToken}");
                    using var response = await _httpClient.SendAsync(request);
                    var body = await response.Content.ReadAsStringAsync();
                    if (!response.IsSuccessStatusCode)
                        return (false, new List<string>(types), $"list {(int)response.StatusCode}");
                    var json = JsonSerializer.Deserialize<JsonElement>(body);
                    foreach (var s in json.GetProperty("data").EnumerateArray())
                    {
                        var status = s.GetProperty("status").GetString();
                        if (status != "enabled" && status != "webhook_callback_verification_pending") continue;
                        var cond = s.GetProperty("condition");
                        if (cond.TryGetProperty("broadcaster_user_id", out var b) && b.GetString() == broadcasterUserId
                            && (chatUserId == null || (cond.TryGetProperty("user_id", out var cu) && cu.GetString() == chatUserId)))
                            existing.Add(s.GetProperty("type").GetString() ?? "");
                    }
                    cursor = json.TryGetProperty("pagination", out var p) && p.TryGetProperty("cursor", out var c) ? c.GetString() : null;
                    if (string.IsNullOrEmpty(cursor)) break;
                }

                var toCreate = types.Where(t => !existing.Contains(t)).ToList();
                if (toCreate.Count == 0) return (true, missing, null);

                var mode = transportMode ?? EventSubTransportMode.Webhook;
                var conduits = transportMode == null ? await GetConduitsAsync() : null;
                if (conduits is { Success: true } && !string.IsNullOrEmpty(conduits.ResponseBody))
                {
                    var data = JsonSerializer.Deserialize<JsonElement>(conduits.ResponseBody).GetProperty("data");
                    if (data.GetArrayLength() > 0) { conduitId = data[0].GetProperty("id").GetString(); mode = EventSubTransportMode.Conduit; }
                }

                foreach (var type in toCreate)
                {
                    object condition = chatUserId == null ? new { broadcaster_user_id = broadcasterUserId } : new { broadcaster_user_id = broadcasterUserId, user_id = chatUserId };
                    var r = await CreateSubscriptionAsync(type, "1", condition, mode, conduitId);
                    if (!r.Success) missing.Add(type);
                }
                return (missing.Count == 0, missing, missing.Count == 0 ? null : "create");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error asegurando avisos ({Types}) para broadcaster {Broadcaster}", string.Join(",", types), broadcasterUserId);
                return (false, new List<string>(types), "exception");
            }
        }

        /// <summary>
        /// Elimina una suscripción EventSub por ID
        /// </summary>
        public async Task<EventSubSubscriptionResult> DeleteSubscriptionAsync(string subscriptionId)
        {
            try
            {
                var accessToken = await GetBotAppAccessTokenAsync();
                var clientId = _credentials.GetTwitchApp().ClientId;

                var request = new HttpRequestMessage(HttpMethod.Delete, $"https://api.twitch.tv/helix/eventsub/subscriptions?id={subscriptionId}");
                request.Headers.Add("Client-ID", clientId);
                request.Headers.Add("Authorization", $"Bearer {accessToken}");

                var response = await _httpClient.SendAsync(request);

                if (response.IsSuccessStatusCode)
                {
                    _logger.LogInformation($"✅ Suscripción EventSub eliminada: {subscriptionId}");
                    return new EventSubSubscriptionResult
                    {
                        Success = true,
                        Message = "Suscripción eliminada exitosamente",
                        ResponseBody = null
                    };
                }
                else
                {
                    var responseBody = await response.Content.ReadAsStringAsync();
                    _logger.LogError($"❌ Error al eliminar suscripción EventSub: {response.StatusCode} - {responseBody}");
                    return new EventSubSubscriptionResult
                    {
                        Success = false,
                        Message = $"Error: {response.StatusCode}",
                        ResponseBody = responseBody
                    };
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al eliminar suscripción EventSub");
                return new EventSubSubscriptionResult
                {
                    Success = false,
                    Message = ex.Message,
                    ResponseBody = null
                };
            }
        }

        /// <summary>
        /// Verifica si ya existe una suscripción activa para un broadcaster.
        ///
        /// "webhook_callback_verification_pending" es un estado exclusivo del transporte
        /// webhook. Las suscripciones por conduit no pasan por ese paso — deberían quedar
        /// "enabled" directamente si el conduit ya tiene shards con sesión asociada. Si
        /// durante la migración (Fase B.4) aparece algún otro estado transitorio para
        /// conduit, se verá en este log y hay que sumarlo aquí.
        /// </summary>
        public async Task<bool> HasActiveSubscriptionAsync(string broadcasterUserId, string eventType = "channel.chat.message")
        {
            try
            {
                var result = await ListSubscriptionsAsync();

                if (!result.Success || string.IsNullOrEmpty(result.ResponseBody))
                    return false;

                var json = JsonSerializer.Deserialize<JsonElement>(result.ResponseBody);
                var data = json.GetProperty("data");

                foreach (var subscription in data.EnumerateArray())
                {
                    var type = subscription.GetProperty("type").GetString();
                    var status = subscription.GetProperty("status").GetString();

                    if (type != eventType)
                        continue;

                    if (status != "enabled" && status != "webhook_callback_verification_pending")
                    {
                        _logger.LogWarning($"Suscripción {eventType} encontrada con estado no reconocido: {status}");
                        continue;
                    }

                    var condition = subscription.GetProperty("condition");

                    // channel.raid usa to_broadcaster_user_id en lugar de broadcaster_user_id
                    string subBroadcasterId = null;
                    if (eventType == "channel.raid")
                    {
                        if (condition.TryGetProperty("to_broadcaster_user_id", out var toId))
                            subBroadcasterId = toId.GetString();
                    }
                    else
                    {
                        if (condition.TryGetProperty("broadcaster_user_id", out var broadcasterId))
                            subBroadcasterId = broadcasterId.GetString();
                    }

                    if (subBroadcasterId == broadcasterUserId)
                    {
                        _logger.LogInformation($"✅ Suscripción {eventType} ya existe para broadcaster {broadcasterUserId}");
                        return true;
                    }
                }

                return false;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error verificando suscripción para broadcaster {broadcasterUserId}");
                return false;
            }
        }

        /// <summary>
        /// Suscripción a conduit.shard.disabled: no es por broadcaster, es por client_id.
        /// Twitch la manda cuando deshabilita un shard (websocket caído, etc.) — sin esto
        /// no hay forma de saber cuándo un shard deja de recibir eventos salvo que nuestro
        /// propio cliente detecte la desconexión primero. Se crea una sola vez por conduit.
        /// </summary>
        public async Task<EventSubSubscriptionResult> EnsureConduitShardDisabledSubscriptionAsync(string conduitId)
        {
            try
            {
                var clientId = _credentials.GetTwitchApp().ClientId;
                var result = await ListSubscriptionsAsync();

                if (result.Success && !string.IsNullOrEmpty(result.ResponseBody))
                {
                    var json = JsonSerializer.Deserialize<JsonElement>(result.ResponseBody);
                    var data = json.GetProperty("data");

                    foreach (var subscription in data.EnumerateArray())
                    {
                        var type = subscription.GetProperty("type").GetString();
                        var status = subscription.GetProperty("status").GetString();
                        if (type != "conduit.shard.disabled" || status != "enabled")
                            continue;

                        var condition = subscription.GetProperty("condition");
                        if (condition.TryGetProperty("client_id", out var cid) && cid.GetString() == clientId)
                        {
                            _logger.LogInformation("✅ Suscripción conduit.shard.disabled ya existe, omitiendo");
                            return new EventSubSubscriptionResult { Success = true, Message = "Suscripción ya existe", ResponseBody = null };
                        }
                    }
                }

                return await CreateSubscriptionAsync(
                    "conduit.shard.disabled",
                    "1",
                    new { client_id = clientId },
                    EventSubTransportMode.Conduit,
                    conduitId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error asegurando suscripción conduit.shard.disabled");
                return new EventSubSubscriptionResult { Success = false, Message = ex.Message, ResponseBody = null };
            }
        }

        /// <summary>
        /// Registra suscripción solo si no existe
        /// </summary>
        public async Task<EventSubSubscriptionResult> EnsureSubscriptionAsync(
            string broadcasterUserId,
            EventSubTransportMode transportMode = EventSubTransportMode.Webhook,
            string conduitId = null)
        {
            try
            {
                var hasSubscription = await HasActiveSubscriptionAsync(broadcasterUserId);

                if (hasSubscription)
                {
                    _logger.LogInformation($"⏭️ Suscripción ya existe para broadcaster {broadcasterUserId}, omitiendo");
                    return new EventSubSubscriptionResult
                    {
                        Success = true,
                        Message = "Suscripción ya existe",
                        ResponseBody = null
                    };
                }

                return await SubscribeToChatMessagesAsync(broadcasterUserId, transportMode, conduitId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error asegurando suscripción para broadcaster {broadcasterUserId}");
                return new EventSubSubscriptionResult
                {
                    Success = false,
                    Message = ex.Message,
                    ResponseBody = null
                };
            }
        }

        /// <summary>
        /// Registra suscripción de channel points solo si no existe
        /// </summary>
        public async Task<EventSubSubscriptionResult> EnsureChannelPointsSubscriptionAsync(
            string broadcasterUserId,
            EventSubTransportMode transportMode = EventSubTransportMode.Webhook,
            string conduitId = null)
        {
            try
            {
                var hasSubscription = await HasActiveSubscriptionAsync(broadcasterUserId, "channel.channel_points_custom_reward_redemption.add");

                if (hasSubscription)
                {
                    _logger.LogInformation($"⏭️ Suscripción de channel points ya existe para broadcaster {broadcasterUserId}, omitiendo");
                    return new EventSubSubscriptionResult
                    {
                        Success = true,
                        Message = "Suscripción de channel points ya existe",
                        ResponseBody = null
                    };
                }

                return await SubscribeToChannelPointsRedemptionAsync(broadcasterUserId, transportMode, conduitId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error asegurando suscripción de channel points para broadcaster {broadcasterUserId}");
                return new EventSubSubscriptionResult
                {
                    Success = false,
                    Message = ex.Message,
                    ResponseBody = null
                };
            }
        }

        /// <summary>
        /// Registra suscripción de follows solo si no existe
        /// </summary>
        public async Task<EventSubSubscriptionResult> EnsureFollowsSubscriptionAsync(
            string broadcasterUserId,
            EventSubTransportMode transportMode = EventSubTransportMode.Webhook,
            string conduitId = null)
        {
            try
            {
                var hasSubscription = await HasActiveSubscriptionAsync(broadcasterUserId, "channel.follow");

                if (hasSubscription)
                {
                    _logger.LogInformation($"⏭️ Suscripción de follows ya existe para broadcaster {broadcasterUserId}, omitiendo");
                    return new EventSubSubscriptionResult
                    {
                        Success = true,
                        Message = "Suscripción de follows ya existe",
                        ResponseBody = null
                    };
                }

                // moderator_user_id = broadcaster_user_id
                return await SubscribeToFollowsAsync(broadcasterUserId, broadcasterUserId, transportMode, conduitId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error asegurando suscripción de follows para broadcaster {broadcasterUserId}");
                return new EventSubSubscriptionResult
                {
                    Success = false,
                    Message = ex.Message,
                    ResponseBody = null
                };
            }
        }

        /// <summary>
        /// Id de usuario del bot. Tenant #1: bot_tokens como siempre; otro tenant: el de SU cuenta de bot (almacén), o falla cerrado.
        /// </summary>
        private async Task<string> GetBotUserIdAsync(string accessToken)
        {
            var tenant = Decatron.Core.Interfaces.TenantAmbient.Current ?? 1;
            if (tenant == 1) return await GetLegacyBotUserIdAsync(accessToken);
            var bot = _tenantStore is null ? null : await _tenantStore.GetTwitchBotAsync(tenant);
            if (bot is null) throw new Decatron.Core.Interfaces.CredentialsNotConfiguredException(tenant, "la cuenta de bot de Twitch");
            return bot.TwitchId;
        }

        /// <summary>Obtiene el bot_twitch_id desde la tabla bot_tokens (tenant #1)</summary>
        private async Task<string> GetLegacyBotUserIdAsync(string accessToken)
        {
            try
            {
                // Primero intentar obtener desde la base de datos
                var connectionString = _configuration.GetConnectionString("DefaultConnection");
                using var connection = Decatron.Core.Interfaces.TenantNpgsql.Create(connectionString);
                await connection.OpenAsync();

                const string query = @"
                    SELECT bot_twitch_id
                    FROM bot_tokens
                    WHERE is_active = true
                    ORDER BY updated_at DESC
                    LIMIT 1";

                using var command = new NpgsqlCommand(query, connection);
                var result = await command.ExecuteScalarAsync();

                if (result != null && !string.IsNullOrEmpty(result.ToString()))
                {
                    return result.ToString();
                }

                // Si no está en BD, obtener desde la API de Twitch
                _logger.LogWarning("bot_twitch_id no encontrado en BD, obteniendo desde API de Twitch");
                var clientId = _credentials.GetTwitchApp().ClientId;

                var request = new HttpRequestMessage(HttpMethod.Get, "https://api.twitch.tv/helix/users");
                request.Headers.Add("Client-ID", clientId);
                request.Headers.Add("Authorization", $"Bearer {accessToken}");

                var response = await _httpClient.SendAsync(request);
                var responseBody = await response.Content.ReadAsStringAsync();

                if (response.IsSuccessStatusCode)
                {
                    var json = JsonSerializer.Deserialize<JsonElement>(responseBody);
                    var data = json.GetProperty("data");
                    if (data.GetArrayLength() > 0)
                    {
                        var userId = data[0].GetProperty("id").GetString();
                        _logger.LogInformation($"Bot User ID obtenido desde API: {userId}");
                        return userId;
                    }
                }

                throw new InvalidOperationException("No se pudo obtener bot_twitch_id");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error obteniendo bot_twitch_id");
                throw;
            }
        }

        // ============================================================================
        // MÉTODOS "ENSURE" PARA EVENTOS DEL TIMER
        // ============================================================================

        /// <summary>
        /// Registra suscripción de cheer (bits) solo si no existe
        /// </summary>
        public async Task<EventSubSubscriptionResult> EnsureCheerSubscriptionAsync(
            string broadcasterUserId,
            EventSubTransportMode transportMode = EventSubTransportMode.Webhook,
            string conduitId = null)
        {
            try
            {
                var hasSubscription = await HasActiveSubscriptionAsync(broadcasterUserId, "channel.cheer");
                if (hasSubscription)
                {
                    _logger.LogInformation($"⏭️ Suscripción de cheer ya existe para broadcaster {broadcasterUserId}, omitiendo");
                    return new EventSubSubscriptionResult { Success = true, Message = "Suscripción de cheer ya existe", ResponseBody = null };
                }
                return await SubscribeToCheerAsync(broadcasterUserId, transportMode, conduitId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error asegurando suscripción de cheer para broadcaster {broadcasterUserId}");
                return new EventSubSubscriptionResult { Success = false, Message = ex.Message, ResponseBody = null };
            }
        }

        /// <summary>
        /// Registra suscripción de subscriptions (subs) solo si no existe
        /// </summary>
        public async Task<EventSubSubscriptionResult> EnsureSubscriptionsSubscriptionAsync(
            string broadcasterUserId,
            EventSubTransportMode transportMode = EventSubTransportMode.Webhook,
            string conduitId = null)
        {
            try
            {
                var hasSubscription = await HasActiveSubscriptionAsync(broadcasterUserId, "channel.subscribe");
                if (hasSubscription)
                {
                    _logger.LogInformation($"⏭️ Suscripción de subscribe ya existe para broadcaster {broadcasterUserId}, omitiendo");
                    return new EventSubSubscriptionResult { Success = true, Message = "Suscripción de subscribe ya existe", ResponseBody = null };
                }
                return await SubscribeToSubscriptionsAsync(broadcasterUserId, transportMode, conduitId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error asegurando suscripción de subscribe para broadcaster {broadcasterUserId}");
                return new EventSubSubscriptionResult { Success = false, Message = ex.Message, ResponseBody = null };
            }
        }

        /// <summary>
        /// Registra suscripción de resubs (channel.subscription.message) solo si no existe
        /// </summary>
        public async Task<EventSubSubscriptionResult> EnsureResubMessagesSubscriptionAsync(
            string broadcasterUserId,
            EventSubTransportMode transportMode = EventSubTransportMode.Webhook,
            string conduitId = null)
        {
            try
            {
                var hasSubscription = await HasActiveSubscriptionAsync(broadcasterUserId, "channel.subscription.message");
                if (hasSubscription)
                {
                    _logger.LogInformation($"⏭️ Suscripción de resubs ya existe para broadcaster {broadcasterUserId}, omitiendo");
                    return new EventSubSubscriptionResult { Success = true, Message = "Suscripción de resubs ya existe", ResponseBody = null };
                }
                return await SubscribeToResubMessagesAsync(broadcasterUserId, transportMode, conduitId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error asegurando suscripción de resubs para broadcaster {broadcasterUserId}");
                return new EventSubSubscriptionResult { Success = false, Message = ex.Message, ResponseBody = null };
            }
        }

        /// <summary>
        /// Registra suscripción de gift subs solo si no existe
        /// </summary>
        public async Task<EventSubSubscriptionResult> EnsureGiftSubsSubscriptionAsync(
            string broadcasterUserId,
            EventSubTransportMode transportMode = EventSubTransportMode.Webhook,
            string conduitId = null)
        {
            try
            {
                var hasSubscription = await HasActiveSubscriptionAsync(broadcasterUserId, "channel.subscription.gift");
                if (hasSubscription)
                {
                    _logger.LogInformation($"⏭️ Suscripción de gift subs ya existe para broadcaster {broadcasterUserId}, omitiendo");
                    return new EventSubSubscriptionResult { Success = true, Message = "Suscripción de gift subs ya existe", ResponseBody = null };
                }
                return await SubscribeToGiftSubsAsync(broadcasterUserId, transportMode, conduitId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error asegurando suscripción de gift subs para broadcaster {broadcasterUserId}");
                return new EventSubSubscriptionResult { Success = false, Message = ex.Message, ResponseBody = null };
            }
        }

        /// <summary>
        /// Registra suscripción de raids solo si no existe
        /// </summary>
        public async Task<EventSubSubscriptionResult> EnsureRaidSubscriptionAsync(
            string broadcasterUserId,
            EventSubTransportMode transportMode = EventSubTransportMode.Webhook,
            string conduitId = null)
        {
            try
            {
                var hasSubscription = await HasActiveSubscriptionAsync(broadcasterUserId, "channel.raid");
                if (hasSubscription)
                {
                    _logger.LogInformation($"⏭️ Suscripción de raid ya existe para broadcaster {broadcasterUserId}, omitiendo");
                    return new EventSubSubscriptionResult { Success = true, Message = "Suscripción de raid ya existe", ResponseBody = null };
                }
                return await SubscribeToRaidAsync(broadcasterUserId, transportMode, conduitId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error asegurando suscripción de raid para broadcaster {broadcasterUserId}");
                return new EventSubSubscriptionResult { Success = false, Message = ex.Message, ResponseBody = null };
            }
        }

        /// <summary>
        /// Registra suscripción de hype train solo si no existe
        /// </summary>
        public async Task<EventSubSubscriptionResult> EnsureHypeTrainSubscriptionAsync(
            string broadcasterUserId,
            EventSubTransportMode transportMode = EventSubTransportMode.Webhook,
            string conduitId = null)
        {
            try
            {
                var hasSubscription = await HasActiveSubscriptionAsync(broadcasterUserId, "channel.hype_train.begin");
                if (hasSubscription)
                {
                    _logger.LogInformation($"⏭️ Suscripción de hype train ya existe para broadcaster {broadcasterUserId}, omitiendo");
                    return new EventSubSubscriptionResult { Success = true, Message = "Suscripción de hype train ya existe", ResponseBody = null };
                }
                return await SubscribeToHypeTrainBeginAsync(broadcasterUserId, transportMode, conduitId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error asegurando suscripción de hype train para broadcaster {broadcasterUserId}");
                return new EventSubSubscriptionResult { Success = false, Message = ex.Message, ResponseBody = null };
            }
        }

        // ── stream.online ─────────────────────────────────────────────────────────

        public async Task<EventSubSubscriptionResult> EnsureStreamOnlineSubscriptionAsync(
            string broadcasterUserId,
            EventSubTransportMode transportMode = EventSubTransportMode.Webhook,
            string conduitId = null)
        {
            try
            {
                var hasSubscription = await HasActiveSubscriptionAsync(broadcasterUserId, "stream.online");
                if (hasSubscription)
                {
                    _logger.LogInformation($"⏭️ Suscripción stream.online ya existe para broadcaster {broadcasterUserId}, omitiendo");
                    return new EventSubSubscriptionResult { Success = true, Message = "Suscripción stream.online ya existe", ResponseBody = null };
                }
                return await SubscribeToStreamEventAsync(broadcasterUserId, "stream.online", transportMode, conduitId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error asegurando suscripción stream.online para broadcaster {broadcasterUserId}");
                return new EventSubSubscriptionResult { Success = false, Message = ex.Message, ResponseBody = null };
            }
        }

        // ── channel.update (categoria/titulo) ─────────────────────────────────────
        // Game Overlays: detectar que juego esta jugando el canal. Version 2 del
        // evento, sin scope requerido. Agregado 18-09-2026 (Fase 1 paso 2 de
        // .dev/plans/GAME_OVERLAYS_PLAN.md).

        public async Task<EventSubSubscriptionResult> EnsureChannelUpdateSubscriptionAsync(
            string broadcasterUserId,
            EventSubTransportMode transportMode = EventSubTransportMode.Webhook,
            string conduitId = null)
        {
            try
            {
                var hasSubscription = await HasActiveSubscriptionAsync(broadcasterUserId, "channel.update");
                if (hasSubscription)
                    return new EventSubSubscriptionResult { Success = true, Message = "Suscripción channel.update ya existe", ResponseBody = null };

                return await CreateSubscriptionAsync(
                    "channel.update",
                    "2",
                    new { broadcaster_user_id = broadcasterUserId },
                    transportMode,
                    conduitId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error asegurando suscripción channel.update para broadcaster {broadcasterUserId}");
                return new EventSubSubscriptionResult { Success = false, Message = ex.Message, ResponseBody = null };
            }
        }

        // ── stream.offline ────────────────────────────────────────────────────────

        public async Task<EventSubSubscriptionResult> EnsureStreamOfflineSubscriptionAsync(
            string broadcasterUserId,
            EventSubTransportMode transportMode = EventSubTransportMode.Webhook,
            string conduitId = null)
        {
            try
            {
                var hasSubscription = await HasActiveSubscriptionAsync(broadcasterUserId, "stream.offline");
                if (hasSubscription)
                {
                    _logger.LogInformation($"⏭️ Suscripción stream.offline ya existe para broadcaster {broadcasterUserId}, omitiendo");
                    return new EventSubSubscriptionResult { Success = true, Message = "Suscripción stream.offline ya existe", ResponseBody = null };
                }
                return await SubscribeToStreamEventAsync(broadcasterUserId, "stream.offline", transportMode, conduitId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error asegurando suscripción stream.offline para broadcaster {broadcasterUserId}");
                return new EventSubSubscriptionResult { Success = false, Message = ex.Message, ResponseBody = null };
            }
        }

        /// <summary>
        /// Registra stream.online o stream.offline directamente, sin pasar por Ensure*
        /// (que no distingue transporte y por eso no sirve para forzar la migración a
        /// conduit de un tipo que ya tiene una suscripción webhook activa).
        /// </summary>
        public async Task<EventSubSubscriptionResult> SubscribeToStreamEventAsync(
            string broadcasterUserId,
            string eventType,
            EventSubTransportMode transportMode = EventSubTransportMode.Webhook,
            string conduitId = null)
        {
            return await CreateSubscriptionAsync(
                eventType,
                "1",
                new { broadcaster_user_id = broadcasterUserId },
                transportMode,
                conduitId);
        }

        // ============================================================================
        // CONDUITS
        // ============================================================================

        /// <summary>
        /// Crea un conduit nuevo con N shards. Solo debe llamarse si GetConduitsAsync()
        /// confirma que no existe ninguno todavía — un conduit persiste entre reinicios
        /// del bot, no hay que recrearlo cada vez que arranca el proceso.
        /// </summary>
        public async Task<EventSubConduitResult> CreateConduitAsync(int shardCount)
        {
            try
            {
                var accessToken = await GetBotAppAccessTokenAsync();
                var clientId = _credentials.GetTwitchApp().ClientId;

                var payload = new { shard_count = shardCount };
                var jsonContent = JsonSerializer.Serialize(payload);
                var content = new StringContent(jsonContent, Encoding.UTF8, "application/json");

                var request = new HttpRequestMessage(HttpMethod.Post, "https://api.twitch.tv/helix/eventsub/conduits")
                {
                    Content = content
                };
                request.Headers.Add("Client-ID", clientId);
                request.Headers.Add("Authorization", $"Bearer {accessToken}");

                var response = await _httpClient.SendAsync(request);
                var responseBody = await response.Content.ReadAsStringAsync();

                if (response.IsSuccessStatusCode)
                {
                    _logger.LogInformation($"✅ Conduit creado con {shardCount} shards: {responseBody}");
                    return new EventSubConduitResult { Success = true, Message = "Conduit creado exitosamente", ResponseBody = responseBody };
                }

                _logger.LogError($"❌ Error al crear conduit: {response.StatusCode} - {responseBody}");
                return new EventSubConduitResult { Success = false, Message = $"Error: {response.StatusCode}", ResponseBody = responseBody };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al crear conduit");
                return new EventSubConduitResult { Success = false, Message = ex.Message, ResponseBody = null };
            }
        }

        /// <summary>
        /// Lista los conduits existentes de este client_id. Twitch permite máximo 5
        /// conduits habilitados por cliente — este es el mecanismo para reusar el que
        /// ya existe en vez de crear uno nuevo en cada reinicio.
        /// </summary>
        public async Task<EventSubConduitResult> GetConduitsAsync()
        {
            try
            {
                var accessToken = await GetBotAppAccessTokenAsync();
                var clientId = _credentials.GetTwitchApp().ClientId;

                var request = new HttpRequestMessage(HttpMethod.Get, "https://api.twitch.tv/helix/eventsub/conduits");
                request.Headers.Add("Client-ID", clientId);
                request.Headers.Add("Authorization", $"Bearer {accessToken}");

                var response = await _httpClient.SendAsync(request);
                var responseBody = await response.Content.ReadAsStringAsync();

                if (response.IsSuccessStatusCode)
                {
                    return new EventSubConduitResult { Success = true, Message = "Lista de conduits obtenida", ResponseBody = responseBody };
                }

                _logger.LogError($"❌ Error al listar conduits: {response.StatusCode} - {responseBody}");
                return new EventSubConduitResult { Success = false, Message = $"Error: {response.StatusCode}", ResponseBody = responseBody };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al listar conduits");
                return new EventSubConduitResult { Success = false, Message = ex.Message, ResponseBody = null };
            }
        }

        /// <summary>
        /// Estado de cada shard del conduit según Twitch (id, status). Es la única fuente real:
        /// un shard puede estar "websocket_failed_ping_pong" mientras el cliente local cree que
        /// sigue conectado y las suscripciones sigan "enabled" (incidentes 2026-09-11 y 2026-10-31).
        /// Devuelve null si la consulta falla.
        /// </summary>
        public async Task<List<(string Id, string Status)>?> GetConduitShardsAsync(string conduitId)
        {
            try
            {
                var accessToken = await GetBotAppAccessTokenAsync();
                var clientId = _credentials.GetTwitchApp().ClientId;

                var request = new HttpRequestMessage(HttpMethod.Get,
                    $"https://api.twitch.tv/helix/eventsub/conduits/shards?conduit_id={Uri.EscapeDataString(conduitId)}&first=100");
                request.Headers.Add("Client-ID", clientId);
                request.Headers.Add("Authorization", $"Bearer {accessToken}");

                var response = await _httpClient.SendAsync(request);
                var body = await response.Content.ReadAsStringAsync();

                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogError($"❌ Error al listar shards del conduit {conduitId}: {response.StatusCode} - {body}");
                    return null;
                }

                var result = new List<(string, string)>();
                foreach (var s in JsonDocument.Parse(body).RootElement.GetProperty("data").EnumerateArray())
                    result.Add((s.GetProperty("id").GetString() ?? "", s.GetProperty("status").GetString() ?? ""));
                return result;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error al listar shards del conduit {conduitId}");
                return null;
            }
        }

        /// <summary>
        /// Escala un conduit existente a un número distinto de shards, sin recrearlo
        /// ni tocar sus suscripciones.
        /// </summary>
        public async Task<EventSubConduitResult> UpdateConduitAsync(string conduitId, int newShardCount)
        {
            try
            {
                var accessToken = await GetBotAppAccessTokenAsync();
                var clientId = _credentials.GetTwitchApp().ClientId;

                var payload = new { id = conduitId, shard_count = newShardCount };
                var jsonContent = JsonSerializer.Serialize(payload);
                var content = new StringContent(jsonContent, Encoding.UTF8, "application/json");

                var request = new HttpRequestMessage(HttpMethod.Patch, "https://api.twitch.tv/helix/eventsub/conduits")
                {
                    Content = content
                };
                request.Headers.Add("Client-ID", clientId);
                request.Headers.Add("Authorization", $"Bearer {accessToken}");

                var response = await _httpClient.SendAsync(request);
                var responseBody = await response.Content.ReadAsStringAsync();

                if (response.IsSuccessStatusCode)
                {
                    _logger.LogInformation($"✅ Conduit {conduitId} actualizado a {newShardCount} shards");
                    return new EventSubConduitResult { Success = true, Message = "Conduit actualizado", ResponseBody = responseBody };
                }

                _logger.LogError($"❌ Error al actualizar conduit {conduitId}: {response.StatusCode} - {responseBody}");
                return new EventSubConduitResult { Success = false, Message = $"Error: {response.StatusCode}", ResponseBody = responseBody };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error al actualizar conduit {conduitId}");
                return new EventSubConduitResult { Success = false, Message = ex.Message, ResponseBody = null };
            }
        }

        /// <summary>
        /// Asocia un shard del conduit a una sesión WebSocket activa. Se llama tanto en
        /// la conexión inicial como en cada reconexión — las suscripciones no se tocan,
        /// solo se actualiza a qué sesión apunta el shard.
        /// </summary>
        public async Task<EventSubConduitResult> UpdateConduitShardsAsync(string conduitId, string shardId, string sessionId)
        {
            try
            {
                var accessToken = await GetBotAppAccessTokenAsync();
                var clientId = _credentials.GetTwitchApp().ClientId;

                var payload = new
                {
                    conduit_id = conduitId,
                    shards = new[]
                    {
                        new
                        {
                            id = shardId,
                            transport = new { method = "websocket", session_id = sessionId }
                        }
                    }
                };
                var jsonContent = JsonSerializer.Serialize(payload);
                var content = new StringContent(jsonContent, Encoding.UTF8, "application/json");

                var request = new HttpRequestMessage(HttpMethod.Patch, "https://api.twitch.tv/helix/eventsub/conduits/shards")
                {
                    Content = content
                };
                request.Headers.Add("Client-ID", clientId);
                request.Headers.Add("Authorization", $"Bearer {accessToken}");

                var response = await _httpClient.SendAsync(request);
                var responseBody = await response.Content.ReadAsStringAsync();

                if (response.IsSuccessStatusCode)
                {
                    _logger.LogInformation($"✅ Shard {shardId} del conduit {conduitId} asociado a sesión {sessionId}");
                    return new EventSubConduitResult { Success = true, Message = "Shard actualizado", ResponseBody = responseBody };
                }

                _logger.LogError($"❌ Error al actualizar shard {shardId} del conduit {conduitId}: {response.StatusCode} - {responseBody}");
                return new EventSubConduitResult { Success = false, Message = $"Error: {response.StatusCode}", ResponseBody = responseBody };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error al actualizar shard {shardId} del conduit {conduitId}");
                return new EventSubConduitResult { Success = false, Message = ex.Message, ResponseBody = null };
            }
        }
    }

    public class EventSubSubscriptionResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }
        public string ResponseBody { get; set; }
    }

    public class EventSubSubscriptionListResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }
        public string ResponseBody { get; set; }
    }

    public class EventSubConduitResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }
        public string ResponseBody { get; set; }
    }
}
