using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Core.Interfaces;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json.Linq;

namespace Decatron.Services.ViewerRoles
{
    /// <summary>
    /// Qué canales tienen activa la tabla de roles (por tenant), guardado 5 minutos en memoria para no ir a la base en cada mensaje del
    /// chat. Invalidate() lo vuelve a leer al prender o apagar un canal.
    /// </summary>
    public sealed class ViewerRoleChannelCache
    {
        private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(5);
        private readonly IServiceScopeFactory _scopes;
        private readonly IMemoryCache _cache;
        private int _version;

        public ViewerRoleChannelCache(IServiceScopeFactory scopes, IMemoryCache cache) { _scopes = scopes; _cache = cache; }

        public void Invalidate() => Interlocked.Increment(ref _version);

        public async Task<bool> IsTrackedAsync(string platform, string? broadcasterId)
        {
            if (string.IsNullOrEmpty(broadcasterId)) return false;
            var key = $"vr-tracked:{TenantAmbient.Current ?? 1}:{Volatile.Read(ref _version)}";
            if (!_cache.TryGetValue(key, out HashSet<string>? set) || set == null)
            {
                using var scope = _scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<DecatronDbContext>();
                set = (await db.ViewerRoleChannels.AsNoTracking().Where(c => c.Enabled).Select(c => c.Platform + ":" + c.BroadcasterId).ToListAsync())
                    .ToHashSet(StringComparer.Ordinal);
                _cache.Set(key, set, Ttl);
            }
            return set.Contains(platform + ":" + broadcasterId);
        }
    }

    /// <summary>
    /// Mantiene viewer_roles al día con lo que pasa en vivo (Biblioteca de sonidos F4.5a): los avisos de Twitch (alta, renovación y fin
    /// de suscripción; VIP y moderador agregado o quitado) y las insignias de los mensajes del chat (Twitch y Kick). Solo en canales
    /// con la tabla activa. Nunca rompe el manejo del evento ni del chat.
    /// </summary>
    public sealed class ViewerRoleTracker
    {
        private static readonly TimeSpan ChatRefresh = TimeSpan.FromHours(1);
        private readonly IServiceScopeFactory _scopes;
        private readonly IMemoryCache _cache;
        private readonly ViewerRoleChannelCache _tracked;
        private readonly ILogger<ViewerRoleTracker> _logger;

        public ViewerRoleTracker(IServiceScopeFactory scopes, IMemoryCache cache, ViewerRoleChannelCache tracked, ILogger<ViewerRoleTracker> logger)
        {
            _scopes = scopes; _cache = cache; _tracked = tracked; _logger = logger;
        }

        /// <summary>Tipos de aviso de Twitch que cambian la tabla.</summary>
        public static bool Handles(string type) => type is "channel.subscribe" or "channel.subscription.end" or "channel.subscription.message"
            or "channel.vip.add" or "channel.vip.remove" or "channel.moderator.add" or "channel.moderator.remove";

        public async Task ApplyEventAsync(string type, JObject? data)
        {
            try
            {
                if (data == null || !Handles(type)) return;
                var broadcaster = data["broadcaster_user_id"]?.ToString();
                var user = data["user_id"]?.ToString();
                if (string.IsNullOrEmpty(broadcaster) || string.IsNullOrEmpty(user) || user == broadcaster) return;
                if (!await _tracked.IsTrackedAsync(ViewerRoleRules.Twitch, broadcaster)) return;

                var login = data["user_login"]?.ToString();
                var now = DateTime.UtcNow;
                using var scope = _scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<DecatronDbContext>();
                const string p = ViewerRoleRules.Twitch;
                const string src = ViewerRoleRules.SourceEvent;
                switch (type)
                {
                    case "channel.subscribe":
                        await ViewerRoleStore.SetSubAsync(db, p, broadcaster, user, login, ViewerRoleRules.TierOf(data["tier"]?.ToString()),
                            data["is_gift"]?.Type == JTokenType.Boolean ? data["is_gift"]!.Value<bool>() : null, src, now);
                        break;
                    case "channel.subscription.message": // renovación: sigue suscripto, con este nivel
                        await ViewerRoleStore.SetSubAsync(db, p, broadcaster, user, login, ViewerRoleRules.TierOf(data["tier"]?.ToString()), null, src, now);
                        break;
                    case "channel.subscription.end":
                        await ViewerRoleStore.SetSubAsync(db, p, broadcaster, user, login, 0, null, src, now);
                        break;
                    case "channel.vip.add":
                    case "channel.vip.remove":
                        await ViewerRoleStore.SetVipAsync(db, p, broadcaster, user, login, type == "channel.vip.add", src, now);
                        break;
                    case "channel.moderator.add":
                    case "channel.moderator.remove":
                        await ViewerRoleStore.SetModAsync(db, p, broadcaster, user, login, type == "channel.moderator.add", src, now);
                        break;
                }
                ForgetChat(p, broadcaster, user);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[ViewerRoles] No se pudo guardar el aviso {Type}", type);
            }
        }

        /// <summary>
        /// Lo que dicen las insignias de un mensaje. Escribe solo si cambió algo o pasó una hora desde la última vez (no en cada mensaje).
        /// <paramref name="subTier"/> null = el mensaje no permite saber la suscripción. <paramref name="leadMod"/>: solo Twitch.
        /// </summary>
        public async Task SeenInChatAsync(string platform, string? broadcasterId, string? userId, string? login, short? subTier, bool vip, bool mod, bool? leadMod = null)
        {
            try
            {
                if (string.IsNullOrEmpty(broadcasterId) || string.IsNullOrEmpty(userId) || userId == broadcasterId) return;
                if (broadcasterId.Length > 64 || userId.Length > 64) return;
                if (!await _tracked.IsTrackedAsync(platform, broadcasterId)) return;

                var key = ChatKey(platform, broadcasterId, userId);
                var state = (subTier, vip, mod, leadMod);
                if (_cache.TryGetValue(key, out (short?, bool, bool, bool?) last) && last == state) return;
                _cache.Set(key, state, ChatRefresh);

                using var scope = _scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<DecatronDbContext>();
                await ViewerRoleStore.SetFromChatAsync(db, platform, broadcasterId, userId, login, subTier, vip, mod, leadMod, DateTime.UtcNow);
            }
            catch (Exception ex)
            {
                if (!string.IsNullOrEmpty(broadcasterId) && !string.IsNullOrEmpty(userId)) ForgetChat(platform, broadcasterId, userId);
                _logger.LogWarning(ex, "[ViewerRoles] No se pudo guardar el rol visto en el chat");
            }
        }

        private static string ChatKey(string platform, string broadcasterId, string userId) =>
            $"vr-chat:{TenantAmbient.Current ?? 1}:{platform}:{broadcasterId}:{userId}";

        private void ForgetChat(string platform, string broadcasterId, string userId) => _cache.Remove(ChatKey(platform, broadcasterId, userId));
    }
}
