using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Decatron.Services.Accounts;
using Decatron.Services.LiveTranslation;
using Decatron.Services.ViewerRoles;

namespace Decatron.Services.Series
{
    /// <summary>
    /// ¿La persona cumple el requisito del streamer? Mira cada plataforma que comparten: Twitch en vivo con la sesión del streamer (y lo
    /// guardado si no se pudo); Kick con lo guardado, porque su API no permite preguntarlo. El resultado no dice qué rol tiene.
    /// </summary>
    public sealed class SeriesRoleChecker
    {
        private readonly StreamerRoleService _live;
        private readonly ViewerRoleService _saved;

        public SeriesRoleChecker(StreamerRoleService live, ViewerRoleService saved) { _live = live; _saved = saved; }

        public async Task<SeriesCheck> CheckAsync(AccountChannels owner, AccountChannels person, SeriesEntry entry, DateTime now)
        {
            if (owner.Principal.UserId == person.Principal.UserId) return SeriesCheck.Pass;
            var roles = new List<SeriesRole>();
            if (SeriesRules.ByRole(entry))
            {
                if (owner.TwitchId is { Length: > 0 } tw && person.TwitchId is { Length: > 0 } me)
                {
                    var ownerId = owner.Principal.UserId;
                    var scopes = await _live.GetScopesAsync(ownerId);
                    var live = scopes == null ? null : await _live.GetRoleAsync(ownerId, entry.Mode, me);
                    roles.Add(SeriesRules.Merge(live, scopes, entry.Mode, await _saved.GetAsync(ViewerRoleRules.Twitch, tw, me)));
                }
                if (owner.KickId is { Length: > 0 } kick && person.KickId is { Length: > 0 } meKick)
                {
                    var f = await _saved.GetAsync(ViewerRoleRules.Kick, kick, meKick);
                    roles.Add(new SeriesRole(f.Mod, f.Vip, f.SubTier, f.Follower));
                }
            }
            return SeriesRules.Check(entry, roles, now);
        }
    }
}
