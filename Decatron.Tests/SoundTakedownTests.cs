using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.SoundLibrary;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Decatron.Tests;

/// <summary>
/// Biblioteca de sonidos F5.1: pedido público de retiro por derechos de autor. El sonido se oculta cuando quien reclama confirma
/// su correo (no al enviar), sigue en los tableros, y hay topes por correo, por conexión y de correos al día.
/// </summary>
public class SoundTakedownTests
{
    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
    private static readonly DateTime T0 = new(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);

    private static SoundTakedownRules.Request R(long id = 1, string name = "Ana Pérez", string email = "ana@example.org",
        string url = "https://example.org/obra", string detail = "", bool statement = true, string? locale = null)
        => new(id, name, email, url, detail, statement, locale);

    [Fact(DisplayName = "Retiros F5.1: lo que pide el formulario (nombre, correo, enlace, declaración)")]
    public void Validate()
    {
        var (e, c) = SoundTakedownRules.Validate(R(name: "  Ana   Pérez ", email: " ANA@Example.org ", locale: "en"));
        Assert.Null(e);
        Assert.Equal(("Ana Pérez", "ana@example.org", "en"), (c!.Name, c.Email, c.Locale));
        Assert.Equal("es", SoundTakedownRules.Validate(R(locale: "fr")).Value!.Locale);
        Assert.Equal("no_sound", SoundTakedownRules.Validate(R(id: 0)).Error);
        Assert.Equal("invalid_name", SoundTakedownRules.Validate(R(name: "A")).Error);
        Assert.Equal("invalid_name", SoundTakedownRules.Validate(R(name: new string('a', 101))).Error);
        Assert.Equal("invalid_email", SoundTakedownRules.Validate(R(email: "ana@")).Error);
        Assert.Equal("invalid_url", SoundTakedownRules.Validate(R(url: "obra")).Error);
        Assert.Equal("invalid_url", SoundTakedownRules.Validate(R(url: "javascript:alert(1)")).Error);
        Assert.Equal("invalid_url", SoundTakedownRules.Validate(R(url: "ftp://example.org/x")).Error);
        Assert.Equal("invalid_detail", SoundTakedownRules.Validate(R(detail: new string('x', 2001))).Error);
        Assert.Equal("no_statement", SoundTakedownRules.Validate(R(statement: false)).Error);
        Assert.False(SoundTakedownRules.IsTokenShape("corto"));
        Assert.True(SoundTakedownRules.IsTokenShape(SoundTakedownRules.NewToken()));
        Assert.NotEqual(SoundTakedownRules.NewToken(), SoundTakedownRules.NewToken());
    }

    [Fact(DisplayName = "Retiros F5.1: apagado, topes, confirmar oculta el sonido una sola vez y el enlace vence")]
    public async Task Flow()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        var tag = "td" + Guid.NewGuid().ToString("N")[..10];
        SoundLibrarySound S(string name, string visibility, string status = "active") => new()
        {
            Origin = "decatron", FilePath = "/system-files/sounds/" + tag + name + ".mp3", MediaType = "sound", Name = name + " " + tag,
            Visibility = visibility, Status = status, CreatedAt = T0, UpdatedAt = T0,
        };
        var pub = S("Bocina", "public"); var other = S("Campana", "public"); var gone = S("Viejo", "public", "removed");
        var priv = S("Privado", "private"); priv.Origin = "user";
        db.SoundLibrarySounds.AddRange(pub, other, gone, priv);
        await db.SaveChangesAsync();
        SoundTakedownRules.Clean Ok(long id, string email = "ana@example.org") => SoundTakedownRules.Validate(R(id, email: email)).Value!;

        // Apagado por defecto: no se guarda nada
        Assert.Equal("not_enabled", (await SoundTakedownStore.RequestAsync(db, Ok(pub.Id), "ip1", T0)).Code);
        Assert.Null(await SoundLibrarySettingsStore.SaveAsync(db, new(true, 2, 3, 100), 1, T0));
        Assert.Equal("bad_limit", await SoundLibrarySettingsStore.SaveAsync(db, new(null, 0, null, null), 1, T0));
        Assert.Equal(2, (await SoundLibrarySettingsStore.GetAsync(db)).TakedownMaxPerEmailDay);

        // Búsqueda pública: solo públicos activos por nombre; con id, aunque esté retirado (para decir que ya no está)
        var found = await SoundTakedownStore.SearchAsync(db, tag, null);
        Assert.Equal(new[] { pub.Id, other.Id }.OrderBy(x => x), found.Select(s => s.Id).OrderBy(x => x));
        Assert.Empty(await SoundTakedownStore.SearchAsync(db, "x", null)); // muy corto
        Assert.Equal("removed", (await SoundTakedownStore.SearchAsync(db, null, gone.Id)).Single().State);
        Assert.Empty(await SoundTakedownStore.SearchAsync(db, null, priv.Id));

        // Privado y retirado no se reclaman
        Assert.Equal("not_found", (await SoundTakedownStore.RequestAsync(db, Ok(priv.Id), "ip1", T0)).Code);
        Assert.Equal("removed", (await SoundTakedownStore.RequestAsync(db, Ok(gone.Id), "ip1", T0)).Code);

