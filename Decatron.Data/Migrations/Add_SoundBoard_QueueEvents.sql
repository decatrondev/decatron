-- Biblioteca de sonidos (F4.3, 2026-12-18): registro de la moderación de la cola (saltar, pausar, seguir, vaciar) desde el
-- panel o el chat. La pausa en sí ya vive en sound_board_channels.queue_paused (F1). Solo agrega. Idempotente.
BEGIN;
CREATE TABLE IF NOT EXISTS sound_board_queue_events (
    id                bigserial    PRIMARY KEY,
    tenant_id         bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    channel_owner_id  bigint       NOT NULL,
    action            varchar(10)  NOT NULL,                      -- skip | pause | resume | clear
    via               varchar(10)  NOT NULL,                      -- panel | chat
    platform          varchar(10),                                -- twitch | kick (solo chat)
    actor_id          varchar(64),
    actor_login       varchar(100),
    affected          integer      NOT NULL DEFAULT 0,            -- sonidos cortados o descartados (según lo que informó el overlay)
    created_at        timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE INDEX IF NOT EXISTS ix_sound_board_queue_events_channel ON sound_board_queue_events (tenant_id, channel_owner_id, created_at DESC);

ALTER TABLE sound_board_queue_events ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON sound_board_queue_events;
CREATE POLICY tenant_isolation ON sound_board_queue_events USING (tenant_id = (SELECT app_tenant_id())) WITH CHECK (tenant_id = (SELECT app_tenant_id()));
ALTER TABLE sound_board_queue_events OWNER TO decatron_user;
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'decatron_app') THEN
        GRANT SELECT, INSERT, UPDATE, DELETE ON sound_board_queue_events TO decatron_app;
        GRANT USAGE, SELECT ON SEQUENCE sound_board_queue_events_id_seq TO decatron_app;
    END IF;
END $$;
COMMIT;
