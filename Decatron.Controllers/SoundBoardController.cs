using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Tasks;
using Decatron.Attributes;
using Decatron.Core.Helpers;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.Accounts;
using Decatron.Services.SoundLibrary;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Caching.Memory;

namespace Decatron.Controllers
{
    /// <summary>
    /// Biblioteca de sonidos F3.2 — API del panel: explorar la biblioteca, favoritos, perfiles y botones del tablero, actividad.
    /// Todo responde not_enabled mientras la cuenta tenga el interruptor apagado. Durante F3 el tablero no suena: los canjes siguen
    /// saliendo del Sound Alerts de hoy hasta F4. Plan: .dev/plans/biblioteca-sonidos/PLAN.md §«Plan de F3».
    /// </summary>
    [ApiController]
    [Authorize]
    [Route("api/sound-library")]
    [Decatron.Core.Interfaces.RequiresModule("module.ov_sound_alerts")]
    [RequirePermission("moderation")]
    public class SoundBoardController : ControllerBase, Microsoft.AspNetCore.Mvc.Filters.IAsyncActionFilter
    {
        /// <summary>F8.3 — Todo cambio del tablero avisa a los overlays de OBS: el tablero en pantalla se actualiza solo.</summary>
        async Task Microsoft.AspNetCore.Mvc.Filters.IAsyncActionFilter.OnActionExecutionAsync(Microsoft.AspNetCore.Mvc.Filters.ActionExecutingContext context, Microsoft.AspNetCore.Mvc.Filters.ActionExecutionDelegate next)
        {
            var done = await next();
            if (done.Exception != null || done.Result is not OkObjectResult || !SoundOverlayService.ChangesBoard(Request.Method, Request.Path.Value)) return;
            try { if (await EnabledOwnerAsync() is long ownerId) await NotifyOverlaysAsync(ownerId); }
            catch (Exception ex) { HttpContext.RequestServices.GetRequiredService<ILogger<SoundBoardController>>().LogWarning(ex, "[SoundBoard] No se pudo avisar a los overlays del cambio del tablero"); }
        }

        private async Task NotifyOverlaysAsync(long ownerId)
        {
            var hub = HttpContext.RequestServices.GetRequiredService<Microsoft.AspNetCore.SignalR.IHubContext<Decatron.Hubs.OverlayHub>>();
            if (await _accounts.ResolveByUserIdAsync(ownerId) is { } account)
                await hub.Clients.Group($"overlay_{account.OverlayKey}").SendCoreAsync(SoundOverlayService.ChangedEvent, Array.Empty<object>());
        }

        private const int PageSize = 24;
        private readonly DecatronDbContext _db;
        private readonly AccountChannelResolver _accounts;
        private readonly Decatron.Services.CommandService _commands;

        private readonly SoundPublicPageService _pages;

        public SoundBoardController(DecatronDbContext db, AccountChannelResolver accounts, Decatron.Services.CommandService commands, SoundPublicPageService pages)
        {
            _db = db; _accounts = accounts; _commands = commands; _pages = pages;
        }

        /// <summary>
        /// F4.2 — Comandos del tablero que chocan con uno que ya existe (gana el existente y el del tablero no responde): del bot o de
        /// un módulo («bot»), propio del canal («custom») o con el comando general del tablero («board»).
        /// </summary>
        private async Task<List<object>> CommandConflictsAsync(long[] memberIds, BoardCommandSettings cmd, IEnumerable<SoundBoardButton> buttons)
        {
            var custom = (await _db.CustomCommands.AsNoTracking().Where(c => memberIds.Contains(c.UserId) && c.IsActive).Select(c => c.CommandName).ToListAsync())
                .Select(c => c.Trim().TrimStart('!').ToLowerInvariant()).ToHashSet();
            var general = new HashSet<string>(cmd.Aliases.Append(cmd.Name).Append(cmd.ListCommand));
            string? With(string word) => _commands.IsReservedCommandName("!" + word) ? "bot" : custom.Contains(word) ? "custom" : null;

            var result = new List<object>();
            foreach (var w in general)
                if (With(w) is string with) result.Add(new { command = w, with, buttonId = (long?)null });
            foreach (var b in buttons.Where(b => b.Command != null))
            {
                var with = general.Contains(b.Command!) ? "board" : With(b.Command!);
                if (with != null) result.Add(new { command = b.Command, with, buttonId = (long?)b.Id });
            }
            return result;
        }

        private long SessionChannelId()
        {
            var sessionChannelId = HttpContext.Session.GetString("ActiveChannelId");
            if (!string.IsNullOrEmpty(sessionChannelId) && long.TryParse(sessionChannelId, out var sessionId)) return sessionId;
            if (long.TryParse(User.FindFirst("ChannelOwnerId")?.Value, out var claimId)) return claimId;
            return long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var n) ? n : 0;
        }

        private async Task<(long OwnerId, long[] MemberIds)> OwnerAsync()
        {
            var row = SessionChannelId();
            var account = await _accounts.ResolveByUserIdAsync(row);
            var owner = account?.Principal.UserId ?? row;
            var members = account?.Members.Select(m => m.UserId).Distinct().ToArray() ?? new[] { row };
            return (owner, members);
        }

        private IActionResult NotEnabled() => NotFound(new { success = false, error = "not_enabled" });
        private IActionResult Fail(string error) => error == "not_found"
            ? NotFound(new { success = false, error })
            : BadRequest(new { success = false, error });

        private async Task<long?> EnabledOwnerAsync()
        {
            var (ownerId, _) = await OwnerAsync();
            return await SoundLibraryStore.IsEnabledAsync(_db, ownerId) ? ownerId : null;
        }

        private static string[] Json(string raw) => JsonSerializer.Deserialize<string[]>(raw) ?? Array.Empty<string>();

        private static string? FileUrl(SoundLibrarySound s)
            => s.MediaFile != null ? MediaPathHelpers.ToPublicPath(s.MediaFile.FilePath)
             : s.FilePath != null ? MediaPathHelpers.ToPublicPath(s.FilePath) : null;

        private static object SoundDto(SoundLibrarySound s, IReadOnlyDictionary<long, string> authors, ISet<long> favorites, long ownerId) => new
        {
            id = s.Id,
            name = s.Name,
            origin = s.Origin,
            mine = s.OwnerUserId == ownerId,
            author = s.Origin == "decatron" ? "Decatron" : s.OwnerUserId is long a && authors.TryGetValue(a, out var n) ? n : null,
            mediaType = s.MediaType,
            category = s.Category,
            moods = Json(s.Moods),
            tags = Json(s.Tags),
            adult = s.Adult,
            visibility = s.Visibility,
            status = s.Status,
            durationMs = s.DurationMs,
            duration = SoundBoardRules.DurationBucket(s.DurationMs),
            sizeBytes = s.SizeBytes,
            playsCount = s.PlaysCount,
            addsCount = s.AddsCount,
            favoritesCount = s.FavoritesCount,
            featured = s.Featured,
            publishedAt = s.PublishedAt,
            favorite = favorites.Contains(s.Id),
            fileUrl = FileUrl(s),
        };

