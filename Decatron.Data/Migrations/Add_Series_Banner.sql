-- Series S3a (2026-12-29): banner propio de la serie (1920×480), hecho en la pestaña «Aspecto» del panel.
-- Idempotente, solo agrega. Aplicar en decatron_prod y decatron_schema ANTES de reiniciar el backend.
BEGIN;
ALTER TABLE game_series ADD COLUMN IF NOT EXISTS banner_url    varchar(200);  -- la imagen ya dibujada; NULL = sin banner
ALTER TABLE game_series ADD COLUMN IF NOT EXISTS banner_design jsonb;         -- SeriesBannerDesign: para volver a editarlo
COMMIT;
