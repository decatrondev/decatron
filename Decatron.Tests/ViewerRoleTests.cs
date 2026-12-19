using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.ViewerRoles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Decatron.Tests;

/// <summary>
/// Biblioteca de sonidos F4.5a: tabla de roles de los espectadores (suscriptor con nivel, VIP, moderador, Lead Moderator).
/// Lo que no se sabe queda en null: nunca se adivina.
/// </summary>
public class ViewerRoleTests
{
    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
    private static readonly DateTime T0 = new(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);

    private static ViewerRoleChannel Ch(string? subs = null, string? vips = null, string? mods = null, DateTime? modsAt = null) =>
        new() { Platform = "twitch", BroadcasterId = "b", Enabled = true, SubsStatus = subs, VipsStatus = vips, ModsStatus = mods, ModsSyncedAt = modsAt };

    [Fact(DisplayName = "Roles F4.5a: qué se sabe y qué no (listas completas, Kick, seguidores, Lead Moderator)")]
    public void Resolve()
    {
        // Sin datos: nada se sabe
        var f = ViewerRoleRules.Resolve("twitch", false, null, null, false, false, null);
        Assert.Equal(new ViewerRoleFacts(false, null, null, null, null, null), f);
        Assert.Equal(new ViewerHighestRole("unknown", false), ViewerRoleRules.Highest(f));

        // Listas de Twitch completas: no figurar = no; seguidores confiables: no sigue
        f = ViewerRoleRules.Resolve("twitch", false, null, Ch("ok", "ok", "ok"), false, true, null);
        Assert.Equal(new ViewerRoleFacts(false, false, false, false, 0, false), f);
        Assert.Equal(new ViewerHighestRole("none", true), ViewerRoleRules.Highest(f));

        // Falta el permiso de suscriptores: la suscripción no se sabe aunque VIP y mods sí
        f = ViewerRoleRules.Resolve("twitch", false, null, Ch("missing_scope", "ok", "ok"), true, true, null);
        Assert.Null(f.SubTier);
        Assert.Equal(new ViewerHighestRole("follower", false), ViewerRoleRules.Highest(f));
        Assert.Null(ViewerRoleRules.AtLeast(f, "sub"));
        Assert.True(ViewerRoleRules.AtLeast(f, "follower"));

        // La fila manda sobre la lista
        var e = new ViewerRoleEntry { SubTier = 2, IsVip = false, IsMod = false };
        f = ViewerRoleRules.Resolve("twitch", false, e, Ch("ok", "ok", "ok"), false, true, null);
        Assert.Equal((short)2, f.SubTier);
        Assert.Equal(new ViewerHighestRole("sub", true), ViewerRoleRules.Highest(f));
        Assert.True(ViewerRoleRules.AtLeast(f, "sub"));
        Assert.True(ViewerRoleRules.AtLeast(f, "follower"));
        Assert.False(ViewerRoleRules.AtLeast(f, "vip"));

        // Un moderador cumple «suscriptor o más» aunque no se sepa su suscripción
        f = ViewerRoleRules.Resolve("twitch", false, new ViewerRoleEntry { IsMod = true }, null, false, false, null);
        Assert.True(ViewerRoleRules.AtLeast(f, "sub"));
        Assert.Null(f.LeadMod); // nunca visto con la insignia
        Assert.Equal(new ViewerHighestRole("mod", true), ViewerRoleRules.Highest(f));
        Assert.Null(ViewerRoleRules.AtLeast(f, "lead_mod"));

        // Lead Moderator: visto en el chat (tabla vieja) o por la tabla nueva
        f = ViewerRoleRules.Resolve("twitch", false, null, Ch("ok", "ok", "ok", T0.AddHours(-2)), false, true, T0.AddHours(-1));
        Assert.True(f.LeadMod); Assert.True(f.Mod);
        Assert.Equal(new ViewerHighestRole("lead_mod", true), ViewerRoleRules.Highest(f));
        // ...pero si después se supo que ya no es moderador, tampoco es Lead
        f = ViewerRoleRules.Resolve("twitch", false, new ViewerRoleEntry { IsMod = false, ModAt = T0 }, null, false, true, T0.AddHours(-1));
        Assert.False(f.LeadMod); Assert.False(f.Mod);
        f = ViewerRoleRules.Resolve("twitch", false, null, Ch("ok", "ok", "ok", T0), false, true, T0.AddHours(-1));
        Assert.False(f.LeadMod);
        // La tabla nueva apagó el Lead (mensaje con insignia de moderador sin la de Lead) después de lo visto antes
        f = ViewerRoleRules.Resolve("twitch", false, new ViewerRoleEntry { IsMod = true, ModAt = T0, IsLeadMod = false, LeadAt = T0 }, null, false, true, T0.AddHours(-1));
        Assert.False(f.LeadMod); Assert.True(f.Mod);

        // Kick: sin listas; no figurar = no se sabe; nunca Lead Moderator; seguidores nunca confiables
        f = ViewerRoleRules.Resolve("kick", false, null, new ViewerRoleChannel { Platform = "kick", SubsStatus = "ok" }, false, false, T0);
        Assert.Null(f.SubTier); Assert.Null(f.Vip); Assert.Null(f.Mod); Assert.False(f.LeadMod); Assert.Null(f.Follower);
        f = ViewerRoleRules.Resolve("kick", false, new ViewerRoleEntry { SubTier = 1, IsVip = false, IsMod = false }, null, true, false, null);
        Assert.Equal(new ViewerHighestRole("sub", true), ViewerRoleRules.Highest(f));

        // El canal es el dueño
        f = ViewerRoleRules.Resolve("twitch", true, null, null, false, false, null);
        Assert.Equal(new ViewerHighestRole("owner", true), ViewerRoleRules.Highest(f));
        Assert.True(ViewerRoleRules.AtLeast(f, "lead_mod"));

        // Canal en pausa: sus listas ya no dicen nada
        var paused = Ch("ok", "ok", "ok"); paused.Enabled = false;
        Assert.Null(ViewerRoleRules.Resolve("twitch", false, null, paused, false, false, null).SubTier);
    }

