-- Watchtime: completa el ranking de diciembre de 2026 con el chat guardado, del 1 de diciembre hasta que empezo el conteo
-- por directo (2026-12-09 09:50 UTC). Misma estimacion que Watchtime_Recover_From_Chat.sql: el chat se corta en sesiones
-- (30 min sin mensajes) y cada persona suma de su primer a su ultimo mensaje de cada sesion, tambien fuera del directo.
-- Una fila por persona con stream_id 'chat-2026-12': no es un directo, solo suma en la vista del mes. No toca watchtime_totals
-- (ya incluye ese tiempo). Repetible. Correr como superusuario (sin RLS) con psql -1, con respaldo previo de watchtime_streams.
-- chat_messages.timestamp guarda la hora UTC con la zona de Lima: AT TIME ZONE 'America/Lima' devuelve la hora UTC.
WITH m AS (
  SELECT c.tenant_id, u.id AS owner_id, u.twitch_id AS ch, c.user_id AS uid, c.username AS un,
         c.timestamp AT TIME ZONE 'America/Lima' AS t
    FROM chat_messages c
    JOIN users u ON u.tenant_id = c.tenant_id AND u.login = lower(c.channel)
   WHERE c.user_id ~ '^[0-9]+$' AND u.twitch_id <> ''
     AND c.timestamp >= timestamp '2026-12-01 00:00' AT TIME ZONE 'America/Lima'
     AND c.timestamp <  timestamp '2026-12-09 09:50' AT TIME ZONE 'America/Lima'
), g AS (
  SELECT *, CASE WHEN t - lag(t) OVER (PARTITION BY tenant_id, ch ORDER BY t) > interval '30 min' THEN 1 ELSE 0 END AS n FROM m
), s AS (
  SELECT *, sum(n) OVER (PARTITION BY tenant_id, ch ORDER BY t) AS sid FROM g
), p AS (
  SELECT tenant_id, owner_id, ch, uid, sid, extract(epoch FROM max(t) - min(t)) AS secs, min(t) AS a, max(t) AS b,
         (array_agg(un ORDER BY t DESC))[1] AS un
    FROM s WHERE uid <> ch GROUP BY 1, 2, 3, 4, 5
), r AS (
  SELECT tenant_id, owner_id, ch, uid, (array_agg(un ORDER BY b DESC))[1] AS un, floor(sum(secs))::int AS secs, min(a) AS a, max(b) AS b
    FROM p GROUP BY 1, 2, 3, 4
)
INSERT INTO watchtime_streams (tenant_id, platform, channel_id, stream_id, stream_started_at, user_id, username, seconds, first_seen_at, last_seen_at)
SELECT r.tenant_id, 'twitch', r.ch, 'chat-2026-12', timestamp '2026-12-01 00:00', r.uid, left(r.un, 100), r.secs, r.a, r.b
  FROM r
 WHERE r.secs > 0
   AND NOT EXISTS (
         SELECT 1 FROM bot_catalog b WHERE b.platform = 'twitch' AND lower(b.username) = lower(r.un)
            AND NOT EXISTS (SELECT 1 FROM channel_bot_entries e WHERE e.tenant_id = r.tenant_id AND e.user_id = r.owner_id
                               AND e.platform = 'twitch' AND lower(e.username) = lower(r.un) AND (NOT e.enabled OR e.skip_counting = false)))
   AND NOT EXISTS (
         SELECT 1 FROM channel_bot_entries e WHERE e.tenant_id = r.tenant_id AND e.user_id = r.owner_id AND e.platform = 'twitch'
            AND lower(e.username) = lower(r.un) AND e.is_custom AND e.enabled AND coalesce(e.skip_counting, true))
ON CONFLICT (tenant_id, platform, channel_id, stream_id, user_id) DO UPDATE
   SET seconds = EXCLUDED.seconds, username = EXCLUDED.username, first_seen_at = EXCLUDED.first_seen_at, last_seen_at = EXCLUDED.last_seen_at;
