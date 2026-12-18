using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.PlayerQueue;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Decatron.Tests;

/// <summary>Cola de jugadores F3: recompensa de puntos (datos que se mandan a Twitch y Kick, errores, reintentos) y canjes sobre la base.</summary>
public class PlayerQueueRewardsTests
{
    [Fact(DisplayName = "Cola F3: los ajustes de la recompensa se limpian")]
    public void RewardNormalize()
    {
        var r = PlayerQueueRewardSettings.Normalize(new PlayerQueueRewardSettings
        {
            Title = "  " + new string('a', 60) + " ", Cost = 0, Prompt = new string('b', 300), Color = "azul",
            GlobalCooldownSeconds = -5, MaxPerStream = 999999, MaxPerUserPerStream = -1,
        });
        Assert.Equal(PlayerQueueRewardSettings.MaxTitle, r.Title.Length);
        Assert.Equal(1, r.Cost);
        Assert.Equal(PlayerQueueRewardSettings.MaxPrompt, r.Prompt.Length);
        Assert.Equal("#3B82F6", r.Color);
        Assert.Equal((0, 100000, 0), (r.GlobalCooldownSeconds, r.MaxPerStream, r.MaxPerUserPerStream));

        // Los ajustes generales la incluyen y la normalizan.
        var s = PlayerQueueSettingsRules.Parse("{\"pointsEnabled\":true,\"reward\":{\"cost\":-3,\"color\":\"#00ff00\"}}");
        PlayerQueueSettingsRules.Normalize(s, PlayerQueueTierLimits.ForTier("free"));
        Assert.Equal((1, "#00ff00"), (s.Reward.Cost, s.Reward.Color));
        Assert.Contains("\"reward\"", PlayerQueueSettingsRules.Serialize(s));
    }

    [Fact(DisplayName = "Cola F3: datos de la recompensa para Twitch y Kick")]
    public void Bodies()
    {
        var r = new PlayerQueueRewardSettings { Cost = 500, MaxPerUserPerStream = 1 };
        var tw = PlayerQueueRewards.TwitchBody(r, "Unirme", "Riot ID", paused: true);
        Assert.Equal(false, tw["should_redemptions_skip_request_queue"]); // si no, no se pueden devolver los puntos
        Assert.Equal(true, tw["is_paused"]);
        Assert.Equal(true, tw["is_user_input_required"]);
        Assert.Equal(false, tw["is_max_per_stream_enabled"]);
        Assert.Equal((true, 1), ((bool)tw["is_max_per_user_per_stream_enabled"], (int)tw["max_per_user_per_stream"]));
        Assert.Equal(false, tw["is_global_cooldown_enabled"]);
        Assert.Equal(1, tw["global_cooldown_seconds"]); // Twitch rechaza 0 aunque esté apagado

        var k = PlayerQueueRewards.KickBody(r, "Unirme", "Riot ID", paused: true);
        Assert.Equal(false, k["is_enabled"]); // Kick no tiene pausa: se desactiva
        Assert.Equal(false, k["should_redemptions_skip_request_queue"]);
        Assert.Equal("Riot ID", k["description"]);
        Assert.Equal(true, PlayerQueueRewards.KickBody(r, "a", "b", paused: false)["is_enabled"]);
    }

    [Theory(DisplayName = "Cola F3: errores de la plataforma para el panel")]
    [InlineData(0, "no_token", "reauth")]
    [InlineData(0, "exception", "error")]
    [InlineData(401, null, "reauth")]
    [InlineData(400, "CREATE_CUSTOM_REWARD_DUPLICATE_REWARD", "duplicate_title")]
    [InlineData(400, "The maximum number of custom rewards has been reached", "limit")]
    [InlineData(403, "The broadcaster must have partner or affiliate status.", "not_affiliate")]
    [InlineData(500, null, "error")]
    public void Errors(int status, string? message, string expected) => Assert.Equal(expected, PlayerQueueRewards.MapError(status, message));

    [Fact(DisplayName = "Cola F3: cumplir, devolver y reintentar")]
    public void Settle()
    {
        var e = new PlayerQueueEntry { RedemptionState = RedemptionStates.Fulfill };
        PlayerQueueRewards.Settle(e, ok: true, final: false);
        Assert.Equal(RedemptionStates.Fulfilled, e.RedemptionState);

        e = new PlayerQueueEntry { RedemptionState = RedemptionStates.Refund };
        PlayerQueueRewards.Settle(e, ok: true, final: false);
        Assert.Equal(RedemptionStates.Refunded, e.RedemptionState);

        e = new PlayerQueueEntry { RedemptionState = RedemptionStates.Refund };
        for (var i = 1; i < PlayerQueueRewards.MaxTries; i++) PlayerQueueRewards.Settle(e, ok: false, final: false);
        Assert.Equal(RedemptionStates.Refund, e.RedemptionState); // sigue reintentando
        PlayerQueueRewards.Settle(e, ok: false, final: false);
        Assert.Equal(RedemptionStates.Failed, e.RedemptionState);

        e = new PlayerQueueEntry { RedemptionState = RedemptionStates.Fulfill };
        PlayerQueueRewards.Settle(e, ok: false, final: true);
        Assert.Equal(RedemptionStates.Failed, e.RedemptionState);
    }

    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
    private const long Owner = -779;

