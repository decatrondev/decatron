using System.Threading.Tasks;
using Decatron.Services.Series;
using Microsoft.AspNetCore.Mvc;

namespace Decatron.Controllers
{
    /// <summary>Lista pública de jugadores (pestaña «Jugadores»).</summary>
    public partial class SeriesController
    {
        public sealed record OnBody(bool On);

        [HttpPut("{id:long}/public-players")]
        public Task<IActionResult> PublicPlayers(long id, [FromBody] OnBody body) => WithSeries(id, async (_, c, s) =>
            Result(await SeriesLives.SetPublicAsync(c.Db, s, body.On)));

        [HttpPut("{id:long}/members/{memberId:long}/hide-channel")]
        public Task<IActionResult> HideChannel(long id, long memberId, [FromBody] OnBody body) => WithSeries(id, async (_, c, s) =>
            Result(await SeriesLives.HideChannelAsync(c.Db, s.Id, memberId, body.On)));
    }
}
