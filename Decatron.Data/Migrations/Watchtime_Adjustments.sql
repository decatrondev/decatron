-- Watchtime: correcciones manuales del tiempo de una persona desde el panel (Ranking). Cada fila es una correccion: quien, a quien,
-- cuanto tenia y cuanto quedo. Solo se agrega, no se edita. Por tenant, con RLS. Idempotente. Aplicar antes de reiniciar el backend.
BEGIN;

CREATE TABLE IF NOT EXISTS watchtime_adjustments (
  id              bigserial     PRIMARY KEY,
  tenant_id       bigint        NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
  platform        varchar(10)   NOT NULL DEFAULT 'twitch',
  channel_id      varchar(50)   NOT NULL,
  user_id         varchar(50)   NOT NULL,
  username        varchar(100)  NOT NULL DEFAULT '',
  seconds_before  bigint        NOT NULL,
  seconds_after   bigint        NOT NULL CHECK (seconds_after >= 0),
  month_delta     bigint        NOT NULL DEFAULT 0,          -- cuanto cambio ademas "Este mes"
  reason          varchar(200)  NOT NULL DEFAULT '',
  actor_id        bigint        NOT NULL,                    -- users.id de quien lo hizo (sin llave foranea: el registro queda)
  actor_name      varchar(100)  NOT NULL DEFAULT '',
  created_at      timestamp     NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE INDEX IF NOT EXISTS ix_watchtime_adjustments_channel ON watchtime_adjustments (tenant_id, platform, channel_id, id DESC);

ALTER TABLE watchtime_adjustments ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON watchtime_adjustments;
CREATE POLICY tenant_isolation ON watchtime_adjustments USING (tenant_id = (SELECT app_tenant_id())) WITH CHECK (tenant_id = (SELECT app_tenant_id()));

ALTER TABLE watchtime_adjustments OWNER TO decatron_user;
DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'decatron_app') THEN
        -- DELETE hace falta para borrar un tenant completo
        GRANT SELECT, INSERT, UPDATE, DELETE ON watchtime_adjustments TO decatron_app;
        GRANT USAGE, SELECT ON SEQUENCE watchtime_adjustments_id_seq TO decatron_app;
    END IF;
END $$;

COMMIT;
