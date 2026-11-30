-- Overlay de Promociones, etapa 2 (F9): mínimo del plan gratis. En las cuentas free la pieza fija no se puede apagar y sale cada
-- free_min_interval_minutes minutos durante free_min_duration_seconds segundos (aparte del mínimo de duración de los Topes). En los planes
-- de pago se puede apagar todo. La proporción «piezas del bot antes de cada tarjeta propia» deja de aplicarse por defecto (0 = sin proporción).
-- 2026-11-29. Aplicar como postgres: sudo -u postgres psql -d decatron_prod -v ON_ERROR_STOP=1 -f <este archivo>   (y en decatron_schema; ANTES de reiniciar el backend)
BEGIN;
ALTER TABLE promo_settings ADD COLUMN IF NOT EXISTS free_min_interval_minutes INTEGER NOT NULL DEFAULT 15 CHECK (free_min_interval_minutes BETWEEN 5 AND 240);
ALTER TABLE promo_settings ADD COLUMN IF NOT EXISTS free_min_duration_seconds INTEGER NOT NULL DEFAULT 10 CHECK (free_min_duration_seconds BETWEEN 3 AND 60);
ALTER TABLE promo_settings DROP CONSTRAINT IF EXISTS promo_settings_bot_per_own_check;
ALTER TABLE promo_settings ADD CONSTRAINT promo_settings_bot_per_own_check CHECK (bot_per_own BETWEEN 0 AND 10);
ALTER TABLE promo_settings ALTER COLUMN bot_per_own SET DEFAULT 0;
UPDATE promo_settings SET bot_per_own = 0;
COMMIT;