        private async Task<List<object>> SoundsDtoAsync(List<SoundLibrarySound> sounds, long ownerId)
        {
            var ownerIds = sounds.Where(s => s.OwnerUserId != null).Select(s => s.OwnerUserId!.Value).Distinct().ToList();
            var authors = await _db.Users.AsNoTracking().Where(u => ownerIds.Contains(u.Id))
                .Select(u => new { u.Id, Name = u.DisplayName ?? u.Login }).ToDictionaryAsync(u => u.Id, u => u.Name ?? "");
            var ids = sounds.Select(s => s.Id).ToList();
            var favs = (await _db.SoundLibraryFavorites.AsNoTracking().Where(f => f.UserId == ownerId && ids.Contains(f.SoundId))
                .Select(f => f.SoundId).ToListAsync()).ToHashSet();
            return sounds.Select(s => SoundDto(s, authors, favs, ownerId)).ToList();
        }

        private async Task<bool> ShowAdultAsync(long ownerId)
        {
            var raw = await _db.SoundBoardChannels.AsNoTracking().Where(c => c.ChannelOwnerId == ownerId).Select(c => c.Settings).FirstOrDefaultAsync();
            try { return raw != null && JsonDocument.Parse(raw).RootElement.TryGetProperty("showAdult", out var v) && v.ValueKind == JsonValueKind.True; }
            catch (JsonException) { return false; }
        }

        // ── Biblioteca ──

        /// <summary>Categorías y ánimos con su nombre en español e inglés.</summary>
        [HttpGet("catalog")]
        public async Task<IActionResult> Catalog()
        {
            if (await EnabledOwnerAsync() == null) return NotEnabled();
            var tags = await _db.SoundLibraryTags.AsNoTracking().Where(t => t.Active).OrderBy(t => t.SortOrder).ThenBy(t => t.Slug)
                .Select(t => new { t.Kind, slug = t.Slug, nameEs = t.NameEs, nameEn = t.NameEn }).ToListAsync();
            return Ok(new
            {
                success = true,
                categories = tags.Where(t => t.Kind == "category").Select(t => new { t.slug, t.nameEs, t.nameEn }),
                moods = tags.Where(t => t.Kind == "mood").Select(t => new { t.slug, t.nameEs, t.nameEn }),
            });
        }

