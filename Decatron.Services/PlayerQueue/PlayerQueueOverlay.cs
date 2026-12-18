using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Hubs;
using Decatron.Services.Accounts;
using Decatron.Services.GameData;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Decatron.Services.PlayerQueue
{
    /// <summary>
    /// Overlay de OBS de la Cola de jugadores (F6, PLAN.md §11). Un solo enlace por cuenta (patrón MULTIPLATAFORMA_PATRON.md):
    /// OBS pregunta la clave al conectar y se une al grupo overlay_{clave}; cada cambio de la cola manda «PlayerQueueState».
    /// Lo público lleva solo nombres de Twitch o Kick: nunca el Riot ID ni el rango.
    /// La apariencia es JSON del front (components/player-queue/overlay/model.ts); aquí solo se valida tamaño y forma.
    /// </summary>
    public sealed class PlayerQueueOverlay
    {
        public const string OverlayType = "player_queue";
        public const string StateEvent = "PlayerQueueState";
        /// <summary>Tope del JSON de un diseño: sobra para la apariencia y evita guardar cualquier cosa.</summary>
        public const int MaxDesignBytes = 32 * 1024;
        public const int MaxNameLength = 60;
        /// <summary>Cuántas personas de la fila se mandan como máximo (el overlay muestra las que elija el diseño y «… y N más»).</summary>
        public const int MaxWaitingSent = 50;

        private readonly IServiceScopeFactory _scopes;
        private readonly PlayerQueueService _queue;
        private readonly AccountChannelResolver _accounts;
        private readonly IHubContext<OverlayHub> _hub;
        private readonly ILogger<PlayerQueueOverlay> _logger;

        public PlayerQueueOverlay(IServiceScopeFactory scopes, PlayerQueueService queue, AccountChannelResolver accounts,
            IHubContext<OverlayHub> hub, ILogger<PlayerQueueOverlay> logger)
        {
            _scopes = scopes; _queue = queue; _accounts = accounts; _hub = hub; _logger = logger;
            _queue.Changed += owner => { Push(owner); return Task.CompletedTask; };
        }

        public async Task<string?> OverlayKeyAsync(long ownerId) => (await _accounts.ResolveByUserIdAsync(ownerId))?.OverlayKey;

        /// <summary>Manda el estado a los overlays abiertos de la cuenta (si no hay ninguno, no hace nada).</summary>
        public void Push(long ownerId)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    var key = await OverlayKeyAsync(ownerId);
                    if (key == null || OverlayHub.CountOverlays(key, OverlayType) == 0) return;
                    var snap = await SnapshotAsync(ownerId);
                    if (snap != null) await _hub.Clients.Group($"overlay_{key}").SendAsync(StateEvent, snap);
                }
                catch (Exception ex) { _logger.LogWarning(ex, "[PlayerQueue] No se pudo avisar al overlay de {Owner}", ownerId); }
            });
        }

        /// <summary>Lo que ve el overlay: la cola en vivo sin datos privados, el diseño activo y la tarjeta de Decatron.</summary>
        public async Task<object?> SnapshotAsync(long ownerId)
        {
            return await _queue.RunAsync<object?>(ownerId, false, async qc =>
            {
                var snap = await PlayerQueueStore.SnapshotAsync(qc.Db, qc.Channel);
                var design = await qc.Db.PlayerQueueDesigns.AsNoTracking()
                    .FirstOrDefaultAsync(d => d.ChannelOwnerId == ownerId && d.IsActive);
                var user = await qc.Db.Users.AsNoTracking().Where(u => u.Id == ownerId)
                    .Select(u => new { u.Login, u.DisplayName, u.PreferredLanguage }).FirstOrDefaultAsync();
                var lang = user?.PreferredLanguage != null && user.PreferredLanguage.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "en" : "es";
                var showPromo = !qc.Limits.CanHidePromo || qc.Channel.OverlayShowPromo;
                object? promos = null;
                if (showPromo)
                {
                    using var scope = _scopes.CreateScope();
                    promos = await scope.ServiceProvider.GetRequiredService<GameOverlayPromoService>().GetCatalogAsync(lang, "player_queue");
                }
                var join = qc.Settings.Commands.Join.FirstOrDefault();
                var waiting = snap.Waiting.Where(e => e.Status == QueueStatus.Waiting).ToList();
                return new
                {
                    found = true,
                    display = user?.DisplayName ?? user?.Login ?? "",
                    lang,
                    enabled = qc.Settings.Enabled,
                    isOpen = qc.Channel.IsOpen,
                    mode = snap.Mode == null ? null : new { snap.Mode.Name, snap.Mode.Slots, snap.Mode.UsesRoles },
                    freeSlots = snap.Mode == null ? 0 : Math.Max(0, snap.Mode.Slots - snap.Group.Count),
                    maxSize = Math.Min(qc.Settings.MaxSize, qc.Limits.MaxQueueSize),
                    waitingCount = waiting.Count,
                    group = snap.Group.Select(PublicEntry),
                    waiting = waiting.Take(MaxWaitingSent).Select(PublicEntry),
                    joinCommand = join == null || !qc.Settings.CommandEnabled ? null : "!" + join,
                    designId = design?.Id,
                    design = ParseDesign(design?.Data),
                    showPromo,
                    promos,
                    serverNow = qc.Now,
                };
            }, notify: false);
        }

        private static object PublicEntry(PlayerQueueEntry e) => new
        {
            e.Id, name = string.IsNullOrWhiteSpace(e.DisplayName) ? e.Login : e.DisplayName, e.Platform, e.Role, e.Prioritized, e.Status, e.CallDeadline,
        };

        /// <summary>El JSON guardado como objeto (null si falta o está roto: el overlay usa los valores por defecto).</summary>
        public static JsonElement? ParseDesign(string? data)
        {
            if (string.IsNullOrWhiteSpace(data)) return null;
            try
            {
                using var doc = JsonDocument.Parse(data);
                return doc.RootElement.ValueKind == JsonValueKind.Object ? doc.RootElement.Clone() : null;
            }
            catch (JsonException) { return null; }
        }

        /// <summary>Valida un diseño que llega del panel. Devuelve el JSON compacto o el código de error.</summary>
        public static (string? Json, string? Error) ValidateDesign(JsonElement? data)
        {
            if (data == null || data.Value.ValueKind != JsonValueKind.Object) return (null, "invalid_design");
            var json = data.Value.GetRawText();
            if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxDesignBytes) return (null, "design_too_large");
            var layout = data.Value.TryGetProperty("layout", out var l) && l.ValueKind == JsonValueKind.String ? l.GetString() : null;
            if (layout is not ("list" or "bar" or "card")) return (null, "invalid_layout");
            return (json, null);
        }

        public static string? CleanName(string? name)
        {
            var n = (name ?? "").Trim();
            if (n.Length == 0) return null;
            return n.Length > MaxNameLength ? n[..MaxNameLength] : n;
        }

        /// <summary>Overlays de la cuenta conectados ahora, por variante (Todo, Solo Twitch, Solo Kick).</summary>
        public static Dictionary<string, int> Counts(string key) => OverlayHub.CountOverlayVariants(key, OverlayType);
    }
}
