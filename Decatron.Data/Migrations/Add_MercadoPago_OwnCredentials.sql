-- Mercado Pago: conectar con las credenciales de la aplicación propia del streamer (2026-12-14).
-- Con OAuth, Mercado Pago marca los cobros como de nuestra aplicación (marketplace) y exige que la aplicación
-- y la cuenta sean del mismo país: una cuenta de Chile no puede cobrar con la aplicación de Perú.
-- Con el Client ID y Client Secret de la aplicación del streamer, el cobro es de su propia aplicación (marketplace NONE).
-- auth_mode: oauth | own. own_client_secret se guarda cifrado (convertidor de la base), igual que los tokens.
ALTER TABLE mercadopago_connections ADD COLUMN IF NOT EXISTS auth_mode varchar(10) NOT NULL DEFAULT 'oauth';
ALTER TABLE mercadopago_connections ADD COLUMN IF NOT EXISTS own_client_id varchar(100);
ALTER TABLE mercadopago_connections ADD COLUMN IF NOT EXISTS own_client_secret text;
