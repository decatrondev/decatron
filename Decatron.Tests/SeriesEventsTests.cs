using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.Series;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Decatron.Tests;

/// <summary>Calendario de las series: fechas, horario de verano, mover y cancelar. La de base corre sobre decatron_schema (DECATRON_APP_CONN) y revierte.</summary>
public class SeriesEventsTests
{
    private const long Owner = -782;
    private static readonly DateTime Now = new(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc);
    private static SeriesEventInput In(string start, bool weekly = false, string zone = "America/Lima", int? minutes = 90, string? until = null, string title = "Episodio") => new(title, " Nota ", start, zone, minutes, weekly, until);
    private static GameSeriesEvent Make(SeriesEventInput input, DateTime? now = null)
    {
        var e = new GameSeriesEvent { Id = 5 };
        Assert.Equal("ok", SeriesEvents.Fill(e, input, now ?? Now));
        return e;
    }
    private static string[] Show(IEnumerable<EventDate> list) => list.Select(d => $"{d.StartsAt:MM-dd HH:mm}{(d.Canceled ? " x" : "")}{(d.Moved ? " >" : "")}").ToArray();

    [Fact(DisplayName = "Calendario: una vez y cada semana, en UTC, hasta el último día")]
    public void Plain()
    {
        var one = Make(In("2027-01-09T20:00"));
        Assert.Equal(new[] { "01-10 01:00" }, Show(SeriesEvents.Dates(one, Now, 5)));
        // En curso todavía se ve; al terminar ya no
        Assert.Single(SeriesEvents.Dates(one, new(2027, 1, 10, 2, 29, 0, DateTimeKind.Utc), 5));
        Assert.True(SeriesEvents.IsFinished(one, new(2027, 1, 10, 2, 30, 0, DateTimeKind.Utc)));
        // Sin duración se muestra dos horas
        Assert.Null(SeriesEvents.Dates(Make(In("2027-01-09T20:00", minutes: null)), new(2027, 1, 10, 2, 59, 0, DateTimeKind.Utc), 5).Single().EndsAt);
        var week = Make(In("2027-01-01T20:00", weekly: true, until: "2027-01-22"));
        Assert.Equal(new[] { "01-09 01:00", "01-16 01:00", "01-23 01:00" }, Show(SeriesEvents.Dates(week, Now, 9)));
        Assert.True(SeriesEvents.IsFinished(week, Now.AddDays(40)));
        // Uno sin fin sigue años después
        Assert.Equal(3, SeriesEvents.Dates(Make(In("2027-01-01T20:00", weekly: true)), Now.AddYears(6), 3).Count);
    }

    [Fact(DisplayName = "Calendario: la hora local no cambia con el horario de verano")]
    public void Summer()
    {
        var e = Make(In("2027-03-20T20:00", weekly: true, zone: "Europe/Madrid"));
        Assert.Equal(new[] { "03-20 19:00", "03-27 19:00", "04-03 18:00" }, Show(SeriesEvents.Dates(e, Now, 3)));
        // Las 2:30 del 28 de marzo no existen en Madrid: pasa a las 3:00 (1:00 UTC)
        Assert.Equal(new[] { "03-28 01:00" }, Show(SeriesEvents.Dates(Make(In("2027-03-28T02:30", zone: "Europe/Madrid")), Now, 3)));
    }

    [Fact(DisplayName = "Calendario: cancelar, mover y devolver una sola fecha")]
    public void OneDate()
    {
        var e = Make(In("2027-01-01T20:00", weekly: true));
        string Set(string date, bool cancel = false, string? to = null) => SeriesEvents.SetDate(e, date, cancel, to, Now);
        Assert.Equal("ok", Set("2027-01-08", cancel: true));
        Assert.Equal("ok", Set("2027-01-15", to: "2027-01-24T18:00"));
        Assert.Equal(new[] { "01-09 01:00 x", "01-23 01:00", "01-24 23:00 >", "01-30 01:00" }, Show(SeriesEvents.Dates(e, Now, 4)));
        // Ya pasó el día que tocaba, pero se movió más adelante: se ve
        Assert.Equal(new[] { "01-24 23:00 >" }, Show(SeriesEvents.Dates(e, new(2027, 1, 23, 12, 0, 0, DateTimeKind.Utc), 1)));
        Assert.Equal("ok", Set("2027-01-08"));
        Assert.Equal("ok", Set("2027-01-15", to: "2027-01-15T20:00"));
        Assert.Equal("[]", e.Changes);
        foreach (var (date, to) in new[] { ("2027-01-09", "2027-01-10T20:00"), ("2026-12-25", "2027-01-10T20:00"), ("ayer", null), ("2027-01-08", "mañana"), ("2027-01-08", "2027-01-02T06:00"), ("2027-01-08", "2027-04-08T20:00") })
            Assert.Equal("invalid_event_date", Set(date, to: to));
        // Al cambiar de día, los cambios sueltos que ya no tocan se olvidan; al cambiar solo la hora, siguen
        Set("2027-01-08", cancel: true);
        Assert.Equal("ok", SeriesEvents.Fill(e, In("2027-01-01T21:00", weekly: true), Now));
        Assert.Equal("01-09 02:00 x", Show(SeriesEvents.Dates(e, Now, 1)).Single());
        Assert.Equal("ok", SeriesEvents.Fill(e, In("2027-01-02T21:00", weekly: true), Now));
        Assert.Equal("[]", e.Changes);
    }

