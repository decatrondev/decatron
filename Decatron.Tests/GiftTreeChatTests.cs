using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.GiftTree;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Decatron.Tests;

/// <summary>Árbol de regalos A7: mensajes al chat (recordatorios, inicio del directo, regalo, apertura, textos y validación) y no repetir en la base.</summary>
public class GiftTreeChatTests
{
    // Lima (UTC-5), desbloqueo a medianoche: el día 14 se abre el 2026-12-14 05:00 UTC
    private static GiftTreeEvent Ev() => new() { Id = 1, Year = 2026, TimeZone = "America/Lima", Status = "active", FirstDay = 1, LastDay = 25, Month = 12 };
    private static readonly DateTime Unlock14 = new(2026, 12, 14, 5, 0, 0, DateTimeKind.Utc);

    [Fact(DisplayName = "Árbol A7: recordatorios a su hora, dentro del margen, el más cercano si coinciden y nunca de un día ya abierto")]
    public void Reminders()
    {
        var ev = Ev();
        var s = new GiftTreeSettings { RemindersEnabled = true, ReminderHours = new() { 3, 1 }, Chat = new() { ReminderGraceMinutes = 15 } };

        Assert.Empty(GiftTreeChatRules.DueReminders(ev, s, Unlock14.AddHours(-3).AddMinutes(-1)));
        Assert.Equal(new[] { (14, 3) }, GiftTreeChatRules.DueReminders(ev, s, Unlock14.AddHours(-3)).Select(r => (r.Day, r.Hours)));
        // Directo que empieza 10 minutos tarde: sale igual; a los 15 ya no
        Assert.Single(GiftTreeChatRules.DueReminders(ev, s, Unlock14.AddHours(-3).AddMinutes(10)));
        Assert.Empty(GiftTreeChatRules.DueReminders(ev, s, Unlock14.AddHours(-3).AddMinutes(15)));
        Assert.Equal("14:1", GiftTreeChatRules.DueReminders(ev, s, Unlock14.AddHours(-1)).Single().RefKey);

        // Margen 0: igual hay 2 minutos (el servicio revisa cada minuto)
        s.Chat.ReminderGraceMinutes = 0;
        Assert.Single(GiftTreeChatRules.DueReminders(ev, s, Unlock14.AddHours(-1).AddSeconds(90)));

        // Dos horas que coinciden con un margen largo: solo la más cercana al desbloqueo
        s.ReminderHours = new() { 2, 1 }; s.Chat.ReminderGraceMinutes = 120;
        Assert.Equal(1, GiftTreeChatRules.DueReminders(ev, s, Unlock14.AddMinutes(-50)).Single().Hours);

        // Apagado, o el día ya se abrió
        s.RemindersEnabled = false;
        Assert.Empty(GiftTreeChatRules.DueReminders(ev, s, Unlock14.AddHours(-1)));
        s.RemindersEnabled = true;
        Assert.DoesNotContain(GiftTreeChatRules.DueReminders(ev, s, Unlock14.AddMinutes(1)), r => r.Day == 14);

        // {hours} con atraso: se redondea a lo que falta de verdad, nunca menos de 1
        Assert.Equal(3, GiftTreeChatRules.HoursLeft(ev, 14, Unlock14.AddHours(-3).AddMinutes(10)));
        Assert.Equal(1, GiftTreeChatRules.HoursLeft(ev, 14, Unlock14.AddMinutes(-5)));
    }

    [Fact(DisplayName = "Árbol A7: recordatorio al empezar el directo, a los X minutos y no al instante; nada después del último día")]
    public void StreamStart()
    {
        var ev = Ev();
        var started = new DateTime(2026, 12, 13, 22, 0, 0, DateTimeKind.Utc);
        var s = new GiftTreeSettings { Chat = new() { StartEnabled = true, StartDelayMinutes = 10, ReminderGraceMinutes = 15 } };
        Assert.False(GiftTreeChatRules.StartDue(ev, s, started, started));
        Assert.False(GiftTreeChatRules.StartDue(ev, s, started, started.AddMinutes(9)));
        Assert.True(GiftTreeChatRules.StartDue(ev, s, started, started.AddMinutes(10)));
        Assert.True(GiftTreeChatRules.StartDue(ev, s, started, started.AddMinutes(24)));
        Assert.False(GiftTreeChatRules.StartDue(ev, s, started, started.AddMinutes(25)));
        Assert.False(GiftTreeChatRules.StartDue(ev, s, null, started.AddMinutes(10)));
        s.Chat.StartEnabled = false;
        Assert.False(GiftTreeChatRules.StartDue(ev, s, started, started.AddMinutes(10)));
        // Después de abrirse el día 25 el árbol ya cerró
        s.Chat.StartEnabled = true;
        var late = new DateTime(2026, 12, 26, 1, 0, 0, DateTimeKind.Utc);
        Assert.False(GiftTreeChatRules.StartDue(ev, s, late, late.AddMinutes(10)));
        Assert.Equal("202612132200", GiftTreeChatRules.StartRefKey(started));
    }

