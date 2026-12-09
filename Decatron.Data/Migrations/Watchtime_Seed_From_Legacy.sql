-- Watchtime rehecho, F1: copia el tiempo acumulado en stream_watch_times (desde 2026-01) a watchtime_totals como
-- histórico inicial. Se corre como superusuario (sin RLS) y conserva el tenant_id de cada fila.
-- Repetible: si la fila ya existe, se queda con el mayor de los dos totales, así que se puede volver a correr justo
-- antes del cambio de F2 para sumar lo que el contador viejo siguió juntando, sin duplicar nada.
-- Sesión abierta: se suma hasta last_seen_at (lo último confirmado), no hasta ahora.
BEGIN;

INSERT INTO watchtime_totals (tenant_id, platform, channel_id, user_id, username, total_seconds, first_seen_at, last_seen_at, updated_at)
SELECT w.tenant_id,
       'twitch',
       w.channel_id,
       w.user_id,
       left(w.username, 100),
       (w.total_minutes::bigint * 60)
         + CASE WHEN w.is_active AND w.session_started_at IS NOT NULL AND w.last_seen_at > w.session_started_at
                THEN floor(extract(epoch FROM (w.last_seen_at - w.session_started_at)))::bigint
                ELSE 0 END,
       w.created_at,
       w.last_seen_at,
       now() AT TIME ZONE 'utc'
FROM stream_watch_times w
WHERE w.channel_id <> '' AND w.user_id <> ''
ON CONFLICT (tenant_id, platform, channel_id, user_id) DO UPDATE
   SET total_seconds = GREATEST(watchtime_totals.total_seconds, EXCLUDED.total_seconds),
       first_seen_at = LEAST(watchtime_totals.first_seen_at, EXCLUDED.first_seen_at),
       last_seen_at  = GREATEST(watchtime_totals.last_seen_at, EXCLUDED.last_seen_at),
       username      = CASE WHEN EXCLUDED.last_seen_at >= watchtime_totals.last_seen_at
                            THEN EXCLUDED.username ELSE watchtime_totals.username END,
       updated_at    = EXCLUDED.updated_at;

COMMIT;
