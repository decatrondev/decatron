using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Hubs;
using Decatron.Services.Accounts;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Decatron.Services.SoundLibrary
{
    /// <summary>
    /// Ajustes de la moderación de la cola (sound_board_channels.settings → "queue"). Quién modera: mods = moderadores, Lead
    /// Moderators y el canal (base, decidida 2026-12-18); lead = Lead Moderators y el canal; owner = solo el canal.
    /// </summary>
    public record BoardQueueSettings(string Moderators)
    {
        public static readonly string[] ModeratorOptions = { "mods", "lead", "owner" };
        public static readonly BoardQueueSettings Default = new("mods");

        public static BoardQueueSettings Parse(string? settingsJson)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(settingsJson)) return Default;
                var root = JsonDocument.Parse(settingsJson).RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("queue", out var q) || q.ValueKind != JsonValueKind.Object) return Default;
                var m = q.TryGetProperty("moderators", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                return m != null && ModeratorOptions.Contains(m) ? new(m) : Default;
            }
            catch (JsonException) { return Default; }
        }

        public Dictionary<string, object> ToJson() => new() { ["moderators"] = Moderators };
    }

    /// <summary>F4.3 — Reglas puras de la moderación de la cola.</summary>
    public static class SoundBoardQueueRules
    {
        public static readonly string[] Actions = { "skip", "pause", "resume", "clear" };

        /// <summary>La orden que pide la palabra del chat (en español o inglés), o null. «!sonido saltar|pausar|seguir|vaciar».</summary>
        public static string? ParseAction(string? word) => (word ?? "").Trim().ToLowerInvariant() switch
        {
            "saltar" or "salta" or "skip" => "skip",
            "pausar" or "pausa" or "pause" => "pause",
            "seguir" or "sigue" or "reanudar" or "resume" => "resume",
            "vaciar" or "vacia" or "vacía" or "clear" => "clear",
            _ => null,
        };

        /// <summary>Si quien escribe puede moderar la cola según «quién modera».</summary>
        public static bool CanModerate(CommandContext ctx, string moderators) => moderators switch
        {
            "owner" => ctx.IsBroadcaster,
            "lead" => ctx.IsBroadcaster || ctx.IsLeadModerator,
            _ => ctx.IsBroadcaster || ctx.IsLeadModerator || ctx.IsModerator,
        };

        /// <summary>Grupos (sin el prefijo "overlay_") donde puede estar el overlay de Sound Alerts de la cuenta: el v2 y los de siempre.</summary>
        public static List<string> OverlayChannels(AccountChannels account)
        {
            var list = new List<string> { SoundAlertTriggerService.V2Key(account.OverlayKey) };
            foreach (var m in account.Members)
            {
                if (!string.IsNullOrEmpty(m.Login)) list.Add(m.Login.ToLowerInvariant());
                if (!string.IsNullOrEmpty(m.KickId)) list.Add(m.KickId);
            }
            return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Cuántos sonidos afecta la orden según lo que informaron los overlays (el mayor de todos: cada overlay tiene su cola).</summary>
        public static int Affected(string action, IReadOnlyList<SoundQueueState> queues) => action switch
        {
            "skip" => queues.Any(q => q.Playing) ? 1 : 0,
            "clear" => queues.Count == 0 ? 0 : queues.Max(q => q.Waiting),
            _ => 0,
        };
    }

    /// <summary>
    /// F4.3 — Aplica una orden de moderación de la cola: guarda la pausa (queue_paused, para que sobreviva a recargar OBS), manda
    /// la orden a los overlays de la cuenta por el hub y la registra en sound_board_queue_events. La cola en sí vive en el overlay.
    /// </summary>
    public sealed class SoundBoardQueueService
    {
        private readonly DecatronDbContext _db;
        private readonly IHubContext<OverlayHub> _hub;
        private readonly AccountChannelResolver _accounts;

        public SoundBoardQueueService(DecatronDbContext db, IHubContext<OverlayHub> hub, AccountChannelResolver accounts)
        {
            _db = db; _hub = hub; _accounts = accounts;
        }

        /// <summary>Lo que informan los overlays de la cuenta ahora mismo.</summary>
        public async Task<List<SoundQueueState>> QueuesAsync(long ownerId)
        {
            var account = await _accounts.ResolveByUserIdAsync(ownerId);
            return account == null ? new() : OverlayHub.GetSoundQueues(SoundBoardQueueRules.OverlayChannels(account));
        }

        /// <summary>Aplica la orden. Devuelve cuántos sonidos afectó, o null si el canal no tiene el tablero a cargo.</summary>
        public async Task<int?> ApplyAsync(long ownerId, string action, string via, string? platform, string? actorId, string? actorLogin)
        {
            if (!SoundBoardQueueRules.Actions.Contains(action)) throw new ArgumentException("bad_action", nameof(action));
            var channel = await _db.SoundBoardChannels.FirstOrDefaultAsync(c => c.ChannelOwnerId == ownerId && c.Enabled && c.MigratedAt != null);
            if (channel == null) return null;
            var account = await _accounts.ResolveByUserIdAsync(ownerId);
            var groups = account == null ? new List<string>() : SoundBoardQueueRules.OverlayChannels(account);
            var affected = SoundBoardQueueRules.Affected(action, OverlayHub.GetSoundQueues(groups));

            var now = DateTime.UtcNow;
            if (action == "clear") affected += await SoundRedemptionProcessor.ClearAsync(_db, ownerId, now);
            if (action is "pause" or "resume")
            {
                channel.QueuePaused = action == "pause";
                channel.UpdatedAt = now;
            }
            _db.SoundBoardQueueEvents.Add(new SoundBoardQueueEvent
            {
                ChannelOwnerId = ownerId, Action = action, Via = via, Platform = platform,
                ActorId = Cut(actorId, 64), ActorLogin = Cut(actorLogin, 100), Affected = affected, CreatedAt = now,
            });
            await _db.SaveChangesAsync();

            // Una conexión está en un solo grupo: mandarlo a cada uno no lo duplica.
            var payload = new { action, paused = channel.QueuePaused };
            foreach (var g in groups)
                await _hub.Clients.Group($"overlay_{g}").SendAsync("SoundQueueControl", payload);
            return affected;
        }

        private static string? Cut(string? v, int max) => v == null || v.Length <= max ? v : v[..max];
    }
}
