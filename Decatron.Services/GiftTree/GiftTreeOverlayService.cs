using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Core.Services;
using Decatron.Data;
using Decatron.Hubs;
using Decatron.Services.Accounts;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.GiftTree
{
    /// <summary>
    /// Overlay de OBS del Árbol de regalos (A6). Emite al grupo único de la cuenta (overlay_{clave}, patrón MULTIPLATAFORMA_PATRON.md):
    /// <list type="bullet">
    /// <item>«GiftTreeState»: la foto completa del árbol (escena, regalos colocados sin contenido, estrella, metas, ajustes del overlay).</item>
    /// <item>«GiftTreeAlert»: regalo nuevo (sin mensaje: es secreto hasta abrirse), robo de estrella, meta alcanzada y apertura
    /// (mensaje, dibujo aprobado y voz).</item>
    /// </list>
    /// Todo corre aparte del pago o de la apertura: un fallo aquí nunca rompe lo principal. Las aperturas van en fila por canal para
    /// respetar el turno de voz (ChannelAudioGate) y el tope de voces seguidas de la apertura automática.
    /// </summary>
    public sealed class GiftTreeOverlayService
    {
        public const string OverlayType = "gift_tree";
        public const string StateEvent = "GiftTreeState";
        public const string AlertEvent = "GiftTreeAlert";
        private const long MainTenant = 1;

        private readonly IServiceScopeFactory _scopes;
        private readonly IHubContext<OverlayHub> _hub;
        private readonly ChannelAudioGate _audioGate;
        private readonly AccountChannelResolver _accounts;
        private readonly IConfiguration _config;
        private readonly GiftTreeChatService _chat;
        private readonly ILogger<GiftTreeOverlayService> _logger;
        private readonly ConcurrentDictionary<string, Lane> _lanes = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, DateTime> _simulations = new(StringComparer.OrdinalIgnoreCase);

        private sealed class Lane
        {
            public readonly object Lock = new();
            public Task Tail = Task.CompletedTask;
            public int Pending;
            public int VoicedInRow;
        }

        public GiftTreeOverlayService(IServiceScopeFactory scopes, IHubContext<OverlayHub> hub, ChannelAudioGate audioGate,
            AccountChannelResolver accounts, IConfiguration config, GiftTreeChatService chat, ILogger<GiftTreeOverlayService> logger)
        {
            _scopes = scopes; _hub = hub; _audioGate = audioGate; _accounts = accounts; _config = config; _chat = chat; _logger = logger;
        }

        private string PublicBase => (_config["GiftTree:PublicBaseUrl"] ?? "https://decatron.net").TrimEnd('/');

        /// <summary>Lanzamiento por etapas: mismo criterio que la página pública (Enabled o PreviewUserIds, solo tenant 1).</summary>
        public bool ChannelAvailable(long tenantId, long ownerId)
        {
            if (tenantId != MainTenant) return false;
            var s = _config.GetSection("GiftTree");
            if (s.GetValue<bool>("Enabled")) return true;
            return s.GetSection("PreviewUserIds").GetChildren().Any(c => long.TryParse(c.Value, out var id) && id == ownerId);
        }

        /// <summary>Clave del grupo del overlay: el login de la fila principal de la cuenta.</summary>
        public async Task<string?> OverlayKeyAsync(DecatronDbContext db, long ownerId)
        {
            var account = await _accounts.ResolveByUserIdAsync(ownerId);
            if (account != null) return account.OverlayKey;
            return await db.Users.AsNoTracking().Where(u => u.Id == ownerId).Select(u => u.Login).FirstOrDefaultAsync();
        }

        /// <summary>Lo que pregunta OBS: alias del enlace → clave del grupo y evento del año de esa cuenta.</summary>
        public async Task<(string OverlayKey, GiftTreeEvent? Event)?> ResolveAsync(DecatronDbContext db, string alias, CancellationToken ct = default)
        {
            var resolved = await _accounts.ResolveAliasAsync(alias);
            if (resolved == null) return null;
            var ids = resolved.Account.Members.Select(m => m.UserId).Append(resolved.Account.Principal.UserId).Distinct().ToList();
            // El vigente de la cuenta principal (A8d: el más reciente, también en borrador para armar la escena); si no tiene, el de otra cuenta del grupo
            var all = await db.GiftTreeEvents.AsNoTracking().Where(e => ids.Contains(e.ChannelOwnerId) && e.Occasion == "christmas").ToListAsync(ct);
            var ev = GiftTreeStore.PickCurrent(all.Where(e => e.ChannelOwnerId == resolved.Account.Principal.UserId), true)
                ?? GiftTreeStore.PickCurrent(all, true);
            return (resolved.Account.OverlayKey, ev);
        }

        // ------------------------------------------------------------------ Foto completa

        /// <summary>Estado del overlay: lo mismo que ve el público (regalos sin contenido, anónimos sin nombre) más los ajustes del overlay.</summary>
        public async Task<object> BuildSnapshotAsync(DecatronDbContext db, GiftTreeEvent ev, CancellationToken ct = default)
        {
            var now = DateTime.UtcNow;
            var test = await db.MercadoPagoTestChannels.AsNoTracking().AnyAsync(t => t.ChannelOwnerId == ev.ChannelOwnerId, ct);
            var settings = GiftTreeSettingsRules.Parse(ev.Settings);
            var counted = await db.GiftTreeGifts.AsNoTracking()
                .Where(g => g.EventId == ev.Id && g.TestMode == test && (g.Status == GiftStatus.Paid || g.Status == GiftStatus.Opened)).ToListAsync(ct);
            var goals = await db.GiftTreeGoals.AsNoTracking().Where(g => g.EventId == ev.Id).OrderBy(g => g.Threshold).ToListAsync(ct);
            var progress = GiftTreeRules.Goals(goals, counted);
            var star = ev.StarEnabled ? GiftTreeRules.Star(ev, counted) : null;
            var owner = await db.Users.AsNoTracking().Where(u => u.Id == ev.ChannelOwnerId)
                .Select(u => new { u.DisplayName, u.Login, u.PreferredLanguage }).FirstOrDefaultAsync(ct);
            var nextDay = Enumerable.Range(ev.FirstDay, ev.LastDay - ev.FirstDay + 1).FirstOrDefault(d => !GiftTreeRules.IsUnlocked(ev, d, now));
            var publicViewer = new GiftViewer(false, null);

            return new
            {
                found = true,
                channel = ev.ChannelName,
                display = owner?.DisplayName ?? owner?.Login ?? ev.ChannelName,
                language = Language(owner?.PreferredLanguage),
                status = ev.Status,
                testMode = test,
                scene = ev.Scene,
                tree = ev.TreeVariant,
                starEnabled = ev.StarEnabled,
                gifts = counted.Where(g => g.Zone != GiftZones.Sack && g.Zone != null).Select(g => new
                {
                    g.Id, g.Zone, g.Slot, ornament = g.OrnamentKey, size = GiftTreePublic.SizeKey(ev, g.AmountUsd),
                    view = GiftTreeRules.View(g, ev, now).ToString().ToLowerInvariant(),
                }),
                sackCount = GiftTreeRules.SackCount(counted),
                star = star == null ? null : new
                {
                    anonymous = star.Anonymous || star.Hidden,
                    display = GiftTreePublic.PublicDonor(star, publicViewer).Display,
                    avatar = GiftTreePublic.PublicDonor(star, publicViewer).Avatar,
                },
                goals = new
                {
                    paidGifts = progress.PaidGifts,
                    reached = progress.Reached.Select(g => g.DecorationKey).Distinct(),
                    next = progress.Next == null ? null : new { progress.Next.Threshold, progress.Next.DecorationKey, progress.Next.Label, progress.Remaining },
                },
                currentDay = GiftTreeRules.CurrentDay(ev, now),
                nextUnlockAt = nextDay == 0 ? (DateTime?)null : DateTime.SpecifyKind(GiftTreeRules.UnlockAtUtc(ev, nextDay), DateTimeKind.Utc),
                publicUrl = $"{PublicBase}/tree/{ev.ChannelName}",
                showQr = settings.ShowQrOnOverlay,
                showBrand = settings.ShowBrandOnOverlay,
                overlay = settings.Overlay ?? new GiftTreeOverlaySettings(),
                serverNow = now,
            };
        }

        private static string Language(string? preferred) => preferred != null && preferred.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "en" : "es";

        // ------------------------------------------------------------------ Avisos (no bloquean a quien llama)

        /// <summary>Se guardó la configuración o cambió algo visible (ocultar, devolución): manda la foto nueva.</summary>
        public void StateChanged(long eventId) => Run(async (db, ct) =>
        {
            var ev = await db.GiftTreeEvents.AsNoTracking().FirstOrDefaultAsync(e => e.Id == eventId, ct);
            if (ev == null) return;
            var key = await OverlayKeyAsync(db, ev.ChannelOwnerId);
            if (key == null || !OverlayHub.HasActiveClients(key)) return;
            await _hub.Clients.Group($"overlay_{key}").SendAsync(StateEvent, await BuildSnapshotAsync(db, ev, ct), ct);
        }, "estado");

        /// <summary>Cambió algo visible de un regalo (ocultar, mostrar, devolución): manda la foto nueva de su evento.</summary>
        public void GiftChanged(long giftId) => Run(async (db, ct) =>
        {
            var eventId = await db.GiftTreeGifts.AsNoTracking().Where(g => g.Id == giftId).Select(g => (long?)g.EventId).FirstOrDefaultAsync(ct);
            if (eventId != null) StateChanged(eventId.Value);
        }, "regalo");

        /// <summary>Regalo pagado: aviso de regalo nuevo, robo de estrella y metas alcanzadas; si se abrió solo, también la apertura.</summary>
        public void GiftPaid(PaidResult paid)
        {
            if (paid.AlreadyPaid) return;
            _chat.GiftPaid(paid); // chat (A7): regalo, estrella, metas y, si se abrió al instante, la apertura
            var giftId = paid.Gift.Id;
            var stole = paid.StoleStar;
            var opened = paid.Gift.Status == GiftStatus.Opened;
            Run(async (db, ct) =>
            {
                var g = await db.GiftTreeGifts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == giftId, ct);
                if (g == null) return;
                var ev = await db.GiftTreeEvents.AsNoTracking().FirstAsync(e => e.Id == g.EventId, ct);
                var key = await OverlayKeyAsync(db, ev.ChannelOwnerId);
                if (key == null) return;
                var group = _hub.Clients.Group($"overlay_{key}");
                await group.SendAsync(StateEvent, await BuildSnapshotAsync(db, ev, ct), ct);
                if (g.Hidden) return;

                var ov = GiftTreeSettingsRules.Parse(ev.Settings).Overlay ?? new GiftTreeOverlaySettings();
                var anon = g.Anonymous;
                if (GiftTreeOverlayRules.ShouldAlertGift(ov, g.AmountUsd))
                await group.SendAsync(AlertEvent, new
                {
                    kind = "gift", id = $"gift-{g.Id}", giftId = g.Id, day = g.Day, zone = g.Zone, slot = g.Slot, ornament = g.OrnamentKey,
                    size = GiftTreePublic.SizeKey(ev, g.AmountUsd), anonymous = anon,
                    donor = anon ? null : g.DonorDisplay, avatar = anon ? null : g.DonorAvatar,
                    amount = GiftTreeOverlayRules.FormatAmount(g.Amount, g.Currency),
                }, ct);

                if (stole && ev.StarEnabled && ov.StarAlert.Enabled)
                    await group.SendAsync(AlertEvent, new
                    {
                        kind = "star", id = $"star-{g.Id}", giftId = g.Id, anonymous = anon,
                        donor = anon ? null : g.DonorDisplay, avatar = anon ? null : g.DonorAvatar,
                        amount = GiftTreeOverlayRules.FormatAmount(g.Amount, g.Currency),
                    }, ct);

                var paidAfter = await db.GiftTreeGifts.AsNoTracking()
                    .CountAsync(x => x.EventId == ev.Id && x.TestMode == g.TestMode && (x.Status == GiftStatus.Paid || x.Status == GiftStatus.Opened), ct);
                var goals = await db.GiftTreeGoals.AsNoTracking().Where(x => x.EventId == ev.Id).ToListAsync(ct);
                foreach (var goal in ov.GoalAlert.Enabled ? GiftTreeOverlayRules.GoalsCrossed(goals, paidAfter - 1, paidAfter) : new())
                    await group.SendAsync(AlertEvent, new
                    {
                        kind = "goal", id = $"goal-{ev.Id}-{goal.Threshold}", threshold = goal.Threshold, decoration = goal.DecorationKey, label = goal.Label,
                    }, ct);

                if (opened) OpenedCore(new[] { giftId }, auto: true);
            }, "pago");
        }

        /// <summary>Regalos abiertos (a mano desde la página o solos). Van en fila por canal, cada uno con su voz si corresponde.</summary>
        public void Opened(IReadOnlyCollection<long> giftIds, bool auto)
        {
            if (giftIds.Count == 0) return;
            _chat.Opened(giftIds); // chat (A7): aviso de apertura o resumen
            OpenedCore(giftIds, auto);
        }

        private void OpenedCore(IReadOnlyCollection<long> giftIds, bool auto)
        {
            Run(async (db, ct) =>
            {
                // Los ids pueden ser de varios canales (apertura automática): se agrupan por canal y se respeta el orden
                var gifts = await db.GiftTreeGifts.AsNoTracking().Where(g => giftIds.Contains(g.Id)).ToListAsync(ct);
                foreach (var byEvent in gifts.GroupBy(g => g.EventId))
                {
                    var ev = await db.GiftTreeEvents.AsNoTracking().FirstOrDefaultAsync(e => e.Id == byEvent.Key, ct);
                    if (ev == null) continue;
                    var key = await OverlayKeyAsync(db, ev.ChannelOwnerId);
                    if (key == null) continue;
                    await _hub.Clients.Group($"overlay_{key}").SendAsync(StateEvent, await BuildSnapshotAsync(db, ev, ct), ct);
                    foreach (var id in byEvent.OrderBy(g => g.Day).ThenBy(g => g.PaidAt).Select(g => g.Id))
                        Enqueue(key, lane => SendOpeningAsync(key, id, auto, lane));
                }
            }, "apertura");
        }

        private void Enqueue(string key, Func<Lane, Task> work)
        {
            var lane = _lanes.GetOrAdd(key, _ => new Lane());
            lock (lane.Lock)
            {
                lane.Pending++;
                lane.Tail = lane.Tail.ContinueWith(async _ =>
                {
                    try { await work(lane); }
                    catch (Exception ex) { _logger.LogError(ex, "[GiftTree] Error mandando una apertura al overlay de {Key}", key); }
                    finally
                    {
                        lock (lane.Lock)
                        {
                            lane.Pending--;
                            if (lane.Pending == 0) lane.VoicedInRow = 0;
                        }
                    }
                }, TaskScheduler.Default).Unwrap();
            }
        }

        private async Task SendOpeningAsync(string key, long giftId, bool auto, Lane lane)
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<DecatronDbContext>();
            var g = await db.GiftTreeGifts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == giftId);
            if (g == null) return;
            var (show, drawing) = GiftTreeOverlayRules.OpeningContent(g);
            if (!show) return; // oculto por moderación: no sale en directo
            var ev = await db.GiftTreeEvents.AsNoTracking().FirstAsync(e => e.Id == g.EventId);
            var settings = GiftTreeSettingsRules.Parse(ev.Settings);
            var ov = settings.Overlay ?? new GiftTreeOverlaySettings();
            var language = Language(await db.Users.AsNoTracking().Where(u => u.Id == ev.ChannelOwnerId).Select(u => u.PreferredLanguage).FirstOrDefaultAsync());
            var amount = GiftTreeOverlayRules.FormatAmount(g.Amount, g.Currency);

            var voice = VoiceConfig.From(settings.Voice);
            var connected = OverlayHub.CountOverlays(key, OverlayType) > 0;
            int voicedInRow;
            lock (lane.Lock) voicedInRow = lane.VoicedInRow;
            // El tope de voces seguidas es para la apertura automática (muchas a la vez); a mano, cada una lleva su voz
            var speak = GiftTreeOverlayRules.ShouldSpeak(voice.Enabled, connected, auto ? voicedInRow : 0, auto ? ov.MaxVoicesInRow : int.MaxValue);

            AudioTurn? turn = null;
            string? templateUrl = null, messageUrl = null;
            var spoken = 0;
            if (speak)
            {
                turn = await _audioGate.RequestAsync(key, "gift_tree");
                if (turn == null) _logger.LogInformation("[GiftTree] {Key}: apertura {Gift} sin voz, el canal tenía demasiadas voces en espera", key, g.Id);
            }
            if (turn != null)
            {
                try
                {
                    var credits = scope.ServiceProvider.GetRequiredService<ITtsCreditService>();
                    var creditUserId = (await _accounts.ResolveByUserIdAsync(ev.ChannelOwnerId))?.Principal.UserId ?? ev.ChannelOwnerId;
                    var donor = g.Anonymous ? (language == "en" ? "Anonymous" : "Anónimo") : g.DonorDisplay;
                    var text = GiftTreeOverlayRules.FillTemplate(voice.Template, donor, amount, g.Day, ev.ChannelName);
                    if (text.Length > 0)
                    {
                        templateUrl = await credits.GenerateWithCreditsAsync(creditUserId, text, voice.VoiceId, voice.Engine, voice.Language, "gift_tree", key, voice.Provider);
                        spoken += text.Length;
                    }
                    if (voice.ReadMessage)
                    {
                        var msg = GiftTreeOverlayRules.SpeakableMessage(g.Message, voice.MaxChars);
                        if (msg.Length > 0)
                        {
                            messageUrl = await credits.GenerateWithCreditsAsync(creditUserId, msg, voice.VoiceId, voice.Engine, voice.Language, "gift_tree", key, voice.Provider);
                            spoken += msg.Length;
                        }
                    }
                }
                catch (Exception ex) { _logger.LogWarning(ex, "[GiftTree] No se pudo generar la voz de la apertura {Gift}", g.Id); }
                if (templateUrl == null && messageUrl == null) { turn.Release(); turn = null; }
                else lock (lane.Lock) lane.VoicedInRow++;
            }

            await _hub.Clients.Group($"overlay_{key}").SendAsync(AlertEvent, new
            {
                kind = "open", id = $"open-{g.Id}", giftId = g.Id, day = g.Day, zone = g.Zone, ornament = g.OrnamentKey,
                size = GiftTreePublic.SizeKey(ev, g.AmountUsd), anonymous = g.Anonymous,
                donor = g.Anonymous ? null : g.DonorDisplay, avatar = g.Anonymous ? null : g.DonorAvatar,
                amount, message = g.Message,
                drawingUrl = drawing ? $"/api/gift-tree/public/{Uri.EscapeDataString(ev.ChannelName)}/gifts/{g.Id}/drawing?v={g.UpdatedAt.Ticks}" : null,
                ttsTemplateUrl = templateUrl, ttsTemplateVolume = voice.TemplateVolume,
                ttsMessageUrl = messageUrl, ttsMessageVolume = voice.MessageVolume,
                audioTurnId = turn?.Id,
            });
            turn?.Arm(GiftTreeOverlayRules.TurnHold(spoken, ov.OpeningSeconds));
        }

        // ------------------------------------------------------------------ Prueba desde el panel

        /// <summary>Manda un aviso de ejemplo (sin tocar la base ni gastar voz). Devuelve la clave del error o null.</summary>
        public async Task<string?> SimulateAsync(DecatronDbContext db, long ownerId, string kind, CancellationToken ct = default)
        {
            if (kind is not ("gift" or "open" or "star" or "goal")) return "invalid_kind";
            var key = await OverlayKeyAsync(db, ownerId);
            if (key == null) return "no_channel";
            var limitKey = $"{key}:{kind}";
            if (_simulations.TryGetValue(limitKey, out var until) && until > DateTime.UtcNow) return "too_fast";
            _simulations[limitKey] = DateTime.UtcNow.AddSeconds(2);
            var ev = await GiftTreeStore.CurrentEventAsync(db, ownerId, ct);
            var language = Language(await db.Users.AsNoTracking().Where(u => u.Id == ownerId).Select(u => u.PreferredLanguage).FirstOrDefaultAsync(ct));
            var en = language == "en";
            var currency = ev?.Currency ?? "USD";
            var n = Random.Shared.Next(1000, 9999);
            object payload = kind switch
            {
                "gift" => new { kind, id = $"sim-{n}", test = true, giftId = 0, day = 24, zone = "tree", slot = 0, ornament = "ball-gold", size = "large",
                    anonymous = false, donor = en ? "Test viewer" : "Espectador de prueba", avatar = (string?)null, amount = GiftTreeOverlayRules.FormatAmount(10, currency) },
                "star" => new { kind, id = $"sim-{n}", test = true, giftId = 0, anonymous = false, donor = en ? "Test viewer" : "Espectador de prueba",
                    avatar = (string?)null, amount = GiftTreeOverlayRules.FormatAmount(50, currency) },
                "goal" => new { kind, id = $"sim-{n}", test = true, threshold = 15, decoration = "stockings", label = (string?)null },
                _ => new { kind, id = $"sim-{n}", test = true, giftId = 0, day = 24, zone = "under", ornament = "wrap-red", size = "giant", anonymous = false,
                    donor = en ? "Test viewer" : "Espectador de prueba", avatar = (string?)null, amount = GiftTreeOverlayRules.FormatAmount(50, currency),
                    message = en ? "**Merry Christmas!** Thanks for every stream this year." : "**¡Feliz Navidad!** Gracias por cada directo de este año.",
                    drawingUrl = (string?)null, ttsTemplateUrl = (string?)null, ttsTemplateVolume = 80, ttsMessageUrl = (string?)null, ttsMessageVolume = 80,
                    audioTurnId = (string?)null },
            };
            await _hub.Clients.Group($"overlay_{key}").SendAsync(AlertEvent, payload, ct);
            return null;
        }

        public async Task<(string Key, int Count)?> StatusAsync(DecatronDbContext db, long ownerId)
        {
            var key = await OverlayKeyAsync(db, ownerId);
            return key == null ? null : (key, OverlayHub.CountOverlays(key, OverlayType));
        }

        // ------------------------------------------------------------------

        private void Run(Func<DecatronDbContext, CancellationToken, Task> work, string what)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    using var scope = _scopes.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<DecatronDbContext>();
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                    await work(db, cts.Token);
                }
                catch (Exception ex) { _logger.LogError(ex, "[GiftTree] Error avisando al overlay ({What})", what); }
            });
        }

        /// <summary>La voz guardada por el panel (mismo formato que TtsConfig de las alertas).</summary>
        private sealed record VoiceConfig(bool Enabled, string Provider, string VoiceId, string Engine, string Language, string Template,
            int TemplateVolume, bool ReadMessage, int MessageVolume, int MaxChars)
        {
            public static VoiceConfig From(JsonElement? json)
            {
                if (json is not { ValueKind: JsonValueKind.Object } v) return new(false, "piper", "", "standard", "es-US", "", 80, false, 80, 150);
                string Str(string name, string fallback) => v.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? fallback : fallback;
                int Int(string name, int fallback) => v.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var i) ? i : fallback;
                bool Bool(string name) => v.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.True;
                var provider = Str("provider", "polly");
                if (provider == "browser") provider = "piper"; // el motor viejo del navegador no suena en OBS
                var voiceId = provider == "fish" ? Str("fishVoice", "") : provider == "piper" ? Str("standardVoice", "") : Str("voice", "Lupe");
                var legacy = Int("volume", 80);
                return new(Bool("enabled"), provider, voiceId, Str("engine", "standard"), Str("languageCode", "es-US"), Str("template", ""),
                    Math.Clamp(Int("templateVolume", legacy), 0, 100), Bool("readUserMessage"), Math.Clamp(Int("userMessageVolume", legacy), 0, 100),
                    Math.Clamp(Int("maxChars", 150), 10, 500));
            }
        }
    }
}
