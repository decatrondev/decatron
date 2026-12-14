-- Árbol de regalos (A1): evento por canal y año, regalos pagados (PayPal o Mercado Pago), metas del salón y reportes.
-- Las reglas (días, desbloqueo, zonas, tamaños, estrella, rankings, metas) viven en Decatron.Services/GiftTree/GiftTreeRules.cs.
-- Por tenant, con RLS. Idempotente. Aplicar en decatron_prod y decatron_schema antes de reiniciar el backend.
BEGIN;

-- Un evento por canal, festividad y año (solo 'christmas' por ahora; el modelo admite otras fechas).
CREATE TABLE IF NOT EXISTS gift_tree_events (
    id                 bigserial     PRIMARY KEY,
    tenant_id          bigint        NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    channel_owner_id   bigint        NOT NULL,                     -- users.id del dueño del canal
    channel_name       varchar(100)  NOT NULL,
    occasion           varchar(20)   NOT NULL DEFAULT 'christmas',
    year               integer       NOT NULL,
    month              smallint      NOT NULL DEFAULT 12,          -- mes de los días del calendario
    first_day          smallint      NOT NULL DEFAULT 1,
    last_day           smallint      NOT NULL DEFAULT 25,
    status             varchar(20)   NOT NULL DEFAULT 'draft',     -- draft | active | closed
    time_zone          varchar(64)   NOT NULL DEFAULT 'UTC',       -- IANA (America/Lima, America/Santiago...)
    unlock_minute      smallint      NOT NULL DEFAULT 0,           -- minuto del día local en que se desbloquea cada día (0 = medianoche)
    currency           varchar(10)   NOT NULL DEFAULT 'USD',       -- moneda del streamer (la de Tips)
    min_amount_usd     numeric(10,2) NOT NULL DEFAULT 1.00,        -- mínimo 1 US$; el streamer puede subirlo
    size_medium_usd    numeric(10,2) NOT NULL DEFAULT 5.00,        -- tamaños por monto (equivalente USD)
    size_large_usd     numeric(10,2) NOT NULL DEFAULT 10.00,       -- lazo dorado
    size_giant_usd     numeric(10,2) NOT NULL DEFAULT 50.00,       -- gigante, animación especial
    star_enabled       boolean       NOT NULL DEFAULT true,        -- la propina más grande se queda la punta
    tree_variant       varchar(50)   NOT NULL DEFAULT 'classic',
    scene              varchar(50)   NOT NULL DEFAULT 'cabin',
    tree_slots         smallint      NOT NULL DEFAULT 40,          -- lugares del árbol (adornos)
    under_slots        smallint      NOT NULL DEFAULT 16,          -- lugares bajo el árbol (cajas)
    settings           jsonb         NOT NULL DEFAULT '{}'::jsonb, -- ajustes del panel (A3: apertura, voz, recordatorios, moderación...)
    created_at         timestamp     NOT NULL DEFAULT (now() AT TIME ZONE 'utc'),
    updated_at         timestamp     NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_gift_tree_events_channel_year ON gift_tree_events (tenant_id, channel_owner_id, occasion, year);
CREATE INDEX IF NOT EXISTS ix_gift_tree_events_name ON gift_tree_events (tenant_id, lower(channel_name), year);

-- Cada regalo. El lugar (tree/under) es del primero que paga; sin lugar libre va al saco.
CREATE TABLE IF NOT EXISTS gift_tree_gifts (
    id                 bigserial     PRIMARY KEY,
    tenant_id          bigint        NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    event_id           bigint        NOT NULL REFERENCES gift_tree_events(id) ON DELETE CASCADE,
    day                smallint      NOT NULL,                     -- 1..25: día en que se desbloquea
    requested_zone     varchar(10)   NOT NULL,                     -- tree | under | room (lo que eligió quien regala)
    requested_slot     smallint,
    zone               varchar(10),                                -- donde quedó: tree | under | room | sack (null hasta pagar)
    slot               smallint,                                   -- lugar ocupado en tree/under
    ornament_key       varchar(50)   NOT NULL,                     -- adorno o caja del catálogo
    donor_platform     varchar(10)   NOT NULL,                     -- twitch | kick
    donor_user_id      varchar(64)   NOT NULL,
    donor_login        varchar(100)  NOT NULL,
    donor_display      varchar(100)  NOT NULL,
    donor_avatar       varchar(500),
    anonymous          boolean       NOT NULL DEFAULT false,       -- anónimo al público; streamer y mods ven la cuenta
    notify_email       varchar(320),                               -- aviso por correo (opcional)
    message            varchar(2000),                              -- formato básico ya saneado (texto visible ≤ 500)
    drawing_path       varchar(300),
    drawing_status     varchar(10)   NOT NULL DEFAULT 'none',      -- none | pending | approved | rejected
    amount             numeric(12,2) NOT NULL,                     -- en la moneda del streamer
    currency           varchar(10)   NOT NULL,
    amount_usd         numeric(12,2) NOT NULL,                     -- equivalente USD del día (rankings, tamaño, estrella)
    payment_provider   varchar(20),                                -- paypal | mercadopago
    payment_ref        varchar(100),                               -- orden de PayPal o external_reference de Mercado Pago
    status             varchar(20)   NOT NULL DEFAULT 'draft',     -- draft | pending_payment | paid | opened | refunded | cancelled
    hidden             boolean       NOT NULL DEFAULT false,       -- ocultado por el streamer o un mod
    hold_until         timestamp,                                  -- lugar apartado mientras se paga
    paid_at            timestamp,
    opened_at          timestamp,
    created_at         timestamp     NOT NULL DEFAULT (now() AT TIME ZONE 'utc'),
    updated_at         timestamp     NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
-- Un lugar del árbol o de bajo el árbol lo tiene un solo regalo (apartado o pagado).
CREATE UNIQUE INDEX IF NOT EXISTS ux_gift_tree_gifts_slot ON gift_tree_gifts (event_id, zone, slot) WHERE slot IS NOT NULL;
CREATE UNIQUE INDEX IF NOT EXISTS ux_gift_tree_gifts_payment ON gift_tree_gifts (payment_provider, payment_ref) WHERE payment_ref IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_gift_tree_gifts_event ON gift_tree_gifts (event_id, status, day);
CREATE INDEX IF NOT EXISTS ix_gift_tree_gifts_donor ON gift_tree_gifts (event_id, donor_platform, donor_user_id);

-- Metas del salón: con N regalos pagados aparece una decoración.
CREATE TABLE IF NOT EXISTS gift_tree_goals (
    id                 bigserial     PRIMARY KEY,
    tenant_id          bigint        NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    event_id           bigint        NOT NULL REFERENCES gift_tree_events(id) ON DELETE CASCADE,
    threshold          integer       NOT NULL,
    decoration_key     varchar(50)   NOT NULL,
    label              varchar(100),
    created_at         timestamp     NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_gift_tree_goals_threshold ON gift_tree_goals (event_id, threshold);

-- Reportes del público (uno por persona y regalo).
CREATE TABLE IF NOT EXISTS gift_tree_reports (
    id                 bigserial     PRIMARY KEY,
    tenant_id          bigint        NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    gift_id            bigint        NOT NULL REFERENCES gift_tree_gifts(id) ON DELETE CASCADE,
    reporter_platform  varchar(10)   NOT NULL,
    reporter_user_id   varchar(64)   NOT NULL,
    reason             varchar(30)   NOT NULL,
    status             varchar(20)   NOT NULL DEFAULT 'open',      -- open | dismissed | actioned
    created_at         timestamp     NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_gift_tree_reports_once ON gift_tree_reports (gift_id, reporter_platform, reporter_user_id);

-- El cobro de Mercado Pago apunta al regalo que paga (purpose = 'gift').
ALTER TABLE mercadopago_payments ADD COLUMN IF NOT EXISTS gift_id bigint;

DO $$
DECLARE t text;
BEGIN
    FOREACH t IN ARRAY ARRAY['gift_tree_events','gift_tree_gifts','gift_tree_goals','gift_tree_reports'] LOOP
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
