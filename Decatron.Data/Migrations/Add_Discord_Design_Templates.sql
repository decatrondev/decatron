-- Administración de servidores de Discord, parte 8A (2026-12-31): plantillas propias del diseñador, privadas o con enlace.
-- Por tenant, con RLS. Idempotente, solo agrega. Aplicar en decatron_prod y decatron_schema ANTES de reiniciar el backend.
BEGIN;
CREATE TABLE IF NOT EXISTS discord_design_templates (
    id          bigserial    PRIMARY KEY,
    tenant_id   bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    user_id     bigint       NOT NULL,
    name        varchar(60)  NOT NULL,
    description varchar(300),
    design      text         NOT NULL, -- sin ids de Discord, personas ni roles de integraciones
    categories  integer      NOT NULL DEFAULT 0,
    channels    integer      NOT NULL DEFAULT 0,
    roles       integer      NOT NULL DEFAULT 0,
    link_code   varchar(32),           -- NULL = privada
    created_at  timestamptz  NOT NULL DEFAULT now(),
    updated_at  timestamptz  NOT NULL DEFAULT now(),
    CONSTRAINT uq_discord_design_templates_link UNIQUE (tenant_id, link_code)
);
CREATE INDEX IF NOT EXISTS ix_discord_design_templates_user ON discord_design_templates (tenant_id, user_id);
ALTER TABLE discord_design_templates ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON discord_design_templates;
CREATE POLICY tenant_isolation ON discord_design_templates USING (tenant_id = (SELECT app_tenant_id())) WITH CHECK (tenant_id = (SELECT app_tenant_id()));
ALTER TABLE discord_design_templates OWNER TO decatron_user;
DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'decatron_app') THEN
        GRANT SELECT, INSERT, UPDATE, DELETE ON discord_design_templates TO decatron_app;
        GRANT USAGE, SELECT ON SEQUENCE discord_design_templates_id_seq TO decatron_app;
    END IF;
END $$;
COMMIT;
