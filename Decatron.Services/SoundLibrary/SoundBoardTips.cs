using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Decatron.Core.Helpers;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.Accounts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.SoundLibrary
{
    /// <summary>Un sonido que se puede elegir en la página de Tips.</summary>
    public sealed record TipSound(long Id, string Name, decimal TipMin, string? ImageUrl, string? PreviewUrl, string? PreviewType, bool Available);

    /// <summary>
    /// F4.4 — Reglas puras de las propinas con sonido (decididas 2026-12-19): el mínimo es por botón y en la moneda del Tips del
    /// streamer; debajo del mínimo la propina se acepta sin sonido; el rol del botón no cuenta (en la página no se sabe quién es).
    /// </summary>
    public static class SoundBoardTipRules
    {
        /// <summary>Si la propina alcanza el mínimo del botón. Moneda distinta a la del Tips o botón sin mínimo: no suena.</summary>
        public static bool Qualifies(decimal? tipMin, decimal amount, string? tipCurrency, string? configCurrency) =>
            tipMin is decimal min && min > 0 && amount >= min
            && !string.IsNullOrEmpty(tipCurrency) && string.Equals(tipCurrency, configCurrency, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Un botón con costo (recompensa, mínimo de propina o, más adelante, Bits) que además tiene el comando prendido se puede
        /// pedir gratis por el chat: el panel lo avisa (decidido 2026-12-19).
        /// </summary>
        public static bool FreeByCommand(bool commandEnabled, bool hasReward, decimal? tipMin, int? bits) =>
            commandEnabled && (hasReward || tipMin != null || bits != null);
    }

    /// <summary>
    /// F4.4 — Sonidos en la página de Tips: la lista para elegir y el disparo cuando la propina se confirma (PayPal o Mercado Pago).
    /// Con la biblioteca apagada o sin armar no hay lista y nada suena: la página queda como hoy.
    /// </summary>
    public class SoundBoardTipService
    {
        private readonly DecatronDbContext _db;
        private readonly AccountChannelResolver _accounts;
        private readonly ISoundAlertTriggerService _trigger;
        private readonly ILogger<SoundBoardTipService> _logger;

        public SoundBoardTipService(DecatronDbContext db, AccountChannelResolver accounts, ISoundAlertTriggerService trigger, ILogger<SoundBoardTipService> logger)
        {
            _db = db; _accounts = accounts; _trigger = trigger; _logger = logger;
        }

        private async Task<(long OwnerId, SoundBoardChannel Channel)?> BoardAsync(long tipsUserId)
        {
            var account = await _accounts.ResolveByUserIdAsync(tipsUserId);
            var ownerId = account?.Principal.UserId ?? tipsUserId;
            var channel = await _db.SoundBoardChannels.AsNoTracking()
                .FirstOrDefaultAsync(c => c.ChannelOwnerId == ownerId && c.Enabled && c.MigratedAt != null && c.ActiveBoardId != null);
            return channel == null ? null : (ownerId, channel);
        }

        /// <summary>Sonidos para la página de Tips (perfil activo, botones prendidos con mínimo y archivo). Null = la página no muestra nada.</summary>
        public async Task<List<TipSound>?> PageSoundsAsync(TipsConfig config)
        {
            try
            {
                var board = await BoardAsync(config.UserId);
                if (board == null) return null;
                var (ownerId, channel) = board.Value;
                var useLimits = BoardTriggerSettings.Parse(channel.Settings).TipsUseLimits;
                var buttons = await _db.SoundBoardButtons.AsNoTracking()
                    .Where(b => b.ChannelOwnerId == ownerId && b.BoardId == channel.ActiveBoardId && b.Enabled && b.TipMin != null)
                    .OrderBy(b => b.SortOrder).ThenBy(b => b.Id).ToListAsync();
                if (buttons.Count == 0) return new List<TipSound>();

                var ids = buttons.Select(b => b.Id).ToList();
                var media = await (from bm in _db.SoundBoardButtonMedia
                                   join snd in _db.SoundLibrarySounds.Include(x => x.MediaFile) on bm.SoundId equals snd.Id
                                   where ids.Contains(bm.ButtonId) && snd.Status != "removed" // retiro firme: no suena (F5.2)
                                   orderby bm.SortOrder
                                   select new { bm.ButtonId, Sound = snd }).AsNoTracking().ToListAsync();

                var now = DateTime.UtcNow;
                var list = new List<TipSound>();
                foreach (var b in buttons)
                {
                    var first = media.Where(m => m.ButtonId == b.Id)
                        .Select(m => m.Sound).FirstOrDefault(s => s.MediaFile != null || !string.IsNullOrEmpty(s.FilePath));
                    if (first == null) continue; // sin archivo no se ofrece: pagaría por un botón que no suena
                    var path = first.MediaFile?.FilePath ?? first.FilePath!;
                    var type = first.MediaFile?.FileType ?? first.MediaType;
                    var visual = SoundBoardTrigger.Visual(b.Settings, "sound");
                    // Con límites para propinas: el enfriamiento del sonido se ve antes de pagar (quien dona no tiene usuario: sin espera por persona).
                    var available = !useLimits || await SoundBoardTrigger.CheckLimitsAsync(_db, b, null, null, now) == null;
                    list.Add(new TipSound(b.Id, b.Name, b.TipMin!.Value, visual.ImageUrl, MediaPathHelpers.ToPublicPath(path), type, available));
                }
                return list;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[SoundBoard] Error armando los sonidos de la página de Tips de {Channel}", config.ChannelName);
                return null;
            }
        }

        /// <summary>
        /// Hace sonar el botón elegido en una propina ya registrada. Nunca lanza: el pago ya está hecho y la propina registrada; si no
        /// suena (debajo del mínimo, botón borrado, en espera), queda en el log y, si llegó al botón, en sound_board_plays.
        /// </summary>
        public async Task PlayForTipAsync(TipsConfig? config, long? buttonId, decimal amount, string currency, string donorName, string? provider = null)
        {
            if (config == null || buttonId is not long id) return;
            try
            {
                var board = await BoardAsync(config.UserId);
                if (board == null) { _logger.LogInformation("[SoundBoard] Propina con sonido {Button} en {Channel} sin biblioteca prendida: no suena", id, config.ChannelName); return; }
                var (ownerId, channel) = board.Value;
                var button = await _db.SoundBoardButtons.AsNoTracking().FirstOrDefaultAsync(b => b.Id == id && b.ChannelOwnerId == ownerId);
                if (button == null) { _logger.LogInformation("[SoundBoard] Propina con sonido {Button} en {Channel}: el botón ya no existe", id, config.ChannelName); return; }
                if (!SoundBoardTipRules.Qualifies(button.TipMin, amount, currency, config.Currency))
                {
                    _logger.LogInformation("[SoundBoard] Propina de {Amount} {Cur} en {Channel} no alcanza el mínimo del botón {Button} ({Min} {ConfigCur}): sin sonido",
                        amount, currency, config.ChannelName, id, button.TipMin, config.Currency);
                    return;
                }
                var reason = await _trigger.PlayBoardButtonAsync(new BoardButtonPlay(
                    ChannelUserId: config.UserId, OverlayGroupKey: config.ChannelName.ToLowerInvariant(), OwnerId: ownerId, ButtonId: id,
                    Platform: "web", Via: "tip", ViewerId: null, ViewerLogin: donorName, Label: button.Name,
                    ApplyButtonLimits: BoardTriggerSettings.Parse(channel.Settings).TipsUseLimits, Amount: amount, Currency: currency, Provider: provider));
                if (reason != null)
                    _logger.LogInformation("[SoundBoard] Propina de {Donor} en {Channel} registrada sin sonido ({Reason})", donorName, config.ChannelName, reason);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[SoundBoard] Error con el sonido de una propina en {Channel}", config.ChannelName);
            }
        }
    }
}
