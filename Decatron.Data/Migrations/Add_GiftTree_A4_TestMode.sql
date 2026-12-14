-- Árbol de regalos A4a + modo prueba de Mercado Pago por canal (2026-12-12).
-- Idempotente. Aplicar en decatron_schema y decatron_prod ANTES de reiniciar el backend.
BEGIN;

-- Canales en modo prueba: conectan Mercado Pago con test_token=true y sus cobros quedan marcados como prueba.
-- Lo maneja el dueño del sistema desde /admin. Uno por canal.
CREATE TABLE IF NOT EXISTS mercadopago_test_channels (
    id                bigserial    PRIMARY KEY,
    tenant_id         bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    channel_owner_id  bigint       NOT NULL,                 -- users.id del dueño del canal
    created_by        bigint       NOT NULL,
    created_at        timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_mercadopago_test_channels ON mercadopago_test_channels (tenant_id, channel_owner_id);

ALTER TABLE mercadopago_test_channels ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON mercadopago_test_channels;
CREATE POLICY tenant_isolation ON mercadopago_test_channels USING (tenant_id = (SELECT app_tenant_id())) WITH CHECK (tenant_id = (SELECT app_tenant_id()));
ALTER TABLE mercadopago_test_channels OWNER TO decatron_user;

-- Marca de prueba en la conexión, los cobros y los regalos.
ALTER TABLE mercadopago_connections ADD COLUMN IF NOT EXISTS test_mode boolean NOT NULL DEFAULT false;
ALTER TABLE mercadopago_payments    ADD COLUMN IF NOT EXISTS test_mode boolean NOT NULL DEFAULT false;
ALTER TABLE gift_tree_gifts         ADD COLUMN IF NOT EXISTS test_mode boolean NOT NULL DEFAULT false;

DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'decatron_app') THEN
        GRANT SELECT, INSERT, UPDATE, DELETE ON mercadopago_test_channels TO decatron_app;
        GRANT USAGE, SELECT ON SEQUENCE mercadopago_test_channels_id_seq TO decatron_app;
    END IF;
END $$;

COMMIT;
