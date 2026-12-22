-- Biblioteca de sonidos F7.6 (2026-12-21): Bits en la extensión de Twitch. El precio por botón ya existía (sound_board_buttons.bits_amount).
-- Un recibo de Twitch = una fila: el mismo pago nunca suena dos veces y queda constancia si algo falló. Solo agrega. Idempotente.
BEGIN;

-- status: pending | played | failed (reason = por qué). bits = lo que cobró Twitch según el recibo firmado.
CREATE TABLE IF NOT EXISTS sound_board_bits_transactions (
    id                bigserial    PRIMARY KEY,
    tenant_id         bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    transaction_id    varchar(100) NOT NULL,
    channel_owner_id  bigint       NOT NULL,
    channel_twitch_id varchar(20)  NOT NULL,
    button_id         bigint       NOT NULL,
    button_name       varchar(60)  NOT NULL DEFAULT '',
    viewer_id         varchar(64)  NOT NULL,
    viewer_login      varchar(100),
    sku               varchar(100) NOT NULL,
    bits              integer      NOT NULL,
    status            varchar(10)  NOT NULL DEFAULT 'pending',
    reason            varchar(20),
    created_at        timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc'),
    updated_at        timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_sound_board_bits_transactions_tx ON sound_board_bits_transactions (tenant_id, transaction_id);
CREATE INDEX IF NOT EXISTS ix_sound_board_bits_transactions_owner ON sound_board_bits_transactions (tenant_id, channel_owner_id, created_at DESC);

DO $$
DECLARE t text;
BEGIN
    FOREACH t IN ARRAY ARRAY['sound_board_bits_transactions'] LOOP
        EXECUTE format('ALTER TABLE %I ENABLE ROW LEVEL SECURITY', t);
        EXECUTE format('DROP POLICY IF EXISTS tenant_isolation ON %I', t);
        EXECUTE format('CREATE POLICY tenant_isolation ON %I USING (tenant_id = (SELECT app_tenant_id())) WITH CHECK (tenant_id = (SELECT app_tenant_id()))', t);
        EXECUTE format('ALTER TABLE %I OWNER TO decatron_user', t);
        IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'decatron_app') THEN
            EXECUTE format('GRANT SELECT, INSERT, UPDATE, DELETE ON %I TO decatron_app', t);
            EXECUTE format('GRANT USAGE, SELECT ON SEQUENCE %I TO decatron_app', t || '_id_seq');
        END IF;
    END LOOP;
END $$;

COMMIT;
