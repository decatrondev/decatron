using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Decatron.Core.Helpers;
using Decatron.Data;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Decatron.Services.Series
{
    /// <summary>Lo que recibe cada operación: la base, el dueño, los límites de su plan y la hora.</summary>
    public sealed record SeriesContext(DecatronDbContext Db, long OwnerId, SeriesTierLimits Limits, DateTime Now);

    /// <summary>
    /// Punto único para tocar las series de un canal: una operación a la vez por canal, así no se pasan los cupos ni los límites del plan.
    /// </summary>
    public sealed class SeriesService
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly IConfiguration _config;
        private readonly ConcurrentDictionary<long, SemaphoreSlim> _locks = new();

        public SeriesService(IServiceScopeFactory scopes, IConfiguration config) { _scopes = scopes; _config = config; }

        /// <summary>
        /// ¿Este canal puede usar las series? Mientras no exista la puerta del servidor solo las ven los canales de prueba
        /// (Series:PilotChannels). Series:OpenToAll = true las abre para todos. Se lee en cada consulta: no hace falta reiniciar.
        /// </summary>
        public bool IsAvailable(string? login) =>
            _config.GetValue<bool>("Series:OpenToAll") ||
            (login != null && (_config.GetSection("Series:PilotChannels").Get<string[]>() ?? Array.Empty<string>()).Contains(login, StringComparer.OrdinalIgnoreCase));

        public async Task<T> RunAsync<T>(long ownerId, Func<SeriesContext, Task<T>> work)
        {
            var gate = _locks.GetOrAdd(ownerId, _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync();
            try
            {
                using var scope = _scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<DecatronDbContext>();
                var limits = SeriesTierLimits.ForTier(await TierResolver.GetEffectiveTierAsync(db, ownerId));
                return await work(new SeriesContext(db, ownerId, limits, DateTime.UtcNow));
            }
            finally { gate.Release(); }
        }
    }
}
