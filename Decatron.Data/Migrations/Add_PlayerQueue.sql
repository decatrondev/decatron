-- Cola de jugadores (F1, 2026-12-17): plan en .dev/plans/cola-jugadores/PLAN.md.
-- Las reglas (orden, prioridad, llamada, rotación, espera tras jugar) viven en Decatron.Services/PlayerQueue/PlayerQueueRules.cs.
-- Por tenant, con RLS. Idempotente. Aplicar en decatron_prod y decatron_schema ANTES de reiniciar el backend.
BEGIN;

-- Estado de la cola de cada canal. Los ajustes del panel van en settings (jsonb).
CREATE TABLE IF NOT EXISTS player_queue_channels (
    id                bigserial    PRIMARY KEY,
    tenant_id         bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    channel_owner_id  bigint       NOT NULL,                      -- users.id del dueño del canal
    is_open           boolean      NOT NULL DEFAULT false,
    active_mode_id    bigint,                                     -- player_queue_modes.id
    match_counter     integer      NOT NULL DEFAULT 0,            -- partidas terminadas del canal (para la espera tras jugar)
    missing_roles     jsonb        NOT NULL DEFAULT '[]'::jsonb,  -- roles que el streamer marcó como faltantes
    settings          jsonb        NOT NULL DEFAULT '{}'::jsonb,
    opened_at         timestamp,
    created_at        timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc'),
    updated_at        timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_player_queue_channels_owner ON player_queue_channels (tenant_id, channel_owner_id);

-- Modos (plantillas de LoL sembradas por canal + modos propios). template_key NULL = modo propio (cuenta para el tope del plan).
CREATE TABLE IF NOT EXISTS player_queue_modes (
    id                bigserial    PRIMARY KEY,
    tenant_id         bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    channel_owner_id  bigint       NOT NULL,
    game              varchar(30)  NOT NULL DEFAULT 'lol',        -- lol | other
    template_key      varchar(30),                                -- soloq | flex | normal | aram | custom5v5 | arena | clash | urf
    name              varchar(50)  NOT NULL,
    slots             smallint     NOT NULL DEFAULT 1,            -- espectadores por partida (el streamer no cuenta)
    uses_roles        boolean      NOT NULL DEFAULT false,
    roles             jsonb        NOT NULL DEFAULT '[]'::jsonb,
    asks_game_account boolean      NOT NULL DEFAULT false,        -- pide Riot ID / ID de juego
    sort_order        smallint     NOT NULL DEFAULT 0,
    created_at        timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc'),
    updated_at        timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE INDEX IF NOT EXISTS ix_player_queue_modes_owner ON player_queue_modes (tenant_id, channel_owner_id);
CREATE UNIQUE INDEX IF NOT EXISTS ux_player_queue_modes_template ON player_queue_modes (tenant_id, channel_owner_id, template_key) WHERE template_key IS NOT NULL;

-- Cada vez que alguien entra a la cola. Activas: waiting | called | playing. Cerradas: done | left | removed | expired | cleared.
CREATE TABLE IF NOT EXISTS player_queue_entries (
    id                bigserial    PRIMARY KEY,
    tenant_id         bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    channel_owner_id  bigint       NOT NULL,
    platform          varchar(10)  NOT NULL,                      -- twitch | kick
    platform_user_id  varchar(64)  NOT NULL,
    login             varchar(100) NOT NULL,
    display_name      varchar(100) NOT NULL,
    game_account      varchar(100),                               -- Riot ID o ID de juego: solo streamer y mods (nunca overlay ni chat)
    role              varchar(30),
    prioritized       boolean      NOT NULL DEFAULT false,
    source            varchar(10)  NOT NULL DEFAULT 'command',    -- command | points | manual
    redemption_id     varchar(64),                                -- canje de puntos de canal (F3)
    redemption_state  varchar(12),                                -- pending | fulfill | refund | fulfilled | refunded | failed
    status            varchar(12)  NOT NULL DEFAULT 'waiting',
    sort_key          bigint       NOT NULL DEFAULT 0,            -- orden en la fila (menor = antes)
    games_this_turn   smallint     NOT NULL DEFAULT 0,
    missed_calls      smallint     NOT NULL DEFAULT 0,
    joined_at         timestamp    NOT NULL,
    called_at         timestamp,
    call_deadline     timestamp,
    started_at        timestamp,
    ended_at          timestamp,
    created_at        timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc'),
    updated_at        timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE INDEX IF NOT EXISTS ix_player_queue_entries_active ON player_queue_entries (tenant_id, channel_owner_id, status, sort_key);
CREATE UNIQUE INDEX IF NOT EXISTS ux_player_queue_entries_one_active ON player_queue_entries (tenant_id, channel_owner_id, platform, platform_user_id)
    WHERE status IN ('waiting', 'called', 'playing');
CREATE INDEX IF NOT EXISTS ix_player_queue_entries_redemption ON player_queue_entries (tenant_id, redemption_state) WHERE redemption_state IN ('fulfill', 'refund');

-- Cuenta de juego guardada por espectador y canal, para no pedirla cada vez.
CREATE TABLE IF NOT EXISTS player_queue_profiles (
    id                bigserial    PRIMARY KEY,
    tenant_id         bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    channel_owner_id  bigint       NOT NULL,
    platform          varchar(10)  NOT NULL,
    platform_user_id  varchar(64)  NOT NULL,
    game              varchar(30)  NOT NULL,
    game_account      varchar(100) NOT NULL,
    updated_at        timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_player_queue_profiles ON player_queue_profiles (tenant_id, channel_owner_id, platform, platform_user_id, game);

-- Historial: una fila por partida jugada. match_number = player_queue_channels.match_counter de esa partida.
CREATE TABLE IF NOT EXISTS player_queue_plays (
    id                bigserial    PRIMARY KEY,
    tenant_id         bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    channel_owner_id  bigint       NOT NULL,
    platform          varchar(10)  NOT NULL,
    platform_user_id  varchar(64)  NOT NULL,
    login             varchar(100) NOT NULL,
    display_name      varchar(100) NOT NULL,
    mode_name         varchar(50)  NOT NULL,
    match_number      integer      NOT NULL,
    played_at         timestamp    NOT NULL
);
CREATE INDEX IF NOT EXISTS ix_player_queue_plays_user ON player_queue_plays (tenant_id, channel_owner_id, platform, platform_user_id, match_number DESC);
CREATE INDEX IF NOT EXISTS ix_player_queue_plays_time ON player_queue_plays (tenant_id, channel_owner_id, played_at);

DO $$
DECLARE t text;
BEGIN
    FOREACH t IN ARRAY ARRAY['player_queue_channels', 'player_queue_modes', 'player_queue_entries', 'player_queue_profiles', 'player_queue_plays'] LOOP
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
