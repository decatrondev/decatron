using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.Accounts;
using Decatron.Services.LiveTranslation;
using Decatron.Services.Multiview;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.ViewerRoles
{
    /// <summary>Cómo quedó la revisión de un canal.</summary>
    public sealed record ViewerRoleSyncResult(string Platform, string BroadcasterId, string? Subs, string? Vips, string? Mods, string? Events, int Changes);

    /// <summary>
    /// Mantiene la tabla de roles de los espectadores (Biblioteca de sonidos F4.5a).
    /// - Qué canales: los que tienen la biblioteca prendida (sound_board_channels.enabled) o una serie de Minecraft activa que pide un rol; sin nada de eso el canal queda en pausa, sin borrar.
    /// - Twitch: baja las listas completas de suscriptores, VIP y moderadores con el token del streamer (de a 100) y crea los avisos que
    ///   faltan (fin de suscripción, VIP y moderador agregado o quitado). Una lista a medias no toca nada.
    /// - Kick: su API no lista roles; solo se registra el canal y lo llena el chat.
    /// </summary>
    public sealed class ViewerRoleSyncService
    {
        private const int MaxPages = 500; // 50 000 personas por lista: tope de seguridad ante un cursor que no avance

        private readonly DecatronDbContext _db;
        private readonly AccountChannelResolver _accounts;
        private readonly IStreamerTwitchAccess _twitch;
        private readonly StreamerRoleService _roles;
        private readonly IHttpClientFactory _http;
        private readonly Decatron.Core.Interfaces.ICredentialProvider _credentials;
        private readonly EventSubService _eventSub;
        private readonly ViewerRoleChannelCache _tracked;
        private readonly ILogger<ViewerRoleSyncService> _logger;

        public ViewerRoleSyncService(DecatronDbContext db, AccountChannelResolver accounts, IStreamerTwitchAccess twitch, StreamerRoleService roles,
            IHttpClientFactory http, Decatron.Core.Interfaces.ICredentialProvider credentials, EventSubService eventSub,
            ViewerRoleChannelCache tracked, ILogger<ViewerRoleSyncService> logger)
        {
            _db = db; _accounts = accounts; _twitch = twitch; _roles = roles; _http = http; _credentials = credentials;
            _eventSub = eventSub; _tracked = tracked; _logger = logger;
        }

        /// <summary>
        /// Deja viewer_role_channels igual a los canales con la biblioteca prendida o con una serie que pide un rol en este tenant: agrega los que faltan (Twitch y Kick
        /// de la cuenta) y pone en pausa los que se apagaron. Devuelve los canales activos.
        /// </summary>
        public async Task<List<ViewerRoleChannel>> RefreshChannelsAsync(CancellationToken ct = default)
        {
            var owners = await _db.SoundBoardChannels.AsNoTracking().Where(c => c.Enabled).Select(c => c.ChannelOwnerId).ToListAsync(ct);
            owners.AddRange(await Series.SeriesStore.OwnersNeedingRolesAsync(_db));
            var wanted = new Dictionary<(string, string), long>();
            foreach (var owner in owners.Distinct())
            {
                var account = await _accounts.ResolveByUserIdAsync(owner);
                if (account?.TwitchId is { Length: > 0 } tw) wanted[(ViewerRoleRules.Twitch, tw)] = owner;
                if (account?.KickId is { Length: > 0 } kk) wanted[(ViewerRoleRules.Kick, kk)] = owner;
            }

            var now = DateTime.UtcNow;
            var rows = await _db.ViewerRoleChannels.ToListAsync(ct);
            foreach (var row in rows)
            {
                var on = wanted.TryGetValue((row.Platform, row.BroadcasterId), out var owner);
                if (on && (!row.Enabled || row.OwnerUserId != owner)) { row.Enabled = true; row.OwnerUserId = owner; row.UpdatedAt = now; }
                else if (!on && row.Enabled) { row.Enabled = false; row.UpdatedAt = now; }
            }
            foreach (var ((platform, id), owner) in wanted)
            {
                if (rows.Any(r => r.Platform == platform && r.BroadcasterId == id)) continue;
                var row = new ViewerRoleChannel { Platform = platform, BroadcasterId = id, OwnerUserId = owner, Enabled = true, CreatedAt = now, UpdatedAt = now };
                _db.ViewerRoleChannels.Add(row);
                rows.Add(row);
            }
            await _db.SaveChangesAsync(ct);
            _tracked.Invalidate();
            return rows.Where(r => r.Enabled).ToList();
        }

        /// <summary>Revisa un canal: en Twitch, avisos y las tres listas; en Kick no hay nada que bajar.</summary>
        public async Task<ViewerRoleSyncResult> SyncAsync(ViewerRoleChannel channel, CancellationToken ct = default)
        {
            if (channel.Platform != ViewerRoleRules.Twitch)
                return new ViewerRoleSyncResult(channel.Platform, channel.BroadcasterId, null, null, null, null, 0);

            var row = await _db.ViewerRoleChannels.FirstAsync(c => c.Id == channel.Id, ct);
            var now = DateTime.UtcNow;
            string? lastError = null;

            // Avisos de Twitch (los que ya existen no se tocan)
            var events = await _eventSub.EnsureViewerRoleEventsAsync(row.BroadcasterId);
            row.EventsStatus = events.Ok ? ViewerRoleRules.StatusOk : events.Missing.Count < EventSubService.ViewerRoleEventTypes.Length ? "partial" : ViewerRoleRules.StatusFailed;
            row.EventsMissing = events.Missing.Count == 0 ? null : string.Join(",", events.Missing);
            row.EventsCheckedAt = now;
            if (!events.Ok) lastError = "events:" + events.Error;

            var changes = 0;
            var scopes = await _roles.GetScopesAsync(row.OwnerUserId);
            var me = scopes == null ? null : await _twitch.GetTwitchAsync(row.OwnerUserId);

            async Task<string> One(string role, string path, bool hasScope, Action<string, DateTime?, int?> save)
            {
                if (scopes == null || me == null) { save(ViewerRoleRules.StatusFailed, null, null); lastError ??= role + ":token"; return ViewerRoleRules.StatusFailed; }
                if (!hasScope) { save(ViewerRoleRules.StatusMissingScope, null, null); return ViewerRoleRules.StatusMissingScope; }
                var startedAt = DateTime.UtcNow;
                var list = await FetchListAsync(row.OwnerUserId, me, path, role == "subs", ct);
                if (list == null) { save(ViewerRoleRules.StatusFailed, null, null); lastError ??= role + ":fetch"; return ViewerRoleRules.StatusFailed; }
                // El propio canal figura como suscriptor de sí mismo: no es un espectador
                var members = list.Where(m => m.UserId != row.BroadcasterId).ToList();
                changes += await ViewerRoleStore.ApplyListAsync(_db, ViewerRoleRules.Twitch, row.BroadcasterId, role, members, startedAt);
                save(ViewerRoleRules.StatusOk, startedAt, members.Count);
                return ViewerRoleRules.StatusOk;
            }

            var subs = await One("subs", "subscriptions", scopes?.Contains(StreamerRoleService.ScopeSubs) == true,
                (s, at, n) => { row.SubsStatus = s; if (at != null) { row.SubsSyncedAt = at; row.SubsCount = n; } });
            var vips = await One("vips", "channels/vips", scopes?.Contains(StreamerRoleService.ScopeVips) == true,
                (s, at, n) => { row.VipsStatus = s; if (at != null) { row.VipsSyncedAt = at; row.VipsCount = n; } });
            var mods = await One("mods", "moderation/moderators", scopes != null && StreamerRoleService.ScopeMods.Any(scopes.Contains),
                (s, at, n) => { row.ModsStatus = s; if (at != null) { row.ModsSyncedAt = at; row.ModsCount = n; } });

            row.LastError = lastError?.Length > 300 ? lastError[..300] : lastError;
            row.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(ct);
            _tracked.Invalidate();

            _logger.LogInformation("[ViewerRoles] {Broadcaster}: subs={Subs} vips={Vips} mods={Mods} avisos={Events} cambios={Changes}",
                row.BroadcasterId, subs, vips, mods, row.EventsStatus, changes);
            return new ViewerRoleSyncResult(row.Platform, row.BroadcasterId, subs, vips, mods, row.EventsStatus, changes);
        }

        /// <summary>Una lista completa de Twitch, página por página. null si alguna página falla (no se usa una lista a medias).</summary>
        private async Task<List<RoleListMember>?> FetchListAsync(long ownerUserId, TwitchIdentity me, string path, bool subs, CancellationToken ct)
        {
            var result = new List<RoleListMember>();
            string? cursor = null;
            var client = _http.CreateClient();
            for (var page = 0; page < MaxPages; page++)
            {
                var url = $"https://api.twitch.tv/helix/{path}?broadcaster_id={Uri.EscapeDataString(me.TwitchId)}&first=100";
                if (!string.IsNullOrEmpty(cursor)) url += "&after=" + Uri.EscapeDataString(cursor);
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, url);
                    req.Headers.Add("Client-Id", _credentials.GetTwitchApp().ClientId);
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", me.Token);
                    using var res = await client.SendAsync(req, ct);
                    if (!res.IsSuccessStatusCode)
                    {
                        _logger.LogWarning("[ViewerRoles] Twitch respondió {Status} a {Path} del canal {Broadcaster}", (int)res.StatusCode, path, me.TwitchId);
                        if (res.StatusCode == System.Net.HttpStatusCode.Unauthorized) _roles.Invalidate(ownerUserId);
                        return null;
                    }
                    using var doc = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
                    foreach (var item in doc.RootElement.GetProperty("data").EnumerateArray())
                    {
                        var id = item.TryGetProperty("user_id", out var u) ? u.GetString() : null;
                        if (string.IsNullOrEmpty(id)) continue;
                        var login = item.TryGetProperty("user_login", out var l) ? l.GetString() : null;
                        result.Add(subs
                            ? new RoleListMember(id, login, ViewerRoleRules.TierOf(item.TryGetProperty("tier", out var t) ? t.GetString() : null),
                                item.TryGetProperty("is_gift", out var g) && g.ValueKind == JsonValueKind.True)
                            : new RoleListMember(id, login));
                    }
                    cursor = doc.RootElement.TryGetProperty("pagination", out var p) && p.ValueKind == JsonValueKind.Object
                        && p.TryGetProperty("cursor", out var c) ? c.GetString() : null;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "[ViewerRoles] Falló la lista {Path} del canal {Broadcaster}", path, me.TwitchId);
                    return null;
                }
                if (string.IsNullOrEmpty(cursor)) return result;
                await Task.Delay(150, ct); // sin ráfagas contra Twitch
            }
            _logger.LogWarning("[ViewerRoles] La lista {Path} del canal {Broadcaster} pasó el tope de páginas: no se usa", path, me.TwitchId);
            return null;
        }
    }
}