        /// <summary>
        /// Explorar: sonidos públicos activos (de Decatron y de streamers). Filtros: texto (nombre o etiqueta), categoría, ánimo, tipo,
        /// duración (short/medium/long). Orden: trending (usos de los últimos 7 días), popular (usos totales), new. El +18 se oculta
        /// salvo que la cuenta lo haya activado. Devuelve también destacados y palabras en tendencia (en la primera página).
        /// </summary>
        [HttpGet("explore")]
        public async Task<IActionResult> Explore([FromQuery] string? q, [FromQuery] string? category, [FromQuery] string? mood,
            [FromQuery] string? type, [FromQuery] string? duration, [FromQuery] string? sort, [FromQuery] int page = 1)
        {
            var ownerId = await EnabledOwnerAsync();
            if (ownerId == null) return NotEnabled();
            page = Math.Clamp(page, 1, 500);

            var since = DateTime.UtcNow.AddDays(-7);
            var recent = _db.SoundBoardPlays.Where(p => p.CreatedAt >= since && p.Status == "played");
            var settingsJson = await _db.SoundBoardChannels.AsNoTracking().Where(c => c.ChannelOwnerId == ownerId).Select(c => c.Settings).FirstOrDefaultAsync();
            var roleMode = BoardExploreSettings.Parse(settingsJson).RoleMode;
            var (query, ordered) = SoundBoardStore.ExploreQuery(_db, new ExploreFilter(q, category, mood, type, duration, sort, roleMode),
                await ShowAdultAsync(ownerId.Value), since);
            var total = await query.CountAsync();
            var sounds = await ordered.Skip((page - 1) * PageSize).Take(PageSize).ToListAsync();

            // F4.5b — usos de la semana por rol de cada sonido de la página (el panel ordena con esto «Populares entre suscriptores / seguidores»)
            var pageIds = sounds.Select(s => s.Id).ToList();
            var subCounts = await SoundBoardStore.RolePlays(recent, "sub", roleMode).Where(p => p.SoundId != null && pageIds.Contains(p.SoundId.Value))
                .GroupBy(p => p.SoundId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
            var followerCounts = await SoundBoardStore.RolePlays(recent, "follower", roleMode).Where(p => p.SoundId != null && pageIds.Contains(p.SoundId.Value))
                .GroupBy(p => p.SoundId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
            var pageDtos = (await SoundsDtoAsync(sounds, ownerId.Value)).Zip(sounds, (dto, s) =>
            {
                var d = JsonSerializer.SerializeToNode(dto)!.AsObject();
                d["subPlays"] = subCounts.GetValueOrDefault(s.Id);
                d["followerPlays"] = followerCounts.GetValueOrDefault(s.Id);
                return (object)d;
            }).ToList();

            object? featured = null;
            string[]? trendingWords = null;
            if (page == 1)
            {
                var featuredRows = await _db.SoundLibrarySounds.AsNoTracking().Include(s => s.MediaFile)
                    .Where(s => s.Featured && s.Visibility == "public" && s.Status == "active" && !s.Adult)
                    .OrderByDescending(s => s.PlaysCount).Take(12).ToListAsync();
                featured = await SoundsDtoAsync(featuredRows, ownerId.Value);
                // Palabras en tendencia: etiquetas de los sonidos públicos más usados en la semana (o en total si todavía no hay usos).
                var top = await _db.SoundLibrarySounds.AsNoTracking().Where(s => s.Visibility == "public" && s.Status == "active" && !s.Adult)
                    .OrderByDescending(s => recent.Count(p => p.SoundId == s.Id)).ThenByDescending(s => s.PlaysCount).Take(50)
                    .Select(s => s.Tags).ToListAsync();
                trendingWords = top.SelectMany(Json).GroupBy(t => t).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Take(8).Select(g => g.Key).ToArray();
            }

            return Ok(new { success = true, total, page, pageSize = PageSize, sounds = pageDtos, featured, trendingWords, roleMode });
        }

        /// <summary>Favoritos de la cuenta (solo los que todavía se pueden usar).</summary>
        [HttpGet("favorites")]
        public async Task<IActionResult> Favorites()
        {
            var ownerId = await EnabledOwnerAsync();
            if (ownerId == null) return NotEnabled();
            var ids = await _db.SoundLibraryFavorites.AsNoTracking().Where(f => f.UserId == ownerId).OrderByDescending(f => f.CreatedAt).Select(f => f.SoundId).ToListAsync();
            var sounds = await _db.SoundLibrarySounds.AsNoTracking().Include(s => s.MediaFile)
                .Where(s => ids.Contains(s.Id) && s.Status != "removed" && (s.Visibility == "public" || s.OwnerUserId == ownerId || s.Origin == "decatron")).ToListAsync();
            sounds = sounds.OrderBy(s => ids.IndexOf(s.Id)).ToList();
            return Ok(new { success = true, sounds = await SoundsDtoAsync(sounds, ownerId.Value) });
        }

        public record FavoriteRequest(bool Favorite);

        [HttpPost("sounds/{id:long}/favorite")]
        public async Task<IActionResult> Favorite(long id, [FromBody] FavoriteRequest request)
        {
            var ownerId = await EnabledOwnerAsync();
            if (ownerId == null) return NotEnabled();
            var error = await SoundBoardStore.SetFavoriteAsync(_db, ownerId.Value, id, request.Favorite, DateTime.UtcNow);
            return error != null ? Fail(error) : Ok(new { success = true });
        }

        // ── Tablero ──

        /// <summary>
        /// Todo el tablero: ajustes de la cuenta, perfiles con sus botones (archivos con su sonido y recompensas), topes por plan,
        /// avisos («falta configurar algo») y si el tablero ya suena (en F3 siempre false: los canjes salen de lo de hoy).
        /// </summary>
        private async Task<object?> TipsInfoAsync(long ownerId)
        {
            var members = (await OwnerAsync()).MemberIds.ToList();
            var configs = await _db.TipsConfigs.AsNoTracking().Where(c => members.Contains(c.UserId) || c.UserId == ownerId).ToListAsync();
            var c = configs.FirstOrDefault(x => x.UserId == ownerId) ?? configs.FirstOrDefault();
            return c == null ? null : new { currency = c.Currency, enabled = c.IsEnabled, channel = c.ChannelName };
        }

        /// <summary>F6.1 — Enlace de la página pública, en el idioma del canal (el mismo que da !sonidos).</summary>
        private async Task<string?> PageUrlAsync(long ownerId)
        {
            var account = await _accounts.ResolveByUserIdAsync(ownerId);
            if (account == null) return null;
            var lang = await _db.Users.AsNoTracking().Where(u => u.Id == ownerId).Select(u => u.PreferredLanguage).FirstOrDefaultAsync();
            return await _pages.UrlAsync(account, SoundPublicPageRules.IsEnglish(lang));
        }

        [HttpGet("board")]
        public async Task<IActionResult> Board()
        {
            var ownerId = await EnabledOwnerAsync();
            if (ownerId == null) return NotEnabled();
            var channel = await _db.SoundBoardChannels.AsNoTracking().FirstAsync(c => c.ChannelOwnerId == ownerId);
            var boards = await _db.SoundBoards.AsNoTracking().Where(b => b.ChannelOwnerId == ownerId).OrderBy(b => b.SortOrder).ThenBy(b => b.Id).ToListAsync();
            var buttons = await _db.SoundBoardButtons.AsNoTracking().Where(b => b.ChannelOwnerId == ownerId).OrderBy(b => b.SortOrder).ThenBy(b => b.Id).ToListAsync();
            var buttonIds = buttons.Select(b => b.Id).ToList();
            var media = await _db.SoundBoardButtonMedia.AsNoTracking().Where(m => buttonIds.Contains(m.ButtonId)).OrderBy(m => m.SortOrder).ToListAsync();
            var rewards = await _db.SoundBoardButtonRewards.AsNoTracking().Where(r => r.ChannelOwnerId == ownerId).ToListAsync();
            var effects = await _db.SoundBoardButtonEffects.AsNoTracking().Where(e => buttonIds.Contains(e.ButtonId)).ToDictionaryAsync(e => e.ButtonId);
            var soundIds = media.Select(m => m.SoundId).Concat(effects.Values.Select(e => e.SoundId)).Distinct().ToList();
            var sounds = await _db.SoundLibrarySounds.AsNoTracking().Include(s => s.MediaFile).Where(s => soundIds.Contains(s.Id)).ToListAsync();
            var soundDtos = (await SoundsDtoAsync(sounds, ownerId.Value)).Zip(sounds, (dto, s) => (s.Id, dto)).ToDictionary(x => x.Id, x => x.dto);
            var limits = await SoundBoardStore.LimitsAsync(_db, ownerId.Value);

            object ButtonDto(SoundBoardButton b) => new
            {
                id = b.Id,
                boardId = b.BoardId,
                name = b.Name,
                enabled = b.Enabled,
                sortOrder = b.SortOrder,
                allowedRole = b.AllowedRole,
                command = b.Command,
                commandEnabled = b.CommandEnabled,
                extensionFree = b.ExtensionFree,
                tipMin = b.TipMin,
                bitsAmount = b.BitsAmount,
                cooldownS = b.CooldownS,
                userCooldownS = b.UserCooldownS,
                perStreamLimit = b.PerStreamLimit,
                volume = b.Volume,
                thumbnail = b.ThumbnailPath,
                settings = JsonDocument.Parse(string.IsNullOrWhiteSpace(b.Settings) ? "{}" : b.Settings).RootElement,
                fromRewardFileId = b.LegacyRewardFileId,
                media = media.Where(m => m.ButtonId == b.Id).Select(m => new { soundId = m.SoundId, volume = m.Volume, sound = soundDtos.GetValueOrDefault(m.SoundId) }),
                effect = effects.TryGetValue(b.Id, out var e) ? new { soundId = e.SoundId, withSound = e.WithSound, volume = e.Volume, layer = e.Layer, fit = e.Fit, sound = soundDtos.GetValueOrDefault(e.SoundId) } : null,
                rewards = rewards.Where(r => r.ButtonId == b.Id).Select(r => new { platform = r.Platform, rewardId = r.RewardId, rewardTitle = r.RewardTitle }),
            };

            var issues = new List<object>();
            if (!await SoundLibraryStore.TermsAcceptedAsync(_db, ownerId.Value)) issues.Add(new { code = "terms_required" });
            foreach (var b in buttons.Where(b => b.Enabled && !media.Any(m => m.ButtonId == b.Id)))
                issues.Add(new { code = "button_without_media", buttonId = b.Id, boardId = b.BoardId });
            foreach (var m in media.Select(m => (m.ButtonId, m.SoundId)).Concat(effects.Values.Select(e => (e.ButtonId, e.SoundId)))
                .Where(m => sounds.FirstOrDefault(s => s.Id == m.SoundId)?.Status == "removed"))
                issues.Add(new { code = "sound_removed", buttonId = m.ButtonId, soundId = m.SoundId });

            // La lista de recompensas de hoy (/soundalerts/channel-points-rewards) es de la plataforma de la sesión.
            var sessionRow = SessionChannelId();
            var sessionPlatform = await _db.Users.AsNoTracking().AnyAsync(u => u.Id == sessionRow && u.TwitchId != null && u.TwitchId != "") ? "twitch" : "kick";

            return Ok(new
            {
                success = true,
                sessionPlatform,
                // F4: el tablero suena (las recompensas salen del botón del perfil activo) en cuanto está armado.
                live = channel.MigratedAt != null,
                commandSettings = BoardCommandSettings.Parse(channel.Settings).ToJson(),
                chatMessage = BoardChatMessage.Parse(channel.Settings).ToJson(),
                commandConflicts = await CommandConflictsAsync((await OwnerAsync()).MemberIds, BoardCommandSettings.Parse(channel.Settings), buttons),
                triggerSettings = new
                {
                    rewardsUseLimits = BoardTriggerSettings.Parse(channel.Settings).RewardsUseLimits,
                    tipsUseLimits = BoardTriggerSettings.Parse(channel.Settings).TipsUseLimits,
                    rewardsWait = BoardTriggerSettings.Parse(channel.Settings).RewardsWait,
                    rewardsWaitMaxMin = BoardTriggerSettings.Parse(channel.Settings).RewardsWaitMaxMin,
                    rewardsPoints = BoardTriggerSettings.Parse(channel.Settings).RewardsPoints,
                },
                queueSettings = BoardQueueSettings.Parse(channel.Settings).ToJson(),
                exploreSettings = BoardExploreSettings.Parse(channel.Settings).ToJson(),
                queuePaused = channel.QueuePaused,
                pageSettings = BoardPageSettings.Parse(channel.Settings).ToJson(),
                extensionSettings = Decatron.Services.TwitchExtension.BoardExtensionSettings.Parse(channel.Settings).ToJson(),
                bitsPrices = SoundBitsRules.Prices,
                rankingSettings = BoardRankingSettings.Parse(channel.Settings).ToJson(),
                pageUrl = await PageUrlAsync(ownerId.Value),
                // F4.4: el mínimo de propina de cada botón va en la moneda del Tips del canal.
                tips = await TipsInfoAsync(ownerId.Value),
                activeBoardId = channel.ActiveBoardId,
                settings = JsonDocument.Parse(string.IsNullOrWhiteSpace(channel.Settings) ? "{}" : channel.Settings).RootElement,
                limits = new { buttonsPerProfile = limits.ButtonsPerProfile, profiles = limits.Profiles },
                profiles = boards.Select(b => new
                {
                    id = b.Id,
                    name = b.Name,
                    active = b.Id == channel.ActiveBoardId,
                    enabledButtons = buttons.Count(x => x.BoardId == b.Id && x.Enabled),
                    buttons = buttons.Where(x => x.BoardId == b.Id).Select(ButtonDto),
                }),
                issues,
            });
        }

        public record BoardCommandRequest(bool Enabled, string? Name, List<string>? Aliases, string? Role, int UserCooldownS, int SoundCooldownS, string? ListCommand);
        public record BoardSettingsRequest(bool? ShowAdult, bool? RewardsUseLimits = null, bool? TipsUseLimits = null, BoardCommandRequest? Command = null,
            string? QueueModerators = null, string? ExploreRoleMode = null, bool? PageEnabled = null, bool? PageShowAdult = null, BoardRankingRequest? Ranking = null, bool? ExtensionEnabled = null,
            bool? RewardsWait = null, int? RewardsWaitMaxMin = null, string? RewardsPoints = null, BoardChatRequest? Chat = null);
        public record BoardChatRequest(bool Enabled, string? Text);
        public record BoardRankingRequest(bool Enabled, List<string>? Periods, string? DefaultPeriod, bool Split, int Size, List<string>? Hidden, bool Tips, bool TipAmounts, bool CountOwn = false, bool CountBots = false);

        /// <summary>
        /// Ajustes de la cuenta: ver +18 en Explorar (F3) y si las recompensas y las propinas respetan los enfriamientos y el
        /// límite por directo de cada botón (F4; base: no, lo pagado suena siempre). Conserva el resto de las claves.
        /// </summary>
        [HttpPut("board/settings")]
        public async Task<IActionResult> BoardSettings([FromBody] BoardSettingsRequest request)
        {
            var ownerId = await EnabledOwnerAsync();
            if (ownerId == null) return NotEnabled();
            var channel = await _db.SoundBoardChannels.FirstAsync(c => c.ChannelOwnerId == ownerId);
            var dict = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(string.IsNullOrWhiteSpace(channel.Settings) ? "{}" : channel.Settings) ?? new();
            if (request.ShowAdult is bool adult) dict["showAdult"] = JsonSerializer.SerializeToElement(adult);
            if (request.RewardsUseLimits is bool rul) dict["rewardsUseLimits"] = JsonSerializer.SerializeToElement(rul);
            if (request.TipsUseLimits is bool tul) dict["tipsUseLimits"] = JsonSerializer.SerializeToElement(tul);
            if (request.RewardsWait is bool rw) dict["rewardsWait"] = JsonSerializer.SerializeToElement(rw);
            if (request.RewardsWaitMaxMin is int wm)
            {
                if (wm is < BoardTriggerSettings.WaitMinMin or > BoardTriggerSettings.WaitMaxMin) return Fail("bad_wait");
                dict["rewardsWaitMaxMin"] = JsonSerializer.SerializeToElement(wm);
            }
            if (request.Chat is BoardChatRequest ch)
            {
                if (ch.Text?.Length > SoundTextVars.MaxChars) return Fail("text_too_long");
                dict["chat"] = JsonSerializer.SerializeToElement(new BoardChatMessage(ch.Enabled, string.IsNullOrWhiteSpace(ch.Text) ? BoardChatMessage.Default.Text : ch.Text.Trim()).ToJson());
            }
            if (request.RewardsPoints is string rp)
            {
                if (!SoundPointsRules.All.Contains(rp)) return Fail("bad_points");
                dict["rewardsPoints"] = JsonSerializer.SerializeToElement(rp);
            }
            if (request.PageEnabled != null || request.PageShowAdult != null)
            {
                var page = BoardPageSettings.Parse(channel.Settings);
                dict["page"] = JsonSerializer.SerializeToElement(new BoardPageSettings(request.PageEnabled ?? page.Enabled, request.PageShowAdult ?? page.ShowAdult).ToJson());
            }
            if (request.ExtensionEnabled is bool ext)
                dict["extension"] = JsonSerializer.SerializeToElement(new Decatron.Services.TwitchExtension.BoardExtensionSettings(ext).ToJson());
            if (request.Ranking is BoardRankingRequest rk)
            {
                if (rk.Periods is { } ps && !ps.Any(BoardRankingSettings.AllPeriods.Contains)) return Fail("period_required");
                if (rk.Hidden?.Count > BoardRankingSettings.HiddenMax) return Fail("too_many_hidden");
                dict["ranking"] = JsonSerializer.SerializeToElement(BoardRankingSettings
                    .Clean(rk.Enabled, rk.Periods, rk.DefaultPeriod, rk.Split, rk.Size, rk.Hidden, rk.Tips, rk.TipAmounts, rk.CountOwn, rk.CountBots).ToJson());
            }
            if (request.QueueModerators is string qm)
            {
                if (!BoardQueueSettings.ModeratorOptions.Contains(qm)) return Fail("bad_moderators");
                dict["queue"] = JsonSerializer.SerializeToElement(new BoardQueueSettings(qm).ToJson());
            }
            if (request.ExploreRoleMode is string erm)
            {
                if (!BoardExploreSettings.RoleModes.Contains(erm)) return Fail("bad_role_mode");
                dict["explore"] = JsonSerializer.SerializeToElement(new BoardExploreSettings(erm).ToJson());
            }
            if (request.Command is BoardCommandRequest c)
            {
                if (c.Role != null && !SoundBoardRules.Roles.Contains(c.Role)) return Fail("bad_role");
                if (c.UserCooldownS < 0 || c.UserCooldownS > SoundBoardRules.CooldownMaxS || c.SoundCooldownS < 0 || c.SoundCooldownS > SoundBoardRules.CooldownMaxS) return Fail("bad_cooldown");
                var name = SoundBoardRules.CleanCommand(c.Name);
                var list = SoundBoardRules.CleanCommand(c.ListCommand);
                if (name == null || list == null) return Fail("command_required");
                var aliases = (c.Aliases ?? new()).Select(SoundBoardRules.CleanCommand).OfType<string>().Where(a => a != name && a != list).Distinct().ToList();
                if (aliases.Count > BoardCommandSettings.AliasesMax) return Fail("too_many_aliases");
                if (name == list) return Fail("command_duplicate");
                var clean = new BoardCommandSettings(c.Enabled, name, aliases, c.Role ?? BoardCommandSettings.Default.Role, c.UserCooldownS, c.SoundCooldownS, list);
                dict["command"] = JsonSerializer.SerializeToElement(clean.ToJson());
            }
            channel.Settings = JsonSerializer.Serialize(dict);
            channel.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            return Ok(new { success = true });
        }

        // ── F8: overlays de OBS de la biblioteca ──

        public record RankOverlayRequest(string? Period, int Size, bool Split, JsonElement? Design, bool CountOwn = false, bool CountBots = false);
        public record LastOverlayRequest(int HideAfterS, JsonElement? Design);

        private async Task<IActionResult> OverlayGetAsync(Func<string, object> settings)
        {
            var ownerId = await EnabledOwnerAsync();
            if (ownerId == null) return NotEnabled();
            var raw = await _db.SoundBoardChannels.AsNoTracking().Where(c => c.ChannelOwnerId == ownerId).Select(c => c.Settings).FirstAsync();
            var account = await _accounts.ResolveByUserIdAsync(ownerId.Value);
            var lang = await _db.Users.AsNoTracking().Where(u => u.Id == ownerId).Select(u => u.PreferredLanguage).FirstOrDefaultAsync();
            return Ok(new { success = true, settings = settings(raw), channel = account?.OverlayKey, lang = SoundPublicPageRules.IsEnglish(lang) ? "en" : "es" });
        }

        private async Task<IActionResult> OverlaySaveAsync(string? error, Func<string, string> save)
        {
            var ownerId = await EnabledOwnerAsync();
            if (ownerId == null) return NotEnabled();
            if (error != null) return Fail(error);
            var channel = await _db.SoundBoardChannels.FirstAsync(c => c.ChannelOwnerId == ownerId);
            channel.Settings = save(channel.Settings);
            channel.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            await NotifyOverlaysAsync(ownerId.Value);
            return Ok(new { success = true });
        }

        /// <summary>
        /// Overlays de ese tipo conectados en OBS ahora, por enlace, y si el canal está en directo (el ranking del directo se esconde si no).
        /// Uno repetido en otra escena no molesta (no suena): no se avisa.
        /// </summary>
        private async Task<IActionResult> OverlayStatusAsync(string type)
        {
            var ownerId = await EnabledOwnerAsync();
            if (ownerId == null) return NotEnabled();
            var account = await _accounts.ResolveByUserIdAsync(ownerId.Value);
            if (account == null) return Fail("not_found");
            var counts = Decatron.Hubs.OverlayHub.CountOverlayVariants(account.OverlayKey, type);
            var sp = HttpContext.RequestServices;
            var live = account.TwitchId != null && sp.GetRequiredService<Decatron.Services.IStreamStatusService>().IsLive(account.TwitchId);
            if (!live && account.KickId != null)
                live = (await sp.GetRequiredService<Decatron.Services.Platforms.Kick.KickLiveStatus>().GetAsync(account.KickId))?.Live == true;
            return Ok(new
            {
                success = true, overlayKey = account.OverlayKey, hasTwitch = account.HasTwitch, hasKick = account.HasKick, live,
                total = counts.Values.Sum(), all = counts["all"], twitch = counts["twitch"], kick = counts["kick"], warnings = Array.Empty<string>(),
            });
        }

        [HttpGet("overlays/rank")]
        public Task<IActionResult> RankOverlay() => OverlayGetAsync(raw => RankOverlaySettings.Parse(raw).ToJson());

        [HttpPut("overlays/rank")]
        public Task<IActionResult> SaveRankOverlay([FromBody] RankOverlayRequest r) => OverlaySaveAsync(RankOverlaySettings.Validate(r.Period, r.Size, r.Design),
            raw => new RankOverlaySettings(r.Period!, r.Size, r.Split, SoundOverlayJson.Design(r.Design), r.CountOwn, r.CountBots).SaveInto(raw));

        /// <summary>Cuántos sonidos del período guardado no cuentan por ser del propio canal o de un bot (el panel lo avisa).</summary>
        [HttpGet("overlays/rank/skipped")]
        public async Task<IActionResult> RankOverlaySkipped([FromServices] SoundOverlayService overlays)
        {
            var ownerId = await EnabledOwnerAsync();
            if (ownerId == null) return NotEnabled();
            var account = await _accounts.ResolveByUserIdAsync(ownerId.Value);
            var state = account == null ? null : await overlays.RankAsync(account, null, DateTime.UtcNow);
            return Ok(new { success = true, own = state?.Ranking.SkippedOwn ?? 0, bots = state?.Ranking.SkippedBots ?? 0 });
        }

        [HttpGet("overlays/rank/status")]
        public Task<IActionResult> RankOverlayStatus() => OverlayStatusAsync(SoundOverlayService.RankType);

        [HttpGet("overlays/last")]
        public Task<IActionResult> LastOverlay() => OverlayGetAsync(raw => LastOverlaySettings.Parse(raw).ToJson());

        [HttpPut("overlays/last")]
        public Task<IActionResult> SaveLastOverlay([FromBody] LastOverlayRequest r) => OverlaySaveAsync(LastOverlaySettings.Validate(r.HideAfterS, r.Design),
            raw => new LastOverlaySettings(r.HideAfterS, SoundOverlayJson.Design(r.Design)).SaveInto(raw));

        [HttpGet("overlays/last/status")]
        public Task<IActionResult> LastOverlayStatus() => OverlayStatusAsync(SoundOverlayService.LastType);

        public record BoardOverlayRequest(int PerPage, int RotateS, bool ShowAdult, JsonElement? Design);

        [HttpGet("overlays/board")]
        public Task<IActionResult> BoardOverlay() => OverlayGetAsync(raw => BoardOverlaySettings.Parse(raw).ToJson());

        [HttpPut("overlays/board")]
        public Task<IActionResult> SaveBoardOverlay([FromBody] BoardOverlayRequest r) => OverlaySaveAsync(BoardOverlaySettings.Validate(r.PerPage, r.RotateS, r.Design),
            raw => new BoardOverlaySettings(r.PerPage, r.RotateS, r.ShowAdult, SoundOverlayJson.Design(r.Design)).SaveInto(raw));

        [HttpGet("overlays/board/status")]
        public Task<IActionResult> BoardOverlayStatus() => OverlayStatusAsync(SoundOverlayService.BoardType);

        public record ProfileRequest(string? Name);

        [HttpPost("board/profiles")]
        public async Task<IActionResult> CreateProfile([FromBody] ProfileRequest request)
        {
            var ownerId = await EnabledOwnerAsync();
            if (ownerId == null) return NotEnabled();
            var (board, error) = await SoundBoardStore.CreateProfileAsync(_db, ownerId.Value, request.Name, await SoundBoardStore.LimitsAsync(_db, ownerId.Value), DateTime.UtcNow);
            return error != null ? Fail(error) : Ok(new { success = true, id = board!.Id, name = board.Name });
        }

        [HttpPut("board/profiles/{id:long}")]
        public async Task<IActionResult> RenameProfile(long id, [FromBody] ProfileRequest request)
        {
            var ownerId = await EnabledOwnerAsync();
            if (ownerId == null) return NotEnabled();
            var error = await SoundBoardStore.RenameProfileAsync(_db, ownerId.Value, id, request.Name, DateTime.UtcNow);
            return error != null ? Fail(error) : Ok(new { success = true });
        }

        [HttpDelete("board/profiles/{id:long}")]
        public async Task<IActionResult> DeleteProfile(long id)
        {
            var ownerId = await EnabledOwnerAsync();
            if (ownerId == null) return NotEnabled();
            var error = await SoundBoardStore.DeleteProfileAsync(_db, ownerId.Value, id);
            return error != null ? Fail(error) : Ok(new { success = true });
        }

        [HttpPost("board/profiles/{id:long}/activate")]
        public async Task<IActionResult> ActivateProfile(long id)
        {
            var ownerId = await EnabledOwnerAsync();
            if (ownerId == null) return NotEnabled();
            var error = await SoundBoardStore.ActivateProfileAsync(_db, ownerId.Value, id, DateTime.UtcNow);
            return error != null ? Fail(error) : Ok(new { success = true });
        }

        public record ReorderRequest(List<long> Ids);

        [HttpPost("board/profiles/{id:long}/reorder")]
        public async Task<IActionResult> Reorder(long id, [FromBody] ReorderRequest request)
        {
            var ownerId = await EnabledOwnerAsync();
            if (ownerId == null) return NotEnabled();
            var error = await SoundBoardStore.ReorderAsync(_db, ownerId.Value, id, request.Ids ?? new(), DateTime.UtcNow);
            return error != null ? Fail(error) : Ok(new { success = true });
        }

        [HttpPost("board/profiles/{boardId:long}/buttons")]
        public async Task<IActionResult> CreateButton(long boardId, [FromBody] ButtonInput input)
        {
            var ownerId = await EnabledOwnerAsync();
            if (ownerId == null) return NotEnabled();
            var r = await SoundBoardStore.SaveButtonAsync(_db, ownerId.Value, boardId, null, input, await SoundBoardStore.LimitsAsync(_db, ownerId.Value), DateTime.UtcNow);
            return r.Error != null ? Fail(r.Error) : Ok(new { success = true, id = r.Button!.Id });
        }

        [HttpPut("board/profiles/{boardId:long}/buttons/{id:long}")]
        public async Task<IActionResult> UpdateButton(long boardId, long id, [FromBody] ButtonInput input)
        {
            var ownerId = await EnabledOwnerAsync();
            if (ownerId == null) return NotEnabled();
            var r = await SoundBoardStore.SaveButtonAsync(_db, ownerId.Value, boardId, id, input, await SoundBoardStore.LimitsAsync(_db, ownerId.Value), DateTime.UtcNow);
            return r.Error != null ? Fail(r.Error) : Ok(new { success = true, id = r.Button!.Id });
        }

        [HttpDelete("board/buttons/{id:long}")]
        public async Task<IActionResult> DeleteButton(long id)
        {
            var ownerId = await EnabledOwnerAsync();
            if (ownerId == null) return NotEnabled();
            var error = await SoundBoardStore.DeleteButtonAsync(_db, ownerId.Value, id);
            return error != null ? Fail(error) : Ok(new { success = true });
        }

        public record DuplicateRequest(long TargetBoardId);

        [HttpPost("board/buttons/{id:long}/duplicate")]
        public async Task<IActionResult> DuplicateButton(long id, [FromBody] DuplicateRequest request)
        {
            var ownerId = await EnabledOwnerAsync();
            if (ownerId == null) return NotEnabled();
            var r = await SoundBoardStore.DuplicateButtonAsync(_db, ownerId.Value, id, request.TargetBoardId, await SoundBoardStore.LimitsAsync(_db, ownerId.Value), DateTime.UtcNow);
            return r.Error != null ? Fail(r.Error) : Ok(new { success = true, id = r.Button!.Id, enabled = r.Button.Enabled });
        }

        public record AddSoundRequest(long SoundId, List<long> BoardIds);

        /// <summary>«Agregar» desde la biblioteca a uno o varios perfiles a la vez (un botón nuevo por perfil).</summary>
        /// <summary>Sube la imagen de un botón (kind = alert: la que se ve en OBS; thumb: la miniatura). Se usa recién al guardar el botón.</summary>
        [HttpPost("board/images")]
        [RequestSizeLimit(SoundButtonImage.MaxBytes + 64 * 1024)]
        public async Task<IActionResult> UploadImage([FromForm] IFormFile? file, [FromForm] string? kind)
        {
            var ownerId = await EnabledOwnerAsync();
            if (ownerId == null) return NotEnabled();
            if (file == null || file.Length == 0) return Fail("empty");
            if (file.Length > SoundButtonImage.MaxBytes) return Fail("image_too_large");
            using var buffer = new System.IO.MemoryStream();
            await file.CopyToAsync(buffer);
            var (path, error) = SoundButtonImage.Save(buffer.ToArray(), kind == "thumb", ownerId.Value,
                System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), "ClientApp", "public"));
            return error != null ? Fail(error) : Ok(new { success = true, path });
        }

