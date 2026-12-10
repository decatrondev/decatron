using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;

namespace Decatron.Services.Watchtime
{
    /// <summary>
    /// Escritura del watchtime (watchtime_totals y watchtime_streams). Una sentencia por tabla para todo el tick de un canal.
    /// Corre en el tenant del contexto (RLS). Plan: .dev/plans/watchtime/PLAN.md
    /// </summary>
    public class WatchtimeStore
    {
        public sealed record Added(string UserId, string Username, long TotalSeconds);

        private readonly string _conn;

        public WatchtimeStore(IConfiguration configuration)
            => _conn = configuration.GetConnectionString("DefaultConnection") ?? "";

        /// <summary>Para pruebas: con una cadena de conexión directa.</summary>
        public WatchtimeStore(string connectionString) => _conn = connectionString;

        /// <summary>
        /// Suma <paramref name="seconds"/> al histórico y al directo de cada persona. Repetidos en la lista cuentan una vez.
        /// Devuelve el histórico de cada una ya sumado.
        /// </summary>
        public async Task<List<Added>> AddSecondsAsync(string platform, string channelId, string streamId, DateTime streamStartedAtUtc,
            IReadOnlyDictionary<string, string> viewers, int seconds)
        {
            var added = new List<Added>();
            if (seconds <= 0 || viewers.Count == 0) return added;
            var ids = viewers.Keys.Where(k => !string.IsNullOrWhiteSpace(k)).Distinct().ToArray();
            if (ids.Length == 0) return added;
            var names = ids.Select(id => viewers.TryGetValue(id, out var n) ? (n ?? "") : "").ToArray();

            await using var conn = Decatron.Core.Interfaces.TenantNpgsql.Create(_conn);
            await conn.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();

            const string totals = @"
INSERT INTO watchtime_totals (platform, channel_id, user_id, username, total_seconds, first_seen_at, last_seen_at, updated_at)
SELECT @p, @ch, t.u, left(t.n, 100), @s, now() AT TIME ZONE 'utc', now() AT TIME ZONE 'utc', now() AT TIME ZONE 'utc'
FROM unnest(@ids, @names) AS t(u, n)
ON CONFLICT (tenant_id, platform, channel_id, user_id) DO UPDATE
   SET total_seconds = watchtime_totals.total_seconds + EXCLUDED.total_seconds,
       username      = CASE WHEN EXCLUDED.username <> '' THEN EXCLUDED.username ELSE watchtime_totals.username END,
       last_seen_at  = EXCLUDED.last_seen_at,
       updated_at    = EXCLUDED.updated_at
RETURNING user_id, username, total_seconds";

            const string streams = @"
INSERT INTO watchtime_streams (platform, channel_id, stream_id, stream_started_at, user_id, username, seconds, first_seen_at, last_seen_at)
SELECT @p, @ch, @sid, @started, t.u, left(t.n, 100), @s, now() AT TIME ZONE 'utc', now() AT TIME ZONE 'utc'
FROM unnest(@ids, @names) AS t(u, n)
ON CONFLICT (tenant_id, platform, channel_id, stream_id, user_id) DO UPDATE
   SET seconds      = watchtime_streams.seconds + EXCLUDED.seconds,
       username     = CASE WHEN EXCLUDED.username <> '' THEN EXCLUDED.username ELSE watchtime_streams.username END,
       last_seen_at = EXCLUDED.last_seen_at";

            foreach (var sql in new[] { totals, streams })
            {
                await using var cmd = new NpgsqlCommand(sql, conn, tx);
                cmd.Parameters.AddWithValue("p", platform);
                cmd.Parameters.AddWithValue("ch", channelId);
                cmd.Parameters.AddWithValue("s", seconds);
                cmd.Parameters.Add(new NpgsqlParameter("ids", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = ids });
                cmd.Parameters.Add(new NpgsqlParameter("names", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = names });
                cmd.Parameters.AddWithValue("sid", streamId);
                cmd.Parameters.Add(new NpgsqlParameter("started", NpgsqlDbType.Timestamp) { Value = DateTime.SpecifyKind(streamStartedAtUtc, DateTimeKind.Unspecified) });
                await using var r = await cmd.ExecuteReaderAsync(); // solo el histórico devuelve filas
                while (await r.ReadAsync()) added.Add(new Added(r.GetString(0), r.GetString(1), r.GetInt64(2)));
            }
            await tx.CommitAsync();
            return added;
        }
    }
}
