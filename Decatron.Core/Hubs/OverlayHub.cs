using Decatron.Core.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.SignalR;

namespace Decatron.Hubs
{
    /// <summary>
    /// SignalR Hub for real-time overlay updates.
    /// JoinChannel/LeaveChannel are intentionally anonymous because OBS browser sources
    /// (overlays) cannot carry authentication tokens.
    /// All data pushing is done server-side via IHubContext in OverlayNotificationService.
    /// </summary>
    public class OverlayHub : Hub
    {
        private readonly ILogger<OverlayHub> _logger;

        // Track which channels have active overlay connections
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> _activeChannels = new();

        /// <summary>
        /// Qué overlay hay al otro lado de cada conexión.
        ///
        /// Todos los overlays de un canal se unen al mismo grupo `overlay_{canal}`, así
        /// que el contador de arriba no distingue una alerta de un Speak Chat. Cuando un
        /// streamer dice "no me suena", saber que su canal tiene ocho conexiones no
        /// responde nada: la pregunta es si alguna de ellas es la que debía sonar.
        /// </summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Channel, string Type)> _connections = new();

        /// <summary>
        /// Qué variante mostró cada overlay multiplataforma al conectarse ("all", "twitch" o "kick"). Es aparte de
        /// <c>_connections</c> para no cambiarle la forma a los demás módulos; solo lo llama quien lo necesite.
        /// </summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _variants = new();

