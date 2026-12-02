-- Pedidos de integración de /integraciones (.dev/plans/TWITCH_API_PUBLICO_PLAN.md, F4). 2026-12-01
-- Tablas globales (sin tenant_id: las ve todo el mundo, no son de un canal). Solo agrega tablas nuevas: no toca nada existente.
-- El nombre y avatar de quien pide o vota se COPIAN a la fila: users tiene RLS por canal y las visitas anónimas no podrían leerlos.
-- Aplicar como postgres, ANTES de reiniciar el backend:
--   sudo -u postgres psql -d decatron_schema -v ON_ERROR_STOP=1 -f <este archivo>   (primero schema)
--   sudo -u postgres psql -d decatron_prod   -v ON_ERROR_STOP=1 -f <este archivo>
-- Marcha atrás: DROP TABLE integration_request_votes; DROP TABLE integration_requests;
BEGIN;
CREATE TABLE IF NOT EXISTS integration_requests (
    id          BIGSERIAL PRIMARY KEY,
    user_id     BIGINT       NOT NULL REFERENCES users(id) ON DELETE CASCADE,
    author_name   VARCHAR(100) NOT NULL DEFAULT '',
    author_avatar VARCHAR(500) NOT NULL DEFAULT '',
    platform    VARCHAR(12)  NOT NULL DEFAULT 'other' CHECK (platform IN ('twitch','kick','other')),
    catalog_id  VARCHAR(120) NULL,
    title       VARCHAR(120) NOT NULL,
    body        VARCHAR(1000) NOT NULL DEFAULT '',
    status      VARCHAR(12)  NOT NULL DEFAULT 'received' CHECK (status IN ('received','planned','done','declined')),
    admin_note  VARCHAR(500) NOT NULL DEFAULT '',
    hidden      BOOLEAN      NOT NULL DEFAULT FALSE,
    merged_into BIGINT       NULL REFERENCES integration_requests(id) ON DELETE SET NULL,
    created_at  TIMESTAMPTZ  NOT NULL DEFAULT NOW(),
    updated_at  TIMESTAMPTZ  NOT NULL DEFAULT NOW()
);
CREATE INDEX IF NOT EXISTS ix_integration_requests_user ON integration_requests (user_id, created_at);
CREATE INDEX IF NOT EXISTS ix_integration_requests_list ON integration_requests (status, created_at DESC) WHERE hidden = FALSE AND merged_into IS NULL;
CREATE INDEX IF NOT EXISTS ix_integration_requests_catalog ON integration_requests (catalog_id) WHERE catalog_id IS NOT NULL;

CREATE TABLE IF NOT EXISTS integration_request_votes (
    request_id BIGINT      NOT NULL REFERENCES integration_requests(id) ON DELETE CASCADE,
    user_id    BIGINT      NOT NULL REFERENCES users(id) ON DELETE CASCADE,
    voter_name   VARCHAR(100) NOT NULL DEFAULT '',
    voter_avatar VARCHAR(500) NOT NULL DEFAULT '',
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    PRIMARY KEY (request_id, user_id)
);
CREATE INDEX IF NOT EXISTS ix_integration_request_votes_user ON integration_request_votes (user_id, created_at);

-- decatron_app es el rol con el que corre el backend (sin esto: 42501 permission denied)
GRANT SELECT, INSERT, UPDATE, DELETE ON integration_requests, integration_request_votes TO decatron_user, decatron_app;
GRANT USAGE, SELECT ON SEQUENCE integration_requests_id_seq TO decatron_user, decatron_app;
COMMIT;