        /// <summary>
        /// «Probar en OBS»: manda el botón guardado al overlay de Sound Alerts con el diseño de esa plataforma. No revisa esperas ni si el
        /// botón está apagado, y no cuenta en ningún lado. connected = false: no hay un overlay abierto que lo muestre.
        /// </summary>
        [HttpPost("board/buttons/{id:long}/test")]
        public async Task<IActionResult> TestButton(long id, [FromQuery] string? platform, [FromServices] ISoundAlertTriggerService trigger)
        {
            var ownerId = await EnabledOwnerAsync();
            if (ownerId == null) return NotEnabled();
            var account = await _accounts.ResolveByUserIdAsync(ownerId.Value);
            if (account == null) return Fail("not_found");
            var p = platform == "kick" && account.HasKick || !account.HasTwitch ? "kick" : "twitch";
            var row = account.ForPlatform(p) ?? account.Principal;
            var login = User.FindFirst("login")?.Value ?? User.FindFirst(ClaimTypes.Name)?.Value ?? row.Login;
            var name = await _db.SoundBoardButtons.AsNoTracking().Where(b => b.Id == id && b.ChannelOwnerId == ownerId).Select(b => b.Name).FirstOrDefaultAsync();
            if (name == null) return Fail("no_button");
            var reason = await trigger.PlayBoardButtonAsync(new BoardButtonPlay(row.UserId, row.Login.ToLowerInvariant(), ownerId.Value, id, p, BoardButtonPlay.Test,
                null, login, name, ApplyButtonLimits: false));
            if (reason != null) return Fail(reason);
            var connected = Decatron.Hubs.OverlayHub.CountOverlayVariants(Decatron.Services.SoundAlertTriggerService.V2Key(account.OverlayKey), "soundalerts");
            return Ok(new { success = true, connected = connected["all"] + connected[p] > 0 });
        }

