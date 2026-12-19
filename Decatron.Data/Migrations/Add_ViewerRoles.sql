-- Roles de los espectadores por canal (Biblioteca de sonidos F4.5a, 2026-12-19). Twitch no manda insignias en el canje de una
-- recompensa: el rol (suscriptor con su nivel, VIP, moderador) se guarda aquí, igual que los seguidores en channel_followers.
-- Twitch: listas completas al prender el canal + eventos (alta y fin de suscripción, VIP y moderador agregado o quitado) +
-- revisión cada hora. Kick: solo lo que se ve en el chat (su API no lista roles). Lead Moderator sigue en
-- twitch_lead_moderators_seen (la API no lo distingue). Un valor NULL = no se sabe (nunca se adivina). Solo agrega. Idempotente.
BEGIN;

-- Canales seguidos y cómo quedó cada lista en la última revisión.
CREATE TABLE IF NOT EXISTS viewer_role_channels (
    id                 bigserial    PRIMARY KEY,
    tenant_id          bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    platform           varchar(10)  NOT NULL,                     -- twitch | kick
    broadcaster_id     varchar(64)  NOT NULL,
    owner_user_id      bigint       NOT NULL,
    enabled            boolean      NOT NULL DEFAULT true,
    subs_status        varchar(20),                               -- ok | missing_scope | failed (NULL = sin revisar)
    subs_synced_at     timestamp,                                 -- última lista completa
    subs_count         integer,
    vips_status        varchar(20),
    vips_synced_at     timestamp,
    vips_count         integer,
    mods_status        varchar(20),
    mods_synced_at     timestamp,
    mods_count         integer,
    events_status      varchar(20),                               -- ok | partial | failed
    events_missing     varchar(300),                              -- tipos de evento que no se pudieron crear
    events_checked_at  timestamp,
    last_error         varchar(300),
    created_at         timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc'),
    updated_at         timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_viewer_role_channels ON viewer_role_channels (tenant_id, platform, broadcaster_id);

-- El rol de cada persona en cada canal. NULL en un campo = no se sabe.
CREATE TABLE IF NOT EXISTS viewer_roles (
    id                 bigserial    PRIMARY KEY,
    tenant_id          bigint       NOT NULL DEFAULT app_tenant_id() REFERENCES tenants(id),
    platform           varchar(10)  NOT NULL,                     -- twitch | kick
    broadcaster_id     varchar(64)  NOT NULL,
    user_id            varchar(64)  NOT NULL,
    user_login         varchar(100),
    sub_tier           smallint,                                  -- 0 no es suscriptor, 1 a 3 el nivel
    sub_is_gift        boolean,
    sub_source         varchar(10),                               -- sync | event | chat
    sub_at             timestamp,
    is_vip             boolean,
    vip_source         varchar(10),
    vip_at             timestamp,
    is_mod             boolean,
    mod_source         varchar(10),
    mod_at             timestamp,
    is_lead_mod        boolean,                                   -- solo por la insignia del chat de Twitch (la API no lo distingue)
    lead_at            timestamp,
    updated_at         timestamp    NOT NULL DEFAULT (now() AT TIME ZONE 'utc')
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_viewer_roles ON viewer_roles (tenant_id, platform, broadcaster_id, user_id);

DO $$
DECLARE t text;
BEGIN
    FOREACH t IN ARRAY ARRAY['viewer_role_channels','viewer_roles'] LOOP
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
