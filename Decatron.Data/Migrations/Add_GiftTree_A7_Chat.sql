-- Árbol de regalos A7: mensajes del bot en el chat (2026-12-13).
-- Idempotente. Aplicar en decatron_schema y decatron_prod ANTES de reiniciar el backend.
-- Una fila por mensaje programado ya enviado (recordatorios, aviso al empezar el directo, metas), para que un reinicio
-- del backend no lo repita. Los avisos de regalo, estrella y apertura salen una sola vez por su propio evento y no se anotan.
BEGIN;

CREATE TABLE IF NOT EXISTS gift_tree_chat_sent (
    id          bigserial    PRIMARY KEY,
    tenant_id   bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    event_id    bigint       NOT NULL REFERENCES gift_tree_events(id) ON DELETE CASCADE,
    kind        varchar(20)  NOT NULL,                 -- reminder | start | goal
    platform    varchar(10)  NOT NULL,                 -- twitch | kick
    ref_key     varchar(80)  NOT NULL,                 -- reminder: «día:horas» · start: inicio del directo · goal: umbral
    sent_at     timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_gift_tree_chat_sent ON gift_tree_chat_sent (tenant_id, event_id, kind, platform, ref_key);

DO $$
DECLARE t text := 'gift_tree_chat_sent';
BEGIN
    EXECUTE format('ALTER TABLE %I ENABLE ROW LEVEL SECURITY', t);
    EXECUTE format('DROP POLICY IF EXISTS tenant_isolation ON %I', t);
    EXECUTE format('CREATE POLICY tenant_isolation ON %I USING (tenant_id = (SELECT app_tenant_id())) WITH CHECK (tenant_id = (SELECT app_tenant_id()))', t);
    EXECUTE format('ALTER TABLE %I OWNER TO decatron_user', t);
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'decatron_app') THEN
        EXECUTE format('GRANT SELECT, INSERT, UPDATE, DELETE ON %I TO decatron_app', t);
        EXECUTE format('GRANT USAGE, SELECT ON SEQUENCE %I TO decatron_app', t || '_id_seq');
    END IF;
END $$;

COMMIT;
