using Decatron.Core.Interfaces;
using Decatron.Data;
using Decatron.Services.PlayerQueue;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Decatron.Tests;

/// <summary>Cola de jugadores F1 sobre la base: entrar, prioridad, llamada, !listo, plazo, partidas, espera, roles faltantes, modos, vaciar y RLS. Corre sobre decatron_schema (DECATRON_APP_CONN) y revierte.</summary>
public class PlayerQueueDbTests
{
    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
    private const long Owner = -778;

    private static JoinRequest J(string user, string? args, string source = "command", bool subVip = false, bool follower = true, string? redemption = null)
        => new("twitch", "id-" + user, user, user.ToUpperInvariant(), args, follower, subVip, source, redemption);

    [Fact(DisplayName = "Cola F5: el fin de partida de LoL no le cuenta a quien entró al grupo con la partida empezada")]
    public async Task LateJoinerKeepsMatch()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        var t0 = new DateTime(2026, 12, 17, 20, 0, 0, DateTimeKind.Utc);
        var limits = PlayerQueueTierLimits.ForTier("free");
        var s = new PlayerQueueSettings { ReadyCheckEnabled = false };
        var ch = await PlayerQueueStore.GetOrCreateChannelAsync(db, Owner, t0);
        var flex = (await PlayerQueueStore.ModesAsync(db, Owner)).Single(m => m.TemplateKey == "flex");
        await PlayerQueueStore.SetModeAsync(db, ch, s, flex.Id, t0);
        await PlayerQueueStore.OpenAsync(db, ch, t0);

        await PlayerQueueStore.JoinAsync(db, ch, s, limits, J("ana", "Ana Riot#LAS mid"), t0);
        await PlayerQueueStore.JoinAsync(db, ch, s, limits, J("beto", "Beto Riot#LAS top"), t0);
        await PlayerQueueStore.JoinAsync(db, ch, s, limits, J("caro", "Caro Riot#LAS jg"), t0.AddMinutes(10)); // partida empezada en t0+5

        var adv = await PlayerQueueStore.MatchFinishedAsync(db, ch, s, t0.AddMinutes(30), t0.AddMinutes(5));
        Assert.Equal(new[] { "ana", "beto" }, adv.Finished.Select(e => e.Login).OrderBy(x => x));
        var caro = (await PlayerQueueStore.FindActiveAsync(db, Owner, "twitch", "id-caro"))!;
        Assert.Equal((QueueStatus.Playing, 0), (caro.Status, caro.GamesThisTurn));
        Assert.Equal(2, (await PlayerQueueStore.PlaysSinceAsync(db, Owner, t0)).Count);