        /// <summary>
        /// Cuántos overlays de un tipo hay conectados a un canal, por variante. Los que no declararon variante
        /// (un overlay abierto con código viejo) cuentan como "all".
        /// </summary>
        public static Dictionary<string, int> CountOverlayVariants(string channel, string type)
        {
            var result = new Dictionary<string, int> { ["all"] = 0, ["twitch"] = 0, ["kick"] = 0 };
            foreach (var kv in _connections)
            {
                if (!string.Equals(kv.Value.Channel, channel, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(kv.Value.Type, type, StringComparison.OrdinalIgnoreCase)) continue;
                var variant = _variants.TryGetValue(kv.Key, out var v) && result.ContainsKey(v) ? v : "all";
                result[variant]++;
            }
            return result;
        }

        /// <summary>
        /// F4.3 — Lo que cada overlay de Sound Alerts informa de su cola (la cola vive en el navegador de OBS). Es aparte de
        /// <c>_connections</c> para no cambiarle la forma a los demás módulos; se borra al desconectarse.
        /// </summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SoundQueueState> _soundQueues = new();

        /// <summary>Cola informada por los overlays de Sound Alerts conectados a cualquiera de esos grupos (sin el prefijo "overlay_").</summary>
        public static List<SoundQueueState> GetSoundQueues(IEnumerable<string> channels)
        {
            var set = new HashSet<string>(channels.Where(c => !string.IsNullOrEmpty(c)), StringComparer.OrdinalIgnoreCase);
            return _soundQueues.Values.Where(q => set.Contains(q.Channel)).OrderBy(q => q.Variant).ToList();
        }

        public static bool HasActiveClients(string channel) => _activeChannels.TryGetValue(channel, out var count) && count > 0;
        public static IEnumerable<string> GetActiveChannels() => _activeChannels.Where(kv => kv.Value > 0).Select(kv => kv.Key);

        /// <summary>Cuántos overlays de un tipo concreto hay conectados a un canal.</summary>
        public static int CountOverlays(string channel, string type) =>
            _connections.Count(kv =>
                string.Equals(kv.Value.Channel, channel, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(kv.Value.Type, type, StringComparison.OrdinalIgnoreCase));

        /// <summary>Los tipos de overlay conectados a un canal, para diagnóstico.</summary>
        public static string DescribeOverlays(string channel)
        {
            var types = _connections
                .Where(kv => string.Equals(kv.Value.Channel, channel, StringComparison.OrdinalIgnoreCase))
                .GroupBy(kv => kv.Value.Type)
                .Select(g => $"{g.Key}={g.Count()}")
                .ToList();

            return types.Count == 0 ? "ninguno" : string.Join(", ", types);
        }

        private readonly ITenantResolver _tenants;
        private readonly IConfiguration _config;
        private readonly Decatron.Core.Services.ChannelAudioGate _audioGate;

        // Un aviso por canal cada hora (Fase 2 plataforma, modo sombra).
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> _tenantSeen = new();

        public OverlayHub(ILogger<OverlayHub> logger, ITenantResolver tenants, IConfiguration config, Decatron.Core.Services.ChannelAudioGate audioGate)
        {
            _audioGate = audioGate;
            _logger = logger;
            _tenants = tenants;
            _config = config;
        }

        /// <summary>Fase 2 (sombra): resuelve el tenant del canal del overlay y registra si no se pudo. No cambia nada más.</summary>
        private void ShadowResolveTenant(string channel)
        {
            try
            {
                if (!TenantMode.IsOn(_config[TenantMode.ConfigKey])) return;
                var res = _tenants.ByChannelKey(channel);
                if (res.Resolved) return;
                var now = DateTime.UtcNow;
                if (_tenantSeen.TryGetValue(channel, out var last) && now - last < TimeSpan.FromHours(1)) return;
                _tenantSeen[channel] = now;
                _logger.LogWarning("tenant.ambiguous key={Key} path=OverlayHub.JoinChannel fallback=1", channel);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "tenant.overlayhub_error");
            }
        }

        public async Task JoinChannel(string channel)
        {
            try
            {
                ShadowResolveTenant(channel);
                await Groups.AddToGroupAsync(Context.ConnectionId, $"overlay_{channel}");
                _activeChannels.AddOrUpdate(channel, 1, (_, count) => count + 1);
                // El tipo llega después, con RegisterOverlay. Los overlays viejos que
                // nunca lo llamen se quedan como "sin identificar", que ya dice algo.
                _connections[Context.ConnectionId] = (channel, "sin identificar");
                _logger.LogInformation("Client {ConnectionId} joined overlay_{Channel} (active: {Count})", Context.ConnectionId, channel, _activeChannels.GetValueOrDefault(channel));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error al unir cliente {Context.ConnectionId} al canal overlay_{channel}");
            }
        }


        /// <summary>
        /// Dice qué overlay es esta conexión ("speak_chat", "event_alerts"…). Se llama
        /// justo después de JoinChannel.
        /// </summary>
        public Task RegisterOverlay(string channel, string overlayType)
        {
            _connections[Context.ConnectionId] = (channel, overlayType ?? "sin identificar");
            _logger.LogInformation(
                "Overlay {Type} registrado en {Channel} (conectados ahora: {Detalle})",
                overlayType, channel, DescribeOverlays(channel));
            return Task.CompletedTask;
        }

        /// <summary>
        /// El overlay terminó de reproducir la voz del turno <paramref name="turnId"/>: el canal queda libre
        /// para la siguiente (ver <see cref="Decatron.Core.Services.ChannelAudioGate"/>).
        /// </summary>
        public Task AudioTurnEnded(string channel, string turnId)
        {
            if (!string.IsNullOrEmpty(channel) && !string.IsNullOrEmpty(turnId))
                _audioGate.Complete(channel, turnId);
            return Task.CompletedTask;
        }

        /// <summary>
        /// F4.3 — El overlay de Sound Alerts informa su cola: si algo suena (y qué), cuántos esperan, si está en pausa y cuántos
        /// descartó por cola llena. Solo lo guarda una conexión ya registrada como "soundalerts"; los números se acotan.
        /// </summary>
        public Task ReportSoundQueue(bool playing, string? current, int waiting, bool paused, int dropped)
        {
            if (!_connections.TryGetValue(Context.ConnectionId, out var info) ||
                !string.Equals(info.Type, "soundalerts", StringComparison.OrdinalIgnoreCase)) return Task.CompletedTask;
            var cut = current == null ? null : current.Length <= 100 ? current : current[..100];
            var state = new SoundQueueState(info.Channel, _variants.TryGetValue(Context.ConnectionId, out var v) ? v : "all",
                playing, playing ? cut : null, Math.Clamp(waiting, 0, 1000), paused, Math.Clamp(dropped, 0, 1_000_000), DateTime.UtcNow);
            var before = _soundQueues.TryGetValue(Context.ConnectionId, out var prev) ? prev.Dropped : 0;
            _soundQueues[Context.ConnectionId] = state;
            if (state.Dropped > before)
                _logger.LogWarning("[SoundQueue] Cola llena en {Channel}: {Count} sonido(s) descartado(s) (total {Total})",
                    info.Channel, state.Dropped - before, state.Dropped);
            return Task.CompletedTask;
        }

        /// <summary>
        /// F8.2 — El overlay de Sound Alerts avisa que ese sonido empezó a sonar: los overlays de la biblioteca vuelven a pedir su estado.
        /// Solo vale desde una conexión registrada como "soundalerts" y para un id que el servidor mandó a ese canal.
        /// </summary>
        public async Task SoundStarted(string id)
        {
            if (!_connections.TryGetValue(Context.ConnectionId, out var info) ||
                !string.Equals(info.Type, "soundalerts", StringComparison.OrdinalIgnoreCase)) return;
            if (SoundStarts.Started(id, info.Channel, DateTime.UtcNow, out var sound) is not string key) return;
            await Clients.Group($"overlay_{key}").SendAsync("SoundOverlaysChanged");
            if (sound is not { ChatChannel: string chat, ChatText: string text }) return;
            try
            {
                // Mensaje «al sonar»: lo arma el servidor al mandar el sonido; el overlay solo avisa el id
                var sp = Context.GetHttpContext()?.RequestServices;
                var sender = sp?.GetService(typeof(Decatron.Core.Interfaces.IMessageSender)) as Decatron.Core.Interfaces.IMessageSender;
                if (sender != null) await sender.SendMessageAsync(chat, text);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[SoundBoard] No se pudo escribir en el chat de {Channel} al sonar", chat);
            }
        }

        /// <summary>Qué variante muestra esta conexión ("all", "twitch" o "kick"). Se llama después de RegisterOverlay</summary>
        public Task SetOverlayVariant(string variant)
        {
            var v = (variant ?? "").Trim().ToLowerInvariant();
            if (v is "all" or "twitch" or "kick") _variants[Context.ConnectionId] = v;
            return Task.CompletedTask;
        }

        public async Task LeaveChannel(string channel)
        {
            try
            {
                await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"overlay_{channel}");
                _activeChannels.AddOrUpdate(channel, 0, (_, count) => Math.Max(0, count - 1));
                _connections.TryRemove(Context.ConnectionId, out _);
                _variants.TryRemove(Context.ConnectionId, out _);
                _soundQueues.TryRemove(Context.ConnectionId, out _);
                _logger.LogInformation("Client {ConnectionId} left overlay_{Channel} (active: {Count})", Context.ConnectionId, channel, _activeChannels.GetValueOrDefault(channel));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error removing client {ConnectionId} from overlay_{Channel}", Context.ConnectionId, channel);
            }
        }

