using System;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;
using Decatron.Core.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Decatron.Services
{
    public class TwitchApiService
    {
        private readonly HttpClient _httpClient;
        private readonly ILogger<TwitchApiService> _logger;
        private readonly Decatron.Core.Interfaces.ICredentialProvider _credentials;
        private readonly IConfiguration _configuration;
        private readonly Decatron.Services.Tenancy.TenantBotUserToken? _tenantBotToken;
        private readonly Decatron.Core.Interfaces.ITenantCredentialStore? _tenantStore;
        private const string TwitchApiBaseUrl = "https://api.twitch.tv/helix";
        // App Access Token por ClientId: cada tenant con app propia tiene el suyo (nunca se reutiliza el de otra app)
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _appAccessTokens = new();

        public TwitchApiService(
            HttpClient httpClient,
            ILogger<TwitchApiService> logger,
            Decatron.Core.Interfaces.ICredentialProvider credentials,
            IConfiguration configuration,
            Decatron.Services.Tenancy.TenantBotUserToken? tenantBotToken = null,
            Decatron.Core.Interfaces.ITenantCredentialStore? tenantStore = null)
        {
            _tenantBotToken = tenantBotToken;
            _tenantStore = tenantStore;
            _httpClient = httpClient;
            _logger = logger;
            _credentials = credentials;
            _configuration = configuration;
        }

        /// <summary>
        /// Clears the cached App Access Token so the next API call fetches a fresh one.
        /// </summary>
        public void InvalidateAppAccessToken()
        {
            _appAccessTokens.TryRemove(_credentials.GetTwitchApp().ClientId, out _);
            _logger.LogInformation("App Access Token cache invalidated");
        }

        /// <summary>
        /// Obtiene un App Access Token para consultas públicas
        /// </summary>
        private async Task<string?> GetAppAccessTokenAsync()
        {
            var app = _credentials.GetTwitchApp();
            if (_appAccessTokens.TryGetValue(app.ClientId, out var cached) && !string.IsNullOrEmpty(cached))
                return cached;

            try
            {
                var response = await Core.Helpers.TwitchAuthHelper.PostWithFallbackAsync(
                    _httpClient,
                    $"/oauth2/token?client_id={app.ClientId}&client_secret={app.ClientSecret}&grant_type=client_credentials",
                    new StringContent(""),
                    _logger);
                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogError("Error obtaining App Access Token: {StatusCode}", response.StatusCode);
                    return null;
                }

                var json = await response.Content.ReadAsStringAsync();
                var result = JsonSerializer.Deserialize<JsonElement>(json);

                if (result.TryGetProperty("access_token", out var token))
                {
                    var newToken = token.GetString();
                    if (string.IsNullOrEmpty(newToken)) return null;
                    _appAccessTokens[app.ClientId] = newToken;
                    _logger.LogInformation("App Access Token obtained successfully");
                    return newToken;
                }

                return null;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error obtaining App Access Token");
                return null;
            }
        }

        /// <summary>
        /// Sends a Twitch API request using the App Access Token.
        /// On 401, invalidates the cached token and retries once with a fresh token.
        /// </summary>
        private async Task<HttpResponseMessage> SendWithAppTokenAsync(HttpRequestMessage requestFactory, bool isRetry = false)
        {
            var token = await GetAppAccessTokenAsync();
            if (string.IsNullOrEmpty(token))
                return new HttpResponseMessage(System.Net.HttpStatusCode.Unauthorized);

            requestFactory.Headers.Remove("Authorization");
            requestFactory.Headers.Remove("Client-ID");
            requestFactory.Headers.Add("Client-ID", _credentials.GetTwitchApp().ClientId);
            requestFactory.Headers.Add("Authorization", $"Bearer {token}");

            var response = await _httpClient.SendAsync(requestFactory);

            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized && !isRetry)
            {
                _logger.LogWarning("Twitch API returned 401, invalidating App Access Token and retrying");
                InvalidateAppAccessToken();

                // Rebuild the request (HttpRequestMessage can only be sent once)
                var retryRequest = await CloneRequestAsync(requestFactory);
                return await SendWithAppTokenAsync(retryRequest, isRetry: true);
            }

            return response;
        }

        private static async Task<HttpRequestMessage> CloneRequestAsync(HttpRequestMessage original)
        {
            var clone = new HttpRequestMessage(original.Method, original.RequestUri);
            if (original.Content != null)
            {
                var content = await original.Content.ReadAsByteArrayAsync();
                clone.Content = new ByteArrayContent(content);
                foreach (var header in original.Content.Headers)
                    clone.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
            // Don't copy auth headers - SendWithAppTokenAsync will set them
            return clone;
        }

        /// <summary>
        /// Insignias del chat (globales si no se pasa canal, o las propias de un canal), con token de app.
        /// Devuelve el JSON de Helix tal cual, o null si falla.
        /// </summary>
        public async Task<string?> GetChatBadgesJsonAsync(string? broadcasterId = null)
        {
            try
            {
                var url = string.IsNullOrEmpty(broadcasterId)
                    ? $"{TwitchApiBaseUrl}/chat/badges/global"
                    : $"{TwitchApiBaseUrl}/chat/badges?broadcaster_id={Uri.EscapeDataString(broadcasterId)}";
                using var response = await SendWithAppTokenAsync(new HttpRequestMessage(HttpMethod.Get, url));
                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("Twitch chat/badges devolvió {Status} (canal {Id})", response.StatusCode, broadcasterId ?? "global");
                    return null;
                }
                return await response.Content.ReadAsStringAsync();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error pidiendo insignias del chat (canal {Id})", broadcasterId ?? "global");
                return null;
            }
        }

        // ── Recompensas de puntos de canal (Cola de jugadores, F3) ──
        // Solo se pueden editar, borrar y cumplir/devolver canjes de recompensas creadas por esta misma app (Client-ID).

        /// <summary>Resultado de crear o editar una recompensa. Status = código HTTP (0 = sin token o error de red).</summary>
        public sealed record CustomRewardResult(bool Ok, int Status, string? RewardId, string? Error);

        /// <summary>Las recompensas del canal con su costo y si se pueden canjear ahora. Null = sin token o Twitch falló.</summary>
        public async Task<List<Decatron.Services.SoundLibrary.LiveReward>?> GetCustomRewardsAsync(string broadcasterId)
        {
            try
            {
                var token = await GetUserAccessTokenAsync(broadcasterId);
                if (string.IsNullOrEmpty(token)) return null;
                using var request = new HttpRequestMessage(HttpMethod.Get, $"{TwitchApiBaseUrl}/channel_points/custom_rewards?broadcaster_id={Uri.EscapeDataString(broadcasterId)}");
                request.Headers.Add("Client-ID", _credentials.GetTwitchApp().ClientId);
                request.Headers.Add("Authorization", $"Bearer {token}");
                using var response = await _httpClient.SendAsync(request);
                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("[Recompensa] GET custom_rewards -> {Status}", (int)response.StatusCode);
                    return null;
                }
                using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                static bool Flag(JsonElement e, string key, bool fallback) => e.TryGetProperty(key, out var v) ? v.ValueKind == JsonValueKind.True : fallback;
                return doc.RootElement.GetProperty("data").EnumerateArray().Select(r => new Decatron.Services.SoundLibrary.LiveReward(
                    r.GetProperty("id").GetString() ?? "", r.GetProperty("title").GetString() ?? "", r.GetProperty("cost").GetInt32(),
                    Flag(r, "is_enabled", true) && !Flag(r, "is_paused", false) && Flag(r, "is_in_stock", true))).ToList();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[Recompensa] Error leyendo las recompensas de {BroadcasterId}", broadcasterId);
                return null;
            }
        }

        /// <summary>
        /// Ids de las recompensas cuyos canjes puede cobrar o devolver esta app: las creó ella y no se cumplen solas. Null = no se pudo saber.
        /// </summary>
        public async Task<List<string>?> GetManageableRewardIdsAsync(string broadcasterId)
        {
            try
            {
                var token = await GetUserAccessTokenAsync(broadcasterId);
                if (string.IsNullOrEmpty(token)) return null;
                using var request = new HttpRequestMessage(HttpMethod.Get, $"{TwitchApiBaseUrl}/channel_points/custom_rewards?broadcaster_id={Uri.EscapeDataString(broadcasterId)}&only_manageable_rewards=true");
                request.Headers.Add("Client-ID", _credentials.GetTwitchApp().ClientId);
                request.Headers.Add("Authorization", $"Bearer {token}");
                using var response = await _httpClient.SendAsync(request);
                if (!response.IsSuccessStatusCode) return null;
                using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                return doc.RootElement.GetProperty("data").EnumerateArray()
                    .Where(r => !(r.TryGetProperty("should_redemptions_skip_request_queue", out var skip) && skip.ValueKind == JsonValueKind.True))
                    .Select(r => r.GetProperty("id").GetString() ?? "").ToList();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[Recompensa] Error leyendo las recompensas propias de {BroadcasterId}", broadcasterId);
                return null;
            }
        }

        /// <summary>Crea la recompensa (rewardId null) o la edita. body = campos de Helix (title, cost, prompt, is_paused...).</summary>
        public async Task<CustomRewardResult> UpsertCustomRewardAsync(string broadcasterId, string? rewardId, Dictionary<string, object> body)
        {
            try
            {
                var token = await GetUserAccessTokenAsync(broadcasterId);
                if (string.IsNullOrEmpty(token)) return new CustomRewardResult(false, 0, null, "no_token");
                var url = $"{TwitchApiBaseUrl}/channel_points/custom_rewards?broadcaster_id={Uri.EscapeDataString(broadcasterId)}"
                    + (rewardId != null ? $"&id={Uri.EscapeDataString(rewardId)}" : "");
                var request = new HttpRequestMessage(rewardId == null ? HttpMethod.Post : HttpMethod.Patch, url)
                {
                    Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
                };
                request.Headers.Add("Client-ID", _credentials.GetTwitchApp().ClientId);
                request.Headers.Add("Authorization", $"Bearer {token}");
                var response = await _httpClient.SendAsync(request);
                var text = await response.Content.ReadAsStringAsync();
                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("[Recompensa] {Method} custom_rewards -> {Status}: {Body}", request.Method, (int)response.StatusCode, text);
                    string? message = null;
                    try { message = JsonDocument.Parse(text).RootElement.GetProperty("message").GetString(); } catch { }
                    return new CustomRewardResult(false, (int)response.StatusCode, null, message);
                }
                using var doc = JsonDocument.Parse(text);
                var id = doc.RootElement.GetProperty("data")[0].GetProperty("id").GetString();
                return new CustomRewardResult(true, (int)response.StatusCode, id, null);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[Recompensa] Error creando/editando la recompensa de {BroadcasterId}", broadcasterId);
                return new CustomRewardResult(false, 0, null, "exception");
            }
        }

        /// <summary>Borra la recompensa. Devuelve el código HTTP (204 = borrada, 404 = ya no existía, 0 = sin token o error).</summary>
        public async Task<int> DeleteCustomRewardAsync(string broadcasterId, string rewardId)
        {
            try
            {
                var token = await GetUserAccessTokenAsync(broadcasterId);
                if (string.IsNullOrEmpty(token)) return 0;
                var request = new HttpRequestMessage(HttpMethod.Delete,
                    $"{TwitchApiBaseUrl}/channel_points/custom_rewards?broadcaster_id={Uri.EscapeDataString(broadcasterId)}&id={Uri.EscapeDataString(rewardId)}");
                request.Headers.Add("Client-ID", _credentials.GetTwitchApp().ClientId);
                request.Headers.Add("Authorization", $"Bearer {token}");
                var response = await _httpClient.SendAsync(request);
                if (!response.IsSuccessStatusCode)
                    _logger.LogWarning("[Recompensa] DELETE custom_rewards -> {Status}", (int)response.StatusCode);
                return (int)response.StatusCode;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[Recompensa] Error borrando la recompensa de {BroadcasterId}", broadcasterId);
                return 0;
            }
        }

        /// <summary>Cumplir (FULFILLED) o devolver los puntos (CANCELED) de un canje. Devuelve el código HTTP (0 = sin token o error de red).</summary>
        public async Task<int> UpdateRedemptionStatusAsync(string broadcasterId, string rewardId, string redemptionId, string status)
        {
            try
            {
                var token = await GetUserAccessTokenAsync(broadcasterId);
                if (string.IsNullOrEmpty(token)) return 0;
                var request = new HttpRequestMessage(HttpMethod.Patch,
                    $"{TwitchApiBaseUrl}/channel_points/custom_rewards/redemptions?broadcaster_id={Uri.EscapeDataString(broadcasterId)}&reward_id={Uri.EscapeDataString(rewardId)}&id={Uri.EscapeDataString(redemptionId)}")
                {
                    Content = new StringContent(JsonSerializer.Serialize(new { status }), Encoding.UTF8, "application/json")
                };
                request.Headers.Add("Client-ID", _credentials.GetTwitchApp().ClientId);
                request.Headers.Add("Authorization", $"Bearer {token}");
                var response = await _httpClient.SendAsync(request);
                if (!response.IsSuccessStatusCode)
                    _logger.LogWarning("[Recompensa] PATCH redemptions {Status} -> {Code}: {Body}", status, (int)response.StatusCode, await response.Content.ReadAsStringAsync());
                return (int)response.StatusCode;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[Recompensa] Error actualizando el canje {RedemptionId}", redemptionId);
                return 0;
            }
        }

        /// <summary>
        /// Obtiene el User Access Token de un broadcaster desde la base de datos
        /// </summary>
        private async Task<string?> GetUserAccessTokenAsync(string broadcasterId)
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
                    LIMIT 1";

                using var command = new Npgsql.NpgsqlCommand(query, connection);
                command.Parameters.AddWithValue("twitchId", broadcasterId);

                using var reader = await command.ExecuteReaderAsync();
                if (await reader.ReadAsync())
                {
                    var rawToken = reader.GetString(0);
                    var tokenExpiration = reader.GetDateTime(1);

                    // Decrypt token if encrypted (EF Value Converter encrypts on write)
                    var accessToken = Decatron.Data.Encryption.TokenEncryption.Decrypt(rawToken,
                        Decatron.Data.Encryption.TokenEncryption.KeyFrom(_configuration));

                    // Reject fully expired tokens
                    if (tokenExpiration < DateTime.UtcNow)
                    {
                        _logger.LogWarning("User Access Token for broadcaster {BroadcasterId} is expired", broadcasterId);
                        return null;
                    }

                    if (tokenExpiration < DateTime.UtcNow.AddHours(1))
                    {
                        _logger.LogWarning("User Access Token for broadcaster {BroadcasterId} expires soon", broadcasterId);
                    }

                    return accessToken;
                }

                _logger.LogError("No User Access Token found for broadcaster {BroadcasterId}", broadcasterId);
                return null;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error obtaining User Access Token for broadcaster {BroadcasterId}", broadcasterId);
                return null;
            }
        }

        /// <summary>
        /// Obtiene información de un usuario por login (usa App Access Token)
        /// </summary>
        public async Task<TwitchUserData?> GetUserByLoginAsync(string login)
        {
            try
            {
                var request = new HttpRequestMessage(HttpMethod.Get, $"{TwitchApiBaseUrl}/users?login={login}");
                var response = await SendWithAppTokenAsync(request);

                if (!response.IsSuccessStatusCode)
                {
                    var error = await response.Content.ReadAsStringAsync();
                    _logger.LogWarning("Error in GetUserByLoginAsync ({StatusCode}): {Error}", response.StatusCode, error);
                    return null;
                }

                var json = await response.Content.ReadAsStringAsync();
                var result = JsonSerializer.Deserialize<TwitchApiResponse<TwitchUserData>>(json);

                return result?.data?.FirstOrDefault();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in GetUserByLoginAsync: {Login}", login);
                return null;
            }
        }

        /// <summary>Datos de un usuario por su id (usa App Access Token). null si no existe o Twitch no respondió.</summary>
        public async Task<TwitchUserData?> GetUserByIdAsync(string userId)
        {
            try
            {
                using var response = await SendWithAppTokenAsync(new HttpRequestMessage(HttpMethod.Get, $"{TwitchApiBaseUrl}/users?id={Uri.EscapeDataString(userId)}"));
                if (!response.IsSuccessStatusCode) return null;
                return JsonSerializer.Deserialize<TwitchApiResponse<TwitchUserData>>(await response.Content.ReadAsStringAsync())?.data?.FirstOrDefault();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in GetUserByIdAsync: {UserId}", userId);
                return null;
            }
        }

        /// <summary>
        /// Si la persona está baneada o con un timeout vigente en el canal. Twitch solo lo contesta con el token del streamer; null si
        /// falta el permiso o no respondió.
        /// </summary>
        public async Task<bool?> IsUserBannedAsync(string broadcasterId, string userId)
        {
            try
            {
                var token = await GetUserAccessTokenAsync(broadcasterId);
                if (string.IsNullOrEmpty(token)) return null;
                using var request = new HttpRequestMessage(HttpMethod.Get,
                    $"{TwitchApiBaseUrl}/moderation/banned?broadcaster_id={Uri.EscapeDataString(broadcasterId)}&user_id={Uri.EscapeDataString(userId)}");
                request.Headers.Add("Client-ID", _credentials.GetTwitchApp().ClientId);
                request.Headers.Add("Authorization", $"Bearer {token}");
                using var response = await _httpClient.SendAsync(request);
                if (!response.IsSuccessStatusCode) return null;
                using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                return doc.RootElement.TryGetProperty("data", out var data) && data.GetArrayLength() > 0;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "No se pudo saber si {UserId} está baneado en {BroadcasterId}", userId, broadcasterId);
                return null;
            }
        }

        /// <summary>
        /// Fecha de creación de una cuenta de Twitch por su id (usa App Access Token)
        /// </summary>
        public async Task<DateTime?> GetUserCreatedAtAsync(string userId)
        {
            try
            {
                var request = new HttpRequestMessage(HttpMethod.Get, $"{TwitchApiBaseUrl}/users?id={userId}");
                var response = await SendWithAppTokenAsync(request);
                if (!response.IsSuccessStatusCode)
                    return null;

                var result = JsonSerializer.Deserialize<TwitchApiResponse<TwitchUserData>>(await response.Content.ReadAsStringAsync());
                var createdAt = result?.data?.FirstOrDefault()?.created_at;
                return DateTime.TryParse(createdAt, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var date)
                    ? date
                    : null;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in GetUserCreatedAtAsync: {UserId}", userId);
                return null;
            }
        }

        /// <summary>
        /// Llamada a Helix como moderador (el bot) en el canal: agrega broadcaster_id y moderator_id a la URL.
        /// </summary>
        private async Task<HttpResponseMessage?> SendAsBotModeratorAsync(HttpMethod method, string channelName, string path, object? body, string extraQuery = "")
        {
            var broadcasterUser = await GetUserByLoginAsync(channelName);
            var botTwitchId = await GetBotTwitchIdAsync();
            var accessToken = await GetBotUserAccessTokenAsync();
            if (broadcasterUser == null || string.IsNullOrEmpty(botTwitchId) || string.IsNullOrEmpty(accessToken))
            {
                _logger.LogWarning("No se pudo preparar la llamada de moderador en {ChannelName} ({Path})", channelName, path);
                return null;
            }

            var request = new HttpRequestMessage(method, $"{TwitchApiBaseUrl}/{path}?broadcaster_id={broadcasterUser.id}&moderator_id={botTwitchId}{extraQuery}");
            if (body != null)
                request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            request.Headers.Add("Client-ID", _credentials.GetTwitchApp().ClientId);
            request.Headers.Add("Authorization", $"Bearer {accessToken}");
            return await _httpClient.SendAsync(request);
        }

        /// <summary>
        /// Configuración actual del chat (modos solo seguidores, emotes, subs, lento...). null si falla.
        /// </summary>
        public async Task<JsonElement?> GetChatSettingsAsync(string channelName)
        {
            try
            {
                var response = await SendAsBotModeratorAsync(HttpMethod.Get, channelName, "chat/settings", null);
                if (response == null || !response.IsSuccessStatusCode)
                    return null;

                using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                return doc.RootElement.GetProperty("data")[0].Clone();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in GetChatSettingsAsync: {ChannelName}", channelName);
                return null;
            }
        }

        /// <summary>
        /// Cambia modos del chat. Solo se mandan los campos a cambiar (emote_mode, follower_mode, ...).
        /// </summary>
        public async Task<bool> UpdateChatSettingsAsync(string channelName, Dictionary<string, object?> changes)
        {
            try
            {
                var response = await SendAsBotModeratorAsync(HttpMethod.Patch, channelName, "chat/settings", changes);
                if (response == null) return false;
                if (!response.IsSuccessStatusCode)
                    _logger.LogWarning("Error cambiando el chat de {ChannelName}: {Status} {Body}", channelName, response.StatusCode, await response.Content.ReadAsStringAsync());
                return response.IsSuccessStatusCode;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in UpdateChatSettingsAsync: {ChannelName}", channelName);
                return false;
            }
        }

        /// <summary>
        /// Quita un ban o un timeout. true si se quitó, false si no estaba sancionado, null si falló.
        /// </summary>
        public async Task<bool?> UnbanUserAsync(string channelName, string username)
        {
            try
            {
                var target = await GetUserByLoginAsync(username);
                if (target == null) return null;

                var response = await SendAsBotModeratorAsync(HttpMethod.Delete, channelName, "moderation/bans", null, $"&user_id={target.id}");
                if (response == null) return null;
                if (response.IsSuccessStatusCode) return true;

                // Twitch responde 400 "user is not banned" cuando el timeout ya venció
                var body = await response.Content.ReadAsStringAsync();
                if (response.StatusCode == System.Net.HttpStatusCode.BadRequest && body.Contains("not banned", StringComparison.OrdinalIgnoreCase))
                    return false;

                _logger.LogWarning("Error quitando la sanción de {Username} en {ChannelName}: {Status} {Body}", username, channelName, response.StatusCode, body);
                return null;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in UnbanUserAsync: {Username} in {ChannelName}", username, channelName);
                return null;
            }
        }

        /// <summary>
        /// Activa o desactiva el Shield Mode de Twitch en el canal
        /// </summary>
        public async Task<bool> SetShieldModeAsync(string channelName, bool active)
        {
            try
            {
                var response = await SendAsBotModeratorAsync(HttpMethod.Put, channelName, "moderation/shield_mode", new { is_active = active });
                if (response == null) return false;
                if (!response.IsSuccessStatusCode)
                    _logger.LogWarning("Error con el Shield Mode de {ChannelName}: {Status} {Body}", channelName, response.StatusCode, await response.Content.ReadAsStringAsync());
                return response.IsSuccessStatusCode;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in SetShieldModeAsync: {ChannelName}", channelName);
                return false;
            }
        }

        /// <summary>
        /// Obtiene los clips más recientes de un usuario (usa App Access Token)
        /// </summary>
        public async Task<List<TwitchClipData>> GetClipsAsync(string broadcasterId, int first = 1, DateTime? startedAt = null, DateTime? endedAt = null)
        {
            try
            {
                // Twitch los devuelve ordenados por vistas; sin ended_at el rango es de una semana desde started_at
                var range = startedAt.HasValue
                    ? $"&started_at={startedAt.Value.ToUniversalTime():yyyy-MM-ddTHH:mm:ssZ}&ended_at={(endedAt ?? DateTime.UtcNow).ToUniversalTime():yyyy-MM-ddTHH:mm:ssZ}"
                    : "";
                var request = new HttpRequestMessage(HttpMethod.Get,
                    $"{TwitchApiBaseUrl}/clips?broadcaster_id={broadcasterId}&first={first}{range}");
                var response = await SendWithAppTokenAsync(request);

                if (!response.IsSuccessStatusCode)
                {
                    var error = await response.Content.ReadAsStringAsync();
                    _logger.LogWarning("Error in GetClipsAsync ({StatusCode}): {Error}", response.StatusCode, error);
                    return new List<TwitchClipData>();
                }

                var json = await response.Content.ReadAsStringAsync();
                var result = JsonSerializer.Deserialize<TwitchApiResponse<TwitchClipData>>(json);

                return result?.data ?? new List<TwitchClipData>();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in GetClipsAsync: {BroadcasterId}", broadcasterId);
                return new List<TwitchClipData>();
            }
        }

        /// <summary>
        /// Una página de clips de un canal, de todos los tiempos (Twitch los ordena por vistas), con el cursor de la siguiente.
        /// Usa App Access Token. Biblioteca de sonidos: importar desde clips del propio canal.
        /// </summary>
        public async Task<TwitchClipPage> GetClipsPageAsync(string broadcasterId, int first = 20, string? after = null)
        {
            try
            {
                first = Math.Clamp(first, 1, 100);
                var url = $"{TwitchApiBaseUrl}/clips?broadcaster_id={Uri.EscapeDataString(broadcasterId)}&first={first}";
                if (!string.IsNullOrEmpty(after)) url += $"&after={Uri.EscapeDataString(after)}";
                var response = await SendWithAppTokenAsync(new HttpRequestMessage(HttpMethod.Get, url));
                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("Error in GetClipsPageAsync ({StatusCode}) for {BroadcasterId}", response.StatusCode, broadcasterId);
                    return new TwitchClipPage { Failed = true };
                }

                var json = await response.Content.ReadAsStringAsync();
                var result = JsonSerializer.Deserialize<TwitchPagedResponse<TwitchClipData>>(json);
                return new TwitchClipPage { Clips = result?.data ?? new List<TwitchClipData>(), Cursor = result?.pagination?.cursor };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in GetClipsPageAsync: {BroadcasterId}", broadcasterId);
                return new TwitchClipPage { Failed = true };
            }
        }

        /// <summary>
        /// Un clip por su id (usa App Access Token). null si todavía no existe o falla.
        /// </summary>
        public async Task<TwitchClipData?> GetClipByIdAsync(string clipId)
        {
            try
            {
                var request = new HttpRequestMessage(HttpMethod.Get,
                    $"{TwitchApiBaseUrl}/clips?id={Uri.EscapeDataString(clipId)}");
                var response = await SendWithAppTokenAsync(request);
                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("Error in GetClipByIdAsync ({StatusCode}) for {ClipId}", response.StatusCode, clipId);
                    return null;
                }

                var json = await response.Content.ReadAsStringAsync();
                return JsonSerializer.Deserialize<TwitchApiResponse<TwitchClipData>>(json)?.data?.FirstOrDefault();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in GetClipByIdAsync: {ClipId}", clipId);
                return null;
            }
        }

        /// <summary>
        /// Crea un clip del directo de un canal con el token del propio streamer (scope clips:edit).
        /// Twitch responde 202 con el id y el clip se termina de crear después: hay que confirmarlo con
        /// <see cref="GetClipByIdAsync"/>. Los códigos de error se traducen a los de <see cref="TwitchCreateClipResult"/>.
        /// </summary>
        public async Task<TwitchCreateClipResult> CreateClipAsync(string broadcasterId, string? title, decimal? durationSeconds)
        {
            try
            {
                var accessToken = await GetUserAccessTokenAsync(broadcasterId);
                if (string.IsNullOrEmpty(accessToken))
                    return TwitchCreateClipResult.Fail("no_token", 401);

                var query = $"broadcaster_id={Uri.EscapeDataString(broadcasterId)}";
                if (!string.IsNullOrWhiteSpace(title))
                    query += $"&title={Uri.EscapeDataString(title)}";
                if (durationSeconds.HasValue)
                    query += $"&duration={durationSeconds.Value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)}";

                var request = new HttpRequestMessage(HttpMethod.Post, $"{TwitchApiBaseUrl}/clips?{query}");
                request.Headers.Add("Client-ID", _credentials.GetTwitchApp().ClientId);
                request.Headers.Add("Authorization", $"Bearer {accessToken}");
                var response = await _httpClient.SendAsync(request);
                var body = await response.Content.ReadAsStringAsync();
                var status = (int)response.StatusCode;

                if (response.IsSuccessStatusCode)
                {
                    var created = JsonSerializer.Deserialize<TwitchApiResponse<TwitchCreatedClip>>(body)?.data?.FirstOrDefault();
                    if (created == null || string.IsNullOrEmpty(created.id))
                        return TwitchCreateClipResult.Fail("twitch_unavailable", status);
                    return new TwitchCreateClipResult { Success = true, ClipId = created.id, EditUrl = created.edit_url, StatusCode = status };
                }

                var message = "";
                try { message = JsonDocument.Parse(body).RootElement.GetProperty("message").GetString() ?? ""; } catch { }
                var code = MapCreateClipError(status, message.ToLowerInvariant());
                _logger.LogWarning("CreateClip falló en {BroadcasterId}: {Status} {Code} ({Message})", broadcasterId, status, code, message);
                return TwitchCreateClipResult.Fail(code, status);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in CreateClipAsync: {BroadcasterId}", broadcasterId);
                return TwitchCreateClipResult.Fail("twitch_unavailable", 0);
            }
        }

        private static string MapCreateClipError(int status, string message) => status switch
        {
            401 => "no_scope",
            404 => "offline",
            429 => "rate_limited",
            403 when message.Contains("banned") || message.Contains("timed out") => "token_user_banned",
            403 when message.Contains("follower") || message.Contains("subscriber") => "clips_restricted",
            403 => "clips_disabled",
            400 when message.Contains("automod") => "automod_title",
            400 when message.Contains("categor") => "not_clippable",
            400 => "bad_request",
            >= 500 => "twitch_unavailable",
            _ => "unknown"
        };

        /// <summary>
        /// Obtiene el canal actual (stream) para saber qué juego está jugando (usa App Access Token)
        /// </summary>
        public async Task<TwitchChannelData?> GetChannelAsync(string broadcasterId)
        {
            try
            {
                var request = new HttpRequestMessage(HttpMethod.Get,
                    $"{TwitchApiBaseUrl}/channels?broadcaster_id={broadcasterId}");
                var response = await SendWithAppTokenAsync(request);

                if (!response.IsSuccessStatusCode)
                {
                    var error = await response.Content.ReadAsStringAsync();
                    _logger.LogWarning("Error in GetChannelAsync ({StatusCode}): {Error}", response.StatusCode, error);
                    return null;
                }

                var json = await response.Content.ReadAsStringAsync();
                var result = JsonSerializer.Deserialize<TwitchApiResponse<TwitchChannelData>>(json);

                return result?.data?.FirstOrDefault();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in GetChannelAsync: {BroadcasterId}", broadcasterId);
                return null;
            }
        }

        /// <summary>
        /// Verifica si un canal está en vivo (usa App Access Token)
        /// </summary>
        public async Task<TwitchStreamData?> GetStreamAsync(string userId)
        {
            try
            {
                var request = new HttpRequestMessage(HttpMethod.Get,
                    $"{TwitchApiBaseUrl}/streams?user_id={userId}");
                var response = await SendWithAppTokenAsync(request);

                if (!response.IsSuccessStatusCode)
                {
                    var error = await response.Content.ReadAsStringAsync();
                    _logger.LogWarning("Error in GetStreamAsync ({StatusCode}): {Error}", response.StatusCode, error);
                    return null;
                }

                var json = await response.Content.ReadAsStringAsync();
                var result = JsonSerializer.Deserialize<TwitchApiResponse<TwitchStreamData>>(json);

                return result?.data?.FirstOrDefault();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in GetStreamAsync: {UserId}", userId);
                return null;
            }
        }

        /// <summary>
        /// Si el canal tiene activada la divulgación de contenido de marca (<c>is_branded_content</c> de Get Channel Information, token de app, sin scope).
        /// null si no se pudo saber.
        /// </summary>
        public async Task<bool?> GetIsBrandedContentAsync(string broadcasterId)
        {
            try
            {
                using var response = await SendWithAppTokenAsync(new HttpRequestMessage(HttpMethod.Get, $"{TwitchApiBaseUrl}/channels?broadcaster_id={Uri.EscapeDataString(broadcasterId)}"));
                if (!response.IsSuccessStatusCode) return null;
                using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array || data.GetArrayLength() == 0) return null;
                return data[0].TryGetProperty("is_branded_content", out var b) && b.ValueKind is JsonValueKind.True or JsonValueKind.False ? b.GetBoolean() : null;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "No se pudo leer is_branded_content de {Id}", broadcasterId);
                return null;
            }
        }

        /// <summary>
        /// Obtiene toda la información necesaria para un shoutout
        /// </summary>
        public async Task<ShoutoutData?> GetShoutoutDataAsync(string targetUsername, ShoutoutClipOptions? clipOptions = null)
        {
            try
            {
                // 1. Obtener info del usuario
                var user = await GetUserByLoginAsync(targetUsername);
                if (user == null)
                {
                    _logger.LogWarning("User not found: {TargetUsername}", targetUsername);
                    return null;
                }

                // 2. Canal (juego, título, etiquetas), si está en vivo, seguidores y el clip, en paralelo
                var channelTask = GetChannelAsync(user.id);
                var streamTask = GetStreamAsync(user.id);
                var followersTask = GetFollowerTotalAsync(user.id);
                var clipTask = PickShoutoutClipAsync(user.id, clipOptions ?? new ShoutoutClipOptions());
                await Task.WhenAll(channelTask, streamTask, followersTask, clipTask);
                var channel = channelTask.Result;
                var stream = streamTask.Result;
                var clip = clipTask.Result;

                return new ShoutoutData
                {
                    UserId = user.id,
                    Username = user.login,
                    DisplayName = user.display_name,
                    ProfileImageUrl = user.profile_image_url,
                    GameName = channel?.game_name ?? "Sin categoría",
                    ClipUrl = clip?.url,
                    ClipId = clip?.id,
                    BroadcasterType = user.broadcaster_type ?? "",
                    OfflineImageUrl = string.IsNullOrEmpty(user.offline_image_url) ? null : user.offline_image_url,
                    Title = (stream != null && !string.IsNullOrEmpty(stream.title) ? stream.title : channel?.title) ?? "",
                    Tags = channel?.tags ?? new List<string>(),
                    IsLive = stream != null && stream.type == "live",
                    Followers = followersTask.Result,
                    ClipTitle = clip?.title,
                    ClipViews = clip?.view_count,
                    ClipCreator = clip?.creator_name,
                    ClipThumbnailUrl = clip?.thumbnail_url,
                    ClipDuration = clip?.duration
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in GetShoutoutDataAsync: {TargetUsername}", targetUsername);
                return null;
            }
        }

        /// <summary>
        /// Elige el clip del shoutout según la config del canal.
        /// </summary>
        private async Task<TwitchClipData?> PickShoutoutClipAsync(string broadcasterId, ShoutoutClipOptions options)
        {
            var random = Random.Shared;
            switch (options.Mode)
            {
                case "top":
                    return (await GetClipsAsync(broadcasterId, 1)).FirstOrDefault();

                case "recent":
                {
                    // El más nuevo: se busca en rangos cada vez más largos (Twitch no ordena por fecha)
                    foreach (var days in new[] { 7, 30, 90, 365 })
                    {
                        var inRange = await GetClipsAsync(broadcasterId, 100, DateTime.UtcNow.AddDays(-days));
                        if (inRange.Any())
                            return inRange.OrderByDescending(c => c.created_at).First();
                    }
                    if (!options.Fallback) return null;
                    return (await GetClipsAsync(broadcasterId, 20)).OrderByDescending(c => c.created_at).FirstOrDefault();
                }

                case "days":
                {
                    var days = Math.Clamp(options.Days, 1, 3650);
                    var inRange = await GetClipsAsync(broadcasterId, 20, DateTime.UtcNow.AddDays(-days));
                    if (inRange.Any())
                        return inRange[random.Next(inRange.Count)];
                    if (!options.Fallback) return null;
                    goto default;
                }

                default:
                {
                    // Como siempre: uno al azar entre los 20 más vistos
                    var clips = await GetClipsAsync(broadcasterId, 20);
                    if (!clips.Any()) return null;
                    var clip = clips[random.Next(clips.Count)];
                    _logger.LogInformation("Random clip selected: {Total} candidates - {ClipTitle}", clips.Count, clip.title);
                    return clip;
                }
            }
        }

        /// <summary>
        /// Shoutout nativo de Twitch (/shoutout: la tarjeta con el botón Seguir en el chat), hecho por el bot como moderador.
        /// Twitch lo limita a uno cada 2 minutos por canal y uno por hora a la misma persona, y solo con el canal en vivo.
        /// Devuelve el código HTTP y el mensaje de Twitch si falla.
        /// </summary>
        public async Task<(bool Ok, int Status, string? Error)> SendNativeShoutoutAsync(string fromBroadcasterId, string toBroadcasterId)
        {
            try
            {
                var botTwitchId = await GetBotTwitchIdAsync();
                var token = await GetBotUserAccessTokenAsync();
                if (string.IsNullOrEmpty(botTwitchId) || string.IsNullOrEmpty(token))
                    return (false, 0, "bot_token_missing");

                var request = new HttpRequestMessage(HttpMethod.Post,
                    $"{TwitchApiBaseUrl}/chat/shoutouts?from_broadcaster_id={fromBroadcasterId}&to_broadcaster_id={toBroadcasterId}&moderator_id={botTwitchId}");
                request.Headers.Add("Client-ID", _credentials.GetTwitchApp().ClientId);
                request.Headers.Add("Authorization", $"Bearer {token}");

                var response = await _httpClient.SendAsync(request);
                if (response.IsSuccessStatusCode) return (true, (int)response.StatusCode, null);

                var body = await response.Content.ReadAsStringAsync();
                string? message = null;
                try { message = JsonSerializer.Deserialize<JsonElement>(body).GetProperty("message").GetString(); } catch { message = body; }
                _logger.LogWarning("Native shoutout failed ({StatusCode}): {Message}", (int)response.StatusCode, message);
                return (false, (int)response.StatusCode, message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in SendNativeShoutoutAsync");
                return (false, 0, ex.Message);
            }
        }

        /// <summary>
        /// Scopes del token de usuario del bot (id.twitch.tv/oauth2/validate). null si no se pudo validar.
        /// </summary>
        public async Task<(string? Login, List<string>? Scopes)> ValidateBotTokenAsync()
        {
            try
            {
                var token = await GetBotUserAccessTokenAsync();
                if (string.IsNullOrEmpty(token)) return (null, null);
                var request = new HttpRequestMessage(HttpMethod.Get, "https://id.twitch.tv/oauth2/validate");
                request.Headers.Add("Authorization", $"OAuth {token}");
                var response = await _httpClient.SendAsync(request);
                if (!response.IsSuccessStatusCode) return (null, null);
                var json = JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsStringAsync());
                var scopes = json.TryGetProperty("scopes", out var sc) && sc.ValueKind == JsonValueKind.Array
                    ? sc.EnumerateArray().Select(x => x.GetString() ?? "").ToList()
                    : new List<string>();
                return (json.TryGetProperty("login", out var l) ? l.GetString() : null, scopes);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error validating bot token");
                return (null, null);
            }
        }

        /// <summary>
        /// Total de seguidores de cualquier canal. Con un token de usuario que no es del canal, Twitch devuelve solo el total.
        /// </summary>
        public async Task<int?> GetFollowerTotalAsync(string broadcasterId)
        {
            try
            {
                var token = await GetBotUserAccessTokenAsync();
                if (string.IsNullOrEmpty(token)) return null;

                var request = new HttpRequestMessage(HttpMethod.Get, $"{TwitchApiBaseUrl}/channels/followers?broadcaster_id={broadcasterId}&first=1");
                request.Headers.Add("Client-ID", _credentials.GetTwitchApp().ClientId);
                request.Headers.Add("Authorization", $"Bearer {token}");
                var response = await _httpClient.SendAsync(request);
                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("Error in GetFollowerTotalAsync ({StatusCode})", response.StatusCode);
                    return null;
                }

                var json = await response.Content.ReadAsStringAsync();
                var result = JsonSerializer.Deserialize<TwitchFollowersResponse>(json);
                return result?.total;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in GetFollowerTotalAsync: {BroadcasterId}", broadcasterId);
                return null;
            }
        }

        /// <summary>
        /// Obtiene el User Access Token del bot desde la BD (necesario para moderation)
        /// </summary>
        private async Task<string?> GetBotUserAccessTokenAsync()
        {
            try
            {
                // Tenant != 1: SU bot (almacen + refresco). Nunca bot_tokens, que es la cuenta del #1.
                if ((Decatron.Core.Interfaces.TenantAmbient.Current ?? 1) != 1)
                    return _tenantBotToken is null ? null : await _tenantBotToken.GetAsync();

                var connectionString = _configuration.GetConnectionString("DefaultConnection");
                using var connection = Decatron.Core.Interfaces.TenantNpgsql.Create(connectionString);
                await connection.OpenAsync();

                // chat_token es el User Access Token real (con scopes de moderación,
                // ej. channel:manage:moderators) — access_token es un App Access Token
                // sin usuario asociado que se renueva aparte vía client_credentials
                // (RefreshAppAccessTokenAsync) y no sirve para endpoints de moderación.
                const string query = "SELECT chat_token FROM bot_tokens WHERE bot_username = @botUsername AND is_active = true LIMIT 1";

                using var command = new NpgsqlCommand(query, connection);
                command.Parameters.AddWithValue("@botUsername", _credentials.GetTwitchBotUsername());

                var result = await command.ExecuteScalarAsync();
                if (result != null)
                {
                    var rawToken = result.ToString()!;
                    // Decrypt if encrypted
                    var token = Decatron.Data.Encryption.TokenEncryption.Decrypt(rawToken,
                        Decatron.Data.Encryption.TokenEncryption.KeyFrom(_configuration));
                    return token.StartsWith("oauth:") ? token.Substring(6) : token;
                }

                _logger.LogWarning("Access token del bot no encontrado en BD");
                return null;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error obteniendo access token del bot");
                return null;
            }
        }

        /// <summary>
        /// Obtiene el Twitch ID del bot desde la BD
        /// </summary>
        private async Task<string?> GetBotTwitchIdAsync()
        {
            try
            {
                var tenant = Decatron.Core.Interfaces.TenantAmbient.Current ?? 1;
                if (tenant != 1)
                {
                    var bot = _tenantStore is null ? null : await _tenantStore.GetTwitchBotAsync(tenant);
                    if (bot is null) _logger.LogWarning("Tenant {Tenant} sin cuenta de bot propia: no hay bot_twitch_id", tenant);
                    return bot?.TwitchId;
                }

                var connectionString = _configuration.GetConnectionString("DefaultConnection");
                using var connection = Decatron.Core.Interfaces.TenantNpgsql.Create(connectionString);
                await connection.OpenAsync();

                const string query = "SELECT bot_twitch_id FROM bot_tokens WHERE bot_username = @botUsername AND is_active = true LIMIT 1";

                using var command = new NpgsqlCommand(query, connection);
                command.Parameters.AddWithValue("@botUsername", _credentials.GetTwitchBotUsername());

                var result = await command.ExecuteScalarAsync();
                if (result != null)
                {
                    return result.ToString();
                }

                _logger.LogWarning("bot_twitch_id not found for bot: {BotUsername}", _credentials.GetTwitchBotUsername());
                return null;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error obteniendo bot_twitch_id del bot");
                return null;
            }
        }

        /// <summary>
        /// Timeout a un usuario (requiere que el bot sea moderador)
        /// </summary>
        public async Task<bool> TimeoutUserAsync(string channelName, string username, int durationSeconds, string reason = "Violación de normas del chat")
        {
            try
            {
                // Obtener broadcaster_id del canal
                var broadcasterUser = await GetUserByLoginAsync(channelName);
                if (broadcasterUser == null)
                {
                    _logger.LogWarning("Could not get broadcaster for channel: {ChannelName}", channelName);
                    return false;
                }

                // Obtener user_id del usuario a moderar
                var targetUser = await GetUserByLoginAsync(username);
                if (targetUser == null)
                {
                    _logger.LogWarning("Could not get user: {Username}", username);
                    return false;
                }

                // Obtener bot_twitch_id (moderator_id)
                var botTwitchId = await GetBotTwitchIdAsync();
                if (string.IsNullOrEmpty(botTwitchId))
                {
                    _logger.LogWarning("Could not get bot_twitch_id");
                    return false;
                }

                // Obtener User Access Token del bot
                var accessToken = await GetBotUserAccessTokenAsync();
                if (string.IsNullOrEmpty(accessToken))
                {
                    _logger.LogWarning("Could not get bot access token");
                    return false;
                }

                // Crear payload
                var payload = new
                {
                    data = new
                    {
                        user_id = targetUser.id,
                        duration = durationSeconds,
                        reason = reason
                    }
                };

                var jsonContent = JsonSerializer.Serialize(payload);
                var content = new StringContent(jsonContent, Encoding.UTF8, "application/json");

                // Crear request
                var request = new HttpRequestMessage(HttpMethod.Post,
                    $"{TwitchApiBaseUrl}/moderation/bans?broadcaster_id={broadcasterUser.id}&moderator_id={botTwitchId}")
                {
                    Content = content
                };

                request.Headers.Add("Client-ID", _credentials.GetTwitchApp().ClientId);
                request.Headers.Add("Authorization", $"Bearer {accessToken}");

                // Enviar request
                var response = await _httpClient.SendAsync(request);

                if (response.IsSuccessStatusCode)
                {
                    _logger.LogInformation("Timeout applied: {Username} in {ChannelName} for {Duration}s - {Reason}", username, channelName, durationSeconds, reason);
                    return true;
                }
                else
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    _logger.LogWarning("Error applying timeout in [{ChannelName}] to {Username}: {StatusCode} - {ErrorContent}", channelName, username, response.StatusCode, errorContent);
                    return false;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in TimeoutUserAsync: {Username} in {ChannelName}", username, channelName);
                return false;
            }
        }

        /// <summary>
        /// Ban permanente a un usuario (requiere que el bot sea moderador)
        /// </summary>
        public async Task<bool> BanUserAsync(string channelName, string username, string reason = "Violación grave de normas del chat")
        {
            try
            {
                // Obtener broadcaster_id del canal
                var broadcasterUser = await GetUserByLoginAsync(channelName);
                if (broadcasterUser == null)
                {
                    _logger.LogWarning("Could not get broadcaster for channel: {ChannelName}", channelName);
                    return false;
                }

                // Obtener user_id del usuario a moderar
                var targetUser = await GetUserByLoginAsync(username);
                if (targetUser == null)
                {
                    _logger.LogWarning("Could not get user: {Username}", username);
                    return false;
                }

                // Obtener bot_twitch_id (moderator_id)
                var botTwitchId = await GetBotTwitchIdAsync();
                if (string.IsNullOrEmpty(botTwitchId))
                {
                    _logger.LogWarning("Could not get bot_twitch_id");
                    return false;
                }

                // Obtener User Access Token del bot
                var accessToken = await GetBotUserAccessTokenAsync();
                if (string.IsNullOrEmpty(accessToken))
                {
                    _logger.LogWarning("Could not get bot access token");
                    return false;
                }

                // Crear payload (sin duration = ban permanente)
                var payload = new
                {
                    data = new
                    {
                        user_id = targetUser.id,
                        reason = reason
                    }
                };

                var jsonContent = JsonSerializer.Serialize(payload);
                var content = new StringContent(jsonContent, Encoding.UTF8, "application/json");

                // Crear request
                var request = new HttpRequestMessage(HttpMethod.Post,
                    $"{TwitchApiBaseUrl}/moderation/bans?broadcaster_id={broadcasterUser.id}&moderator_id={botTwitchId}")
                {
                    Content = content
                };

                request.Headers.Add("Client-ID", _credentials.GetTwitchApp().ClientId);
                request.Headers.Add("Authorization", $"Bearer {accessToken}");

                // Enviar request
                var response = await _httpClient.SendAsync(request);

                if (response.IsSuccessStatusCode)
                {
                    _logger.LogInformation("Permanent ban applied: {Username} in {ChannelName} - {Reason}", username, channelName, reason);
                    return true;
                }
                else
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    _logger.LogWarning("Error applying ban in [{ChannelName}] to {Username}: {StatusCode} - {ErrorContent}", channelName, username, response.StatusCode, errorContent);
                    return false;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in BanUserAsync: {Username} in {ChannelName}", username, channelName);
                return false;
            }
        }

        /// <summary>
        /// Quita el status de moderador a un usuario. Necesario antes de poder aplicar
        /// timeout a alguien que ya es mod — Twitch rechaza el endpoint de bans/timeouts
        /// contra un moderador. IMPORTANTE: el endpoint moderation/moderators de Twitch
        /// SOLO acepta el token del propio broadcaster — a diferencia de bans/timeouts,
        /// ni el bot ni ningún otro moderador pueden llamarlo aunque tengan el scope
        /// channel:manage:moderators, ni por API ni con /mod - /unmod en el chat. Por
        /// eso acá se usa GetUserAccessTokenAsync (token del streamer), no el del bot.
        /// </summary>
        public async Task<bool> RemoveModeratorAsync(string channelName, string username)
        {
            try
            {
                var broadcasterUser = await GetUserByLoginAsync(channelName);
                if (broadcasterUser == null)
                {
                    _logger.LogWarning("Could not get broadcaster for channel: {ChannelName}", channelName);
                    return false;
                }

                var targetUser = await GetUserByLoginAsync(username);
                if (targetUser == null)
                {
                    _logger.LogWarning("Could not get user: {Username}", username);
                    return false;
                }

                var accessToken = await GetUserAccessTokenAsync(broadcasterUser.id);
                if (string.IsNullOrEmpty(accessToken))
                {
                    _logger.LogWarning("Could not get broadcaster access token for channel: {ChannelName}", channelName);
                    return false;
                }

                var request = new HttpRequestMessage(HttpMethod.Delete,
                    $"{TwitchApiBaseUrl}/moderation/moderators?broadcaster_id={broadcasterUser.id}&user_id={targetUser.id}");

                request.Headers.Add("Client-ID", _credentials.GetTwitchApp().ClientId);
                request.Headers.Add("Authorization", $"Bearer {accessToken}");

                var response = await _httpClient.SendAsync(request);

                if (response.IsSuccessStatusCode)
                {
                    _logger.LogInformation("Moderator removed: {Username} in {ChannelName}", username, channelName);
                    return true;
                }
                else
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    _logger.LogWarning("Error removing moderator in [{ChannelName}] for {Username}: {StatusCode} - {ErrorContent}", channelName, username, response.StatusCode, errorContent);
                    return false;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in RemoveModeratorAsync: {Username} in {ChannelName}", username, channelName);
                return false;
            }
        }

        /// <summary>
        /// Agrega el status de moderador a un usuario. Usado para restaurar el mod tras
        /// un timeout de !ruleta contra un moderador. Igual que RemoveModeratorAsync,
        /// requiere el token del broadcaster — el bot no puede llamar este endpoint.
        /// </summary>
        public async Task<bool> AddModeratorAsync(string channelName, string username)
        {
            try
            {
                var broadcasterUser = await GetUserByLoginAsync(channelName);
                if (broadcasterUser == null)
                {
                    _logger.LogWarning("Could not get broadcaster for channel: {ChannelName}", channelName);
                    return false;
                }

                var targetUser = await GetUserByLoginAsync(username);
                if (targetUser == null)
                {
                    _logger.LogWarning("Could not get user: {Username}", username);
                    return false;
                }

                var accessToken = await GetUserAccessTokenAsync(broadcasterUser.id);
                if (string.IsNullOrEmpty(accessToken))
                {
                    _logger.LogWarning("Could not get broadcaster access token for channel: {ChannelName}", channelName);
                    return false;
                }

                var request = new HttpRequestMessage(HttpMethod.Post,
                    $"{TwitchApiBaseUrl}/moderation/moderators?broadcaster_id={broadcasterUser.id}&user_id={targetUser.id}");

                request.Headers.Add("Client-ID", _credentials.GetTwitchApp().ClientId);
                request.Headers.Add("Authorization", $"Bearer {accessToken}");

                var response = await _httpClient.SendAsync(request);

                if (response.IsSuccessStatusCode)
                {
                    _logger.LogInformation("Moderator restored: {Username} in {ChannelName}", username, channelName);
                    return true;
                }
                else
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    _logger.LogWarning("Error restoring moderator in [{ChannelName}] for {Username}: {StatusCode} - {ErrorContent}", channelName, username, response.StatusCode, errorContent);
                    return false;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in AddModeratorAsync: {Username} in {ChannelName}", username, channelName);
                return false;
            }
        }

        /// <summary>Resultado de consultar o cambiar mods con el token del streamer. Error = por qué falló, para mostrarlo en admin.</summary>
        public sealed record ModeratorCallResult(bool Success, HashSet<string> ModeratorIds, string? Error)
        {
            public static ModeratorCallResult Fail(string error) => new(false, new HashSet<string>(), error);
        }

        /// <summary>
        /// Cuáles de <paramref name="userIds"/> son mods del canal. Usa el token del streamer
        /// (moderation:read o channel:manage:moderators). Admin → Mod en canales.
        /// </summary>
        public async Task<ModeratorCallResult> GetModeratorsAmongAsync(string broadcasterId, IEnumerable<string> userIds)
        {
            try
            {
                var accessToken = await GetUserAccessTokenAsync(broadcasterId);
                if (string.IsNullOrEmpty(accessToken))
                    return ModeratorCallResult.Fail("token_expired");

                var query = string.Join("", userIds.Select(id => $"&user_id={Uri.EscapeDataString(id)}"));
                var request = new HttpRequestMessage(HttpMethod.Get, $"{TwitchApiBaseUrl}/moderation/moderators?broadcaster_id={broadcasterId}{query}");
                request.Headers.Add("Client-ID", _credentials.GetTwitchApp().ClientId);
                request.Headers.Add("Authorization", $"Bearer {accessToken}");

                var response = await _httpClient.SendAsync(request);
                var body = await response.Content.ReadAsStringAsync();
                if (!response.IsSuccessStatusCode)
                    return ModeratorCallResult.Fail(ClassifyModeratorError(response.StatusCode, body));

                using var doc = JsonDocument.Parse(body);
                var ids = new HashSet<string>();
                if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
                    foreach (var mod in data.EnumerateArray())
                        if (mod.TryGetProperty("user_id", out var id) && id.GetString() is { } s)
                            ids.Add(s);
                return new ModeratorCallResult(true, ids, null);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in GetModeratorsAmongAsync for broadcaster {BroadcasterId}", broadcasterId);
                return ModeratorCallResult.Fail("failed");
            }
        }

        /// <summary>
        /// Da (<paramref name="add"/>) o quita mod a un usuario, con el token del streamer. A diferencia de
        /// AddModeratorAsync/RemoveModeratorAsync, trabaja con ids y devuelve el motivo si Twitch lo rechaza.
        /// </summary>
        public async Task<ModeratorCallResult> SetModeratorAsync(string broadcasterId, string userId, bool add)
        {
            try
            {
                var accessToken = await GetUserAccessTokenAsync(broadcasterId);
                if (string.IsNullOrEmpty(accessToken))
                    return ModeratorCallResult.Fail("token_expired");

                var request = new HttpRequestMessage(add ? HttpMethod.Post : HttpMethod.Delete,
                    $"{TwitchApiBaseUrl}/moderation/moderators?broadcaster_id={broadcasterId}&user_id={Uri.EscapeDataString(userId)}");
                request.Headers.Add("Client-ID", _credentials.GetTwitchApp().ClientId);
                request.Headers.Add("Authorization", $"Bearer {accessToken}");

                var response = await _httpClient.SendAsync(request);
                if (response.IsSuccessStatusCode)
                {
                    _logger.LogInformation("[AdminMods] {Action} mod a {UserId} en {BroadcasterId}", add ? "Dio" : "Quitó", userId, broadcasterId);
                    return new ModeratorCallResult(true, new HashSet<string>(), null);
                }

                var body = await response.Content.ReadAsStringAsync();
                _logger.LogWarning("[AdminMods] Twitch rechazó {Action} mod a {UserId} en {BroadcasterId}: {Status} {Body}",
                    add ? "dar" : "quitar", userId, broadcasterId, (int)response.StatusCode, body);
                return ModeratorCallResult.Fail(ClassifyModeratorError(response.StatusCode, body));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in SetModeratorAsync: {UserId} in {BroadcasterId}", userId, broadcasterId);
                return ModeratorCallResult.Fail("failed");
            }
        }

        /// <summary>Lo que devuelve Twitch en moderation/moderators, en una clave corta para admin.</summary>
        private static string ClassifyModeratorError(System.Net.HttpStatusCode status, string body)
        {
            var text = body.ToLowerInvariant();
            if (status == System.Net.HttpStatusCode.Unauthorized)
                return text.Contains("scope") ? "missing_scope" : "token_invalid";
            if (text.Contains("is banned")) return "user_banned";
            if (text.Contains("already a mod")) return "already_mod";
            if (text.Contains("is a vip")) return "is_vip";
            if (text.Contains("not a mod")) return "not_mod";
            if (status == System.Net.HttpStatusCode.TooManyRequests) return "rate_limited";
            return $"twitch_{(int)status}";
        }

        /// <summary>
        /// Elimina un mensaje específico (requiere que el bot sea moderador)
        /// </summary>
        public async Task<bool> DeleteMessageAsync(string channelName, string messageId)
        {
            try
            {
                // Obtener broadcaster_id del canal
                var broadcasterUser = await GetUserByLoginAsync(channelName);
                if (broadcasterUser == null)
                {
                    _logger.LogWarning("Could not get broadcaster for channel: {ChannelName}", channelName);
                    return false;
                }

                // Obtener bot_twitch_id (moderator_id)
                var botTwitchId = await GetBotTwitchIdAsync();
                if (string.IsNullOrEmpty(botTwitchId))
                {
                    _logger.LogWarning("Could not get bot_twitch_id");
                    return false;
                }

                // Obtener User Access Token del bot
                var accessToken = await GetBotUserAccessTokenAsync();
                if (string.IsNullOrEmpty(accessToken))
                {
                    _logger.LogWarning("Could not get bot access token");
                    return false;
                }

                // Crear request
                var request = new HttpRequestMessage(HttpMethod.Delete,
                    $"{TwitchApiBaseUrl}/moderation/chat?broadcaster_id={broadcasterUser.id}&moderator_id={botTwitchId}&message_id={messageId}");

                request.Headers.Add("Client-ID", _credentials.GetTwitchApp().ClientId);
                request.Headers.Add("Authorization", $"Bearer {accessToken}");

                // Enviar request
                var response = await _httpClient.SendAsync(request);

                if (response.IsSuccessStatusCode)
                {
                    _logger.LogInformation("Message deleted in {ChannelName}: {MessageId}", channelName, messageId);
                    return true;
                }
                else
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    _logger.LogWarning("Error deleting message in [{ChannelName}]: {StatusCode} - {ErrorContent}", channelName, response.StatusCode, errorContent);
                    return false;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in DeleteMessageAsync: {MessageId} in {ChannelName}", messageId, channelName);
                return false;
            }
        }

        /// <summary>
        /// Directos en curso de varios canales a la vez (Get Streams, token de app, hasta 100 por llamada).
        /// Devuelve null si Twitch no respondió (así quien llama no confunde "no se pudo saber" con "nadie en vivo").
        /// </summary>
        public async Task<List<TwitchStreamData>?> GetLiveStreamsAsync(IReadOnlyCollection<string> userIds)
        {
            var result = new List<TwitchStreamData>();
            foreach (var chunk in userIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().Chunk(100))
            {
                try
                {
                    var query = string.Join("&", chunk.Select(id => "user_id=" + Uri.EscapeDataString(id)));
                    using var response = await SendWithAppTokenAsync(new HttpRequestMessage(HttpMethod.Get, $"{TwitchApiBaseUrl}/streams?first=100&{query}"));
                    if (!response.IsSuccessStatusCode)
                    {
                        _logger.LogWarning("Error in GetLiveStreamsAsync ({StatusCode})", response.StatusCode);
                        return null;
                    }
                    var parsed = JsonSerializer.Deserialize<TwitchApiResponse<TwitchStreamData>>(await response.Content.ReadAsStringAsync());
                    if (parsed?.data != null) result.AddRange(parsed.data.Where(s => s.type == "live" || string.IsNullOrEmpty(s.type)));
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Error in GetLiveStreamsAsync");
                    return null;
                }
            }
            return result;
        }

        // Canales cuyo token no sirve para leer chatters (falta moderator:read:chatters o venció): no se reintenta en un rato.
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> _chattersNoStreamerToken = new();
        private static readonly TimeSpan ChattersStreamerRetry = TimeSpan.FromMinutes(30);

        /// <summary>
        /// Si el token del streamer tiene un permiso (id.twitch.tv/oauth2/validate). null: no se pudo comprobar.
        /// </summary>
        public async Task<bool?> StreamerHasScopeAsync(string broadcasterId, string scopeName)
        {
            try
            {
                var token = await GetUserAccessTokenAsync(broadcasterId);
                if (string.IsNullOrEmpty(token)) return false;
                using var request = new HttpRequestMessage(HttpMethod.Get, "https://id.twitch.tv/oauth2/validate");
                request.Headers.Add("Authorization", $"OAuth {token}");
                using var response = await _httpClient.SendAsync(request);
                if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized) return false;
                if (!response.IsSuccessStatusCode) return null;
                using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                return doc.RootElement.TryGetProperty("scopes", out var sc) && sc.ValueKind == JsonValueKind.Array
                    && sc.EnumerateArray().Any(x => x.GetString() == scopeName);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "No se pudieron validar los permisos del streamer {Broadcaster}", broadcasterId);
                return null;
            }
        }

        /// <summary>
        /// Lista completa de chatters de un canal (todas las páginas). Primero con el token del streamer
        /// (moderator:read:chatters, moderador = el propio canal); si no sirve, con la cuenta del bot como moderador.
        /// Source: "streamer", "bot" o null si ninguna credencial sirvió (Chatters = null).
        /// </summary>
        public async Task<(List<TwitchChatterData>? Chatters, string? Source)> GetAllChattersAsync(string broadcasterId)
        {
            if (string.IsNullOrWhiteSpace(broadcasterId)) return (null, null);

            var noStreamer = _chattersNoStreamerToken.TryGetValue(broadcasterId, out var until) && until > DateTime.UtcNow;
            if (!noStreamer)
            {
                var userToken = await GetUserAccessTokenAsync(broadcasterId);
                if (!string.IsNullOrEmpty(userToken))
                {
                    var (list, status) = await ReadChatterPagesAsync(broadcasterId, broadcasterId, userToken);
                    if (list != null) { _chattersNoStreamerToken.TryRemove(broadcasterId, out _); return (list, "streamer"); }
                    if (status is 401 or 403) _chattersNoStreamerToken[broadcasterId] = DateTime.UtcNow + ChattersStreamerRetry;
                }
                else _chattersNoStreamerToken[broadcasterId] = DateTime.UtcNow + ChattersStreamerRetry;
            }

            var botId = await GetBotTwitchIdAsync();
            var botToken = await GetBotUserAccessTokenAsync();
            if (!string.IsNullOrEmpty(botId) && !string.IsNullOrEmpty(botToken))
            {
                var (list, _) = await ReadChatterPagesAsync(broadcasterId, botId, botToken);
                if (list != null) return (list, "bot");
            }
            return (null, null);
        }

        /// <summary>Lee todas las páginas de /chat/chatters. Devuelve la lista, o null y el código HTTP del fallo.</summary>
        private async Task<(List<TwitchChatterData>? List, int Status)> ReadChatterPagesAsync(string broadcasterId, string moderatorId, string token)
        {
            var all = new List<TwitchChatterData>();
            string? cursor = null;
            try
            {
                for (var page = 0; page < 50; page++) // tope de 50.000 personas
                {
                    var url = $"{TwitchApiBaseUrl}/chat/chatters?broadcaster_id={Uri.EscapeDataString(broadcasterId)}&moderator_id={Uri.EscapeDataString(moderatorId)}&first=1000";
                    if (cursor != null) url += "&after=" + Uri.EscapeDataString(cursor);
                    using var request = new HttpRequestMessage(HttpMethod.Get, url);
                    request.Headers.Add("Client-ID", _credentials.GetTwitchApp().ClientId);
                    request.Headers.Add("Authorization", $"Bearer {(token.StartsWith("oauth:") ? token[6..] : token)}");
                    using var response = await _httpClient.SendAsync(request);
                    if (!response.IsSuccessStatusCode) return (null, (int)response.StatusCode);

                    using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                    if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
                        foreach (var c in data.EnumerateArray())
                            all.Add(new TwitchChatterData
                            {
                                user_id = c.TryGetProperty("user_id", out var id) ? id.GetString() ?? "" : "",
                                user_login = c.TryGetProperty("user_login", out var lg) ? lg.GetString() ?? "" : "",
                                user_name = c.TryGetProperty("user_name", out var nm) ? nm.GetString() ?? "" : "",
                            });
                    cursor = doc.RootElement.TryGetProperty("pagination", out var p) && p.ValueKind == JsonValueKind.Object
                        && p.TryGetProperty("cursor", out var cur) ? cur.GetString() : null;
                    if (string.IsNullOrEmpty(cursor)) break;
                }
                return (all, 200);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error leyendo chatters de {Broadcaster}", broadcasterId);
                return (null, 0);
            }
        }

        /// <summary>
        /// Obtiene la lista de usuarios conectados en el chat (chatters)
        /// </summary>
        public async Task<List<string>> GetChattersAsync(string channelName)
        {
            try
            {
                // Obtener broadcaster_id del canal
                var broadcasterUser = await GetUserByLoginAsync(channelName);
                if (broadcasterUser == null)
                {
                    _logger.LogWarning("Could not get broadcaster for channel: {ChannelName}", channelName);
                    return new List<string>();
                }

                // Obtener bot_twitch_id (moderator_id)
                var botTwitchId = await GetBotTwitchIdAsync();
                if (string.IsNullOrEmpty(botTwitchId))
                {
                    _logger.LogWarning("No se pudo obtener bot_twitch_id para chatters");
                    return new List<string>();
                }

                // Obtener User Access Token del bot
                var accessToken = await GetBotUserAccessTokenAsync();
                if (string.IsNullOrEmpty(accessToken))
                {
                    _logger.LogWarning("No se pudo obtener access token del bot para chatters");
                    return new List<string>();
                }

                // Crear request para obtener chatters (máximo 1000 por página)
                var request = new HttpRequestMessage(HttpMethod.Get,
                    $"{TwitchApiBaseUrl}/chat/chatters?broadcaster_id={broadcasterUser.id}&moderator_id={botTwitchId}&first=1000");

                request.Headers.Add("Client-ID", _credentials.GetTwitchApp().ClientId);
                request.Headers.Add("Authorization", $"Bearer {accessToken}");

                // Enviar request
                var response = await _httpClient.SendAsync(request);

                if (response.IsSuccessStatusCode)
                {
                    var json = await response.Content.ReadAsStringAsync();
                    var result = JsonSerializer.Deserialize<TwitchChattersResponse>(json);

                    if (result?.data != null && result.data.Any())
                    {
                        var chatters = result.data.Select(c => c.user_login).ToList();
                        _logger.LogInformation("Obtained {ChatterCount} chatters in {ChannelName}", chatters.Count, channelName);
                        return chatters;
                    }

                    return new List<string>();
                }
                else
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    _logger.LogWarning("Error obtaining chatters in [{ChannelName}]: {StatusCode} - {ErrorContent}", channelName, response.StatusCode, errorContent);
                    return new List<string>();
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in GetChattersAsync: {ChannelName}", channelName);
                return new List<string>();
            }
        }

        /// <summary>
        /// Si el usuario sigue el canal y desde cuándo (followed_at). Follows es null si no se pudo saber
        /// (sin token del streamer o error de la API); Since solo viene cuando sigue.
        /// </summary>
        public async Task<(bool? Follows, DateTime? Since)> GetFollowInfoAsync(string broadcasterId, string userId)
        {
            try
            {
                var token = await GetUserAccessTokenAsync(broadcasterId);
                if (string.IsNullOrEmpty(token)) return (null, null);

                var request = new HttpRequestMessage(HttpMethod.Get,
                    $"{TwitchApiBaseUrl}/channels/followers?broadcaster_id={broadcasterId}&user_id={userId}");
                request.Headers.Add("Client-ID", _credentials.GetTwitchApp().ClientId);
                request.Headers.Add("Authorization", $"Bearer {token}");
                var response = await _httpClient.SendAsync(request);
                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("GetFollowInfoAsync: {Status} en {BroadcasterId}", (int)response.StatusCode, broadcasterId);
                    return (null, null);
                }

                var json = await response.Content.ReadAsStringAsync();
                var first = JsonSerializer.Deserialize<TwitchFollowersResponse>(json)?.data?.FirstOrDefault();
                if (first == null) return (false, null);
                return (true, DateTime.TryParse(first.followed_at, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var since) ? since : null);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in GetFollowInfoAsync: {BroadcasterId}", broadcasterId);
                return (null, null);
            }
        }

        /// <summary>
        /// ¿El usuario sigue el canal? Usa el token del streamer (moderator:read:followers). null si no se pudo saber.
        /// </summary>
        public async Task<bool?> IsFollowerAsync(string broadcasterId, string userId)
        {
            try
            {
                var token = await GetUserAccessTokenAsync(broadcasterId);
                if (string.IsNullOrEmpty(token)) return null;

                var request = new HttpRequestMessage(HttpMethod.Get,
                    $"{TwitchApiBaseUrl}/channels/followers?broadcaster_id={broadcasterId}&user_id={userId}");
                request.Headers.Add("Client-ID", _credentials.GetTwitchApp().ClientId);
                request.Headers.Add("Authorization", $"Bearer {token}");
                var response = await _httpClient.SendAsync(request);
                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("IsFollowerAsync: {Status} en {BroadcasterId}", (int)response.StatusCode, broadcasterId);
                    return null;
                }

                var json = await response.Content.ReadAsStringAsync();
                return (JsonSerializer.Deserialize<TwitchFollowersResponse>(json)?.data?.Count ?? 0) > 0;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in IsFollowerAsync: {BroadcasterId}", broadcasterId);
                return null;
            }
        }

        /// <summary>
        /// Pregunta a Twitch, en directo, si un usuario concreto sigue hoy el canal (token del streamer).
        /// Follows = null si no se pudo saber (sin token, error de Twitch).
        /// </summary>
        public async Task<TwitchFollowCheck> CheckUserFollowsChannelAsync(string broadcasterId, string userId)
        {
            try
            {
                var token = await GetUserAccessTokenAsync(broadcasterId);
                if (string.IsNullOrEmpty(token)) return new TwitchFollowCheck(null, null, "no_token");

                var url = $"{TwitchApiBaseUrl}/channels/followers?broadcaster_id={Uri.EscapeDataString(broadcasterId)}&user_id={Uri.EscapeDataString(userId)}";
                var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.Add("Client-ID", _credentials.GetTwitchApp().ClientId);
                request.Headers.Add("Authorization", $"Bearer {token}");

                var response = await _httpClient.SendAsync(request);
                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("CheckUserFollowsChannelAsync {Status} para broadcaster {B}", (int)response.StatusCode, broadcasterId);
                    return new TwitchFollowCheck(null, null, $"http_{(int)response.StatusCode}");
                }

                var result = JsonSerializer.Deserialize<TwitchFollowersResponse>(
                    await response.Content.ReadAsStringAsync(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                var hit = result?.data?.FirstOrDefault(f => f.user_id == userId);
                return hit != null ? new TwitchFollowCheck(true, hit.followed_at, null) : new TwitchFollowCheck(false, null, null);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error en CheckUserFollowsChannelAsync: {B}", broadcasterId);
                return new TwitchFollowCheck(null, null, "exception");
            }
        }

        /// <summary>
        /// Obtiene todos los seguidores de un canal de Twitch con paginación
        /// </summary>
        public async Task<List<TwitchFollowerData>> GetChannelFollowersAsync(string broadcasterId)
            => (await FetchChannelFollowersAsync(broadcasterId)).Followers;

        /// <summary>
        /// Igual que GetChannelFollowersAsync pero dice si la lista llegó completa. Una lista cortada a
        /// mitad (error, token, red) NUNCA debe usarse para detectar unfollows.
        /// </summary>
        public async Task<TwitchFollowersFetchResult> FetchChannelFollowersAsync(string broadcasterId, Func<int, bool>? stopIfTotal = null)
        {
            var allFollowers = new List<TwitchFollowerData>();
            string? cursor = null;
            var complete = false;
            var reportedTotal = 0;
            string? failure = null;

            try
            {
                // IMPORTANTE: Usar el User Access Token del broadcaster, NO el App Access Token
                // El endpoint de followers requiere el scope moderator:read:followers
                var token = await GetUserAccessTokenAsync(broadcasterId);
                if (string.IsNullOrEmpty(token))
                {
                    _logger.LogError($"No se pudo obtener User Access Token para broadcaster {broadcasterId}");
                    return new TwitchFollowersFetchResult(allFollowers, false, 0, "no_token");
                }

                _logger.LogInformation($"📡 Obteniendo followers con User Access Token para broadcaster {broadcasterId}");

                int pageCount = 0;
                do
                {
                    pageCount++;
                    var url = $"{TwitchApiBaseUrl}/channels/followers?broadcaster_id={broadcasterId}&first=100";
                    if (!string.IsNullOrEmpty(cursor))
                    {
                        url += $"&after={cursor}";
                    }

                    _logger.LogDebug($"🔄 Página {pageCount}: Solicitando hasta 100 followers (cursor: {cursor ?? "null"})");

                    var request = new HttpRequestMessage(HttpMethod.Get, url);
                    request.Headers.Add("Client-ID", _credentials.GetTwitchApp().ClientId);
                    request.Headers.Add("Authorization", $"Bearer {token}");

                    var response = await _httpClient.SendAsync(request);
                    if (!response.IsSuccessStatusCode)
                    {
                        var error = await response.Content.ReadAsStringAsync();
                        _logger.LogWarning($"Error en GetChannelFollowersAsync ({response.StatusCode}): {error}");
                        failure = $"http_{(int)response.StatusCode}";
                        cursor = null;
                        goto fetchDone;
                    }

                    var json = await response.Content.ReadAsStringAsync();
                    _logger.LogDebug($"📄 Página {pageCount} - Respuesta JSON (primeros 500 chars): {json.Substring(0, Math.Min(500, json.Length))}...");

                    var options = new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    };
                    var result = JsonSerializer.Deserialize<TwitchFollowersResponse>(json, options);

                    if (result?.data != null && result.data.Any())
                    {
                        allFollowers.AddRange(result.data);
                        _logger.LogInformation($"✅ Página {pageCount}: Obtenidos {result.data.Count} followers (total acumulado: {allFollowers.Count})");
                    }
                    else
                    {
                        _logger.LogWarning($"⚠️ Página {pageCount}: No hay datos en la respuesta");
                    }

                    if (result != null && result.total > reportedTotal) reportedTotal = result.total;
                    if (pageCount == 1 && stopIfTotal != null && result != null && stopIfTotal(result.total))
                    {
                        failure = "skipped_large";
                        goto fetchDone;
                    }
                    cursor = result?.pagination?.Cursor;
                    _logger.LogInformation($"📍 Página {pageCount} - Total en respuesta: {result?.total ?? 0}, Cursor: '{cursor ?? "null"}', ¿Continuar?: {!string.IsNullOrEmpty(cursor)}");

                    if (result?.pagination == null)
                    {
                        _logger.LogWarning($"⚠️ Página {pageCount}: pagination es null en la respuesta");
                        failure = "no_pagination";
                        goto fetchDone;
                    }
                } while (!string.IsNullOrEmpty(cursor));

                fetchDone:
                complete = failure == null;
                _logger.LogInformation($"🎯 Total de followers obtenidos: {allFollowers.Count} para broadcaster {broadcasterId} (completa={complete})");
                return new TwitchFollowersFetchResult(allFollowers, complete, reportedTotal, failure);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error en GetChannelFollowersAsync: {broadcasterId}");
                return new TwitchFollowersFetchResult(allFollowers, false, reportedTotal, "exception");
            }
        }
    }

    // DTOs para respuestas de Twitch API
    public class TwitchApiResponse<T>
    {
        public List<T>? data { get; set; }
    }

    public class TwitchUserData
    {
        public string id { get; set; } = "";
        public string login { get; set; } = "";
        public string display_name { get; set; } = "";
        public string profile_image_url { get; set; } = "";
        public string created_at { get; set; } = ""; // Fecha de creación de la cuenta Twitch
        public string broadcaster_type { get; set; } = ""; // partner, affiliate o vacío
        public string offline_image_url { get; set; } = "";
    }

    public class TwitchClipData
    {
        public string id { get; set; } = "";
        /// <summary>Canal al que pertenece el clip (para comprobar que es del propio canal).</summary>
        public string broadcaster_id { get; set; } = "";
        public string url { get; set; } = "";
        public string title { get; set; } = "";
        public int view_count { get; set; }
        public string creator_name { get; set; } = "";
        public string created_at { get; set; } = "";
        public string thumbnail_url { get; set; } = "";
        public double duration { get; set; }
    }

    public class TwitchPagedResponse<T>
    {
        public List<T>? data { get; set; }
        public TwitchCursor? pagination { get; set; }
    }

    public class TwitchCursor
    {
        public string? cursor { get; set; }
    }

    public class TwitchClipPage
    {
        public List<TwitchClipData> Clips { get; set; } = new();
        public string? Cursor { get; set; }
        public bool Failed { get; set; }
    }

    public class TwitchCreatedClip
    {
        public string id { get; set; } = "";
        public string edit_url { get; set; } = "";
    }

    /// <summary>Resultado de pedir un clip a Twitch. ErrorCode: no_token, no_scope, offline, clips_disabled, clips_restricted, token_user_banned, automod_title, not_clippable, bad_request, rate_limited, twitch_unavailable, unknown.</summary>
    public class TwitchCreateClipResult
    {
        public bool Success { get; set; }
        public string? ClipId { get; set; }
        public string? EditUrl { get; set; }
        public string? ErrorCode { get; set; }
        public int StatusCode { get; set; }

        public static TwitchCreateClipResult Fail(string code, int status) =>
            new() { Success = false, ErrorCode = code, StatusCode = status };
    }

    public class TwitchChannelData
    {
        public string broadcaster_id { get; set; } = "";
        public string broadcaster_name { get; set; } = "";
        public string game_name { get; set; } = "";
        public string game_id { get; set; } = "";
        public string title { get; set; } = "";
        public List<string>? tags { get; set; }
    }

    public class TwitchStreamData
    {
        public string id { get; set; } = "";
        public string user_id { get; set; } = "";
        public string user_login { get; set; } = "";
        public string user_name { get; set; } = "";
        public string game_id { get; set; } = "";
        public string game_name { get; set; } = "";
        public string type { get; set; } = "";
        public string title { get; set; } = "";
        public int viewer_count { get; set; }
        public string started_at { get; set; } = "";
        public string thumbnail_url { get; set; } = "";
    }

    public class ShoutoutData
    {
        public string UserId { get; set; } = "";
        public string Username { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string ProfileImageUrl { get; set; } = "";
        public string GameName { get; set; } = "";
        public string? ClipUrl { get; set; }
        public string? ClipId { get; set; }
        // Datos extra para el overlay (fase 2 del rediseño de Shoutout)
        public string BroadcasterType { get; set; } = "";
        public string? OfflineImageUrl { get; set; }
        public string Title { get; set; } = "";
        public List<string> Tags { get; set; } = new();
        public bool IsLive { get; set; }
        public int? Followers { get; set; }
        public string? ClipTitle { get; set; }
        public int? ClipViews { get; set; }
        public string? ClipCreator { get; set; }
        public string? ClipThumbnailUrl { get; set; }
        public double? ClipDuration { get; set; }
    }

    /// <summary>Cómo se elige el clip del !so.</summary>
    public class ShoutoutClipOptions
    {
        /// <summary>random (al azar entre los más vistos, como siempre), top (el más visto), recent (el más nuevo) o days (al azar de los últimos N días).</summary>
        public string Mode { get; set; } = "random";
        public int Days { get; set; } = 30;
        /// <summary>days/recent: si no hay clips en el rango, usar cualquiera.</summary>
        public bool Fallback { get; set; } = true;
    }

    public class TwitchChattersResponse
    {
        public List<TwitchChatterData>? data { get; set; }
        public TwitchPagination? pagination { get; set; }
        public int total { get; set; }
    }

    public class TwitchChatterData
    {
        public string user_id { get; set; } = "";
        public string user_login { get; set; } = "";
        public string user_name { get; set; } = "";
    }

    /// <summary>Respuesta de Twitch a «¿este usuario sigue el canal hoy?». Follows=null: no se pudo saber.</summary>
    public record TwitchFollowCheck(bool? Follows, string? FollowedAt, string? Failure);

    /// <summary>Resultado de bajar la lista de seguidores: Complete=false si se cortó a mitad.</summary>
    public record TwitchFollowersFetchResult(List<TwitchFollowerData> Followers, bool Complete, int Total, string? Failure);

    public class TwitchFollowersResponse
    {
        public List<TwitchFollowerData>? data { get; set; }
        public TwitchPagination? pagination { get; set; }
        public int total { get; set; }
    }

    public class TwitchFollowerData
    {
        public string user_id { get; set; } = "";
        public string user_name { get; set; } = "";
        public string user_login { get; set; } = "";
        public string followed_at { get; set; } = "";
    }
}