    [Fact(DisplayName = "Calendario: lo que no se acepta")]
    public void Bad()
    {
        string Try(SeriesEventInput i) => SeriesEvents.Fill(new GameSeriesEvent(), i, Now);
        foreach (var bad in new[] { In("2027-01-09T20:00", title: " a "), In("2027-01-09"), In("2040-01-09T20:00"), In("2027-01-09T20:00", zone: "Marte/Base"), In("2027-01-09T20:00", zone: "../etc/passwd"),
            In("2027-01-09T20:00", minutes: 2), In("2027-01-09T20:00", minutes: 9999), In("2027-01-09T20:00", weekly: true, until: "2027-01-08"), In("2027-01-09T20:00", weekly: true, until: "nunca") })
            Assert.Equal("invalid_event", Try(bad));
        Assert.Equal("event_past", Try(In("2027-01-01T20:00")));
        Assert.Equal("event_past", Try(In("2026-12-01T20:00", weekly: true, until: "2026-12-20")));
    }

    [Fact(DisplayName = "Calendario: crear, editar, límite del plan, terminados y aislamiento, sobre la base")]
    public async Task Flow()
    {
        var conn = Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
        if (string.IsNullOrWhiteSpace(conn)) return;
        await using var c = TenantNpgsql.Create(conn, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);
        var free = SeriesTierLimits.ForTier("free");
        async Task<long> New(string name) => (await SeriesStore.CreateAsync(db, Owner, new SeriesInput { Name = name, McVersion = "26.4.1" }, free, Now)).Series!.Id;
        long s = await New("Calendario"), other = await New("Otra");
        Task<string> Save(long? id, SeriesEventInput i, DateTime? now = null) => SeriesEvents.SaveAsync(db, s, id, i, free, now ?? Now);

        Assert.Equal("ok", await Save(null, In("2027-01-09T20:00", weekly: true, until: "2027-06-01")));
        var e = (await SeriesEvents.ListAsync(db, s)).Single();
        Assert.Equal((new DateTime(2027, 1, 9, 20, 0, 0), new DateOnly(2027, 6, 1), "Nota"), (e.LocalStart, e.UntilDay!.Value, e.Note));
        Assert.Equal("ok", await SeriesEvents.SaveDateAsync(db, s, e.Id, "2027-01-16", true, null, Now));
        Assert.Equal("invalid_event", await Save(e.Id, In("2027-01-09T20:00", title: "")));
        db.ChangeTracker.Clear();
        Assert.Equal(new[] { "01-10 01:00", "01-17 01:00 x" }, Show(SeriesEvents.Dates((await SeriesEvents.ListAsync(db, s)).Single(), Now, 2)));

        Assert.Equal("not_found", await SeriesEvents.SaveAsync(db, other, e.Id, In("2027-01-09T20:00"), free, Now));
        Assert.Equal("not_found", await SeriesEvents.SaveDateAsync(db, other, e.Id, "2027-01-16", true, null, Now));
        Assert.Equal("not_found", await SeriesEvents.DeleteAsync(db, other, e.Id));

        for (var i = 1; i < free.MaxEvents; i++) Assert.Equal("ok", await Save(null, In("2027-01-09T20:00", title: $"Evento {i}")));
        Assert.Equal("event_limit", await Save(null, In("2027-01-09T20:00")));
        Assert.Equal("ok", await Save(e.Id, In("2027-01-09T21:00", weekly: true)));
        // Terminados los de una vez, hay sitio; reprogramar uno cuenta como nuevo
        var later = Now.AddDays(30);
        for (var i = 1; i < free.MaxEvents; i++) Assert.Equal("ok", await Save(null, In("2027-02-09T20:00", title: $"Nuevo {i}"), later));
        var done = (await SeriesEvents.ListAsync(db, s)).First(x => SeriesEvents.IsFinished(x, later));
        Assert.Equal("event_limit", await Save(done.Id, In("2027-02-09T20:00"), later));
        // Solo se conservan los últimos terminados
        for (var i = 0; i < 20; i++) Assert.Equal("ok", await Save(null, In(later.AddDays(20 + i).ToString("yyyy-MM-dd'T'20:00")), later.AddDays(20 + i)));
        Assert.InRange((await SeriesEvents.ListAsync(db, s)).Count(x => SeriesEvents.IsFinished(x, later.AddDays(40))), 1, SeriesEvents.KeepFinished + 1);

        db.ChangeTracker.Clear();
        await db.Database.ExecuteSqlRawAsync("SELECT set_config('app.tenant_id', '2', false)");
        Assert.Empty(await SeriesEvents.ListAsync(db, s));
        await db.Database.ExecuteSqlRawAsync("SELECT set_config('app.tenant_id', '1', false)");
        Assert.Equal("ok", await SeriesEvents.DeleteAsync(db, s, e.Id));
        Assert.Equal("ok", await SeriesStore.DeleteAsync(db, (await SeriesStore.FindAsync(db, Owner, s))!));
        Assert.Empty(await SeriesEvents.ListAsync(db, s));
        await tx.RollbackAsync();
    }
}
