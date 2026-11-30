-- Overlay de Promociones, etapa 2 (F10): variables configurables.
-- * {{commands}}: el dueño fija cuántos comandos muestra el modo automático y una lista de exclusión (promo_settings); el streamer elige
--   «automático» o «elegidos» (lista ordenada de sus comandos, hasta 8) en promo_channel_settings. El texto se arma en el servidor.
-- * Variables propias del streamer ({{discord}}, {{horario}}…): JSON {nombre: valor} en promo_channel_settings.custom_variables; solo para sus promos.
-- 2026-11-29. Aplicar como postgres: sudo -u postgres psql -d decatron_prod -v ON_ERROR_STOP=1 -f <este archivo>   (y en decatron_schema; ANTES de reiniciar el backend)
BEGIN;
ALTER TABLE promo_settings ADD COLUMN IF NOT EXISTS commands_auto_count INTEGER NOT NULL DEFAULT 5 CHECK (commands_auto_count BETWEEN 1 AND 10);
ALTER TABLE promo_settings ADD COLUMN IF NOT EXISTS commands_excluded TEXT NOT NULL
    DEFAULT '["dstart","dpause","dplay","dreset","dstop","dtimer","so","raffle","setrango","rankup","rankdown","win","loss"]';
ALTER TABLE promo_channel_settings ADD COLUMN IF NOT EXISTS commands_mode TEXT NOT NULL DEFAULT 'auto' CHECK (commands_mode IN ('auto', 'pick'));
ALTER TABLE promo_channel_settings ADD COLUMN IF NOT EXISTS commands_pick TEXT NOT NULL DEFAULT '[]';
ALTER TABLE promo_channel_settings ADD COLUMN IF NOT EXISTS custom_variables TEXT NOT NULL DEFAULT '{}';
COMMIT;
