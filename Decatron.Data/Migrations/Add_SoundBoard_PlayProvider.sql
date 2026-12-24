-- Biblioteca de sonidos F9 (2026-12-24): por qué medio se pagó una propina con sonido (paypal | mercadopago | test), para las
-- estadísticas de ingresos. test = pago de prueba: no cuenta en ninguna estadística. Solo agrega. Idempotente.
ALTER TABLE sound_board_plays ADD COLUMN IF NOT EXISTS provider varchar(20);
