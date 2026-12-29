-- Series de Minecraft (S1, 2026-12-29): el streamer crea la serie en el panel y su comunidad entra con Decatron Launcher.
-- Las reglas (quién entra, estados, validaciones) viven en Decatron.Services/Series/SeriesRules.cs.
-- Por tenant, con RLS. Idempotente, solo agrega. Aplicar en decatron_prod y decatron_schema ANTES de reiniciar el backend.
BEGIN;

CREATE TABLE IF NOT EXISTS game_series (
    id                 bigserial    PRIMARY KEY,
    tenant_id          bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    channel_owner_id   bigint       NOT NULL,                       -- users.id de la fila principal de la cuenta
    code               varchar(16)  NOT NULL,                       -- identificador público (enlace de la serie)
    name               varchar(60)  NOT NULL,
    description        varchar(600) NOT NULL DEFAULT '',
    image_url          varchar(200),
    status             varchar(10)  NOT NULL DEFAULT 'draft',       -- draft | open | closed | ended
    visibility         varchar(10)  NOT NULL DEFAULT 'link',        -- public | link
    max_players        smallint     NOT NULL DEFAULT 20,
    starts_at          timestamp,
    ends_at            timestamp,
    mc_version         varchar(20)  NOT NULL DEFAULT '',
    loader             varchar(10)  NOT NULL DEFAULT 'vanilla',     -- vanilla | fabric | quilt | forge | neoforge
    pack_project_id    varchar(20),                                 -- modpack de Modrinth; NULL = serie sin modpack
    pack_version_id    varchar(20),
    pack_title         varchar(120),
    pack_version_name  varchar(120),
    server_address     varchar(260),                                -- solo la ven los aceptados
    rules              varchar(3000) NOT NULL DEFAULT '',
    question           varchar(200) NOT NULL DEFAULT '',            -- pregunta opcional al pedir entrar
    entry              jsonb        NOT NULL DEFAULT '{}'::jsonb,   -- SeriesEntry: quién entra
    created_at         timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc'),
    updated_at         timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_game_series_code ON game_series (tenant_id, code);
CREATE INDEX IF NOT EXISTS ix_game_series_owner ON game_series (tenant_id, channel_owner_id, status);

-- Una fila por persona y serie. status: pending | accepted | rejected | removed | left
CREATE TABLE IF NOT EXISTS game_series_members (
    id                 bigserial    PRIMARY KEY,
    tenant_id          bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    series_id          bigint       NOT NULL REFERENCES game_series(id) ON DELETE CASCADE,
    person_id          bigint       NOT NULL,                       -- users.id de la fila principal de la persona
    platform           varchar(10)  NOT NULL,                       -- twitch | kick | other
    login              varchar(100) NOT NULL,
    display_name       varchar(100) NOT NULL,
    mc_uuid            varchar(32)  NOT NULL,                       -- sin guiones, en minúsculas
    mc_name            varchar(16)  NOT NULL,
    answer             varchar(300) NOT NULL DEFAULT '',
    needs_check        boolean      NOT NULL DEFAULT false,         -- no se pudo comprobar el requisito: decide el streamer
    status             varchar(10)  NOT NULL DEFAULT 'pending',
    requested_at       timestamp    NOT NULL,
    decided_at         timestamp,
    decided_by         bigint,
    updated_at         timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_game_series_members_person ON game_series_members (tenant_id, series_id, person_id);
-- Una cuenta de Minecraft no puede estar dos veces en la misma serie con cuentas de Decatron distintas.
CREATE UNIQUE INDEX IF NOT EXISTS ux_game_series_members_mc ON game_series_members (tenant_id, series_id, mc_uuid);
CREATE INDEX IF NOT EXISTS ix_game_series_members_status ON game_series_members (tenant_id, series_id, status, requested_at);

-- Bloqueos del streamer. series_id NULL = en todas sus series.
CREATE TABLE IF NOT EXISTS game_series_blocks (
    id                 bigserial    PRIMARY KEY,
    tenant_id          bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    channel_owner_id   bigint       NOT NULL,
    series_id          bigint       REFERENCES game_series(id) ON DELETE CASCADE,
    person_id          bigint,
    login              varchar(100) NOT NULL,
    mc_uuid            varchar(32),
    mc_name            varchar(16),
    note               varchar(200) NOT NULL DEFAULT '',
    created_by         bigint,
    created_at         timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_game_series_blocks ON game_series_blocks (tenant_id, channel_owner_id, (COALESCE(series_id, 0)), login);

DO $$
DECLARE t text;
BEGIN
    FOREACH t IN ARRAY ARRAY['game_series', 'game_series_members', 'game_series_blocks'] LOOP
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

-- Módulo del plan para los tenants de la plataforma (igual que la Cola de jugadores).
INSERT INTO capabilities (key, kind, group_key, default_value, meter, description, active, sort)
VALUES ('module.series', 'flag', 'modulos', 1, 'none', 'Series de Minecraft con Decatron Launcher', true, 550)
ON CONFLICT (key) DO NOTHING;
INSERT INTO plan_entitlements (plan_id, capability_key, value)
SELECT p.id, 'module.series', 1 FROM plans p
WHERE p.is_internal OR (CASE WHEN p.key = 'sandbox' THEN 20 ELSE p.sort END) >= 20
ON CONFLICT DO NOTHING;

COMMIT;
