using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.LiveTranslation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.GiftTree
{
    /// <summary>
    /// Quién modera el Árbol de regalos de un canal (A5). Junta los datos (dueño, editor del dashboard, mod de Twitch con el token del
    /// streamer, Lead Moderator visto en el chat) y la decisión la toma <see cref="GiftTreeModeration.Access"/>.
    /// Si Twitch no se puede consultar (falta el permiso del token o falla), la persona no queda como mod: nunca se abre de más.
    /// </summary>
    public sealed class GiftTreeModerators
    {
        private readonly DecatronDbContext _db;
        private readonly IPermissionService _permissions;
        private readonly StreamerRoleService _roles;

        public GiftTreeModerators(DecatronDbContext db, IPermissionService permissions, StreamerRoleService roles)
        {
            _db = db; _permissions = permissions; _roles = roles;
        }

        public async Task<ModAccess> ResolveAsync(GiftTreeEvent ev, User? me, CancellationToken ct = default)
        {
            if (me == null) return ModAccess.None;
            var settings = GiftTreeSettingsRules.Parse(ev.Settings);
            var isOwner = me.Id == ev.ChannelOwnerId;
            var isEditor = !isOwner && await _permissions.CanAccessAsync(me.Id, ev.ChannelOwnerId, "overlays");

            var twitchMod = false;
            DateTime? leadSeen = null;
            if (!isOwner && !isEditor && !string.IsNullOrEmpty(me.TwitchId) && settings.ModeratorRoles.Count > 0)
            {
                if (GiftTreeModeration.NeedsTwitchModCheck(isOwner, isEditor, settings))
                    twitchMod = (await _roles.GetRoleAsync(ev.ChannelOwnerId, "mods", me.TwitchId))?.IsMod == true;
                if (!twitchMod)
                {
                    var broadcaster = await _db.Users.AsNoTracking().Where(u => u.Id == ev.ChannelOwnerId).Select(u => u.TwitchId).FirstOrDefaultAsync(ct);
                    if (!string.IsNullOrEmpty(broadcaster))
                        leadSeen = await _db.TwitchLeadModeratorsSeen.AsNoTracking()
                            .Where(x => x.BroadcasterTwitchId == broadcaster && x.UserTwitchId == me.TwitchId)
                            .Select(x => (DateTime?)x.LastSeenAt).FirstOrDefaultAsync(ct);
                }
            }
            return GiftTreeModeration.Access(new ModFacts(isOwner, isEditor, twitchMod, leadSeen), settings, DateTime.UtcNow);
        }

        /// <summary>Si el panel deja moderar a los mods de Twitch pero el token del streamer no tiene permiso para consultarlos.</summary>
        public async Task<bool> ModCheckUnavailableAsync(long ownerUserId)
        {
            var a = await _roles.GetAvailabilityAsync(ownerUserId);
            return !a.HasTwitch || !a.TokenValid || (a.Missing.TryGetValue("mods", out var m) && m.Length > 0);
        }
    }

    /// <summary>
    /// Recuerda a quien el bot vio en el chat con la insignia de Lead Moderator (la API de Twitch no lo distingue de un mod).
    /// Escribe como mucho una vez por hora por canal y persona; nunca rompe el manejo del chat.
    /// </summary>
    public sealed class LeadModeratorTracker
    {
        private static readonly TimeSpan Throttle = TimeSpan.FromHours(1);
        private readonly IServiceScopeFactory _scopes;
        private readonly IMemoryCache _cache;
        private readonly ILogger<LeadModeratorTracker> _logger;

        public LeadModeratorTracker(IServiceScopeFactory scopes, IMemoryCache cache, ILogger<LeadModeratorTracker> logger)
        {
            _scopes = scopes; _cache = cache; _logger = logger;
        }

        public async Task SeenAsync(string? broadcasterTwitchId, string? userTwitchId)
        {
            if (string.IsNullOrEmpty(broadcasterTwitchId) || string.IsNullOrEmpty(userTwitchId) || broadcasterTwitchId == userTwitchId) return;
            if (broadcasterTwitchId.Length > 64 || userTwitchId.Length > 64) return;
            var key = $"leadmod-seen:{broadcasterTwitchId}:{userTwitchId}";
            if (_cache.TryGetValue(key, out _)) return;
            _cache.Set(key, true, Throttle);
            try
            {
                using var scope = _scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<DecatronDbContext>();
                await db.Database.ExecuteSqlInterpolatedAsync($@"
                    INSERT INTO twitch_lead_moderators_seen (broadcaster_twitch_id, user_twitch_id, last_seen_at)
                    VALUES ({broadcasterTwitchId}, {userTwitchId}, {DateTime.UtcNow})
                    ON CONFLICT (tenant_id, broadcaster_twitch_id, user_twitch_id) DO UPDATE SET last_seen_at = EXCLUDED.last_seen_at");
            }
            catch (Exception ex)
            {
                _cache.Remove(key);
                _logger.LogWarning(ex, "[GiftTree] No se pudo guardar el Lead Moderator visto en el chat");
            }
        }
    }
}