        // La partida siguiente sí le cuenta.
        adv = await PlayerQueueStore.MatchFinishedAsync(db, ch, s, t0.AddMinutes(60), t0.AddMinutes(35));
        Assert.Contains(adv.Finished, e => e.Login == "caro");
    }

    [Fact(DisplayName = "Cola F1: flujo completo de la cola sobre la base, aislado por tenant")]
    public async Task Flow()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        var t0 = new DateTime(2026, 12, 17, 20, 0, 0, DateTimeKind.Utc);
        var limits = PlayerQueueTierLimits.ForTier("free");
        var s = new PlayerQueueSettings { MaxSize = 4, PointsEnabled = true };

        // Canal nuevo: 8 plantillas, SoloQ activo, cerrada.
        var ch = await PlayerQueueStore.GetOrCreateChannelAsync(db, Owner, t0);
        Assert.Equal(ch.Id, (await PlayerQueueStore.GetOrCreateChannelAsync(db, Owner, t0)).Id);
        var modes = await PlayerQueueStore.ModesAsync(db, Owner);
        Assert.Equal(8, modes.Count);
        Assert.Equal("soloq", (await PlayerQueueStore.ActiveModeAsync(db, ch))!.TemplateKey);
        Assert.Equal("closed", (await PlayerQueueStore.JoinAsync(db, ch, s, limits, J("ana", "Ana Uno#LAS mid"), t0)).Code);

        // Flex (4 cupos) para probar grupo y fila; abrimos.
        var flex = modes.Single(m => m.TemplateKey == "flex");
        await PlayerQueueStore.SetModeAsync(db, ch, s, flex.Id, t0);
        await PlayerQueueStore.OpenAsync(db, ch, t0);

        // Validaciones de entrada.
        // Faltan los dos: se piden juntos en un solo mensaje.
        Assert.Equal("need_role_and_account", (await PlayerQueueStore.JoinAsync(db, ch, s, limits, J("ana", ""), t0)).Code);
        var nga = await PlayerQueueStore.JoinAsync(db, ch, s, limits, J("ana", "mid"), t0);
        Assert.Equal(("need_game_account", "mid"), (nga.Code, nga.Role));
        Assert.Equal("invalid_game_account", (await PlayerQueueStore.JoinAsync(db, ch, s, limits, J("ana", "Ana#X mid"), t0)).Code);
        Assert.Equal("invalid_role", (await PlayerQueueStore.JoinAsync(db, ch, s, limits, J("ana", "Ana Uno#LAS medi"), t0)).Code);
        Assert.Equal("need_role", (await PlayerQueueStore.JoinAsync(db, ch, s, limits, J("ana", "Ana Uno#LAS"), t0)).Code);
        s.FollowersOnly = true;
        Assert.Equal("followers_only", (await PlayerQueueStore.JoinAsync(db, ch, s, limits, J("ana", "Ana Uno#LAS mid", follower: false), t0)).Code);
        s.FollowersOnly = false;

        // Sin !listo para llenar el grupo directo: 4 cupos de Flex.
        s.ReadyCheckEnabled = false;
        foreach (var (u, r) in new[] { ("ana", "mid"), ("beto", "top"), ("caro", "jg"), ("dani", "sup") })
            Assert.Equal("ok", (await PlayerQueueStore.JoinAsync(db, ch, s, limits, J(u, $"{u} Riot#LAS {r}"), t0)).Code);
        var snap = await PlayerQueueStore.SnapshotAsync(db, ch);
        Assert.Equal(4, snap.Group.Count);
        Assert.All(snap.Group, e => Assert.Equal(QueueStatus.Playing, e.Status));
        Assert.Empty(snap.Waiting);
        Assert.Equal(0, await PlayerQueueStore.PositionAsync(db, Owner, "twitch", "id-ana"));

        // La cuenta queda guardada: ana vuelve a cambiar solo el rol sin perder lugar.
        Assert.Equal("updated", (await PlayerQueueStore.JoinAsync(db, ch, s, limits, J("ana", "adc"), t0)).Code);
        Assert.Equal("already", (await PlayerQueueStore.JoinAsync(db, ch, s, limits, J("ana", null), t0)).Code);

        // Fila: eva normal, fede normal, gabi con puntos (prioridad), hugo sub con prioridad de subs apagada (va al final).
        s.ReadyCheckEnabled = true;
        await PlayerQueueStore.JoinAsync(db, ch, s, limits, J("eva", "Eva Riot#LAS mid"), t0);
        await PlayerQueueStore.JoinAsync(db, ch, s, limits, J("fede", "Fede Riot#LAS top"), t0.AddSeconds(1));
        var gabi = await PlayerQueueStore.JoinAsync(db, ch, s, limits, J("gabi", "Gabi Riot#LAS sup", source: "points", redemption: "red-1"), t0.AddSeconds(2));
        Assert.Equal(("ok", 1), (gabi.Code, gabi.Position));
        Assert.Equal(4, (await PlayerQueueStore.JoinAsync(db, ch, s, limits, J("hugo", "Hugo Riot#LAS jg", subVip: true), t0.AddSeconds(3))).Position);
        Assert.Equal("full", (await PlayerQueueStore.JoinAsync(db, ch, s, limits, J("ines", "Ines Riot#LAS jg"), t0)).Code);
        Assert.Equal(new[] { "gabi", "eva", "fede", "hugo" }, (await PlayerQueueStore.SnapshotAsync(db, ch)).Waiting.Select(e => e.Login));

        // Mover a hugo al primer lugar; luego vuelve a su sitio.
        var hugoId = (await PlayerQueueStore.FindActiveAsync(db, Owner, "twitch", "id-hugo"))!.Id;
        Assert.Equal("ok", await PlayerQueueStore.MoveAsync(db, ch, hugoId, 0, t0));
        Assert.Equal("hugo", (await PlayerQueueStore.SnapshotAsync(db, ch)).Waiting[0].Login);
        await PlayerQueueStore.MoveAsync(db, ch, hugoId, 3, t0);

        // Partida terminada: los 4 juegan 1 partida (turno de 1) y salen; llamados los 4 de la fila con plazo.
        var t1 = t0.AddMinutes(30);
        var adv = await PlayerQueueStore.MatchFinishedAsync(db, ch, s, t1);
        Assert.Equal(4, adv.Finished.Count);
        Assert.Equal(new[] { "gabi", "eva", "fede", "hugo" }, adv.Called.Select(e => e.Login));
        Assert.All(adv.Called, e => Assert.Equal((QueueStatus.Called, t1.AddMinutes(3)), (e.Status, e.CallDeadline!.Value)));
        Assert.Equal(1, ch.MatchCounter);
        Assert.Equal(4, (await PlayerQueueStore.PlaysSinceAsync(db, Owner, t0)).Count);

        // Espera tras jugar: ana no puede volver hasta que pase 1 partida.
        var wait = await PlayerQueueStore.JoinAsync(db, ch, s, limits, J("ana", "mid"), t1);
        Assert.Equal(("wait", 1), (wait.Code, wait.WaitMatchesLeft));

        // gabi, eva y fede escriben !listo; hugo no. ana entra a la fila (sin espera apagada).
        foreach (var u in new[] { "gabi", "eva", "fede" }) Assert.Equal("ok", (await PlayerQueueStore.ReadyAsync(db, ch, "twitch", "id-" + u, t1.AddMinutes(1))).Code);
        Assert.Equal("not_called", (await PlayerQueueStore.ReadyAsync(db, ch, "twitch", "id-ana", t1)).Code);
        s.WaitAfterPlayEnabled = false;
        Assert.Equal("ok", (await PlayerQueueStore.JoinAsync(db, ch, s, limits, J("ana", "mid"), t1.AddMinutes(1))).Code);

        // Vence el plazo de hugo: pasa al final de la fila y llaman a ana.
        var exp = await PlayerQueueStore.ExpireCallsAsync(db, ch, s, t1.AddMinutes(3));
        Assert.Equal(new[] { "hugo" }, exp.Missed.Select(e => e.Login));
        Assert.Equal(new[] { "ana" }, exp.Called.Select(e => e.Login));
        snap = await PlayerQueueStore.SnapshotAsync(db, ch);
        Assert.Equal(new[] { "hugo" }, snap.Waiting.Select(e => e.Login));
        Assert.False(snap.Waiting[0].Prioritized);

        // Con tope de 1 turno perdido, ana sale si no responde.
        s.MaxMissedCalls = 1;
        exp = await PlayerQueueStore.ExpireCallsAsync(db, ch, s, t1.AddMinutes(10));
        Assert.Equal(QueueStatus.Expired, exp.Missed.Single().Status);
        Assert.Equal(new[] { "hugo" }, exp.Called.Select(e => e.Login)); // hugo vuelve a ser llamado

        // gabi sale estando en el grupo: su canje de puntos queda para devolver (no jugó); se llena con la fila (vacía).
        var leave = await PlayerQueueStore.LeaveAsync(db, ch, s, "twitch", "id-gabi", t1.AddMinutes(11));
        Assert.Equal(("ok", RedemptionStates.Refund), (leave.Code, leave.Entry!.RedemptionState));
        Assert.Equal("not_in_queue", (await PlayerQueueStore.LeaveAsync(db, ch, s, "twitch", "id-gabi", t1)).Code);

        // Roles faltantes: SoloQ no; en Flex, marcar jungle llama primero al que tenga jungle.
        await PlayerQueueStore.JoinAsync(db, ch, s, limits, J("ivan", "Ivan Riot#LAS mid"), t1.AddMinutes(12));
        await PlayerQueueStore.JoinAsync(db, ch, s, limits, J("juan", "Juan Riot#LAS jungla"), t1.AddMinutes(12).AddSeconds(1));
        // El grupo tenía hueco (salió gabi): ivan fue llamado al entrar. Sacamos a eva para abrir otro cupo con jungle faltante.
        s.RoleStrict = true;
        await PlayerQueueStore.SetMissingRolesAsync(db, ch, s, new[] { "support" }, t1.AddMinutes(13));
        await PlayerQueueStore.JoinAsync(db, ch, s, limits, J("kali", "Kali Riot#LAS mid"), t1.AddMinutes(13));
        var evaId = (await PlayerQueueStore.FindActiveAsync(db, Owner, "twitch", "id-eva"))!.Id;
        var rem = await PlayerQueueStore.RemoveAsync(db, ch, s, evaId, t1.AddMinutes(14));
        Assert.Empty(rem.Called); // estricto: nadie es support
        Assert.Equal(new[] { "juan" }, (await PlayerQueueStore.SetMissingRolesAsync(db, ch, s, new[] { "jg" }, t1.AddMinutes(15))).Select(e => e.Login));
        Assert.Empty(PlayerQueueStore.MissingOf(ch)); // el rol se cubrió

        // Modos propios: tope del plan, validación, borrar el activo vuelve al primero.
        var (code, mc) = await PlayerQueueStore.CreateModeAsync(db, Owner, new ModeInput("Minecraft", 10, true, new() { "constructor", "minero", "minero" }, true), limits, t1);
        Assert.Equal("ok", code);
        Assert.Equal(new[] { "constructor", "minero" }, PlayerQueueStore.RolesOf(mc));
        Assert.Equal("invalid_slots", (await PlayerQueueStore.CreateModeAsync(db, Owner, new ModeInput("X", 0, false, null, false), limits, t1)).Code);
        Assert.Equal("need_roles", (await PlayerQueueStore.CreateModeAsync(db, Owner, new ModeInput("X", 2, true, new(), false), limits, t1)).Code);
        for (var i = 0; i < 4; i++) await PlayerQueueStore.CreateModeAsync(db, Owner, new ModeInput("M" + i, 2, false, null, false), limits, t1);
        Assert.Equal("limit", (await PlayerQueueStore.CreateModeAsync(db, Owner, new ModeInput("Sexto", 2, false, null, false), limits, t1)).Code);
        Assert.Equal("template", await PlayerQueueStore.DeleteModeAsync(db, ch, flex.Id, t1));
        await PlayerQueueStore.SetModeAsync(db, ch, s, mc!.Id, t1);
        Assert.Equal("ok", await PlayerQueueStore.DeleteModeAsync(db, ch, mc.Id, t1));
        Assert.Equal(modes[0].Id, ch.ActiveModeId);

        // Fin del stream: vacía y cierra; el canje pendiente de quien no jugó queda para devolver.
        await PlayerQueueStore.JoinAsync(db, ch, new PlayerQueueSettings { PointsEnabled = true }, limits, J("luz", "Luz Riot#LAS mid", source: "points", redemption: "red-2"), t1.AddMinutes(20));
        await PlayerQueueStore.StreamEndedAsync(db, ch, s, t1.AddHours(2));
        Assert.False(ch.IsOpen);
        Assert.Empty((await PlayerQueueStore.SnapshotAsync(db, ch)).Waiting);
        Assert.Empty((await PlayerQueueStore.SnapshotAsync(db, ch)).Group);
        Assert.Equal(2, await db.PlayerQueueEntries.CountAsync(e => e.ChannelOwnerId == Owner && e.RedemptionState == RedemptionStates.Refund));

        // Historial: el plan gratis guarda 30 días.
        Assert.Equal(0, await PlayerQueueStore.PurgePlaysAsync(db, Owner, limits, t1.AddDays(29)));
        Assert.Equal(4, await PlayerQueueStore.PurgePlaysAsync(db, Owner, limits, t1.AddDays(31)));

        // Otro tenant no ve nada.
        await db.Database.ExecuteSqlRawAsync("select set_config('app.tenant_id', '9101', true)");
        Assert.Equal(0, await db.PlayerQueueChannels.CountAsync(x => x.ChannelOwnerId == Owner));
        Assert.Equal(0, await db.PlayerQueueEntries.CountAsync(x => x.ChannelOwnerId == Owner));

        await tx.RollbackAsync();
    }
}