    [Fact(DisplayName = "Biblioteca F4.5b: rol que se guarda en cada uso, insignias del pedido y ajuste de Explorar")]
    public void PlayRole()
    {
        Assert.Equal((null, null), ViewerRoleRules.ForPlay(ViewerRoleFacts.Unknown));
        Assert.Equal(("owner", true), ViewerRoleRules.ForPlay(new ViewerRoleFacts(true, null, null, null, null, null)));
        Assert.Equal(("sub", false), ViewerRoleRules.ForPlay(new ViewerRoleFacts(false, null, null, false, 1, null)));
        Assert.Equal(("none", true), ViewerRoleRules.ForPlay(new ViewerRoleFacts(false, false, false, false, 0, false)));

        // Twitch: las insignias son seguras; el nivel guardado se conserva; seguidor sale de la tabla
        var table = new ViewerRoleFacts(false, null, null, null, 3, true);
        Assert.Equal(new ViewerRoleFacts(false, false, false, false, 3, true), ViewerRoleRules.MergeChat("twitch", table, false, false, false, false, true));
        Assert.Equal(("sub", true), ViewerRoleRules.ForPlay(ViewerRoleRules.MergeChat("twitch", table, false, false, false, false, true)));
        Assert.Equal(new ViewerRoleFacts(false, false, false, false, 0, true), ViewerRoleRules.MergeChat("twitch", table, false, false, false, false, false));
        Assert.Equal((short)1, ViewerRoleRules.MergeChat("twitch", ViewerRoleFacts.Unknown, false, false, false, false, true).SubTier);
        Assert.Equal(("lead_mod", true), ViewerRoleRules.ForPlay(ViewerRoleRules.MergeChat("twitch", ViewerRoleFacts.Unknown, false, true, false, false, false)));
        Assert.Equal(("owner", true), ViewerRoleRules.ForPlay(ViewerRoleRules.MergeChat("twitch", ViewerRoleFacts.Unknown, true, false, false, false, false)));
        // Kick: «suscriptor» del chat incluye og → manda la tabla; sin insignia sí es seguro que no
        Assert.Null(ViewerRoleRules.MergeChat("kick", ViewerRoleFacts.Unknown, false, false, false, false, true).SubTier);
        Assert.Equal((short)1, ViewerRoleRules.MergeChat("kick", new ViewerRoleFacts(false, false, null, null, 1, null), false, false, false, false, true).SubTier);
        Assert.Equal((short)0, ViewerRoleRules.MergeChat("kick", new ViewerRoleFacts(false, false, null, null, 1, null), false, false, false, false, false).SubTier);
        Assert.False(ViewerRoleRules.MergeChat("kick", ViewerRoleFacts.Unknown, false, true, true, false, false).LeadMod);

        Assert.Equal("and_up", Decatron.Services.SoundLibrary.BoardExploreSettings.Parse(null).RoleMode);
        Assert.Equal("only", Decatron.Services.SoundLibrary.BoardExploreSettings.Parse("{\"explore\":{\"roleMode\":\"only\"}}").RoleMode);
        Assert.Equal("and_up", Decatron.Services.SoundLibrary.BoardExploreSettings.Parse("{\"explore\":{\"roleMode\":\"x\"}}").RoleMode);
        Assert.Equal("and_up", Decatron.Services.SoundLibrary.BoardExploreSettings.Parse("no es json").RoleMode);
    }

