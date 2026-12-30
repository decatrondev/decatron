using Decatron.Core.Models;

namespace Decatron.Services.Accounts
{
    /// <summary>Pone el bot a trabajar en un canal de Twitch recién autorizado: entra al chat y pide sus eventos. Lo usan el inicio de sesión y «Mis cuentas».</summary>
    public sealed class TwitchChannelStarter
    {
        private readonly TwitchBotService _botService;
        private readonly EventSubService _eventSubService;
        private readonly ILogger<TwitchChannelStarter> _logger;

        public TwitchChannelStarter(TwitchBotService botService, EventSubService eventSubService, ILogger<TwitchChannelStarter> logger)
        {
            _botService = botService;
            _eventSubService = eventSubService;
            _logger = logger;
        }

        public void Start(User user)
        {
            _logger.LogInformation("Connecting bot to channel: {Login}", user.Login);
            if (_botService.IsConnected) _botService.JoinChannel(user.Login);
            if (string.IsNullOrEmpty(user.TwitchId)) return;

            // Suscripciones de EventSub en segundo plano
            var twitchId = user.TwitchId;
            var userLogin = user.Login;

            _ = Task.Run(async () =>
            {
                try
                {
                    _logger.LogInformation($"🔔 Verificando suscripciones EventSub para {userLogin} (paralelo)");

                    // Mismo criterio que EventSubBackgroundService: streamers se
                    // suscriben por conduit si hay uno disponible, webhook como
                    // fallback. Sin esto, cada login/reconexión revivía
                    // suscripciones webhook aunque el streamer ya estuviera
                    // migrado — encontrado el 5 ago 2026 al cerrar la migración.
                    var transportMode = EventSubTransportMode.Webhook;
                    string? conduitId = null;
                    var conduitsResult = await _eventSubService.GetConduitsAsync();
                    if (conduitsResult.Success && !string.IsNullOrEmpty(conduitsResult.ResponseBody))
                    {
                        try
                        {
                            var conduitsJson = System.Text.Json.JsonDocument.Parse(conduitsResult.ResponseBody);
                            var conduitsData = conduitsJson.RootElement.GetProperty("data");
                            if (conduitsData.GetArrayLength() > 0)
                            {
                                conduitId = conduitsData[0].GetProperty("id").GetString();
                                transportMode = EventSubTransportMode.Conduit;
                            }
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "Error parseando la lista de conduits, se sigue con webhook");
                        }
                    }

                    var tasks = new Dictionary<string, Task<EventSubSubscriptionResult>>
                    {
                        ["Chat"] = _eventSubService.EnsureSubscriptionAsync(twitchId, transportMode, conduitId),
                        ["Chat removals"] = _eventSubService.EnsureChatRemovalEventsAsync(twitchId, transportMode, conduitId),
                        ["Channel Points"] = _eventSubService.EnsureChannelPointsSubscriptionAsync(twitchId, transportMode, conduitId),
                        ["Follows"] = _eventSubService.EnsureFollowsSubscriptionAsync(twitchId, transportMode, conduitId),
                        ["Bits"] = _eventSubService.EnsureCheerSubscriptionAsync(twitchId, transportMode, conduitId),
                        ["Subs"] = _eventSubService.EnsureSubscriptionsSubscriptionAsync(twitchId, transportMode, conduitId),
                        ["Gift Subs"] = _eventSubService.EnsureGiftSubsSubscriptionAsync(twitchId, transportMode, conduitId),
                        ["Raids"] = _eventSubService.EnsureRaidSubscriptionAsync(twitchId, transportMode, conduitId),
                        ["Hype Train"] = _eventSubService.EnsureHypeTrainSubscriptionAsync(twitchId, transportMode, conduitId),
                        ["Channel Update"] = _eventSubService.EnsureChannelUpdateSubscriptionAsync(twitchId, transportMode, conduitId)
                    };

                    await Task.WhenAll(tasks.Values);

                    foreach (var (name, task) in tasks)
                    {
                        var result = await task;
                        if (result.Success)
                        {
                            _logger.LogInformation(result.Message.Contains("ya existe")
                                ? $"✅ {userLogin}: {name} ya existía"
                                : $"🆕 {userLogin}: {name} creada");
                        }
                        else
                        {
                            _logger.LogWarning($"⚠️ {userLogin}: {name} falló - {result.Message}");
                        }
                    }

                    _logger.LogInformation($"✅ {userLogin}: EventSub completado ({tasks.Count} grupos en paralelo)");
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, $"❌ Error registrando suscripciones EventSub para {userLogin}");
                }
            });
        }
    }
}
