-- Biblioteca de sonidos (F2, 2026-12-18): registro de quién aceptó los términos de la biblioteca, qué versión y cuándo.
-- Una fila por persona y versión: si cambian los términos, se pide aceptar la nueva. Solo agrega. Idempotente.
-- Aplicar en decatron_prod y decatron_schema ANTES de reiniciar el backend.
BEGIN;

CREATE TABLE IF NOT EXISTS sound_library_terms_acceptances (
    id                bigserial    PRIMARY KEY,
    tenant_id         bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    user_id           bigint       NOT NULL,                      -- users.id de quien aceptó (el dueño de la cuenta)
    channel_owner_id  bigint       NOT NULL,                      -- cuenta a la que aplica
    version           varchar(20)  NOT NULL,                      -- SoundLibraryRules.TermsVersion
    language          varchar(5)   NOT NULL DEFAULT 'es',         -- idioma en que la leyó
    accepted_at       timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_sound_library_terms ON sound_library_terms_acceptances (tenant_id, channel_owner_id, version);

ALTER TABLE sound_library_terms_acceptances ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON sound_library_terms_acceptances;
CREATE POLICY tenant_isolation ON sound_library_terms_acceptances USING (tenant_id = (SELECT app_tenant_id())) WITH CHECK (tenant_id = (SELECT app_tenant_id()));
ALTER TABLE sound_library_terms_acceptances OWNER TO decatron_user;
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'decatron_app') THEN
        GRANT SELECT, INSERT, UPDATE, DELETE ON sound_library_terms_acceptances TO decatron_app;
        GRANT USAGE, SELECT ON SEQUENCE sound_library_terms_acceptances_id_seq TO decatron_app;
    END IF;
END $$;

COMMIT;
