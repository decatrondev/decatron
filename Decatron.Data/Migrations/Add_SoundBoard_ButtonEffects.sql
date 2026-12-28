-- Biblioteca de sonidos F10 (2026-12-27): efecto de pantalla completa de un botón, un clip extra que ocupa todo el overlay mientras
-- sale la alerta. Tabla aparte de sound_board_button_media: esos archivos se sortean y se muestran como el sonido del botón; este no.
-- Un botón sin fila no tiene efecto (la base). Solo agrega. Idempotente.
BEGIN;

CREATE TABLE IF NOT EXISTS sound_board_button_effects (
    id          bigserial    PRIMARY KEY,
    tenant_id   bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    button_id   bigint       NOT NULL REFERENCES sound_board_buttons(id) ON DELETE CASCADE,
    sound_id    bigint       NOT NULL REFERENCES sound_library_sounds(id),
    with_sound  boolean      NOT NULL DEFAULT false,      -- el clip suena, además del sonido del botón
    volume      smallint     NOT NULL DEFAULT 80,
    layer       varchar(10)  NOT NULL DEFAULT 'behind',   -- behind | front (respecto de la alerta)
    fit         varchar(10)  NOT NULL DEFAULT 'cover'     -- cover (llena, recorta bordes) | contain (se ve entero)
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_sound_board_button_effects_button ON sound_board_button_effects (tenant_id, button_id);
CREATE INDEX IF NOT EXISTS ix_sound_board_button_effects_sound ON sound_board_button_effects (tenant_id, sound_id);

DO $$
DECLARE t text;
BEGIN
    FOREACH t IN ARRAY ARRAY['sound_board_button_effects'] LOOP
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
