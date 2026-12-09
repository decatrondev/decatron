-- Watchtime F4 (.dev/plans/watchtime/PLAN.md): textos editables de !watchtime top y !watchtime usuario.
-- Vacío = el texto por defecto de Decatron en el idioma del canal. Idempotente.
BEGIN;
ALTER TABLE watchtime_command_configs
  ADD COLUMN IF NOT EXISTS top_message text NOT NULL DEFAULT '',
  ADD COLUMN IF NOT EXISTS top_empty_message text NOT NULL DEFAULT '',
  ADD COLUMN IF NOT EXISTS other_message text NOT NULL DEFAULT '',
  ADD COLUMN IF NOT EXISTS not_found_message text NOT NULL DEFAULT '';
COMMIT;
