-- Watchtime: rangos por horas con nombres del canal. Apagados por defecto.
-- ranks: lista JSON [{"hours":10,"name":"Habitual"}]; vacio = la lista de Decatron en el idioma del canal (WatchtimeRanks.cs).
-- Idempotente. Aplicar antes de reiniciar el backend.
BEGIN;
ALTER TABLE watchtime_command_configs
  ADD COLUMN IF NOT EXISTS ranks_enabled boolean NOT NULL DEFAULT false,
  ADD COLUMN IF NOT EXISTS ranks text NOT NULL DEFAULT '';
COMMIT;
