-- Diseñador de servidores de Discord (2026-12-30): un borrador por servidor; no cambia nada en Discord.
-- Por tenant, con RLS. Idempotente, solo agrega. Aplicar en decatron_prod y decatron_schema ANTES de reiniciar el backend.
BEGIN;
CREATE TABLE IF NOT EXISTS discord_server_drafts (
    id                 bigserial   PRIMARY KEY,
    tenant_id          bigint      NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    guild_id           varchar(32) NOT NULL,
    base               jsonb       NOT NULL,             -- cómo estaba el servidor al empezar
    design             jsonb       NOT NULL,             -- cómo se quiere que quede
    revision           integer     NOT NULL DEFAULT 1,   -- sube en cada guardado: dos personas no se pisan
    updated_by_user_id bigint      NOT NULL,
    created_at         timestamptz NOT NULL DEFAULT now(),
    updated_at         timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_discord_server_drafts UNIQUE (tenant_id, guild_id)
);
ALTER TABLE discord_server_drafts ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON discord_server_drafts;
CREATE POLICY tenant_isolation ON discord_server_drafts USING (tenant_id = (SELECT app_tenant_id())) WITH CHECK (tenant_id = (SELECT app_tenant_id()));
ALTER TABLE discord_server_drafts OWNER TO decatron_user;
DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'decatron_app') THEN
        GRANT SELECT, INSERT, UPDATE, DELETE ON discord_server_drafts TO decatron_app;
        GRANT USAGE, SELECT ON SEQUENCE discord_server_drafts_id_seq TO decatron_app;
    END IF;
END $$;
COMMIT;
