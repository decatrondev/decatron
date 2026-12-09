-- Watchtime F6 (.dev/plans/watchtime/PLAN.md): página pública del ranking (/watchtime/{canal}). Apagada hasta que el streamer la
-- active: muestra cuánto tiempo pasa cada persona en el canal, también de quienes no escriben. Idempotente.
BEGIN;
ALTER TABLE watchtime_command_configs
  ADD COLUMN IF NOT EXISTS public_ranking boolean NOT NULL DEFAULT false;
COMMIT;