    [Fact(DisplayName = "Roles F4.5a: comparar una lista completa, niveles de Twitch e insignias")]
    public void ListsAndTiers()
    {
        var current = new Dictionary<string, (bool Has, short Tier, bool Gift)>
        {
            ["a"] = (true, 1, false),   // sigue igual
            ["b"] = (true, 1, false),   // sube a nivel 3
            ["c"] = (true, 2, true),    // ya no está → no
            ["d"] = (false, 0, false),  // vuelve
        };
        var plan = ViewerRoleRules.PlanList(new[]
        {
            new RoleListMember("a", "a", 1), new RoleListMember("b", "b", 3), new RoleListMember("d", "d", 1, true),
            new RoleListMember("e", "e", 2), new RoleListMember("", "vacío", 1),
        }, current);
        Assert.Equal(new[] { "b", "d", "e" }, plan.Upserts.Select(m => m.UserId).OrderBy(x => x).ToArray());
        Assert.Equal(new[] { "c" }, plan.Clear.ToArray());

        Assert.Equal(1, ViewerRoleRules.TierOf("1000"));
        Assert.Equal(2, ViewerRoleRules.TierOf("2000"));
        Assert.Equal(3, ViewerRoleRules.TierOf("3000"));
        Assert.Equal(1, ViewerRoleRules.TierOf(null));
        Assert.Equal(1, ViewerRoleRules.TierFromBadge("12", null));
        Assert.Equal(2, ViewerRoleRules.TierFromBadge("2003", null));
        Assert.Equal(3, ViewerRoleRules.TierFromBadge("3000", 1));
        Assert.Equal(2, ViewerRoleRules.TierFromBadge(null, 2));
        Assert.Equal(1, ViewerRoleRules.TierFromBadge("x", null));

        Assert.True(ViewerRoleTracker.Handles("channel.subscription.end"));
        Assert.True(ViewerRoleTracker.Handles("channel.vip.remove"));
        Assert.False(ViewerRoleTracker.Handles("channel.follow"));
    }

    [Fact(DisplayName = "Roles F4.5a: listas, avisos y chat en la base; lo más nuevo gana y quitar moderador quita Lead")]
    public async Task Store()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        var b = "vr" + Guid.NewGuid().ToString("N")[..12];
        async Task<ViewerRoleEntry?> Row(string u) => await db.ViewerRoles.AsNoTracking().FirstOrDefaultAsync(r => r.BroadcasterId == b && r.UserId == u);

