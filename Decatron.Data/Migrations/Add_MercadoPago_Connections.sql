-- Mercado Pago: cuenta conectada por canal (OAuth) para recibir pagos a su nombre (tips y Árbol de regalos).
-- Los tokens los guarda cifrados el backend (ENC:...). Una por canal. Por tenant, con RLS.
-- Idempotente. Aplicar antes de reiniciar el backend.
BEGIN;

CREATE TABLE IF NOT EXISTS mercadopago_connections (
    id                bigserial    PRIMARY KEY,
    tenant_id         bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    channel_owner_id  bigint       NOT NULL,                 -- users.id del dueño del canal
    mp_user_id        bigint       NOT NULL,                 -- user_id de la cuenta de Mercado Pago
    nickname          varchar(200),
    site_id           varchar(10)  NOT NULL DEFAULT '',      -- MPE, MLC, MLA... (define la moneda)
    currency          varchar(10)  NOT NULL DEFAULT '',
    access_token      text         NOT NULL,
    refresh_token     text         NOT NULL DEFAULT '',
    public_key        varchar(200),
    live_mode         boolean      NOT NULL DEFAULT false,
    expires_at        timestamp    NOT NULL,
    status            varchar(20)  NOT NULL DEFAULT 'connected', -- connected | revoked | refresh_failed
    last_error        varchar(500),
    connected_at      timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc'),
    updated_at        timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_mercadopago_connections_channel ON mercadopago_connections (tenant_id, channel_owner_id);
CREATE INDEX IF NOT EXISTS ix_mercadopago_connections_mp_user ON mercadopago_connections (mp_user_id);

ALTER TABLE mercadopago_connections ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON mercadopago_connections;
CREATE POLICY tenant_isolation ON mercadopago_connections USING (tenant_id = (SELECT app_tenant_id())) WITH CHECK (tenant_id = (SELECT app_tenant_id()));

ALTER TABLE mercadopago_connections OWNER TO decatron_user;
DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'decatron_app') THEN
        GRANT SELECT, INSERT, UPDATE, DELETE ON mercadopago_connections TO decatron_app;
        GRANT USAGE, SELECT ON SEQUENCE mercadopago_connections_id_seq TO decatron_app;
    END IF;
END $$;

COMMIT;
