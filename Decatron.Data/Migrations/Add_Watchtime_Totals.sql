-- Watchtime rehecho, F1 (.dev/plans/watchtime/PLAN.md): total histórico por persona y tiempo por stream, en segundos.
-- La clave real es el user_id de la plataforma (el nombre solo se muestra). El mes sale de sumar watchtime_streams.
-- Por tenant, con RLS como el resto. Idempotente y aditiva: stream_watch_times no se toca (se copia con
-- Watchtime_Seed_From_Legacy.sql y se borra en la fase final).
BEGIN;

CREATE TABLE IF NOT EXISTS watchtime_totals (
  id             bigserial     PRIMARY KEY,
  tenant_id      bigint        NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
  platform       varchar(10)   NOT NULL DEFAULT 'twitch',
  channel_id     varchar(50)   NOT NULL,                     -- id del canal en la plataforma
  user_id        varchar(50)   NOT NULL,                     -- id del espectador en la plataforma
  username       varchar(100)  NOT NULL DEFAULT '',
  total_seconds  bigint        NOT NULL DEFAULT 0 CHECK (total_seconds >= 0),
  first_seen_at  timestamp     NOT NULL DEFAULT (now() AT TIME ZONE 'utc'),
  last_seen_at   timestamp     NOT NULL DEFAULT (now() AT TIME ZONE 'utc'),
  updated_at     timestamp     NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_watchtime_totals ON watchtime_totals (tenant_id, platform, channel_id, user_id);
CREATE INDEX IF NOT EXISTS ix_watchtime_totals_rank ON watchtime_totals (tenant_id, platform, channel_id, total_seconds DESC);
CREATE INDEX IF NOT EXISTS ix_watchtime_totals_tenant_id ON watchtime_totals (tenant_id);

CREATE TABLE IF NOT EXISTS watchtime_streams (
  id                 bigserial     PRIMARY KEY,
  tenant_id          bigint        NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
  platform           varchar(10)   NOT NULL DEFAULT 'twitch',
  channel_id         varchar(50)   NOT NULL,
  stream_id          varchar(50)   NOT NULL,                 -- id del directo en la plataforma
  stream_started_at  timestamp     NOT NULL,                 -- inicio del directo (UTC): de aquí sale el mes
  user_id            varchar(50)   NOT NULL,
  username           varchar(100)  NOT NULL DEFAULT '',
  seconds            integer       NOT NULL DEFAULT 0 CHECK (seconds >= 0),
  first_seen_at      timestamp     NOT NULL DEFAULT (now() AT TIME ZONE 'utc'),
  last_seen_at       timestamp     NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_watchtime_streams ON watchtime_streams (tenant_id, platform, channel_id, stream_id, user_id);
CREATE INDEX IF NOT EXISTS ix_watchtime_streams_rank ON watchtime_streams (tenant_id, platform, channel_id, stream_id, seconds DESC);
CREATE INDEX IF NOT EXISTS ix_watchtime_streams_month ON watchtime_streams (tenant_id, platform, channel_id, stream_started_at);
CREATE INDEX IF NOT EXISTS ix_watchtime_streams_tenant_id ON watchtime_streams (tenant_id);

ALTER TABLE watchtime_totals ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON watchtime_totals;
CREATE POLICY tenant_isolation ON watchtime_totals USING (tenant_id = (SELECT app_tenant_id())) WITH CHECK (tenant_id = (SELECT app_tenant_id()));

ALTER TABLE watchtime_streams ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON watchtime_streams;
CREATE POLICY tenant_isolation ON watchtime_streams USING (tenant_id = (SELECT app_tenant_id())) WITH CHECK (tenant_id = (SELECT app_tenant_id()));

-- Mismo dueño que stream_watch_times y el resto de tablas del bot en prod. (En decatron_schema las tablas son de
-- decatron_test_admin: ahí se cambia el dueño a mano tras aplicar.)
ALTER TABLE watchtime_totals OWNER TO decatron_user;
ALTER TABLE watchtime_streams OWNER TO decatron_user;
GRANT SELECT, INSERT, UPDATE, DELETE ON watchtime_totals, watchtime_streams TO decatron_user;
GRANT USAGE, SELECT ON SEQUENCE watchtime_totals_id_seq, watchtime_streams_id_seq TO decatron_user;
DO $$ BEGIN
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'decatron_app') THEN
        GRANT SELECT, INSERT, UPDATE, DELETE ON watchtime_totals, watchtime_streams TO decatron_app;
        GRANT USAGE, SELECT ON SEQUENCE watchtime_totals_id_seq, watchtime_streams_id_seq TO decatron_app;
    END IF;
END $$;

COMMIT;