        [HttpPost("board/add-sound")]
        public async Task<IActionResult> AddSound([FromBody] AddSoundRequest request)
        {
            var ownerId = await EnabledOwnerAsync();
            if (ownerId == null) return NotEnabled();
            if (request.BoardIds == null || request.BoardIds.Count == 0) return Fail("no_profiles");
            var result = await SoundBoardStore.AddSoundToProfilesAsync(_db, ownerId.Value, request.SoundId, request.BoardIds,
                await SoundBoardStore.LimitsAsync(_db, ownerId.Value), DateTime.UtcNow);
            return Ok(new { success = result.Values.Any(v => v == "ok"), results = result.Select(kv => new { boardId = kv.Key, result = kv.Value }) });
        }

        /// <summary>
        /// Actividad: usos de los botones (sound_board_plays, desde F4) y, mientras tanto, los canjes de hoy de las recompensas que
        /// están en algún botón (sound_alert_history), con si sonó o el motivo. Nunca los canjes de recompensas sin sonido.
        /// </summary>
        [HttpGet("board/activity")]
        public async Task<IActionResult> Activity([FromQuery] int page = 1)
        {
            var (ownerId, members) = await OwnerAsync();
            if (!await SoundLibraryStore.IsEnabledAsync(_db, ownerId)) return NotEnabled();
            page = Math.Clamp(page, 1, 200);
            const int size = 50;
            var rewardIds = await _db.SoundBoardButtonRewards.AsNoTracking().Where(r => r.ChannelOwnerId == ownerId).Select(r => r.RewardId).Distinct().ToListAsync();
            var plays = await _db.SoundBoardPlays.AsNoTracking().Where(p => p.ChannelOwnerId == ownerId)
                .OrderByDescending(p => p.CreatedAt).Take(page * size)
                .Select(p => new ActivityRow(p.CreatedAt, "board", p.ButtonName, p.Platform, p.Via, p.ViewerLogin, p.Status, p.Reason, p.WaitLeftS,
                    _db.SoundBoardRedemptions.Where(r => r.PlayId == p.Id).Select(r => r.Points).FirstOrDefault(),
                    _db.SoundBoardRedemptions.Where(r => r.PlayId == p.Id).Select(r => r.PointsError).FirstOrDefault())).ToListAsync();
            // Los que esperan turno todavía no tienen uso registrado.
            var now = DateTime.UtcNow;
            var waiting = page > 1 ? new() : await _db.SoundBoardRedemptions.AsNoTracking().Where(r => r.ChannelOwnerId == ownerId && r.State == "waiting")
                .OrderByDescending(r => r.Id).Take(size).Select(r => new { r.CreatedAt, r.ButtonName, r.Platform, r.ViewerLogin, r.DueAt }).ToListAsync();
            plays.InsertRange(0, waiting.Select(r => new ActivityRow(r.CreatedAt, "board", r.ButtonName, r.Platform, "reward", r.ViewerLogin, "queued", null,
                Math.Max(0, (int)Math.Ceiling((DateTime.SpecifyKind(r.DueAt, DateTimeKind.Utc) - now).TotalSeconds)))));
            var legacy = await _db.SoundAlertHistories.AsNoTracking().Where(h => members.Contains(h.UserId) && rewardIds.Contains(h.RewardId))
                .OrderByDescending(h => h.RedeemedAt).Take(page * size)
                .Select(h => new { h.RedeemedAt, h.RewardTitle, h.RedeemedBy, h.PlayedSuccessfully, h.ErrorMessage, h.UserId }).ToListAsync();
            var twitchRows = (await _db.Users.AsNoTracking().Where(u => members.Contains(u.Id) && u.TwitchId != null && u.TwitchId != "").Select(u => u.Id).ToListAsync()).ToHashSet();
            var rows = plays.Concat(legacy.Select(h => new ActivityRow(h.RedeemedAt, "legacy", h.RewardTitle, twitchRows.Contains(h.UserId) ? "twitch" : "kick",
                    "reward", h.RedeemedBy, h.PlayedSuccessfully ? "played" : "failed", h.PlayedSuccessfully ? null : h.ErrorMessage)))
                .OrderByDescending(r => r.At).Skip((page - 1) * size).Take(size).ToList();
            return Ok(new { success = true, page, pageSize = size, items = rows });
        }

