-- Overlay de Promociones, etapa 2 (F11b): plantillas propias del streamer en las piezas del bot, candado del plan gratis y moderación del dueño (PLAN.md §14.8).
-- * promo_piece_overrides.own_template_id: la plantilla propia que el streamer eligió para una pieza del bot (solo en su canal; nunca en piezas de terceros).
-- * promo_settings.free_lock_*: candado del plan gratis, solo para la pieza obligatoria (la fija): lienzo mínimo en % de la plantilla del bot de esa pieza,
--   letra mínima del título, lado mínimo del QR y letra mínima del enlace. La opacidad mínima (70 %) va fija en el código.
-- * promo_own_templates_all(), promo_own_template_set_hidden(), promo_media_public(): el dueño ve y oculta las plantillas de TODOS los canales
--   (la tabla tiene RLS y el admin corre como tenant 1; mismo patrón que promo_own_cards_all). promo_media_public solo devuelve la ruta y el nombre
--   de imágenes de la galería, para la vista previa del admin.
-- 2026-11-30. Aplicar como postgres: sudo -u postgres psql -d decatron_prod -v ON_ERROR_STOP=1 -f <este archivo>   (y en decatron_schema; ANTES de reiniciar el backend)
BEGIN;

ALTER TABLE promo_piece_overrides ADD COLUMN IF NOT EXISTS own_template_id BIGINT REFERENCES promo_own_templates(id) ON DELETE SET NULL;

ALTER TABLE promo_settings
    ADD COLUMN IF NOT EXISTS free_lock_canvas_percent INT NOT NULL DEFAULT 60 CHECK (free_lock_canvas_percent BETWEEN 10 AND 100),
    ADD COLUMN IF NOT EXISTS free_lock_title_px INT NOT NULL DEFAULT 20 CHECK (free_lock_title_px BETWEEN 6 AND 200),
    ADD COLUMN IF NOT EXISTS free_lock_qr_px INT NOT NULL DEFAULT 64 CHECK (free_lock_qr_px BETWEEN 16 AND 600),
    ADD COLUMN IF NOT EXISTS free_lock_link_px INT NOT NULL DEFAULT 16 CHECK (free_lock_link_px BETWEEN 6 AND 200);

CREATE OR REPLACE FUNCTION promo_own_templates_all()
RETURNS TABLE(id bigint, user_id bigint, login text, tenant_id bigint, name text, zone text, design text, hidden_by_admin boolean,
              created_at timestamp, updated_at timestamp, cards_using integer, pieces_using integer)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path TO 'public'
AS $$
  SELECT t.id, t.user_id, COALESCE(u.login, '')::text, t.tenant_id, t.name::text, t.zone::text, t.design::text, t.hidden_by_admin, t.created_at, t.updated_at,
         (SELECT count(*) FROM promo_own_cards c WHERE c.own_template_id = t.id)::integer,
         (SELECT count(*) FROM promo_piece_overrides o WHERE o.own_template_id = t.id)::integer
  FROM promo_own_templates t LEFT JOIN users u ON u.id = t.user_id
  ORDER BY t.hidden_by_admin DESC, t.updated_at DESC
$$;

CREATE OR REPLACE FUNCTION promo_own_template_set_hidden(p_id bigint, p_hidden boolean)
RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path TO 'public'
AS $$
BEGIN
  UPDATE promo_own_templates SET hidden_by_admin = p_hidden, updated_at = (now() AT TIME ZONE 'utc') WHERE id = p_id;
  RETURN FOUND;
END
$$;

CREATE OR REPLACE FUNCTION promo_media_public(p_ids integer[])
RETURNS TABLE(id integer, file_path text, original_file_name text)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path TO 'public'
AS $$
  SELECT f.id, f.file_path::text, f.original_file_name::text FROM timer_media_files f WHERE f.id = ANY(p_ids) AND f.file_type IN ('image', 'gif')
$$;

REVOKE ALL ON FUNCTION promo_own_templates_all() FROM PUBLIC;
REVOKE ALL ON FUNCTION promo_own_template_set_hidden(bigint, boolean) FROM PUBLIC;
REVOKE ALL ON FUNCTION promo_media_public(integer[]) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION promo_own_templates_all() TO decatron_user, decatron_app;
GRANT EXECUTE ON FUNCTION promo_own_template_set_hidden(bigint, boolean) TO decatron_user, decatron_app;
GRANT EXECUTE ON FUNCTION promo_media_public(integer[]) TO decatron_user, decatron_app;

COMMIT;
