-- Árbol de regalos A5: moderación y apertura (2026-12-12).
-- Idempotente. Aplicar en decatron_schema y decatron_prod ANTES de reiniciar el backend.
BEGIN;

-- El motivo del reporte acepta hasta 300 caracteres (GiftTreePublic.MaxReportReason); A1 lo dejó en 30 por error.
ALTER TABLE gift_tree_reports ALTER COLUMN reason TYPE varchar(300);
ALTER TABLE gift_tree_reports ADD COLUMN IF NOT EXISTS reviewed_by bigint;          -- users.id de quien lo revisó
ALTER TABLE gift_tree_reports ADD COLUMN IF NOT EXISTS reviewed_at timestamp;

-- Quién ocultó el regalo y quién revisó el dibujo (para que el streamer vea qué hizo cada mod).
ALTER TABLE gift_tree_gifts ADD COLUMN IF NOT EXISTS hidden_by bigint;
ALTER TABLE gift_tree_gifts ADD COLUMN IF NOT EXISTS hidden_at timestamp;
ALTER TABLE gift_tree_gifts ADD COLUMN IF NOT EXISTS drawing_reviewed_by bigint;
ALTER TABLE gift_tree_gifts ADD COLUMN IF NOT EXISTS drawing_reviewed_at timestamp;

-- Donadores bloqueados por canal (vale para todos los años): no pueden dejar regalos nuevos.
CREATE TABLE IF NOT EXISTS gift_tree_blocks (
    id                bigserial     PRIMARY KEY,
    tenant_id         bigint        NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    channel_owner_id  bigint        NOT NULL,                  -- users.id del dueño del canal
    donor_platform    varchar(10)   NOT NULL,                  -- twitch | kick
    donor_user_id     varchar(64)   NOT NULL,
    donor_display     varchar(100)  NOT NULL DEFAULT '',
    reason            varchar(300),
    created_by        bigint        NOT NULL,
    created_at        timestamp     NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_gift_tree_blocks ON gift_tree_blocks (tenant_id, channel_owner_id, donor_platform, donor_user_id);

-- Lead Moderator visto en el chat: la API de Twitch no lo distingue de un moderador, solo la insignia del chat.
-- Una fila por canal y persona; last_seen_at se actualiza como mucho una vez por hora.
CREATE TABLE IF NOT EXISTS twitch_lead_moderators_seen (
    id                     bigserial    PRIMARY KEY,
    tenant_id              bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    broadcaster_twitch_id  varchar(64)  NOT NULL,
    user_twitch_id         varchar(64)  NOT NULL,
    last_seen_at           timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_twitch_lead_moderators_seen ON twitch_lead_moderators_seen (tenant_id, broadcaster_twitch_id, user_twitch_id);

DO $$
DECLARE t text;
BEGIN
    FOREACH t IN ARRAY ARRAY['gift_tree_blocks','twitch_lead_moderators_seen'] LOOP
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
