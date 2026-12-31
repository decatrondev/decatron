-- Administración de servidores de Discord, parte 7 (2026-12-31): canal donde se publican las acciones sobre miembros. Sin fila = apagado.
-- Por tenant, con RLS. Idempotente, solo agrega. Aplicar en decatron_prod y decatron_schema ANTES de reiniciar el backend.
BEGIN;
CREATE TABLE IF NOT EXISTS discord_member_logs (
    id                 bigserial   PRIMARY KEY,
    tenant_id          bigint      NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    guild_id           varchar(32) NOT NULL,
    channel_id         varchar(32) NOT NULL,
    everything         boolean     NOT NULL DEFAULT false, -- también roles y apodos
    lang               varchar(2)  NOT NULL DEFAULT 'es',
    updated_by_user_id bigint      NOT NULL,
    updated_at         timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_discord_member_logs UNIQUE (tenant_id, guild_id)
);
ALTER TABLE discord_member_logs ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON discord_member_logs;
CREATE POLICY tenant_isolation ON discord_member_logs USING (tenant_id = (SELECT app_tenant_id())) WITH CHECK (tenant_id = (SELECT app_tenant_id()));
ALTER TABLE discord_member_logs OWNER TO decatron_user;
DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'decatron_app') THEN
        GRANT SELECT, INSERT, UPDATE, DELETE ON discord_member_logs TO decatron_app;
        GRANT USAGE, SELECT ON SEQUENCE discord_member_logs_id_seq TO decatron_app;
    END IF;
END $$;
COMMIT;
