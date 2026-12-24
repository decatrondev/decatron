-- Biblioteca de sonidos (2026-12-24): canjes de puntos que esperan su turno y qué pasa con los puntos (cobrar o devolver).
-- Solo hay filas cuando el streamer eligió esperar turno o un cobro automático. Solo agrega. Idempotente.
BEGIN;

-- Segundos que faltaban cuando una espera frenó el pedido (para decirlo en Actividad).
ALTER TABLE sound_board_plays ADD COLUMN IF NOT EXISTS wait_left_s integer;

-- state: waiting (espera turno) | sent (mandado al overlay) | played | not_played (reason = por qué).
-- points_rule: manual | charge | played. points: none | fulfill | refund (por hacer) | fulfilled | refunded | failed.
CREATE TABLE IF NOT EXISTS sound_board_redemptions (
    id               bigserial    PRIMARY KEY,
    tenant_id        bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    channel_owner_id bigint       NOT NULL,
    channel_user_id  bigint       NOT NULL,
    overlay_key      varchar(100) NOT NULL,
    platform         varchar(10)  NOT NULL,
    redemption_id    varchar(100) NOT NULL,
    reward_id        varchar(64)  NOT NULL,
    reward_title     varchar(100) NOT NULL DEFAULT '',
    button_id        bigint       NOT NULL,
    button_name      varchar(60)  NOT NULL DEFAULT '',
    viewer_id        varchar(64),
    viewer_login     varchar(100) NOT NULL DEFAULT '',
    state            varchar(12)  NOT NULL,
    reason           varchar(20),
    alert_id         varchar(40),
    play_id          bigint,
    points_rule      varchar(10)  NOT NULL DEFAULT 'manual',
    points           varchar(10)  NOT NULL DEFAULT 'none',
    points_error     varchar(20),
    tries            integer      NOT NULL DEFAULT 0,
    due_at           timestamp    NOT NULL,
    expires_at       timestamp    NOT NULL,
    sent_at          timestamp,
    created_at       timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc'),
    updated_at       timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_sound_board_redemptions_id ON sound_board_redemptions (tenant_id, platform, redemption_id);
CREATE INDEX IF NOT EXISTS ix_sound_board_redemptions_owner ON sound_board_redemptions (tenant_id, channel_owner_id, created_at DESC);
CREATE INDEX IF NOT EXISTS ix_sound_board_redemptions_open ON sound_board_redemptions (tenant_id, due_at)
    WHERE state IN ('waiting', 'sent') OR points IN ('fulfill', 'refund');

DO $$
DECLARE t text;
BEGIN
    FOREACH t IN ARRAY ARRAY['sound_board_redemptions'] LOOP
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
