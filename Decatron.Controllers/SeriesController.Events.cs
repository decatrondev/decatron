using System;
using System.Linq;
using System.Threading.Tasks;
using Decatron.Services.Series;
using Microsoft.AspNetCore.Mvc;

namespace Decatron.Controllers
{
    /// <summary>Calendario de la serie (pestaña «Calendario»). Lo maneja quien maneja la serie, como las noticias.</summary>
    public partial class SeriesController
    {
        /// <summary>Cuántas fechas próximas se muestran de cada evento, para mover o cancelar una.</summary>
        private const int DatesShown = 8;

        public sealed class EventDateBody
        {
            public bool Canceled { get; set; }
            /// <summary>Hora nueva, en la zona del evento: «2027-01-09T20:00».</summary>
            public string? To { get; set; }
        }

        /// <summary>Primero los que siguen, por su próxima fecha; al final, los terminados.</summary>
        private static async Task<object> EventsAsync(SeriesContext c, long seriesId) => (await SeriesEvents.ListAsync(c.Db, seriesId))
            .Select(e => (Event: e, Dates: SeriesEvents.Dates(e, c.Now, DatesShown)))
            .OrderBy(x => x.Dates.Count == 0).ThenBy(x => x.Dates.Count == 0 ? DateTime.MaxValue : x.Dates[0].StartsAt).ThenByDescending(x => x.Event.LocalStart)
            .Select(x => new
            {
                x.Event.Id, x.Event.Title, x.Event.Note, start = SeriesEvents.Text(x.Event.LocalStart), x.Event.TimeZone, x.Event.Minutes, x.Event.Weekly, until = x.Event.UntilDay?.ToString("yyyy-MM-dd"),
                dates = x.Dates.Select(d => new { d.Date, startsAt = Utc(d.StartsAt), d.Canceled, d.Moved }),
            }).ToList();

        private async Task<IActionResult> EventsOr(string code, SeriesContext c, long seriesId) =>
            code == "ok" ? Ok(new { success = true, events = await EventsAsync(c, seriesId) }) : Fail(code);

        [HttpPost("{id:long}/events")]
        public Task<IActionResult> AddEvent(long id, [FromBody] SeriesEventInput body) => WithSeries(id, async (_, c, s) =>
            await EventsOr(await SeriesEvents.SaveAsync(c.Db, s.Id, null, body, c.Limits, c.Now), c, s.Id));

        [HttpPut("{id:long}/events/{eventId:long}")]
        public Task<IActionResult> EditEvent(long id, long eventId, [FromBody] SeriesEventInput body) => WithSeries(id, async (_, c, s) =>
            await EventsOr(await ChangingAsync(c, s, eventId, SeriesNotices.EventKey(eventId), () => SeriesEvents.SaveAsync(c.Db, s.Id, eventId, body, c.Limits, c.Now)), c, s.Id));

        /// <summary>Mueve o cancela una sola fecha. Sin hora nueva ni cancelar, vuelve a como estaba.</summary>
        [HttpPut("{id:long}/events/{eventId:long}/dates/{date}")]
        public Task<IActionResult> EditEventDate(long id, long eventId, string date, [FromBody] EventDateBody body) => WithSeries(id, async (_, c, s) =>
            await EventsOr(await ChangingAsync(c, s, eventId, SeriesNotices.DateKey(eventId, date), () => SeriesEvents.SaveDateAsync(c.Db, s.Id, eventId, date, body.Canceled, body.To, c.Now)), c, s.Id));

        [HttpDelete("{id:long}/events/{eventId:long}")]
        public Task<IActionResult> DeleteEvent(long id, long eventId) => WithSeries(id, async (_, c, s) =>
            await EventsOr(await SeriesEvents.DeleteAsync(c.Db, s.Id, eventId), c, s.Id));
    }
}
