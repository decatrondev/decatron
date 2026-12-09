-- Watchtime: recupera el historico a partir del chat guardado (chat_messages). El contador viejo solo sumaba a quien escribia
-- seguido y estuvo congelado del 2026-10-21 al 2026-11-29. Estimacion: el chat de cada canal se corta en sesiones (30 min sin
-- mensajes) y a cada persona se le cuenta de su primer a su ultimo mensaje dentro de cada sesion. Nunca baja un total (se queda
-- con el mayor). Sin el propio canal ni los bots que no cuentan. Repetible. Se corre como superusuario (sin RLS), con respaldo
-- previo de watchtime_totals. Plan: .dev/plans/watchtime/PLAN.md
-- Sin transaccion propia: correr con psql -1 (o dentro de BEGIN/ROLLBACK para ver el resultado sin aplicar).
WITH m AS (
  SELECT c.tenant_id, u.id AS owner_id, u.twitch_id AS ch, c.user_id AS uid, c.username AS un, c.timestamp AS t,
         CASE WHEN c.timestamp - lag(c.timestamp) OVER (PARTITION BY c.tenant_id, u.twitch_id ORDER BY c.timestamp) > interval '30 min'
              THEN 1 ELSE 0 END AS n
    FROM chat_messages c
    JOIN users u ON u.tenant_id = c.tenant_id AND u.login = lower(c.channel)
   WHERE c.user_id ~ '^[0-9]+$' AND u.twitch_id <> ''
), s AS (
  SELECT *, sum(n) OVER (PARTITION BY tenant_id, ch ORDER BY t) AS sid FROM m
), p AS (
  SELECT tenant_id, owner_id, ch, uid, sid, extract(epoch FROM max(t) - min(t)) AS secs, min(t) AS a, max(t) AS b,
         (array_agg(un ORDER BY t DESC))[1] AS un
    FROM s WHERE uid <> ch GROUP BY 1, 2, 3, 4, 5
), r AS (
  SELECT tenant_id, owner_id, ch, uid, (array_agg(un ORDER BY b DESC))[1] AS un, floor(sum(secs))::bigint AS secs, min(a) AS a, max(b) AS b
    FROM p GROUP BY 1, 2, 3, 4
)
INSERT INTO watchtime_totals (tenant_id, platform, channel_id, user_id, username, total_seconds, first_seen_at, last_seen_at, updated_at)
SELECT r.tenant_id, 'twitch', r.ch, r.uid, left(r.un, 100), r.secs, r.a AT TIME ZONE 'utc', r.b AT TIME ZONE 'utc', now() AT TIME ZONE 'utc'
  FROM r
 WHERE r.secs > 0
   AND NOT EXISTS (
         SELECT 1 FROM bot_catalog b WHERE b.platform = 'twitch' AND lower(b.username) = lower(r.un)
            AND NOT EXISTS (SELECT 1 FROM channel_bot_entries e WHERE e.tenant_id = r.tenant_id AND e.user_id = r.owner_id
                               AND e.platform = 'twitch' AND lower(e.username) = lower(r.un) AND (NOT e.enabled OR e.skip_counting = false)))
   AND NOT EXISTS (
         SELECT 1 FROM channel_bot_entries e WHERE e.tenant_id = r.tenant_id AND e.user_id = r.owner_id AND e.platform = 'twitch'
            AND lower(e.username) = lower(r.un) AND e.is_custom AND e.enabled AND coalesce(e.skip_counting, true))
ON CONFLICT (tenant_id, platform, channel_id, user_id) DO UPDATE
   SET total_seconds = EXCLUDED.total_seconds,
       first_seen_at = LEAST(watchtime_totals.first_seen_at, EXCLUDED.first_seen_at),
       updated_at    = EXCLUDED.updated_at
 WHERE EXCLUDED.total_seconds > watchtime_totals.total_seconds;