    [Fact(DisplayName = "Árbol A7: textos con variables, por defecto según idioma, una línea y largo del chat")]
    public void Render()
    {
        var v = new Dictionary<string, string> { ["hours"] = "3", ["day"] = "14", ["url"] = "https://decatron.net/tree/ana" };
        Assert.Equal("🎄 En 3 horas se abren los regalos del día 14. Deja el tuyo: https://decatron.net/tree/ana",
            GiftTreeChatRules.Render("", GiftTreeChatKinds.Reminder, "es", v));
        Assert.StartsWith("🎄 Gifts for day 14 open in 3 hours", GiftTreeChatRules.Render(null, GiftTreeChatKinds.Reminder, "en-US", v));
        // Plantilla propia: variables sin importar mayúsculas, saltos de línea a una línea, una variable de otro mensaje queda tal cual
        Assert.Equal("Faltan 3 h para el día 14 {user}", GiftTreeChatRules.Render("Faltan {HOURS} h\npara el día {day} {user}", GiftTreeChatKinds.Reminder, "es", v));
        Assert.Equal(GiftTreeChatRules.MaxChatLength, GiftTreeChatRules.Render(new string('a', 300) + "{url}{url}{url}{url}{url}{url}{url}{url}", GiftTreeChatKinds.Reminder, "es", v).Length);

        var goal = new GiftTreeGoal { Threshold = 30, DecorationKey = "snowman" };
        Assert.Equal("Muñeco de nieve", GiftTreeChatRules.DecorationName(goal, "es"));
        Assert.Equal("Snowman", GiftTreeChatRules.DecorationName(goal, "en"));
        goal.Label = " Frosty ";
        Assert.Equal("Frosty", GiftTreeChatRules.DecorationName(goal, "es"));
        Assert.Equal("anónimo", GiftTreeChatRules.Anonymous("es"));

        var s = new GiftTreeSettings { ReminderMessage = "r", Chat = new() { GoalMessage = "g", OpeningSummaryMessage = "o" } };
        Assert.Equal("r", GiftTreeChatRules.Template(s, GiftTreeChatKinds.Reminder));
        Assert.Equal("g", GiftTreeChatRules.Template(s, GiftTreeChatKinds.Goal));
        Assert.Equal("o", GiftTreeChatRules.Template(s, GiftTreeChatKinds.OpeningSummary));
        Assert.All(GiftTreeChatKinds.All, k => Assert.False(string.IsNullOrEmpty(GiftTreeChatRules.DefaultText(k, "es"))));
        Assert.All(GiftTreeChatKinds.All, k => Assert.False(string.IsNullOrEmpty(GiftTreeChatRules.DefaultText(k, "en"))));
    }

