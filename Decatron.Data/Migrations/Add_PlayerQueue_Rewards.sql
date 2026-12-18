-- Cola de jugadores (F3, 2026-12-17): recompensas de puntos de canal creadas por el bot (Twitch y Kick).
-- Solo la app que crea una recompensa puede manejar sus canjes, por eso el bot la crea y guarda su id.
-- Idempotente. Aplicar en decatron_prod y decatron_schema antes de reiniciar el backend.
BEGIN;

ALTER TABLE player_queue_channels ADD COLUMN IF NOT EXISTS twitch_reward_id varchar(64);
ALTER TABLE player_queue_channels ADD COLUMN IF NOT EXISTS kick_reward_id varchar(64);
-- Recompensa a la que pertenece el canje (Twitch la pide para cumplir o devolver).
ALTER TABLE player_queue_entries ADD COLUMN IF NOT EXISTS redemption_reward_id varchar(64);
-- Último intento de cumplir o devolver (para reintentar sin insistir de más).
ALTER TABLE player_queue_entries ADD COLUMN IF NOT EXISTS redemption_tries smallint NOT NULL DEFAULT 0;

COMMIT;
