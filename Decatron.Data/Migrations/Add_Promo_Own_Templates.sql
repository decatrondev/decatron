-- Overlay de Promociones, etapa 2 (F11a): plantillas propias del streamer (PLAN.md §14.1.3 y §14.8).
-- * promo_own_templates: diseño propio con el mismo editor del dueño, atado a una zona, solo para SU canal. Tabla de tenant con RLS.
--   source_template_id = plantilla del dueño de la que se duplicó (solo referencia; los cambios del dueño no la tocan).
--   hidden_by_admin: el dueño la oculta (la pestaña de moderación llega en la F11b); mientras tanto la promo vuelve a la plantilla del bot.
-- * promo_own_cards.own_template_id: la plantilla propia que usa una de sus promos (null = la del bot de template_id).
-- * promo_settings: topes del editor del streamer, editables en Topes del admin (lienzo máximo, elementos, peso del diseño).
-- 2026-11-30. Aplicar como postgres: sudo -u postgres psql -d decatron_prod -v ON_ERROR_STOP=1 -f <este archivo>   (y en decatron_schema; ANTES de reiniciar el backend)
BEGIN;

CREATE TABLE IF NOT EXISTS promo_own_templates (
    id                 BIGSERIAL PRIMARY KEY,
    user_id            BIGINT       NOT NULL,                     -- fila principal de la cuenta
    name               VARCHAR(60)  NOT NULL DEFAULT '',
    zone               VARCHAR(40)  NOT NULL DEFAULT 'corner',
    design             JSONB        NOT NULL DEFAULT '{}',
    source_template_id BIGINT       REFERENCES promo_templates(id) ON DELETE SET NULL,
    hidden_by_admin    BOOLEAN      NOT NULL DEFAULT FALSE,
    created_at         TIMESTAMP    NOT NULL DEFAULT (now() AT TIME ZONE 'utc'),
    updated_at         TIMESTAMP    NOT NULL DEFAULT (now() AT TIME ZONE 'utc'),
    tenant_id          BIGINT       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id)
);
CREATE INDEX IF NOT EXISTS ix_promo_own_templates_user ON promo_own_templates (user_id);

ALTER TABLE promo_own_templates ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON promo_own_templates;
CREATE POLICY tenant_isolation ON promo_own_templates USING (tenant_id = (SELECT app_tenant_id())) WITH CHECK (tenant_id = (SELECT app_tenant_id()));

GRANT SELECT, INSERT, UPDATE, DELETE ON promo_own_templates TO decatron_user, decatron_app;
GRANT USAGE, SELECT ON SEQUENCE promo_own_templates_id_seq TO decatron_user, decatron_app;

ALTER TABLE promo_own_cards ADD COLUMN IF NOT EXISTS own_template_id BIGINT REFERENCES promo_own_templates(id) ON DELETE SET NULL;

ALTER TABLE promo_settings
    ADD COLUMN IF NOT EXISTS own_tpl_max_width INT NOT NULL DEFAULT 1920 CHECK (own_tpl_max_width BETWEEN 100 AND 3840),
    ADD COLUMN IF NOT EXISTS own_tpl_max_height INT NOT NULL DEFAULT 1080 CHECK (own_tpl_max_height BETWEEN 40 AND 2160),
    ADD COLUMN IF NOT EXISTS own_tpl_max_elements INT NOT NULL DEFAULT 30 CHECK (own_tpl_max_elements BETWEEN 1 AND 60),
    ADD COLUMN IF NOT EXISTS own_tpl_max_kb INT NOT NULL DEFAULT 64 CHECK (own_tpl_max_kb BETWEEN 8 AND 96);

COMMIT;
