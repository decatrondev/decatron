-- Cola de jugadores F6 (2026-12-17): overlay de OBS. Plan en .dev/plans/cola-jugadores/PLAN.md §11.
-- Diseños guardados del overlay (tope por plan: PlayerQueueTierLimits.MaxDesigns) y la tarjeta de Decatron por canal.
-- Por tenant, con RLS. Idempotente. Aplicar en decatron_prod y decatron_schema ANTES de reiniciar el backend.
BEGIN;

-- Un diseño = la apariencia completa del overlay (data jsonb, PlayerQueueOverlay.cs). Uno solo activo por canal: el que sale en OBS.
CREATE TABLE IF NOT EXISTS player_queue_designs (
    id                bigserial    PRIMARY KEY,
    tenant_id         bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    channel_owner_id  bigint       NOT NULL,
    name              varchar(60)  NOT NULL,
    is_active         boolean      NOT NULL DEFAULT false,
    data              jsonb        NOT NULL DEFAULT '{}'::jsonb,
    created_at        timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc'),
    updated_at        timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE INDEX IF NOT EXISTS ix_player_queue_designs_owner ON player_queue_designs (tenant_id, channel_owner_id);
CREATE UNIQUE INDEX IF NOT EXISTS ux_player_queue_designs_active ON player_queue_designs (tenant_id, channel_owner_id) WHERE is_active;

-- false = el streamer ocultó la tarjeta de Decatron (solo vale desde Supporter: PlayerQueueTierLimits.CanHidePromo).
ALTER TABLE player_queue_channels ADD COLUMN IF NOT EXISTS overlay_show_promo boolean NOT NULL DEFAULT true;

ALTER TABLE player_queue_designs ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON player_queue_designs;
CREATE POLICY tenant_isolation ON player_queue_designs USING (tenant_id = (SELECT app_tenant_id())) WITH CHECK (tenant_id = (SELECT app_tenant_id()));
ALTER TABLE player_queue_designs OWNER TO decatron_user;
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'decatron_app') THEN
        GRANT SELECT, INSERT, UPDATE, DELETE ON player_queue_designs TO decatron_app;
        GRANT USAGE, SELECT ON SEQUENCE player_queue_designs_id_seq TO decatron_app;
    END IF;
END $$;

COMMIT;
