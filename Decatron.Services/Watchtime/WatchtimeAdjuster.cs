using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Decatron.Core.Interfaces;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;

namespace Decatron.Services.Watchtime
{
    /// <summary>
    /// Correcciones a mano del tiempo de una persona (panel, pestaña Ranking). Cambia watchtime_totals, deja «Este mes» coherente
    /// y guarda cada cambio en watchtime_adjustments. Corre en el tenant del contexto (RLS).
    /// </summary>
    public class WatchtimeAdjuster
    {
        public const string Add = "add", Subtract = "subtract", Zero = "zero";
        public const long MaxSeconds = 10_000L * 3600;
        public const int MaxReason = 200;
        public const int HistorySize = 20;

        public sealed record Entry(string Username, long Before, long After, long MonthDelta, string Reason, string ActorName, DateTime CreatedAt);

        private readonly string _conn;

        public WatchtimeAdjuster(IConfiguration configuration)
            => _conn = configuration.GetConnectionString("DefaultConnection") ?? "";

        /// <summary>Cuánto queda: el histórico nunca baja de cero.</summary>
        public static long After(long before, string mode, long seconds) => mode switch
        {
            Add => before + seconds,
            Subtract => Math.Max(0, before - seconds),
            _ => 0,
        };

        /// <summary>
        /// Cuánto queda en el mes. Con <paramref name="includeMonth"/> cambia igual que el histórico; sin eso solo baja
        /// lo necesario para no superarlo.
        /// </summary>
        public static long MonthAfter(long month, long totalAfter, string mode, long seconds, bool includeMonth)
            => Math.Min(includeMonth ? After(month, mode, seconds) : month, totalAfter);

        /// <summary>null si la persona no tiene tiempo registrado en el canal.</summary>
        public async Task<(long Before, long After)?> AdjustAsync(string channelId, string userId, string mode, long seconds, bool includeMonth,
            string reason, long actorId, string actorName, DateTime nowUtc)
        {
            await using var conn = TenantNpgsql.Create(_conn);
            await conn.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var result = await AdjustAsync(conn, tx, channelId, userId, mode, seconds, includeMonth, reason, actorId, actorName, nowUtc);
            await tx.CommitAsync();
            return result;
        }

        public static async Task<(long Before, long After)?> AdjustAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string channelId, string userId,
            string mode, long seconds, bool includeMonth, string reason, long actorId, string actorName, DateTime nowUtc)
        {
            NpgsqlCommand Cmd(string sql, params (string Name, object Value)[] extra)
            {
                var cmd = new NpgsqlCommand(sql, conn, tx);
                cmd.Parameters.AddWithValue("ch", channelId);
                cmd.Parameters.AddWithValue("u", userId);
                foreach (var (name, value) in extra)
                {
                    if (value is DateTime d) cmd.Parameters.Add(new NpgsqlParameter(name, NpgsqlDbType.Timestamp) { Value = DateTime.SpecifyKind(d, DateTimeKind.Unspecified) });
                    else cmd.Parameters.AddWithValue(name, value);
                }
                return cmd;
            }

            // Bloquea primero el histórico, como el conteo por ticks
            long before; string username;
            await using (var cmd = Cmd("SELECT total_seconds, username FROM watchtime_totals WHERE platform = 'twitch' AND channel_id = @ch AND user_id = @u FOR UPDATE"))
            await using (var r = await cmd.ExecuteReaderAsync())
            {
                if (!await r.ReadAsync()) return null;
                (before, username) = (r.GetInt64(0), r.GetString(1));
            }
            var after = After(before, mode, seconds);
            await using (var cmd = Cmd("UPDATE watchtime_totals SET total_seconds = @s, updated_at = now() AT TIME ZONE 'utc' WHERE platform = 'twitch' AND channel_id = @ch AND user_id = @u", ("s", after)))
                await cmd.ExecuteNonQueryAsync();

            // El mes es la suma de sus directos; lo que se agrega a mano va en una fila propia del mes
            var start = new DateTime(nowUtc.Year, nowUtc.Month, 1);
            var own = $"{WatchtimeRanking.AdjustPrefix}{start:yyyy-MM}";
            var rows = new List<(long Id, int Seconds)>();
            long month = 0;
            await using (var cmd = Cmd(@"SELECT id, seconds FROM watchtime_streams WHERE platform = 'twitch' AND channel_id = @ch AND user_id = @u
                  AND stream_started_at >= @a AND stream_started_at < @b ORDER BY (stream_id = @own) DESC, stream_started_at, id FOR UPDATE",
                  ("a", start), ("b", start.AddMonths(1)), ("own", own)))
            await using (var r = await cmd.ExecuteReaderAsync())
                while (await r.ReadAsync()) { rows.Add((r.GetInt64(0), r.GetInt32(1))); month += rows[^1].Seconds; }

            var monthDelta = MonthAfter(month, after, mode, seconds, includeMonth) - month;
            if (monthDelta > 0)
            {
                await using var cmd = Cmd(@"INSERT INTO watchtime_streams (platform, channel_id, stream_id, stream_started_at, user_id, username, seconds)
                    VALUES ('twitch', @ch, @own, @a, @u, @n, @s)
                    ON CONFLICT (tenant_id, platform, channel_id, stream_id, user_id) DO UPDATE SET seconds = watchtime_streams.seconds + EXCLUDED.seconds",
                    ("own", own), ("a", start), ("n", username), ("s", (int)monthDelta));
                await cmd.ExecuteNonQueryAsync();
            }
            // Al bajar, primero lo agregado a mano y luego desde el directo más antiguo: el actual es lo último que se toca
            var left = -monthDelta;
            foreach (var (id, secs) in rows)
            {
                if (left <= 0) break;
                var cut = (int)Math.Min(left, secs);
                left -= cut;
                await using var cmd = Cmd("UPDATE watchtime_streams SET seconds = seconds - @cut WHERE id = @id", ("cut", cut), ("id", id));
                await cmd.ExecuteNonQueryAsync();
            }

            await using (var cmd = Cmd(@"INSERT INTO watchtime_adjustments (platform, channel_id, user_id, username, seconds_before, seconds_after, month_delta, reason, actor_id, actor_name)
                VALUES ('twitch', @ch, @u, @n, @x, @y, @m, left(@reason, 200), @actor, left(@actorName, 100))",
                ("n", username), ("x", before), ("y", after), ("m", monthDelta), ("reason", reason), ("actor", actorId), ("actorName", actorName)))
                await cmd.ExecuteNonQueryAsync();
            return (before, after);
        }

        /// <summary>Las últimas correcciones del canal, la más reciente primero.</summary>
        public async Task<List<Entry>> HistoryAsync(string channelId)
        {
            await using var conn = TenantNpgsql.Create(_conn);
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(@"SELECT username, seconds_before, seconds_after, month_delta, reason, actor_name, created_at
                FROM watchtime_adjustments WHERE platform = 'twitch' AND channel_id = @ch ORDER BY id DESC LIMIT @n", conn);
            cmd.Parameters.AddWithValue("ch", channelId);
            cmd.Parameters.AddWithValue("n", HistorySize);
            var list = new List<Entry>();
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
                list.Add(new Entry(r.GetString(0), r.GetInt64(1), r.GetInt64(2), r.GetInt64(3), r.GetString(4), r.GetString(5),
                    DateTime.SpecifyKind(r.GetDateTime(6), DateTimeKind.Utc)));
            return list;
        }
    }
}
