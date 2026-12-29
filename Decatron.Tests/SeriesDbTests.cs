using Decatron.Core.Interfaces;
using Decatron.Data;
using Decatron.Services.Series;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Decatron.Tests;

/// <summary>Series S1 sobre la base: límites, solicitudes, cupo, bloqueos, borrado y RLS. Corre sobre decatron_schema (DECATRON_APP_CONN) y revierte.</summary>
public class SeriesDbTests
{
    private const long Owner = -779;
    private static readonly DateTime T0 = new(2026, 12, 29, 20, 0, 0, DateTimeKind.Utc);

    private static SeriesPerson P(int n, string login) => new(-1000 - n, "twitch", login, login.ToUpperInvariant(), new[] { login }, n.ToString("x32"), "MC_" + login);

    [Fact(DisplayName = "Series S1: flujo completo sobre la base, aislado por tenant")]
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

        // Crear hasta el tope del plan; abrir solo una
        Assert.Equal("invalid_name", (await SeriesStore.CreateAsync(db, Owner, new SeriesInput(), free, T0)).Code);
        SeriesInput In(string name) => new() { Name = name, MaxPlayers = 2, McVersion = "1.21.4", ServerAddress = "play.ejemplo.net", Entry = new SeriesEntry { AllowNames = "invitada" } };
        var (code, s) = await SeriesStore.CreateAsync(db, Owner, In("Uno"), free, T0);
        Assert.Equal("ok", code);
        var two = (await SeriesStore.CreateAsync(db, Owner, In("Dos"), free, T0)).Series!;
        await SeriesStore.CreateAsync(db, Owner, In("Tres"), free, T0);
        Assert.Equal("saved_limit", (await SeriesStore.CreateAsync(db, Owner, In("Cuatro"), free, T0)).Code);
        Assert.Equal("not_open", (await SeriesStore.RequestAsync(db, s!, P(1, "ana"), SeriesCheck.Pass, null, T0)).Code);
        Assert.Equal("ok", await SeriesStore.MoveAsync(db, s!, "open", free, T0));
        Assert.Equal("active_limit", await SeriesStore.MoveAsync(db, two, "open", free, T0));
        Assert.Equal("active", await SeriesStore.DeleteAsync(db, s!));

        // Solicitudes: pendiente, repetida, Minecraft repetido, invitada directa
        var ana = await SeriesStore.RequestAsync(db, s!, P(1, "ana"), SeriesCheck.Pass, " hola ", T0);
        Assert.Equal(("pending", "hola", false), (ana.Code, ana.Member!.Answer, ana.Member.NeedsCheck));
        Assert.Equal("pending", (await SeriesStore.RequestAsync(db, s!, P(1, "ana"), SeriesCheck.Pass, null, T0)).Code);
        Assert.Equal("mc_taken", (await SeriesStore.RequestAsync(db, s!, P(2, "beto") with { McUuid = P(1, "x").McUuid }, SeriesCheck.Pass, null, T0)).Code);
        Assert.Equal("invalid_mc", (await SeriesStore.RequestAsync(db, s!, P(2, "beto") with { McUuid = "zz" }, SeriesCheck.Pass, null, T0)).Code);
        Assert.Equal("not_eligible", (await SeriesStore.RequestAsync(db, s!, P(2, "beto"), SeriesCheck.Fail, null, T0)).Code);
        var beto = await SeriesStore.RequestAsync(db, s!, P(2, "beto"), SeriesCheck.Unknown, null, T0);
        Assert.True(beto.Member!.NeedsCheck);
        Assert.Equal("accepted", (await SeriesStore.RequestAsync(db, s!, P(3, "invitada"), SeriesCheck.Fail, null, T0)).Code);

