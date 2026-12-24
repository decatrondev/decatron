using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Decatron.Attributes;
using Decatron.Data;
using Decatron.Services.Accounts;
using Decatron.Services.SoundLibrary;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Decatron.Controllers
{
    /// <summary>Apertura de la biblioteca de sonidos a todas las cuentas (SoundOpening): interruptor general y por cuenta. Solo el dueño del sistema.</summary>
    [ApiController]
    [Route("api/admin/sound-library/opening")]
    [Authorize, RequireSystemOwner]
    public class SoundOpeningController : ControllerBase
    {
        private readonly DecatronDbContext _db;
        private readonly AccountChannelResolver _accounts;
        private readonly SoundBoardQueueService _queue;
        private readonly ILogger<SoundOpeningController> _log;

        public SoundOpeningController(DecatronDbContext db, AccountChannelResolver accounts, SoundBoardQueueService queue, ILogger<SoundOpeningController> log)
        {
            _db = db; _accounts = accounts; _queue = queue; _log = log;
        }

        private long By() => long.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id) ? id : 0;

        [HttpGet]
        public async Task<IActionResult> Get() => Ok(new { success = true, open = (await SoundLibrarySettingsStore.GetAsync(_db)).OpenToAll, accounts = await SoundOpening.AccountsAsync(_db) });

        private async Task ResumeAsync(long? ownerId)
        {
            foreach (var id in await SoundOpening.PausedAsync(_db, ownerId)) await _queue.ApplyAsync(id, "resume", "panel", null, By().ToString(), null);
        }

        public record OpenRequest(bool Open);

        [HttpPut]
        public async Task<IActionResult> Set([FromBody] OpenRequest r)
        {
            if (!r.Open) await ResumeAsync(null);
            var changed = await SoundOpening.SetOpenAsync(_db, r.Open, By(), DateTime.UtcNow);
            _log.LogInformation("[SoundLibrary] Biblioteca {State} para todos por {User}: {Count} cuentas cambiaron ya", r.Open ? "abierta" : "cerrada", By(), changed);
            return await Get();
        }

        public record AccessRequest(string? Access);

        [HttpPut("accounts/{ownerId:long}")]
        public async Task<IActionResult> SetAccount(long ownerId, [FromBody] AccessRequest r)
        {
            if (r.Access is not (null or SoundOpening.On or SoundOpening.Off)) return BadRequest(new { success = false, code = "bad_access" });
            var account = await _accounts.ResolveByUserIdAsync(ownerId);
            if (account == null) return NotFound(new { success = false, code = "not_found" });
            var owner = account.Principal.UserId;
            if (r.Access == SoundOpening.On)
                await SoundOpening.OpenAsync(_db, owner, account.Members.Select(m => m.UserId).Distinct().ToArray(), await SoundLibraryGallery.ChannelNameAsync(_db, owner), DateTime.UtcNow, SoundOpening.On);
            else
            {
                if (r.Access == SoundOpening.Off) await ResumeAsync(owner);
                await SoundOpening.SetAccessAsync(_db, owner, r.Access, DateTime.UtcNow);
            }
            _log.LogInformation("[SoundLibrary] Cuenta {Owner} en «{Access}» por {User}", owner, r.Access ?? "general", By());
            return await Get();
        }
    }
}
