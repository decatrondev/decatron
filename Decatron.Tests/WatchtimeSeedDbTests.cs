using Npgsql;
using Xunit;

namespace Decatron.Tests;

/// <summary>
/// Watchtime F1: la copia de stream_watch_times a watchtime_totals (Watchtime_Seed_From_Legacy.sql).
/// Corre sobre decatron_schema con DECATRON_APP_CONN (rol de la app, con RLS), en el tenant 1, y limpia lo que crea.
/// </summary>
public class WatchtimeSeedDbTests
{
    private static string? Owner => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
    private const string Channel = "test-wt-seed-ch";

    private static string SeedSql()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Decatron.csproj"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine(dir!.FullName, "Decatron.Data", "Migrations", "Watchtime_Seed_From_Legacy.sql"));
    }

    private static NpgsqlConnection Open()
    {
        var c = Decatron.Core.Interfaces.TenantNpgsql.Create(Owner!, 1);
        c.Open();
        if (Scalar<string>(c, "select current_database()") != "decatron_schema")
        { c.Dispose(); throw new InvalidOperationException("Base inesperada: solo decatron_schema"); }
        return c;
    }

    private static void Exec(NpgsqlConnection c, string sql) { using var cmd = new NpgsqlCommand(sql, c); cmd.ExecuteNonQuery(); }
    private static T Scalar<T>(NpgsqlConnection c, string sql) { using var cmd = new NpgsqlCommand(sql, c); return (T)Convert.ChangeType(cmd.ExecuteScalar()!, typeof(T)); }

    private static void Clean(NpgsqlConnection c)
    {
        Exec(c, $"delete from stream_watch_times where channel_id='{Channel}'");
        Exec(c, $"delete from watchtime_totals where channel_id='{Channel}'");
    }

    private static long Total(NpgsqlConnection c, string user)
        => Scalar<long>(c, $"select total_seconds from watchtime_totals where channel_id='{Channel}' and user_id='{user}'");

    [Fact(DisplayName = "Watchtime: la copia pasa minutos a segundos y suma la sesión abierta hasta la última vez visto")]
    public void Seed_ConvertsMinutesAndOpenSession()
    {
        if (string.IsNullOrWhiteSpace(Owner)) return;
        using var c = Open();
        Clean(c);
        try
        {
            Exec(c, $@"insert into stream_watch_times (channel_id, user_id, username, total_minutes, is_active, session_started_at, last_seen_at, created_at, updated_at) values
                ('{Channel}', 'u1', 'cerrado', 90, false, null, '2026-02-01 10:00', '2026-01-20 08:00', now()),
                ('{Channel}', 'u2', 'abierto', 10, true, '2026-12-09 10:00:00', '2026-12-09 10:02:30', '2026-03-01 08:00', now())");
            Exec(c, SeedSql());

            Assert.Equal(90 * 60, Total(c, "u1"));
            Assert.Equal(10 * 60 + 150, Total(c, "u2"));
            Assert.Equal(new DateTime(2026, 1, 20, 8, 0, 0),
                Scalar<DateTime>(c, $"select first_seen_at from watchtime_totals where channel_id='{Channel}' and user_id='u1'"));
            Assert.Equal("twitch", Scalar<string>(c, $"select platform from watchtime_totals where channel_id='{Channel}' and user_id='u1'"));
        }
        finally { Clean(c); }
    }

    [Fact(DisplayName = "Watchtime: repetir la copia no duplica, suma lo nuevo del contador viejo y nunca baja un total")]
    public void Seed_IsRepeatableAndNeverLowers()
    {
        if (string.IsNullOrWhiteSpace(Owner)) return;
        using var c = Open();
        Clean(c);
        try
        {
            Exec(c, $@"insert into stream_watch_times (channel_id, user_id, username, total_minutes, is_active, last_seen_at, created_at, updated_at) values
                ('{Channel}', 'u1', 'viejo', 30, false, '2026-11-01 10:00', '2026-01-20 08:00', now()),
                ('{Channel}', 'u2', 'otro', 5, false, '2026-11-01 10:00', '2026-01-20 08:00', now())");
            Exec(c, SeedSql());
            Exec(c, SeedSql());
            Assert.Equal(2L, Scalar<long>(c, $"select count(*) from watchtime_totals where channel_id='{Channel}'"));
            Assert.Equal(30 * 60, Total(c, "u1"));

            // El contador viejo siguió sumando y la persona se cambió el nombre
            Exec(c, $"update stream_watch_times set total_minutes=45, username='nuevo', last_seen_at='2026-12-01 10:00' where channel_id='{Channel}' and user_id='u1'");
            // El contador nuevo ya juntó más de lo que tiene el viejo
            Exec(c, $"update watchtime_totals set total_seconds=99999 where channel_id='{Channel}' and user_id='u2'");
            Exec(c, SeedSql());

            Assert.Equal(45 * 60, Total(c, "u1"));
            Assert.Equal("nuevo", Scalar<string>(c, $"select username from watchtime_totals where channel_id='{Channel}' and user_id='u1'"));
            Assert.Equal(99999, Total(c, "u2"));
        }
        finally { Clean(c); }
    }
}
