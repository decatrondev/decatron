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
            if (link == null)
            {
                // Recompensa sin botón en el perfil activo: no suena (decisión F4). Solo el historial de hoy, como cualquier canje sin sonido.
                await RegistrarHistorialAsync(redemption, null, false, SoundBoardTrigger.HistoryReason("no_button"));
                return;
            }

            var button = await _db.SoundBoardButtons.AsNoTracking().FirstOrDefaultAsync(b => b.Id == link.ButtonId && b.ChannelOwnerId == target.OwnerId);
            if (button == null)
            {
                await RegistrarHistorialAsync(redemption, null, false, SoundBoardTrigger.HistoryReason("no_button"));
                return;
            }

            async Task Skip(string reason, long? soundId = null, string? filePath = null)
            {
                await RegistrarPlayAsync(target.OwnerId, button, soundId, platform, "reward", redemption, "skipped", reason, now);
                await RegistrarHistorialAsync(redemption, filePath, false, SoundBoardTrigger.HistoryReason(reason));
            }

            if (!button.Enabled) { await Skip("disabled"); return; }

            var config = await _db.SoundAlertConfigs.FirstOrDefaultAsync(c => c.UserId == redemption.ChannelUserId);
            if (config != null && !config.GlobalEnabled) { await Skip("system_off"); return; }

            if (BoardTriggerSettings.Parse(target.Settings).RewardsUseLimits)
            {
                var streamStart = button.PerStreamLimit != null ? await StreamStartAsync(target.Account, platform) : null;
                var blocked = await SoundBoardTrigger.CheckLimitsAsync(_db, button, redemption.RedeemerId, streamStart, now);
                if (blocked != null) { await Skip(blocked); return; }
            }

            // Archivos del botón que se pueden reproducir (activos o retirados que siguen en tableros: regla 13 del plan).
            var media = await (from bm in _db.SoundBoardButtonMedia
                               join snd in _db.SoundLibrarySounds.Include(x => x.MediaFile) on bm.SoundId equals snd.Id
                               where bm.ButtonId == button.Id
                               orderby bm.SortOrder
                               select new { bm.Volume, Sound = snd }).ToListAsync();
            var playable = media.Where(m => m.Sound.MediaFile != null || !string.IsNullOrEmpty(m.Sound.FilePath)).ToList();
            var pick = SoundBoardTrigger.Pick(playable, Random.Shared);
            if (pick == null) { await Skip("no_file"); return; }

            var sound = pick.Sound;
            var rawPath = sound.MediaFile?.FilePath ?? sound.FilePath!;
            var fileType = sound.MediaFile?.FileType ?? sound.MediaType;
            var visual = SoundBoardTrigger.Visual(button.Settings, sound.MediaType);

            var alertData = new
            {
                type = "soundalert",
                id = Guid.NewGuid().ToString("N"),
                platform,
                redeemer = redemption.RedeemerUsername,
                reward = redemption.RewardTitle,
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

            await EmitAsync(redemption.ChannelUserId, redemption.OverlayGroupKey, "ShowSoundAlert", alertData);
            _logger.LogInformation("✅ [SoundBoard] Botón {ButtonId} sonó en canal {ChannelUserId} — Reward: {RewardTitle}", button.Id, redemption.ChannelUserId, redemption.RewardTitle);

            // Después de emitir: si algo de aquí falla, ya sonó (el catch de TriggerAsync no lo repite).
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
            await RegistrarPlayAsync(target.OwnerId, button, sound.Id, platform, "reward", redemption, "played", null, now);
            await RegistrarHistorialAsync(redemption, rawPath, true, null);
        }

        private static string? Cut(string? v, int max) => v == null || v.Length <= max ? v : v[..max];

        private async Task RegistrarPlayAsync(long ownerId, SoundBoardButton button, long? soundId, string platform, string via,
            SoundAlertRedemption redemption, string status, string? reason, DateTime now)
        {
            try
            {
                _db.SoundBoardPlays.Add(new SoundBoardPlay
                {
                    ChannelOwnerId = ownerId, ButtonId = button.Id, SoundId = soundId, ButtonName = button.Name,
                    Platform = platform, Via = via, ViewerId = Cut(redemption.RedeemerId, 64), ViewerLogin = Cut(redemption.RedeemerUsername, 100),
                    Status = status, Reason = reason, CreatedAt = now,
                });
                await _db.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[SoundBoard] Error registrando el uso del botón {ButtonId}", button.Id);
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
