-- Biblioteca de sonidos F4.4: sonido elegido en una propina de Mercado Pago.
-- El cobro queda pendiente hasta que Mercado Pago lo aprueba; al registrar la propina se dispara este botón.
-- Solo agrega, idempotente. PayPal lo lleva en custom_id (no necesita columna).
ALTER TABLE mercadopago_payments ADD COLUMN IF NOT EXISTS sound_button_id bigint;
