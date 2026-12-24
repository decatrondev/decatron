using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Decatron.Core.Models;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Services.SoundLibrary
{
    /// <summary>Lo que dejó el armado inicial (para el log y el panel).</summary>
    public record BootstrapResult(bool Ran, int GalleryRegistered, int SystemSounds, int Buttons, long? BoardId);

    /// <summary>
    /// F3.1 — Armado inicial del tablero al prender el interruptor de una cuenta (una sola vez, queda en migrated_at).
    /// Solo AGREGA filas nuevas: sound_alert_reward_files, timer_media_files y el Sound Alerts de hoy no se tocan.
    /// 1) Toda la galería de la cuenta pasa a la biblioteca como privada (sin procesar ningún archivo).
    /// 2) Los archivos de sistema que usa la cuenta pasan a sonidos «de Decatron» (una fila por archivo, privada: no salen en Explorar).
    /// 3) Perfil «Principal» (activo) con un botón por cada asignación de hoy. Rol y esperas = los valores de los botones nuevos del
    /// comando del chat (sirven para !sonido); las recompensas suenan igual que hoy porque por defecto lo pagado no los respeta.
    /// Plan: .dev/plans/biblioteca-sonidos/PLAN.md §«Plan de F3».
    /// </summary>
    public static class SoundBoardBootstrap
    {
        public const string MainBoardName = "Principal";

        /// <summary>Volumen de cada archivo dentro del botón al migrar: 100 = no cambia nada (el volumen del botón es el de la recompensa).</summary>
        public const short MigratedMediaVolume = 100;

        /// <summary>
        /// Personalización del botón que nace de una asignación de hoy («qué se ve»). Solo los sonidos eligen visual: con imagen →
        /// la propia; sin imagen → animación de Decatron (decisión del 2026-12-24, aunque antes no mostrara nada); imagen oculta a propósito → nada.
        /// Videos, imágenes y GIF se ven tal cual (visual none). Los datos de la imagen se conservan siempre.
        /// </summary>
        public static Dictionary<string, object?> LegacyButtonSettings(string mediaType, bool showImage, string? imagePath, string? imageName,
            string? imageUrl, string? imageSource)
        {
            var source = imageSource == "url" ? "url" : "upload";
            var hasImage = source == "url" ? !string.IsNullOrWhiteSpace(imageUrl) : !string.IsNullOrWhiteSpace(imagePath);
            var visual = mediaType != "sound" ? "none" : !hasImage ? "decatron" : showImage ? "own" : "none";
            return new Dictionary<string, object?>
            {
                ["visual"] = visual,
                ["visualStyle"] = "mascot",
                ["ownImage"] = source,
                ["imagePath"] = imagePath,
                ["imageName"] = imageName,
                ["imageUrl"] = imageUrl,
                ["showImage"] = showImage,
            };
        }

        /// <summary>
        /// Ruta pública de un archivo de sistema: hoy sound_alert_reward_files guarda «ClientApp/public/system-files/…» (visto en prod
        /// 2026-12-18) y la galería de sistema lo lista como «/system-files/…». Se guarda siempre la segunda. null si no es de sistema.
        /// </summary>
        public static string? NormalizeSystemPath(string? path)
        {
            var p = (path ?? "").Replace('\\', '/').Trim();
            if (p.StartsWith("ClientApp/public/")) p = p["ClientApp/public".Length..];
            else if (p.StartsWith("/ClientApp/public/")) p = p["/ClientApp/public".Length..];
            if (!p.StartsWith("/system-files/") || p.Contains("..")) return null;
            return p;
        }

        /// <summary>Tipo de un archivo de sistema por su carpeta (/system-files/{sounds|videos|images}/x), o null.</summary>
        public static string? SystemFileType(string? path)
        {
            var p = NormalizeSystemPath(path);
            if (p == null) return null;
            if (p.StartsWith("/system-files/sounds/")) return "sound";
            if (p.StartsWith("/system-files/videos/")) return "video";
            if (p.StartsWith("/system-files/images/")) return Path.GetExtension(p).Equals(".gif", StringComparison.OrdinalIgnoreCase) ? "gif" : "image";
            return null;
        }

        private static string NameFrom(string? fileName, string fallback)
        {
            var n = SoundLibraryRules.CleanName(Path.GetFileNameWithoutExtension(fileName ?? "").Replace('_', ' ').Replace('-', ' '));
            return n.Length > 0 ? n : fallback;
        }

        /// <summary>
        /// Arma el tablero si la cuenta tiene el interruptor prendido y todavía no se armó. Idempotente: si ya se armó (o otra
        /// petición lo está armando) no hace nada. memberIds = filas de la cuenta (Twitch y Kick); galleryName = nombre de la galería.
        /// </summary>
        public static async Task<BootstrapResult> RunAsync(DecatronDbContext db, long ownerId, ICollection<long> memberIds, string? galleryName, DateTime nowUtc)
        {
            var none = new BootstrapResult(false, 0, 0, 0, null);
            var ownTx = db.Database.CurrentTransaction == null ? await db.Database.BeginTransactionAsync() : null;
            try
            {
                // Bloquea la fila del canal: dos peticiones a la vez no arman dos tableros.
                var channel = await db.SoundBoardChannels
                    .FromSqlInterpolated($"SELECT * FROM sound_board_channels WHERE channel_owner_id = {ownerId} FOR UPDATE")
                    .FirstOrDefaultAsync();
                if (channel == null || !channel.Enabled || channel.MigratedAt != null) return none;
                // Rol y esperas de los botones migrados = los valores de los botones nuevos del comando del chat (decisión F4.2):
                // las recompensas suenan igual que hoy porque, por defecto, lo pagado no respeta esos límites.
                var cmdDefaults = BoardCommandSettings.Parse(channel.Settings);

                // 1) Galería de la cuenta → privada en la biblioteca.
                var gallery = await db.TimerMediaFiles
                    .Where(m => memberIds.Contains(m.UserId) || (galleryName != null && m.ChannelName == galleryName))
                    .ToListAsync();
                var galleryIds = gallery.Select(g => (int?)g.Id).ToList();
                var already = (await db.SoundLibrarySounds.Where(s => galleryIds.Contains(s.MediaFileId)).Select(s => s.MediaFileId!.Value)
                    .ToListAsync()).ToHashSet();
                var byMedia = new Dictionary<int, SoundLibrarySound>();
                var galleryCount = 0;
                foreach (var m in gallery.OrderBy(m => m.Id))
                {
                    var type = SoundLibraryRules.NormalizeType(m.FileType);
                    if (type == null || already.Contains(m.Id)) continue;
                    var s = new SoundLibrarySound
                    {
                        Origin = "user", OwnerUserId = ownerId, MediaFileId = m.Id, MediaType = type,
                        Name = NameFrom(m.OriginalFileName ?? m.FileName, "archivo"),
                        Visibility = "private", Status = "active",
                        DurationMs = m.DurationSeconds is double d && d > 0 ? (int)Math.Round(d * 1000) : null,
                        SizeBytes = m.FileSize, CreatedAt = nowUtc, UpdatedAt = nowUtc,
                    };
                    db.SoundLibrarySounds.Add(s);
                    byMedia[m.Id] = s;
                    galleryCount++;
                }
                await db.SaveChangesAsync();
                var alreadyIds = already.Select(i => (int?)i).ToList();
                foreach (var s in await db.SoundLibrarySounds.Where(s => alreadyIds.Contains(s.MediaFileId)).ToListAsync())
                    byMedia[s.MediaFileId!.Value] = s;

                // 2) y 3) Asignaciones de hoy → botones del perfil «Principal».
                var legacy = await db.SoundAlertRewardFiles.AsNoTracking().Include(r => r.MediaFile)
                    .Where(r => memberIds.Contains(r.UserId)).OrderBy(r => r.CreatedAt).ThenBy(r => r.Id).ToListAsync();
                var twitchRows = (await db.Users.AsNoTracking().Where(u => memberIds.Contains(u.Id) && u.TwitchId != null && u.TwitchId != "")
                    .Select(u => u.Id).ToListAsync()).ToHashSet();

                var board = new SoundBoard { ChannelOwnerId = ownerId, Name = MainBoardName, SortOrder = 0, CreatedAt = nowUtc, UpdatedAt = nowUtc };
                db.SoundBoards.Add(board);
                await db.SaveChangesAsync();

                var systemSounds = 0;
                var buttons = 0;
                var order = 0;
                foreach (var r in legacy)
                {
                    SoundLibrarySound? sound = null;
                    if (r.MediaFileId is int mid)
                    {
                        if (!byMedia.TryGetValue(mid, out sound) && r.MediaFile != null && SoundLibraryRules.NormalizeType(r.MediaFile.FileType) is string mt)
                        {
                            // Archivo asignado que no salió por la galería (otro nombre de carpeta): también se registra.
                            sound = new SoundLibrarySound
                            {
                                Origin = "user", OwnerUserId = ownerId, MediaFileId = mid, MediaType = mt,
                                Name = NameFrom(r.MediaFile.OriginalFileName ?? r.MediaFile.FileName, "archivo"),
                                Visibility = "private", Status = "active", SizeBytes = r.MediaFile.FileSize,
                                DurationMs = r.MediaFile.DurationSeconds is double d && d > 0 ? (int)Math.Round(d * 1000) : null,
                                CreatedAt = nowUtc, UpdatedAt = nowUtc,
                            };
                            db.SoundLibrarySounds.Add(sound);
                            byMedia[mid] = sound;
                            galleryCount++;
                        }
                    }
                    else if (SystemFileType(r.SystemFilePath) is string st && NormalizeSystemPath(r.SystemFilePath) is string sysPath)
                    {
                        sound = db.SoundLibrarySounds.Local.FirstOrDefault(s => s.Origin == "decatron" && s.FilePath == sysPath)
                            ?? await db.SoundLibrarySounds.FirstOrDefaultAsync(s => s.Origin == "decatron" && s.FilePath == sysPath);
                        if (sound == null)
                        {
                            sound = new SoundLibrarySound
                            {
                                Origin = "decatron", FilePath = sysPath, MediaType = st, Name = NameFrom(sysPath, "decatron"),
                                Visibility = "private", Status = "active", CreatedAt = nowUtc, UpdatedAt = nowUtc,
                            };
                            db.SoundLibrarySounds.Add(sound);
                            systemSounds++;
                        }
                    }
                    if (sound == null) continue; // asignación sin archivo válido: no se inventa un botón vacío
                    await db.SaveChangesAsync();

                    var button = new SoundBoardButton
                    {
                        ChannelOwnerId = ownerId, BoardId = board.Id,
                        Name = SoundLibraryRules.CleanName(r.RewardTitle) is { Length: > 0 } n ? n : sound.Name,
                        Enabled = r.Enabled, SortOrder = order++, AllowedRole = cmdDefaults.Role,
                        Command = null, CommandEnabled = false, // nace de una recompensa: con costo, el comando nace apagado (2026-12-19)
                        CooldownS = cmdDefaults.SoundCooldownS, UserCooldownS = cmdDefaults.UserCooldownS,
                        Volume = r.Volume is int v ? (short)Math.Clamp(v, 0, 100) : null,
                        Settings = JsonSerializer.Serialize(LegacyButtonSettings(sound.MediaType, r.ShowImage, r.ImagePath, r.ImageName, r.ImageUrl, r.ImageSource)),
                        LegacyRewardFileId = r.Id, CreatedAt = nowUtc, UpdatedAt = nowUtc,
                    };
                    db.SoundBoardButtons.Add(button);
                    await db.SaveChangesAsync();
                    db.SoundBoardButtonMedia.Add(new SoundBoardButtonMedia { ButtonId = button.Id, SoundId = sound.Id, Volume = MigratedMediaVolume, SortOrder = 0 });
                    db.SoundBoardButtonRewards.Add(new SoundBoardButtonReward
                    {
                        ChannelOwnerId = ownerId, ButtonId = button.Id, BoardId = board.Id,
                        Platform = twitchRows.Contains(r.UserId) ? "twitch" : "kick",
                        RewardId = r.RewardId, RewardTitle = r.RewardTitle.Length > 100 ? r.RewardTitle[..100] : r.RewardTitle,
                    });
                    buttons++;
                }

                // Contador «en cuántos tableros está» de cada sonido usado.
                await db.SaveChangesAsync();
                channel.ActiveBoardId = board.Id;
                channel.MigratedAt = nowUtc;
                channel.UpdatedAt = nowUtc;
                await db.SaveChangesAsync();
                var used = await db.SoundBoardButtonMedia.Where(bm => db.SoundBoardButtons.Any(b => b.Id == bm.ButtonId && b.ChannelOwnerId == ownerId))
                    .Select(bm => bm.SoundId).Distinct().ToListAsync();
                foreach (var s in await db.SoundLibrarySounds.Where(s => used.Contains(s.Id)).ToListAsync()) s.AddsCount += 1;
                await db.SaveChangesAsync();

                if (ownTx != null) await ownTx.CommitAsync();
                return new BootstrapResult(true, galleryCount, systemSounds, buttons, board.Id);
            }
            catch
            {
                if (ownTx != null) await ownTx.RollbackAsync();
                throw;
            }
            finally
            {
                if (ownTx != null) await ownTx.DisposeAsync();
            }
        }
    }
}