        public override async Task OnConnectedAsync()
        {
            try
            {
                _logger.LogDebug($"Cliente {Context.ConnectionId} conectado a SignalR");
                await base.OnConnectedAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error en OnConnectedAsync para {Context.ConnectionId}");
            }
        }

        public override async Task OnDisconnectedAsync(Exception? exception)
        {
            try
            {
                // Una fuente de OBS que se cierra no llama a LeaveChannel: simplemente
                // desaparece. Sin esto el contador solo subía, y un canal sin nadie
                // mirando seguía diciendo que tenía ocho overlays conectados.
                _variants.TryRemove(Context.ConnectionId, out _);
                _soundQueues.TryRemove(Context.ConnectionId, out _);
                if (_connections.TryRemove(Context.ConnectionId, out var info))
                {
                    _activeChannels.AddOrUpdate(info.Channel, 0, (_, count) => Math.Max(0, count - 1));
                    _logger.LogInformation(
                        "Overlay {Type} desconectado de {Channel} (quedan: {Detalle})",
                        info.Type, info.Channel, DescribeOverlays(info.Channel));
                }

                if (exception != null)
                {
                    _logger.LogWarning(exception, $"Cliente {Context.ConnectionId} desconectado con error");
                }
                else
                {
                    _logger.LogDebug($"Cliente {Context.ConnectionId} desconectado normalmente");
                }

                await base.OnDisconnectedAsync(exception);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error en OnDisconnectedAsync para {Context.ConnectionId}");
            }
        }
    }

    /// <summary>F4.3 — Cola de un overlay de Sound Alerts, tal como la informó (Channel sin el prefijo "overlay_").</summary>
    public sealed record SoundQueueState(string Channel, string Variant, bool Playing, string? Current, int Waiting, bool Paused, int Dropped, DateTime ReportedAt);
}
