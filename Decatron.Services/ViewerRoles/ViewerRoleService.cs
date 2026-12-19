using System;
using System.Linq;
using System.Threading.Tasks;
using Decatron.Core.Helpers;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Services.ViewerRoles
{
    /// <summary>
    /// Lee el rol de una persona en un canal sin llamar a ninguna plataforma (Biblioteca de sonidos F4.5a): tabla de roles, seguidores
    /// guardados y Lead Moderators vistos en el chat. Lo que no se sabe queda en null (ver <see cref="ViewerRoleRules.Resolve"/>).
    /// </summary>
    public sealed class ViewerRoleService
    {
        private readonly DecatronDbContext _db;

        public ViewerRoleService(DecatronDbContext db) { _db = db; }

        public async Task<ViewerRoleFacts> GetAsync(string platform, string? broadcasterId, string? userId)
        {
            if (string.IsNullOrEmpty(broadcasterId) || string.IsNullOrEmpty(userId)) return ViewerRoleFacts.Unknown;
            var isOwner = userId == broadcasterId;
            var entry = await _db.ViewerRoles.AsNoTracking()
                .FirstOrDefaultAsync(r => r.Platform == platform && r.BroadcasterId == broadcasterId && r.UserId == userId);
            var channel = await _db.ViewerRoleChannels.AsNoTracking()
                .FirstOrDefaultAsync(c => c.Platform == platform && c.BroadcasterId == broadcasterId);

            var fp = platform == ViewerRoleRules.Kick ? FollowerPlatforms.Kick : FollowerPlatforms.Twitch;
            var follow = await _db.ChannelFollowers.AsNoTracking()
                .Where(f => f.Platform == fp && f.BroadcasterId == broadcasterId && f.UserId == userId)
                .Select(f => (int?)f.IsFollowing).FirstOrDefaultAsync();
            var isFollower = follow == 0;
            // Twitch: la lista de seguidores se sincroniza completa cada hora, así que no figurar = no sigue (si el canal tiene lista).
            // Kick: solo se guardan los follows que llegan en vivo; no figurar no dice nada.
            var followersKnown = !isFollower && platform == ViewerRoleRules.Twitch
                && await _db.ChannelFollowers.AsNoTracking().AnyAsync(f => f.Platform == fp && f.BroadcasterId == broadcasterId);

            var leadSeenAt = platform != ViewerRoleRules.Twitch ? null : await _db.TwitchLeadModeratorsSeen.AsNoTracking()
                .Where(x => x.BroadcasterTwitchId == broadcasterId && x.UserTwitchId == userId)
                .Select(x => (DateTime?)x.LastSeenAt).FirstOrDefaultAsync();

            return ViewerRoleRules.Resolve(platform, isOwner, entry, channel, isFollower, followersKnown, leadSeenAt);
        }
    }
}
