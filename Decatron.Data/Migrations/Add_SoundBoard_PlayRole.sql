-- Biblioteca de sonidos F4.5b (2026-12-19): el rol de quien pidió cada sonido, para los órdenes «Populares entre suscriptores /
-- seguidores» de Explorar. Sale de la tabla de roles (viewer_roles, F4.5a) sin llamar a la plataforma.
--   viewer_role: owner | lead_mod | mod | vip | sub | follower | none; NULL = no se sabe (propinas, o sin datos).
--   viewer_role_exact: true = ningún rol de arriba quedó sin saber; false = es «al menos» ese rol.
-- Solo agrega. Idempotente (el completado solo toca filas sin rol).
BEGIN;
ALTER TABLE sound_board_plays ADD COLUMN IF NOT EXISTS viewer_role varchar(10);
ALTER TABLE sound_board_plays ADD COLUMN IF NOT EXISTS viewer_role_exact boolean;
CREATE INDEX IF NOT EXISTS ix_sound_board_plays_button ON sound_board_plays (tenant_id, button_id, created_at DESC);

-- Usos anteriores: solo lo confiable. El propio canal; un rol que la tabla ya tenía, todavía vigente, con fecha anterior al uso;
-- o seguidor si ya seguía al canal en ese momento. Nunca «exacto» (los roles de arriba no se saben hacia atrás), salvo el canal.
-- Lo demás queda NULL y no cuenta en los órdenes por rol.
UPDATE sound_board_plays p
SET viewer_role = x.role, viewer_role_exact = x.exact
FROM (
    SELECT p2.id,
        CASE
            WHEN p2.viewer_id = c.broadcaster_id THEN 'owner'
            WHEN r.is_lead_mod AND r.lead_at <= p2.created_at AND r.is_mod AND r.mod_at <= p2.created_at THEN 'lead_mod'
            WHEN r.is_mod AND r.mod_at <= p2.created_at THEN 'mod'
            WHEN r.is_vip AND r.vip_at <= p2.created_at THEN 'vip'
            WHEN r.sub_tier > 0 AND r.sub_at <= p2.created_at THEN 'sub'
            WHEN EXISTS (
                SELECT 1 FROM channel_followers f
                WHERE f.tenant_id = p2.tenant_id AND f.platform = p2.platform AND f.broadcaster_id = c.broadcaster_id
                  AND f.user_id = p2.viewer_id AND f.followed_at <= p2.created_at
                  AND (f.is_following = 0 OR f.unfollowed_at > p2.created_at)
            ) THEN 'follower'
        END AS role,
        (p2.viewer_id = c.broadcaster_id) AS exact
    FROM sound_board_plays p2
    JOIN viewer_role_channels c ON c.tenant_id = p2.tenant_id AND c.owner_user_id = p2.channel_owner_id AND c.platform = p2.platform
    LEFT JOIN viewer_roles r ON r.tenant_id = p2.tenant_id AND r.platform = p2.platform AND r.broadcaster_id = c.broadcaster_id AND r.user_id = p2.viewer_id
    WHERE p2.viewer_role IS NULL AND p2.viewer_id IS NOT NULL AND p2.platform IN ('twitch', 'kick')
) x
WHERE p.id = x.id AND x.role IS NOT NULL;
COMMIT;