    private static JoinRequest P(string user, string? args, string redemption, string platform = "twitch")
        => new(platform, "id-" + user, user, user, args, Source: "points", RedemptionId: redemption, RewardId: "rw-1");

    [Fact(DisplayName = "Cola F3: canjes sobre la base (repetidos, rechazados, cumplir y devolver)")]
    public async Task RedemptionsOnDb()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        var t0 = new DateTime(2026, 12, 17, 21, 0, 0, DateTimeKind.Utc);
        var limits = PlayerQueueTierLimits.ForTier("free");
        var s = new PlayerQueueSettings { PointsEnabled = true, ReadyCheckEnabled = false };
        var ch = await PlayerQueueStore.GetOrCreateChannelAsync(db, Owner, t0);
        ch.TwitchRewardId = "rw-1"; ch.KickRewardId = "kw-1";
        await db.SaveChangesAsync();
        var ids = await db.PlayerQueueChannels.AsNoTracking().Where(x => x.Id == ch.Id).Select(x => new { x.TwitchRewardId, x.KickRewardId }).SingleAsync();
        Assert.Equal(("rw-1", "kw-1"), (ids.TwitchRewardId, ids.KickRewardId));

        // Cola cerrada: no entra y queda anotado para devolver; el mismo canje otra vez no se repite.
        Assert.Equal("closed", (await PlayerQueueStore.JoinAsync(db, ch, s, limits, P("ana", "Ana Uno#LAS mid", "r-0"), t0)).Code);
        Assert.NotNull(await PlayerQueueStore.RecordRejectedRedemptionAsync(db, Owner, P("ana", "Ana Uno#LAS mid", "r-0"), t0));
        Assert.Null(await PlayerQueueStore.RecordRejectedRedemptionAsync(db, Owner, P("ana", "Ana Uno#LAS mid", "r-0"), t0));
        var rejected = await db.PlayerQueueEntries.SingleAsync(e => e.ChannelOwnerId == Owner && e.RedemptionId == "r-0");
        Assert.Equal((QueueStatus.Rejected, RedemptionStates.Refund, "rw-1"), (rejected.Status, rejected.RedemptionState, rejected.RedemptionRewardId));
        Assert.Equal("duplicate", (await PlayerQueueStore.JoinAsync(db, ch, s, limits, P("ana", "Ana Uno#LAS mid", "r-0"), t0)).Code);

        // Abierta: entra con el canje pendiente; el mismo canje repetido no cambia nada.
        await PlayerQueueStore.OpenAsync(db, ch, t0);
        var ok = await PlayerQueueStore.JoinAsync(db, ch, s, limits, P("ana", "Ana Uno#LAS mid", "r-1"), t0);
        Assert.Equal("ok", ok.Code);
        Assert.Equal(("r-1", "rw-1", RedemptionStates.Pending), (ok.Entry!.RedemptionId, ok.Entry.RedemptionRewardId, ok.Entry.RedemptionState));
        Assert.Equal("duplicate", (await PlayerQueueStore.JoinAsync(db, ch, s, limits, P("ana", "Ana Uno#LAS mid", "r-1"), t0)).Code);
        Assert.Empty((await PlayerQueueStore.SnapshotAsync(db, ch)).Waiting.Where(e => e.Status == QueueStatus.Rejected));

        // Ya está y canjea otra vez: no pierde el lugar ni cambia su canje (el nuevo se devuelve aparte).
        Assert.Equal("already", (await PlayerQueueStore.JoinAsync(db, ch, s, limits, P("ana", null, "r-2"), t0)).Code);
        Assert.Equal("r-1", (await PlayerQueueStore.FindActiveAsync(db, Owner, "twitch", "id-ana"))!.RedemptionId);

        // Mismo id de canje en Kick es otro canje.
        Assert.Equal("ok", (await PlayerQueueStore.JoinAsync(db, ch, s, limits, P("beto", "Beto Uno#LAS top", "r-1", "kick"), t0)).Code);

        // Pendientes por resolver: solo el rechazado (los que esperan siguen pendientes).
        var due = await PlayerQueueStore.RedemptionsDueAsync(db, PlayerQueueRewards.MaxTries, 100);
        Assert.Contains(due, e => e.RedemptionId == "r-0" && e.ChannelOwnerId == Owner);
        Assert.DoesNotContain(due, e => e.RedemptionId == "r-1" && e.ChannelOwnerId == Owner);

        // Sale sin jugar: los puntos se devuelven.
        await PlayerQueueStore.LeaveAsync(db, ch, s, "kick", "id-beto", t0);
        Assert.Contains(await PlayerQueueStore.RedemptionsDueAsync(db, PlayerQueueRewards.MaxTries, 100),
            e => e.ChannelOwnerId == Owner && e.Platform == "kick" && e.RedemptionState == RedemptionStates.Refund);

        // Ya se intentó demasiadas veces: no vuelve a salir.
        rejected.RedemptionTries = PlayerQueueRewards.MaxTries;
        await db.SaveChangesAsync();
        Assert.DoesNotContain(await PlayerQueueStore.RedemptionsDueAsync(db, PlayerQueueRewards.MaxTries, 100), e => e.Id == rejected.Id);

        await tx.RollbackAsync();
    }
}
