-- Series S4 (2026-12-29): puerta del servidor. Una clave por serie; se guarda solo su huella (SHA-256).
-- Por tenant, con RLS. Idempotente, solo agrega. Aplicar en decatron_prod y decatron_schema ANTES de reiniciar el backend.
BEGIN;
CREATE TABLE IF NOT EXISTS game_series_gates (
    series_id    bigint      PRIMARY KEY REFERENCES game_series(id) ON DELETE CASCADE,
    tenant_id    bigint      NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    key_hash     varchar(64) NOT NULL,
    key_hint     varchar(4)  NOT NULL,                       -- últimas letras, para reconocerla en el panel
    created_at   timestamp   NOT NULL DEFAULT (now() AT TIME ZONE 'utc'),
    last_seen_at timestamp,                                  -- última vez que el servidor pidió la lista
    mod_version  varchar(20),
    mc_version   varchar(20),
    loader       varchar(10),
    online       smallint    NOT NULL DEFAULT 0
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_game_series_gates_key ON game_series_gates (tenant_id, key_hash);
ALTER TABLE game_series_gates ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON game_series_gates;
CREATE POLICY tenant_isolation ON game_series_gates USING (tenant_id = (SELECT app_tenant_id())) WITH CHECK (tenant_id = (SELECT app_tenant_id()));
ALTER TABLE game_series_gates OWNER TO decatron_user;
DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'decatron_app') THEN
        GRANT SELECT, INSERT, UPDATE, DELETE ON game_series_gates TO decatron_app;
    END IF;
END $$;
COMMIT;
