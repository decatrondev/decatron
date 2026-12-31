-- Administración de servidores de Discord, parte 7 (2026-12-31): acciones sobre miembros (roles, apodo, silenciar y, en 7B, expulsar y vetar) e historial.
-- Por tenant, con RLS. Idempotente, solo agrega. Aplicar en decatron_prod y decatron_schema ANTES de reiniciar el backend.
BEGIN;
CREATE TABLE IF NOT EXISTS discord_member_actions (
    id               bigserial    PRIMARY KEY,
    tenant_id        bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    guild_id         varchar(32)  NOT NULL,
    user_id          bigint       NOT NULL,             -- quién la pidió
    channel_owner_id bigint       NOT NULL,             -- desde qué canal: se vuelve a comprobar el acceso al hacerla
    user_name        varchar(100) NOT NULL,
    action           varchar(16)  NOT NULL CHECK (action IN ('role_add', 'role_remove', 'nick', 'timeout', 'untimeout', 'kick', 'ban', 'unban')),
    params           jsonb        NOT NULL DEFAULT '{}', -- rol, apodo, hasta cuándo, si se avisa
    reason           varchar(300),
    targets          jsonb        NOT NULL,             -- personas con su resultado: con esto se retoma tras un reinicio
    status           varchar(16)  NOT NULL DEFAULT 'running' CHECK (status IN ('running', 'done', 'partial', 'stopped')),
    undo_of          bigint       REFERENCES discord_member_actions(id) ON DELETE SET NULL,
    created_at       timestamptz  NOT NULL DEFAULT now(),
    finished_at      timestamptz
);
-- Una sola a la vez por servidor, y cada una se deshace una vez.
CREATE UNIQUE INDEX IF NOT EXISTS uq_discord_member_actions_running ON discord_member_actions (tenant_id, guild_id) WHERE status = 'running';
CREATE UNIQUE INDEX IF NOT EXISTS uq_discord_member_actions_undo ON discord_member_actions (undo_of) WHERE undo_of IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_discord_member_actions_guild ON discord_member_actions (tenant_id, guild_id, id DESC);
ALTER TABLE discord_member_actions ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON discord_member_actions;
CREATE POLICY tenant_isolation ON discord_member_actions USING (tenant_id = (SELECT app_tenant_id())) WITH CHECK (tenant_id = (SELECT app_tenant_id()));
ALTER TABLE discord_member_actions OWNER TO decatron_user;
DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'decatron_app') THEN
        GRANT SELECT, INSERT, UPDATE, DELETE ON discord_member_actions TO decatron_app;
        GRANT USAGE, SELECT ON SEQUENCE discord_member_actions_id_seq TO decatron_app;
    END IF;
END $$;
COMMIT;
