-- Watchtime F7 (.dev/plans/watchtime/PLAN.md): borra stream_watch_times, la tabla del contador viejo. Su tiempo ya está en
-- watchtime_totals (Watchtime_Seed_From_Legacy.sql); si a alguien le faltara, se detiene sin borrar nada.
-- Antes: respaldo con pg_dump -t stream_watch_times y el backend nuevo ya en marcha (el viejo la usa). Idempotente.
BEGIN;
DO $$
DECLARE missing integer;
BEGIN
  IF to_regclass('public.stream_watch_times') IS NULL THEN RETURN; END IF;
  SELECT count(*) INTO missing
  FROM stream_watch_times w
  LEFT JOIN watchtime_totals t ON t.tenant_id = w.tenant_id AND t.platform = 'twitch' AND t.channel_id = w.channel_id AND t.user_id = w.user_id
  WHERE t.id IS NULL OR t.total_seconds < w.total_minutes::bigint * 60;
  IF missing > 0 THEN RAISE EXCEPTION 'stream_watch_times: % personas con tiempo que no esta en watchtime_totals; no se borra nada', missing; END IF;
END $$;
DROP TABLE IF EXISTS public.stream_watch_times;
COMMIT;
