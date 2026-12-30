using Decatron.Core.Helpers;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.Platforms.Kick;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Services.Accounts
{
    /// <summary>Alta y actualización de un canal de Kick: su fila en <c>users</c>, sus tokens y sus eventos. Lo usan el inicio de sesión y «Mis cuentas».</summary>
    public sealed class KickAccounts
    {
        private readonly DecatronDbContext _db;
        private readonly IKickEventSubService _events;
        private readonly ILogger<KickAccounts> _logger;

        public KickAccounts(DecatronDbContext db, IKickEventSubService events, ILogger<KickAccounts> logger)
        {
            _db = db;
            _events = events;
            _logger = logger;
        }

        public async Task<User> SignInAsync(ExternalIdentity kick)
        {
            var user = await _db.Users.FirstOrDefaultAsync(u => u.KickId == kick.Id);
            var isNew = user == null;
            if (user == null)
            {
                var account = new Account { CreatedAt = DateTime.UtcNow };
                _db.Accounts.Add(account);
                await _db.SaveChangesAsync();
                user = new User
                {
                    AccountId = account.Id,
                    TwitchId = null, // NULL y no "": twitch_id es único y dos filas con "" chocan
                    Login = $"kick_{kick.Id}",
                    DisplayName = kick.Name,
                    Email = kick.Email ?? "",
                    ProfileImageUrl = kick.Avatar ?? "",
                    OfflineImageUrl = "",
                    BroadcasterType = "",
                    Description = "",
                    AccessToken = "",
                    RefreshToken = "",
                    TokenExpiration = DateTime.UtcNow,
                    CreatedAt = DateTime.UtcNow,
                    IsActive = true,
                    UniqueId = UniqueIdGenerator.Generate(),
                    AuthProvider = "kick",
                    KickId = kick.Id
                };
                _db.Users.Add(user);
            }

            user.KickUsername = kick.Name;
            user.KickProfilePic = kick.Avatar;
            user.KickAccessToken = kick.AccessToken;
            user.KickRefreshToken = kick.RefreshToken;
            user.KickTokenExpiration = DateTime.UtcNow.AddSeconds(kick.ExpiresIn > 0 ? kick.ExpiresIn : 3600);
            user.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();

            // Sin estas suscripciones Kick no manda ni el chat ni los canjes. No frena el inicio de sesión si falla.
            if (!string.IsNullOrEmpty(kick.AccessToken))
            {
                _ = _events.SubscribeAsync(kick.Id, kick.AccessToken, "chat.message.sent");
                _ = _events.SubscribeAsync(kick.Id, kick.AccessToken, "channel.reward.redemption.updated");
                _ = _events.EnsureSubscriptionsAsync(kick.Id, kick.AccessToken, KickEventTranslator.AlertEvents);
            }
            if (isNew)
            {
                await AccountLinker.AssignFreeTierAsync(_db, user.Id, "Asignado automáticamente al registrarse via Kick");
                _logger.LogInformation("[Kick OAuth] Nuevo usuario de Kick creado: {Username} (Id: {Id})", user.KickUsername, user.Id);
            }
            return user;
        }
    }
}
