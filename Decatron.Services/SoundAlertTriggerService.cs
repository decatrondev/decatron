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

            var rule = BoardTriggerSettings.Parse(target.Settings).ForButton(button.Settings);
            // La recompensa de la Cola de jugadores ya resuelve sus propios puntos.
            if (rule.RewardsPoints != SoundPointsRules.Manual && await _db.PlayerQueueChannels.AsNoTracking()
                    .AnyAsync(c => c.ChannelOwnerId == target.OwnerId && (c.TwitchRewardId == redemption.RewardId || c.KickRewardId == redemption.RewardId)))
                rule = rule with { RewardsPoints = SoundPointsRules.Manual };

            SoundBoardRedemption? row = null;
            if (redemption.RedemptionId is { Length: > 0 and <= 100 } canje && (rule.RewardsPoints != SoundPointsRules.Manual || rule is { RewardsUseLimits: true, RewardsWait: true }))
            {
                // El mismo canje dos veces (Kick vuelve a avisar cuando se acepta o se rechaza): no es un pedido nuevo.
                if (await _db.SoundBoardRedemptions.AnyAsync(r => r.Platform == platform && r.RedemptionId == canje)) return;
                row = new SoundBoardRedemption
                {
                    ChannelOwnerId = target.OwnerId, ChannelUserId = redemption.ChannelUserId, OverlayKey = redemption.OverlayGroupKey, Platform = platform,
                    RedemptionId = canje, RewardId = redemption.RewardId, RewardTitle = Cut(redemption.RewardTitle, 100)!, ButtonId = button.Id, ButtonName = button.Name,
                    ViewerId = Cut(redemption.RedeemerId, 64), ViewerLogin = Cut(redemption.RedeemerUsername, 100)!, State = "waiting",
                    PointsRule = rule.RewardsPoints, Points = rule.RewardsPoints == SoundPointsRules.Charge ? SoundPointsRules.Fulfill : SoundPointsRules.None,
                    // Un margen: quien lo toma primero es este pedido, no el proceso de fondo.
                    DueAt = now.AddSeconds(30), ExpiresAt = now.AddMinutes(rule.RewardsWaitMaxMin), CreatedAt = now, UpdatedAt = now,
                };
                _db.SoundBoardRedemptions.Add(row);
                try { await _db.SaveChangesAsync(); }
                catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
                {
                    _db.Entry(row).State = EntityState.Detached;
                    return;
                }

                if (button.Enabled && rule is { RewardsUseLimits: true, RewardsWait: true })
                {
                    var next = await SoundBoardTrigger.NextAllowedAsync(_db, button, redemption.RedeemerId, now);
                    // Si ni siquiera le tocaría dentro del máximo, se resuelve ya (y los puntos vuelven ahora, no en varios minutos).
                    // Nadie se adelanta a quien ya esperaba este mismo sonido.
                    if (next <= row.ExpiresAt && (next > now || await _db.SoundBoardRedemptions.AnyAsync(r => r.ButtonId == button.Id && r.State == "waiting" && r.Id < row.Id)))
                    {
                        row.DueAt = next;
                        await _db.SaveChangesAsync();
                        SoundRedemptionWorker.Wake();
                        return;
                    }
                }
            }
            await PlayRedemptionAsync(redemption, button, target, rule, row, now);
        }

        /// <summary>Hace sonar el canje ahora (o anota por qué no), con su historial y, si hay fila, lo que toca con los puntos.</summary>
        private async Task PlayRedemptionAsync(SoundAlertRedemption redemption, SoundBoardButton button, BoardTarget target, BoardTriggerSettings rule, SoundBoardRedemption? row, DateTime now)
        {
            var platform = row?.Platform ?? await PlatformOfAsync(redemption.ChannelUserId);
            var play = new BoardButtonPlay(
                ChannelUserId: redemption.ChannelUserId, OverlayGroupKey: redemption.OverlayGroupKey, OwnerId: target.OwnerId, ButtonId: button.Id,
                Platform: platform, Via: "reward", ViewerId: redemption.RedeemerId, ViewerLogin: redemption.RedeemerUsername,
                Label: redemption.RewardTitle, ApplyButtonLimits: rule.RewardsUseLimits);
            var result = row != null && row.ExpiresAt < now ? await SkipAsync(play, button, target.Account, "wait_expired", now)
                // Con «cobrar solo si suena» no se manda a un OBS cerrado: nadie lo escucharía.
                : row?.PointsRule == SoundPointsRules.Played && !OverlayOpen(target.Account, platform) ? await SkipAsync(play, button, target.Account, "no_overlay", now)
                : await PlayCoreAsync(play, button, target.Account, now);
            await RegistrarHistorialAsync(redemption, result.FilePath, result.Reason == null,
                result.Reason == null ? null : SoundBoardTrigger.HistoryReason(result.Reason));
            if (row == null) return;
            row.PlayId = result.PlayId;
            if (result.Reason == null && row.PointsRule == SoundPointsRules.Played)
            {
                row.State = "sent"; row.AlertId = result.AlertId; row.SentAt = now; row.DueAt = now; row.UpdatedAt = now;
            }
            else SoundRedemptionProcessor.Finish(row, result.Reason == null, result.Reason, now);
            await _db.SaveChangesAsync();
            SoundRedemptionWorker.Wake();
        }

        /// <summary>Le toca revisar un canje que esperaba turno: suena, sigue esperando o se cierra.</summary>
        public async Task PlayWaitingAsync(SoundBoardRedemption row, DateTime now)
        {
            var target = await BoardTargetAsync(row.ChannelUserId);
            var button = target == null ? null : await _db.SoundBoardButtons.AsNoTracking().FirstOrDefaultAsync(b => b.Id == row.ButtonId && b.ChannelOwnerId == row.ChannelOwnerId);
            if (target == null || button == null) { SoundRedemptionProcessor.Finish(row, false, target == null ? "system_off" : "no_button", now); return; }
            // Manda lo que diga el ajuste ahora: si el streamer quitó las esperas, suena ya.
            var rule = BoardTriggerSettings.Parse(target.Settings).ForButton(button.Settings);
            if (button.Enabled && rule.RewardsUseLimits && row.ExpiresAt >= now)
            {
                var next = await SoundBoardTrigger.NextAllowedAsync(_db, button, row.ViewerId, now);
                if (next > now) { row.DueAt = next < row.ExpiresAt ? next : row.ExpiresAt.AddSeconds(1); return; }
            }
            await PlayRedemptionAsync(new SoundAlertRedemption(row.ChannelUserId, row.OverlayKey, row.RewardId, row.RewardTitle, row.ViewerLogin, row.ViewerId,
                new DateTimeOffset(DateTime.SpecifyKind(row.CreatedAt, DateTimeKind.Utc)), RedemptionId: row.RedemptionId), button, target, rule, row, now);
        }

        /// <summary>Si hay un overlay de Sound Alerts abierto que saque lo de esa plataforma. Las pruebas lo reemplazan.</summary>
        public Func<AccountChannels?, string, bool> OverlayOpen { get; set; } = (account, platform) => account != null
            && OverlayHub.GetSoundQueues(SoundBoardQueueRules.OverlayChannels(account)).Any(q => q.Variant != (platform == "kick" ? "twitch" : "kick"));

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

        private sealed record PlayResult(string? Reason, string? FilePath, string? AlertId = null, long? PlayId = null);

        private async Task<PlayResult> SkipAsync(BoardButtonPlay play, SoundBoardButton button, AccountChannels? account, string reason, DateTime now)
        {
            int? left = reason is "cooldown" or "user_cooldown"
                ? (int)Math.Ceiling((await SoundBoardTrigger.NextAllowedAsync(_db, button, play.ViewerId, now) - now).TotalSeconds) : null;
            return new PlayResult(reason, null, PlayId: await RegistrarPlayAsync(play, button, account, null, "skipped", reason, now, left));
        }

        private async Task<PlayResult> PlayCoreAsync(BoardButtonPlay play, SoundBoardButton button, AccountChannels? account, DateTime now)
        {
            var test = play.Via == BoardButtonPlay.Test;
            Task<PlayResult> Skip(string reason) => test ? Task.FromResult(new PlayResult(reason, null)) : SkipAsync(play, button, account, reason, now);

            if (!button.Enabled && !test) return await Skip("disabled");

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
            var look = SoundButtonLook.Parse(button.Settings);
            string Fill(string text) => SoundTextVars.Fill(text, play.ViewerLogin, button.Name, play.Amount, play.Currency, play.Platform);

            // F10: un problema con el efecto nunca frena la alerta
            EffectAlert? effect = null;
            try { effect = await SoundButtonEffects.ForAlertAsync(_db, button, config?.GlobalVolume); }
            catch (Exception ex) { _logger.LogWarning(ex, "[SoundBoard] No se pudo leer el efecto del botón {ButtonId}: sale sin él", button.Id); }

            var alertData = new
            {
                type = "soundalert",
                id = Guid.NewGuid().ToString("N"),
                platform = play.Platform,
                redeemer = play.ViewerLogin,
                reward = play.Label,
                effect,
                fileUrl = ToPublicPath(rawPath),
                fileType,
                imageUrl = visual.ImageUrl,
                showImage = visual.ShowImage,
                // Animación de Decatron para un sonido sin imagen. El overlay de hoy no la conoce y la ignora.
                soundVisual = visual.DecatronStyle == null ? null : new { style = visual.DecatronStyle, color = visual.DecatronColor },
                volume = SoundBoardTrigger.Volume(button.Volume, config?.GlobalVolume, pick.Volume),
                duration = config?.Duration ?? 10,
                textLines = look.Text != null ? SoundButtonLook.OwnLines(config?.TextLines, Fill(look.Text)) : config?.TextLines ?? "[]",
                styles = config?.Styles ?? "{}",
                layout = config?.Layout ?? "{}",
                animation = new
                {
                    type = look.AnimationType ?? config?.AnimationType ?? "fade",
                    speed = look.AnimationSpeed ?? config?.AnimationSpeed ?? "normal"
                },
                textOutline = new
                {
                    enabled = config?.TextOutlineEnabled ?? false,
                    color = config?.TextOutlineColor ?? "#000000",
                    width = config?.TextOutlineWidth ?? 2
                }
            };

            // F8.2: se anota antes de emitir, para que el overlay pueda avisar cuándo empieza a sonar
            if (account != null && !test)
            {
                var (chatChannel, chatText) = await ChatOnStartAsync(play, button, account, Fill);
                SoundStarts.Sent(alertData.id, new SoundStart(account.OverlayKey, play.OverlayGroupKey, button.Name, play.ViewerLogin, play.Platform, now, chatChannel, chatText));
            }
            await EmitAsync(play.ChannelUserId, play.OverlayGroupKey, "ShowSoundAlert", alertData);
            if (test) return new PlayResult(null, rawPath);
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
            var playId = await RegistrarPlayAsync(play, button, account, sound.Id, "played", null, now);
            return new PlayResult(null, rawPath, account == null ? null : alertData.id, playId);
        }

        /// <summary>
        /// Qué escribe el bot cuando empiece y en qué chat: el de la plataforma del pedido; una propina, en Twitch (o Kick si no hay
        /// Twitch). Nada si el streamer tiene el bot apagado. Nunca frena el sonido.
        /// </summary>
        private async Task<(string? Channel, string? Text)> ChatOnStartAsync(BoardButtonPlay play, SoundBoardButton button, AccountChannels account, Func<string, string> fill)
        {
            try
            {
                var settings = await _db.SoundBoardChannels.AsNoTracking().Where(c => c.ChannelOwnerId == play.OwnerId).Select(c => c.Settings).FirstOrDefaultAsync();
                if (BoardChatMessage.Parse(settings).For(button.Settings) is not string template || SoundTextVars.ForChat(fill(template)) is not string text) return (null, null);
                var row = (play.Platform == "kick" ? account.ForPlatform("kick") : account.ForPlatform("twitch")) ?? account.Principal;
                if (await _db.SystemSettings.AsNoTracking().AnyAsync(s => s.UserId == row.UserId && !s.BotEnabled)) return (null, null);
                return (play.Platform == "kick" || string.IsNullOrEmpty(row.TwitchId) ? row.KickId : row.Login.ToLowerInvariant(), text);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[SoundBoard] No se pudo armar el mensaje de chat del botón {ButtonId}", button.Id);
                return (null, null);
            }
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

        private async Task<long?> RegistrarPlayAsync(BoardButtonPlay play, SoundBoardButton button, AccountChannels? account, long? soundId, string status, string? reason, DateTime now, int? waitLeftS = null)
        {
            SoundBoardPlay row;
            try
            {
                var (role, exact) = await PlayRoleAsync(play, account);
                _db.SoundBoardPlays.Add(row = new SoundBoardPlay
                {
                    ChannelOwnerId = play.OwnerId, ButtonId = button.Id, SoundId = soundId, ButtonName = button.Name,
                    Platform = play.Platform, Via = play.Via, ViewerId = Cut(play.ViewerId, 64), ViewerLogin = Cut(play.ViewerLogin, 100),
                    Amount = play.Amount, Currency = Cut(play.Currency, 10), Provider = play.Provider,
                    Status = status, Reason = reason, ViewerRole = role, ViewerRoleExact = exact, WaitLeftS = waitLeftS, CreatedAt = now,
                });
                await _db.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[SoundBoard] Error registrando el uso del botón {ButtonId}", button.Id);
                return null;
            }
            if (status != "played" || account == null) return row.Id;
            try
            {
                // F8: el overlay de ranking vuelve a pedir su lista (sin datos en el aviso)
                await _hubContext.Clients.Group($"overlay_{account.OverlayKey}").SendCoreAsync(SoundLibrary.SoundOverlayService.ChangedEvent, Array.Empty<object>());
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[SoundBoard] No se pudo avisar a los overlays del canal {OwnerId}", play.OwnerId);
            }
            return row.Id;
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
