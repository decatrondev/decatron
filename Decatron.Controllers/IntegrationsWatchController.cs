using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Decatron.Attributes;

namespace Decatron.Controllers
{
    /// <summary>
    /// Informe del vigía semanal del catálogo /integraciones (.dev/tools/integrations_watch.py, cron de los lunes).
    /// Solo lee el report.json que deja el script; no consulta Twitch ni escribe nada.
    /// </summary>
    [ApiController]
    [Route("api/admin/integrations-watch")]
    [Authorize]
    [RequireSystemOwner]
    public class IntegrationsWatchController : ControllerBase
    {
        private readonly string _dir;

        public IntegrationsWatchController(IConfiguration config)
        {
            _dir = config["IntegrationsWatch:Dir"] ?? "/var/www/html/decatron/integrations-watch";
        }

        [HttpGet]
        public async Task<IActionResult> Get()
        {
            var path = Path.Combine(_dir, "report.json");
            if (!System.IO.File.Exists(path))
                return NotFound(new { success = false, message = "Todavía no hay informe: el vigía no ha corrido." });
            var json = await System.IO.File.ReadAllTextAsync(path);
            return Content(json, "application/json");
        }
    }
}
