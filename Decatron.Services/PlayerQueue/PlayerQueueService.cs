using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Core.Models;
using Decatron.Data;
using Decatron.Core.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Decatron.Services.PlayerQueue
{
    /// <summary>Lo que recibe cada operación: la base, la cola del canal, sus ajustes ya normalizados, los límites del plan y la hora.</summary>
    public sealed record QueueContext(DecatronDbContext Db, PlayerQueueChannel Channel, PlayerQueueSettings Settings, PlayerQueueTierLimits Limits, DateTime Now);

    /// <summary>Lo que el chat necesita saber rápido de un canal (con caché corta).</summary>
    public sealed record QueueChatConfig(PlayerQueueSettings Settings, Dictionary<string, QueueAction> Map);

    /// <summary>
    /// Punto único para tocar la cola de un canal (chat, panel, puntos de canal, automatismos). Serializa por canal:
    /// dos !unirse al mismo tiempo no se pisan. La clave es el users.id de la fila principal de la cuenta.
    /// </summary>
    public sealed class PlayerQueueService
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly ConcurrentDictionary<long, SemaphoreSlim> _locks = new();
        private readonly ConcurrentDictionary<long, (DateTime At, QueueChatConfig? Config)> _chatCache = new();
        private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(20);

        /// <summary>Se dispara después de cada operación que pudo cambiar la cola (panel y overlay en tiempo real, F5/F6).</summary>
        public event Func<long, Task>? Changed;

        public PlayerQueueService(IServiceScopeFactory scopes) { _scopes = scopes; }

        /// <summary>El panel llama esto al guardar para que el chat note el cambio de inmediato.</summary>
        public void Invalidate(long ownerId) => _chatCache.TryRemove(ownerId, out _);

        /// <summary>Ajustes y nombres de comandos del canal; null si el canal nunca configuró la cola o la tiene apagada.</summary>
        public async Task<QueueChatConfig?> ChatConfigAsync(long ownerId)
        {
            if (_chatCache.TryGetValue(ownerId, out var hit) && DateTime.UtcNow - hit.At < CacheTtl) return hit.Config;
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<DecatronDbContext>();
            var json = await db.PlayerQueueChannels.AsNoTracking().Where(c => c.ChannelOwnerId == ownerId).Select(c => c.Settings).FirstOrDefaultAsync();
            QueueChatConfig? config = null;
            if (json != null)
            {
                var limits = PlayerQueueTierLimits.ForTier(await TierResolver.GetEffectiveTierAsync(db, ownerId));
                var s = PlayerQueueSettingsRules.Normalize(PlayerQueueSettingsRules.Parse(json), limits);
                if (s.Enabled) config = new QueueChatConfig(s, PlayerQueueChat.BuildMap(s.Commands));
            }
            _chatCache[ownerId] = (DateTime.UtcNow, config);
            return config;
        }

        /// <summary>
        /// Corre una operación con la cola del canal bloqueada. createIfMissing = crear la cola con las plantillas si no existe
        /// (el panel sí; el chat no, para no crear filas en canales que nunca la usaron). Devuelve default si no existe y no se crea.
        /// </summary>
        public async Task<T?> RunAsync<T>(long ownerId, bool createIfMissing, Func<QueueContext, Task<T>> work, bool notify = true)
        {
            var gate = _locks.GetOrAdd(ownerId, _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync();
            T? result;
            try
            {
                using var scope = _scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<DecatronDbContext>();
                var now = DateTime.UtcNow;
                var ch = createIfMissing
                    ? await PlayerQueueStore.GetOrCreateChannelAsync(db, ownerId, now)
                    : await db.PlayerQueueChannels.FirstOrDefaultAsync(c => c.ChannelOwnerId == ownerId);
                if (ch == null) return default;
                var limits = PlayerQueueTierLimits.ForTier(await TierResolver.GetEffectiveTierAsync(db, ownerId));
                var settings = PlayerQueueSettingsRules.Normalize(PlayerQueueSettingsRules.Parse(ch.Settings), limits);
                result = await work(new QueueContext(db, ch, settings, limits, now));
            }
            finally
            {
                gate.Release();
            }
            if (notify && Changed != null)
            {
                foreach (var h in Changed.GetInvocationList().Cast<Func<long, Task>>())
                {
                    try { await h(ownerId); } catch { /* un oyente roto no frena la cola */ }
                }
            }
            return result;
        }
    }
}
