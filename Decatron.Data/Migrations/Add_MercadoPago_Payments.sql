-- Mercado Pago (MP2): cobros de tips con Mercado Pago.
-- mercadopago_payments: cada intento de pago (preferencia) hasta que Mercado Pago lo aprueba; un pago aprobado registra el tip una sola vez.
-- tips_history.payment_provider: con qué se pagó cada tip (paypal | mercadopago).
-- Idempotente. Aplicar antes de reiniciar el backend.
BEGIN;

ALTER TABLE tips_history ADD COLUMN IF NOT EXISTS payment_provider varchar(20) NOT NULL DEFAULT 'paypal';

CREATE TABLE IF NOT EXISTS mercadopago_payments (
    id                  bigserial     PRIMARY KEY,
    tenant_id           bigint        NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    channel_owner_id    bigint        NOT NULL,
    channel_name        varchar(100)  NOT NULL,
    external_reference  varchar(64)   NOT NULL,               -- lo generamos nosotros; vuelve en el pago
    preference_id       varchar(100),
    purpose             varchar(20)   NOT NULL DEFAULT 'tip', -- tip | gift (Árbol de regalos)
    donor_name          varchar(100)  NOT NULL,
    message             varchar(500),
    amount              numeric(12,2) NOT NULL,               -- en la moneda del streamer (lo que cuenta para timer y rankings)
    currency            varchar(10)   NOT NULL,
    local_amount        numeric(14,2) NOT NULL,               -- lo que cobra Mercado Pago
    local_currency      varchar(10)   NOT NULL,
    rate                numeric(18,8) NOT NULL,               -- local por unidad de la moneda del streamer
    status              varchar(30)   NOT NULL DEFAULT 'created', -- created | pending | approved | rejected | cancelled | refunded | charged_back
    mp_payment_id       bigint,
    tip_id              integer,
    created_at          timestamp     NOT NULL DEFAULT (now() AT TIME ZONE 'utc'),
    updated_at          timestamp     NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_mercadopago_payments_ref ON mercadopago_payments (external_reference);
CREATE UNIQUE INDEX IF NOT EXISTS ux_mercadopago_payments_payment ON mercadopago_payments (mp_payment_id) WHERE mp_payment_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_mercadopago_payments_channel ON mercadopago_payments (tenant_id, channel_owner_id, created_at DESC);

ALTER TABLE mercadopago_payments ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON mercadopago_payments;
CREATE POLICY tenant_isolation ON mercadopago_payments USING (tenant_id = (SELECT app_tenant_id())) WITH CHECK (tenant_id = (SELECT app_tenant_id()));

ALTER TABLE mercadopago_payments OWNER TO decatron_user;
DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'decatron_app') THEN
        GRANT SELECT, INSERT, UPDATE, DELETE ON mercadopago_payments TO decatron_app;
        GRANT USAGE, SELECT ON SEQUENCE mercadopago_payments_id_seq TO decatron_app;
    END IF;
END $$;

COMMIT;
