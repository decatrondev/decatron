-- Biblioteca de sonidos (2026-12-24): abrirla a todas las cuentas y poder volver atrás sin desplegar. Solo agrega. Idempotente.
-- sound_library_settings.open_to_all: apagado de base. Prendido, cada cuenta pasa al panel nuevo la primera vez que lo abre.
-- sound_board_channels.access: null = sigue al interruptor general; on / off = decidido a mano para esa cuenta.
ALTER TABLE sound_library_settings ADD COLUMN IF NOT EXISTS open_to_all boolean NOT NULL DEFAULT false;
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'sound_board_channels' AND column_name = 'access') THEN
        ALTER TABLE sound_board_channels ADD COLUMN access varchar(10);
        -- Las que ya estaban prendidas (la cuenta de prueba) no dependen del interruptor general. Solo la primera vez.
        UPDATE sound_board_channels SET access = 'on' WHERE enabled;
    END IF;
END $$;
