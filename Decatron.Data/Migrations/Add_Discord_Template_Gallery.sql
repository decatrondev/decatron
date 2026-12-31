-- Administración de servidores de Discord, parte 8B (2026-12-31): galería de plantillas con revisión, usos y reportes.
-- Por tenant, con RLS. Idempotente, solo agrega. Aplicar en decatron_prod y decatron_schema ANTES de reiniciar el backend.
BEGIN;
CREATE TABLE IF NOT EXISTS discord_template_publications (
    id          bigserial    PRIMARY KEY,
    tenant_id   bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    template_id bigint       NOT NULL REFERENCES discord_design_templates(id) ON DELETE CASCADE,
    user_id     bigint       NOT NULL,
    status      varchar(10)  NOT NULL DEFAULT 'pending' CHECK (status IN ('pending', 'approved', 'rejected', 'removed')),
    name        varchar(60)  NOT NULL,
    description varchar(300),
    design      text         NOT NULL,
    categories  integer      NOT NULL DEFAULT 0,
    channels    integer      NOT NULL DEFAULT 0,
    roles       integer      NOT NULL DEFAULT 0,
    note        varchar(300),
    created_at  timestamptz  NOT NULL DEFAULT now(),
    reviewed_at timestamptz,
    CONSTRAINT uq_discord_template_publications UNIQUE (template_id, status)
);
CREATE TABLE IF NOT EXISTS discord_template_uses (
    id          bigserial    PRIMARY KEY,
    tenant_id   bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    template_id bigint       NOT NULL REFERENCES discord_design_templates(id) ON DELETE CASCADE,
    user_id     bigint       NOT NULL,
    created_at  timestamptz  NOT NULL DEFAULT now(),
    CONSTRAINT uq_discord_template_uses UNIQUE (template_id, user_id)
);
CREATE TABLE IF NOT EXISTS discord_template_reports (
    id          bigserial    PRIMARY KEY,
    tenant_id   bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    template_id bigint       NOT NULL REFERENCES discord_design_templates(id) ON DELETE CASCADE,
    user_id     bigint       NOT NULL,
    reason      varchar(20)  NOT NULL,
    detail      varchar(500),
    created_at  timestamptz  NOT NULL DEFAULT now(),
    CONSTRAINT uq_discord_template_reports UNIQUE (template_id, user_id)
);
CREATE INDEX IF NOT EXISTS ix_discord_template_publications_status ON discord_template_publications (tenant_id, status);
DO $$ DECLARE t text; BEGIN
    FOREACH t IN ARRAY ARRAY['discord_template_publications', 'discord_template_uses', 'discord_template_reports'] LOOP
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