        // ── F9: estadísticas. tz = zona horaria del navegador; los montos, solo con control total ──

        private Task<bool> SeesMoneyAsync()
        {
            if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Task.FromResult(false);
            var channelId = long.TryParse(User.FindFirst("ChannelOwnerId")?.Value, out var c) ? c : userId;
            return HttpContext.RequestServices.GetRequiredService<Decatron.Services.IPermissionService>().HasPermissionLevelAsync(userId, channelId, "control_total");
        }

        private async Task<IActionResult> StatsAsync(string? period, Func<AccountChannels, Task<object>> data)
        {
            var ownerId = await EnabledOwnerAsync();
            if (ownerId == null) return NotEnabled();
            if (period != null && !BoardRankingSettings.AllPeriods.Contains(period)) return Fail("bad_period");
            var account = await _accounts.ResolveByUserIdAsync(ownerId.Value);
            return account == null ? Fail("not_found") : Ok(await data(account));
        }

        [HttpGet("stats")]
        public Task<IActionResult> Stats([FromServices] SoundStatsService stats, [FromQuery] string period = "month", [FromQuery] string? tz = null) => StatsAsync(period, async account =>
        {
            var money = await SeesMoneyAsync();
            return new { success = true, money, stats = await stats.SummaryAsync(account, period, SoundStatsRules.Zone(tz), DateTime.UtcNow, money) };
        });

