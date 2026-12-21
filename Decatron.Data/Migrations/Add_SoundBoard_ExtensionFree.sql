-- Biblioteca de sonidos F7.1 (2026-12-21): «Gratis desde la extensión», por botón. Apagado de base (decidido por el usuario): si el
-- streamer no lo enciende, desde la extensión de Twitch ese botón no suena gratis, tenga o no el comando encendido.
-- Solo agrega. Idempotente. No cambia ningún botón existente.
ALTER TABLE sound_board_buttons ADD COLUMN IF NOT EXISTS extension_free boolean NOT NULL DEFAULT false;