    [Fact(DisplayName = "Árbol A7: qué regalos se anuncian y resumen de aperturas desde N regalos")]
    public void GiftsAndOpenings()
    {
        var c = new GiftTreeChatSettings { GiftMinUsd = 5, OpeningSummaryFrom = 3 };
        Assert.True(GiftTreeChatRules.ShouldAnnounceGift(c, new GiftTreeGift { AmountUsd = 5 }));
        Assert.False(GiftTreeChatRules.ShouldAnnounceGift(c, new GiftTreeGift { AmountUsd = 4.99m }));
        Assert.False(GiftTreeChatRules.ShouldAnnounceGift(c, new GiftTreeGift { AmountUsd = 50, Hidden = true }));
        Assert.False(GiftTreeChatRules.ShouldAnnounceGift(c, new GiftTreeGift { AmountUsd = 50, TestMode = true }));
        c.GiftEnabled = false;
        Assert.False(GiftTreeChatRules.ShouldAnnounceGift(c, new GiftTreeGift { AmountUsd = 50 }));

        var two = new[] { new GiftTreeGift { Id = 1, Day = 4 }, new GiftTreeGift { Id = 2, Day = 3 }, new GiftTreeGift { Id = 3, Day = 3, Hidden = true } };
        var lines = GiftTreeChatRules.PlanOpenings(c, two);
        Assert.Equal(new long[] { 2, 1 }, lines.Select(l => l.Gift!.Id)); // por día; el oculto no se anuncia

        var many = Enumerable.Range(1, 5).Select(i => new GiftTreeGift { Id = i, Day = (short)(i <= 3 ? 5 : 6) }).ToList();
        var summary = GiftTreeChatRules.PlanOpenings(c, many);
        Assert.Equal(new[] { (5, 3), (6, 2) }, summary.Select(l => (l.Day, l.Count)));
        Assert.All(summary, l => Assert.Null(l.Gift));
    }

    [Fact(DisplayName = "Árbol A7: validación de los ajustes del chat")]
    public void Validate()
    {
        Assert.Null(GiftTreeChatRules.Validate(new GiftTreeChatSettings()));
        Assert.Equal("invalid_chat_cooldown", GiftTreeChatRules.Validate(new GiftTreeChatSettings { CooldownSeconds = 61 }));
        Assert.Equal("invalid_chat_grace", GiftTreeChatRules.Validate(new GiftTreeChatSettings { ReminderGraceMinutes = -1 }));
        Assert.Equal("invalid_chat_start_delay", GiftTreeChatRules.Validate(new GiftTreeChatSettings { StartDelayMinutes = 0 }));
        Assert.Equal("invalid_chat_summary", GiftTreeChatRules.Validate(new GiftTreeChatSettings { OpeningSummaryFrom = 1 }));
        Assert.Equal("invalid_chat_min", GiftTreeChatRules.Validate(new GiftTreeChatSettings { GiftMinUsd = -1 }));
        Assert.Equal("chat_message_too_long", GiftTreeChatRules.Validate(new GiftTreeChatSettings { StarMessage = new string('x', 301) }));
        // Llega por los ajustes del evento y se normaliza
        var ev = new GiftTreeEvent();
        Assert.Equal("invalid_chat_cooldown", GiftTreeSettingsRules.Validate(new GiftTreeEventInput { Settings = new GiftTreeSettings { Chat = new() { CooldownSeconds = 99 } } }, ev));
        var n = GiftTreeSettingsRules.Normalize(new GiftTreeSettings { Chat = new() { GiftMessage = "  hola  " } });
        Assert.Equal("hola", n.Chat.GiftMessage);
        // Un evento guardado antes de A7 (sin «chat») lee los valores por defecto
        var old = GiftTreeSettingsRules.Parse("{\"remindersEnabled\":true}");
        Assert.True(old.Chat.Twitch && old.Chat.Kick && old.Chat.GiftEnabled && !old.Chat.StartEnabled);
        Assert.Equal(10, old.Chat.StartDelayMinutes);
    }

    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");

    [Fact(DisplayName = "Árbol A7 en la base: un mensaje programado se anota una sola vez por plataforma")]
    public async Task Db()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        await using var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        await using var tx = await c.BeginTransactionAsync();
        await using var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);

        var ev = await GiftTreeStore.GetOrCreateEventAsync(db, -781, "test-arbol-a7", 2026, "UTC", "USD", new DateTime(2026, 12, 13, 0, 0, 0, DateTimeKind.Utc));
        Assert.True(await GiftTreeChatService.ClaimAsync(db, ev.Id, "reminder", "twitch", "14:3", default));
        Assert.False(await GiftTreeChatService.ClaimAsync(db, ev.Id, "reminder", "twitch", "14:3", default));
        Assert.True(await GiftTreeChatService.ClaimAsync(db, ev.Id, "reminder", "kick", "14:3", default));
        Assert.True(await GiftTreeChatService.ClaimAsync(db, ev.Id, "reminder", "twitch", "14:1", default));
        Assert.True(await GiftTreeChatService.ClaimAsync(db, ev.Id, "goal", "twitch", "30", default));
        Assert.Equal(4, await db.GiftTreeChatSent.CountAsync(x => x.EventId == ev.Id));
        await tx.RollbackAsync();
    }
}
