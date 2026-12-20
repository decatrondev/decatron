using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Services.Accounts;
using Decatron.Services.Platforms.Kick;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.GiftTree
{
    /// <summary>
    /// El Árbol de regalos en el chat (A7), Twitch y Kick:
    /// <list type="bullet">
    /// <item>Cada minuto: recordatorios «en X horas se abren los regalos del día N» y el recordatorio unos minutos después de empezar el directo.</item>
    /// <item>Al pagarse un regalo: aviso de regalo, de estrella y de metas alcanzadas. Al abrirse: aviso de apertura (o un resumen si se abren muchos).</item>
    /// </list>
    /// Todo sale solo en las plataformas donde el canal está en vivo y con el bot habilitado. Los mensajes programados y las metas se anotan
    /// en gift_tree_chat_sent para no repetirlos tras un reinicio. Los mensajes de un canal van en fila con la espera configurada.
    /// Nada de esto rompe el pago ni la apertura: corre aparte y solo registra los errores.
    /// </summary>
    public sealed class GiftTreeChatService : BackgroundService
    {
        private const long MainTenant = 1;

        private readonly IServiceScopeFactory _scopes;
        private readonly IMessageSender _sender;
        private readonly IStreamStatusService _streamStatus;
        private readonly TwitchApiService _twitch;
        private readonly KickLiveStatus _kickLive;
        private readonly AccountChannelResolver _accounts;
        private readonly IConfiguration _config;
        private readonly ILogger<GiftTreeChatService> _logger;
        private readonly ConcurrentDictionary<long, Lane> _lanes = new();
        // Inicio del directo de Twitch (id del canal → id del directo e inicio): se pide a Helix una vez por directo
        private readonly ConcurrentDictionary<string, (DateTime StartedAt, DateTime CheckedAt)> _twitchStarts = new();

        private sealed class Lane
        {
            public readonly object Lock = new();
            public Task Tail = Task.CompletedTask;
        }

        /// <summary>Un canal donde escribir: plataforma, nombre para el envío (login de Twitch o id de Kick) y su estado.</summary>
        public sealed record Target(string Platform, string Channel, bool BotEnabled, bool? Live, DateTime? StartedAt);

        public GiftTreeChatService(IServiceScopeFactory scopes, IMessageSender sender, IStreamStatusService streamStatus, TwitchApiService twitch,
            KickLiveStatus kickLive, AccountChannelResolver accounts, IConfiguration config, ILogger<GiftTreeChatService> logger)
        {
            _scopes = scopes; _sender = sender; _streamStatus = streamStatus; _twitch = twitch; _kickLive = kickLive;
            _accounts = accounts; _config = config; _logger = logger;
        }

        private string PublicBase => (_config["GiftTree:PublicBaseUrl"] ?? "https://decatron.net").TrimEnd('/');

        /// <summary>Mismo criterio de lanzamiento por etapas que la página pública (Enabled o PreviewUserIds).</summary>
        private bool Available(long ownerId)
        {
            if ((TenantAmbient.Current ?? MainTenant) != MainTenant) return false;
            var s = _config.GetSection("GiftTree");
            if (s.GetValue<bool>("Enabled")) return true;
            return s.GetSection("PreviewUserIds").GetChildren().Any(c => long.TryParse(c.Value, out var id) && id == ownerId);
        }

        // ================================================================ Cada minuto

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(75), stoppingToken); } catch (OperationCanceledException) { return; }
            while (!stoppingToken.IsCancellationRequested)
            {
                try { await TickAsync(DateTime.UtcNow, stoppingToken); }
                // Un tiempo agotado de HttpClient también es OperationCanceledException: solo se deja pasar el apagado real.
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested) { _logger.LogError(ex, "[GiftTree] Error en los recordatorios del chat"); }
                try { await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken); } catch (OperationCanceledException) { return; }
            }
        }

        private async Task TickAsync(DateTime now, CancellationToken ct)
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<DecatronDbContext>();
            var events = await db.GiftTreeEvents.AsNoTracking().Where(e => e.Status == "active").ToListAsync(ct);
            foreach (var ev in events)
            {
                if (!Available(ev.ChannelOwnerId)) continue;
                var s = GiftTreeSettingsRules.Parse(ev.Settings);
                var chat = s.Chat ?? new GiftTreeChatSettings();
                var reminders = GiftTreeChatRules.DueReminders(ev, s, now);
                if (reminders.Count == 0 && !chat.StartEnabled) continue;
                try
                {
                    var targets = (await TargetsAsync(scope.ServiceProvider, ev, chat, needStart: chat.StartEnabled))
                        .Where(t => t.BotEnabled && t.Live == true).ToList();
                    if (targets.Count == 0) continue;
                    var lang = await LanguageAsync(db, ev.ChannelOwnerId, ct);
                    var url = PublicUrl(ev);

                    foreach (var r in reminders)
                    {
                        if (s.Chat?.ReminderOnlyWithGifts == true &&
                            !await db.GiftTreeGifts.AsNoTracking().AnyAsync(g => g.EventId == ev.Id && g.Day == r.Day && !g.TestMode && g.Status == GiftStatus.Paid, ct))
                            continue;
                        var text = GiftTreeChatRules.Render(GiftTreeChatRules.Template(s, GiftTreeChatKinds.Reminder), GiftTreeChatKinds.Reminder, lang, new Dictionary<string, string>
                        {
                            ["hours"] = GiftTreeChatRules.HoursLeft(ev, r.Day, now).ToString(CultureInfo.InvariantCulture),
                            ["day"] = r.Day.ToString(CultureInfo.InvariantCulture),
                            ["url"] = url,
                        });
                        foreach (var t in targets)
                            if (await ClaimAsync(db, ev.Id, GiftTreeChatKinds.Reminder, t.Platform, r.RefKey, ct))
                                Enqueue(ev.Id, chat.CooldownSeconds, new[] { (t, text) });
                    }

                    if (chat.StartEnabled)
                        foreach (var t in targets.Where(t => GiftTreeChatRules.StartDue(ev, s, t.StartedAt, now)))
                        {
                            if (!await ClaimAsync(db, ev.Id, GiftTreeChatKinds.Start, t.Platform, GiftTreeChatRules.StartRefKey(t.StartedAt!.Value), ct)) continue;
                            var count = await db.GiftTreeGifts.AsNoTracking()
                                .CountAsync(g => g.EventId == ev.Id && !g.TestMode && (g.Status == GiftStatus.Paid || g.Status == GiftStatus.Opened), ct);
                            var text = GiftTreeChatRules.Render(chat.StartMessage, GiftTreeChatKinds.Start, lang, new Dictionary<string, string>
                            {
                                ["count"] = count.ToString(CultureInfo.InvariantCulture),
                                ["day"] = GiftTreeRules.CurrentDay(ev, now).ToString(CultureInfo.InvariantCulture),
                                ["url"] = url,
                            });
                            Enqueue(ev.Id, chat.CooldownSeconds, new[] { (t, text) });
                        }
                }
                // Un tiempo agotado de HttpClient también es OperationCanceledException: solo se deja pasar el apagado real.
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    _logger.LogError(ex, "[GiftTree] Error en los recordatorios del chat del evento {Event}", ev.Id);
                }
            }
        }

        // ================================================================ Regalo pagado y aperturas

        /// <summary>Regalo pagado: aviso de regalo, de estrella y de metas. Si se abrió al instante (día pasado), también la apertura, en ese orden.</summary>
        public void GiftPaid(PaidResult paid)
        {
            if (paid.AlreadyPaid) return;
            var giftId = paid.Gift.Id;
            var stole = paid.StoleStar;
            Run(async (sp, db, ct) =>
            {
                var g = await db.GiftTreeGifts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == giftId, ct);
                if (g == null || g.TestMode) return;
                var ev = await db.GiftTreeEvents.AsNoTracking().FirstAsync(e => e.Id == g.EventId, ct);
                if (!Available(ev.ChannelOwnerId)) return;
                var s = GiftTreeSettingsRules.Parse(ev.Settings);
                var chat = s.Chat ?? new GiftTreeChatSettings();
                var targets = await LiveTargetsAsync(sp, ev, chat);
                if (targets.Count == 0) return;
                var lang = await LanguageAsync(db, ev.ChannelOwnerId, ct);
                var url = PublicUrl(ev);
                var messages = new List<string>();
                var user = g.Anonymous ? GiftTreeChatRules.Anonymous(lang) : g.DonorDisplay;
                var amount = GiftTreeOverlayRules.FormatAmount(g.Amount, g.Currency);

                if (GiftTreeChatRules.ShouldAnnounceGift(chat, g))
                    messages.Add(GiftTreeChatRules.Render(chat.GiftMessage, GiftTreeChatKinds.Gift, lang, new Dictionary<string, string>
                    { ["user"] = user, ["amount"] = amount, ["day"] = g.Day.ToString(CultureInfo.InvariantCulture), ["url"] = url }));

                if (stole && ev.StarEnabled && chat.StarEnabled && !g.Hidden)
                    messages.Add(GiftTreeChatRules.Render(chat.StarMessage, GiftTreeChatKinds.Star, lang, new Dictionary<string, string>
                    { ["user"] = user, ["amount"] = amount, ["url"] = url }));

                foreach (var m in messages) Enqueue(ev.Id, chat.CooldownSeconds, targets.Select(t => (t, m)).ToArray());

                if (s.AnnounceGoals)
                {
                    var paidAfter = await db.GiftTreeGifts.AsNoTracking()
                        .CountAsync(x => x.EventId == ev.Id && !x.TestMode && (x.Status == GiftStatus.Paid || x.Status == GiftStatus.Opened), ct);
                    var goals = await db.GiftTreeGoals.AsNoTracking().Where(x => x.EventId == ev.Id).ToListAsync(ct);
                    foreach (var goal in GiftTreeOverlayRules.GoalsCrossed(goals, paidAfter - 1, paidAfter))
                    {
                        var text = GiftTreeChatRules.Render(chat.GoalMessage, GiftTreeChatKinds.Goal, lang, new Dictionary<string, string>
                        {
                            ["count"] = goal.Threshold.ToString(CultureInfo.InvariantCulture),
                            ["decoration"] = GiftTreeChatRules.DecorationName(goal, lang),
                            ["url"] = url,
                        });
                        foreach (var t in targets)
                            if (await ClaimAsync(db, ev.Id, GiftTreeChatKinds.Goal, t.Platform, goal.Threshold.ToString(CultureInfo.InvariantCulture), ct))
                                Enqueue(ev.Id, chat.CooldownSeconds, new[] { (t, text) });
                    }
                }

                if (g.Status == GiftStatus.Opened && s.AnnounceOpenings)
                    await AnnounceOpeningsAsync(db, ev, s, targets, lang, new[] { g }, ct);
            }, "pago");
        }

        /// <summary>Regalos abiertos (a mano desde la página o solos al desbloquearse el día).</summary>
        public void Opened(IReadOnlyCollection<long> giftIds)
        {
            if (giftIds.Count == 0) return;
            var ids = giftIds.ToList();
            Run(async (sp, db, ct) =>
            {
                var gifts = await db.GiftTreeGifts.AsNoTracking().Where(g => ids.Contains(g.Id)).ToListAsync(ct);
                foreach (var byEvent in gifts.GroupBy(g => g.EventId))
                {
                    var ev = await db.GiftTreeEvents.AsNoTracking().FirstOrDefaultAsync(e => e.Id == byEvent.Key, ct);
                    if (ev == null || !Available(ev.ChannelOwnerId)) continue;
                    var s = GiftTreeSettingsRules.Parse(ev.Settings);
                    if (!s.AnnounceOpenings) continue;
                    var targets = await LiveTargetsAsync(sp, ev, s.Chat ?? new GiftTreeChatSettings());
                    if (targets.Count == 0) continue;
                    var lang = await LanguageAsync(db, ev.ChannelOwnerId, ct);
                    await AnnounceOpeningsAsync(db, ev, s, targets, lang, byEvent.ToList(), ct);
                }
            }, "apertura");
        }

        private Task AnnounceOpeningsAsync(DecatronDbContext db, GiftTreeEvent ev, GiftTreeSettings s, List<Target> targets, string lang,
            IReadOnlyCollection<GiftTreeGift> opened, CancellationToken ct)
        {
            var chat = s.Chat ?? new GiftTreeChatSettings();
            var url = PublicUrl(ev);
            foreach (var line in GiftTreeChatRules.PlanOpenings(chat, opened))
            {
                var text = line.Gift is { } g
                    ? GiftTreeChatRules.Render(chat.OpeningMessage, GiftTreeChatKinds.Opening, lang, new Dictionary<string, string>
                    {
                        ["user"] = g.Anonymous ? GiftTreeChatRules.Anonymous(lang) : g.DonorDisplay,
                        ["amount"] = GiftTreeOverlayRules.FormatAmount(g.Amount, g.Currency),
                        ["day"] = g.Day.ToString(CultureInfo.InvariantCulture),
                        ["url"] = $"{url}?gift={g.Id}",
                    })
                    : GiftTreeChatRules.Render(chat.OpeningSummaryMessage, GiftTreeChatKinds.OpeningSummary, lang, new Dictionary<string, string>
                    {
                        ["count"] = line.Count.ToString(CultureInfo.InvariantCulture),
                        ["day"] = line.Day.ToString(CultureInfo.InvariantCulture),
                        ["url"] = url,
                    });
                Enqueue(ev.Id, chat.CooldownSeconds, targets.Select(t => (t, text)).ToArray());
            }
            return Task.CompletedTask;
        }

        // ================================================================ Prueba desde el panel

        public sealed record TestResult(string Platform, bool Sent, string? Reason, bool? Live);

        /// <summary>
        /// «Probar en el chat»: manda un ejemplo de ese mensaje con datos de muestra, aunque el canal no esté en vivo, a cada plataforma
        /// encendida con el bot habilitado. Usa los ajustes que se le pasan (los del panel, aunque no estén guardados todavía).
        /// </summary>
        public async Task<List<TestResult>> TestAsync(DecatronDbContext db, GiftTreeEvent ev, GiftTreeSettings s, string kind, CancellationToken ct = default)
        {
            var chat = s.Chat ?? new GiftTreeChatSettings();
            var lang = await LanguageAsync(db, ev.ChannelOwnerId, ct);
            using var scope = _scopes.CreateScope();
            var all = await TargetsAsync(scope.ServiceProvider, ev, new GiftTreeChatSettings { Twitch = true, Kick = true }, needStart: false);
            var goal = await db.GiftTreeGoals.AsNoTracking().Where(x => x.EventId == ev.Id).OrderBy(x => x.Threshold).FirstOrDefaultAsync(ct)
                       ?? new GiftTreeGoal { Threshold = 30, DecorationKey = "snowman" };
            var day = Math.Clamp(GiftTreeRules.CurrentDay(ev, DateTime.UtcNow), ev.FirstDay, ev.LastDay);
            var values = new Dictionary<string, string>
            {
                ["user"] = "Ana",
                ["amount"] = GiftTreeOverlayRules.FormatAmount(5, ev.Currency),
                ["day"] = day.ToString(CultureInfo.InvariantCulture),
                ["hours"] = (s.ReminderHours.Count > 0 ? s.ReminderHours.Max() : 3).ToString(CultureInfo.InvariantCulture),
                ["count"] = (kind == GiftTreeChatKinds.Goal ? goal.Threshold : kind == GiftTreeChatKinds.OpeningSummary ? Math.Max(chat.OpeningSummaryFrom, 5) : 12).ToString(CultureInfo.InvariantCulture),
                ["decoration"] = GiftTreeChatRules.DecorationName(goal, lang),
                ["url"] = PublicUrl(ev),
            };
            var text = (GiftTreeChatRules.IsEnglish(lang) ? "[Test] " : "[Prueba] ")
                       + GiftTreeChatRules.Render(GiftTreeChatRules.Template(s, kind), kind, lang, values);

            var results = new List<TestResult>();
            foreach (var platform in new[] { "twitch", "kick" })
            {
                var t = all.FirstOrDefault(x => x.Platform == platform);
                var on = platform == "twitch" ? chat.Twitch : chat.Kick;
                if (t == null) { results.Add(new(platform, false, "not_connected", null)); continue; }
                if (!on) { results.Add(new(platform, false, "off", t.Live)); continue; }
                if (!t.BotEnabled) { results.Add(new(platform, false, "bot_disabled", t.Live)); continue; }
                try
                {
                    await _sender.SendMessageAsync(t.Channel, text);
                    results.Add(new(platform, true, null, t.Live));
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "[GiftTree] No se pudo mandar la prueba al chat de {Platform}", platform);
                    results.Add(new(platform, false, "send_failed", t.Live));
                }
            }
            return results;
        }

        /// <summary>Para el panel: cada plataforma de la cuenta, si el bot está habilitado y si está en vivo ahora (null = no se sabe).</summary>
        public async Task<List<Target>> StatusAsync(GiftTreeEvent ev)
        {
            using var scope = _scopes.CreateScope();
            return await TargetsAsync(scope.ServiceProvider, ev, new GiftTreeChatSettings { Twitch = true, Kick = true }, needStart: false);
        }

        // ================================================================ Canales, idioma, envío

        private async Task<List<Target>> LiveTargetsAsync(IServiceProvider sp, GiftTreeEvent ev, GiftTreeChatSettings chat) =>
            (await TargetsAsync(sp, ev, chat, needStart: false)).Where(t => t.BotEnabled && t.Live == true).ToList();

        /// <summary>Twitch y Kick de la cuenta del dueño (las encendidas en el panel), con bot habilitado y estado del directo.</summary>
        private async Task<List<Target>> TargetsAsync(IServiceProvider sp, GiftTreeEvent ev, GiftTreeChatSettings chat, bool needStart)
        {
            var result = new List<Target>();
            var settings = sp.GetRequiredService<ISettingsService>();
            var account = await _accounts.ResolveByUserIdAsync(ev.ChannelOwnerId);
            var members = account?.Members ?? (IReadOnlyList<AccountChannel>)Array.Empty<AccountChannel>();
            if (members.Count == 0)
            {
                var db = sp.GetRequiredService<DecatronDbContext>();
                var u = await db.Users.AsNoTracking().Where(x => x.Id == ev.ChannelOwnerId)
                    .Select(x => new { x.Id, x.Login, x.TwitchId, x.KickId, x.KickUsername }).FirstOrDefaultAsync();
                if (u != null) members = new[] { new AccountChannel(u.Id, u.Login, u.KickId != null && u.TwitchId == null ? "kick" : "twitch", u.TwitchId, u.KickId, u.KickUsername) };
            }

            var tw = members.FirstOrDefault(m => !string.IsNullOrEmpty(m.TwitchId));
            if (chat.Twitch && tw != null)
            {
                var live = _streamStatus.IsLive(tw.TwitchId!);
                DateTime? started = live && needStart ? await TwitchStartedAsync(tw.TwitchId!) : null;
                result.Add(new Target("twitch", tw.Login.ToLowerInvariant(), await settings.IsBotEnabledForChannelAsync(tw.Login), live, started));
            }
            var kk = members.FirstOrDefault(m => !string.IsNullOrEmpty(m.KickId));
            if (chat.Kick && kk != null)
            {
                var info = await _kickLive.GetAsync(kk.KickId!);
                result.Add(new Target("kick", kk.KickId!, await settings.IsBotEnabledForUserAsync(kk.UserId), info?.Live, info?.Live == true ? info.StartedAtUtc : null));
            }
            return result;
        }

        /// <summary>Inicio del directo de Twitch: Helix una vez y se recuerda mientras siga en vivo (se refresca cada 30 min por si fue otro directo).</summary>
        private async Task<DateTime?> TwitchStartedAsync(string twitchId)
        {
            var now = DateTime.UtcNow;
            if (_twitchStarts.TryGetValue(twitchId, out var hit) && now - hit.CheckedAt < TimeSpan.FromMinutes(30)) return hit.StartedAt;
            try
            {
                var stream = await _twitch.GetStreamAsync(twitchId);
                if (stream == null || !DateTime.TryParse(stream.started_at, CultureInfo.InvariantCulture,
                        DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var started)) return null;
                _twitchStarts[twitchId] = (started, now);
                return started;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[GiftTree] No se pudo leer el inicio del directo de Twitch");
                return null;
            }
        }

        private static async Task<string> LanguageAsync(DecatronDbContext db, long ownerId, CancellationToken ct) =>
            await db.Users.AsNoTracking().Where(u => u.Id == ownerId).Select(u => u.PreferredLanguage).FirstOrDefaultAsync(ct) ?? "es";

        private string PublicUrl(GiftTreeEvent ev) => $"{PublicBase}/tree/{Uri.EscapeDataString(ev.ChannelName.ToLowerInvariant())}";

        /// <summary>Anota el mensaje programado; false si ya se había mandado (fila única por evento, tipo, plataforma y referencia).</summary>
        public static async Task<bool> ClaimAsync(DecatronDbContext db, long eventId, string kind, string platform, string refKey, CancellationToken ct) =>
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO gift_tree_chat_sent (event_id, kind, platform, ref_key) VALUES ({eventId}, {kind}, {platform}, {refKey}) ON CONFLICT DO NOTHING", ct) > 0;

        /// <summary>Los mensajes de un mismo evento salen en fila; entre uno y otro, la espera configurada.</summary>
        private void Enqueue(long eventId, int cooldownSeconds, (Target Target, string Text)[] batch)
        {
            if (batch.Length == 0 || batch.All(b => string.IsNullOrWhiteSpace(b.Text))) return;
            var wait = TimeSpan.FromSeconds(Math.Clamp(cooldownSeconds, 0, GiftTreeChatRules.MaxCooldownSeconds));
            var lane = _lanes.GetOrAdd(eventId, _ => new Lane());
            lock (lane.Lock)
            {
                lane.Tail = lane.Tail.ContinueWith(async _ =>
                {
                    foreach (var (t, text) in batch)
                    {
                        if (string.IsNullOrWhiteSpace(text)) continue;
                        try { await _sender.SendMessageAsync(t.Channel, text); }
                        catch (Exception ex) { _logger.LogWarning(ex, "[GiftTree] No se pudo escribir en el chat de {Platform}", t.Platform); }
                    }
                    if (wait > TimeSpan.Zero) await Task.Delay(wait);
                }, TaskScheduler.Default).Unwrap();
            }
        }

        private void Run(Func<IServiceProvider, DecatronDbContext, CancellationToken, Task> work, string what)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    using var scope = _scopes.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<DecatronDbContext>();
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                    await work(scope.ServiceProvider, db, cts.Token);
                }
                catch (Exception ex) { _logger.LogError(ex, "[GiftTree] Error avisando en el chat ({What})", what); }
            });
        }
    }
}
