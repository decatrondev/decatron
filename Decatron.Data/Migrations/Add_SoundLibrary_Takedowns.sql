-- Biblioteca de sonidos F5.1 (2026-12-19): pedido público de retiro por derechos de autor, sin cuenta, con confirmación por correo.
-- El sonido se oculta de la biblioteca cuando quien reclama confirma su correo (decisión del usuario 2026-12-19); sigue en los tableros.
-- Solo agrega. Idempotente.
BEGIN;

-- Lo que falta en sound_library_reports para el pedido público
ALTER TABLE sound_library_reports ADD COLUMN IF NOT EXISTS original_url varchar(500);         -- enlace a la obra original
ALTER TABLE sound_library_reports ADD COLUMN IF NOT EXISTS statement_at timestamp;            -- cuándo aceptó la declaración de que es el dueño
ALTER TABLE sound_library_reports ADD COLUMN IF NOT EXISTS confirm_token_hash varchar(64);    -- sha256 del enlace del correo (un solo uso)
ALTER TABLE sound_library_reports ADD COLUMN IF NOT EXISTS confirm_expires_at timestamp;
ALTER TABLE sound_library_reports ADD COLUMN IF NOT EXISTS confirmed_at timestamp;            -- correo confirmado: el sonido se oculta
ALTER TABLE sound_library_reports ADD COLUMN IF NOT EXISTS ip_hash varchar(64);               -- sha256 de la conexión, para el tope diario
ALTER TABLE sound_library_reports ADD COLUMN IF NOT EXISTS locale varchar(5);                 -- idioma de los correos (es | en)
-- status suma pending_email (enviado, sin confirmar el correo) a open | accepted | rejected | appealed | appeal_accepted | appeal_rejected

CREATE INDEX IF NOT EXISTS ix_sound_library_reports_email ON sound_library_reports (tenant_id, claimant_email, created_at);
CREATE INDEX IF NOT EXISTS ix_sound_library_reports_ip ON sound_library_reports (tenant_id, ip_hash, created_at);
CREATE UNIQUE INDEX IF NOT EXISTS ux_sound_library_reports_token ON sound_library_reports (confirm_token_hash) WHERE confirm_token_hash IS NOT NULL;

-- Ajustes de la biblioteca que manejan los admins (una fila por tenant; sin fila = valores base)
CREATE TABLE IF NOT EXISTS sound_library_settings (
    id                          bigserial   PRIMARY KEY,
    tenant_id                   bigint      NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    takedowns_enabled           boolean     NOT NULL DEFAULT false,   -- formulario público de retiro (apagado hasta prenderlo)
    takedown_max_per_email_day  int         NOT NULL DEFAULT 3,
    takedown_max_per_ip_day     int         NOT NULL DEFAULT 10,
    takedown_max_emails_day     int         NOT NULL DEFAULT 40,      -- tope de correos de confirmación en 24 h (la cuota de correo es compartida)
    updated_by                  bigint,
    created_at                  timestamp   NOT NULL DEFAULT (now() AT TIME ZONE 'utc'),
    updated_at                  timestamp   NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_sound_library_settings_tenant ON sound_library_settings (tenant_id);

DO $$
DECLARE t text;
BEGIN
    FOREACH t IN ARRAY ARRAY['sound_library_settings'] LOOP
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
