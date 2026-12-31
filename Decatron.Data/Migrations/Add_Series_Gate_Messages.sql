-- Series S4 (2026-12-31): mensajes propios de la puerta del servidor, escritos en el panel.
-- Idempotente, solo agrega. Aplicar en decatron_prod y decatron_schema ANTES de reiniciar el backend.
BEGIN;
ALTER TABLE game_series ADD COLUMN IF NOT EXISTS gate_messages jsonb;  -- SeriesGateMessages; NULL = los de fábrica
COMMIT;