        // Cupo de 2: entra ana y beto ya no cabe; no se puede bajar el cupo por debajo de los aceptados
        Assert.Equal("ok", await SeriesStore.DecideAsync(db, s!, ana.Member.Id, "accept", 9, T0));
        Assert.Equal("full", await SeriesStore.DecideAsync(db, s!, beto.Member.Id, "accept", 9, T0));
        Assert.Equal("invalid_status", await SeriesStore.DecideAsync(db, s!, ana.Member.Id, "reject", 9, T0));
        Assert.Equal("not_found", await SeriesStore.DecideAsync(db, two, ana.Member.Id, "remove", 9, T0));
        var less = In("Uno"); less.MaxPlayers = 1;
        Assert.Equal("below_accepted", await SeriesStore.UpdateAsync(db, s!, less, null, T0));
        var noVersion = In("Uno"); noVersion.McVersion = "";
        Assert.Equal("need_version", await SeriesStore.UpdateAsync(db, s!, noVersion, null, T0));
        Assert.Equal("ok", await SeriesStore.UpdateAsync(db, s!, In("Uno"), new SeriesPack("proj1234", "vers1234", "Pack", "1.0", new[] { "1.21.4" }, "fabric"), T0));

        // Expulsar: no puede volver a pedir, pero el streamer sí puede aceptarla de nuevo
        Assert.Equal("ok", await SeriesStore.DecideAsync(db, s!, ana.Member.Id, "remove", 9, T0));
        Assert.Equal("removed", (await SeriesStore.RequestAsync(db, s!, P(1, "ana"), SeriesCheck.Pass, null, T0)).Code);
        Assert.Equal("ok", await SeriesStore.DecideAsync(db, s!, ana.Member.Id, "accept", 9, T0));

        // Bloquear en todas: sale de la serie y no vuelve ni con otra cuenta de Decatron y el mismo Minecraft
        var own = new[] { "duena" };
        Assert.Equal("owner", await SeriesStore.BlockAsync(db, Owner, own, null, "@Duena", null, 9, T0));
        Assert.Equal("invalid_login", await SeriesStore.BlockAsync(db, Owner, own, null, "a b", null, 9, T0));
        Assert.Equal("ok", await SeriesStore.BlockAsync(db, Owner, own, null, "@Ana", "rompió todo", 9, T0));
        Assert.Equal("exists", await SeriesStore.BlockAsync(db, Owner, own, null, "ana", null, 9, T0));
        Assert.Equal("removed", (await SeriesStore.MembersAsync(db, s!.Id)).Single(m => m.Login == "ana").Status);
        Assert.Equal("blocked", (await SeriesStore.RequestAsync(db, s, P(4, "otra") with { McUuid = P(1, "x").McUuid }, SeriesCheck.Pass, null, T0)).Code);
        Assert.Equal("blocked", await SeriesStore.DecideAsync(db, s, ana.Member.Id, "accept", 9, T0));
        var block = Assert.Single(await SeriesStore.BlocksAsync(db, Owner));
        Assert.False(await SeriesStore.UnblockAsync(db, Owner - 1, block.Id));
        Assert.True(await SeriesStore.UnblockAsync(db, Owner, block.Id));
        // Bloqueo solo en una serie: no afecta a las otras
        Assert.Equal("ok", await SeriesStore.BlockAsync(db, Owner, own, two.Id, "beto", null, 9, T0));
        Assert.Equal("pending", (await SeriesStore.MembersAsync(db, s.Id)).Single(m => m.Login == "beto").Status);

        // Terminar y borrar: se van las personas; las otras series quedan
        Assert.Equal("ok", await SeriesStore.MoveAsync(db, s, "ended", free, T0));
        Assert.Equal("ended", await SeriesStore.DecideAsync(db, s, beto.Member.Id, "accept", 9, T0));
        var id = s.Id;
        db.ChangeTracker.Clear();
        Assert.Equal("ok", await SeriesStore.DeleteAsync(db, (await SeriesStore.FindAsync(db, Owner, id))!));
        Assert.Empty(await SeriesStore.MembersAsync(db, id));
        Assert.Equal(2, (await SeriesStore.ListAsync(db, Owner)).Count);

        // Otro tenant no ve nada
        await db.Database.ExecuteSqlRawAsync("SELECT set_config('app.tenant_id', '999999', true)");
        Assert.Empty(await SeriesStore.ListAsync(db, Owner));
        await tx.RollbackAsync();
    }
}
