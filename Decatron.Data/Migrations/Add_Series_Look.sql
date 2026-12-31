-- Series S3b (2026-12-31): logo, fondo del Inicio, color propio y redes de la serie, editados en la pestaña «Aspecto» del panel.
-- Idempotente, solo agrega. Aplicar en decatron_prod y decatron_schema ANTES de reiniciar el backend.
BEGIN;
ALTER TABLE game_series ADD COLUMN IF NOT EXISTS logo_url       varchar(200);  -- NULL = sin logo
ALTER TABLE game_series ADD COLUMN IF NOT EXISTS background_url varchar(200);  -- fondo del Inicio del launcher; NULL = la miniatura
ALTER TABLE game_series ADD COLUMN IF NOT EXISTS accent         varchar(7);    -- #rrggbb; NULL = el color del launcher
ALTER TABLE game_series ADD COLUMN IF NOT EXISTS links          jsonb;         -- [{kind,url}] (SeriesLook); NULL = sin redes
COMMIT;
