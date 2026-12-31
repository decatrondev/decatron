using Decatron.Core.Interfaces;
using Decatron.Data;
using Decatron.Services.Series;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Decatron.Tests;

/// <summary>Series S4: clave de la puerta del servidor y a quién deja entrar.</summary>
public class SeriesGateTests
{
    private const long Owner = -781;
    private static readonly DateTime T0 = new(2026, 12, 29, 20, 0, 0, DateTimeKind.Utc);
    private static SeriesPerson P(int n, string login) => new(-1200 - n, "twitch", login, login, new[] { login }, n.ToString("x32"), "MC_" + login);

    [Fact(DisplayName = "Puerta: la clave tiene forma propia y solo se acepta como Bearer")]
    public void Keys()
    {
        var k = SeriesGate.NewKey();
        Assert.Equal(k, SeriesGate.ReadKey("Bearer " + k));
        Assert.NotEqual(k, SeriesGate.NewKey());
        Assert.Equal(64, SeriesGate.Hash(k).Length);
        foreach (var bad in new[] { null, "", k, "Bearer ", "Bearer dsg_corta", "Basic " + k, "Bearer " + k + "x", "Bearer x' OR 1=1" }) Assert.Null(SeriesGate.ReadKey(bad));
    }

    [Fact(DisplayName = "Puerta: el pase es de una cuenta y una serie, y solo cuenta si sigue aceptada")]
    public void Passes()
    {
        var p = new SeriesPasses(new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()));
        Assert.Empty(p.Among(1, new[] { "ana", "beto" }));
        p.Give(1, "ana");
        p.Give(1, "expulsado");
        Assert.Equal(new[] { "ana" }, p.Among(1, new[] { "ana", "beto" }));
        Assert.Empty(p.Among(2, new[] { "ana", "beto" }));
        // Cerrar el juego devuelve solo ese pase; devolverlo dos veces no falla
        p.Give(1, "beto");
        p.Drop(1, "ana");
        p.Drop(1, "ana");
        Assert.Equal(new[] { "beto" }, p.Among(1, new[] { "ana", "beto" }));
        Assert.True(SeriesPasses.Ttl.TotalSeconds > SeriesPasses.RenewSeconds * 3);
    }

    [Fact(DisplayName = "Puerta: mensajes propios, limpios, con datos y colores; los vacíos quedan de fábrica")]
    public void Messages()
    {
        Assert.Null(SeriesGateMessages.Write(null));
        Assert.Null(SeriesGateMessages.Write(new() { NoPass = "  \n " }));
        Assert.Null(SeriesGateMessages.ForGate(null, "Islas", "ana", "abc"));
        Assert.Null(SeriesGateMessages.ForGate("{roto", "Islas", "ana", "abc"));
        var json = SeriesGateMessages.Write(new() { NoPass = "§lEntra a &a{serie}\n{jugador}, usa {launcher}", NotMember = "{canal}: {CODIGO} {otro} R&B", Removed = string.Join('\n', Enumerable.Repeat("x", 20)) });
        Assert.Equal("&lEntra a &a{serie}\n{jugador}, usa {launcher}", SeriesGateMessages.Read(json).NoPass);
        Assert.Equal(SeriesGateMessages.MaxLines, SeriesGateMessages.Read(json).Removed.Split('\n').Length);
        Assert.Equal(SeriesGateMessages.MaxLength, SeriesGateMessages.Read(SeriesGateMessages.Write(new() { Inactive = new string('a', 900) })).Inactive.Length);
        // Un nombre con «&c» o «§c» no cambia el color; el color sigue en la línea siguiente
        var m = SeriesGateMessages.ForGate(json, "Is&clas§c", "ana", "abc")!;
        Assert.Equal("§lEntra a §aIs&clasc\n§a{player}, usa {launcher}", m["noPass"]);
        Assert.Equal("ana: abc {otro} R&B", m["notMember"]);
        Assert.False(m.ContainsKey("inactive"));
        Assert.Equal("§a§lx\n§a§ly§r\nz", SeriesGateMessages.ForGate(SeriesGateMessages.Write(new() { Removed = "&a&lx\ny&r\nz" }), "", "", "")!["removed"]);
        // Un panel abierto desde antes no los manda: se conservan
        var s = new Decatron.Core.Models.GameSeries { GateMessages = json };
        Assert.Null(SeriesRules.Apply(s, new SeriesInput { Name = "Islas" }));
        Assert.Equal(json, s.GateMessages);
        Assert.Null(SeriesRules.Apply(s, new SeriesInput { Name = "Islas", GateMessages = new() }));
        Assert.Null(s.GateMessages);
    }

    [Fact(DisplayName = "Puerta S4: lista de jugadores, cambio de clave y aislamiento, sobre la base")]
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
        var s = (await SeriesStore.CreateAsync(db, Owner, new SeriesInput { Name = "Puerta", MaxPlayers = 5, McVersion = "26.4.1", Entry = new SeriesEntry { AllowNames = "ana,beto" } }, free, T0)).Series!;

        // Clave: la nueva reemplaza a la anterior; en la base solo queda la huella
        var (k1, _) = await SeriesGate.RenewAsync(db, s.Id, T0);
        var (k2, gate) = await SeriesGate.RenewAsync(db, s.Id, T0);
        Assert.Null(await SeriesGate.FindSeriesAsync(db, k1));
        Assert.Equal(s.Id, (await SeriesGate.FindSeriesAsync(db, k2))!.Id);
        Assert.DoesNotContain(k2, gate.KeyHash);
        Assert.Equal(k2[^4..], gate.KeyHint);

        // Borrador: nadie. Abierta: solo aceptados. Cerrada a solicitudes: siguen jugando. Terminada: nadie
        await SeriesStore.MoveAsync(db, s, "open", free, T0);
        var ana = await SeriesStore.RequestAsync(db, s, P(1, "ana"), SeriesCheck.Pass, null, T0);
        await SeriesStore.RequestAsync(db, s, P(2, "beto"), SeriesCheck.Pass, null, T0);
        Assert.Equal("pending", (await SeriesStore.RequestAsync(db, s, P(3, "caro"), SeriesCheck.Pass, null, T0)).Code);
        Assert.Equal(new[] { P(1, "").McUuid, P(2, "").McUuid }, await SeriesGate.PlayersAsync(db, s));
        await SeriesStore.MoveAsync(db, s, "closed", free, T0);
        Assert.Equal(2, (await SeriesGate.PlayersAsync(db, s)).Count);
        await SeriesStore.DecideAsync(db, s, ana.Member!.Id, "remove", 9, T0);
        Assert.Equal(new[] { P(2, "").McUuid }, await SeriesGate.PlayersAsync(db, s));
        await SeriesStore.BlockAsync(db, Owner, new[] { "duena" }, null, "beto", null, 9, T0);
        Assert.Empty(await SeriesGate.PlayersAsync(db, s));
        await SeriesStore.UnblockAsync(db, Owner, (await SeriesStore.BlocksAsync(db, Owner))[0].Id);
        await SeriesStore.DecideAsync(db, s, ana.Member.Id, "accept", 9, T0);
        await SeriesStore.MoveAsync(db, s, "ended", free, T0);
        Assert.Empty(await SeriesGate.PlayersAsync(db, s));

        // Los mensajes propios sobreviven a cambiar la clave: son de la serie
        Assert.Equal("ok", await SeriesStore.UpdateAsync(db, s, new SeriesInput { Name = "Puerta", MaxPlayers = 5, McVersion = "26.4.1", GateMessages = new() { NoPass = "&aHola" } }, null, T0));
        db.ChangeTracker.Clear();
        Assert.Equal("§aHola", SeriesGateMessages.ForGate((await SeriesGate.FindSeriesAsync(db, k2))!.GateMessages, "", "", "")!["noPass"]);

        // Señal del servidor: se guarda limpia y caduca
        Assert.Equal(1, await SeriesGate.SeenAsync(db, s.Id, new SeriesGateReport("0.1.0", "26.4.1<script>", "fabric", 99999), T0));
        var g = (await SeriesGate.FindAsync(db, s.Id))!;
        Assert.Equal(("0.1.0", "26.4.1script", "fabric", (short)9999), (g.ModVersion, g.McVersion, g.Loader, g.Online));
        Assert.True(SeriesGate.IsConnected(g, T0.AddSeconds(60)));
        Assert.False(SeriesGate.IsConnected(g, T0.AddSeconds(90)));

        // Otro tenant no la ve; al quitarla o borrar la serie, la clave muere
        await db.Database.ExecuteSqlRawAsync("SELECT set_config('app.tenant_id', '2', false)");
        Assert.Null(await SeriesGate.FindSeriesAsync(db, k2));
        await db.Database.ExecuteSqlRawAsync("SELECT set_config('app.tenant_id', '1', false)");
        Assert.NotNull(await SeriesGate.FindSeriesAsync(db, k2));
        await SeriesGate.RemoveAsync(db, s.Id);
        Assert.Null(await SeriesGate.FindSeriesAsync(db, k2));
        await tx.RollbackAsync();
    }
}
