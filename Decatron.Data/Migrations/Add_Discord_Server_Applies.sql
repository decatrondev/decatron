-- Diseñador de servidores de Discord, parte 3 (2026-12-30): cada vez que se pasa un borrador a Discord. Copia previa, pasos e historial.
-- Por tenant, con RLS. Idempotente, solo agrega. Aplicar en decatron_prod y decatron_schema ANTES de reiniciar el backend.
BEGIN;
CREATE TABLE IF NOT EXISTS discord_server_applies (
    id               bigserial   PRIMARY KEY,
    tenant_id        bigint      NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    guild_id         varchar(32) NOT NULL,
    user_id          bigint      NOT NULL,             -- quién lo aplicó
    channel_owner_id bigint      NOT NULL,             -- desde qué canal: se vuelve a comprobar el acceso si hay que reanudar
    user_name        varchar(100) NOT NULL,
    status           varchar(16) NOT NULL DEFAULT 'running' CHECK (status IN ('running', 'done', 'partial', 'stopped')),
    before           jsonb       NOT NULL,             -- copia: cómo estaba el servidor antes
    design           jsonb       NOT NULL,             -- lo que se pidió
    state            jsonb       NOT NULL,             -- pasos con su resultado y lo ya creado: con esto se reanuda
    created_at       timestamptz NOT NULL DEFAULT now(),
    finished_at      timestamptz
);
-- Una sola aplicación a la vez por servidor.
CREATE UNIQUE INDEX IF NOT EXISTS uq_discord_server_applies_running ON discord_server_applies (tenant_id, guild_id) WHERE status = 'running';
CREATE INDEX IF NOT EXISTS ix_discord_server_applies_guild ON discord_server_applies (tenant_id, guild_id, id DESC);
ALTER TABLE discord_server_applies ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON discord_server_applies;
CREATE POLICY tenant_isolation ON discord_server_applies USING (tenant_id = (SELECT app_tenant_id())) WITH CHECK (tenant_id = (SELECT app_tenant_id()));
ALTER TABLE discord_server_applies OWNER TO decatron_user;
DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'decatron_app') THEN
        GRANT SELECT, INSERT, UPDATE, DELETE ON discord_server_applies TO decatron_app;
        GRANT USAGE, SELECT ON SEQUENCE discord_server_applies_id_seq TO decatron_app;
    END IF;
END $$;
COMMIT;
