-- Watchtime F3 (.dev/plans/watchtime/PLAN.md): !watchtime pasa a responder el histórico del canal. Los mensajes por defecto
-- decían "viendo el stream" con {hours}/{minutes}; se cambian SOLO en las filas que siguen con el texto por defecto exacto
-- (nadie los editó). Un mensaje personalizado no se toca. Idempotente.
BEGIN;
UPDATE watchtime_command_configs
   SET custom_message = '@{user} llevas {total} viendo el canal ({position})', updated_at = now() AT TIME ZONE 'utc'
 WHERE custom_message = '@{user} llevas {hours} hora(s) {minutes} minuto(s) viendo el stream';
UPDATE watchtime_command_configs
   SET first_time_message = '@{user} ¡es tu primera vez en el canal! Ya llevas {total} — ¡bienvenido/a!', updated_at = now() AT TIME ZONE 'utc'
 WHERE first_time_message = '@{user} ¡es tu primera vez en el stream! Ya llevas {hours} hora(s) {minutes} minuto(s) — ¡bienvenido/a!';
ALTER TABLE watchtime_command_configs
  ALTER COLUMN custom_message SET DEFAULT '@{user} llevas {total} viendo el canal ({position})',
  ALTER COLUMN first_time_message SET DEFAULT '@{user} ¡es tu primera vez en el canal! Ya llevas {total} — ¡bienvenido/a!';
COMMIT;
