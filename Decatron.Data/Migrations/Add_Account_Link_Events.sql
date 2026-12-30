-- Mis cuentas (2026-12-30): historial de uniones y separaciones, con lo que se movió en cada una para poder deshacerlo.
-- Por tenant, con RLS. Idempotente, solo agrega. Aplicar en decatron_prod y decatron_schema ANTES de reiniciar el backend.
BEGIN;
CREATE TABLE IF NOT EXISTS account_link_events (
    id            bigserial   PRIMARY KEY,
    tenant_id     bigint      NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    account_id    bigint      NOT NULL,                       -- la persona que hizo el cambio
    actor_user_id bigint      NOT NULL,
    action        varchar(12) NOT NULL CHECK (action IN ('connect', 'disconnect')),
    platform      varchar(10) NOT NULL CHECK (platform IN ('twitch', 'kick', 'discord')),
    details       jsonb       NOT NULL DEFAULT '{}'::jsonb,
    created_at    timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS ix_account_link_events_account ON account_link_events (tenant_id, account_id, id DESC);
ALTER TABLE account_link_events ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON account_link_events;
CREATE POLICY tenant_isolation ON account_link_events USING (tenant_id = (SELECT app_tenant_id())) WITH CHECK (tenant_id = (SELECT app_tenant_id()));
ALTER TABLE account_link_events OWNER TO decatron_user;

ALTER TABLE coin_transactions DROP CONSTRAINT IF EXISTS chk_transaction_type;
ALTER TABLE coin_transactions ADD CONSTRAINT chk_transaction_type CHECK (type = ANY (ARRAY['purchase'::text, 'admin_gift'::text, 'admin_remove'::text, 'transfer_in'::text, 'transfer_out'::text, 'marketplace_buy'::text, 'referral_bonus'::text, 'coupon_bonus'::text, 'gacha_purchase'::text, 'tcg_sobre_purchase'::text, 'tcg_upgrade_payment'::text, 'wheel_credits'::text, 'account_merge'::text]));
DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'decatron_app') THEN
        GRANT SELECT, INSERT, UPDATE, DELETE ON account_link_events TO decatron_app;
        GRANT USAGE, SELECT ON SEQUENCE account_link_events_id_seq TO decatron_app;
    END IF;
END $$;
COMMIT;