        [HttpGet("stats/people")]
        public Task<IActionResult> StatsPeople([FromServices] SoundStatsService stats, [FromQuery] string period = "month", [FromQuery] string? tz = null) => StatsAsync(period, async account =>
        {
            var r = await stats.PeopleAsync(account, period, SoundStatsRules.Zone(tz), DateTime.UtcNow, await SeesMoneyAsync());
            return new { success = true, live = r.Live, lists = r.Lists, tips = r.Tips, currency = r.Currency, skippedOwn = r.SkippedOwn, skippedBots = r.SkippedBots };
        });

        [HttpGet("stats/income")]
        [RequirePermission("moderation", "control_total")]
        public Task<IActionResult> StatsIncome([FromServices] SoundStatsService stats, [FromQuery] int? year = null, [FromQuery] string? tz = null) => StatsAsync(null, async account =>
            new { success = true, income = await stats.IncomeAsync(account.Principal.UserId, year, SoundStatsRules.Zone(tz), DateTime.UtcNow) });

        [HttpGet("stats/authored")]
        public Task<IActionResult> StatsAuthored([FromServices] SoundStatsService stats) => StatsAsync(null, async account => new { success = true, sounds = await stats.AuthoredAsync(account) });

        // ── Recompensas de puntos: solo las creadas por Decatron dejan cobrar o devolver ──

        /// <summary>
        /// De las recompensas de Twitch, cuáles deja resolver a Decatron: las creó Decatron y no se cumplen solas. twitch = null: no se
        /// pudo saber. Kick no lo informa: se sabe al intentar.
        /// </summary>
        [HttpGet("board/rewards/manageable")]
        public async Task<IActionResult> ManageableRewards([FromServices] Decatron.Services.TwitchApiService twitch)
        {
            var ownerId = await EnabledOwnerAsync();
            if (ownerId == null) return NotEnabled();
            var account = await _accounts.ResolveByUserIdAsync(ownerId.Value);
            return Ok(new { success = true, twitch = account?.TwitchId == null ? null : await twitch.GetManageableRewardIdsAsync(account.TwitchId) });
        }

        public record CreateRewardRequest(string? Platform, string? Title, int Cost);

        /// <summary>Crea en Twitch o Kick una recompensa de Decatron, lista para elegirla en un botón.</summary>
        [HttpPost("board/rewards")]
        public async Task<IActionResult> CreateReward([FromBody] CreateRewardRequest r, [FromServices] Decatron.Services.TwitchApiService twitch, [FromServices] Decatron.Core.Interfaces.IKickApiService kick)
        {
            var ownerId = await EnabledOwnerAsync();
            if (ownerId == null) return NotEnabled();
            var title = (r.Title ?? "").Trim();
            if (title.Length is 0 or > 45) return Fail("bad_title");
            if (r.Cost is < 1 or > 1_000_000) return Fail("bad_cost");
            var account = await _accounts.ResolveByUserIdAsync(ownerId.Value);
            var body = new Dictionary<string, object> { ["title"] = title, ["cost"] = r.Cost, ["is_enabled"] = true, ["should_redemptions_skip_request_queue"] = false };
            string? id, error; int status;
            if (r.Platform == "kick")
            {
                var member = account?.Members.FirstOrDefault(m => !string.IsNullOrEmpty(m.KickId));
                var user = member == null ? null : await _db.Users.FirstOrDefaultAsync(u => u.Id == member.UserId);
                if (user == null) return Fail("not_linked");
                var log = HttpContext.RequestServices.GetRequiredService<ILogger<SoundBoardController>>();
                var token = await Decatron.Services.Platforms.Kick.KickChannelTokens.GetValidAsync(HttpContext.RequestServices, user, log);
                if (token == null) return Fail("reauth");
                (status, id, error) = await kick.UpsertRewardAsync(token, null, body);
            }
            else if (r.Platform == "twitch")
            {
                if (account?.TwitchId == null) return Fail("not_linked");
                var made = await twitch.UpsertCustomRewardAsync(account.TwitchId, null, body);
                (status, id, error) = (made.Status, made.RewardId, made.Error);
            }
            else return Fail("bad_platform");
            if (id == null) return Fail(Decatron.Services.PlayerQueue.PlayerQueueRewards.MapError(status, error));
            return Ok(new { success = true, reward = new { id, title, cost = r.Cost, platform = r.Platform } });
        }

