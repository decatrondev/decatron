using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Decatron.Core.Models;
using Decatron.Core.Services.Moderation;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.Payments
{
    /// <summary>
    /// Reglas de la pestaña Seguridad de Tips que antes no se aplicaban: filtro de palabras (la lista de la moderación del chat,
    /// sobre el nombre y el mensaje) y espera entre donaciones (por IP de quien dona, desde su última donación completada).
    /// Lo usan los dos medios de pago. Si el filtro falla, no frena el pago (función accesoria).
    /// </summary>
    public class TipsRequestGuard
    {
        private readonly IEnumerable<IModerationFilter> _filters;
        private readonly IMemoryCache _cache;
        private readonly ILogger<TipsRequestGuard> _logger;

        public TipsRequestGuard(IEnumerable<IModerationFilter> filters, IMemoryCache cache, ILogger<TipsRequestGuard> logger)
        {
            _filters = filters; _cache = cache; _logger = logger;
        }

        /// <summary>IP real de quien dona (detrás de Cloudflare y nginx).</summary>
        public static string ClientIp(HttpContext http)
        {
            var cf = http.Request.Headers["CF-Connecting-IP"].ToString();
            if (!string.IsNullOrWhiteSpace(cf)) return cf.Trim();
            var xff = http.Request.Headers["X-Forwarded-For"].ToString();
            if (!string.IsNullOrWhiteSpace(xff)) return xff.Split(',')[0].Trim();
            return http.Connection.RemoteIpAddress?.ToString() ?? "";
        }

        private static string Key(string channel, string ip) => $"tips_cooldown_{channel.ToLowerInvariant()}_{ip}";

        /// <summary>Clave de error para el cliente, o null si se puede seguir: cooldown | message_blocked.</summary>
        public async Task<string?> CheckAsync(TipsConfig config, string donorName, string? message, string ip)
        {
            if (config.CooldownSeconds > 0 && !string.IsNullOrEmpty(ip) && _cache.TryGetValue(Key(config.ChannelName, ip), out _))
                return "cooldown";

            if (config.BadWordsFilter)
            {
                var filter = _filters.FirstOrDefault(f => f.Key == BannedWordsFilter.FilterKey);
                if (filter != null)
                {
                    try
                    {
                        foreach (var text in new[] { donorName, message })
                        {
                            if (string.IsNullOrWhiteSpace(text)) continue;
                            var hit = await filter.CheckAsync(new ModerationMessage { Channel = config.ChannelName.ToLowerInvariant(), Text = text }, new ModerationFilter());
                            if (hit != null) return "message_blocked";
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "[Tips] No se pudo revisar el filtro de palabras de {Channel}", config.ChannelName);
                    }
                }
            }
            return null;
        }

        /// <summary>Empieza la espera de esta IP tras una donación completada.</summary>
        public void MarkCompleted(TipsConfig? config, string ip)
        {
            if (config == null || config.CooldownSeconds <= 0 || string.IsNullOrEmpty(ip)) return;
            _cache.Set(Key(config.ChannelName, ip), true, TimeSpan.FromSeconds(config.CooldownSeconds));
        }
    }
}
