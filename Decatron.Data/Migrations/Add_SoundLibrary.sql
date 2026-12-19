-- Biblioteca de sonidos (F1, 2026-12-18): plan en .dev/plans/biblioteca-sonidos/PLAN.md.
-- SOLO AGREGA tablas nuevas. No toca sound_alert_configs, sound_alert_reward_files, sound_alert_history ni timer_media_files:
-- el Sound Alerts de hoy sigue funcionando igual. Lo nuevo nace apagado (sound_board_channels.enabled = false).
-- Los archivos no se copian ni se mueven: una subida del streamer apunta a su fila de la galería (timer_media_files);
-- un sonido de Decatron apunta a un archivo en disco. Un sonido público de otro se referencia, no se duplica.
-- Por tenant, con RLS. Idempotente. Aplicar en decatron_prod y decatron_schema ANTES de reiniciar el backend.
BEGIN;

-- Categorías y estados de ánimo de la biblioteca (los edita un admin).
CREATE TABLE IF NOT EXISTS sound_library_tags (
    id                bigserial    PRIMARY KEY,
    tenant_id         bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    kind              varchar(10)  NOT NULL,                      -- category | mood
    slug              varchar(40)  NOT NULL,
    name_es           varchar(60)  NOT NULL,
    name_en           varchar(60)  NOT NULL,
    sort_order        smallint     NOT NULL DEFAULT 0,
    active            boolean      NOT NULL DEFAULT true,
    created_at        timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_sound_library_tags ON sound_library_tags (tenant_id, kind, slug);

-- Cada sonido de la biblioteca: de Decatron o subido por un streamer (privado o público).
CREATE TABLE IF NOT EXISTS sound_library_sounds (
    id                bigserial    PRIMARY KEY,
    tenant_id         bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    origin            varchar(10)  NOT NULL,                      -- decatron | user
    owner_user_id     bigint,                                     -- users.id de quien lo subió (NULL si es de Decatron)
    media_file_id     integer,                                    -- timer_media_files.id (es integer)
    file_path         varchar(500),                               -- archivo en disco (sonidos de Decatron)
    media_type        varchar(10)  NOT NULL,                      -- sound | video | image | gif
    name              varchar(60)  NOT NULL,
    category          varchar(40),                                -- sound_library_tags.slug (kind = category)
    moods             jsonb        NOT NULL DEFAULT '[]'::jsonb,
    tags              jsonb        NOT NULL DEFAULT '[]'::jsonb,   -- palabras libres para buscar
    adult             boolean      NOT NULL DEFAULT false,        -- +18: oculto por defecto en Explorar
    visibility        varchar(10)  NOT NULL DEFAULT 'private',    -- private | public
    status            varchar(12)  NOT NULL DEFAULT 'active',     -- active | hidden (en revisión) | removed (retiro confirmado)
    duration_ms       integer,
    size_bytes        bigint,
    processed         boolean      NOT NULL DEFAULT false,        -- volumen igualado y silencio recortado (F2)
    rights_confirmed  boolean      NOT NULL DEFAULT false,        -- casilla «tengo derecho a usarlo» al publicar
    license           varchar(30),                                -- sonidos de Decatron: cc0
    source_url        varchar(500),                               -- de dónde salió (sonidos de Decatron)
    plays_count       integer      NOT NULL DEFAULT 0,
    adds_count        integer      NOT NULL DEFAULT 0,            -- en cuántos tableros está
    favorites_count   integer      NOT NULL DEFAULT 0,
    featured          boolean      NOT NULL DEFAULT false,        -- destacado (lo marca un admin)
    published_at      timestamp,
    removed_at        timestamp,
    created_at        timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc'),
    updated_at        timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc'),
    CONSTRAINT ck_sound_library_sounds_source CHECK ((media_file_id IS NOT NULL) <> (file_path IS NOT NULL))
);
CREATE INDEX IF NOT EXISTS ix_sound_library_sounds_public ON sound_library_sounds (tenant_id, visibility, status, category);
CREATE INDEX IF NOT EXISTS ix_sound_library_sounds_owner ON sound_library_sounds (tenant_id, owner_user_id);
CREATE UNIQUE INDEX IF NOT EXISTS ux_sound_library_sounds_media ON sound_library_sounds (tenant_id, media_file_id) WHERE media_file_id IS NOT NULL;

-- Favoritos de cada streamer.
CREATE TABLE IF NOT EXISTS sound_library_favorites (
    id                bigserial    PRIMARY KEY,
    tenant_id         bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    user_id           bigint       NOT NULL,
    sound_id          bigint       NOT NULL REFERENCES sound_library_sounds(id) ON DELETE CASCADE,
    created_at        timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_sound_library_favorites ON sound_library_favorites (tenant_id, user_id, sound_id);

-- Ajustes del módulo por canal (una cuenta = Twitch + Kick). enabled = interruptor de lo nuevo: apagado por defecto.
CREATE TABLE IF NOT EXISTS sound_board_channels (
    id                bigserial    PRIMARY KEY,
    tenant_id         bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    channel_owner_id  bigint       NOT NULL,                      -- users.id principal de la cuenta
    enabled           boolean      NOT NULL DEFAULT false,
    active_board_id   bigint,                                     -- sound_boards.id que ven los espectadores
    queue_paused      boolean      NOT NULL DEFAULT false,
    settings          jsonb        NOT NULL DEFAULT '{}'::jsonb,  -- !sonido, ranking, +18, avisos… (todo configurable)
    migrated_at       timestamp,                                  -- cuándo se armó el tablero desde las recompensas de hoy
    created_at        timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc'),
    updated_at        timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_sound_board_channels_owner ON sound_board_channels (tenant_id, channel_owner_id);

-- Perfiles de tablero («Jugando», «Charlando»…).
CREATE TABLE IF NOT EXISTS sound_boards (
    id                bigserial    PRIMARY KEY,
    tenant_id         bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    channel_owner_id  bigint       NOT NULL,
    name              varchar(40)  NOT NULL,
    sort_order        smallint     NOT NULL DEFAULT 0,
    created_at        timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc'),
    updated_at        timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE INDEX IF NOT EXISTS ix_sound_boards_owner ON sound_boards (tenant_id, channel_owner_id);

-- Botones del tablero con toda su configuración.
CREATE TABLE IF NOT EXISTS sound_board_buttons (
    id                bigserial    PRIMARY KEY,
    tenant_id         bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    channel_owner_id  bigint       NOT NULL,
    board_id          bigint       NOT NULL REFERENCES sound_boards(id) ON DELETE CASCADE,
    name              varchar(60)  NOT NULL,
    enabled           boolean      NOT NULL DEFAULT true,
    sort_order        integer      NOT NULL DEFAULT 0,
    allowed_role      varchar(20)  NOT NULL DEFAULT 'everyone',   -- everyone | followers | subs | vip | mods
    command           varchar(40),                                -- palabra para !sonido
    command_enabled   boolean      NOT NULL DEFAULT true,
    tip_min           numeric(10,2),                              -- propina mínima (Tips)
    bits_amount       integer,                                    -- Bits (segunda revisión de la extensión)
    cooldown_s        integer      NOT NULL DEFAULT 30,
    user_cooldown_s   integer      NOT NULL DEFAULT 120,
    per_stream_limit  integer,
    volume            smallint,                                   -- NULL = volumen general
    settings          jsonb        NOT NULL DEFAULT '{}'::jsonb,  -- personalizar: animación, texto, chat, qué se ve con un sonido
    thumbnail_path    varchar(500),
    legacy_reward_file_id bigint,                                 -- sound_alert_reward_files.id del que nació (migración)
    created_at        timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc'),
    updated_at        timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE INDEX IF NOT EXISTS ix_sound_board_buttons_board ON sound_board_buttons (tenant_id, board_id, sort_order);
CREATE INDEX IF NOT EXISTS ix_sound_board_buttons_owner ON sound_board_buttons (tenant_id, channel_owner_id);
CREATE INDEX IF NOT EXISTS ix_sound_board_buttons_command ON sound_board_buttons (tenant_id, channel_owner_id, command) WHERE command IS NOT NULL;

-- Archivos de cada botón (varios = sale uno al azar), con su volumen.
CREATE TABLE IF NOT EXISTS sound_board_button_media (
    id                bigserial    PRIMARY KEY,
    tenant_id         bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    button_id         bigint       NOT NULL REFERENCES sound_board_buttons(id) ON DELETE CASCADE,
    sound_id          bigint       NOT NULL REFERENCES sound_library_sounds(id),
    volume            smallint     NOT NULL DEFAULT 80,
    sort_order        smallint     NOT NULL DEFAULT 0
);
CREATE INDEX IF NOT EXISTS ix_sound_board_button_media_button ON sound_board_button_media (tenant_id, button_id);
CREATE INDEX IF NOT EXISTS ix_sound_board_button_media_sound ON sound_board_button_media (tenant_id, sound_id);

-- Recompensas de puntos de canal (Twitch y Kick) que disparan cada botón.
CREATE TABLE IF NOT EXISTS sound_board_button_rewards (
    id                bigserial    PRIMARY KEY,
    tenant_id         bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    channel_owner_id  bigint       NOT NULL,
    button_id         bigint       NOT NULL REFERENCES sound_board_buttons(id) ON DELETE CASCADE,
    board_id          bigint       NOT NULL REFERENCES sound_boards(id) ON DELETE CASCADE, -- perfil (Add_SoundBoard_RewardPerBoard.sql)
    platform          varchar(10)  NOT NULL,                      -- twitch | kick
    reward_id         varchar(64)  NOT NULL,
    reward_title      varchar(100) NOT NULL
);
-- Una recompensa, un botón por perfil (suena el del perfil activo).
CREATE UNIQUE INDEX IF NOT EXISTS ux_sound_board_button_rewards_board ON sound_board_button_rewards (tenant_id, channel_owner_id, board_id, platform, reward_id);

-- Cada pedido de un botón (para Actividad, ranking y estadísticas). El historial de hoy (sound_alert_history) sigue aparte.
CREATE TABLE IF NOT EXISTS sound_board_plays (
    id                bigserial    PRIMARY KEY,
    tenant_id         bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    channel_owner_id  bigint       NOT NULL,
    button_id         bigint,                                     -- NULL si el botón se borró después
    sound_id          bigint,
    button_name       varchar(60)  NOT NULL,
    platform          varchar(10)  NOT NULL,                      -- twitch | kick | web
    via               varchar(12)  NOT NULL,                      -- reward | command | tip | bits | extension | page | wheel | api | test
    viewer_id         varchar(64),
    viewer_login      varchar(100),
    amount            numeric(10,2),
    currency          varchar(10),                                -- USD… o BITS
    status            varchar(10)  NOT NULL,                      -- played | queued | skipped | failed
    reason            varchar(20),                                -- disabled | system_off | cooldown | role | limit | no_file
    created_at        timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE INDEX IF NOT EXISTS ix_sound_board_plays_channel ON sound_board_plays (tenant_id, channel_owner_id, created_at DESC);
CREATE INDEX IF NOT EXISTS ix_sound_board_plays_sound ON sound_board_plays (tenant_id, sound_id);

-- Pedidos de retiro (supuesto dueño) y reportes, con apelación del streamer.
CREATE TABLE IF NOT EXISTS sound_library_reports (
    id                bigserial    PRIMARY KEY,
    tenant_id         bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    sound_id          bigint       NOT NULL REFERENCES sound_library_sounds(id),
    kind              varchar(10)  NOT NULL,                      -- takedown | report
    reason            varchar(30)  NOT NULL,
    detail            text         NOT NULL DEFAULT '',
    reporter_user_id  bigint,                                     -- si estaba con sesión
    claimant_name     varchar(100),                               -- retiro: quién dice ser el dueño
    claimant_email    varchar(200),
    status            varchar(20)  NOT NULL DEFAULT 'open',       -- open | accepted | rejected | appealed | appeal_accepted | appeal_rejected
    appeal_text       text,
    appeal_deadline   timestamp,                                  -- 14 días para apelar
    decided_by        bigint,                                     -- users.id del admin
    decided_at        timestamp,
    strike_expires_at timestamp,                                  -- retiro confirmado: cuenta 12 meses para la regla de 3
    created_at        timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc'),
    updated_at        timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE INDEX IF NOT EXISTS ix_sound_library_reports_status ON sound_library_reports (tenant_id, status, created_at);
CREATE INDEX IF NOT EXISTS ix_sound_library_reports_sound ON sound_library_reports (tenant_id, sound_id);

-- RLS + dueño + permisos para decatron_app (mismo patrón que el resto).
DO $$
DECLARE t text;
BEGIN
    FOREACH t IN ARRAY ARRAY['sound_library_tags', 'sound_library_sounds', 'sound_library_favorites', 'sound_board_channels',
                             'sound_boards', 'sound_board_buttons', 'sound_board_button_media', 'sound_board_button_rewards',
                             'sound_board_plays', 'sound_library_reports']
    LOOP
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
