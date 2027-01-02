-- Series (2027-01-02): vidas que manda el servidor de Minecraft y lista pública de jugadores. Reglas en Decatron.Services/Series/SeriesLives.cs.
-- Idempotente, solo agrega. Aplicar en decatron_prod y decatron_schema ANTES de reiniciar el backend.
BEGIN;
ALTER TABLE game_series ADD COLUMN IF NOT EXISTS public_players boolean NOT NULL DEFAULT false;  -- cualquiera puede leer la lista
ALTER TABLE game_series ADD COLUMN IF NOT EXISTS lives_at       timestamp;                       -- cuándo llegaron las vidas; NULL = nunca
ALTER TABLE game_series ADD COLUMN IF NOT EXISTS lives_sent     bigint NOT NULL DEFAULT 0;       -- hora del servidor en ese envío (ms), para descartar los que llegan tarde
ALTER TABLE game_series_members ADD COLUMN IF NOT EXISTS lives        smallint;                  -- NULL = todavía no ha entrado
ALTER TABLE game_series_members ADD COLUMN IF NOT EXISTS deaths       integer;
ALTER TABLE game_series_members ADD COLUMN IF NOT EXISTS out_since    timestamp;                 -- desde cuándo no le quedan vidas
ALTER TABLE game_series_members ADD COLUMN IF NOT EXISTS recovered    boolean NOT NULL DEFAULT false;
ALTER TABLE game_series_members ADD COLUMN IF NOT EXISTS hide_channel boolean NOT NULL DEFAULT false;  -- la lista pública no dice su canal
COMMIT;
