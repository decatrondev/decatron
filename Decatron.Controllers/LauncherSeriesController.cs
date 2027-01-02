using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.OAuth.Attributes;
using Decatron.Services.Accounts;
using Decatron.Services.Series;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Decatron.Controllers
{
    /// <summary>
    /// Series de Minecraft para Decatron Launcher: ver, pedir entrar y salir, siempre en nombre de quien dio el permiso «action:series».
    /// La dirección del servidor solo viaja al pulsar «Jugar», a un aceptado con la serie activa.
    /// </summary>
    [ApiController]
    [OAuthAuthorize]
    [RequireScope("action:series")]
    [RequiresModule("module.series")]
    [EnableRateLimiting("launcher-series")]
    [Route("api/launcher/series")]
    public class LauncherSeriesController : ControllerBase
    {
        private const int MaxPublic = 60, MaxMine = 100;

        /// <summary>Próximas fechas del calendario que recibe el launcher.</summary>
        private const int MaxEvents = 8;
        private readonly DecatronDbContext _db;
        private readonly SeriesService _series;
        private readonly SeriesRoleChecker _roles;
        private readonly MinecraftProof _proof;
        private readonly AccountChannelResolver _accounts;
        private readonly SeriesPasses _passes;
        private readonly IConfiguration _config;

        public LauncherSeriesController(DecatronDbContext db, SeriesService series, SeriesRoleChecker roles, MinecraftProof proof, AccountChannelResolver accounts, SeriesPasses passes, IConfiguration config)
        {
            _db = db; _series = series; _roles = roles; _proof = proof; _accounts = accounts; _passes = passes; _config = config;
        }

        public sealed class JoinBody
        {
            public string? McName { get; set; }
            public string? Answer { get; set; }
            public bool AcceptRules { get; set; }
        }

        private IActionResult Fail(string code) => code switch
        {
            "not_found" => NotFound(new { success = false, error = code }),
            "mojang_down" => StatusCode(503, new { success = false, error = code }),
            "no_account" => StatusCode(403, new { success = false, error = code }),
            _ => BadRequest(new { success = false, error = code }),
        };

        private async Task<AccountChannels?> PersonAsync() =>
            long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? await _accounts.ResolveByUserIdAsync(id) : null;

        private static DateTime? Utc(DateTime? d) => d == null ? null : DateTime.SpecifyKind(d.Value, DateTimeKind.Utc);

        /// <summary>En Kick el nombre visible es el del canal, no el «kick_123» interno.</summary>
        private static string LoginOf(AccountChannel c) => (c.Platform == "kick" && !string.IsNullOrEmpty(c.KickUsername) ? c.KickUsername : c.Login).ToLowerInvariant();

        /// <summary>El dueño de la serie, si las series están abiertas para su canal.</summary>
        private async Task<AccountChannels?> OwnerAsync(GameSeries s)
        {
            var a = await _accounts.ResolveByUserIdAsync(s.ChannelOwnerId);
            return a != null && _series.IsAvailable(a.Principal.Login) ? a : null;
        }

        private async Task<Dictionary<long, string>> NamesAsync(IEnumerable<long> ids)
        {
            var list = ids.Distinct().ToList();
            return await _db.Users.AsNoTracking().Where(u => list.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName);
        }

        private static string NameOf(AccountChannel c, IReadOnlyDictionary<long, string> names) =>
            names.TryGetValue(c.UserId, out var n) && !string.IsNullOrWhiteSpace(n) ? n : LoginOf(c);

        private static object Card(GameSeries s, AccountChannels owner, IReadOnlyDictionary<long, string> names, int accepted, string? me) => new
        {
            s.Code, s.Name, s.ImageUrl, s.LogoUrl, s.Status, s.MaxPlayers, accepted, s.McVersion, s.Loader, s.PackTitle, startsAt = Utc(s.StartsAt), endsAt = Utc(s.EndsAt),
            host = new { login = LoginOf(owner.Principal), displayName = NameOf(owner.Principal, names), platform = owner.Principal.Platform }, me,
        };

        /// <summary>Las series públicas que reciben solicitudes y las de la persona.</summary>
        [HttpGet]
        public async Task<IActionResult> List()
        {
            var person = await PersonAsync();
            if (person == null) return Fail("no_account");
            var mine = await SeriesStore.MineAsync(_db, person.Principal.UserId, MaxMine);
            var open = await SeriesStore.PublicAsync(_db, MaxPublic);
            var all = mine.Select(m => m.Series).Concat(open).DistinctBy(s => s.Id).ToList();
            var counts = await SeriesStore.AcceptedCountsAsync(_db, all.Select(s => s.Id).ToList());
            var names = await NamesAsync(all.Select(s => s.ChannelOwnerId));
            var owners = new Dictionary<long, AccountChannels?>();
            foreach (var s in all) if (!owners.ContainsKey(s.ChannelOwnerId)) owners[s.ChannelOwnerId] = await OwnerAsync(s);
            object Make(GameSeries s, string? me) => Card(s, owners[s.ChannelOwnerId]!, names, counts.GetValueOrDefault(s.Id), me);

            var status = mine.ToDictionary(m => m.Series.Id, m => m.Me.Status);
            return Ok(new
            {
                success = true,
                mine = mine.Where(m => owners[m.Series.ChannelOwnerId] != null).Select(m => Make(m.Series, m.Me.Status)),
                open = open.Where(s => owners[s.ChannelOwnerId] != null && !status.ContainsKey(s.Id)).Select(s => Make(s, null)),
            });
        }

        /// <summary>
        /// Lo que el launcher tiene que avisar: los eventos de las próximas 24 horas de las series donde la persona juega y el streamer encendió el aviso.
        /// El launcher lo pide cada pocos minutos mientras está abierto y decide cuándo mostrarlo.
        /// </summary>
        [HttpGet("event-notices")]
        public async Task<IActionResult> EventNotices()
        {
            var person = await PersonAsync();
            if (person == null) return Fail("no_account");
            var now = DateTime.UtcNow;
            var list = new List<object>();
            foreach (var (s, me) in await SeriesStore.MineAsync(_db, person.Principal.UserId, MaxMine))
            {
                var set = SeriesNotices.Read(s.Notices).Launcher;
                if (!set.On || me.Status != SeriesRules.Accepted || !SeriesRules.IsActive(s.Status)) continue;
                var due = SeriesNotices.Due(await SeriesEvents.ListAsync(_db, s.Id), 24 * 60, now).Take(MaxEvents).ToList();
                if (due.Count == 0 || await OwnerAsync(s) is not { } owner || await IsBlockedAsync(s, person, me)) continue;
                var channel = NameOf(owner.Principal, await NamesAsync(new[] { s.ChannelOwnerId }));
                list.Add(new
                {
                    s.Code, s.Name, set.Minutes,
                    events = due.Select(e =>
                    {
                        var (es, en) = SeriesNotices.LauncherTexts(set, s.Name, channel, e.Title);
                        return new { key = SeriesNotices.BeforeKey(e), e.Title, startsAt = Utc(e.StartsAt), text = new { es, en } };
                    }),
                });
            }
            return Ok(new { success = true, series = list });
        }

        [HttpGet("{code}")]
        public async Task<IActionResult> Get(string code)
        {
            var person = await PersonAsync();
            if (person == null) return Fail("no_account");
            var s = await SeriesStore.FindByCodeAsync(_db, code);
            var owner = s == null ? null : await OwnerAsync(s);
            return s == null || owner == null ? Fail("not_found") : await DetailAsync(s, owner, person);
        }

        /// <summary>La serie, si esta persona la puede ver.</summary>
        private async Task<(string? Error, GameSeries? Series)> SeenAsync(string code)
        {
            var person = await PersonAsync();
            if (person == null) return ("no_account", null);
            var s = await SeriesStore.FindByCodeAsync(_db, code);
            var owner = s == null ? null : await OwnerAsync(s);
            if (s == null || owner == null) return ("not_found", null);
            var id = person.Principal.UserId;
            var me = await _db.GameSeriesMembers.AsNoTracking().FirstOrDefaultAsync(m => m.SeriesId == s.Id && m.PersonId == id);
            return SeriesRules.CanSee(s, id == owner.Principal.UserId, me?.Status) ? (null, s) : ("not_found", null);
        }

        private async Task<Dictionary<string, List<GameLookItem>>> LiveAsync(GameSeries s) =>
            SeriesGameLive.Read(s, await SeriesGate.FindAsync(_db, s.Id), (await SeriesNews.ListAsync(_db, s.Id)).FirstOrDefault(), DateTime.UtcNow, await NextAsync(s));

        private async Task<List<EventDate>> NextAsync(GameSeries s) =>
            s.Status == SeriesRules.Ended ? new() : SeriesEvents.Next(await SeriesEvents.ListAsync(_db, s.Id), DateTime.UtcNow, MaxEvents);

        /// <summary>
        /// El aspecto de la serie dentro de Minecraft: el launcher lo pide al jugar y baja solo las imágenes que le faltan. Sin diseño, o apagado, «design» va vacío.
        /// live: el launcher conoce los datos en vivo y los recibe aparte; a los demás les va el diseño con esos datos ya puestos. events: además conoce el próximo evento.
        /// </summary>
        [HttpGet("{code}/game-look")]
        public async Task<IActionResult> GameLook(string code, [FromQuery] bool live = false, [FromQuery] bool events = false)
        {
            var (error, s) = await SeenAsync(code);
            if (s == null) return Fail(error!);
            var d = SeriesGameLook.Read(s.GameLook);
            if (d?.Enabled != true) d = null;
            var now = d == null ? null : await LiveAsync(s);
            if (d != null && !live) d = SeriesGameLive.Fill(d, now!);
            else if (d != null && !events) d = SeriesGameLive.WithoutEvents(d);
            return Ok(new { success = true, s.Name, s.Accent, s.LogoUrl, images = $"/api/public/series/assets/{s.Id}/", design = d, live = live ? now : null });
        }

        /// <summary>Solo los datos en vivo: el launcher los vuelve a pedir con el juego abierto.</summary>
        [HttpGet("{code}/game-look/live")]
        public async Task<IActionResult> GameLive(string code)
        {
            var (error, s) = await SeenAsync(code);
            return s == null ? Fail(error!) : Ok(new { success = true, live = await LiveAsync(s) });
        }

        private async Task<IActionResult> DetailAsync(GameSeries s, AccountChannels owner, AccountChannels person)
        {
            var id = person.Principal.UserId;
            var isOwner = id == owner.Principal.UserId;
            var me = await _db.GameSeriesMembers.AsNoTracking().FirstOrDefaultAsync(m => m.SeriesId == s.Id && m.PersonId == id);
            if (!SeriesRules.CanSee(s, isOwner, me?.Status)) return Fail("not_found");
            var blocked = await IsBlockedAsync(s, person, me);
            var play = SeriesRules.CanPlay(s, me?.Status, blocked);
            var entry = SeriesRules.ReadEntry(s.Entry);
            var names = await NamesAsync(new[] { s.ChannelOwnerId });
            var news = await SeriesNews.ListAsync(_db, s.Id);
            var events = await NextAsync(s);
            var notice = SeriesNotices.Read(s.Notices).Launcher;
            // El borrador solo lo ve el dueño, para probarlo antes de publicarlo
            var packs = s.OwnPackId != null || isOwner ? await SeriesPacks.ListAsync(_db, s.Id) : new();
            var own = packs.FirstOrDefault(p => p.Id == s.OwnPackId);
            var draft = isOwner ? packs.FirstOrDefault(p => p.PublishedAt == null) : null;
            // Un launcher anterior a la 0.2.17 no conoce los modpacks propios: este identificador no existe en Modrinth y así avisa, en lugar de entrar sin los mods
            var oldId = own == null ? null : $"own:{own.Id}";
            return Ok(new
            {
                success = true,
                series = new
                {
                    s.Code, s.Name, s.Description, s.ImageUrl, s.BannerUrl, s.LogoUrl, s.BackgroundUrl, s.Accent, hasGameLook = SeriesGameLook.Read(s.GameLook)?.Enabled == true, links = SeriesLook.Read(s.Links), sponsors = SeriesSponsors.Read(s.Sponsors, s.Id),
                    news = news.Select(n => new { n.Id, n.Title, n.Body, n.ImageUrl, n.Pinned, createdAt = Utc(n.CreatedAt) }),
                    events = events.Select(e => new { e.EventId, e.Date, e.Title, e.Note, startsAt = Utc(e.StartsAt), endsAt = Utc(e.EndsAt), e.Weekly, e.Canceled, e.Moved }), noticeMinutes = notice.On ? notice.Minutes : (int?)null, s.Status, s.MaxPlayers, accepted = await SeriesStore.AcceptedAsync(_db, s.Id),
                    s.McVersion, s.Loader, packProjectId = s.PackProjectId ?? oldId, packVersionId = s.PackVersionId ?? oldId, ownPack = OwnPackDto(own), ownDraft = OwnPackDto(draft), s.PackTitle, s.PackVersionName, startsAt = Utc(s.StartsAt), endsAt = Utc(s.EndsAt), s.Rules, s.Question,
                    host = new { login = LoginOf(owner.Principal), displayName = NameOf(owner.Principal, names), platform = owner.Principal.Platform },
                    requirement = new { entry.Mode, entry.MinSubTier, entry.MinFollowDays, entry.Approval },
                },
                me = new
                {
                    isOwner, blocked, status = me?.Status == SeriesRules.Left ? null : me?.Status, mcName = me?.McName, mcUuid = me?.McUuid, requestedAt = Utc(me?.RequestedAt),
                    canPlay = play, hasAddress = s.ServerAddress != null,
                },
            });
        }

        private static object? OwnPackDto(GameSeriesPack? p) => p == null ? null : new { p.Id, p.Number, p.Name, p.Note, p.McVersion, p.Loader, p.LoaderVersion, p.Size, p.Sha1, p.Blocking, testedAt = Utc(p.TestedAt), publishedAt = Utc(p.PublishedAt) };

        /// <summary>El archivo del modpack propio: el publicado, para quien puede jugar; cualquiera de sus versiones, para el dueño.</summary>
        [HttpGet("{code}/pack/{packId:long}/file")]
        public async Task<IActionResult> PackFile(string code, long packId)
        {
            var person = await PersonAsync();
            if (person == null) return Fail("no_account");
            var s = await SeriesStore.FindByCodeAsync(_db, code);
            var owner = s == null ? null : await OwnerAsync(s);
            if (s == null || owner == null) return Fail("not_found");
            if (person.Principal.UserId != owner.Principal.UserId)
            {
                var me = await _db.GameSeriesMembers.AsNoTracking().FirstOrDefaultAsync(m => m.SeriesId == s.Id && m.PersonId == person.Principal.UserId);
                if (!SeriesRules.CanPlay(s, me?.Status, await IsBlockedAsync(s, person, me))) return Fail("cannot_play");
                if (s.OwnPackId != packId) return Fail("not_found");
            }
            var p = await SeriesPacks.FindAsync(_db, s.Id, packId);
            var path = p == null ? null : SeriesPackDisk.PathOf(_config, s.Id, p.File);
            return path == null || !System.IO.File.Exists(path) ? Fail("not_found") : PhysicalFile(path, "application/x-modrinth-modpack+zip", enableRangeProcessing: true);
        }

        /// <summary>El dueño abrió esta versión en su launcher y el juego llegó al menú.</summary>
        [HttpPost("{code}/pack/{packId:long}/tested")]
        public async Task<IActionResult> PackTested(string code, long packId)
        {
            var person = await PersonAsync();
            if (person == null) return Fail("no_account");
            var s = await SeriesStore.FindByCodeAsync(_db, code);
            var owner = s == null ? null : await OwnerAsync(s);
            if (s == null || owner == null || person.Principal.UserId != owner.Principal.UserId) return Fail("not_found");
            var result = await _series.RunAsync(s.ChannelOwnerId, c => SeriesPacks.TestedAsync(c.Db, s.Id, packId, c.Now));
            return result == "ok" ? Ok(new { success = true }) : Fail(result);
        }

        private async Task<bool> IsBlockedAsync(GameSeries s, AccountChannels person, GameSeriesMember? me)
        {
            var c = person.Principal;
            return SeriesRules.IsBlocked(await SeriesStore.BlocksAsync(_db, s.ChannelOwnerId), s.Id,
                new SeriesPerson(c.UserId, c.Platform, LoginOf(c), "", Logins(person), me?.McUuid ?? "", me?.McName ?? ""));
        }

        /// <summary>
        /// Pulsó «Jugar»: le da un pase para la puerta y la dirección del servidor, que el launcher usa sin mostrarla. El launcher lo repite
        /// cada «renewSeconds» mientras el juego está abierto, para que pueda volver a conectarse.
        /// </summary>
        [HttpPost("{code}/play")]
        public async Task<IActionResult> Play(string code)
        {
            var person = await PersonAsync();
            if (person == null) return Fail("no_account");
            var s = await SeriesStore.FindByCodeAsync(_db, code);
            if (s == null || await OwnerAsync(s) == null) return Fail("not_found");
            var me = await _db.GameSeriesMembers.AsNoTracking().FirstOrDefaultAsync(m => m.SeriesId == s.Id && m.PersonId == person.Principal.UserId);
            if (me == null || !SeriesRules.CanPlay(s, me.Status, await IsBlockedAsync(s, person, me))) return Fail("cannot_play");
            if (s.ServerAddress == null) return Fail("no_address");
            _passes.Give(s.Id, me.McUuid);
            Response.Headers.CacheControl = "no-store";
            return Ok(new { success = true, serverAddress = s.ServerAddress, renewSeconds = SeriesPasses.RenewSeconds });
        }

        /// <summary>Cerró el juego: devuelve el pase. Responde bien aunque no tuviera.</summary>
        [HttpPost("{code}/stop")]
        public async Task<IActionResult> Stop(string code)
        {
            var person = await PersonAsync();
            if (person == null) return Fail("no_account");
            var s = await SeriesStore.FindByCodeAsync(_db, code);
            var uuid = s == null ? null : await _db.GameSeriesMembers.AsNoTracking()
                .Where(m => m.SeriesId == s.Id && m.PersonId == person.Principal.UserId).Select(m => m.McUuid).FirstOrDefaultAsync();
            if (uuid != null) _passes.Drop(s!.Id, uuid);
            return Ok(new { success = true });
        }

        /// <summary>Paso 1 para pedir entrar: un número para demostrar ante Mojang que la cuenta de Minecraft es suya.</summary>
        [HttpPost("minecraft-proof")]
        public async Task<IActionResult> Proof()
        {
            var person = await PersonAsync();
            return person == null ? Fail("no_account") : Ok(new { success = true, serverId = _proof.Start(person.Principal.UserId) });
        }

        /// <summary>Paso 2: pedir entrar. Responde el detalle con el estado nuevo, o el motivo por el que no se pudo.</summary>
        [HttpPost("{code}/join")]
        public async Task<IActionResult> Join(string code, [FromBody] JoinBody body, CancellationToken ct)
        {
            var person = await PersonAsync();
            if (person == null) return Fail("no_account");
            var s = await SeriesStore.FindByCodeAsync(_db, code);
            var owner = s == null ? null : await OwnerAsync(s);
            if (s == null || owner == null) return Fail("not_found");
            var isOwner = person.Principal.UserId == owner.Principal.UserId;
            if (!SeriesRules.CanSee(s, isOwner, null)) return Fail("not_found");
            if (s.Status != SeriesRules.Open) return Fail("not_open");
            if (s.Rules.Length > 0 && !body.AcceptRules) return Fail("rules_required");

            var (proof, uuid, name) = await _proof.CheckAsync(person.Principal.UserId, body.McName, ct);
            if (proof != "ok") return Fail(proof);

            // Fuera del turno del canal: Twitch puede tardar
            var check = await _roles.CheckAsync(owner, person, SeriesRules.ReadEntry(s.Entry), DateTime.UtcNow);
            var names = await NamesAsync(new[] { person.Principal.UserId });
            var p = new SeriesPerson(person.Principal.UserId, person.Principal.Platform, LoginOf(person.Principal), NameOf(person.Principal, names), Logins(person), uuid, name)
            {
                IsOwner = isOwner,
                InviteLogins = person.Members.Where(m => (m.Platform == "twitch" && owner.HasTwitch) || (m.Platform == "kick" && owner.HasKick)).Select(LoginOf).ToList(),
            };
            var result = await _series.RunAsync(owner.Principal.UserId, async c =>
            {
                var fresh = await SeriesStore.FindAsync(c.Db, c.OwnerId, s.Id);
                return fresh == null ? "not_found" : (await SeriesStore.RequestAsync(c.Db, fresh, p, check, body.Answer, c.Now)).Code;
            });
            return result is SeriesRules.Accepted or SeriesRules.Pending ? await DetailAsync(s, owner, person) : Fail(result);
        }

        [HttpPost("{code}/leave")]
        public async Task<IActionResult> Leave(string code)
        {
            var person = await PersonAsync();
            if (person == null) return Fail("no_account");
            var s = await SeriesStore.FindByCodeAsync(_db, code);
            if (s == null) return Fail("not_found");
            var result = await _series.RunAsync(s.ChannelOwnerId, c => SeriesStore.LeaveAsync(c.Db, s, person.Principal.UserId, c.Now));
            return result == "ok" ? Ok(new { success = true }) : Fail(result);
        }

        private static List<string> Logins(AccountChannels a) => a.Members.SelectMany(m => new[] { m.Login, LoginOf(m) }).Distinct().ToList();
    }
}
