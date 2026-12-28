using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Decatron.Core.Helpers;
using Decatron.Core.Models;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Services.SoundLibrary
{
    public record ExploreFilter(string? Q, string? Category, string? Mood, string? Type, string? Duration, string? Sort, string RoleMode = BoardExploreSettings.AndUp);

    /// <summary>
    /// F4.5b — Ajuste de Explorar en sound_board_channels.settings.explore.roleMode: qué cuenta en «Populares entre suscriptores /
    /// seguidores». and_up (base) = ese rol y los de arriba (VIP, moderadores, Lead Moderators); only = solo ese rol, y solo cuando el rol
    /// es seguro. El propio canal nunca cuenta.
    /// </summary>
    public record BoardExploreSettings(string RoleMode)
    {
        public const string AndUp = "and_up";
        public const string Only = "only";
        public static readonly string[] RoleModes = { AndUp, Only };
        public static readonly BoardExploreSettings Default = new(AndUp);

        public static BoardExploreSettings Parse(string? settingsJson)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(settingsJson)) return Default;
                var root = JsonDocument.Parse(settingsJson).RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("explore", out var e) || e.ValueKind != JsonValueKind.Object) return Default;
                var m = e.TryGetProperty("roleMode", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                return m != null && RoleModes.Contains(m) ? new(m) : Default;
            }
            catch (JsonException) { return Default; }
        }

        public Dictionary<string, object> ToJson() => new() { ["roleMode"] = RoleMode };
    }
    public record BoardLimits(long ButtonsPerProfile, long Profiles);
    public record ButtonResult(SoundBoardButton? Button, string? Error)
    {
        public static ButtonResult Fail(string e) => new(null, e);
    }

    /// <summary>
    /// Tablero del streamer sobre la base (F3.2): perfiles, botones con su configuración, archivos y recompensas por perfil,
    /// favoritos. Sin HTTP. Durante F3 el tablero no suena: los canjes siguen saliendo de lo de hoy hasta F4.
    /// </summary>
    public static class SoundBoardStore
    {
        public static async Task<BoardLimits> LimitsAsync(DecatronDbContext db, long ownerId)
        {
            var tier = await TierResolver.GetEffectiveTierAsync(db, ownerId);
            return new BoardLimits(await TierResolver.GetSoundBoardButtonLimitAsync(db, tier), await TierResolver.GetSoundBoardProfileLimitAsync(db, tier));
        }

        /// <summary>
        /// Sonidos que la cuenta puede AGREGAR a un botón: los suyos, los públicos activos y los de Decatron. Los que ya están en
        /// un botón se pueden conservar aunque el autor los haya hecho privados (decisión 4), salvo que estén retirados.
        /// </summary>
        public static async Task<HashSet<long>> UsableSoundIdsAsync(DecatronDbContext db, long ownerId, ICollection<long> ids, ICollection<long> alreadyInButton)
        {
            var rows = await db.SoundLibrarySounds.AsNoTracking().Where(s => ids.Contains(s.Id))
                .Select(s => new { s.Id, s.Status, s.OwnerUserId, s.Visibility, s.Origin }).ToListAsync();
            // Lo que ya estaba en el botón se conserva aunque esté retirado (F5.2: la fila queda y el disparo lo salta); nuevo, solo activo.
            return rows.Where(s => alreadyInButton.Contains(s.Id)
                    || (s.Status == "active" && (s.OwnerUserId == ownerId || s.Visibility == "public" || s.Origin == "decatron")))
                .Select(s => s.Id).ToHashSet();
        }

        /// <summary>«En cuántos tableros está»: cuentas distintas que lo tienen en algún botón.</summary>
        public static async Task RecountAddsAsync(DecatronDbContext db, ICollection<long> soundIds)
        {
            if (soundIds.Count == 0) return;
            var uses = db.SoundBoardButtonMedia.Select(m => new { m.ButtonId, m.SoundId })
                .Concat(db.SoundBoardButtonEffects.Select(e => new { e.ButtonId, e.SoundId }));
            var counts = await (from m in uses
                                join b in db.SoundBoardButtons on m.ButtonId equals b.Id
                                where soundIds.Contains(m.SoundId)
                                select new { m.SoundId, b.ChannelOwnerId }).Distinct()
                .GroupBy(x => x.SoundId).Select(g => new { g.Key, N = g.Count() }).ToListAsync();
            foreach (var s in await db.SoundLibrarySounds.Where(s => soundIds.Contains(s.Id)).ToListAsync())
                s.AddsCount = counts.FirstOrDefault(c => c.Key == s.Id)?.N ?? 0;
            await db.SaveChangesAsync();
        }

        // ── Perfiles ──

        public static async Task<(SoundBoard? Board, string? Error)> CreateProfileAsync(DecatronDbContext db, long ownerId, string? name, BoardLimits limits, DateTime now)
        {
            var clean = SoundBoardRules.CleanProfileName(name);
            if (clean.Length == 0) return (null, "name_required");
            var count = await db.SoundBoards.CountAsync(b => b.ChannelOwnerId == ownerId);
            if (!SoundBoardRules.CanAddProfile(count, limits.Profiles)) return (null, "profile_limit");
            var board = new SoundBoard { ChannelOwnerId = ownerId, Name = clean, SortOrder = (short)Math.Min(count, short.MaxValue), CreatedAt = now, UpdatedAt = now };
            db.SoundBoards.Add(board);
            await db.SaveChangesAsync();
            var channel = await db.SoundBoardChannels.FirstOrDefaultAsync(c => c.ChannelOwnerId == ownerId);
            if (channel != null && channel.ActiveBoardId == null) { channel.ActiveBoardId = board.Id; await db.SaveChangesAsync(); }
            return (board, null);
        }

        public static async Task<string?> RenameProfileAsync(DecatronDbContext db, long ownerId, long boardId, string? name, DateTime now)
        {
            var clean = SoundBoardRules.CleanProfileName(name);
            if (clean.Length == 0) return "name_required";
            var board = await db.SoundBoards.FirstOrDefaultAsync(b => b.Id == boardId && b.ChannelOwnerId == ownerId);
            if (board == null) return "not_found";
            board.Name = clean; board.UpdatedAt = now;
            await db.SaveChangesAsync();
            return null;
        }

        /// <summary>Borra un perfil (con sus botones). No se puede borrar el último; si era el activo, pasa a activo el primero que quede.</summary>
        public static async Task<string?> DeleteProfileAsync(DecatronDbContext db, long ownerId, long boardId)
        {
            var boards = await db.SoundBoards.Where(b => b.ChannelOwnerId == ownerId).OrderBy(b => b.SortOrder).ThenBy(b => b.Id).ToListAsync();
            var board = boards.FirstOrDefault(b => b.Id == boardId);
            if (board == null) return "not_found";
            if (boards.Count == 1) return "last_profile";
            var soundIds = await (from m in db.SoundBoardButtonMedia join b in db.SoundBoardButtons on m.ButtonId equals b.Id
                                  where b.BoardId == boardId select m.SoundId)
                .Union(from e in db.SoundBoardButtonEffects join b in db.SoundBoardButtons on e.ButtonId equals b.Id
                       where b.BoardId == boardId select e.SoundId).ToListAsync();
            var channel = await db.SoundBoardChannels.FirstOrDefaultAsync(c => c.ChannelOwnerId == ownerId);
            if (channel != null && channel.ActiveBoardId == boardId) channel.ActiveBoardId = boards.First(b => b.Id != boardId).Id;
            db.SoundBoards.Remove(board); // botones, archivos y recompensas caen en cascada
            await db.SaveChangesAsync();
            await RecountAddsAsync(db, soundIds);
            return null;
        }

        public static async Task<string?> ActivateProfileAsync(DecatronDbContext db, long ownerId, long boardId, DateTime now)
        {
            if (!await db.SoundBoards.AnyAsync(b => b.Id == boardId && b.ChannelOwnerId == ownerId)) return "not_found";
            var channel = await db.SoundBoardChannels.FirstOrDefaultAsync(c => c.ChannelOwnerId == ownerId);
            if (channel == null) return "not_found";
            channel.ActiveBoardId = boardId; channel.UpdatedAt = now;
            await db.SaveChangesAsync();
            return null;
        }

        // ── Botones ──

        /// <summary>
        /// Crea (buttonId null) o edita un botón. Revisa: tope de encendidos del perfil, palabra de !sonido sin repetir en el perfil,
        /// archivos que la cuenta puede usar y recompensas sin repetir en el perfil. Reemplaza archivos y recompensas por los enviados
        /// (si la lista viene null, no se tocan).
        /// </summary>
        public static async Task<ButtonResult> SaveButtonAsync(DecatronDbContext db, long ownerId, long boardId, long? buttonId, ButtonInput input, BoardLimits limits, DateTime now)
        {
            if (SoundBoardRules.ButtonBlock(input) is string block) return ButtonResult.Fail(block);
            if (!await db.SoundBoards.AnyAsync(b => b.Id == boardId && b.ChannelOwnerId == ownerId)) return ButtonResult.Fail("not_found");

            if (!string.IsNullOrEmpty(input.Thumbnail) && (!input.Thumbnail.StartsWith(SoundButtonImage.Folder(ownerId), StringComparison.Ordinal) || input.Thumbnail.Contains("..") || input.Thumbnail.Length > 300))
                return ButtonResult.Fail("bad_thumbnail");

            SoundBoardButton? button = null;
            if (buttonId != null)
            {
                button = await db.SoundBoardButtons.FirstOrDefaultAsync(b => b.Id == buttonId && b.ChannelOwnerId == ownerId && b.BoardId == boardId);
                if (button == null) return ButtonResult.Fail("not_found");
            }

            if (input.Enabled && (button == null || !button.Enabled))
            {
                var enabled = await db.SoundBoardButtons.CountAsync(b => b.BoardId == boardId && b.Enabled);
                if (!SoundBoardRules.CanEnableAnother(enabled, limits.ButtonsPerProfile)) return ButtonResult.Fail("button_limit");
            }
            if (button == null && await db.SoundBoardButtons.CountAsync(b => b.BoardId == boardId) >= SoundBoardRules.ButtonsPerProfileHardMax)
                return ButtonResult.Fail("button_limit");

            var command = SoundBoardRules.CleanCommand(input.Command);
            if (command != null && await db.SoundBoardButtons.AnyAsync(b => b.BoardId == boardId && b.Command == command && b.Id != (buttonId ?? 0)))
                return ButtonResult.Fail("command_taken");

            var currentMedia = button == null ? new List<SoundBoardButtonMedia>()
                : await db.SoundBoardButtonMedia.Where(m => m.ButtonId == button.Id).ToListAsync();
            if (input.Media != null)
            {
                var ids = input.Media.Select(m => m.SoundId).ToList();
                var usable = await UsableSoundIdsAsync(db, ownerId, ids, currentMedia.Select(m => m.SoundId).ToList());
                if (ids.Any(id => !usable.Contains(id))) return ButtonResult.Fail("sound_not_available");
            }
            var currentEffect = button == null ? null : await db.SoundBoardButtonEffects.FirstOrDefaultAsync(e => e.ButtonId == button.Id);
            if (input.Effect is { SoundId: > 0 } fx)
            {
                var keep = currentEffect == null ? new List<long>() : new List<long> { currentEffect.SoundId };
                if ((await UsableSoundIdsAsync(db, ownerId, new[] { fx.SoundId }, keep)).Count == 0) return ButtonResult.Fail("sound_not_available");
                if (await db.SoundLibrarySounds.AnyAsync(s => s.Id == fx.SoundId && s.MediaType == "sound")) return ButtonResult.Fail("effect_not_visual");
            }
            if (input.Rewards != null)
            {
                foreach (var r in input.Rewards)
                {
                    var taken = await db.SoundBoardButtonRewards.AnyAsync(x => x.ChannelOwnerId == ownerId && x.BoardId == boardId
                        && x.Platform == r.Platform && x.RewardId == r.RewardId && x.ButtonId != (buttonId ?? 0));
                    if (taken) return ButtonResult.Fail("reward_taken");
                }
            }

            // F7.6 — Con Bits no puede ser gratis en la extensión, ni música, ni varios archivos al azar (reglas de Twitch)
            var bits = input.BitsAmount is int wanted ? (wanted == 0 ? null : wanted) : button?.BitsAmount;
            if (bits is int price)
            {
                if (input.ExtensionFree ?? button?.ExtensionFree ?? false) return ButtonResult.Fail("bits_and_free");
                var mediaIds = input.Media?.Select(m => m.SoundId).ToList() ?? currentMedia.Select(m => m.SoundId).ToList();
                var categories = await db.SoundLibrarySounds.Where(s => mediaIds.Contains(s.Id)).Select(s => s.Category).ToListAsync();
                if (SoundBitsRules.Block(price, categories) is string bitsBlock) return ButtonResult.Fail(bitsBlock);
                // F10: la música del efecto cuenta igual que la del botón
                var (effectId, effectSounds) = input.Effect is ButtonEffectInput ie ? (ie.SoundId, ie.WithSound) : (currentEffect?.SoundId ?? 0, currentEffect?.WithSound == true);
                if (effectSounds && await db.SoundLibrarySounds.AnyAsync(s => s.Id == effectId && s.Category == "music")) return ButtonResult.Fail("bits_music");
            }

            if (button == null)
            {
                var order = await db.SoundBoardButtons.Where(b => b.BoardId == boardId).Select(b => (int?)b.SortOrder).MaxAsync() ?? -1;
                button = new SoundBoardButton { ChannelOwnerId = ownerId, BoardId = boardId, SortOrder = order + 1, CreatedAt = now };
                db.SoundBoardButtons.Add(button);
            }
            button.Name = SoundLibraryRules.CleanName(input.Name);
            button.Enabled = input.Enabled;
            button.AllowedRole = input.AllowedRole ?? "everyone";
            button.Command = command;
            button.CommandEnabled = input.CommandEnabled;
            if (input.ExtensionFree is bool free) button.ExtensionFree = free;
            button.TipMin = input.TipMin;
            button.BitsAmount = bits;
            button.CooldownS = input.CooldownS;
            button.UserCooldownS = input.UserCooldownS;
            button.PerStreamLimit = input.PerStreamLimit;
            button.Volume = input.Volume is int v ? (short)v : null;
            if (input.Settings is JsonElement s) button.Settings = s.GetRawText();
            if (input.Thumbnail != null) button.ThumbnailPath = input.Thumbnail.Length == 0 ? null : input.Thumbnail;
            button.UpdatedAt = now;
            await db.SaveChangesAsync();

            var touched = currentMedia.Select(m => m.SoundId).ToHashSet();
            if (input.Media != null)
            {
                db.SoundBoardButtonMedia.RemoveRange(currentMedia);
                short i = 0;
                foreach (var m in input.Media)
                {
                    db.SoundBoardButtonMedia.Add(new SoundBoardButtonMedia { ButtonId = button.Id, SoundId = m.SoundId, Volume = (short)m.Volume, SortOrder = i++ });
                    touched.Add(m.SoundId);
                }
            }
            if (input.Effect is ButtonEffectInput effect)
            {
                if (currentEffect != null) touched.Add(currentEffect.SoundId);
                if (effect.SoundId == 0) { if (currentEffect != null) db.SoundBoardButtonEffects.Remove(currentEffect); }
                else
                {
                    if (currentEffect == null) db.SoundBoardButtonEffects.Add(currentEffect = new SoundBoardButtonEffect { ButtonId = button.Id });
                    currentEffect.SoundId = effect.SoundId; currentEffect.WithSound = effect.WithSound; currentEffect.Volume = (short)effect.Volume;
                    currentEffect.Layer = effect.Layer ?? "behind"; currentEffect.Fit = effect.Fit ?? "cover";
                    touched.Add(effect.SoundId);
                }
            }
            if (input.Rewards != null)
            {
                db.SoundBoardButtonRewards.RemoveRange(await db.SoundBoardButtonRewards.Where(r => r.ButtonId == button.Id).ToListAsync());
                foreach (var r in input.Rewards)
                    db.SoundBoardButtonRewards.Add(new SoundBoardButtonReward
                    {
                        ChannelOwnerId = ownerId, ButtonId = button.Id, BoardId = boardId, Platform = r.Platform, RewardId = r.RewardId.Trim(),
                        RewardTitle = (r.RewardTitle ?? "").Trim() is { Length: > 100 } t ? t[..100] : (r.RewardTitle ?? "").Trim(),
                    });
            }
            await db.SaveChangesAsync();
            if (input.Media != null || input.Effect != null) await RecountAddsAsync(db, touched);
            return new ButtonResult(button, null);
        }

        public static async Task<string?> DeleteButtonAsync(DecatronDbContext db, long ownerId, long buttonId)
        {
            var button = await db.SoundBoardButtons.FirstOrDefaultAsync(b => b.Id == buttonId && b.ChannelOwnerId == ownerId);
            if (button == null) return "not_found";
            var soundIds = await db.SoundBoardButtonMedia.Where(m => m.ButtonId == buttonId).Select(m => m.SoundId)
                .Union(db.SoundBoardButtonEffects.Where(e => e.ButtonId == buttonId).Select(e => e.SoundId)).ToListAsync();
            db.SoundBoardButtons.Remove(button);
            await db.SaveChangesAsync();
            await RecountAddsAsync(db, soundIds);
            return null;
        }

        /// <summary>
        /// Duplica un botón en el mismo perfil o en otro. Copia configuración y archivos; la palabra de !sonido solo si está libre en
        /// el destino; las recompensas no se copian (una recompensa dispara un solo botón por perfil). La copia nace apagada si el
        /// destino está en el tope.
        /// </summary>
        public static async Task<ButtonResult> DuplicateButtonAsync(DecatronDbContext db, long ownerId, long buttonId, long targetBoardId, BoardLimits limits, DateTime now)
        {
            var src = await db.SoundBoardButtons.AsNoTracking().FirstOrDefaultAsync(b => b.Id == buttonId && b.ChannelOwnerId == ownerId);
            if (src == null || !await db.SoundBoards.AnyAsync(b => b.Id == targetBoardId && b.ChannelOwnerId == ownerId)) return ButtonResult.Fail("not_found");
            if (await db.SoundBoardButtons.CountAsync(b => b.BoardId == targetBoardId) >= SoundBoardRules.ButtonsPerProfileHardMax) return ButtonResult.Fail("button_limit");
            var enabled = await db.SoundBoardButtons.CountAsync(b => b.BoardId == targetBoardId && b.Enabled);
            var commandFree = src.Command != null && !await db.SoundBoardButtons.AnyAsync(b => b.BoardId == targetBoardId && b.Command == src.Command);
            var order = await db.SoundBoardButtons.Where(b => b.BoardId == targetBoardId).Select(b => (int?)b.SortOrder).MaxAsync() ?? -1;
            var copy = new SoundBoardButton
            {
                ChannelOwnerId = ownerId, BoardId = targetBoardId, Name = src.Name,
                Enabled = src.Enabled && SoundBoardRules.CanEnableAnother(enabled, limits.ButtonsPerProfile),
                SortOrder = order + 1, AllowedRole = src.AllowedRole, Command = commandFree ? src.Command : null, CommandEnabled = src.CommandEnabled, ExtensionFree = src.ExtensionFree,
                TipMin = src.TipMin, BitsAmount = src.BitsAmount, CooldownS = src.CooldownS, UserCooldownS = src.UserCooldownS,
                PerStreamLimit = src.PerStreamLimit, Volume = src.Volume, Settings = src.Settings, ThumbnailPath = src.ThumbnailPath,
                CreatedAt = now, UpdatedAt = now,
            };
            db.SoundBoardButtons.Add(copy);
            await db.SaveChangesAsync();
            var media = await db.SoundBoardButtonMedia.AsNoTracking().Where(m => m.ButtonId == buttonId).ToListAsync();
            foreach (var m in media)
                db.SoundBoardButtonMedia.Add(new SoundBoardButtonMedia { ButtonId = copy.Id, SoundId = m.SoundId, Volume = m.Volume, SortOrder = m.SortOrder });
            var effect = await db.SoundBoardButtonEffects.AsNoTracking().FirstOrDefaultAsync(e => e.ButtonId == buttonId);
            if (effect != null)
                db.SoundBoardButtonEffects.Add(new SoundBoardButtonEffect { ButtonId = copy.Id, SoundId = effect.SoundId, WithSound = effect.WithSound, Volume = effect.Volume, Layer = effect.Layer, Fit = effect.Fit });
            await db.SaveChangesAsync();
            await RecountAddsAsync(db, media.Select(m => m.SoundId).Concat(effect == null ? [] : [effect.SoundId]).ToList());
            return new ButtonResult(copy, null);
        }

        /// <summary>Ordena los botones del perfil según la lista (los que no vienen quedan al final, en su orden).</summary>
        public static async Task<string?> ReorderAsync(DecatronDbContext db, long ownerId, long boardId, IList<long> ids, DateTime now)
        {
            var buttons = await db.SoundBoardButtons.Where(b => b.BoardId == boardId && b.ChannelOwnerId == ownerId).ToListAsync();
            if (buttons.Count == 0 && !await db.SoundBoards.AnyAsync(b => b.Id == boardId && b.ChannelOwnerId == ownerId)) return "not_found";
            var pos = ids.Select((id, i) => (id, i)).GroupBy(x => x.id).ToDictionary(g => g.Key, g => g.First().i);
            var ordered = buttons.OrderBy(b => pos.TryGetValue(b.Id, out var p) ? p : int.MaxValue).ThenBy(b => b.SortOrder).ThenBy(b => b.Id).ToList();
            for (var i = 0; i < ordered.Count; i++) { if (ordered[i].SortOrder != i) { ordered[i].SortOrder = i; ordered[i].UpdatedAt = now; } }
            await db.SaveChangesAsync();
            return null;
        }

        /// <summary>
        /// «Agregar» desde la biblioteca a uno o varios perfiles a la vez: un botón nuevo por perfil con ese sonido, nombre del sonido
        /// y los enfriamientos por defecto de un botón nuevo (30 s y 120 s). Devuelve el resultado por perfil.
        /// </summary>
        public static async Task<Dictionary<long, string>> AddSoundToProfilesAsync(DecatronDbContext db, long ownerId, long soundId, IList<long> boardIds, BoardLimits limits, DateTime now)
        {
            var result = new Dictionary<long, string>();
            var sound = await db.SoundLibrarySounds.AsNoTracking().FirstOrDefaultAsync(s => s.Id == soundId);
            // Rol y esperas de un botón nuevo: los valores del comando del chat de la cuenta (decisión F4.2).
            var settings = await db.SoundBoardChannels.AsNoTracking().Where(c => c.ChannelOwnerId == ownerId).Select(c => c.Settings).FirstOrDefaultAsync();
            var d = BoardCommandSettings.Parse(settings);
            foreach (var boardId in boardIds.Distinct())
            {
                if (sound == null) { result[boardId] = "not_found"; continue; }
                var r = await SaveButtonAsync(db, ownerId, boardId, null, new ButtonInput(sound.Name, true, d.Role, null, true, null, d.SoundCooldownS, d.UserCooldownS, null, null, null,
                    new List<ButtonMediaInput> { new(soundId, SoundBoardRules.DefaultMediaVolume) }, null), limits, now);
                result[boardId] = r.Error ?? "ok";
            }
            return result;
        }

        // ── Explorar ──

        /// <summary>
        /// Consulta de Explorar: públicos activos, +18 oculto salvo que la cuenta lo active, filtros (texto en nombre o etiqueta,
        /// categoría, ánimo, tipo, duración) y orden: trending (usos desde <paramref name="trendingSince"/>), popular, new.
        /// Devuelve la consulta filtrada (para contar) y la ordenada.
        /// </summary>
        public static (IQueryable<SoundLibrarySound> Filtered, IQueryable<SoundLibrarySound> Ordered) ExploreQuery(DecatronDbContext db, ExploreFilter f, bool showAdult, DateTime trendingSince)
        {
            var query = db.SoundLibrarySounds.AsNoTracking().Include(s => s.MediaFile).Where(s => s.Visibility == "public" && s.Status == "active");
            if (!showAdult) query = query.Where(s => !s.Adult);
            if (!string.IsNullOrWhiteSpace(f.Category)) query = query.Where(s => s.Category == f.Category);
            if (!string.IsNullOrWhiteSpace(f.Type)) query = query.Where(s => s.MediaType == f.Type);
            if (!string.IsNullOrWhiteSpace(f.Mood))
            {
                var m = JsonSerializer.Serialize(new[] { f.Mood.Trim().ToLowerInvariant() });
                query = query.Where(s => EF.Functions.JsonContains(s.Moods, m));
            }
            query = f.Duration switch
            {
                "short" => query.Where(s => s.DurationMs != null && s.DurationMs < 2_000),
                "medium" => query.Where(s => s.DurationMs != null && s.DurationMs >= 2_000 && s.DurationMs <= 7_000),
                "long" => query.Where(s => s.DurationMs != null && s.DurationMs > 7_000),
                _ => query,
            };
            if (!string.IsNullOrWhiteSpace(f.Q))
            {
                var term = f.Q.Trim().ToLowerInvariant();
                if (term.Length > 60) term = term[..60];
                var like = "%" + term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
                var tag = JsonSerializer.Serialize(new[] { term });
                query = query.Where(s => EF.Functions.ILike(s.Name, like) || EF.Functions.JsonContains(s.Tags, tag));
            }
            var recent = db.SoundBoardPlays.Where(p => p.CreatedAt >= trendingSince && p.Status == "played");
            var subs = RolePlays(recent, "sub", f.RoleMode);
            var followers = RolePlays(recent, "follower", f.RoleMode);
            IQueryable<SoundLibrarySound> ordered = f.Sort switch
            {
                "popular" => query.OrderByDescending(s => s.PlaysCount).ThenByDescending(s => s.AddsCount).ThenByDescending(s => s.Id),
                "new" => query.OrderByDescending(s => s.PublishedAt).ThenByDescending(s => s.Id),
                "subs" => query.OrderByDescending(s => subs.Count(p => p.SoundId == s.Id)).ThenByDescending(s => recent.Count(p => p.SoundId == s.Id)).ThenByDescending(s => s.Id),
                "followers" => query.OrderByDescending(s => followers.Count(p => p.SoundId == s.Id)).ThenByDescending(s => recent.Count(p => p.SoundId == s.Id)).ThenByDescending(s => s.Id),
                _ => query.OrderByDescending(s => recent.Count(p => p.SoundId == s.Id)).ThenByDescending(s => s.PlaysCount).ThenByDescending(s => s.Id),
            };
            return (query, ordered);
        }

        /// <summary>
        /// F4.5b — Usos que cuentan para «Populares entre suscriptores» (<paramref name="role"/> = sub) o «entre seguidores» (follower).
        /// and_up: ese rol o cualquiera de arriba (aunque no se sepa si tenía uno más alto: igual cumple). only: exactamente ese rol y seguro.
        /// </summary>
        public static IQueryable<SoundBoardPlay> RolePlays(IQueryable<SoundBoardPlay> plays, string role, string roleMode)
        {
            if (roleMode == BoardExploreSettings.Only) return plays.Where(p => p.ViewerRole == role && p.ViewerRoleExact == true);
            var set = role == "sub" ? Decatron.Services.ViewerRoles.ViewerRoleRules.SubOrAbove : Decatron.Services.ViewerRoles.ViewerRoleRules.FollowerOrAbove;
            return plays.Where(p => p.ViewerRole != null && set.Contains(p.ViewerRole));
        }

        // ── Favoritos ──

        public static async Task<string?> SetFavoriteAsync(DecatronDbContext db, long ownerId, long soundId, bool favorite, DateTime now)
        {
            var usable = await UsableSoundIdsAsync(db, ownerId, new[] { soundId }, Array.Empty<long>());
            var existing = await db.SoundLibraryFavorites.FirstOrDefaultAsync(f => f.UserId == ownerId && f.SoundId == soundId);
            if (favorite)
            {
                if (!usable.Contains(soundId)) return "not_found";
                if (existing == null) db.SoundLibraryFavorites.Add(new SoundLibraryFavorite { UserId = ownerId, SoundId = soundId, CreatedAt = now });
            }
            else if (existing != null) db.SoundLibraryFavorites.Remove(existing);
            await db.SaveChangesAsync();
            var sound = await db.SoundLibrarySounds.FirstOrDefaultAsync(s => s.Id == soundId);
            if (sound != null)
            {
                sound.FavoritesCount = await db.SoundLibraryFavorites.CountAsync(f => f.SoundId == soundId);
                await db.SaveChangesAsync();
            }
            return null;
        }
    }
}
