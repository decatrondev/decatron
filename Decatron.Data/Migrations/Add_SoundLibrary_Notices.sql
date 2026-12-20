-- Biblioteca de sonidos F5.4 (2026-12-20): avisos al streamer (panel + mensaje directo de Discord) y correo de la decisión a quien
-- reclama. Solo agrega. Idempotente.
BEGIN;

-- Un aviso por cuenta (channel_owner_id = cuenta principal). kind: takedown_received | takedown_rejected | takedown_firm |
-- appeal_accepted | appeal_rejected | report_removed | report_adult | board_sound_removed. dm_status: pending | sent | skipped | failed.
CREATE TABLE IF NOT EXISTS sound_library_notices (
    id                bigserial    PRIMARY KEY,
    tenant_id         bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    channel_owner_id  bigint       NOT NULL,
    kind              varchar(30)  NOT NULL,
    sound_id          bigint       REFERENCES sound_library_sounds(id),
    report_id         bigint       REFERENCES sound_library_reports(id),
    sound_name        varchar(100) NOT NULL DEFAULT '',
    detail            jsonb        NOT NULL DEFAULT '{}'::jsonb,       -- plazo, botones afectados...
    seen_at           timestamp,
    dm_status         varchar(10)  NOT NULL DEFAULT 'pending',
    dm_at             timestamp,
    created_at        timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE INDEX IF NOT EXISTS ix_sound_library_notices_owner ON sound_library_notices (tenant_id, channel_owner_id, created_at DESC);
CREATE INDEX IF NOT EXISTS ix_sound_library_notices_dm ON sound_library_notices (tenant_id, created_at) WHERE dm_status = 'pending';

-- Correo de la decisión final a quien reclama (null = falta mandarlo)
ALTER TABLE sound_library_reports ADD COLUMN IF NOT EXISTS decision_email_at timestamp;

DO $$
DECLARE t text;
BEGIN
    FOREACH t IN ARRAY ARRAY['sound_library_notices'] LOOP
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
