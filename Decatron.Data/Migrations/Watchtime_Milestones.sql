-- Watchtime: avisos de hitos en el chat ("llego a 100 horas"). Apagados por defecto.
-- milestones: lista JSON [{"hours":100,"message":""}]; vacio = la lista de Decatron (WatchtimeMilestones.cs).
-- Idempotente. Aplicar antes de reiniciar el backend.
BEGIN;
ALTER TABLE watchtime_command_configs
  ADD COLUMN IF NOT EXISTS milestones_enabled boolean NOT NULL DEFAULT false,
  ADD COLUMN IF NOT EXISTS milestones text NOT NULL DEFAULT '',
  ADD COLUMN IF NOT EXISTS milestone_every_hours integer NOT NULL DEFAULT 1000,
  ADD COLUMN IF NOT EXISTS milestone_message text NOT NULL DEFAULT '',
  ADD COLUMN IF NOT EXISTS milestone_lurkers boolean NOT NULL DEFAULT false;
COMMIT;
