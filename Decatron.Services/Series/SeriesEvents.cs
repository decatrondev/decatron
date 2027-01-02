using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Decatron.Core.Models;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Services.Series
{
    /// <summary>Lo que se escribe de un evento. Start: «2027-01-09T20:00» en la hora de TimeZone; Until: «2027-03-01».</summary>
    public sealed record SeriesEventInput(string? Title, string? Note, string? Start, string? TimeZone, int? Minutes, bool Weekly, string? Until);

    /// <summary>Una fecha que no sigue la regla. Date: el día que tocaba; To: la hora nueva, en la zona del evento.</summary>
    public sealed record EventChange(string Date, bool Canceled, string? To);

    /// <summary>Una fecha concreta, en UTC. Date la identifica aunque se haya movido.</summary>
    public sealed record EventDate(long EventId, string Date, string Title, string Note, DateTime StartsAt, DateTime? EndsAt, bool Weekly, bool Canceled, bool Moved);

    /// <summary>
    /// Calendario de una serie. Se guarda la hora local y su zona, no UTC: un evento semanal sigue a la misma hora al cambiar el horario de verano.
    /// Se publica al momento, sin el botón «Guardar» de la serie.
    /// </summary>
    public static class SeriesEvents
    {
        public const int MaxTitle = 80, MaxNote = 300, MaxMinutes = 1440, MaxChanges = 60;
        /// <summary>Cuánto se sigue mostrando un evento que no dice cuánto dura.</summary>
        public static readonly TimeSpan NoDuration = TimeSpan.FromHours(2);
        /// <summary>Hasta dónde se puede mover una fecha suelta.</summary>
        public const int MaxMoveDays = 60;
        private const string Day = "yyyy-MM-dd", Minute = "yyyy-MM-dd'T'HH:mm";
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        // ── Reglas (sin base de datos) ──

        public static TimeZoneInfo? Zone(string? id) =>
            id is { Length: > 0 and <= 64 } && Regex.IsMatch(id, @"^[A-Za-z0-9_+\-]+(/[A-Za-z0-9_+\-]+)*$") && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var z) ? z : null;

        public static string Text(DateTime local) => local.ToString(Minute, CultureInfo.InvariantCulture);
        private static string Key(DateTime day) => day.ToString(Day, CultureInfo.InvariantCulture);
        private static DateTime? Parse(string? s, string format) => DateTime.TryParseExact(s, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

        /// <summary>La hora que no existe al adelantar el reloj pasa a la siguiente que sí.</summary>
        public static DateTime ToUtc(DateTime local, TimeZoneInfo zone)
        {
            local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
            for (var i = 0; i < 8 && zone.IsInvalidTime(local); i++) local = local.AddMinutes(30);
            return TimeZoneInfo.ConvertTimeToUtc(local, zone);
        }

        public static List<EventChange> Changes(GameSeriesEvent e)
        {
            try { return JsonSerializer.Deserialize<List<EventChange>>(e.Changes, Json) ?? new(); }
            catch (JsonException) { return new(); }
        }

        /// <summary>¿Le toca ese día según la regla?</summary>
        private static bool Falls(GameSeriesEvent e, DateTime day)
        {
            var n = (day.Date - e.LocalStart.Date).Days;
            return n == 0 || (e.Weekly && n > 0 && n % 7 == 0 && !(e.UntilDay < DateOnly.FromDateTime(day)));
        }

        /// <summary>Las próximas fechas, con las canceladas y la que está en curso, de la más cercana a la más lejana.</summary>
        public static List<EventDate> Dates(GameSeriesEvent e, DateTime nowUtc, int max)
        {
            var zone = Zone(e.TimeZone) ?? TimeZoneInfo.Utc;
            var changes = Changes(e).GroupBy(c => c.Date).ToDictionary(g => g.Key, g => g.Last());
            var length = e.Minutes is { } m ? TimeSpan.FromMinutes(m) : NoDuration;
            // Una fecha movida puede haber tocado hasta MaxMoveDays antes o después: se miran esas semanas de más.
            const int extra = MaxMoveDays / 7 + 2;
            var first = e.Weekly ? Math.Max(0, (int)((nowUtc - ToUtc(e.LocalStart, zone)).TotalDays / 7) - extra) : 0;
            var list = new List<EventDate>();
            for (var i = first; i < (e.Weekly ? first + max + 2 * extra + MaxChanges : 1); i++)
            {
                var local = e.LocalStart.AddDays(7 * i);
                if (!Falls(e, local)) break;
                var change = changes.GetValueOrDefault(Key(local));
                var to = change is { Canceled: false } ? Parse(change.To, Minute) : null;
                var starts = ToUtc(to ?? local, zone);
                if (starts + length > nowUtc) list.Add(new(e.Id, Key(local), e.Title, e.Note, starts, e.Minutes == null ? null : starts + length, e.Weekly, change?.Canceled == true, to != null));
            }
            return list.OrderBy(d => d.StartsAt).Take(max).ToList();
        }

        public static bool IsFinished(GameSeriesEvent e, DateTime nowUtc) => Dates(e, nowUtc, 1).Count == 0;

        /// <summary>Las próximas fechas de la serie entera.</summary>
        public static List<EventDate> Next(IEnumerable<GameSeriesEvent> events, DateTime nowUtc, int max) =>
            events.SelectMany(e => Dates(e, nowUtc, max)).OrderBy(d => d.StartsAt).ThenBy(d => d.EventId).Take(max).ToList();

        /// <summary>Pone lo escrito en el evento. Code: ok | invalid_event | event_past.</summary>
        public static string Fill(GameSeriesEvent e, SeriesEventInput input, DateTime nowUtc)
        {
            var title = SeriesRules.CleanLine(input.Title, MaxTitle);
            var start = Parse(input.Start, Minute);
            var until = input.Weekly && !string.IsNullOrWhiteSpace(input.Until) ? Parse(input.Until, Day) : null;
            if (title.Length < 3 || start == null || Zone(input.TimeZone) == null || input.Minutes is < 5 or > MaxMinutes) return "invalid_event";
            if (input.Weekly && !string.IsNullOrWhiteSpace(input.Until) && (until == null || until < start.Value.Date)) return "invalid_event";
            if (start < nowUtc.AddYears(-2) || start > nowUtc.AddYears(2) || until > nowUtc.AddYears(5)) return "invalid_event";
            (e.Title, e.Note, e.LocalStart, e.TimeZone, e.Minutes, e.Weekly) = (title, SeriesRules.CleanText(input.Note, MaxNote), start.Value, input.TimeZone!, input.Minutes, input.Weekly);
            e.UntilDay = until == null ? null : DateOnly.FromDateTime(until.Value);
            // Los cambios de días que ya no le tocan se olvidan
            e.Changes = JsonSerializer.Serialize(Changes(e).Where(c => Parse(c.Date, Day) is { } d && Falls(e, d)), Json);
            return IsFinished(e, nowUtc) ? "event_past" : "ok";
        }

        /// <summary>Cancela o mueve una sola fecha; sin nada, la devuelve a como estaba. Code: ok | invalid_event_date.</summary>
        public static string SetDate(GameSeriesEvent e, string? date, bool canceled, string? to, DateTime nowUtc)
        {
            if (Parse(date, Day) is not { } day || !Falls(e, day)) return "invalid_event_date";
            DateTime? moved = null;
            if (!canceled && !string.IsNullOrWhiteSpace(to))
            {
                moved = Parse(to, Minute);
                if (moved == null || Math.Abs((moved.Value.Date - day).TotalDays) > MaxMoveDays || ToUtc(moved.Value, Zone(e.TimeZone) ?? TimeZoneInfo.Utc) <= nowUtc) return "invalid_event_date";
                if (moved == day + e.LocalStart.TimeOfDay) moved = null;
            }
            var old = nowUtc.AddDays(-2 * MaxMoveDays);
            var list = Changes(e).Where(c => c.Date != date && Parse(c.Date, Day) >= old).ToList();
            if (canceled || moved != null) list.Add(new(date!, canceled, moved == null ? null : Text(moved.Value)));
            if (list.Count > MaxChanges) return "invalid_event_date";
            e.Changes = JsonSerializer.Serialize(list.OrderBy(c => c.Date, StringComparer.Ordinal), Json);
            return "ok";
        }

        // ── Almacén ──

        public static Task<List<GameSeriesEvent>> ListAsync(DecatronDbContext db, long seriesId) =>
            db.GameSeriesEvents.AsNoTracking().Where(e => e.SeriesId == seriesId).OrderBy(e => e.Id).ToListAsync();

        /// <summary>Crea (id null) o edita. Los terminados no cuentan para el límite del plan. Code: ok | invalid_event | event_past | event_limit | not_found.</summary>
        public static async Task<string> SaveAsync(DecatronDbContext db, long seriesId, long? id, SeriesEventInput input, SeriesTierLimits limits, DateTime now)
        {
            var all = await db.GameSeriesEvents.Where(e => e.SeriesId == seriesId).ToListAsync();
            var e = id == null ? new GameSeriesEvent { SeriesId = seriesId, CreatedAt = now } : all.FirstOrDefault(x => x.Id == id);
            if (e == null) return "not_found";
            // Uno terminado que se vuelve a programar ocupa sitio como uno nuevo
            var takes = id == null || IsFinished(e, now);
            var others = all.Count(x => x != e && !IsFinished(x, now));
            var code = Fill(e, input, now);
            if (code == "ok" && takes && others >= limits.MaxEvents) code = "event_limit";
            if (code != "ok") { db.ChangeTracker.Clear(); return code; }
            e.UpdatedAt = now;
            if (id == null)
            {
                db.GameSeriesEvents.Add(e);
                // Los terminados se guardan un tiempo para verlos; los más viejos dejan sitio
                db.GameSeriesEvents.RemoveRange(all.Where(x => IsFinished(x, now)).OrderByDescending(x => x.UpdatedAt).ThenByDescending(x => x.Id).Skip(KeepFinished));
            }
            await db.SaveChangesAsync();
            return "ok";
        }

        /// <summary>Cuántos terminados se conservan por serie.</summary>
        public const int KeepFinished = 20;

        public static async Task<string> SaveDateAsync(DecatronDbContext db, long seriesId, long id, string? date, bool canceled, string? to, DateTime now)
        {
            var e = await db.GameSeriesEvents.FirstOrDefaultAsync(x => x.SeriesId == seriesId && x.Id == id);
            if (e == null) return "not_found";
            var code = SetDate(e, date, canceled, to, now);
            if (code != "ok") return code;
            e.UpdatedAt = now;
            await db.SaveChangesAsync();
            return "ok";
        }

        public static async Task<string> DeleteAsync(DecatronDbContext db, long seriesId, long id)
        {
            var e = await db.GameSeriesEvents.FirstOrDefaultAsync(x => x.SeriesId == seriesId && x.Id == id);
            if (e == null) return "not_found";
            db.GameSeriesEvents.Remove(e);
            await db.SaveChangesAsync();
            return "ok";
        }
    }
}
