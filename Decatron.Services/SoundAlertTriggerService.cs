using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Hubs;
using Decatron.Services.Accounts;
using Decatron.Services.SoundLibrary;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Decatron.Services
{
    public class SoundAlertTriggerService : ISoundAlertTriggerService
    {
        private readonly DecatronDbContext _db;
        private readonly IHubContext<OverlayHub> _hubContext;
        private readonly AccountChannelResolver _accounts;
        private readonly ILogger<SoundAlertTriggerService> _logger;
        private readonly IServiceProvider _services;

        public SoundAlertTriggerService(DecatronDbContext db, IHubContext<OverlayHub> hubContext, AccountChannelResolver accounts, ILogger<SoundAlertTriggerService> logger,
            IServiceProvider services)
        {
            _db = db;
            _hubContext = hubContext;
            _accounts = accounts;
            _logger = logger;
            _services = services;
        }

        /// <summary>
        /// Grupo v2 de la cuenta. El overlay nuevo se une solo a este (con JoinChannel("v2:" + clave)) y filtra por
        /// plataforma; el prefijo "v2:" no puede ser parte de un login, así que no choca con ningún canal.
        /// </summary>
        public static string V2Group(string overlayKey) => $"overlay_{V2Key(overlayKey)}";

        /// <summary>Lo que el overlay pasa a JoinChannel y a RegisterOverlay (el hub le antepone "overlay_" al grupo)</summary>
        public static string V2Key(string overlayKey) => $"v2:{overlayKey}";

        /// <summary>
        /// Emite al grupo de siempre y al v2 de la cuenta, en dos envíos separados: una conexión está en uno solo de los
        /// dos, así que nunca recibe el aviso dos veces (SignalR sí duplicaría con una lista de grupos).
        /// </summary>
        private async Task EmitAsync(long channelUserId, string legacyKey, string method, params object[] args)
        {
            await _hubContext.Clients.Group($"overlay_{legacyKey}").SendCoreAsync(method, args);
            var account = await _accounts.ResolveByUserIdAsync(channelUserId);
            if (account != null)
                await _hubContext.Clients.Group(V2Group(account.OverlayKey)).SendCoreAsync(method, args);
        }

        public async Task SendAlertAsync(long channelUserId, string legacyKey, object alertData)
        {
            var node = JsonSerializer.SerializeToNode(alertData) as JsonObject ?? new JsonObject();
            if (node["id"] == null) node["id"] = Guid.NewGuid().ToString("N");
            if (node["platform"] == null) node["platform"] = await PlatformOfAsync(channelUserId);
            await EmitAsync(channelUserId, legacyKey, "ShowSoundAlert", node);
        }

        public Task NotifyConfigChangedAsync(long channelUserId, string legacyKey) =>
            EmitAsync(channelUserId, legacyKey, "ConfigurationChanged");

        /// <summary>De qué plataforma es el canal que recibió el canje: lo filtra cada overlay según su variante (todo / twitch / kick)</summary>
        private async Task<string> PlatformOfAsync(long channelUserId)
        {
            var account = await _accounts.ResolveByUserIdAsync(channelUserId);
            var origin = account?.Members.FirstOrDefault(m => m.UserId == channelUserId);
            return origin?.Platform == "kick" ? "kick" : "twitch";
        }

        public async Task TriggerAsync(SoundAlertRedemption redemption)
        {
            // Biblioteca de sonidos (F4): con el interruptor de la cuenta prendido y el tablero ya armado, el canje lo resuelve el
            // botón del perfil activo y NO sigue por lo de hoy (un solo camino por canje: nunca suena dos veces). Apagar el
            // interruptor vuelve a lo de hoy al instante. La Rueda sigue siempre por lo de hoy.
            if (!redemption.FromWheel)
            {
                BoardTarget? target = null;
                try
                {
                    target = await BoardTargetAsync(redemption.ChannelUserId);
                }
                catch (Exception ex)
                {
                    // Solo se leyó la base: nada sonó todavía, así que lo de hoy sigue a cargo.
                    _logger.LogError(ex, "[SoundBoard] No se pudo saber si el canal {ChannelUserId} usa el tablero; sigue lo de hoy", redemption.ChannelUserId);
                }

                if (target != null)
                {
                    try
                    {
                        await BoardRewardAsync(redemption, target);
                    }
                    catch (Exception ex)
                    {
                        // No se cae a lo de hoy: si la falla fue después de emitir, sonaría dos veces.
                        _logger.LogError(ex, "[SoundBoard] Error disparando el botón de la recompensa {RewardId} en canal {ChannelUserId}", redemption.RewardId, redemption.ChannelUserId);
                    }
                    return;
                }
            }

            try
            {
                var mapping = await _db.SoundAlertRewardFiles
                    .Include(m => m.MediaFile)
                    .FirstOrDefaultAsync(m => m.UserId == redemption.ChannelUserId && m.RewardId == redemption.RewardId);

                if (mapping == null)
                {
                    _logger.LogInformation("[SoundAlerts] No hay archivo configurado para reward {RewardId} en canal {ChannelUserId}", redemption.RewardId, redemption.ChannelUserId);
                    await RegistrarHistorialAsync(redemption, null, false, "No hay archivo configurado");
                    return;
                }

                if (!mapping.Enabled)
                {
                    await RegistrarHistorialAsync(redemption, mapping.MediaFile?.FilePath ?? mapping.SystemFilePath, false, "Alerta deshabilitada");
                    return;
                }

                var config = await _db.SoundAlertConfigs.FirstOrDefaultAsync(c => c.UserId == redemption.ChannelUserId);

                if (config != null && !config.GlobalEnabled)
                {
                    await RegistrarHistorialAsync(redemption, mapping.MediaFile?.FilePath ?? mapping.SystemFilePath, false, "Sistema deshabilitado");
                    return;
                }

                var (fileUrl, fileType, imageUrl) = BuildUrls(mapping);

                var alertData = new
                {
                    type = "soundalert",
                    // Id único del aviso: el overlay descarta uno que ya reprodujo (protección contra el doble sonido)
                    id = Guid.NewGuid().ToString("N"),
                    platform = await PlatformOfAsync(redemption.ChannelUserId),
                    redeemer = redemption.RedeemerUsername,
                    reward = redemption.RewardTitle,
                    fileUrl,
                    fileType,
                    imageUrl,
                    showImage = mapping.ShowImage,
                    volume = mapping.Volume ?? config?.GlobalVolume ?? 70,
                    duration = config?.Duration ?? 10,
                    textLines = config?.TextLines ?? "[]",
                    styles = config?.Styles ?? "{}",
                    layout = config?.Layout ?? "{}",
                    animation = new
                    {
                        type = config?.AnimationType ?? "fade",
                        speed = config?.AnimationSpeed ?? "normal"
                    },
                    textOutline = new
                    {
                        enabled = config?.TextOutlineEnabled ?? false,
                        color = config?.TextOutlineColor ?? "#000000",
                        width = config?.TextOutlineWidth ?? 2
                    }
                };

                // Al grupo de siempre (idéntico a antes, para los overlays que ya están puestos en OBS) y al grupo v2 de la
                // cuenta (el overlay nuevo, que filtra por plataforma). Nunca una lista de grupos: ver EmitAsync.
                await EmitAsync(redemption.ChannelUserId, redemption.OverlayGroupKey, "ShowSoundAlert", alertData);

                if (mapping.MediaFile != null)
                {
                    mapping.MediaFile.UsageCount += 1;
                    mapping.MediaFile.UpdatedAt = DateTime.UtcNow;
                }
                await _db.SaveChangesAsync();

                _logger.LogInformation("✅ [SoundAlerts] Alerta enviada para canal {ChannelUserId} — Reward: {RewardTitle}", redemption.ChannelUserId, redemption.RewardTitle);
                await RegistrarHistorialAsync(redemption, mapping.MediaFile?.FilePath ?? mapping.SystemFilePath, true, null);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[SoundAlerts] Error disparando alerta para canje de reward {RewardId}", redemption.RewardId);
            }
        }

        private static (string FileUrl, string FileType, string? ImageUrl) BuildUrls(SoundAlertRewardFile mapping)
        {
            string fileUrl;
            string fileType;

            if (mapping.MediaFile != null)
            {
                fileUrl = ToPublicPath(mapping.MediaFile.FilePath);
                fileType = mapping.MediaFile.FileType;
            }
            else
            {
                fileUrl = ToPublicPath(mapping.SystemFilePath!);
                fileType = InferSystemFileType(mapping.SystemFilePath!);
            }

            string? imageUrl = null;
            if (mapping.ShowImage)
            {
                if (mapping.ImageSource == "url" && !string.IsNullOrEmpty(mapping.ImageUrl))
                {
                    imageUrl = mapping.ImageUrl;
                }
                else if (!string.IsNullOrEmpty(mapping.ImagePath))
                {
                    imageUrl = ToPublicPath(mapping.ImagePath);
                }
            }

            return (fileUrl, fileType, imageUrl);
        }

        /// <summary>Los archivos de sistema no tienen fila de BD con FileType — se infiere de la carpeta (sounds/videos/images), igual que los organiza SoundAlertsController.GetSystemFiles.</summary>
        private static string InferSystemFileType(string systemFilePath)
        {
            if (systemFilePath.Contains("/sounds/")) return "sound";
            if (systemFilePath.Contains("/videos/")) return "video";
            if (systemFilePath.Contains("/images/")) return "image";
            return "sound";
        }

        // Una sola implementación en Decatron.Core: las cuatro copias privadas que
        // había tenían la misma lógica rota, así que arreglar una sola habría dejado
        // las otras tres generando URLs invalidas.
        private static string ToPublicPath(string filePath) =>
            Decatron.Core.Helpers.MediaPathHelpers.ToPublicPath(filePath);

        // ── Biblioteca de sonidos (F4): disparo desde el tablero ──

        /// <summary>La cuenta de un canal con el tablero a cargo: interruptor prendido, tablero armado y un perfil activo.</summary>
        private sealed record BoardTarget(long OwnerId, long BoardId, string Settings, AccountChannels? Account);

        private async Task<BoardTarget?> BoardTargetAsync(long channelUserId)
        {
            var account = await _accounts.ResolveByUserIdAsync(channelUserId);
            var ownerId = account?.Principal.UserId ?? channelUserId;
            var channel = await _db.SoundBoardChannels.AsNoTracking()
                .Where(c => c.ChannelOwnerId == ownerId && c.Enabled && c.MigratedAt != null && c.ActiveBoardId != null)
                .Select(c => new { c.ActiveBoardId, c.Settings }).FirstOrDefaultAsync();
            return channel == null ? null : new BoardTarget(ownerId, channel.ActiveBoardId!.Value, channel.Settings, account);
        }

        /// <summary>Inicio del directo en curso en esa plataforma, o null si no está en vivo o no se pudo saber.</summary>
        private async Task<DateTime?> StreamStartAsync(AccountChannels? account, string platform)
        {
            try
            {
                if (platform == "kick")
                {
                    if (account?.KickId is not string kickId) return null;
                    var info = await _services.GetService<Decatron.Services.Platforms.Kick.KickLiveStatus>()!.GetAsync(kickId);
                    return info is { Live: true } ? info.StartedAtUtc : null;
                }
                if (account?.TwitchId is not string twitchId) return null;
                var stream = await _services.GetRequiredService<TwitchApiService>().GetStreamAsync(twitchId);
                return stream != null && DateTimeOffset.TryParse(stream.started_at, out var start) ? start.UtcDateTime : null;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[SoundBoard] No se pudo saber si el canal está en vivo ({Platform})", platform);
                return null;
            }
        }

        private async Task BoardRewardAsync(SoundAlertRedemption redemption, BoardTarget target)
        {
            var now = DateTime.UtcNow;
            var platform = await PlatformOfAsync(redemption.ChannelUserId);

            var link = await _db.SoundBoardButtonRewards.AsNoTracking()
                .FirstOrDefaultAsync(r => r.BoardId == target.BoardId && r.Platform == platform && r.RewardId == redemption.RewardId);
            var button = link == null ? null
                : await _db.SoundBoardButtons.AsNoTracking().FirstOrDefaultAsync(b => b.Id == link.ButtonId && b.ChannelOwnerId == target.OwnerId);
            if (button == null)
            {
                // Recompensa sin botón en el perfil activo: no suena (decisión F4). Solo el historial de hoy, como cualquier canje sin sonido.
                await RegistrarHistorialAsync(redemption, null, false, SoundBoardTrigger.HistoryReason("no_button"));
                return;
            }

            var result = await PlayCoreAsync(new BoardButtonPlay(
                ChannelUserId: redemption.ChannelUserId, OverlayGroupKey: redemption.OverlayGroupKey, OwnerId: target.OwnerId, ButtonId: button.Id,
                Platform: platform, Via: "reward", ViewerId: redemption.RedeemerId, ViewerLogin: redemption.RedeemerUsername,
                Label: redemption.RewardTitle, ApplyButtonLimits: BoardTriggerSettings.Parse(target.Settings).RewardsUseLimits), button, target.Account, now);
            await RegistrarHistorialAsync(redemption, result.FilePath, result.Reason == null,
                result.Reason == null ? null : SoundBoardTrigger.HistoryReason(result.Reason));
        }

        /// <summary>
        /// Hace sonar un botón del tablero de la cuenta (comando del chat, propinas…). Devuelve null si sonó o el motivo si no
        /// (disabled | system_off | cooldown | user_cooldown | limit | no_file | no_button). Lo que pide quién puede y los
        /// enfriamientos propios de cada forma de pedir lo revisa quien llama.
        /// </summary>
        public async Task<string?> PlayBoardButtonAsync(BoardButtonPlay play)
        {
            try
            {
                var button = await _db.SoundBoardButtons.AsNoTracking().FirstOrDefaultAsync(b => b.Id == play.ButtonId && b.ChannelOwnerId == play.OwnerId);
                if (button == null) return "no_button";
                var account = await _accounts.ResolveByUserIdAsync(play.ChannelUserId);
                return (await PlayCoreAsync(play, button, account, DateTime.UtcNow)).Reason;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[SoundBoard] Error disparando el botón {ButtonId} ({Via})", play.ButtonId, play.Via);
                return "failed";
            }
        }

        public async Task<string?> CheckButtonLimitsAsync(long channelUserId, SoundBoardButton button, string? viewerId)
        {
            var start = button.PerStreamLimit != null ? await StreamStartAsync(await _accounts.ResolveByUserIdAsync(channelUserId), "twitch") : null;
            return await SoundBoardTrigger.CheckLimitsAsync(_db, button, viewerId, start, DateTime.UtcNow);
        }

        private sealed record PlayResult(string? Reason, string? FilePath);

        private async Task<PlayResult> PlayCoreAsync(BoardButtonPlay play, SoundBoardButton button, AccountChannels? account, DateTime now)
        {
            async Task<PlayResult> Skip(string reason)
            {
                await RegistrarPlayAsync(play, button, account, null, "skipped", reason, now);
                return new PlayResult(reason, null);
            }

            if (!button.Enabled) return await Skip("disabled");

            var config = await _db.SoundAlertConfigs.FirstOrDefaultAsync(c => c.UserId == play.ChannelUserId);
            if (config != null && !config.GlobalEnabled) return await Skip("system_off");

            if (play.ApplyButtonLimits)
            {
                var streamStart = button.PerStreamLimit != null ? await StreamStartAsync(account, play.Platform) : null;
                var blocked = await SoundBoardTrigger.CheckLimitsAsync(_db, button, play.ViewerId, streamStart, now);
                if (blocked != null) return await Skip(blocked);
            }

            // Archivos del botón que se pueden reproducir: activos u ocultos por un pedido en revisión (regla 13 del plan).
            // Un retiro firme (removed) ya no suena en ningún tablero (F5.2); la fila del botón queda.
            var media = await (from bm in _db.SoundBoardButtonMedia
                               join snd in _db.SoundLibrarySounds.Include(x => x.MediaFile) on bm.SoundId equals snd.Id
                               where bm.ButtonId == button.Id && snd.Status != "removed"
                               orderby bm.SortOrder
                               select new { bm.Volume, Sound = snd }).ToListAsync();
            var playable = media.Where(m => m.Sound.MediaFile != null || !string.IsNullOrEmpty(m.Sound.FilePath)).ToList();
            var pick = SoundBoardTrigger.Pick(playable, Random.Shared);
            if (pick == null) return await Skip("no_file");

            var sound = pick.Sound;
            var rawPath = sound.MediaFile?.FilePath ?? sound.FilePath!;
            var fileType = sound.MediaFile?.FileType ?? sound.MediaType;
            var visual = SoundBoardTrigger.Visual(button.Settings, sound.MediaType);

            var alertData = new
            {
                type = "soundalert",
                id = Guid.NewGuid().ToString("N"),
                platform = play.Platform,
                redeemer = play.ViewerLogin,
                reward = play.Label,
                fileUrl = ToPublicPath(rawPath),
                fileType,
                imageUrl = visual.ImageUrl,
                showImage = visual.ShowImage,
                // Animación de Decatron para un sonido sin imagen. El overlay de hoy no la conoce y la ignora.
                soundVisual = visual.DecatronStyle == null ? null : new { style = visual.DecatronStyle, color = visual.DecatronColor },
                volume = SoundBoardTrigger.Volume(button.Volume, config?.GlobalVolume, pick.Volume),
                duration = config?.Duration ?? 10,
                textLines = config?.TextLines ?? "[]",
                styles = config?.Styles ?? "{}",
                layout = config?.Layout ?? "{}",
                animation = new
                {
                    type = config?.AnimationType ?? "fade",
                    speed = config?.AnimationSpeed ?? "normal"
                },
                textOutline = new
                {
                    enabled = config?.TextOutlineEnabled ?? false,
                    color = config?.TextOutlineColor ?? "#000000",
                    width = config?.TextOutlineWidth ?? 2
                }
            };

            // F8.2: se anota antes de emitir, para que el overlay pueda avisar cuándo empieza a sonar
            if (account != null)
                SoundStarts.Sent(alertData.id, new SoundStart(account.OverlayKey, play.OverlayGroupKey, button.Name, play.ViewerLogin, play.Platform, now));
            await EmitAsync(play.ChannelUserId, play.OverlayGroupKey, "ShowSoundAlert", alertData);
            _logger.LogInformation("✅ [SoundBoard] Botón {ButtonId} sonó en canal {ChannelUserId} ({Via})", button.Id, play.ChannelUserId, play.Via);

            // Después de emitir: si algo de aquí falla, ya sonó (nadie lo repite).
            try
            {
                if (sound.MediaFile != null)
                {
                    sound.MediaFile.UsageCount += 1;
                    sound.MediaFile.UpdatedAt = now;
                }
                sound.PlaysCount += 1;
                await _db.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[SoundBoard] Error sumando el uso del sonido {SoundId}", sound.Id);
            }
            await RegistrarPlayAsync(play, button, account, sound.Id, "played", null, now);
            return new PlayResult(null, rawPath);
        }

        private static string? Cut(string? v, int max) => v == null || v.Length <= max ? v : v[..max];

        /// <summary>
        /// F4.5b — Rol de quien pidió el sonido: el que trae el disparo (comando del chat, por las insignias) o el de la tabla de roles,
        /// sin llamar a la plataforma. Propinas y lo que no es de Twitch o Kick: no se sabe. Nunca rompe el registro.
        /// </summary>
        private async Task<(string? Role, bool? Exact)> PlayRoleAsync(BoardButtonPlay play, AccountChannels? account)
        {
            if (play.ViewerRole != null) return (play.ViewerRole, play.ViewerRoleExact);
            if (string.IsNullOrEmpty(play.ViewerId) || play.Platform is not ("twitch" or "kick")) return (null, null);
            try
            {
                var broadcaster = play.Platform == "kick" ? account?.KickId : account?.TwitchId;
                if (string.IsNullOrEmpty(broadcaster)) return (null, null);
                var facts = await new Decatron.Services.ViewerRoles.ViewerRoleService(_db).GetAsync(play.Platform, broadcaster, play.ViewerId);
                return Decatron.Services.ViewerRoles.ViewerRoleRules.ForPlay(facts);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[SoundBoard] No se pudo leer el rol de {Viewer}", play.ViewerId);
                return (null, null);
            }
        }

        private async Task RegistrarPlayAsync(BoardButtonPlay play, SoundBoardButton button, AccountChannels? account, long? soundId, string status, string? reason, DateTime now)
        {
            try
            {
                var (role, exact) = await PlayRoleAsync(play, account);
                _db.SoundBoardPlays.Add(new SoundBoardPlay
                {
                    ChannelOwnerId = play.OwnerId, ButtonId = button.Id, SoundId = soundId, ButtonName = button.Name,
                    Platform = play.Platform, Via = play.Via, ViewerId = Cut(play.ViewerId, 64), ViewerLogin = Cut(play.ViewerLogin, 100),
                    Amount = play.Amount, Currency = Cut(play.Currency, 10),
                    Status = status, Reason = reason, ViewerRole = role, ViewerRoleExact = exact, CreatedAt = now,
                });
                await _db.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[SoundBoard] Error registrando el uso del botón {ButtonId}", button.Id);
                return;
            }
            if (status != "played" || account == null) return;
            try
            {
                // F8: el overlay de ranking vuelve a pedir su lista (sin datos en el aviso)
                await _hubContext.Clients.Group($"overlay_{account.OverlayKey}").SendCoreAsync(SoundLibrary.SoundOverlayService.ChangedEvent, Array.Empty<object>());
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[SoundBoard] No se pudo avisar a los overlays del canal {OwnerId}", play.OwnerId);
            }
        }

        private async Task RegistrarHistorialAsync(SoundAlertRedemption redemption, string? filePath, bool playedSuccessfully, string? errorMessage)
        {
            try
            {
                _db.SoundAlertHistories.Add(new SoundAlertHistory
                {
                    ChannelName = redemption.OverlayGroupKey,
                    UserId = redemption.ChannelUserId,
                    RewardId = redemption.RewardId,
                    RewardTitle = redemption.RewardTitle,
                    FilePath = filePath,
                    RedeemedBy = redemption.RedeemerUsername,
                    RedeemedById = redemption.RedeemerId,
                    RedeemedAt = redemption.RedeemedAt.UtcDateTime,
                    PlayedSuccessfully = playedSuccessfully,
                    ErrorMessage = errorMessage
                });
                await _db.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[SoundAlerts] Error registrando historial de canje {RewardId}", redemption.RewardId);
            }
        }
    }
}
