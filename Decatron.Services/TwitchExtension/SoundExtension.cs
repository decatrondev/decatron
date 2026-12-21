using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.Accounts;
using Decatron.Services.SoundLibrary;
using Decatron.Services.ViewerRoles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Decatron.Services.TwitchExtension
{
    /// <summary>
    /// Quién mira, según el JWT que Twitch le da a la extensión. UserId null = no compartió su identidad (o no inició sesión).
    /// Role: broadcaster | moderator | viewer.
    /// </summary>
    public sealed record ExtensionViewer(string ChannelId, string OpaqueUserId, string? UserId, string Role);

    /// <summary>Ajustes de la extensión (sound_board_channels.settings → "extension"). Apagada de base.</summary>
    public sealed record BoardExtensionSettings(bool Enabled)
    {
        public static BoardExtensionSettings Parse(string? settingsJson)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(settingsJson)) return new(false);
                using var doc = JsonDocument.Parse(settingsJson);
                var root = doc.RootElement;
                return new(root.ValueKind == JsonValueKind.Object && root.TryGetProperty("extension", out var e) && e.ValueKind == JsonValueKind.Object
                    && e.TryGetProperty("enabled", out var v) && v.ValueKind == JsonValueKind.True);
            }
            catch (JsonException) { return new(false); }
        }

        public Dictionary<string, object> ToJson() => new() { ["enabled"] = Enabled };
    }

    /// <summary>Lo que la extensión le pregunta a Twitch sobre una persona. Aparte para poder probar sin red.</summary>
    public interface IExtensionViewerLookup
    {
        /// <summary>Login de la persona, o null si no se pudo saber.</summary>
        Task<string?> LoginAsync(string userId);
        /// <summary>true = baneada o con un timeout vigente. null = no se pudo saber.</summary>
        Task<bool?> IsBannedAsync(string broadcasterId, string userId);
    }

    public sealed class ExtensionViewerLookup : IExtensionViewerLookup
    {
        private readonly TwitchApiService _twitch;
        private readonly IMemoryCache _cache;
        public ExtensionViewerLookup(TwitchApiService twitch, IMemoryCache cache) { _twitch = twitch; _cache = cache; }

        public async Task<string?> LoginAsync(string userId)
        {
            var key = $"ext-login|{userId}";
            if (_cache.TryGetValue(key, out string? hit)) return hit;
            var login = (await _twitch.GetUserByIdAsync(userId))?.login;
            if (!string.IsNullOrEmpty(login)) _cache.Set(key, login, TimeSpan.FromHours(1));
            return string.IsNullOrEmpty(login) ? null : login;
        }

        public async Task<bool?> IsBannedAsync(string broadcasterId, string userId)
        {
            var key = $"ext-banned|{TenantAmbient.Current ?? 1}|{broadcasterId}|{userId}";
            if (_cache.TryGetValue(key, out bool? hit)) return hit;
            var banned = await _twitch.IsUserBannedAsync(broadcasterId, userId);
            _cache.Set(key, banned, TimeSpan.FromMinutes(1));
            return banned;
        }
    }

    /// <summary>F7.1 — Reglas puras de la extensión.</summary>
    public static class SoundExtensionRules
    {
        /// <summary>
        /// Por qué esa persona no puede pedir el botón por su rol, o null si puede. role_unknown: no se sabe (p. ej. falta el permiso para
        /// leer los suscriptores); no se adivina.
        /// </summary>
        public static string? RoleBlock(string allowedRole, ViewerRoleFacts facts)
        {
            var need = allowedRole switch { "everyone" => null, "followers" => "follower", "subs" => "sub", "vip" => "vip", _ => "mod" };
            if (need == null) return null;
            return ViewerRoleRules.AtLeast(facts, need) switch { true => null, false => "role", null => "role_unknown" };
        }

        /// <summary>Twitch dice en el token si es moderador o el canal: eso manda sobre la tabla guardada.</summary>
        public static ViewerRoleFacts WithTokenRole(ViewerRoleFacts table, string tokenRole) => tokenRole switch
        {
            "broadcaster" => new ViewerRoleFacts(true, false, false, false, 0, true),
            "moderator" => table with { Mod = true },
            _ => table,
        };
    }

    /// <summary>
    /// F7.1 — Módulo de sonidos de la extensión oficial de Twitch: el tablero que ve el espectador y pedir gratis los botones que el
    /// streamer marcó con «Gratis desde la extensión». Suena por el mismo camino que el comando del chat: mismos roles, esperas y registro.
    /// </summary>
    public sealed class SoundExtensionService
    {
        private readonly DecatronDbContext _db;
        private readonly AccountChannelResolver _accounts;
        private readonly SoundPublicPageService _pages;
        private readonly ISoundAlertTriggerService _trigger;
        private readonly IExtensionViewerLookup _viewers;

        public SoundExtensionService(DecatronDbContext db, AccountChannelResolver accounts, SoundPublicPageService pages, ISoundAlertTriggerService trigger, IExtensionViewerLookup viewers)
        {
            _db = db; _accounts = accounts; _pages = pages; _trigger = trigger; _viewers = viewers;
        }

        private async Task<AccountChannels?> AccountAsync(string twitchId)
        {
            var id = await _db.Users.AsNoTracking().Where(u => u.IsActive && u.TwitchId == twitchId).OrderBy(u => u.Id).Select(u => (long?)u.Id).FirstOrDefaultAsync();
            return id == null ? null : await _accounts.ResolveByUserIdAsync(id.Value);
        }

        /// <summary>null = el canal no usa Decatron o no tiene el módulo encendido.</summary>
        public async Task<PublicSoundPage?> BoardAsync(string channelTwitchId)
        {
            var account = await AccountAsync(channelTwitchId);
            if (account == null) return null;
            var page = await _pages.GetForExtensionAsync(account);
            return page.Enabled ? page : null;
        }

        /// <summary>
        /// Pide un botón. null = sonó; si no, el motivo: identity_required | off | not_available | banned | role | role_unknown |
        /// try_again, o los del disparo (disabled, system_off, cooldown, user_cooldown, limit, no_file, failed).
        /// </summary>
        public async Task<string?> PlayAsync(ExtensionViewer viewer, long buttonId)
        {
            if (viewer.UserId is not string userId) return "identity_required";
            var account = await AccountAsync(viewer.ChannelId);
            if (account == null) return "off";
            var ownerId = account.Principal.UserId;
            var channel = await _db.SoundBoardChannels.AsNoTracking()
                .Where(c => c.ChannelOwnerId == ownerId && c.Enabled && c.MigratedAt != null && c.ActiveBoardId != null)
                .Select(c => new { c.ActiveBoardId, c.Settings }).FirstOrDefaultAsync();
            if (channel == null || !BoardExtensionSettings.Parse(channel.Settings).Enabled) return "off";

            var button = await _db.SoundBoardButtons.AsNoTracking()
                .FirstOrDefaultAsync(b => b.Id == buttonId && b.ChannelOwnerId == ownerId && b.BoardId == channel.ActiveBoardId);
            if (button is not { Enabled: true, ExtensionFree: true }) return "not_available";
            // Los +18 no existen en la extensión (decidido 2026-12-21): tampoco se pueden pedir a mano
            var adult = await (from bm in _db.SoundBoardButtonMedia join s in _db.SoundLibrarySounds on bm.SoundId equals s.Id
                               where bm.ButtonId == button.Id && s.Status != "removed" && s.Adult select s.Id).AnyAsync();
            if (adult) return "not_available";

            // Quien no puede escribir en el chat tampoco pide sonidos. Si Twitch no responde, se sigue: igual rigen el rol y las esperas.
            if (viewer.Role == "viewer" && await _viewers.IsBannedAsync(viewer.ChannelId, userId) == true) return "banned";
            if (await _viewers.LoginAsync(userId) is not string login) return "try_again";

            var facts = SoundExtensionRules.WithTokenRole(await new ViewerRoleService(_db).GetAsync(ViewerRoleRules.Twitch, viewer.ChannelId, userId), viewer.Role);
            var (role, exact) = ViewerRoleRules.ForPlay(facts);
            if (SoundExtensionRules.RoleBlock(button.AllowedRole, facts) is string blocked)
            {
                _db.SoundBoardPlays.Add(new SoundBoardPlay
                {
                    ChannelOwnerId = ownerId, ButtonId = button.Id, ButtonName = button.Name, Platform = "twitch", Via = "extension", ViewerId = userId,
                    ViewerLogin = login, Status = "skipped", Reason = "role", ViewerRole = role, ViewerRoleExact = exact, CreatedAt = DateTime.UtcNow,
                });
                await _db.SaveChangesAsync();
                return blocked;
            }

            var row = account.Members.First(m => m.TwitchId == viewer.ChannelId);
            var gate = SoundBoardChatHandler.GateOf(ownerId); // el mismo turno que el chat: las esperas no se saltan pidiendo por los dos lados
            await gate.WaitAsync();
            try
            {
                return await _trigger.PlayBoardButtonAsync(new BoardButtonPlay(row.UserId, row.Login.ToLowerInvariant(), ownerId, button.Id, "twitch", "extension",
                    userId, login, button.Name, ApplyButtonLimits: true, ViewerRole: role, ViewerRoleExact: exact));
            }
            finally { gate.Release(); }
        }
    }
}