        // ── Cola (F4.3) ──

        /// <summary>
        /// La cola tal como la informan los overlays de Sound Alerts conectados (la cola vive en OBS), si está en pausa (guardado) y
        /// las últimas órdenes de moderación.
        /// </summary>
        [HttpGet("board/queue")]
        public async Task<IActionResult> Queue([FromServices] SoundBoardQueueService queue)
        {
            var ownerId = await EnabledOwnerAsync();
            if (ownerId == null) return NotEnabled();
            var channel = await _db.SoundBoardChannels.AsNoTracking().FirstAsync(c => c.ChannelOwnerId == ownerId);
            var overlays = await queue.QueuesAsync(ownerId.Value);
            var events = await _db.SoundBoardQueueEvents.AsNoTracking().Where(e => e.ChannelOwnerId == ownerId)
                .OrderByDescending(e => e.CreatedAt).Take(10)
                .Select(e => new { at = e.CreatedAt, e.Action, e.Via, e.Platform, actor = e.ActorLogin, e.Affected }).ToListAsync();
            return Ok(new
            {
                success = true,
                live = channel.MigratedAt != null,
                paused = channel.QueuePaused,
                moderators = BoardQueueSettings.Parse(channel.Settings).Moderators,
                overlays = overlays.Select(o => new { o.Variant, o.Playing, o.Current, o.Waiting, o.Paused, o.Dropped, o.ReportedAt }),
                events,
            });
        }

        /// <summary>Saltar (corta lo que suena), pausar, seguir o vaciar la cola desde el panel.</summary>
        [HttpPost("board/queue/{action}")]
        public async Task<IActionResult> QueueAction(string action, [FromServices] SoundBoardQueueService queue)
        {
            var ownerId = await EnabledOwnerAsync();
            if (ownerId == null) return NotEnabled();
            if (!SoundBoardQueueRules.Actions.Contains(action)) return Fail("bad_action");
            var login = User.FindFirst("login")?.Value ?? User.FindFirst(ClaimTypes.Name)?.Value;
            var affected = await queue.ApplyAsync(ownerId.Value, action, "panel", null, User.FindFirstValue(ClaimTypes.NameIdentifier), login);
            if (affected == null) return Fail("not_live");
            return Ok(new { success = true, affected });
        }

        // ===== F4.5a — Roles de los espectadores =====

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, DateTime> RoleSyncRunning = new();

        /// <summary>
        /// Cómo está la tabla de roles del canal: cada lista de Twitch (suscriptores, VIP, moderadores) con su estado, los avisos de
        /// Twitch y qué permiso le falta al token. Kick solo se llena con el chat.
        /// </summary>
        [HttpGet("board/roles")]
        public async Task<IActionResult> Roles([FromServices] Decatron.Services.ViewerRoles.ViewerRoleSyncService sync,
            [FromServices] Decatron.Services.LiveTranslation.StreamerRoleService streamerRoles)
        {
            var ownerId = await EnabledOwnerAsync();
            if (ownerId == null) return NotEnabled();
            await sync.RefreshChannelsAsync(HttpContext.RequestAborted);
            var rows = await _db.ViewerRoleChannels.AsNoTracking().Where(c => c.OwnerUserId == ownerId && c.Enabled).ToListAsync();
            var channels = new List<object>();
            foreach (var c in rows.OrderBy(r => r.Platform))
            {
                var q = _db.ViewerRoles.AsNoTracking().Where(r => r.Platform == c.Platform && r.BroadcasterId == c.BroadcasterId);
                channels.Add(new
                {
                    platform = c.Platform,
                    subs = new { status = c.SubsStatus, syncedAt = c.SubsSyncedAt, count = c.Platform == "kick" ? await q.CountAsync(r => r.SubTier > 0) : c.SubsCount },
                    vips = new { status = c.VipsStatus, syncedAt = c.VipsSyncedAt, count = c.Platform == "kick" ? await q.CountAsync(r => r.IsVip == true) : c.VipsCount },
                    mods = new { status = c.ModsStatus, syncedAt = c.ModsSyncedAt, count = c.Platform == "kick" ? await q.CountAsync(r => r.IsMod == true) : c.ModsCount },
                    events = new { status = c.EventsStatus, missing = c.EventsMissing?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>(), checkedAt = c.EventsCheckedAt },
                    people = await q.CountAsync(),
                    lastError = c.LastError,
                });
            }
            var availability = await streamerRoles.GetAvailabilityAsync(ownerId.Value);
            return Ok(new
            {
                success = true,
                channels,
                tokenValid = availability.TokenValid,
                missingScopes = availability.Missing.Where(kv => kv.Value.Length > 0 && kv.Key != "followers").ToDictionary(kv => kv.Key, kv => kv.Value),
                syncing = RoleSyncRunning.ContainsKey(ownerId.Value),
            });
        }

        /// <summary>
        /// Revisar ahora (en segundo plano: un canal grande tarda). Una a la vez por cuenta y como mucho cada 2 minutos.
        /// </summary>
        [HttpPost("board/roles/sync")]
        public async Task<IActionResult> RolesSync([FromServices] IServiceScopeFactory scopes, [FromServices] Microsoft.Extensions.Caching.Memory.IMemoryCache cache,
            [FromServices] ILogger<SoundBoardController> logger)
        {
            var ownerId = await EnabledOwnerAsync();
            if (ownerId == null) return NotEnabled();
            var throttleKey = $"vr-manual:{Decatron.Core.Interfaces.TenantAmbient.Current ?? 1}:{ownerId}";
            if (RoleSyncRunning.ContainsKey(ownerId.Value)) return Ok(new { success = true, started = false, reason = "running" });
            if (cache.TryGetValue(throttleKey, out _)) return Fail("too_soon");
            if (!RoleSyncRunning.TryAdd(ownerId.Value, DateTime.UtcNow)) return Ok(new { success = true, started = false, reason = "running" });
            cache.Set(throttleKey, true, TimeSpan.FromMinutes(2));

            var owner = ownerId.Value;
            _ = Task.Run(async () =>
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    var sync = scope.ServiceProvider.GetRequiredService<Decatron.Services.ViewerRoles.ViewerRoleSyncService>();
                    var channels = await sync.RefreshChannelsAsync();
                    foreach (var c in channels.Where(c => c.OwnerUserId == owner && c.Platform == "twitch"))
                        await sync.SyncAsync(c);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "[ViewerRoles] Falló la revisión pedida desde el panel ({Owner})", owner);
                }
                finally { RoleSyncRunning.TryRemove(owner, out _); }
            });
            return Ok(new { success = true, started = true });
        }

        public record ActivityRow(DateTime At, string Source, string Name, string Platform, string Via, string? Viewer, string Status, string? Reason,
            int? WaitLeftS = null, string? Points = null, string? PointsError = null);
    }
}
