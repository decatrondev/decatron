-- Biblioteca de sonidos (F3.2, 2026-12-18): una recompensa puede disparar un botón distinto en cada perfil (suena el del
-- perfil activo). Se agrega board_id y la unicidad pasa a ser por perfil. La tabla estaba vacía en prod y en schema al
-- aplicarlo (el tablero todavía no se armó en ninguna cuenta). Solo toca una tabla nueva de F1. Idempotente.
-- Add_SoundLibrary.sql ya lo trae para instalaciones nuevas.
BEGIN;
ALTER TABLE sound_board_button_rewards ADD COLUMN IF NOT EXISTS board_id bigint REFERENCES sound_boards(id) ON DELETE CASCADE;
UPDATE sound_board_button_rewards r SET board_id = b.board_id
  FROM sound_board_buttons b WHERE b.id = r.button_id AND r.board_id IS NULL;
ALTER TABLE sound_board_button_rewards ALTER COLUMN board_id SET NOT NULL;
CREATE UNIQUE INDEX IF NOT EXISTS ux_sound_board_button_rewards_board
  ON sound_board_button_rewards (tenant_id, channel_owner_id, board_id, platform, reward_id);
DROP INDEX IF EXISTS ux_sound_board_button_rewards;
COMMIT;