        // Enviar: queda pendiente de confirmar el correo y el sonido sigue visible
        var first = await SoundTakedownStore.RequestAsync(db, Ok(pub.Id), "ip1", T0);
        Assert.Null(first.Code);
        Assert.Equal(SoundTakedownRules.StatusPendingEmail, first.Report!.Status);
        Assert.NotEqual(first.Token, first.Report.ConfirmTokenHash); // se guarda el hash, nunca el enlace
        Assert.Equal("active", (await db.SoundLibrarySounds.AsNoTracking().SingleAsync(s => s.Id == pub.Id)).Status);
        // El mismo correo para el mismo sonido no repite (ni manda otro correo)
        Assert.Equal("duplicate", (await SoundTakedownStore.RequestAsync(db, Ok(pub.Id), "ip1", T0)).Code);

        // Tope por correo (2) y por conexión (3)
        Assert.Null((await SoundTakedownStore.RequestAsync(db, Ok(other.Id), "ip1", T0)).Code);
        var third = S("Tercero", "public"); db.SoundLibrarySounds.Add(third); await db.SaveChangesAsync();
        Assert.Equal("limit_email", (await SoundTakedownStore.RequestAsync(db, Ok(third.Id), "ip1", T0)).Code);
        Assert.Null((await SoundTakedownStore.RequestAsync(db, Ok(third.Id, "beto@example.org"), "ip1", T0)).Code);
        Assert.Equal("limit_ip", (await SoundTakedownStore.RequestAsync(db, Ok(third.Id, "carla@example.org"), "ip1", T0)).Code);
        // Al día siguiente vuelve a poder
        Assert.Null((await SoundTakedownStore.RequestAsync(db, Ok(third.Id, "carla@example.org"), "ip1", T0.AddDays(1).AddMinutes(1))).Code);

        // Confirmar: pasa a abierto, el sonido se oculta y corren los 14 días del autor
        Assert.Equal("invalid_token", (await SoundTakedownStore.ConfirmAsync(db, "corto", T0)).Code);
        Assert.Equal("invalid_token", (await SoundTakedownStore.ConfirmAsync(db, SoundTakedownRules.NewToken(), T0)).Code);
        var conf = await SoundTakedownStore.ConfirmAsync(db, first.Token!, T0.AddHours(1));
        Assert.Null(conf.Code);
        Assert.Equal(pub.Name, conf.SoundName);
        var rep = await db.SoundLibraryReports.AsNoTracking().SingleAsync(r => r.Id == first.Report.Id);
        Assert.Equal((SoundTakedownRules.StatusOpen, T0.AddHours(1), T0.AddHours(1).AddDays(14)), (rep.Status, rep.ConfirmedAt!.Value, rep.AppealDeadline!.Value));
        Assert.Equal("hidden", (await db.SoundLibrarySounds.AsNoTracking().SingleAsync(s => s.Id == pub.Id)).Status);
        // Volver a abrir el enlace no cambia nada
        Assert.Equal("already", (await SoundTakedownStore.ConfirmAsync(db, first.Token!, T0.AddHours(2))).Code);
        Assert.Equal(T0.AddHours(1), (await db.SoundLibraryReports.AsNoTracking().SingleAsync(r => r.Id == first.Report.Id)).ConfirmedAt);
        // Ya oculto: otra persona recibe «en revisión» y la búsqueda no lo muestra
        Assert.Equal("in_review", (await SoundTakedownStore.RequestAsync(db, Ok(pub.Id, "dani@example.org"), "ip2", T0)).Code);
        Assert.DoesNotContain(await SoundTakedownStore.SearchAsync(db, tag, null), s => s.Id == pub.Id);
        Assert.Equal("in_review", (await SoundTakedownStore.SearchAsync(db, null, pub.Id)).Single().State);

        // El enlace vence a las 48 h: el sonido sigue visible
        var late = await SoundTakedownStore.RequestAsync(db, Ok(other.Id, "eva@example.org"), "ip3", T0);
        Assert.Equal("expired", (await SoundTakedownStore.ConfirmAsync(db, late.Token!, T0.AddHours(49))).Code);
        Assert.Equal("active", (await db.SoundLibrarySounds.AsNoTracking().SingleAsync(s => s.Id == other.Id)).Status);
        // Apagar el formulario también frena las confirmaciones pendientes
        Assert.Null(await SoundLibrarySettingsStore.SaveAsync(db, new(false, null, null, null), 1, T0));
        Assert.Equal("not_enabled", (await SoundTakedownStore.ConfirmAsync(db, late.Token!, T0.AddHours(1))).Code);

        // Tope global de correos al día
        Assert.Null(await SoundLibrarySettingsStore.SaveAsync(db, new(true, 50, 50, 1), 1, T0));
        Assert.Equal("busy", (await SoundTakedownStore.RequestAsync(db, Ok(third.Id, "fede@example.org"), "ip4", T0)).Code);

        await tx.RollbackAsync();
    }
}