        // Lista completa de suscriptores
        Assert.Equal(2, await ViewerRoleStore.ApplyListAsync(db, "twitch", b, "subs", new[] { new RoleListMember("u1", "uno", 2, true), new RoleListMember("u2", "dos", 1) }, T0));
        Assert.Equal((short)2, (await Row("u1"))!.SubTier);
        Assert.True((await Row("u1"))!.SubIsGift);
        Assert.Equal("sync", (await Row("u1"))!.SubSource);

        // Un aviso nuevo (fin de la suscripción de u2) no lo pisa una lista empezada antes
        await ViewerRoleStore.SetSubAsync(db, "twitch", b, "u2", "dos", 0, null, "event", T0.AddMinutes(10));
        Assert.Equal(1, await ViewerRoleStore.ApplyListAsync(db, "twitch", b, "subs", new[] { new RoleListMember("u1", "uno", 2, true), new RoleListMember("u2", "dos", 1) }, T0.AddMinutes(5)));
        Assert.Equal((short)0, (await Row("u2"))!.SubTier);
        Assert.Null((await Row("u2"))!.SubIsGift);

        // Una lista posterior sin u1: deja de ser suscriptor
        Assert.Equal(1, await ViewerRoleStore.ApplyListAsync(db, "twitch", b, "subs", Array.Empty<RoleListMember>(), T0.AddMinutes(20)));
        Assert.Equal((short)0, (await Row("u1"))!.SubTier);

        // Chat: «founder» conserva el nivel guardado
        await ViewerRoleStore.SetSubAsync(db, "twitch", b, "u3", "tres", 3, false, "sync", T0);
        await ViewerRoleStore.SetFromChatAsync(db, "twitch", b, "u3", "tres", ViewerRoleRules.SubTierUnknownLevel, false, false, false, T0.AddMinutes(1));
        Assert.Equal((short)3, (await Row("u3"))!.SubTier);
        Assert.False((await Row("u3"))!.SubIsGift);

        // Chat de un Lead Moderator; después le quitan la moderación (aviso) y deja de ser Lead
        await ViewerRoleStore.SetFromChatAsync(db, "twitch", b, "u4", "cuatro", 1, false, true, true, T0);
        var r4 = (await Row("u4"))!;
        Assert.True(r4.IsMod); Assert.True(r4.IsLeadMod); Assert.Equal("chat", r4.ModSource);
        await ViewerRoleStore.SetModAsync(db, "twitch", b, "u4", null, false, "event", T0.AddMinutes(1));
        r4 = (await Row("u4"))!;
        Assert.False(r4.IsMod); Assert.False(r4.IsLeadMod); Assert.Equal("cuatro", r4.UserLogin);
        // Un dato viejo no revive al moderador
        await ViewerRoleStore.SetModAsync(db, "twitch", b, "u4", null, true, "sync", T0);
        Assert.False((await Row("u4"))!.IsMod);

        // Lectura completa con la tabla de canales y Lead visto
        db.ViewerRoleChannels.Add(new ViewerRoleChannel { Platform = "twitch", BroadcasterId = b, OwnerUserId = 1, Enabled = true,
            SubsStatus = "ok", VipsStatus = "ok", ModsStatus = "missing_scope", CreatedAt = T0, UpdatedAt = T0 });
        await db.SaveChangesAsync();
        var svc = new ViewerRoleService(db);
        var f = await svc.GetAsync("twitch", b, "nadie");
        Assert.Equal((short)0, f.SubTier); Assert.False(f.Vip); Assert.Null(f.Mod);
        Assert.Equal(new ViewerHighestRole("unknown", false), ViewerRoleRules.Highest(f));
        f = await svc.GetAsync("twitch", b, "u3");
        Assert.Equal(new ViewerHighestRole("sub", true), ViewerRoleRules.Highest(f)); // el chat dijo: ni VIP ni moderador
        Assert.True(ViewerRoleRules.AtLeast(f, "sub"));
        f = await svc.GetAsync("twitch", b, b);
        Assert.True(f.Owner);

        await tx.RollbackAsync();
    }
}
