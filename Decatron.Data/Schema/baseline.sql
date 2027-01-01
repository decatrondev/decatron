-- Decatron baseline schema (PostgreSQL 16)
--
-- Generated from the production database with:
--   pg_dump --schema-only --no-owner --no-privileges --no-comments
-- It contains structure only: no data, no roles, no secrets.
--
-- Use it to create an EMPTY database:
--   createdb -O decatron_user decatron
--   psql -U decatron_user -d decatron -f Decatron.Data/Schema/baseline.sql
--   psql -U decatron_user -d decatron -f Decatron.Data/Migrations/Seed_Platform_Base.sql
--
-- This snapshot already includes the multi-tenant platform (tenants, row-level security policies,
-- app_tenant_id(), plans and entitlements, buyer sign-up, two-step verification, team invitation and billing tables).
-- It also includes Mercado Pago (connections, payments, test channels), the Gift Tree (Add_GiftTree*.sql) the Player Queue (Add_PlayerQueue*.sql, overlay designs included) and the Sound Library (Add_SoundLibrary*.sql, Add_SoundBoard_*.sql, Add_ViewerRoles.sql; Add_SoundLibrary_Takedowns.sql, Add_SoundLibrary_Reports.sql and Add_SoundLibrary_Notices.sql included; Add_SoundBoard_Bits.sql, Add_SoundBoard_Redemptions.sql, Add_SoundBoard_PlayProvider.sql and Add_SoundBoard_ButtonEffects.sql too).
-- It does NOT contain data: Seed_Platform_Base.sql creates tenant #1 and the capability catalog,
-- which every installation needs (users and channels reference tenant #1 by default).
--
-- The scripts in Decatron.Data/Migrations/ dated on or before this snapshot are already part of it:
-- do not apply them after loading the baseline. Scripts added to that folder after this file was
-- generated are applied on top (see git history).
--
-- Row-level security is enabled but not forced: the owner role (decatron_user) is not filtered by it.
-- A non-superuser application role is what makes the policies effective; see docs/PLATFORM.md.
--
-- Snapshot date: 2026-12-30
--
--
-- PostgreSQL database dump
--


-- Dumped from database version 16.15 (Ubuntu 16.15-0ubuntu0.24.04.1)
-- Dumped by pg_dump version 16.15 (Ubuntu 16.15-0ubuntu0.24.04.1)

SET statement_timeout = 0;
SET lock_timeout = 0;
SET idle_in_transaction_session_timeout = 0;
SET client_encoding = 'UTF8';
SET standard_conforming_strings = on;
SELECT pg_catalog.set_config('search_path', '', false);
SET check_function_bodies = false;
SET xmloption = content;
SET client_min_messages = warning;
SET row_security = off;

--
-- Name: pgcrypto; Type: EXTENSION; Schema: -; Owner: -
--

CREATE EXTENSION IF NOT EXISTS pgcrypto WITH SCHEMA public;


--
-- Name: app_tenant_id(); Type: FUNCTION; Schema: public; Owner: -
--

CREATE FUNCTION public.app_tenant_id() RETURNS bigint
    LANGUAGE sql STABLE PARALLEL SAFE
    AS $$ SELECT NULLIF(current_setting('app.tenant_id', true), '')::bigint $$;


--
-- Name: cleanup_expired_oauth_tokens(); Type: FUNCTION; Schema: public; Owner: -
--

CREATE FUNCTION public.cleanup_expired_oauth_tokens() RETURNS void
    LANGUAGE plpgsql
    AS $$
BEGIN
    -- Eliminar códigos de autorización expirados (más de 1 hora)
    DELETE FROM oauth_authorization_codes
    WHERE expires_at < NOW() - INTERVAL '1 hour';

    -- Eliminar refresh tokens expirados (más de 7 días después de expiración)
    DELETE FROM oauth_refresh_tokens
    WHERE expires_at < NOW() - INTERVAL '7 days';

    -- Eliminar access tokens expirados y revocados (más de 7 días)
    DELETE FROM oauth_access_tokens
    WHERE (expires_at < NOW() - INTERVAL '7 days')
       OR (revoked = true AND created_at < NOW() - INTERVAL '7 days');

    RAISE NOTICE 'OAuth tokens cleanup completed at %', NOW();
END;
$$;


--
-- Name: platform_payments_all(timestamp with time zone, timestamp with time zone); Type: FUNCTION; Schema: public; Owner: -
--

CREATE FUNCTION public.platform_payments_all(p_from timestamp with time zone, p_to timestamp with time zone) RETURNS TABLE(id bigint, tenant_id bigint, slug text, plan_key text, period_months smallint, provider character varying, provider_charge_id character varying, amount_usd numeric, amount_pen numeric, paid_at timestamp with time zone, invoice_status character varying, invoice_type character varying, invoice_series character varying, invoice_number integer, invoice_document_id integer)
    LANGUAGE sql STABLE SECURITY DEFINER
    SET search_path TO 'public'
    AS $$
  SELECT p.id, p.tenant_id, t.slug::text, pl.key::text, p.period_months, p.provider, p.provider_charge_id, p.amount_usd, p.amount_pen, p.paid_at,
         p.invoice_status, p.invoice_type, p.invoice_series, p.invoice_number, p.invoice_document_id
  FROM tenant_payments p JOIN tenants t ON t.id = p.tenant_id LEFT JOIN plans pl ON pl.id = p.plan_id
  WHERE p.status = 'paid' AND NOT p.is_test AND p.paid_at >= p_from AND p.paid_at < p_to
$$;


--
-- Name: promo_disabled_counts(); Type: FUNCTION; Schema: public; Owner: -
--

CREATE FUNCTION public.promo_disabled_counts() RETURNS TABLE(piece_id bigint, channels integer)
    LANGUAGE sql STABLE SECURITY DEFINER
    SET search_path TO 'public'
    AS $$
  SELECT (e.value)::bigint, COUNT(*)::integer
  FROM promo_channel_settings s, jsonb_array_elements_text(s.disabled_pieces) e
  GROUP BY 1
$$;


--
-- Name: promo_media_public(integer[]); Type: FUNCTION; Schema: public; Owner: -
--

CREATE FUNCTION public.promo_media_public(p_ids integer[]) RETURNS TABLE(id integer, file_path text, original_file_name text)
    LANGUAGE sql STABLE SECURITY DEFINER
    SET search_path TO 'public'
    AS $$
  SELECT f.id, f.file_path::text, f.original_file_name::text FROM timer_media_files f WHERE f.id = ANY(p_ids) AND f.file_type IN ('image', 'gif')
$$;


--
-- Name: promo_own_card_clear_image(bigint); Type: FUNCTION; Schema: public; Owner: -
--

CREATE FUNCTION public.promo_own_card_clear_image(p_id bigint) RETURNS text
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public'
    AS $$
DECLARE v_media int; v_path text;
BEGIN
  SELECT image_media_id INTO v_media FROM promo_own_cards WHERE id = p_id;
  IF v_media IS NOT NULL THEN
    SELECT file_path INTO v_path FROM timer_media_files WHERE id = v_media;
    DELETE FROM timer_media_files WHERE id = v_media;
  END IF;
  UPDATE promo_own_cards SET image_media_id = NULL, image_url = NULL, updated_at = (now() AT TIME ZONE 'utc') WHERE id = p_id;
  RETURN v_path;
END
$$;


--
-- Name: promo_own_card_set_hidden(bigint, boolean); Type: FUNCTION; Schema: public; Owner: -
--

CREATE FUNCTION public.promo_own_card_set_hidden(p_id bigint, p_hidden boolean) RETURNS boolean
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public'
    AS $$
BEGIN
  UPDATE promo_own_cards SET hidden_by_admin = p_hidden, updated_at = (now() AT TIME ZONE 'utc') WHERE id = p_id;
  RETURN FOUND;
END
$$;


--
-- Name: promo_own_cards_all(); Type: FUNCTION; Schema: public; Owner: -
--

CREATE FUNCTION public.promo_own_cards_all() RETURNS TABLE(id bigint, user_id bigint, login text, tenant_id bigint, title text, body text, icon text, link_url text, show_qr boolean, zone text, is_enabled boolean, hidden_by_admin boolean, created_at timestamp without time zone, image_url text)
    LANGUAGE sql STABLE SECURITY DEFINER
    SET search_path TO 'public'
    AS $$
  SELECT c.id, c.user_id, COALESCE(u.login, '')::text, c.tenant_id, c.title::text, c.body::text, c.icon::text, c.link_url::text, c.show_qr,
         c.zone::text, c.is_enabled, c.hidden_by_admin, c.created_at, CASE WHEN c.image_media_id IS NULL THEN NULL ELSE c.image_url END::text
  FROM promo_own_cards c LEFT JOIN users u ON u.id = c.user_id
  ORDER BY c.hidden_by_admin DESC, c.id DESC
$$;


--
-- Name: promo_own_template_set_hidden(bigint, boolean); Type: FUNCTION; Schema: public; Owner: -
--

CREATE FUNCTION public.promo_own_template_set_hidden(p_id bigint, p_hidden boolean) RETURNS boolean
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public'
    AS $$
BEGIN
  UPDATE promo_own_templates SET hidden_by_admin = p_hidden, updated_at = (now() AT TIME ZONE 'utc') WHERE id = p_id;
  RETURN FOUND;
END
$$;


--
-- Name: promo_own_templates_all(); Type: FUNCTION; Schema: public; Owner: -
--

CREATE FUNCTION public.promo_own_templates_all() RETURNS TABLE(id bigint, user_id bigint, login text, tenant_id bigint, name text, zone text, design text, hidden_by_admin boolean, created_at timestamp without time zone, updated_at timestamp without time zone, cards_using integer, pieces_using integer)
    LANGUAGE sql STABLE SECURITY DEFINER
    SET search_path TO 'public'
    AS $$
  SELECT t.id, t.user_id, COALESCE(u.login, '')::text, t.tenant_id, t.name::text, t.zone::text, t.design::text, t.hidden_by_admin, t.created_at, t.updated_at,
         (SELECT count(*) FROM promo_own_cards c WHERE c.own_template_id = t.id)::integer,
         (SELECT count(*) FROM promo_piece_overrides o WHERE o.own_template_id = t.id)::integer
  FROM promo_own_templates t LEFT JOIN users u ON u.id = t.user_id
  ORDER BY t.hidden_by_admin DESC, t.updated_at DESC
$$;


--
-- Name: promo_purge_old_views(integer); Type: FUNCTION; Schema: public; Owner: -
--

CREATE FUNCTION public.promo_purge_old_views(p_days integer) RETURNS integer
    LANGUAGE plpgsql SECURITY DEFINER
    SET search_path TO 'public'
    AS $$
DECLARE n integer; m integer;
BEGIN
  DELETE FROM promo_view_counts WHERE day < ((now() AT TIME ZONE 'utc')::date - p_days);
  GET DIAGNOSTICS n = ROW_COUNT;
  DELETE FROM promo_own_card_counts WHERE day < ((now() AT TIME ZONE 'utc')::date - p_days);
  GET DIAGNOSTICS m = ROW_COUNT;
  RETURN n + m;
END
$$;


--
-- Name: promo_third_party_channels(); Type: FUNCTION; Schema: public; Owner: -
--

CREATE FUNCTION public.promo_third_party_channels() RETURNS TABLE(user_id bigint)
    LANGUAGE sql STABLE SECURITY DEFINER
    SET search_path TO 'public'
    AS $$
  SELECT s.user_id FROM promo_channel_settings s WHERE s.accept_third_party
$$;


--
-- Name: update_timer_config_updated_at(); Type: FUNCTION; Schema: public; Owner: -
--

CREATE FUNCTION public.update_timer_config_updated_at() RETURNS trigger
    LANGUAGE plpgsql
    AS $$
BEGIN
    NEW.updated_at = NOW();
    RETURN NEW;
END;
$$;


SET default_tablespace = '';

SET default_table_access_method = heap;

--
-- Name: __EFMigrationsHistory; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public."__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL
);


--
-- Name: account_link_events; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.account_link_events (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    account_id bigint NOT NULL,
    actor_user_id bigint NOT NULL,
    action character varying(12) NOT NULL,
    platform character varying(10) NOT NULL,
    details jsonb DEFAULT '{}'::jsonb NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT account_link_events_action_check CHECK (((action)::text = ANY ((ARRAY['connect'::character varying, 'disconnect'::character varying])::text[]))),
    CONSTRAINT account_link_events_platform_check CHECK (((platform)::text = ANY ((ARRAY['twitch'::character varying, 'kick'::character varying, 'discord'::character varying])::text[])))
);


--
-- Name: account_link_events_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.account_link_events_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: account_link_events_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.account_link_events_id_seq OWNED BY public.account_link_events.id;


--
-- Name: accounts; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.accounts (
    id bigint NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: accounts_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.accounts_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: accounts_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.accounts_id_seq OWNED BY public.accounts.id;


--
-- Name: addon_prices; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.addon_prices (
    capability_key character varying(80) NOT NULL,
    period_months smallint NOT NULL,
    price_usd numeric(10,2) NOT NULL,
    active boolean DEFAULT true NOT NULL,
    CONSTRAINT addon_prices_period_months_check CHECK ((period_months = ANY (ARRAY[1, 3, 6, 9, 12]))),
    CONSTRAINT addon_prices_price_usd_check CHECK ((price_usd >= (0)::numeric))
);


--
-- Name: admin_mod_actions; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.admin_mod_actions (
    id bigint NOT NULL,
    channel_user_id bigint NOT NULL,
    channel_login character varying(100) NOT NULL,
    target character varying(20) NOT NULL,
    target_login character varying(100) NOT NULL,
    action character varying(10) NOT NULL,
    success boolean NOT NULL,
    error character varying(500),
    admin_user_id bigint NOT NULL,
    admin_login character varying(100) NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: admin_mod_actions_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.admin_mod_actions_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: admin_mod_actions_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.admin_mod_actions_id_seq OWNED BY public.admin_mod_actions.id;


--
-- Name: ai_usage_logs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.ai_usage_logs (
    id bigint NOT NULL,
    module character varying(40) NOT NULL,
    provider character varying(20) NOT NULL,
    model character varying(120) NOT NULL,
    user_id bigint DEFAULT 0 NOT NULL,
    channel_name character varying(100),
    prompt_tokens integer DEFAULT 0 NOT NULL,
    completion_tokens integer DEFAULT 0 NOT NULL,
    estimated_cost_usd numeric(12,6) DEFAULT 0 NOT NULL,
    response_time_ms integer DEFAULT 0 NOT NULL,
    success boolean DEFAULT true NOT NULL,
    error_message character varying(300),
    used_at timestamp with time zone DEFAULT now() NOT NULL,
    credits_charged bigint,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: ai_usage_logs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.ai_usage_logs_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: ai_usage_logs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.ai_usage_logs_id_seq OWNED BY public.ai_usage_logs.id;


--
-- Name: banned_words; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.banned_words (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    channel_name character varying(100) NOT NULL,
    word character varying(500) NOT NULL,
    severity character varying(20) DEFAULT 'leve'::character varying NOT NULL,
    detections integer DEFAULT 0 NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_severity CHECK (((severity)::text = ANY (ARRAY[('leve'::character varying)::text, ('medio'::character varying)::text, ('severo'::character varying)::text])))
);


--
-- Name: banned_words_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.banned_words_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: banned_words_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.banned_words_id_seq OWNED BY public.banned_words.id;


--
-- Name: billing_profiles; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.billing_profiles (
    id integer NOT NULL,
    user_id bigint NOT NULL,
    country character varying(2) DEFAULT 'PE'::character varying NOT NULL,
    doc_type character varying(30) NOT NULL,
    doc_number character varying(20) NOT NULL,
    legal_name character varying(200) NOT NULL,
    address character varying(300),
    email character varying(255),
    name_source character varying(10) DEFAULT 'manual'::character varying NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_billing_country CHECK (((country)::text ~ '^[A-Z]{2}$'::text)),
    CONSTRAINT chk_billing_docnumber CHECK ((length(TRIM(BOTH FROM doc_number)) > 0)),
    CONSTRAINT chk_billing_name CHECK ((length(TRIM(BOTH FROM legal_name)) > 0)),
    CONSTRAINT chk_billing_source CHECK (((name_source)::text = ANY ((ARRAY['manual'::character varying, 'sunat'::character varying])::text[])))
);


--
-- Name: billing_profiles_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.billing_profiles_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: billing_profiles_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.billing_profiles_id_seq OWNED BY public.billing_profiles.id;


--
-- Name: bot_catalog; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.bot_catalog (
    id bigint NOT NULL,
    platform character varying(10) DEFAULT 'twitch'::character varying NOT NULL,
    username character varying(100) NOT NULL,
    display_name character varying(100) NOT NULL,
    category character varying(20) NOT NULL,
    notes character varying(300),
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    CONSTRAINT chk_bot_catalog_category CHECK (((category)::text = ANY ((ARRAY['competencia'::character varying, 'moderacion'::character varying, 'musica'::character varying, 'alertas'::character varying, 'utilidad'::character varying, 'propio'::character varying])::text[]))),
    CONSTRAINT chk_bot_catalog_platform CHECK (((platform)::text = ANY ((ARRAY['twitch'::character varying, 'kick'::character varying, 'youtube'::character varying])::text[])))
);


--
-- Name: bot_catalog_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.bot_catalog_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: bot_catalog_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.bot_catalog_id_seq OWNED BY public.bot_catalog.id;


--
-- Name: bot_tokens; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.bot_tokens (
    "Id" integer NOT NULL,
    bot_username character varying(100) NOT NULL,
    bot_twitch_id character varying(50),
    access_token character varying(500) NOT NULL,
    refresh_token character varying(500),
    chat_token character varying(500) NOT NULL,
    token_expiration timestamp with time zone,
    created_at timestamp with time zone NOT NULL,
    updated_at timestamp with time zone NOT NULL,
    is_active boolean NOT NULL,
    tenant_id bigint DEFAULT 1 NOT NULL
);


--
-- Name: bot_tokens_Id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

ALTER TABLE public.bot_tokens ALTER COLUMN "Id" ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public."bot_tokens_Id_seq"
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);


--
-- Name: brand_assets; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.brand_assets (
    id bigint NOT NULL,
    name character varying(120) DEFAULT ''::character varying NOT NULL,
    file_name character varying(200) NOT NULL,
    url character varying(500) NOT NULL,
    width integer DEFAULT 0 NOT NULL,
    height integer DEFAULT 0 NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL
);


--
-- Name: brand_assets_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.brand_assets_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: brand_assets_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.brand_assets_id_seq OWNED BY public.brand_assets.id;


--
-- Name: brand_slots; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.brand_slots (
    slot_key character varying(60) NOT NULL,
    config jsonb DEFAULT '{}'::jsonb NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL
);


--
-- Name: capabilities; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.capabilities (
    key character varying(80) NOT NULL,
    kind character varying(8) NOT NULL,
    unit character varying(24),
    group_key character varying(40) DEFAULT 'general'::character varying NOT NULL,
    default_value numeric,
    meter character varying(8) DEFAULT 'none'::character varying NOT NULL,
    period character varying(8),
    description text DEFAULT ''::text NOT NULL,
    active boolean DEFAULT true NOT NULL,
    sort integer DEFAULT 0 NOT NULL,
    CONSTRAINT capabilities_kind_check CHECK (((kind)::text = ANY ((ARRAY['flag'::character varying, 'quota'::character varying, 'limit'::character varying])::text[]))),
    CONSTRAINT capabilities_meter_check CHECK (((meter)::text = ANY ((ARRAY['gauge'::character varying, 'counter'::character varying, 'none'::character varying])::text[]))),
    CONSTRAINT capabilities_period_check CHECK (((period)::text = ANY ((ARRAY['day'::character varying, 'month'::character varying])::text[])))
);


--
-- Name: card_event_banners; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.card_event_banners (
    id integer NOT NULL,
    event_id character varying(50) NOT NULL,
    starts_at timestamp without time zone NOT NULL,
    ends_at timestamp without time zone NOT NULL,
    active boolean DEFAULT true NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    CONSTRAINT chk_ceb_dates CHECK ((ends_at > starts_at))
);


--
-- Name: card_event_banners_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.card_event_banners_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: card_event_banners_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.card_event_banners_id_seq OWNED BY public.card_event_banners.id;


--
-- Name: card_level_art; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.card_level_art (
    id bigint NOT NULL,
    card_id uuid NOT NULL,
    level smallint NOT NULL,
    image_path text,
    status character varying(20) DEFAULT 'pending'::character varying NOT NULL,
    requested_at timestamp without time zone DEFAULT now() NOT NULL,
    completed_at timestamp without time zone,
    CONSTRAINT chk_cla_level CHECK (((level >= 1) AND (level <= 10))),
    CONSTRAINT chk_cla_status CHECK (((status)::text = ANY ((ARRAY['pending'::character varying, 'generating'::character varying, 'done'::character varying])::text[])))
);


--
-- Name: card_level_art_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.card_level_art_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: card_level_art_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.card_level_art_id_seq OWNED BY public.card_level_art.id;


--
-- Name: card_sobre_tiers; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.card_sobre_tiers (
    id integer NOT NULL,
    name character varying(50) NOT NULL,
    card_count smallint NOT NULL,
    price_coins integer NOT NULL,
    guaranteed_floor_rarity character varying(10) NOT NULL,
    active boolean DEFAULT true NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    free_cooldown_hours integer,
    CONSTRAINT chk_cst_card_count CHECK ((card_count > 0)),
    CONSTRAINT chk_cst_floor CHECK (((guaranteed_floor_rarity)::text = ANY ((ARRAY['N'::character varying, 'R'::character varying, 'SR'::character varying, 'SSR'::character varying, 'UR'::character varying, 'LR'::character varying, 'MR'::character varying])::text[]))),
    CONSTRAINT chk_cst_free_cooldown CHECK (((free_cooldown_hours IS NULL) OR (free_cooldown_hours > 0))),
    CONSTRAINT chk_cst_price CHECK ((price_coins > 0))
);


--
-- Name: card_sobre_tiers_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.card_sobre_tiers_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: card_sobre_tiers_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.card_sobre_tiers_id_seq OWNED BY public.card_sobre_tiers.id;


--
-- Name: cards; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.cards (
    id uuid DEFAULT gen_random_uuid() NOT NULL,
    name text NOT NULL,
    rarity text NOT NULL,
    element text NOT NULL,
    class text NOT NULL,
    story text,
    personality text,
    hp integer,
    atk integer,
    def integer,
    spd integer,
    abilities jsonb,
    tags text[],
    image_path text,
    seed bigint,
    prompt text,
    negative_prompt text,
    lora_used text,
    event_id text,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    combo_hash text,
    gender text DEFAULT 'female'::text NOT NULL,
    animated boolean DEFAULT false NOT NULL
);


--
-- Name: categories; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.categories (
    "Id" bigint NOT NULL,
    name character varying(255) NOT NULL,
    priority integer DEFAULT 0 NOT NULL,
    created_at timestamp with time zone NOT NULL,
    updated_at timestamp with time zone NOT NULL
);


--
-- Name: categories_Id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

ALTER TABLE public.categories ALTER COLUMN "Id" ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public."categories_Id_seq"
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);


--
-- Name: channel_bot_entries; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.channel_bot_entries (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    platform character varying(10) DEFAULT 'twitch'::character varying NOT NULL,
    username character varying(100) NOT NULL,
    display_name character varying(100),
    category character varying(20),
    is_custom boolean DEFAULT false NOT NULL,
    enabled boolean DEFAULT true NOT NULL,
    hide_overlay boolean,
    skip_counting boolean,
    skip_commands boolean,
    skip_moderation boolean,
    skip_speech boolean,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_channel_bot_category CHECK (((category IS NULL) OR ((category)::text = ANY ((ARRAY['competencia'::character varying, 'moderacion'::character varying, 'musica'::character varying, 'alertas'::character varying, 'utilidad'::character varying, 'propio'::character varying])::text[])))),
    CONSTRAINT chk_channel_bot_platform CHECK (((platform)::text = ANY ((ARRAY['twitch'::character varying, 'kick'::character varying, 'youtube'::character varying])::text[])))
);


--
-- Name: channel_bot_entries_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.channel_bot_entries_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: channel_bot_entries_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.channel_bot_entries_id_seq OWNED BY public.channel_bot_entries.id;


--
-- Name: channel_emote_reports; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.channel_emote_reports (
    id bigint NOT NULL,
    emote_id bigint NOT NULL,
    reporter_user_id bigint NOT NULL,
    reason character varying(300),
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: channel_emote_reports_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.channel_emote_reports_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: channel_emote_reports_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.channel_emote_reports_id_seq OWNED BY public.channel_emote_reports.id;


--
-- Name: channel_emote_settings; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.channel_emote_settings (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    upload_mode character varying(10) DEFAULT 'staff'::character varying NOT NULL,
    max_pending_per_user integer DEFAULT 5 NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_channel_emote_mode CHECK (((upload_mode)::text = ANY ((ARRAY['owner'::character varying, 'staff'::character varying, 'approval'::character varying, 'list'::character varying])::text[]))),
    CONSTRAINT chk_channel_emote_pending CHECK (((max_pending_per_user >= 1) AND (max_pending_per_user <= 50)))
);


--
-- Name: channel_emote_settings_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.channel_emote_settings_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: channel_emote_settings_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.channel_emote_settings_id_seq OWNED BY public.channel_emote_settings.id;


--
-- Name: channel_emote_uploaders; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.channel_emote_uploaders (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    platform character varying(10) DEFAULT 'twitch'::character varying NOT NULL,
    login character varying(100) NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_channel_emote_uploader_platform CHECK (((platform)::text = ANY ((ARRAY['twitch'::character varying, 'kick'::character varying])::text[])))
);


--
-- Name: channel_emote_uploaders_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.channel_emote_uploaders_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: channel_emote_uploaders_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.channel_emote_uploaders_id_seq OWNED BY public.channel_emote_uploaders.id;


--
-- Name: channel_emotes; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.channel_emotes (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    name character varying(25) NOT NULL,
    file_key character varying(32) NOT NULL,
    animated boolean DEFAULT false NOT NULL,
    zero_width boolean DEFAULT false NOT NULL,
    width integer NOT NULL,
    height integer NOT NULL,
    bytes integer NOT NULL,
    status character varying(10) DEFAULT 'pending'::character varying NOT NULL,
    uploaded_by bigint NOT NULL,
    uploaded_by_name character varying(100) NOT NULL,
    reviewed_by_name character varying(100),
    reviewed_at timestamp without time zone,
    reason character varying(300),
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_channel_emote_status CHECK (((status)::text = ANY ((ARRAY['pending'::character varying, 'approved'::character varying, 'hidden'::character varying, 'rejected'::character varying, 'removed'::character varying])::text[])))
);


--
-- Name: channel_emotes_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.channel_emotes_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: channel_emotes_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.channel_emotes_id_seq OWNED BY public.channel_emotes.id;


--
-- Name: channel_followers; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.channel_followers (
    id bigint NOT NULL,
    broadcaster_id character varying(50) NOT NULL,
    broadcaster_name character varying(100) NOT NULL,
    user_id character varying(50) NOT NULL,
    user_name character varying(150) NOT NULL,
    user_login character varying(100) NOT NULL,
    followed_at timestamp without time zone NOT NULL,
    account_created_at timestamp without time zone,
    is_following integer DEFAULT 0 NOT NULL,
    unfollowed_at timestamp without time zone,
    is_blocked integer DEFAULT 0 NOT NULL,
    was_blocked integer DEFAULT 0 NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    platform character varying(10) DEFAULT 'twitch'::character varying NOT NULL
);


--
-- Name: channel_followers_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.channel_followers_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: channel_followers_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.channel_followers_id_seq OWNED BY public.channel_followers.id;


--
-- Name: channels; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.channels (
    id bigint NOT NULL,
    tenant_id bigint NOT NULL,
    platform character varying(12) NOT NULL,
    external_id character varying(64) NOT NULL,
    user_id bigint NOT NULL,
    login character varying(100) NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT channels_platform_check CHECK (((platform)::text = ANY ((ARRAY['twitch'::character varying, 'kick'::character varying, 'discord'::character varying, 'youtube'::character varying, 'tiktok'::character varying])::text[])))
);


--
-- Name: channels_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.channels_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: channels_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.channels_id_seq OWNED BY public.channels.id;


--
-- Name: chat_messages; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.chat_messages (
    "Id" bigint NOT NULL,
    channel character varying(100) NOT NULL,
    username character varying(100) NOT NULL,
    user_id character varying(50) NOT NULL,
    message text NOT NULL,
    "timestamp" timestamp with time zone NOT NULL,
    created_at timestamp with time zone NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: chat_messages_Id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

ALTER TABLE public.chat_messages ALTER COLUMN "Id" ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public."chat_messages_Id_seq"
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);


--
-- Name: chat_overlay_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.chat_overlay_configs (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    config jsonb DEFAULT '{}'::jsonb NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: chat_overlay_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.chat_overlay_configs_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: chat_overlay_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.chat_overlay_configs_id_seq OWNED BY public.chat_overlay_configs.id;


--
-- Name: clip_command_blocks; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.clip_command_blocks (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    twitch_user_id character varying(50) NOT NULL,
    twitch_login character varying(100) NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: clip_command_blocks_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.clip_command_blocks_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: clip_command_blocks_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.clip_command_blocks_id_seq OWNED BY public.clip_command_blocks.id;


--
-- Name: clip_command_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.clip_command_configs (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    channel_name character varying(100) NOT NULL,
    enabled boolean DEFAULT false NOT NULL,
    min_role character varying(20) DEFAULT 'everyone'::character varying NOT NULL,
    global_cooldown_seconds integer DEFAULT 30 NOT NULL,
    user_cooldown_seconds integer DEFAULT 120 NOT NULL,
    staff_skip_user_cooldown boolean DEFAULT true NOT NULL,
    max_per_user_per_stream integer,
    default_duration numeric(4,1) DEFAULT 30 NOT NULL,
    min_duration numeric(4,1) DEFAULT 5 NOT NULL,
    max_duration numeric(4,1) DEFAULT 60 NOT NULL,
    allow_viewer_duration boolean DEFAULT true NOT NULL,
    allow_title boolean DEFAULT true NOT NULL,
    max_title_length integer DEFAULT 100 NOT NULL,
    aliases character varying(300) DEFAULT ''::character varying NOT NULL,
    unsupported_platform_mode character varying(10) DEFAULT 'message'::character varying NOT NULL,
    download_enabled boolean DEFAULT false NOT NULL,
    download_monthly_cap integer,
    history_retention_days integer DEFAULT 90,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    language character varying(2) DEFAULT 'es'::character varying NOT NULL,
    messages jsonb DEFAULT '{}'::jsonb NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_clip_cmd_caps CHECK ((((max_per_user_per_stream IS NULL) OR (max_per_user_per_stream > 0)) AND ((download_monthly_cap IS NULL) OR (download_monthly_cap > 0)) AND ((history_retention_days IS NULL) OR (history_retention_days > 0)))),
    CONSTRAINT chk_clip_cmd_cooldowns CHECK (((global_cooldown_seconds >= 0) AND (user_cooldown_seconds >= 0))),
    CONSTRAINT chk_clip_cmd_durations CHECK (((min_duration >= (5)::numeric) AND (max_duration <= (60)::numeric) AND (min_duration <= max_duration) AND ((default_duration >= min_duration) AND (default_duration <= max_duration)))),
    CONSTRAINT chk_clip_cmd_language CHECK (((language)::text = ANY ((ARRAY['es'::character varying, 'en'::character varying])::text[]))),
    CONSTRAINT chk_clip_cmd_min_role CHECK (((min_role)::text = ANY ((ARRAY['everyone'::character varying, 'follower'::character varying, 'subscriber'::character varying, 'vip'::character varying, 'moderator'::character varying, 'lead_moderator'::character varying, 'broadcaster'::character varying])::text[]))),
    CONSTRAINT chk_clip_cmd_title_length CHECK (((max_title_length >= 1) AND (max_title_length <= 100))),
    CONSTRAINT chk_clip_cmd_unsupported CHECK (((unsupported_platform_mode)::text = ANY ((ARRAY['message'::character varying, 'silent'::character varying])::text[])))
);


--
-- Name: clip_command_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.clip_command_configs_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: clip_command_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.clip_command_configs_id_seq OWNED BY public.clip_command_configs.id;


--
-- Name: clip_command_history; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.clip_command_history (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    channel_name character varying(100) NOT NULL,
    status character varying(10) NOT NULL,
    clip_id character varying(150),
    clip_url character varying(300),
    error_code character varying(40),
    title character varying(200),
    duration_seconds numeric(4,1),
    requested_by_id character varying(50) NOT NULL,
    requested_by_login character varying(100) NOT NULL,
    requested_by_role character varying(20) DEFAULT 'everyone'::character varying NOT NULL,
    downloaded boolean DEFAULT false NOT NULL,
    local_path character varying(500),
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_clip_cmd_history_status CHECK (((status)::text = ANY ((ARRAY['created'::character varying, 'failed'::character varying])::text[])))
);


--
-- Name: clip_command_history_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.clip_command_history_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: clip_command_history_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.clip_command_history_id_seq OWNED BY public.clip_command_history.id;


--
-- Name: coin_discount_codes; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.coin_discount_codes (
    id bigint NOT NULL,
    code text NOT NULL,
    discount_type text NOT NULL,
    discount_value numeric(10,2) NOT NULL,
    assigned_user_id bigint,
    max_uses integer,
    current_uses integer DEFAULT 0 NOT NULL,
    max_uses_per_user integer DEFAULT 1 NOT NULL,
    min_purchase_usd numeric(10,2) DEFAULT 0 NOT NULL,
    applicable_package_id bigint,
    combinable_with_first_purchase boolean DEFAULT true NOT NULL,
    starts_at timestamp without time zone,
    expires_at timestamp without time zone,
    enabled boolean DEFAULT true NOT NULL,
    created_by bigint,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    CONSTRAINT chk_discount_type CHECK ((discount_type = ANY (ARRAY['percentage'::text, 'fixed_amount'::text, 'bonus_coins'::text])))
);


--
-- Name: coin_discount_codes_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.coin_discount_codes_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: coin_discount_codes_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.coin_discount_codes_id_seq OWNED BY public.coin_discount_codes.id;


--
-- Name: coin_discount_uses; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.coin_discount_uses (
    id bigint NOT NULL,
    code_id bigint NOT NULL,
    user_id bigint NOT NULL,
    purchase_id bigint,
    discount_applied numeric(10,2) DEFAULT 0 NOT NULL,
    used_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: coin_discount_uses_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.coin_discount_uses_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: coin_discount_uses_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.coin_discount_uses_id_seq OWNED BY public.coin_discount_uses.id;


--
-- Name: coin_flags; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.coin_flags (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    flag_type text NOT NULL,
    flag_reason text NOT NULL,
    flag_details jsonb,
    status text DEFAULT 'pending'::text NOT NULL,
    resolved_by bigint,
    resolved_at timestamp without time zone,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_flag_status CHECK ((status = ANY (ARRAY['pending'::text, 'resolved_ok'::text, 'resolved_banned'::text]))),
    CONSTRAINT chk_flag_type CHECK ((flag_type = ANY (ARRAY['rapid_transfers'::text, 'high_balance_transfer_new_account'::text, 'coupon_then_transfer'::text, 'multi_account_ip'::text])))
);


--
-- Name: coin_flags_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.coin_flags_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: coin_flags_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.coin_flags_id_seq OWNED BY public.coin_flags.id;


--
-- Name: coin_packages; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.coin_packages (
    id bigint NOT NULL,
    name text NOT NULL,
    description text,
    coins integer NOT NULL,
    bonus_coins integer DEFAULT 0 NOT NULL,
    price_usd numeric(10,2) NOT NULL,
    icon text,
    is_offer boolean DEFAULT false NOT NULL,
    offer_starts_at timestamp without time zone,
    offer_expires_at timestamp without time zone,
    first_purchase_only boolean DEFAULT false NOT NULL,
    max_per_transaction integer DEFAULT 1 NOT NULL,
    sort_order integer DEFAULT 0 NOT NULL,
    enabled boolean DEFAULT true NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL
);


--
-- Name: coin_packages_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.coin_packages_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: coin_packages_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.coin_packages_id_seq OWNED BY public.coin_packages.id;


--
-- Name: coin_pending_orders; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.coin_pending_orders (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    package_id bigint,
    paypal_order_id text,
    discount_code_id bigint,
    final_price_usd numeric(10,2) NOT NULL,
    status text DEFAULT 'pending'::text NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    custom_coins integer,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_pending_status CHECK ((status = ANY (ARRAY['pending'::text, 'completed'::text, 'expired'::text])))
);


--
-- Name: coin_pending_orders_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.coin_pending_orders_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: coin_pending_orders_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.coin_pending_orders_id_seq OWNED BY public.coin_pending_orders.id;


--
-- Name: coin_purchases; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.coin_purchases (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    package_id bigint,
    coins_received integer NOT NULL,
    amount_paid_usd numeric(10,2) DEFAULT 0 NOT NULL,
    paypal_order_id text,
    paypal_status text,
    discount_code_id bigint,
    discount_amount numeric(10,2) DEFAULT 0 NOT NULL,
    bonus_coins_from_coupon integer DEFAULT 0 NOT NULL,
    bonus_coupon_scheduled_at timestamp without time zone,
    bonus_coupon_credited_at timestamp without time zone,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    custom_coins integer,
    customer_name text,
    customer_email text,
    customer_country text,
    customer_doc_type text,
    customer_doc_number text,
    prefer_factura boolean DEFAULT false NOT NULL,
    charged_amount numeric(10,2),
    charged_currency text,
    invoice_status text,
    invoice_document_id integer,
    invoice_type text,
    invoice_series text,
    invoice_number integer,
    invoice_error text,
    invoice_attempts integer DEFAULT 0 NOT NULL,
    invoice_last_attempt_at timestamp without time zone,
    is_test boolean DEFAULT false NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: coin_purchases_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.coin_purchases_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: coin_purchases_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.coin_purchases_id_seq OWNED BY public.coin_purchases.id;


--
-- Name: coin_referrals; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.coin_referrals (
    id bigint NOT NULL,
    referrer_user_id bigint NOT NULL,
    referred_user_id bigint NOT NULL,
    referral_code text NOT NULL,
    bonus_given_to_referrer integer DEFAULT 0 NOT NULL,
    bonus_given_to_referred integer DEFAULT 0 NOT NULL,
    status text DEFAULT 'pending'::text NOT NULL,
    completed_at timestamp without time zone,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_referral_status CHECK ((status = ANY (ARRAY['pending'::text, 'completed'::text, 'rejected'::text])))
);


--
-- Name: coin_referrals_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.coin_referrals_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: coin_referrals_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.coin_referrals_id_seq OWNED BY public.coin_referrals.id;


--
-- Name: coin_settings; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.coin_settings (
    id integer NOT NULL,
    currency_name text DEFAULT 'DecaCoins'::text NOT NULL,
    currency_icon text DEFAULT 'coins'::text NOT NULL,
    max_transfer_per_day integer DEFAULT 5000 NOT NULL,
    max_transfers_per_day integer DEFAULT 10 NOT NULL,
    min_transfer_amount integer DEFAULT 10 NOT NULL,
    min_account_age_to_transfer_days integer DEFAULT 7 NOT NULL,
    min_account_age_to_receive_days integer DEFAULT 3 NOT NULL,
    max_referrals_per_user integer,
    referral_bonus_referrer integer DEFAULT 50 NOT NULL,
    referral_bonus_referred integer DEFAULT 50 NOT NULL,
    referral_min_activity_days integer DEFAULT 7 NOT NULL,
    first_purchase_bonus_percent integer DEFAULT 50 NOT NULL,
    enabled boolean DEFAULT true NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL
);


--
-- Name: coin_settings_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.coin_settings_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: coin_settings_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.coin_settings_id_seq OWNED BY public.coin_settings.id;


--
-- Name: coin_transactions; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.coin_transactions (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    amount integer NOT NULL,
    balance_after bigint DEFAULT 0 NOT NULL,
    type text NOT NULL,
    description text,
    related_user_id bigint,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_transaction_type CHECK ((type = ANY (ARRAY['purchase'::text, 'admin_gift'::text, 'admin_remove'::text, 'transfer_in'::text, 'transfer_out'::text, 'marketplace_buy'::text, 'referral_bonus'::text, 'coupon_bonus'::text, 'gacha_purchase'::text, 'tcg_sobre_purchase'::text, 'tcg_upgrade_payment'::text, 'wheel_credits'::text, 'account_merge'::text])))
);


--
-- Name: coin_transactions_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.coin_transactions_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: coin_transactions_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.coin_transactions_id_seq OWNED BY public.coin_transactions.id;


--
-- Name: coin_transfers; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.coin_transfers (
    id bigint NOT NULL,
    from_user_id bigint NOT NULL,
    to_user_id bigint NOT NULL,
    amount integer NOT NULL,
    message text,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: coin_transfers_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.coin_transfers_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: coin_transfers_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.coin_transfers_id_seq OWNED BY public.coin_transfers.id;


--
-- Name: command_counters; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.command_counters (
    id bigint NOT NULL,
    channel_name character varying(100) NOT NULL,
    command_name character varying(100) NOT NULL,
    counter_value integer DEFAULT 0 NOT NULL,
    last_modified_by character varying(100),
    last_modified_at timestamp with time zone NOT NULL,
    created_at timestamp with time zone NOT NULL,
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: command_counters_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

ALTER TABLE public.command_counters ALTER COLUMN id ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public.command_counters_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);


--
-- Name: command_settings; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.command_settings (
    "Id" bigint NOT NULL,
    user_id bigint NOT NULL,
    command_name character varying(100) NOT NULL,
    is_enabled boolean DEFAULT true NOT NULL,
    created_at timestamp with time zone NOT NULL,
    updated_at timestamp with time zone NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: command_settings_Id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

ALTER TABLE public.command_settings ALTER COLUMN "Id" ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public."command_settings_Id_seq"
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);


--
-- Name: command_uses; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.command_uses (
    id bigint NOT NULL,
    channel_name character varying(100) NOT NULL,
    command_name character varying(100) NOT NULL,
    use_count integer DEFAULT 0 NOT NULL,
    last_used_at timestamp with time zone NOT NULL,
    created_at timestamp with time zone NOT NULL,
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: command_uses_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

ALTER TABLE public.command_uses ALTER COLUMN id ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public.command_uses_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);


--
-- Name: credential_access_log; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.credential_access_log (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    provider character varying(40) NOT NULL,
    kind character varying(40),
    action character varying(16) NOT NULL,
    actor character varying(100),
    purpose character varying(100),
    at timestamp with time zone DEFAULT now() NOT NULL
);


--
-- Name: credential_access_log_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.credential_access_log_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: credential_access_log_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.credential_access_log_id_seq OWNED BY public.credential_access_log.id;


--
-- Name: credit_packages; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.credit_packages (
    id bigint NOT NULL,
    name text NOT NULL,
    description text,
    credits bigint NOT NULL,
    bonus_credits bigint DEFAULT 0 NOT NULL,
    price_usd numeric(10,2) NOT NULL,
    sort_order integer DEFAULT 0 NOT NULL,
    enabled boolean DEFAULT true NOT NULL,
    highlight boolean DEFAULT false NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL
);


--
-- Name: credit_packages_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.credit_packages_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: credit_packages_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.credit_packages_id_seq OWNED BY public.credit_packages.id;


--
-- Name: credit_purchases; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.credit_purchases (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    package_id bigint,
    credits_received integer NOT NULL,
    amount_paid_usd numeric(10,2) NOT NULL,
    charge_id text,
    charge_status text,
    charged_amount numeric(10,2),
    charged_currency text,
    customer_name text,
    customer_email text,
    customer_country text,
    customer_doc_type text,
    customer_doc_number text,
    prefer_factura boolean DEFAULT false NOT NULL,
    is_test boolean DEFAULT false NOT NULL,
    invoice_status text,
    invoice_document_id integer,
    invoice_type text,
    invoice_series text,
    invoice_number integer,
    invoice_error text,
    invoice_attempts integer DEFAULT 0 NOT NULL,
    invoice_last_attempt_at timestamp without time zone,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: credit_purchases_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.credit_purchases_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: credit_purchases_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.credit_purchases_id_seq OWNED BY public.credit_purchases.id;


--
-- Name: credit_rates; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.credit_rates (
    engine text NOT NULL,
    label text NOT NULL,
    unit text DEFAULT 'char'::text NOT NULL,
    credits_per_unit numeric(14,4) NOT NULL,
    provider_usd_per_unit numeric(16,10) DEFAULT 0 NOT NULL,
    enabled boolean DEFAULT true NOT NULL,
    notes text,
    updated_at timestamp with time zone DEFAULT now() NOT NULL
);


--
-- Name: custom_commands; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.custom_commands (
    "Id" integer NOT NULL,
    channel_name character varying(100) NOT NULL,
    command_name character varying(100) NOT NULL,
    response text NOT NULL,
    restriction character varying(50) DEFAULT 'all'::character varying NOT NULL,
    is_active boolean DEFAULT true NOT NULL,
    created_by character varying(100) NOT NULL,
    created_at timestamp with time zone NOT NULL,
    updated_at timestamp with time zone NOT NULL,
    is_scripted boolean DEFAULT false NOT NULL,
    script_content text,
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: custom_commands_Id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

ALTER TABLE public.custom_commands ALTER COLUMN "Id" ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public."custom_commands_Id_seq"
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);


--
-- Name: decatron_ai_channel_config; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.decatron_ai_channel_config (
    id bigint NOT NULL,
    channel_name character varying(100) NOT NULL,
    permission_level character varying(50) DEFAULT 'everyone'::character varying NOT NULL,
    whitelist_enabled boolean DEFAULT false NOT NULL,
    whitelist_users text DEFAULT '[]'::text,
    blacklist_users text DEFAULT '[]'::text,
    channel_cooldown_seconds integer DEFAULT 300 NOT NULL,
    user_cooldown_seconds integer,
    custom_prefix character varying(100) DEFAULT NULL::character varying,
    custom_system_prompt text,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: decatron_ai_channel_config_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.decatron_ai_channel_config_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: decatron_ai_channel_config_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.decatron_ai_channel_config_id_seq OWNED BY public.decatron_ai_channel_config.id;


--
-- Name: decatron_ai_channel_permissions; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.decatron_ai_channel_permissions (
    id bigint NOT NULL,
    channel_name character varying(100) NOT NULL,
    enabled boolean DEFAULT true NOT NULL,
    can_configure boolean DEFAULT false NOT NULL,
    notes text,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: decatron_ai_channel_permissions_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.decatron_ai_channel_permissions_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: decatron_ai_channel_permissions_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.decatron_ai_channel_permissions_id_seq OWNED BY public.decatron_ai_channel_permissions.id;


--
-- Name: decatron_ai_global_config; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.decatron_ai_global_config (
    id bigint NOT NULL,
    enabled boolean DEFAULT false NOT NULL,
    model character varying(100) DEFAULT 'gemini-2.0-flash-lite'::character varying NOT NULL,
    max_tokens integer DEFAULT 60 NOT NULL,
    system_prompt text DEFAULT 'Eres Decatron IA, un asistente de chat desarrollado por AnthonyDeca. Responde de forma breve, amigable y útil. Máximo 2-3 oraciones.'::text NOT NULL,
    response_prefix character varying(100) DEFAULT '🤖 Decatron IA:'::character varying NOT NULL,
    global_cooldown_seconds integer DEFAULT 30 NOT NULL,
    min_channel_cooldown_seconds integer DEFAULT 120 NOT NULL,
    default_channel_cooldown_seconds integer DEFAULT 300 NOT NULL,
    max_prompt_length integer DEFAULT 200 NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    ai_provider character varying(50) DEFAULT 'gemini'::character varying,
    fallback_enabled boolean DEFAULT false,
    openrouter_model character varying(100) DEFAULT 'x-ai/grok-4.1-fast:free'::character varying,
    translation_model character varying(120) DEFAULT 'qwen/qwen3.8-flash'::character varying NOT NULL,
    coach_model character varying(120) DEFAULT 'qwen/qwen3.8-flash'::character varying NOT NULL,
    discord_design_model character varying(120) DEFAULT 'deepseek/deepseek-v4.1-flash'::character varying NOT NULL,
    model_prices_json text DEFAULT '{"qwen/qwen3.8-flash":{"in":0.15,"out":0.47},"deepseek/deepseek-v4.1-flash":{"in":0.30,"out":1.20},"x-ai/grok-4.1-fast:free":{"in":0,"out":0},"gemini-3.5-flash-lite":{"in":0.30,"out":2.50},"gemini-2.5-flash-lite":{"in":0.10,"out":0.40}}'::text NOT NULL,
    fallback_models character varying(400) DEFAULT 'openai/gpt-6-luna,deepseek/deepseek-v4.1-flash'::character varying NOT NULL
);


--
-- Name: decatron_ai_global_config_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.decatron_ai_global_config_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: decatron_ai_global_config_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.decatron_ai_global_config_id_seq OWNED BY public.decatron_ai_global_config.id;


--
-- Name: decatron_ai_usage; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.decatron_ai_usage (
    id bigint NOT NULL,
    channel_name character varying(100) NOT NULL,
    username character varying(100) NOT NULL,
    prompt text NOT NULL,
    response text,
    tokens_used integer DEFAULT 0,
    response_time_ms integer DEFAULT 0,
    success boolean DEFAULT true NOT NULL,
    error_message text,
    used_at timestamp without time zone DEFAULT now() NOT NULL,
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: decatron_ai_usage_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.decatron_ai_usage_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: decatron_ai_usage_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.decatron_ai_usage_id_seq OWNED BY public.decatron_ai_usage.id;


--
-- Name: decatron_chat_config; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.decatron_chat_config (
    id bigint NOT NULL,
    enabled boolean DEFAULT false NOT NULL,
    ai_provider character varying(50) DEFAULT 'gemini'::character varying NOT NULL,
    fallback_enabled boolean DEFAULT false NOT NULL,
    model character varying(100) DEFAULT 'gemini-2.0-flash-exp'::character varying NOT NULL,
    openrouter_model character varying(100) DEFAULT 'x-ai/grok-4.1-fast:free'::character varying,
    max_tokens integer DEFAULT 2000 NOT NULL,
    system_prompt text DEFAULT 'Eres Decatron IA, un asistente de programación avanzado creado por AnthonyDeca. Puedes generar código en cualquier lenguaje, explicar conceptos técnicos, depurar errores, ayudar con arquitectura de software, y mantener conversaciones técnicas extensas. Usa bloques de código markdown con ```lenguaje cuando generes código. Sé claro, preciso y profesional.'::text NOT NULL,
    max_conversations_per_user integer DEFAULT 50 NOT NULL,
    max_messages_per_conversation integer DEFAULT 100 NOT NULL,
    context_messages integer DEFAULT 10 NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL
);


--
-- Name: decatron_chat_config_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.decatron_chat_config_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: decatron_chat_config_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.decatron_chat_config_id_seq OWNED BY public.decatron_chat_config.id;


--
-- Name: decatron_chat_conversations; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.decatron_chat_conversations (
    id uuid DEFAULT gen_random_uuid() NOT NULL,
    user_id bigint NOT NULL,
    channel_owner_id bigint NOT NULL,
    title character varying(200) DEFAULT 'Nueva conversación'::character varying NOT NULL,
    message_count integer DEFAULT 0 NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: decatron_chat_messages; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.decatron_chat_messages (
    id bigint NOT NULL,
    conversation_id uuid NOT NULL,
    user_id bigint NOT NULL,
    role character varying(20) NOT NULL,
    content text NOT NULL,
    tokens_used integer DEFAULT 0 NOT NULL,
    response_time_ms integer DEFAULT 0 NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT decatron_chat_messages_role_check CHECK (((role)::text = ANY (ARRAY[('user'::character varying)::text, ('assistant'::character varying)::text])))
);


--
-- Name: decatron_chat_messages_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.decatron_chat_messages_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: decatron_chat_messages_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.decatron_chat_messages_id_seq OWNED BY public.decatron_chat_messages.id;


--
-- Name: decatron_chat_permissions; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.decatron_chat_permissions (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    channel_owner_id bigint NOT NULL,
    can_view boolean DEFAULT true NOT NULL,
    can_chat boolean DEFAULT false NOT NULL,
    granted_by bigint NOT NULL,
    notes text,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: decatron_chat_permissions_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.decatron_chat_permissions_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: decatron_chat_permissions_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.decatron_chat_permissions_id_seq OWNED BY public.decatron_chat_permissions.id;


--
-- Name: design_versions; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.design_versions (
    id bigint NOT NULL,
    status character varying(12) NOT NULL,
    values_json jsonb DEFAULT '{}'::jsonb NOT NULL,
    note character varying(200) DEFAULT ''::character varying NOT NULL,
    author_login character varying(100) DEFAULT ''::character varying NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    published_at timestamp with time zone,
    CONSTRAINT design_versions_status_check CHECK (((status)::text = ANY ((ARRAY['draft'::character varying, 'published'::character varying, 'archived'::character varying])::text[])))
);


--
-- Name: design_versions_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.design_versions_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: design_versions_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.design_versions_id_seq OWNED BY public.design_versions.id;


--
-- Name: desktop_devices; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.desktop_devices (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    name character varying(80) DEFAULT ''::character varying NOT NULL,
    token_hash character varying(64) NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    last_seen_at timestamp with time zone,
    revoked_at timestamp with time zone,
    app_version character varying(30),
    platform character varying(20),
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: discord_alert_messages; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.discord_alert_messages (
    id bigint NOT NULL,
    alert_id bigint NOT NULL,
    guild_id character varying(50) NOT NULL,
    channel_id character varying(50) NOT NULL,
    message_id character varying(50) NOT NULL,
    channel_name character varying(100) NOT NULL,
    broadcaster_user_id character varying(50) NOT NULL,
    peak_viewers integer DEFAULT 0 NOT NULL,
    total_viewer_samples integer DEFAULT 0 NOT NULL,
    total_viewers_sum bigint DEFAULT 0 NOT NULL,
    last_game character varying(200),
    stream_started_at timestamp without time zone,
    sent_at timestamp without time zone DEFAULT now() NOT NULL,
    last_updated_at timestamp without time zone,
    is_active boolean DEFAULT true NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: discord_alert_messages_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.discord_alert_messages_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: discord_alert_messages_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.discord_alert_messages_id_seq OWNED BY public.discord_alert_messages.id;


--
-- Name: discord_design_templates; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.discord_design_templates (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    user_id bigint NOT NULL,
    name character varying(60) NOT NULL,
    description character varying(300),
    design text NOT NULL,
    categories integer DEFAULT 0 NOT NULL,
    channels integer DEFAULT 0 NOT NULL,
    roles integer DEFAULT 0 NOT NULL,
    link_code character varying(32),
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL
);


--
-- Name: discord_design_templates_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.discord_design_templates_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: discord_design_templates_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.discord_design_templates_id_seq OWNED BY public.discord_design_templates.id;


--
-- Name: discord_guild_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.discord_guild_configs (
    id bigint NOT NULL,
    guild_id character varying(50) NOT NULL,
    guild_name character varying(200) DEFAULT ''::character varying NOT NULL,
    guild_icon character varying(500),
    channel_name character varying(100) NOT NULL,
    twitch_user_id character varying(50) NOT NULL,
    live_alert_channel_id character varying(50),
    live_alerts_enabled boolean DEFAULT false NOT NULL,
    is_active boolean DEFAULT true NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    is_default boolean DEFAULT false NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: discord_guild_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.discord_guild_configs_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: discord_guild_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.discord_guild_configs_id_seq OWNED BY public.discord_guild_configs.id;


--
-- Name: discord_live_alerts; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.discord_live_alerts (
    id bigint NOT NULL,
    guild_config_id bigint NOT NULL,
    guild_id character varying(50) NOT NULL,
    channel_name character varying(100) NOT NULL,
    discord_channel_id character varying(50) NOT NULL,
    discord_channel_name character varying(200) DEFAULT ''::character varying NOT NULL,
    custom_message text,
    mention_everyone boolean DEFAULT true NOT NULL,
    enabled boolean DEFAULT true NOT NULL,
    is_own_channel boolean DEFAULT false NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    thumbnail_mode character varying(20) DEFAULT 'live'::character varying NOT NULL,
    static_thumbnail_url text,
    embed_color character varying(10) DEFAULT '#ff0000'::character varying,
    footer_text character varying(200),
    show_button boolean DEFAULT true NOT NULL,
    show_start_time boolean DEFAULT true NOT NULL,
    send_mode character varying(20) DEFAULT 'wait'::character varying NOT NULL,
    delay_minutes integer DEFAULT 2 NOT NULL,
    update_interval_minutes integer DEFAULT 10 NOT NULL,
    on_offline_action character varying(20) DEFAULT 'summary'::character varying NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: discord_live_alerts_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.discord_live_alerts_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: discord_live_alerts_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.discord_live_alerts_id_seq OWNED BY public.discord_live_alerts.id;


--
-- Name: discord_member_actions; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.discord_member_actions (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    guild_id character varying(32) NOT NULL,
    user_id bigint NOT NULL,
    channel_owner_id bigint NOT NULL,
    user_name character varying(100) NOT NULL,
    action character varying(16) NOT NULL,
    params jsonb DEFAULT '{}'::jsonb NOT NULL,
    reason character varying(300),
    targets jsonb NOT NULL,
    status character varying(16) DEFAULT 'running'::character varying NOT NULL,
    undo_of bigint,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    finished_at timestamp with time zone,
    CONSTRAINT discord_member_actions_action_check CHECK (((action)::text = ANY ((ARRAY['role_add'::character varying, 'role_remove'::character varying, 'nick'::character varying, 'timeout'::character varying, 'untimeout'::character varying, 'kick'::character varying, 'ban'::character varying, 'unban'::character varying])::text[]))),
    CONSTRAINT discord_member_actions_status_check CHECK (((status)::text = ANY ((ARRAY['running'::character varying, 'done'::character varying, 'partial'::character varying, 'stopped'::character varying])::text[])))
);


--
-- Name: discord_member_actions_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.discord_member_actions_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: discord_member_actions_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.discord_member_actions_id_seq OWNED BY public.discord_member_actions.id;


--
-- Name: discord_member_logs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.discord_member_logs (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    guild_id character varying(32) NOT NULL,
    channel_id character varying(32) NOT NULL,
    everything boolean DEFAULT false NOT NULL,
    lang character varying(2) DEFAULT 'es'::character varying NOT NULL,
    updated_by_user_id bigint NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL
);


--
-- Name: discord_member_logs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.discord_member_logs_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: discord_member_logs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.discord_member_logs_id_seq OWNED BY public.discord_member_logs.id;


--
-- Name: discord_server_applies; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.discord_server_applies (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    guild_id character varying(32) NOT NULL,
    user_id bigint NOT NULL,
    channel_owner_id bigint NOT NULL,
    user_name character varying(100) NOT NULL,
    status character varying(16) DEFAULT 'running'::character varying NOT NULL,
    before jsonb NOT NULL,
    design jsonb NOT NULL,
    state jsonb NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    finished_at timestamp with time zone,
    CONSTRAINT discord_server_applies_status_check CHECK (((status)::text = ANY ((ARRAY['running'::character varying, 'done'::character varying, 'partial'::character varying, 'stopped'::character varying])::text[])))
);


--
-- Name: discord_server_applies_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.discord_server_applies_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: discord_server_applies_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.discord_server_applies_id_seq OWNED BY public.discord_server_applies.id;


--
-- Name: discord_server_drafts; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.discord_server_drafts (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    guild_id character varying(32) NOT NULL,
    base jsonb NOT NULL,
    design jsonb NOT NULL,
    revision integer DEFAULT 1 NOT NULL,
    updated_by_user_id bigint NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL
);


--
-- Name: discord_server_drafts_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.discord_server_drafts_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: discord_server_drafts_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.discord_server_drafts_id_seq OWNED BY public.discord_server_drafts.id;


--
-- Name: discord_template_bindings; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.discord_template_bindings (
    id bigint NOT NULL,
    guild_id character varying(32) NOT NULL,
    template_key character varying(100) NOT NULL,
    object_key character varying(200) NOT NULL,
    discord_id character varying(32) NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: discord_template_bindings_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.discord_template_bindings_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: discord_template_bindings_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.discord_template_bindings_id_seq OWNED BY public.discord_template_bindings.id;


--
-- Name: discord_template_publications; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.discord_template_publications (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    template_id bigint NOT NULL,
    user_id bigint NOT NULL,
    status character varying(10) DEFAULT 'pending'::character varying NOT NULL,
    name character varying(60) NOT NULL,
    description character varying(300),
    design text NOT NULL,
    categories integer DEFAULT 0 NOT NULL,
    channels integer DEFAULT 0 NOT NULL,
    roles integer DEFAULT 0 NOT NULL,
    note character varying(300),
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    reviewed_at timestamp with time zone,
    CONSTRAINT discord_template_publications_status_check CHECK (((status)::text = ANY ((ARRAY['pending'::character varying, 'approved'::character varying, 'rejected'::character varying, 'removed'::character varying])::text[])))
);


--
-- Name: discord_template_publications_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.discord_template_publications_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: discord_template_publications_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.discord_template_publications_id_seq OWNED BY public.discord_template_publications.id;


--
-- Name: discord_template_reports; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.discord_template_reports (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    template_id bigint NOT NULL,
    user_id bigint NOT NULL,
    reason character varying(20) NOT NULL,
    detail character varying(500),
    created_at timestamp with time zone DEFAULT now() NOT NULL
);


--
-- Name: discord_template_reports_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.discord_template_reports_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: discord_template_reports_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.discord_template_reports_id_seq OWNED BY public.discord_template_reports.id;


--
-- Name: discord_template_uses; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.discord_template_uses (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    template_id bigint NOT NULL,
    user_id bigint NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL
);


--
-- Name: discord_template_uses_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.discord_template_uses_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: discord_template_uses_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.discord_template_uses_id_seq OWNED BY public.discord_template_uses.id;


--
-- Name: discord_welcome_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.discord_welcome_configs (
    id bigint NOT NULL,
    guild_config_id bigint NOT NULL,
    guild_id character varying(50) NOT NULL,
    welcome_enabled boolean DEFAULT false NOT NULL,
    welcome_channel_id character varying(50),
    welcome_message text DEFAULT 'Bienvenido {user} a {server}! Eres el miembro #{memberCount}'::text,
    welcome_embed_color character varying(10) DEFAULT '#22c55e'::character varying,
    welcome_image_mode character varying(20) DEFAULT 'avatar'::character varying,
    welcome_image_url text,
    welcome_show_avatar boolean DEFAULT true NOT NULL,
    welcome_auto_role_id character varying(50),
    welcome_dm_enabled boolean DEFAULT false NOT NULL,
    welcome_dm_message text,
    welcome_mention_user boolean DEFAULT true NOT NULL,
    goodbye_enabled boolean DEFAULT false NOT NULL,
    goodbye_channel_id character varying(50),
    goodbye_message text DEFAULT '{user} se fue del servidor. Eramos {memberCount}.'::text,
    goodbye_embed_color character varying(10) DEFAULT '#64748b'::character varying,
    goodbye_image_mode character varying(20) DEFAULT 'none'::character varying,
    goodbye_image_url text,
    goodbye_show_avatar boolean DEFAULT true NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    editor_layout text,
    welcome_generated_image text,
    goodbye_generated_image text,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: discord_welcome_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.discord_welcome_configs_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: discord_welcome_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.discord_welcome_configs_id_seq OWNED BY public.discord_welcome_configs.id;


--
-- Name: discount_codes; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.discount_codes (
    id integer NOT NULL,
    code character varying(50) NOT NULL,
    discount_type character varying(10) NOT NULL,
    discount_value numeric(10,2) NOT NULL,
    applies_to character varying(20) DEFAULT 'all'::character varying NOT NULL,
    max_uses integer,
    used_count integer DEFAULT 0 NOT NULL,
    expires_at timestamp with time zone,
    active boolean DEFAULT true NOT NULL,
    created_at timestamp with time zone DEFAULT now(),
    CONSTRAINT discount_codes_discount_type_check CHECK (((discount_type)::text = ANY (ARRAY[('fixed'::character varying)::text, ('percent'::character varying)::text])))
);


--
-- Name: discount_codes_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.discount_codes_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: discount_codes_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.discount_codes_id_seq OWNED BY public.discount_codes.id;


--
-- Name: email_campaigns; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.email_campaigns (
    id bigint NOT NULL,
    template_id bigint NOT NULL,
    name character varying(200) NOT NULL,
    recipients_filter text DEFAULT ''::text NOT NULL,
    status character varying(50) DEFAULT 'draft'::character varying NOT NULL,
    total_sent integer DEFAULT 0 NOT NULL,
    total_failed integer DEFAULT 0 NOT NULL,
    sent_at timestamp without time zone,
    created_at timestamp without time zone DEFAULT now() NOT NULL
);


--
-- Name: email_campaigns_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.email_campaigns_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: email_campaigns_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.email_campaigns_id_seq OWNED BY public.email_campaigns.id;


--
-- Name: email_logs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.email_logs (
    id bigint NOT NULL,
    campaign_id bigint NOT NULL,
    recipient_email character varying(255) NOT NULL,
    recipient_user_id bigint,
    status character varying(50) DEFAULT 'sent'::character varying NOT NULL,
    sent_at timestamp without time zone DEFAULT now() NOT NULL,
    resend_id character varying(100),
    error_message character varying(1000)
);


--
-- Name: email_logs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.email_logs_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: email_logs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.email_logs_id_seq OWNED BY public.email_logs.id;


--
-- Name: email_templates; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.email_templates (
    id bigint NOT NULL,
    name character varying(200) NOT NULL,
    subject character varying(500) NOT NULL,
    html_content text DEFAULT ''::text NOT NULL,
    design_json text DEFAULT ''::text NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL
);


--
-- Name: email_templates_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.email_templates_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: email_templates_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.email_templates_id_seq OWNED BY public.email_templates.id;


--
-- Name: entitlement_events; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.entitlement_events (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    capability_key character varying(80) NOT NULL,
    kind character varying(10) NOT NULL,
    used bigint,
    "limit" numeric,
    at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT entitlement_events_kind_check CHECK (((kind)::text = ANY ((ARRAY['warn80'::character varying, 'blocked'::character varying, 'failopen'::character varying])::text[])))
);


--
-- Name: entitlement_events_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.entitlement_events_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: entitlement_events_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.entitlement_events_id_seq OWNED BY public.entitlement_events.id;


--
-- Name: event_alerts_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.event_alerts_configs (
    id integer NOT NULL,
    user_id bigint NOT NULL,
    channel_name character varying(100) DEFAULT ''::character varying NOT NULL,
    config_json jsonb DEFAULT '{}'::jsonb NOT NULL,
    is_enabled boolean DEFAULT true NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: event_alerts_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.event_alerts_configs_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: event_alerts_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.event_alerts_configs_id_seq OWNED BY public.event_alerts_configs.id;


--
-- Name: finance_settings; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.finance_settings (
    id integer DEFAULT 1 NOT NULL,
    gateway_percent numeric(6,3) DEFAULT 3.990 NOT NULL,
    gateway_fixed_pen numeric(10,2) DEFAULT 0.30 NOT NULL,
    gateway_fee_has_igv boolean DEFAULT true NOT NULL,
    igv_percent numeric(6,3) DEFAULT 18.000 NOT NULL,
    pen_per_usd numeric(10,4) DEFAULT 3.8000 NOT NULL,
    primary_currency text DEFAULT 'PEN'::text NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    credit_usd numeric(12,9) DEFAULT 0.000004 NOT NULL,
    target_margin_percent numeric(6,2) DEFAULT 30.00 NOT NULL,
    CONSTRAINT finance_settings_single_row CHECK ((id = 1))
);


--
-- Name: fixed_costs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.fixed_costs (
    id bigint NOT NULL,
    concept text NOT NULL,
    amount numeric(12,2) NOT NULL,
    currency text DEFAULT 'USD'::text NOT NULL,
    periodicity text DEFAULT 'monthly'::text NOT NULL,
    starts_on date DEFAULT CURRENT_DATE NOT NULL,
    ends_on date,
    notes text,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL
);


--
-- Name: fixed_costs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.fixed_costs_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: fixed_costs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.fixed_costs_id_seq OWNED BY public.fixed_costs.id;


--
-- Name: follow_alert_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.follow_alert_configs (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    channel_name character varying(100) NOT NULL,
    enabled boolean DEFAULT true,
    message character varying(500) DEFAULT '¡Gracias @{username} por el follow! ❤️'::character varying,
    cooldown_minutes integer DEFAULT 60,
    created_at timestamp without time zone DEFAULT now(),
    updated_at timestamp without time zone DEFAULT now(),
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: follow_alert_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.follow_alert_configs_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: follow_alert_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.follow_alert_configs_id_seq OWNED BY public.follow_alert_configs.id;


--
-- Name: follow_alert_history; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.follow_alert_history (
    id bigint NOT NULL,
    channel_name character varying(100) NOT NULL,
    follower_username character varying(100) NOT NULL,
    followed_at timestamp without time zone DEFAULT now(),
    message_sent boolean DEFAULT true,
    created_at timestamp without time zone DEFAULT now(),
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: follow_alert_history_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.follow_alert_history_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: follow_alert_history_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.follow_alert_history_id_seq OWNED BY public.follow_alert_history.id;


--
-- Name: follower_history; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.follower_history (
    id bigint NOT NULL,
    broadcaster_id character varying(50) NOT NULL,
    user_id character varying(50) NOT NULL,
    action integer NOT NULL,
    action_timestamp timestamp without time zone DEFAULT now() NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    platform character varying(10) DEFAULT 'twitch'::character varying NOT NULL
);


--
-- Name: follower_history_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.follower_history_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: follower_history_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.follower_history_id_seq OWNED BY public.follower_history.id;


--
-- Name: follower_sync_status; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.follower_sync_status (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    platform character varying(10) DEFAULT 'twitch'::character varying NOT NULL,
    broadcaster_id character varying(50) NOT NULL,
    last_attempt_at timestamp with time zone DEFAULT now() NOT NULL,
    last_success_at timestamp with time zone,
    last_source character varying(10) DEFAULT 'manual'::character varying NOT NULL,
    last_result character varying(24) DEFAULT 'ok'::character varying NOT NULL,
    last_detail character varying(40),
    new_count integer DEFAULT 0 NOT NULL,
    returned_count integer DEFAULT 0 NOT NULL,
    unfollowed_count integer DEFAULT 0 NOT NULL,
    renamed_count integer DEFAULT 0 NOT NULL
);


--
-- Name: follower_sync_status_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.follower_sync_status_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: follower_sync_status_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.follower_sync_status_id_seq OWNED BY public.follower_sync_status.id;


--
-- Name: fortnite_settings; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.fortnite_settings (
    id integer DEFAULT 1 NOT NULL,
    current_season text,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT fortnite_settings_season_len CHECK (((current_season IS NULL) OR ((char_length(current_season) >= 1) AND (char_length(current_season) <= 100)))),
    CONSTRAINT fortnite_settings_single_row CHECK ((id = 1))
);


--
-- Name: fortnite_sprites; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.fortnite_sprites (
    id integer NOT NULL,
    sprite_key character varying(100) NOT NULL,
    name character varying(200) NOT NULL,
    "character" character varying(100) NOT NULL,
    theme character varying(50) NOT NULL,
    rarity character varying(50) NOT NULL,
    image_url character varying(500),
    is_unreleased boolean DEFAULT false NOT NULL,
    season character varying(50),
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    released_at timestamp without time zone
);


--
-- Name: fortnite_sprites_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.fortnite_sprites_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: fortnite_sprites_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.fortnite_sprites_id_seq OWNED BY public.fortnite_sprites.id;


--
-- Name: gacha_achievements; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.gacha_achievements (
    id integer NOT NULL,
    channel_name character varying(100),
    code character varying(50) NOT NULL,
    name character varying(100) NOT NULL,
    description character varying(255) DEFAULT ''::character varying NOT NULL,
    icon character varying(10) DEFAULT ''::character varying NOT NULL,
    badge_rarity character varying(20) DEFAULT 'common'::character varying NOT NULL,
    condition_type character varying(50) DEFAULT ''::character varying NOT NULL,
    condition_value integer DEFAULT 0 NOT NULL,
    condition_param character varying(50),
    is_active boolean DEFAULT true NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    user_id bigint,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: gacha_achievements_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.gacha_achievements_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: gacha_achievements_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.gacha_achievements_id_seq OWNED BY public.gacha_achievements.id;


--
-- Name: gacha_banners; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.gacha_banners (
    id integer NOT NULL,
    channel_name character varying(100) NOT NULL,
    banner_url character varying(500) NOT NULL,
    is_active boolean DEFAULT false NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: gacha_banners_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.gacha_banners_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: gacha_banners_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.gacha_banners_id_seq OWNED BY public.gacha_banners.id;


--
-- Name: gacha_command_aliases; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.gacha_command_aliases (
    id integer NOT NULL,
    channel_name character varying(100) NOT NULL,
    alias character varying(50) NOT NULL,
    target_command character varying(50) NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: gacha_command_aliases_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.gacha_command_aliases_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: gacha_command_aliases_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.gacha_command_aliases_id_seq OWNED BY public.gacha_command_aliases.id;


--
-- Name: gacha_command_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.gacha_command_configs (
    id integer NOT NULL,
    channel_name character varying(100) NOT NULL,
    command character varying(50) NOT NULL,
    enabled boolean DEFAULT true NOT NULL,
    permission character varying(20) DEFAULT 'everyone'::character varying NOT NULL,
    cooldown_global integer DEFAULT 0 NOT NULL,
    cooldown_user integer DEFAULT 3 NOT NULL,
    custom_response text,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_cmd_permission CHECK (((permission)::text = ANY ((ARRAY['everyone'::character varying, 'subscriber'::character varying, 'vip'::character varying, 'moderator'::character varying, 'broadcaster'::character varying])::text[])))
);


--
-- Name: gacha_command_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.gacha_command_configs_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: gacha_command_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.gacha_command_configs_id_seq OWNED BY public.gacha_command_configs.id;


--
-- Name: gacha_integration_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.gacha_integration_configs (
    id integer NOT NULL,
    channel_name character varying(100) NOT NULL,
    tips_enabled boolean DEFAULT false NOT NULL,
    pulls_per_dollar integer DEFAULT 1 NOT NULL,
    coins_enabled boolean DEFAULT false NOT NULL,
    coins_per_pull integer DEFAULT 100 NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    bits_enabled boolean DEFAULT false NOT NULL,
    bits_per_pull integer DEFAULT 100 NOT NULL,
    subs_enabled boolean DEFAULT false NOT NULL,
    pulls_sub_prime integer DEFAULT 1 NOT NULL,
    pulls_sub_tier1 integer DEFAULT 2 NOT NULL,
    pulls_sub_tier2 integer DEFAULT 3 NOT NULL,
    pulls_sub_tier3 integer DEFAULT 5 NOT NULL,
    gift_subs_enabled boolean DEFAULT false NOT NULL,
    pulls_per_gift integer DEFAULT 1 NOT NULL,
    coins_daily_limit integer DEFAULT 0 NOT NULL,
    multi_pull_enabled boolean DEFAULT true NOT NULL,
    multi_pull_max integer DEFAULT 10 NOT NULL,
    multi_pull_delay integer DEFAULT 10 NOT NULL,
    user_id bigint NOT NULL,
    chat_notify_enabled boolean DEFAULT true NOT NULL,
    bonus_expire_on_stream_end boolean DEFAULT false NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: gacha_integration_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.gacha_integration_configs_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: gacha_integration_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.gacha_integration_configs_id_seq OWNED BY public.gacha_integration_configs.id;


--
-- Name: gacha_inventory; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.gacha_inventory (
    id integer NOT NULL,
    channel_name character varying(100) NOT NULL,
    participant_id integer NOT NULL,
    item_id integer NOT NULL,
    quantity integer DEFAULT 1 NOT NULL,
    is_redeemed boolean DEFAULT false NOT NULL,
    last_won_at timestamp without time zone DEFAULT now() NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: gacha_inventory_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.gacha_inventory_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: gacha_inventory_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.gacha_inventory_id_seq OWNED BY public.gacha_inventory.id;


--
-- Name: gacha_item_restrictions; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.gacha_item_restrictions (
    id integer NOT NULL,
    channel_name character varying(100) NOT NULL,
    item_id integer NOT NULL,
    min_donation_required numeric(10,2) DEFAULT 0 NOT NULL,
    total_quantity integer,
    is_unique boolean DEFAULT false NOT NULL,
    cooldown_period character varying(50) DEFAULT 'none'::character varying NOT NULL,
    cooldown_value integer DEFAULT 0 NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    allowed_pull_types character varying(20) DEFAULT 'all'::character varying NOT NULL,
    coin_min_spent integer,
    cumulative_donation_threshold numeric(18,2) DEFAULT NULL::numeric,
    cumulative_coins_threshold integer,
    cumulative_guarantee boolean DEFAULT true NOT NULL,
    cumulative_probability numeric(5,2) DEFAULT NULL::numeric,
    milestone_priority integer DEFAULT 0 NOT NULL,
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_allowed_pull_types CHECK (((allowed_pull_types)::text = ANY ((ARRAY['all'::character varying, 'donation_only'::character varying, 'coins_only'::character varying])::text[])))
);


--
-- Name: gacha_item_restrictions_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.gacha_item_restrictions_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: gacha_item_restrictions_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.gacha_item_restrictions_id_seq OWNED BY public.gacha_item_restrictions.id;


--
-- Name: gacha_items; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.gacha_items (
    id integer NOT NULL,
    channel_name character varying(100) NOT NULL,
    name character varying(255) NOT NULL,
    rarity character varying(50) DEFAULT 'common'::character varying NOT NULL,
    image character varying(500),
    available boolean DEFAULT true NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    user_id bigint NOT NULL,
    effect_type character varying(30) DEFAULT 'none'::character varying NOT NULL,
    effect_value integer DEFAULT 0 NOT NULL,
    consumable boolean DEFAULT false NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_gacha_item_effect_type CHECK (((effect_type)::text = ANY ((ARRAY['none'::character varying, 'roll_again'::character varying, 'extra_pulls'::character varying, 'timer_time'::character varying])::text[])))
);


--
-- Name: gacha_items_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.gacha_items_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: gacha_items_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.gacha_items_id_seq OWNED BY public.gacha_items.id;


--
-- Name: gacha_linked_accounts; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.gacha_linked_accounts (
    id bigint NOT NULL,
    gacha_user_id integer NOT NULL,
    gacha_username character varying(100) NOT NULL,
    twitch_user_id bigint NOT NULL,
    twitch_username character varying(100) NOT NULL,
    linked_at timestamp with time zone NOT NULL,
    is_active boolean NOT NULL,
    last_used_at timestamp with time zone,
    created_at timestamp with time zone NOT NULL,
    updated_at timestamp with time zone NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: gacha_linked_accounts_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

ALTER TABLE public.gacha_linked_accounts ALTER COLUMN id ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public.gacha_linked_accounts_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);


--
-- Name: gacha_overlay_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.gacha_overlay_configs (
    id integer NOT NULL,
    channel_name character varying(100) NOT NULL,
    overlay_size character varying(20) DEFAULT 'standard'::character varying NOT NULL,
    custom_width integer,
    custom_height integer,
    animation_speed integer DEFAULT 10 NOT NULL,
    enable_debug boolean DEFAULT false NOT NULL,
    enable_sounds boolean DEFAULT false NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: gacha_overlay_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.gacha_overlay_configs_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: gacha_overlay_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.gacha_overlay_configs_id_seq OWNED BY public.gacha_overlay_configs.id;


--
-- Name: gacha_participants; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.gacha_participants (
    id integer NOT NULL,
    channel_name character varying(100) NOT NULL,
    name character varying(255) NOT NULL,
    twitch_user_id character varying(50),
    donation_amount numeric(10,2) DEFAULT 0 NOT NULL,
    effective_donation numeric(10,2) DEFAULT 0 NOT NULL,
    pulls integer DEFAULT 0 NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    coin_pulls_available integer DEFAULT 0 NOT NULL,
    coins_spent_total integer DEFAULT 0 NOT NULL,
    cumulative_donation_progress numeric(18,2) DEFAULT 0 NOT NULL,
    cumulative_coins_progress integer DEFAULT 0 NOT NULL,
    display_name character varying(100) DEFAULT NULL::character varying,
    milestone_won_items jsonb DEFAULT '[]'::jsonb NOT NULL,
    user_id bigint NOT NULL,
    bonus_pulls_available integer DEFAULT 0 NOT NULL,
    forced_item_id integer,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: gacha_participants_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.gacha_participants_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: gacha_participants_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.gacha_participants_id_seq OWNED BY public.gacha_participants.id;


--
-- Name: gacha_preferences; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.gacha_preferences (
    id integer NOT NULL,
    channel_name character varying(100) NOT NULL,
    item_id integer NOT NULL,
    participant_id integer,
    probability_percentage numeric(5,2) DEFAULT 0 NOT NULL,
    is_active boolean DEFAULT true NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    coin_probability_override numeric(5,2) DEFAULT NULL::numeric,
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: gacha_preferences_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.gacha_preferences_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: gacha_preferences_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.gacha_preferences_id_seq OWNED BY public.gacha_preferences.id;


--
-- Name: gacha_pull_logs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.gacha_pull_logs (
    id bigint NOT NULL,
    channel_name character varying(100) NOT NULL,
    participant_id integer NOT NULL,
    item_id integer,
    action character varying(50) DEFAULT 'pull'::character varying NOT NULL,
    amount numeric(10,2),
    occurred_at timestamp without time zone DEFAULT now() NOT NULL,
    pull_type character varying(10) DEFAULT 'donation'::character varying NOT NULL,
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_pull_type CHECK (((pull_type)::text = ANY ((ARRAY['donation'::character varying, 'coins'::character varying, 'bonus'::character varying])::text[])))
);


--
-- Name: gacha_pull_logs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.gacha_pull_logs_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: gacha_pull_logs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.gacha_pull_logs_id_seq OWNED BY public.gacha_pull_logs.id;


--
-- Name: gacha_rarity_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.gacha_rarity_configs (
    id integer NOT NULL,
    channel_name character varying(100) NOT NULL,
    rarity character varying(50) NOT NULL,
    probability numeric(5,2) NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    coin_probability numeric(5,2) DEFAULT NULL::numeric,
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: gacha_rarity_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.gacha_rarity_configs_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: gacha_rarity_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.gacha_rarity_configs_id_seq OWNED BY public.gacha_rarity_configs.id;


--
-- Name: gacha_rarity_restrictions; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.gacha_rarity_restrictions (
    id integer NOT NULL,
    channel_name character varying(100) NOT NULL,
    item_id integer,
    participant_id integer,
    rarity character varying(50),
    pull_interval integer,
    time_interval integer,
    time_unit character varying(20),
    is_active boolean DEFAULT true NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    coin_pull_interval integer,
    coin_time_interval integer,
    coin_time_unit character varying(10) DEFAULT NULL::character varying,
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: gacha_rarity_restrictions_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.gacha_rarity_restrictions_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: gacha_rarity_restrictions_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.gacha_rarity_restrictions_id_seq OWNED BY public.gacha_rarity_restrictions.id;


--
-- Name: gacha_showcases; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.gacha_showcases (
    id integer NOT NULL,
    participant_id integer NOT NULL,
    item_id integer NOT NULL,
    "position" integer DEFAULT 0 NOT NULL,
    added_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: gacha_showcases_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.gacha_showcases_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: gacha_showcases_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.gacha_showcases_id_seq OWNED BY public.gacha_showcases.id;


--
-- Name: gacha_sound_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.gacha_sound_configs (
    id integer NOT NULL,
    channel_name character varying(100) NOT NULL,
    master_volume integer DEFAULT 80 NOT NULL,
    enable_sounds boolean DEFAULT false NOT NULL,
    sounds_json jsonb DEFAULT '{}'::jsonb NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: gacha_sound_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.gacha_sound_configs_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: gacha_sound_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.gacha_sound_configs_id_seq OWNED BY public.gacha_sound_configs.id;


--
-- Name: gacha_user_achievements; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.gacha_user_achievements (
    id integer NOT NULL,
    participant_id integer NOT NULL,
    achievement_id integer NOT NULL,
    unlocked_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: gacha_user_achievements_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.gacha_user_achievements_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: gacha_user_achievements_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.gacha_user_achievements_id_seq OWNED BY public.gacha_user_achievements.id;


--
-- Name: gacha_viewer_settings; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.gacha_viewer_settings (
    id integer NOT NULL,
    user_id bigint NOT NULL,
    twitch_username character varying(100) NOT NULL,
    terms_accepted boolean DEFAULT false NOT NULL,
    terms_accepted_at timestamp without time zone,
    collections_public boolean DEFAULT true NOT NULL,
    private_channels jsonb DEFAULT '[]'::jsonb NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: gacha_viewer_settings_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.gacha_viewer_settings_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: gacha_viewer_settings_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.gacha_viewer_settings_id_seq OWNED BY public.gacha_viewer_settings.id;


--
-- Name: gacha_wishlists; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.gacha_wishlists (
    id integer NOT NULL,
    participant_id integer NOT NULL,
    item_id integer NOT NULL,
    added_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: gacha_wishlists_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.gacha_wishlists_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: gacha_wishlists_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.gacha_wishlists_id_seq OWNED BY public.gacha_wishlists.id;


--
-- Name: game_aliases; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.game_aliases (
    alias character varying(100) NOT NULL,
    game_id character varying(50) NOT NULL,
    game_name character varying(255) NOT NULL,
    alias_type character varying(20) DEFAULT 'system'::character varying NOT NULL,
    created_by_user_id bigint,
    created_at timestamp with time zone NOT NULL
);


--
-- Name: game_cache; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.game_cache (
    game_id character varying(50) NOT NULL,
    name character varying(255) NOT NULL,
    box_art_url character varying(500),
    popularity_rank integer NOT NULL,
    usage_count integer DEFAULT 0 NOT NULL,
    last_updated timestamp with time zone NOT NULL,
    created_at timestamp with time zone NOT NULL
);


--
-- Name: game_category_mappings; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.game_category_mappings (
    id bigint NOT NULL,
    platform character varying(10) NOT NULL,
    category_id character varying(40) NOT NULL,
    category_name character varying(100) NOT NULL,
    game character varying(32) NOT NULL
);


--
-- Name: game_category_mappings_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.game_category_mappings_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: game_category_mappings_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.game_category_mappings_id_seq OWNED BY public.game_category_mappings.id;


--
-- Name: game_data_cache; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.game_data_cache (
    id bigint NOT NULL,
    provider character varying(32) NOT NULL,
    external_id character varying(120) NOT NULL,
    kind character varying(32) NOT NULL,
    payload jsonb DEFAULT '{}'::jsonb NOT NULL,
    fetched_at timestamp with time zone DEFAULT now() NOT NULL,
    expires_at timestamp with time zone NOT NULL
);


--
-- Name: game_data_cache_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.game_data_cache_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: game_data_cache_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.game_data_cache_id_seq OWNED BY public.game_data_cache.id;


--
-- Name: game_history; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.game_history (
    "Id" bigint NOT NULL,
    channel_login character varying(100) NOT NULL,
    category_name character varying(500) NOT NULL,
    changed_by character varying(100) NOT NULL,
    changed_at timestamp with time zone NOT NULL,
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: game_history_Id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

ALTER TABLE public.game_history ALTER COLUMN "Id" ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public."game_history_Id_seq"
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);


--
-- Name: game_overlay_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.game_overlay_configs (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    slug character varying(40) DEFAULT 'main'::character varying NOT NULL,
    name character varying(60) DEFAULT 'Principal'::character varying NOT NULL,
    is_enabled boolean DEFAULT true NOT NULL,
    detection_mode character varying(16) DEFAULT 'auto'::character varying NOT NULL,
    forced_game character varying(32),
    idle_behavior character varying(16) DEFAULT 'hide'::character varying NOT NULL,
    canvas jsonb DEFAULT '{"width": 1920, "height": 1080}'::jsonb NOT NULL,
    games_json jsonb DEFAULT '{}'::jsonb NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: game_overlay_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.game_overlay_configs_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: game_overlay_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.game_overlay_configs_id_seq OWNED BY public.game_overlay_configs.id;


--
-- Name: game_overlay_promo_settings; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.game_overlay_promo_settings (
    id bigint NOT NULL,
    every_seconds integer DEFAULT 180 NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL
);


--
-- Name: game_overlay_promos; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.game_overlay_promos (
    id bigint NOT NULL,
    is_enabled boolean DEFAULT true NOT NULL,
    weight integer DEFAULT 1 NOT NULL,
    sort_order integer DEFAULT 0 NOT NULL,
    title_es character varying(120) DEFAULT ''::character varying NOT NULL,
    title_en character varying(120) DEFAULT ''::character varying NOT NULL,
    line_es character varying(300) DEFAULT ''::character varying NOT NULL,
    line_en character varying(300) DEFAULT ''::character varying NOT NULL,
    image_url character varying(500),
    duration_seconds integer DEFAULT 8 NOT NULL,
    games character varying(200),
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL
);


--
-- Name: game_overlay_promos_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.game_overlay_promos_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: game_overlay_promos_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.game_overlay_promos_id_seq OWNED BY public.game_overlay_promos.id;


--
-- Name: game_series; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.game_series (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    channel_owner_id bigint NOT NULL,
    code character varying(16) NOT NULL,
    name character varying(60) NOT NULL,
    description character varying(600) DEFAULT ''::character varying NOT NULL,
    image_url character varying(200),
    status character varying(10) DEFAULT 'draft'::character varying NOT NULL,
    visibility character varying(10) DEFAULT 'link'::character varying NOT NULL,
    max_players smallint DEFAULT 20 NOT NULL,
    starts_at timestamp without time zone,
    ends_at timestamp without time zone,
    mc_version character varying(20) DEFAULT ''::character varying NOT NULL,
    loader character varying(10) DEFAULT 'vanilla'::character varying NOT NULL,
    pack_project_id character varying(20),
    pack_version_id character varying(20),
    pack_title character varying(120),
    pack_version_name character varying(120),
    server_address character varying(260),
    rules character varying(3000) DEFAULT ''::character varying NOT NULL,
    question character varying(200) DEFAULT ''::character varying NOT NULL,
    entry jsonb DEFAULT '{}'::jsonb NOT NULL,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    updated_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    banner_url character varying(200),
    banner_design jsonb,
    gate_messages jsonb,
    logo_url character varying(200),
    background_url character varying(200),
    accent character varying(7),
    links jsonb,
    sponsors jsonb,
    game_look jsonb
);


--
-- Name: game_series_blocks; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.game_series_blocks (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    channel_owner_id bigint NOT NULL,
    series_id bigint,
    person_id bigint,
    login character varying(100) NOT NULL,
    mc_uuid character varying(32),
    mc_name character varying(16),
    note character varying(200) DEFAULT ''::character varying NOT NULL,
    created_by bigint,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL
);


--
-- Name: game_series_gates; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.game_series_gates (
    series_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    key_hash character varying(64) NOT NULL,
    key_hint character varying(4) NOT NULL,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    last_seen_at timestamp without time zone,
    mod_version character varying(20),
    mc_version character varying(20),
    loader character varying(10),
    online smallint DEFAULT 0 NOT NULL
);


--
-- Name: game_series_blocks_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.game_series_blocks_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: game_series_blocks_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.game_series_blocks_id_seq OWNED BY public.game_series_blocks.id;


--
-- Name: game_series_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.game_series_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: game_series_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.game_series_id_seq OWNED BY public.game_series.id;


--
-- Name: game_series_members; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.game_series_members (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    series_id bigint NOT NULL,
    person_id bigint NOT NULL,
    platform character varying(10) NOT NULL,
    login character varying(100) NOT NULL,
    display_name character varying(100) NOT NULL,
    mc_uuid character varying(32) NOT NULL,
    mc_name character varying(16) NOT NULL,
    answer character varying(300) DEFAULT ''::character varying NOT NULL,
    needs_check boolean DEFAULT false NOT NULL,
    status character varying(10) DEFAULT 'pending'::character varying NOT NULL,
    requested_at timestamp without time zone NOT NULL,
    decided_at timestamp without time zone,
    decided_by bigint,
    updated_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL
);


--
-- Name: game_series_members_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.game_series_members_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: game_series_members_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.game_series_members_id_seq OWNED BY public.game_series_members.id;


--
-- Name: game_session_snapshots; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.game_session_snapshots (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    linked_account_id bigint NOT NULL,
    game character varying(32) NOT NULL,
    stream_started_at timestamp with time zone NOT NULL,
    stream_ended_at timestamp with time zone,
    start_rank jsonb,
    current_rank jsonb,
    wins integer DEFAULT 0 NOT NULL,
    losses integer DEFAULT 0 NOT NULL,
    matches_json jsonb DEFAULT '[]'::jsonb NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    points_history_json jsonb DEFAULT '[]'::jsonb NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: game_session_snapshots_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.game_session_snapshots_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: game_session_snapshots_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.game_session_snapshots_id_seq OWNED BY public.game_session_snapshots.id;


--
-- Name: gift_tree_blocks; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.gift_tree_blocks (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    channel_owner_id bigint NOT NULL,
    donor_platform character varying(10) NOT NULL,
    donor_user_id character varying(64) NOT NULL,
    donor_display character varying(100) DEFAULT ''::character varying NOT NULL,
    reason character varying(300),
    created_by bigint NOT NULL,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL
);


--
-- Name: gift_tree_blocks_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.gift_tree_blocks_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: gift_tree_blocks_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.gift_tree_blocks_id_seq OWNED BY public.gift_tree_blocks.id;


--
-- Name: gift_tree_chat_sent; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.gift_tree_chat_sent (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    event_id bigint NOT NULL,
    kind character varying(20) NOT NULL,
    platform character varying(10) NOT NULL,
    ref_key character varying(80) NOT NULL,
    sent_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL
);


--
-- Name: gift_tree_chat_sent_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.gift_tree_chat_sent_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: gift_tree_chat_sent_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.gift_tree_chat_sent_id_seq OWNED BY public.gift_tree_chat_sent.id;


--
-- Name: gift_tree_events; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.gift_tree_events (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    channel_owner_id bigint NOT NULL,
    channel_name character varying(100) NOT NULL,
    occasion character varying(20) DEFAULT 'christmas'::character varying NOT NULL,
    year integer NOT NULL,
    month smallint DEFAULT 12 NOT NULL,
    first_day smallint DEFAULT 1 NOT NULL,
    last_day smallint DEFAULT 25 NOT NULL,
    status character varying(20) DEFAULT 'draft'::character varying NOT NULL,
    time_zone character varying(64) DEFAULT 'UTC'::character varying NOT NULL,
    unlock_minute smallint DEFAULT 0 NOT NULL,
    currency character varying(10) DEFAULT 'USD'::character varying NOT NULL,
    min_amount_usd numeric(10,2) DEFAULT 1.00 NOT NULL,
    size_medium_usd numeric(10,2) DEFAULT 5.00 NOT NULL,
    size_large_usd numeric(10,2) DEFAULT 10.00 NOT NULL,
    size_giant_usd numeric(10,2) DEFAULT 50.00 NOT NULL,
    star_enabled boolean DEFAULT true NOT NULL,
    tree_variant character varying(50) DEFAULT 'classic'::character varying NOT NULL,
    scene character varying(50) DEFAULT 'cabin'::character varying NOT NULL,
    tree_slots smallint DEFAULT 40 NOT NULL,
    under_slots smallint DEFAULT 16 NOT NULL,
    settings jsonb DEFAULT '{}'::jsonb NOT NULL,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    updated_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL
);


--
-- Name: gift_tree_events_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.gift_tree_events_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: gift_tree_events_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.gift_tree_events_id_seq OWNED BY public.gift_tree_events.id;


--
-- Name: gift_tree_gifts; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.gift_tree_gifts (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    event_id bigint NOT NULL,
    day smallint NOT NULL,
    requested_zone character varying(10) NOT NULL,
    requested_slot smallint,
    zone character varying(10),
    slot smallint,
    ornament_key character varying(50) NOT NULL,
    donor_platform character varying(10) NOT NULL,
    donor_user_id character varying(64) NOT NULL,
    donor_login character varying(100) NOT NULL,
    donor_display character varying(100) NOT NULL,
    donor_avatar character varying(500),
    anonymous boolean DEFAULT false NOT NULL,
    notify_email character varying(320),
    message character varying(2000),
    drawing_path character varying(300),
    drawing_status character varying(10) DEFAULT 'none'::character varying NOT NULL,
    amount numeric(12,2) NOT NULL,
    currency character varying(10) NOT NULL,
    amount_usd numeric(12,2) NOT NULL,
    payment_provider character varying(20),
    payment_ref character varying(100),
    status character varying(20) DEFAULT 'draft'::character varying NOT NULL,
    hidden boolean DEFAULT false NOT NULL,
    hold_until timestamp without time zone,
    paid_at timestamp without time zone,
    opened_at timestamp without time zone,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    updated_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    test_mode boolean DEFAULT false NOT NULL,
    hidden_by bigint,
    hidden_at timestamp without time zone,
    drawing_reviewed_by bigint,
    drawing_reviewed_at timestamp without time zone,
    notify_status character varying(12),
    notified_at timestamp without time zone
);


--
-- Name: gift_tree_gifts_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.gift_tree_gifts_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: gift_tree_gifts_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.gift_tree_gifts_id_seq OWNED BY public.gift_tree_gifts.id;


--
-- Name: gift_tree_goals; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.gift_tree_goals (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    event_id bigint NOT NULL,
    threshold integer NOT NULL,
    decoration_key character varying(50) NOT NULL,
    label character varying(100),
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL
);


--
-- Name: gift_tree_goals_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.gift_tree_goals_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: gift_tree_goals_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.gift_tree_goals_id_seq OWNED BY public.gift_tree_goals.id;


--
-- Name: gift_tree_reports; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.gift_tree_reports (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    gift_id bigint NOT NULL,
    reporter_platform character varying(10) NOT NULL,
    reporter_user_id character varying(64) NOT NULL,
    reason character varying(300) NOT NULL,
    status character varying(20) DEFAULT 'open'::character varying NOT NULL,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    reviewed_by bigint,
    reviewed_at timestamp without time zone
);


--
-- Name: gift_tree_reports_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.gift_tree_reports_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: gift_tree_reports_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.gift_tree_reports_id_seq OWNED BY public.gift_tree_reports.id;


--
-- Name: giveaway_blacklist; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.giveaway_blacklist (
    id integer NOT NULL,
    channel_id character varying(255) NOT NULL,
    user_id character varying(255) NOT NULL,
    username character varying(255) NOT NULL,
    reason text,
    added_at timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
    added_by character varying(255),
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    platform character varying(20) DEFAULT 'twitch'::character varying NOT NULL
);


--
-- Name: giveaway_blacklist_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.giveaway_blacklist_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: giveaway_blacklist_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.giveaway_blacklist_id_seq OWNED BY public.giveaway_blacklist.id;


--
-- Name: giveaway_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.giveaway_configs (
    id integer NOT NULL,
    channel_id character varying(255) NOT NULL,
    name character varying(255) DEFAULT 'Nuevo Giveaway'::character varying NOT NULL,
    prize_name character varying(500) NOT NULL,
    prize_description text,
    duration_type character varying(10) DEFAULT 'timed'::character varying NOT NULL,
    duration_minutes integer DEFAULT 10 NOT NULL,
    max_participants integer DEFAULT 1000 NOT NULL,
    max_participants_enabled boolean DEFAULT false NOT NULL,
    allow_multiple_entries boolean DEFAULT false NOT NULL,
    number_of_winners integer DEFAULT 1 NOT NULL,
    has_backup_winners boolean DEFAULT true NOT NULL,
    number_of_backup_winners integer DEFAULT 2 NOT NULL,
    entry_command character varying(100) DEFAULT '!join'::character varying NOT NULL,
    allow_auto_entry boolean DEFAULT false NOT NULL,
    requirements jsonb DEFAULT '{}'::jsonb NOT NULL,
    weights jsonb DEFAULT '{}'::jsonb NOT NULL,
    winner_cooldown_enabled boolean DEFAULT true NOT NULL,
    winner_cooldown_days integer DEFAULT 7 NOT NULL,
    announce_on_start boolean DEFAULT true NOT NULL,
    announce_reminders boolean DEFAULT true NOT NULL,
    reminder_interval_minutes integer DEFAULT 3 NOT NULL,
    announce_participant_count boolean DEFAULT true NOT NULL,
    start_message text,
    reminder_message text,
    winner_message text,
    no_response_message text,
    winner_response_timeout integer DEFAULT 60 NOT NULL,
    auto_reroll_on_timeout boolean DEFAULT true NOT NULL,
    created_at timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
    updated_at timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    settings jsonb DEFAULT '{}'::jsonb NOT NULL
);


--
-- Name: giveaway_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.giveaway_configs_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: giveaway_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.giveaway_configs_id_seq OWNED BY public.giveaway_configs.id;


--
-- Name: giveaway_participants; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.giveaway_participants (
    id integer NOT NULL,
    session_id integer NOT NULL,
    user_id character varying(255) NOT NULL,
    username character varying(255) NOT NULL,
    display_name character varying(255) NOT NULL,
    is_follower boolean DEFAULT false NOT NULL,
    is_subscriber boolean DEFAULT false NOT NULL,
    subscription_tier smallint,
    is_vip boolean DEFAULT false NOT NULL,
    is_moderator boolean DEFAULT false NOT NULL,
    account_created_at timestamp without time zone,
    followed_at timestamp without time zone,
    watch_time_minutes integer DEFAULT 0 NOT NULL,
    chat_messages_count integer DEFAULT 0 NOT NULL,
    bits_total integer DEFAULT 0 NOT NULL,
    sub_streak integer DEFAULT 0 NOT NULL,
    entered_at timestamp without time zone DEFAULT CURRENT_TIMESTAMP NOT NULL,
    entry_count integer DEFAULT 1 NOT NULL,
    calculated_weight numeric(10,4) DEFAULT 1.0 NOT NULL,
    ip_hash character varying(64),
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    platform character varying(20) DEFAULT 'twitch'::character varying NOT NULL
);


--
-- Name: giveaway_participants_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.giveaway_participants_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: giveaway_participants_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.giveaway_participants_id_seq OWNED BY public.giveaway_participants.id;


--
-- Name: giveaway_sessions; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.giveaway_sessions (
    id integer NOT NULL,
    channel_id character varying(255) NOT NULL,
    config_id integer,
    name character varying(255) NOT NULL,
    prize_name character varying(500) NOT NULL,
    prize_description text,
    config_snapshot jsonb DEFAULT '{}'::jsonb NOT NULL,
    status character varying(20) DEFAULT 'idle'::character varying NOT NULL,
    started_at timestamp without time zone,
    ends_at timestamp without time zone,
    ended_at timestamp without time zone,
    total_participants integer DEFAULT 0 NOT NULL,
    total_weight numeric(15,4) DEFAULT 0 NOT NULL,
    cancel_reason text,
    created_at timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
    updated_at timestamp without time zone DEFAULT CURRENT_TIMESTAMP,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    draw_audit jsonb,
    entries_closed boolean DEFAULT false NOT NULL
);


--
-- Name: giveaway_sessions_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.giveaway_sessions_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: giveaway_sessions_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.giveaway_sessions_id_seq OWNED BY public.giveaway_sessions.id;


--
-- Name: giveaway_winner_cooldowns; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.giveaway_winner_cooldowns (
    id integer NOT NULL,
    channel_id character varying(255) NOT NULL,
    user_id character varying(255) NOT NULL,
    username character varying(255) NOT NULL,
    won_at timestamp without time zone DEFAULT CURRENT_TIMESTAMP NOT NULL,
    cooldown_until timestamp without time zone NOT NULL,
    session_id integer,
    prize_name character varying(500),
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    platform character varying(20) DEFAULT 'twitch'::character varying NOT NULL
);


--
-- Name: giveaway_winner_cooldowns_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.giveaway_winner_cooldowns_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: giveaway_winner_cooldowns_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.giveaway_winner_cooldowns_id_seq OWNED BY public.giveaway_winner_cooldowns.id;


--
-- Name: giveaway_winners; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.giveaway_winners (
    id integer NOT NULL,
    session_id integer NOT NULL,
    participant_id integer NOT NULL,
    "position" integer NOT NULL,
    is_backup boolean DEFAULT false NOT NULL,
    selected_at timestamp without time zone DEFAULT CURRENT_TIMESTAMP NOT NULL,
    has_responded boolean DEFAULT false NOT NULL,
    responded_at timestamp without time zone,
    was_disqualified boolean DEFAULT false NOT NULL,
    disqualification_reason text,
    disqualified_at timestamp without time zone,
    response_message character varying(500),
    timeout_processed boolean DEFAULT false NOT NULL,
    promoted_at timestamp with time zone,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: giveaway_winners_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.giveaway_winners_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: giveaway_winners_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.giveaway_winners_id_seq OWNED BY public.giveaway_winners.id;


--
-- Name: global_emote_log; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.global_emote_log (
    id bigint NOT NULL,
    actor character varying(100) NOT NULL,
    action character varying(30) NOT NULL,
    detail character varying(300),
    created_at timestamp without time zone DEFAULT now() NOT NULL
);


--
-- Name: global_emote_log_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.global_emote_log_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: global_emote_log_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.global_emote_log_id_seq OWNED BY public.global_emote_log.id;


--
-- Name: global_emote_managers; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.global_emote_managers (
    id bigint NOT NULL,
    login character varying(100) NOT NULL,
    added_by character varying(100) NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL
);


--
-- Name: global_emote_managers_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.global_emote_managers_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: global_emote_managers_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.global_emote_managers_id_seq OWNED BY public.global_emote_managers.id;


--
-- Name: global_emote_requests; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.global_emote_requests (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    login character varying(100) NOT NULL,
    message character varying(300),
    status character varying(10) DEFAULT 'pending'::character varying NOT NULL,
    resolved_by character varying(100),
    resolved_at timestamp without time zone,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_global_emote_request_status CHECK (((status)::text = ANY ((ARRAY['pending'::character varying, 'approved'::character varying, 'rejected'::character varying])::text[])))
);


--
-- Name: global_emote_requests_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.global_emote_requests_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: global_emote_requests_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.global_emote_requests_id_seq OWNED BY public.global_emote_requests.id;


--
-- Name: global_emotes; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.global_emotes (
    id bigint NOT NULL,
    name character varying(25) NOT NULL,
    file_key character varying(32) NOT NULL,
    animated boolean DEFAULT false NOT NULL,
    zero_width boolean DEFAULT false NOT NULL,
    width integer NOT NULL,
    height integer NOT NULL,
    bytes integer NOT NULL,
    status character varying(10) DEFAULT 'approved'::character varying NOT NULL,
    uploaded_by bigint NOT NULL,
    uploaded_by_name character varying(100) NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    removed_at timestamp without time zone,
    removed_by character varying(100),
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_global_emote_status CHECK (((status)::text = ANY ((ARRAY['approved'::character varying, 'hidden'::character varying, 'removed'::character varying])::text[])))
);


--
-- Name: global_emotes_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.global_emotes_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: global_emotes_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.global_emotes_id_seq OWNED BY public.global_emotes.id;


--
-- Name: integration_request_votes; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.integration_request_votes (
    request_id bigint NOT NULL,
    user_id bigint NOT NULL,
    voter_name character varying(100) DEFAULT ''::character varying NOT NULL,
    voter_avatar character varying(500) DEFAULT ''::character varying NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL
);


--
-- Name: integration_requests; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.integration_requests (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    author_name character varying(100) DEFAULT ''::character varying NOT NULL,
    author_avatar character varying(500) DEFAULT ''::character varying NOT NULL,
    platform character varying(12) DEFAULT 'other'::character varying NOT NULL,
    catalog_id character varying(120),
    title character varying(120) NOT NULL,
    body character varying(1000) DEFAULT ''::character varying NOT NULL,
    status character varying(12) DEFAULT 'received'::character varying NOT NULL,
    admin_note character varying(500) DEFAULT ''::character varying NOT NULL,
    hidden boolean DEFAULT false NOT NULL,
    merged_into bigint,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT integration_requests_platform_check CHECK (((platform)::text = ANY ((ARRAY['twitch'::character varying, 'kick'::character varying, 'other'::character varying])::text[]))),
    CONSTRAINT integration_requests_status_check CHECK (((status)::text = ANY ((ARRAY['received'::character varying, 'planned'::character varying, 'done'::character varying, 'declined'::character varying])::text[])))
);


--
-- Name: integration_requests_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.integration_requests_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: integration_requests_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.integration_requests_id_seq OWNED BY public.integration_requests.id;


--
-- Name: invoicing_settings; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.invoicing_settings (
    id integer DEFAULT 1 NOT NULL,
    company_id integer NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_by character varying(100),
    culqi_mode text DEFAULT 'live'::text NOT NULL,
    CONSTRAINT chk_invoicing_culqi_mode CHECK ((culqi_mode = ANY (ARRAY['live'::text, 'test'::text]))),
    CONSTRAINT chk_invoicing_single_row CHECK ((id = 1))
);


--
-- Name: kick_category_cache; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.kick_category_cache (
    category_id bigint NOT NULL,
    name character varying(255) NOT NULL,
    thumbnail character varying(500),
    usage_count integer DEFAULT 0 NOT NULL,
    last_updated timestamp with time zone DEFAULT now() NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL
);


--
-- Name: linked_game_accounts; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.linked_game_accounts (
    id bigint NOT NULL,
    account_id bigint NOT NULL,
    game character varying(32) NOT NULL,
    provider character varying(32) NOT NULL,
    display_name character varying(100) DEFAULT ''::character varying NOT NULL,
    external_name character varying(100) NOT NULL,
    external_tag character varying(20),
    external_id character varying(120) DEFAULT ''::character varying NOT NULL,
    region character varying(10),
    verification_challenge_icon_id integer,
    verification_started_at timestamp with time zone,
    verified_at timestamp with time zone,
    manual_rank jsonb,
    manual_updated_at timestamp with time zone,
    sort_order integer DEFAULT 0 NOT NULL,
    is_active boolean DEFAULT true NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: linked_game_accounts_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.linked_game_accounts_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: linked_game_accounts_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.linked_game_accounts_id_seq OWNED BY public.linked_game_accounts.id;


--
-- Name: live_overlay_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.live_overlay_configs (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    slug character varying(40) DEFAULT 'main'::character varying NOT NULL,
    name character varying(60) DEFAULT 'Principal'::character varying NOT NULL,
    is_enabled boolean DEFAULT true NOT NULL,
    canvas jsonb DEFAULT '{"width": 1920, "height": 1080}'::jsonb NOT NULL,
    config_json jsonb DEFAULT '{}'::jsonb NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: live_overlay_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.live_overlay_configs_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: live_overlay_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.live_overlay_configs_id_seq OWNED BY public.live_overlay_configs.id;


--
-- Name: live_translation_access; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.live_translation_access (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    mode character varying(20) DEFAULT 'everyone'::character varying NOT NULL,
    min_follow_days integer DEFAULT 7 NOT NULL,
    min_sub_tier integer DEFAULT 1 NOT NULL,
    allow_list text DEFAULT ''::text NOT NULL,
    block_list text DEFAULT ''::text NOT NULL,
    max_listeners_total integer,
    max_listeners_per_language integer,
    max_active_languages integer DEFAULT 2 NOT NULL,
    max_connections_per_ip integer DEFAULT 3 NOT NULL,
    max_connections_per_user integer DEFAULT 2 NOT NULL,
    credit_budget_per_session bigint,
    paused boolean DEFAULT false NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: live_translation_access_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.live_translation_access_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: live_translation_access_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.live_translation_access_id_seq OWNED BY public.live_translation_access.id;


--
-- Name: live_translation_devices_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.live_translation_devices_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: live_translation_devices_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.live_translation_devices_id_seq OWNED BY public.desktop_devices.id;


--
-- Name: live_translation_sessions; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.live_translation_sessions (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    device_id bigint,
    started_at timestamp with time zone DEFAULT now() NOT NULL,
    ended_at timestamp with time zone,
    speech_seconds double precision DEFAULT 0 NOT NULL,
    segments integer DEFAULT 0 NOT NULL,
    chars_by_language_json text DEFAULT '{}'::text NOT NULL,
    peak_listeners integer DEFAULT 0 NOT NULL,
    credits_used bigint DEFAULT 0 NOT NULL,
    end_reason character varying(30),
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: live_translation_sessions_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.live_translation_sessions_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: live_translation_sessions_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.live_translation_sessions_id_seq OWNED BY public.live_translation_sessions.id;


--
-- Name: live_translation_settings; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.live_translation_settings (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    enabled boolean DEFAULT false NOT NULL,
    source_language character varying(10) DEFAULT 'es'::character varying NOT NULL,
    target_languages character varying(200) DEFAULT 'en'::character varying NOT NULL,
    voice_engine character varying(20) DEFAULT 'deepgram'::character varying NOT NULL,
    voices_json text DEFAULT '{}'::text NOT NULL,
    announce_in_chat boolean DEFAULT true NOT NULL,
    announce_message character varying(400),
    background_volume integer DEFAULT 15 NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    record_phrases boolean DEFAULT false NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: live_translation_settings_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.live_translation_settings_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: live_translation_settings_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.live_translation_settings_id_seq OWNED BY public.live_translation_settings.id;


--
-- Name: lol_coach_settings; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.lol_coach_settings (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    enabled boolean DEFAULT false NOT NULL,
    coach_name character varying(40) DEFAULT 'Coach'::character varying NOT NULL,
    tone character varying(20) DEFAULT 'analyst'::character varying NOT NULL,
    comment_picks boolean DEFAULT true NOT NULL,
    post_game_summary boolean DEFAULT true NOT NULL,
    show_on_overlay boolean DEFAULT true NOT NULL,
    champ_pool character varying(400) DEFAULT ''::character varying NOT NULL,
    notes character varying(600) DEFAULT ''::character varying NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    voice_enabled boolean DEFAULT false NOT NULL,
    voice_id character varying(60) DEFAULT ''::character varying NOT NULL,
    voice_kinds character varying(60) DEFAULT 'my_turn,final,postgame'::character varying NOT NULL,
    briefing boolean DEFAULT true NOT NULL,
    tilt_check boolean DEFAULT false NOT NULL,
    lobby_comments boolean DEFAULT true NOT NULL,
    daily_goal character varying(200) DEFAULT ''::character varying NOT NULL,
    goal_set_at timestamp with time zone,
    predictions_enabled boolean DEFAULT false NOT NULL,
    prediction_start_points integer DEFAULT 1000 NOT NULL,
    prediction_close_minutes integer DEFAULT 5 NOT NULL,
    chat_kinds character varying(60) DEFAULT 'final,postgame'::character varying NOT NULL,
    voice_engine character varying(20) DEFAULT 'standard'::character varying NOT NULL,
    last_briefing_at timestamp with time zone,
    coach_memory text DEFAULT ''::text NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: lol_coach_settings_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.lol_coach_settings_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: lol_coach_settings_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.lol_coach_settings_id_seq OWNED BY public.lol_coach_settings.id;


--
-- Name: lol_prediction_bets; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.lol_prediction_bets (
    id bigint NOT NULL,
    prediction_id bigint NOT NULL,
    viewer character varying(100) NOT NULL,
    side character varying(5) NOT NULL,
    amount integer NOT NULL,
    payout bigint DEFAULT 0 NOT NULL,
    placed_at timestamp with time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: lol_prediction_bets_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.lol_prediction_bets_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: lol_prediction_bets_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.lol_prediction_bets_id_seq OWNED BY public.lol_prediction_bets.id;


--
-- Name: lol_prediction_points; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.lol_prediction_points (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    viewer character varying(100) NOT NULL,
    points bigint DEFAULT 0 NOT NULL,
    correct integer DEFAULT 0 NOT NULL,
    total integer DEFAULT 0 NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: lol_prediction_points_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.lol_prediction_points_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: lol_prediction_points_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.lol_prediction_points_id_seq OWNED BY public.lol_prediction_points.id;


--
-- Name: lol_predictions; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.lol_predictions (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    game_key character varying(120) NOT NULL,
    champion character varying(40),
    opened_at timestamp with time zone DEFAULT now() NOT NULL,
    closes_at timestamp with time zone NOT NULL,
    resolved_at timestamp with time zone,
    result character varying(10),
    pool_win bigint DEFAULT 0 NOT NULL,
    pool_loss bigint DEFAULT 0 NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: lol_predictions_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.lol_predictions_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: lol_predictions_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.lol_predictions_id_seq OWNED BY public.lol_predictions.id;


--
-- Name: mercadopago_connections; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.mercadopago_connections (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    channel_owner_id bigint NOT NULL,
    mp_user_id bigint NOT NULL,
    nickname character varying(200),
    site_id character varying(10) DEFAULT ''::character varying NOT NULL,
    currency character varying(10) DEFAULT ''::character varying NOT NULL,
    access_token text NOT NULL,
    refresh_token text DEFAULT ''::text NOT NULL,
    public_key character varying(200),
    live_mode boolean DEFAULT false NOT NULL,
    expires_at timestamp without time zone NOT NULL,
    status character varying(20) DEFAULT 'connected'::character varying NOT NULL,
    last_error character varying(500),
    connected_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    updated_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    test_mode boolean DEFAULT false NOT NULL,
    auth_mode character varying(10) DEFAULT 'oauth'::character varying NOT NULL,
    own_client_id character varying(100),
    own_client_secret text
);


--
-- Name: mercadopago_connections_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.mercadopago_connections_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: mercadopago_connections_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.mercadopago_connections_id_seq OWNED BY public.mercadopago_connections.id;


--
-- Name: mercadopago_payments; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.mercadopago_payments (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    channel_owner_id bigint NOT NULL,
    channel_name character varying(100) NOT NULL,
    external_reference character varying(64) NOT NULL,
    preference_id character varying(100),
    purpose character varying(20) DEFAULT 'tip'::character varying NOT NULL,
    donor_name character varying(100) NOT NULL,
    message character varying(500),
    amount numeric(12,2) NOT NULL,
    currency character varying(10) NOT NULL,
    local_amount numeric(14,2) NOT NULL,
    local_currency character varying(10) NOT NULL,
    rate numeric(18,8) NOT NULL,
    status character varying(30) DEFAULT 'created'::character varying NOT NULL,
    mp_payment_id bigint,
    tip_id integer,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    updated_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    gift_id bigint,
    test_mode boolean DEFAULT false NOT NULL,
    sound_button_id bigint
);


--
-- Name: mercadopago_payments_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.mercadopago_payments_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: mercadopago_payments_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.mercadopago_payments_id_seq OWNED BY public.mercadopago_payments.id;


--
-- Name: mercadopago_test_channels; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.mercadopago_test_channels (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    channel_owner_id bigint NOT NULL,
    created_by bigint NOT NULL,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL
);


--
-- Name: mercadopago_test_channels_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.mercadopago_test_channels_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: mercadopago_test_channels_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.mercadopago_test_channels_id_seq OWNED BY public.mercadopago_test_channels.id;


--
-- Name: micro_game_commands; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.micro_game_commands (
    "Id" bigint NOT NULL,
    channel_name character varying(100) NOT NULL,
    short_command character varying(100) NOT NULL,
    category_name character varying(500) NOT NULL,
    created_by character varying(100) NOT NULL,
    created_at timestamp with time zone NOT NULL,
    updated_at timestamp with time zone NOT NULL,
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: micro_game_commands_Id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

ALTER TABLE public.micro_game_commands ALTER COLUMN "Id" ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public."micro_game_commands_Id_seq"
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);


--
-- Name: moderation_command_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.moderation_command_configs (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    channel_name character varying(100) NOT NULL,
    settings jsonb DEFAULT '{}'::jsonb NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: moderation_command_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.moderation_command_configs_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: moderation_command_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.moderation_command_configs_id_seq OWNED BY public.moderation_command_configs.id;


--
-- Name: moderation_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.moderation_configs (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    channel_name character varying(100) NOT NULL,
    vip_immunity character varying(20) DEFAULT 'escalamiento'::character varying NOT NULL,
    sub_immunity character varying(20) DEFAULT 'escalamiento'::character varying NOT NULL,
    whitelist_users jsonb DEFAULT '[]'::jsonb NOT NULL,
    warning_message character varying(500) DEFAULT '⚠️ $(user), evita usar ese lenguaje. Strike $(strike)/5'::character varying NOT NULL,
    strike_expiration character varying(20) DEFAULT '15min'::character varying NOT NULL,
    strike1_action character varying(20) DEFAULT 'warning'::character varying NOT NULL,
    strike2_action character varying(20) DEFAULT 'timeout_1m'::character varying NOT NULL,
    strike3_action character varying(20) DEFAULT 'timeout_5m'::character varying NOT NULL,
    strike4_action character varying(20) DEFAULT 'timeout_10m'::character varying NOT NULL,
    strike5_action character varying(20) DEFAULT 'ban'::character varying NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    delete_message character varying(500) DEFAULT '🗑️ $(user), mensaje borrado por lenguaje inapropiado. Strike $(strike)/5'::character varying,
    timeout_message character varying(500) DEFAULT '⏱️ $(user), timeout aplicado por lenguaje inapropiado. Strike $(strike)/5'::character varying,
    ban_message character varying(500) DEFAULT '🔨 $(user), has sido baneado por lenguaje inapropiado. Strike $(strike)/5'::character varying,
    severo_message character varying(500) DEFAULT '🔨 $(user), has sido baneado por usar: $(word)'::character varying,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_strike_actions CHECK ((((strike1_action)::text = ANY (ARRAY[('warning'::character varying)::text, ('delete'::character varying)::text, ('timeout_30s'::character varying)::text, ('timeout_1m'::character varying)::text, ('timeout_5m'::character varying)::text, ('timeout_10m'::character varying)::text, ('timeout_30m'::character varying)::text, ('timeout_1h'::character varying)::text, ('ban'::character varying)::text])) AND ((strike2_action)::text = ANY (ARRAY[('warning'::character varying)::text, ('delete'::character varying)::text, ('timeout_30s'::character varying)::text, ('timeout_1m'::character varying)::text, ('timeout_5m'::character varying)::text, ('timeout_10m'::character varying)::text, ('timeout_30m'::character varying)::text, ('timeout_1h'::character varying)::text, ('ban'::character varying)::text])) AND ((strike3_action)::text = ANY (ARRAY[('warning'::character varying)::text, ('delete'::character varying)::text, ('timeout_30s'::character varying)::text, ('timeout_1m'::character varying)::text, ('timeout_5m'::character varying)::text, ('timeout_10m'::character varying)::text, ('timeout_30m'::character varying)::text, ('timeout_1h'::character varying)::text, ('ban'::character varying)::text])) AND ((strike4_action)::text = ANY (ARRAY[('warning'::character varying)::text, ('delete'::character varying)::text, ('timeout_30s'::character varying)::text, ('timeout_1m'::character varying)::text, ('timeout_5m'::character varying)::text, ('timeout_10m'::character varying)::text, ('timeout_30m'::character varying)::text, ('timeout_1h'::character varying)::text, ('ban'::character varying)::text])) AND ((strike5_action)::text = ANY (ARRAY[('warning'::character varying)::text, ('delete'::character varying)::text, ('timeout_30s'::character varying)::text, ('timeout_1m'::character varying)::text, ('timeout_5m'::character varying)::text, ('timeout_10m'::character varying)::text, ('timeout_30m'::character varying)::text, ('timeout_1h'::character varying)::text, ('ban'::character varying)::text])))),
    CONSTRAINT chk_strike_expiration CHECK (((strike_expiration)::text = ANY (ARRAY[('5min'::character varying)::text, ('10min'::character varying)::text, ('15min'::character varying)::text, ('30min'::character varying)::text, ('1hour'::character varying)::text, ('never'::character varying)::text]))),
    CONSTRAINT chk_sub_immunity CHECK (((sub_immunity)::text = ANY (ARRAY[('total'::character varying)::text, ('escalamiento'::character varying)::text]))),
    CONSTRAINT chk_vip_immunity CHECK (((vip_immunity)::text = ANY (ARRAY[('total'::character varying)::text, ('escalamiento'::character varying)::text])))
);


--
-- Name: moderation_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.moderation_configs_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: moderation_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.moderation_configs_id_seq OWNED BY public.moderation_configs.id;


--
-- Name: moderation_filters; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.moderation_filters (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    channel_name character varying(100) NOT NULL,
    filter_key character varying(30) NOT NULL,
    enabled boolean DEFAULT false NOT NULL,
    severity character varying(20) DEFAULT 'leve'::character varying NOT NULL,
    settings jsonb DEFAULT '{}'::jsonb NOT NULL,
    message character varying(500),
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_moderation_filter_severity CHECK (((severity)::text = ANY ((ARRAY['leve'::character varying, 'medio'::character varying, 'severo'::character varying])::text[])))
);


--
-- Name: moderation_filters_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.moderation_filters_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: moderation_filters_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.moderation_filters_id_seq OWNED BY public.moderation_filters.id;


--
-- Name: moderation_logs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.moderation_logs (
    id bigint NOT NULL,
    channel_name character varying(100) NOT NULL,
    username character varying(100) NOT NULL,
    detected_word character varying(500) NOT NULL,
    severity character varying(20) NOT NULL,
    action_taken character varying(50) NOT NULL,
    strike_level integer DEFAULT 0 NOT NULL,
    full_message text,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    user_id bigint NOT NULL,
    filter_key character varying(30) DEFAULT 'banned_words'::character varying NOT NULL,
    executed_by character varying(100),
    undone_at timestamp without time zone,
    undone_by character varying(100),
    target_user_id character varying(50),
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_log_severity CHECK (((severity)::text = ANY ((ARRAY['leve'::character varying, 'medio'::character varying, 'severo'::character varying, 'comando'::character varying])::text[])))
);


--
-- Name: moderation_logs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.moderation_logs_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: moderation_logs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.moderation_logs_id_seq OWNED BY public.moderation_logs.id;


--
-- Name: moderation_panic; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.moderation_panic (
    channel_name character varying(100) NOT NULL,
    user_id bigint NOT NULL,
    settings jsonb DEFAULT '{}'::jsonb NOT NULL,
    active boolean DEFAULT false NOT NULL,
    started_at timestamp without time zone,
    ends_at timestamp without time zone,
    triggered_by character varying(100),
    reason character varying(200),
    previous_chat_settings jsonb,
    shield_applied boolean DEFAULT false NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: multiview_layouts; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.multiview_layouts (
    id bigint NOT NULL,
    owner_user_id bigint NOT NULL,
    name character varying(60) NOT NULL,
    slots character varying(600) NOT NULL,
    layout character varying(10) DEFAULT 'grid'::character varying NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: multiview_layouts_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.multiview_layouts_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: multiview_layouts_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.multiview_layouts_id_seq OWNED BY public.multiview_layouts.id;


--
-- Name: now_playing_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.now_playing_configs (
    id integer NOT NULL,
    user_id bigint NOT NULL,
    channel_name character varying(100) NOT NULL,
    is_enabled boolean DEFAULT false NOT NULL,
    provider character varying(20) DEFAULT 'lastfm'::character varying NOT NULL,
    lastfm_username character varying(100),
    spotify_access_token text,
    spotify_refresh_token text,
    spotify_token_expires_at timestamp without time zone,
    polling_interval integer DEFAULT 5 NOT NULL,
    config_json jsonb DEFAULT '{}'::jsonb NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    spotify_slot_assigned boolean DEFAULT false NOT NULL,
    spotify_slot_assigned_at timestamp with time zone,
    spotify_slot_email character varying(255),
    spotify_slot_requested boolean DEFAULT false NOT NULL,
    spotify_is_premium boolean DEFAULT false NOT NULL,
    spotify_slot_requested_at timestamp with time zone,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    spotify_authorized_at timestamp with time zone,
    spotify_status character varying(20) DEFAULT 'ok'::character varying NOT NULL
);


--
-- Name: now_playing_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.now_playing_configs_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: now_playing_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.now_playing_configs_id_seq OWNED BY public.now_playing_configs.id;


--
-- Name: oauth_access_tokens; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.oauth_access_tokens (
    id uuid DEFAULT gen_random_uuid() NOT NULL,
    token character varying(64) NOT NULL,
    application_id uuid NOT NULL,
    user_id bigint NOT NULL,
    scopes text[] DEFAULT '{}'::text[] NOT NULL,
    expires_at timestamp without time zone NOT NULL,
    revoked boolean DEFAULT false NOT NULL,
    revoked_reason character varying(255),
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    ip_address character varying(45),
    user_agent character varying(500),
    was_pkce_used boolean DEFAULT false NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: oauth_applications; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.oauth_applications (
    id uuid DEFAULT gen_random_uuid() NOT NULL,
    owner_id bigint NOT NULL,
    name character varying(100) NOT NULL,
    description text,
    client_id character varying(50) NOT NULL,
    client_secret_hash character varying(255) NOT NULL,
    redirect_uris text[] DEFAULT '{}'::text[] NOT NULL,
    scopes text[] DEFAULT '{}'::text[] NOT NULL,
    icon_url character varying(500),
    website_url character varying(500),
    is_active boolean DEFAULT true NOT NULL,
    is_verified boolean DEFAULT false NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: oauth_app_stats; Type: VIEW; Schema: public; Owner: -
--

CREATE VIEW public.oauth_app_stats AS
 SELECT a.id AS app_id,
    a.name AS app_name,
    a.owner_id,
    a.client_id,
    a.is_active,
    a.is_verified,
    a.created_at,
    count(DISTINCT t.user_id) AS unique_users,
    count(t.id) AS total_tokens,
    count(t.id) FILTER (WHERE ((t.revoked = false) AND (t.expires_at > now()))) AS active_tokens,
    max(t.created_at) AS last_token_at
   FROM (public.oauth_applications a
     LEFT JOIN public.oauth_access_tokens t ON ((t.application_id = a.id)))
  GROUP BY a.id, a.name, a.owner_id, a.client_id, a.is_active, a.is_verified, a.created_at;


--
-- Name: oauth_authorization_codes; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.oauth_authorization_codes (
    id uuid DEFAULT gen_random_uuid() NOT NULL,
    code character varying(64) NOT NULL,
    application_id uuid NOT NULL,
    user_id bigint NOT NULL,
    scopes text[] DEFAULT '{}'::text[] NOT NULL,
    redirect_uri character varying(500) NOT NULL,
    code_challenge character varying(128),
    code_challenge_method character varying(10),
    state character varying(128),
    expires_at timestamp without time zone NOT NULL,
    used boolean DEFAULT false NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: oauth_refresh_tokens; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.oauth_refresh_tokens (
    id uuid DEFAULT gen_random_uuid() NOT NULL,
    token character varying(64) NOT NULL,
    access_token_id uuid NOT NULL,
    expires_at timestamp without time zone NOT NULL,
    revoked boolean DEFAULT false NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    used_at timestamp without time zone,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: personal_page_click_stats; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.personal_page_click_stats (
    page_id bigint NOT NULL,
    day date NOT NULL,
    target character varying(60) NOT NULL,
    clicks integer DEFAULT 0 NOT NULL,
    CONSTRAINT personal_page_click_stats_clicks_check CHECK ((clicks >= 0))
);


--
-- Name: personal_page_daily_stats; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.personal_page_daily_stats (
    page_id bigint NOT NULL,
    day date NOT NULL,
    visits integer DEFAULT 0 NOT NULL,
    CONSTRAINT personal_page_daily_stats_visits_check CHECK ((visits >= 0))
);


--
-- Name: personal_page_domains; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.personal_page_domains (
    domain character varying(253) NOT NULL,
    kind character varying(10) NOT NULL,
    note character varying(300) DEFAULT ''::character varying NOT NULL,
    created_by bigint,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT personal_page_domains_kind_check CHECK (((kind)::text = ANY ((ARRAY['adult'::character varying, 'blocked'::character varying])::text[])))
);


--
-- Name: personal_page_handle_appeals; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.personal_page_handle_appeals (
    id bigint NOT NULL,
    handle character varying(25) NOT NULL,
    requester_user_id bigint NOT NULL,
    requester_channel_user_id bigint NOT NULL,
    message character varying(1000) NOT NULL,
    status character varying(12) DEFAULT 'pending'::character varying NOT NULL,
    review_note character varying(1000) DEFAULT ''::character varying NOT NULL,
    reviewed_by bigint,
    reviewed_at timestamp with time zone,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT personal_page_handle_appeals_status_check CHECK (((status)::text = ANY ((ARRAY['pending'::character varying, 'rejected'::character varying, 'transferred'::character varying, 'withdrawn'::character varying])::text[])))
);


--
-- Name: personal_page_handle_appeals_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

ALTER TABLE public.personal_page_handle_appeals ALTER COLUMN id ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public.personal_page_handle_appeals_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);


--
-- Name: personal_page_handle_history; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.personal_page_handle_history (
    id bigint NOT NULL,
    page_id bigint NOT NULL,
    handle character varying(25) NOT NULL,
    valid_until timestamp with time zone NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL
);


--
-- Name: personal_page_handle_history_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

ALTER TABLE public.personal_page_handle_history ALTER COLUMN id ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public.personal_page_handle_history_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);


--
-- Name: personal_page_reports; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.personal_page_reports (
    id bigint NOT NULL,
    page_id bigint NOT NULL,
    reporter_user_id bigint NOT NULL,
    reason character varying(20) NOT NULL,
    detail character varying(1000) DEFAULT ''::character varying NOT NULL,
    link_id character varying(40) DEFAULT ''::character varying NOT NULL,
    link_url character varying(500) DEFAULT ''::character varying NOT NULL,
    status character varying(10) DEFAULT 'open'::character varying NOT NULL,
    resolution character varying(20) DEFAULT ''::character varying NOT NULL,
    review_note character varying(1000) DEFAULT ''::character varying NOT NULL,
    reviewed_by bigint,
    reviewed_at timestamp with time zone,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT personal_page_reports_reason_check CHECK (((reason)::text = ANY ((ARRAY['adult_unmarked'::character varying, 'scam'::character varying, 'impersonation'::character varying, 'hate'::character varying, 'copyright'::character varying, 'other'::character varying])::text[]))),
    CONSTRAINT personal_page_reports_resolution_check CHECK (((resolution)::text = ANY ((ARRAY[''::character varying, 'hidden'::character varying, 'forced_adult'::character varying, 'domain_blocked'::character varying])::text[]))),
    CONSTRAINT personal_page_reports_status_check CHECK (((status)::text = ANY ((ARRAY['open'::character varying, 'resolved'::character varying, 'dismissed'::character varying])::text[])))
);


--
-- Name: personal_page_reports_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

ALTER TABLE public.personal_page_reports ALTER COLUMN id ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public.personal_page_reports_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);


--
-- Name: personal_page_reserved_handles; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.personal_page_reserved_handles (
    handle character varying(25) NOT NULL,
    note character varying(300) DEFAULT ''::character varying NOT NULL,
    created_by bigint,
    created_at timestamp with time zone DEFAULT now() NOT NULL
);


--
-- Name: personal_pages; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.personal_pages (
    id bigint NOT NULL,
    channel_user_id bigint NOT NULL,
    handle character varying(25) NOT NULL,
    handle_changed_at timestamp with time zone,
    draft jsonb DEFAULT '{}'::jsonb NOT NULL,
    published jsonb,
    published_at timestamp with time zone,
    status character varying(12) DEFAULT 'active'::character varying NOT NULL,
    hidden_reason character varying(500) DEFAULT ''::character varying NOT NULL,
    needs_new_handle boolean DEFAULT false NOT NULL,
    revision bigint DEFAULT 1 NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    forced_adult boolean DEFAULT false NOT NULL,
    CONSTRAINT personal_pages_handle_check CHECK (((handle)::text ~ '^[a-z0-9][a-z0-9_-]{1,23}[a-z0-9]$'::text)),
    CONSTRAINT personal_pages_status_check CHECK (((status)::text = ANY ((ARRAY['active'::character varying, 'hidden'::character varying])::text[])))
);


--
-- Name: personal_pages_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

ALTER TABLE public.personal_pages ALTER COLUMN id ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public.personal_pages_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);


--
-- Name: pet_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.pet_configs (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    is_enabled boolean DEFAULT true NOT NULL,
    config_json jsonb DEFAULT '{}'::jsonb NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: pet_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.pet_configs_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: pet_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.pet_configs_id_seq OWNED BY public.pet_configs.id;


--
-- Name: pet_seen_chatters; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.pet_seen_chatters (
    channel_user_id bigint NOT NULL,
    chatter_login character varying(100) NOT NULL,
    first_seen_at timestamp with time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: plan_entitlements; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.plan_entitlements (
    plan_id bigint NOT NULL,
    capability_key character varying(80) NOT NULL,
    value numeric
);


--
-- Name: plan_prices; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.plan_prices (
    plan_id bigint NOT NULL,
    period_months smallint NOT NULL,
    price_usd numeric(10,2) NOT NULL,
    active boolean DEFAULT true NOT NULL,
    CONSTRAINT plan_prices_period_months_check CHECK ((period_months = ANY (ARRAY[1, 3, 6, 9, 12]))),
    CONSTRAINT plan_prices_price_usd_check CHECK ((price_usd >= (0)::numeric))
);


--
-- Name: plans; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.plans (
    id bigint NOT NULL,
    key character varying(40) NOT NULL,
    name character varying(80) NOT NULL,
    sort integer DEFAULT 0 NOT NULL,
    is_public boolean DEFAULT false NOT NULL,
    is_internal boolean DEFAULT false NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL
);


--
-- Name: plans_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.plans_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: plans_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.plans_id_seq OWNED BY public.plans.id;


--
-- Name: platform_approved_emails; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.platform_approved_emails (
    email character varying(254) NOT NULL,
    approved_at timestamp with time zone DEFAULT now() NOT NULL,
    approved_by character varying(100) DEFAULT ''::character varying NOT NULL,
    note character varying(200)
);


--
-- Name: platform_billing_emails; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.platform_billing_emails (
    id bigint NOT NULL,
    tenant_id bigint NOT NULL,
    sent_at timestamp with time zone DEFAULT now() NOT NULL
);


--
-- Name: platform_billing_emails_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.platform_billing_emails_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: platform_billing_emails_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.platform_billing_emails_id_seq OWNED BY public.platform_billing_emails.id;


--
-- Name: platform_mail_settings; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.platform_mail_settings (
    id integer DEFAULT 1 NOT NULL,
    provider character varying(10) DEFAULT 'resend'::character varying NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_by character varying(254),
    CONSTRAINT platform_mail_settings_id_check CHECK ((id = 1)),
    CONSTRAINT platform_mail_settings_provider_check CHECK (((provider)::text = ANY ((ARRAY['resend'::character varying, 'smtp'::character varying])::text[])))
);


--
-- Name: platform_signups; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.platform_signups (
    id bigint NOT NULL,
    email character varying(254) NOT NULL,
    slug character varying(30) NOT NULL,
    project_name character varying(80) NOT NULL,
    locale character varying(5) DEFAULT 'es'::character varying NOT NULL,
    token_hash character varying(64) NOT NULL,
    ip_hash character varying(64) NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    expires_at timestamp with time zone NOT NULL,
    used_at timestamp with time zone,
    tenant_id bigint,
    purpose character varying(10) DEFAULT 'signup'::character varying NOT NULL,
    user_id bigint
);


--
-- Name: platform_signups_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.platform_signups_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: platform_signups_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.platform_signups_id_seq OWNED BY public.platform_signups.id;


--
-- Name: platform_waitlist; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.platform_waitlist (
    id bigint NOT NULL,
    email character varying(254) NOT NULL,
    use_case character varying(24) DEFAULT 'other'::character varying NOT NULL,
    platform character varying(12) DEFAULT ''::character varying NOT NULL,
    locale character varying(5) DEFAULT 'es'::character varying NOT NULL,
    confirm_token_hash character varying(64) DEFAULT ''::character varying NOT NULL,
    confirmed_at timestamp with time zone,
    last_email_at timestamp with time zone,
    ip_hash character varying(64) DEFAULT ''::character varying NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL
);


--
-- Name: platform_waitlist_emails; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.platform_waitlist_emails (
    id bigint NOT NULL,
    sent_at timestamp with time zone DEFAULT now() NOT NULL
);


--
-- Name: platform_waitlist_emails_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.platform_waitlist_emails_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: platform_waitlist_emails_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.platform_waitlist_emails_id_seq OWNED BY public.platform_waitlist_emails.id;


--
-- Name: platform_waitlist_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.platform_waitlist_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: platform_waitlist_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.platform_waitlist_id_seq OWNED BY public.platform_waitlist.id;


--
-- Name: platform_webhook_events; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.platform_webhook_events (
    id bigint NOT NULL,
    provider character varying(12) DEFAULT 'culqi'::character varying NOT NULL,
    received_at timestamp with time zone DEFAULT now() NOT NULL,
    body text NOT NULL,
    result character varying(200)
);


--
-- Name: platform_webhook_events_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.platform_webhook_events_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: platform_webhook_events_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.platform_webhook_events_id_seq OWNED BY public.platform_webhook_events.id;


--
-- Name: player_card_instances; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.player_card_instances (
    id bigint NOT NULL,
    card_id uuid NOT NULL,
    owner_account_id bigint NOT NULL,
    level smallint DEFAULT 0 NOT NULL,
    origin character varying(10) NOT NULL,
    catalog_value integer DEFAULT 0 NOT NULL,
    status character varying(30) DEFAULT 'active'::character varying NOT NULL,
    pending_target_level smallint,
    payment_amount_due integer,
    payment_deadline_at timestamp without time zone,
    source_pull_id bigint,
    acquired_at timestamp without time zone DEFAULT now() NOT NULL,
    destroyed_at timestamp without time zone,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    upgrade_used boolean DEFAULT false NOT NULL,
    attempt_started_at timestamp without time zone,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_pci_level CHECK (((level >= 0) AND (level <= 10))),
    CONSTRAINT chk_pci_origin CHECK (((origin)::text = ANY ((ARRAY['claimed'::character varying, 'pulled'::character varying, 'free_pack'::character varying])::text[]))),
    CONSTRAINT chk_pci_pending_level CHECK (((pending_target_level IS NULL) OR ((pending_target_level >= 0) AND (pending_target_level <= 10)))),
    CONSTRAINT chk_pci_status CHECK (((status)::text = ANY ((ARRAY['active'::character varying, 'grading_in_progress'::character varying, 'frozen_pending_payment'::character varying, 'destroyed'::character varying])::text[])))
);


--
-- Name: player_card_instances_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.player_card_instances_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: player_card_instances_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.player_card_instances_id_seq OWNED BY public.player_card_instances.id;


--
-- Name: player_pack_inventory; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.player_pack_inventory (
    id bigint NOT NULL,
    owner_account_id bigint NOT NULL,
    sobre_tier_id integer NOT NULL,
    purchased_at timestamp without time zone DEFAULT now() NOT NULL,
    price_paid integer NOT NULL,
    is_free boolean DEFAULT false NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_ppi_price CHECK ((price_paid >= 0))
);


--
-- Name: player_pack_inventory_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.player_pack_inventory_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: player_pack_inventory_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.player_pack_inventory_id_seq OWNED BY public.player_pack_inventory.id;


--
-- Name: player_pity_counter; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.player_pity_counter (
    owner_account_id bigint NOT NULL,
    cards_since_last_sr_plus integer DEFAULT 0 NOT NULL,
    last_reset_at timestamp without time zone,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: player_queue_channels; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.player_queue_channels (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    channel_owner_id bigint NOT NULL,
    is_open boolean DEFAULT false NOT NULL,
    active_mode_id bigint,
    match_counter integer DEFAULT 0 NOT NULL,
    missing_roles jsonb DEFAULT '[]'::jsonb NOT NULL,
    settings jsonb DEFAULT '{}'::jsonb NOT NULL,
    opened_at timestamp without time zone,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    updated_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    twitch_reward_id character varying(64),
    kick_reward_id character varying(64),
    overlay_show_promo boolean DEFAULT true NOT NULL
);


--
-- Name: player_queue_channels_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.player_queue_channels_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: player_queue_channels_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.player_queue_channels_id_seq OWNED BY public.player_queue_channels.id;


--
-- Name: player_queue_designs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.player_queue_designs (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    channel_owner_id bigint NOT NULL,
    name character varying(60) NOT NULL,
    is_active boolean DEFAULT false NOT NULL,
    data jsonb DEFAULT '{}'::jsonb NOT NULL,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    updated_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL
);


--
-- Name: player_queue_designs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.player_queue_designs_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: player_queue_designs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.player_queue_designs_id_seq OWNED BY public.player_queue_designs.id;


--
-- Name: player_queue_entries; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.player_queue_entries (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    channel_owner_id bigint NOT NULL,
    platform character varying(10) NOT NULL,
    platform_user_id character varying(64) NOT NULL,
    login character varying(100) NOT NULL,
    display_name character varying(100) NOT NULL,
    game_account character varying(100),
    role character varying(30),
    prioritized boolean DEFAULT false NOT NULL,
    source character varying(10) DEFAULT 'command'::character varying NOT NULL,
    redemption_id character varying(64),
    redemption_state character varying(12),
    status character varying(12) DEFAULT 'waiting'::character varying NOT NULL,
    sort_key bigint DEFAULT 0 NOT NULL,
    games_this_turn smallint DEFAULT 0 NOT NULL,
    missed_calls smallint DEFAULT 0 NOT NULL,
    joined_at timestamp without time zone NOT NULL,
    called_at timestamp without time zone,
    call_deadline timestamp without time zone,
    started_at timestamp without time zone,
    ended_at timestamp without time zone,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    updated_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    redemption_reward_id character varying(64),
    redemption_tries smallint DEFAULT 0 NOT NULL
);


--
-- Name: player_queue_entries_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.player_queue_entries_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: player_queue_entries_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.player_queue_entries_id_seq OWNED BY public.player_queue_entries.id;


--
-- Name: player_queue_modes; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.player_queue_modes (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    channel_owner_id bigint NOT NULL,
    game character varying(30) DEFAULT 'lol'::character varying NOT NULL,
    template_key character varying(30),
    name character varying(50) NOT NULL,
    slots smallint DEFAULT 1 NOT NULL,
    uses_roles boolean DEFAULT false NOT NULL,
    roles jsonb DEFAULT '[]'::jsonb NOT NULL,
    asks_game_account boolean DEFAULT false NOT NULL,
    sort_order smallint DEFAULT 0 NOT NULL,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    updated_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL
);


--
-- Name: player_queue_modes_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.player_queue_modes_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: player_queue_modes_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.player_queue_modes_id_seq OWNED BY public.player_queue_modes.id;


--
-- Name: player_queue_plays; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.player_queue_plays (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    channel_owner_id bigint NOT NULL,
    platform character varying(10) NOT NULL,
    platform_user_id character varying(64) NOT NULL,
    login character varying(100) NOT NULL,
    display_name character varying(100) NOT NULL,
    mode_name character varying(50) NOT NULL,
    match_number integer NOT NULL,
    played_at timestamp without time zone NOT NULL
);


--
-- Name: player_queue_plays_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.player_queue_plays_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: player_queue_plays_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.player_queue_plays_id_seq OWNED BY public.player_queue_plays.id;


--
-- Name: player_queue_profiles; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.player_queue_profiles (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    channel_owner_id bigint NOT NULL,
    platform character varying(10) NOT NULL,
    platform_user_id character varying(64) NOT NULL,
    game character varying(30) NOT NULL,
    game_account character varying(100) NOT NULL,
    updated_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL
);


--
-- Name: player_queue_profiles_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.player_queue_profiles_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: player_queue_profiles_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.player_queue_profiles_id_seq OWNED BY public.player_queue_profiles.id;


--
-- Name: promo_channel_settings; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.promo_channel_settings (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    paused boolean DEFAULT false NOT NULL,
    disabled_pieces jsonb DEFAULT '[]'::jsonb NOT NULL,
    min_gap_seconds integer,
    hourly_cap_seconds integer,
    updated_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    cmd_enabled boolean DEFAULT false NOT NULL,
    cmd_name character varying(20) DEFAULT 'dpromo'::character varying NOT NULL,
    cmd_cooldown_seconds integer DEFAULT 10 NOT NULL,
    cmd_min_role character varying(12) DEFAULT 'moderator'::character varying NOT NULL,
    trigger_start_enabled boolean DEFAULT false NOT NULL,
    trigger_start_piece_id bigint,
    trigger_start_delay_seconds integer DEFAULT 10 NOT NULL,
    trigger_raid_enabled boolean DEFAULT false NOT NULL,
    trigger_raid_piece_id bigint,
    trigger_raid_delay_seconds integer DEFAULT 10 NOT NULL,
    accept_third_party boolean DEFAULT false NOT NULL,
    commands_mode text DEFAULT 'auto'::text NOT NULL,
    commands_pick text DEFAULT '[]'::text NOT NULL,
    custom_variables text DEFAULT '{}'::text NOT NULL,
    CONSTRAINT promo_channel_settings_cmd_cooldown_seconds_check CHECK (((cmd_cooldown_seconds >= 0) AND (cmd_cooldown_seconds <= 600))),
    CONSTRAINT promo_channel_settings_cmd_min_role_check CHECK (((cmd_min_role)::text = ANY ((ARRAY['moderator'::character varying, 'vip'::character varying, 'subscriber'::character varying, 'everyone'::character varying])::text[]))),
    CONSTRAINT promo_channel_settings_commands_mode_check CHECK ((commands_mode = ANY (ARRAY['auto'::text, 'pick'::text]))),
    CONSTRAINT promo_channel_settings_hourly_cap_seconds_check CHECK (((hourly_cap_seconds IS NULL) OR ((hourly_cap_seconds >= 0) AND (hourly_cap_seconds <= 3600)))),
    CONSTRAINT promo_channel_settings_min_gap_seconds_check CHECK (((min_gap_seconds IS NULL) OR ((min_gap_seconds >= 0) AND (min_gap_seconds <= 3600)))),
    CONSTRAINT promo_channel_settings_trigger_raid_delay_seconds_check CHECK (((trigger_raid_delay_seconds >= 0) AND (trigger_raid_delay_seconds <= 120))),
    CONSTRAINT promo_channel_settings_trigger_start_delay_seconds_check CHECK (((trigger_start_delay_seconds >= 0) AND (trigger_start_delay_seconds <= 120)))
);


--
-- Name: promo_channel_settings_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.promo_channel_settings_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: promo_channel_settings_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.promo_channel_settings_id_seq OWNED BY public.promo_channel_settings.id;


--
-- Name: promo_own_card_counts; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.promo_own_card_counts (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    card_id bigint NOT NULL,
    day date NOT NULL,
    views integer DEFAULT 0 NOT NULL,
    seconds integer DEFAULT 0 NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    clicks integer DEFAULT 0 NOT NULL
);


--
-- Name: promo_own_card_counts_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.promo_own_card_counts_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: promo_own_card_counts_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.promo_own_card_counts_id_seq OWNED BY public.promo_own_card_counts.id;


--
-- Name: promo_own_cards; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.promo_own_cards (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    title character varying(80) DEFAULT ''::character varying NOT NULL,
    body character varying(200) DEFAULT ''::character varying NOT NULL,
    icon character varying(40),
    link_url character varying(500),
    show_qr boolean DEFAULT false NOT NULL,
    zone character varying(40) DEFAULT 'corner'::character varying NOT NULL,
    template_id bigint,
    duration_seconds integer DEFAULT 8 NOT NULL,
    interval_minutes integer DEFAULT 10 NOT NULL,
    is_enabled boolean DEFAULT true NOT NULL,
    hidden_by_admin boolean DEFAULT false NOT NULL,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    updated_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    image_media_id integer,
    image_url character varying(300),
    own_template_id bigint,
    CONSTRAINT promo_own_cards_duration_seconds_check CHECK (((duration_seconds >= 3) AND (duration_seconds <= 60))),
    CONSTRAINT promo_own_cards_interval_minutes_check CHECK (((interval_minutes >= 1) AND (interval_minutes <= 240)))
);


--
-- Name: promo_own_cards_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.promo_own_cards_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: promo_own_cards_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.promo_own_cards_id_seq OWNED BY public.promo_own_cards.id;


--
-- Name: promo_own_templates; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.promo_own_templates (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    name character varying(60) DEFAULT ''::character varying NOT NULL,
    zone character varying(40) DEFAULT 'corner'::character varying NOT NULL,
    design jsonb DEFAULT '{}'::jsonb NOT NULL,
    source_template_id bigint,
    hidden_by_admin boolean DEFAULT false NOT NULL,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    updated_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: promo_own_templates_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.promo_own_templates_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: promo_own_templates_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.promo_own_templates_id_seq OWNED BY public.promo_own_templates.id;


--
-- Name: promo_piece_daily; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.promo_piece_daily (
    piece_id bigint NOT NULL,
    day date NOT NULL,
    views integer DEFAULT 0 NOT NULL,
    seconds bigint DEFAULT 0 NOT NULL,
    clicks bigint DEFAULT 0 NOT NULL,
    live_views integer DEFAULT 0 NOT NULL,
    viewers_sum bigint DEFAULT 0 NOT NULL
);


--
-- Name: promo_piece_overrides; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.promo_piece_overrides (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    piece_id bigint NOT NULL,
    duration_seconds integer,
    template_id bigint,
    scale_percent integer,
    updated_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    own_template_id bigint,
    CONSTRAINT promo_piece_overrides_duration_seconds_check CHECK (((duration_seconds IS NULL) OR ((duration_seconds >= 1) AND (duration_seconds <= 300)))),
    CONSTRAINT promo_piece_overrides_scale_percent_check CHECK (((scale_percent IS NULL) OR ((scale_percent >= 20) AND (scale_percent <= 300))))
);


--
-- Name: promo_piece_overrides_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.promo_piece_overrides_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: promo_piece_overrides_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.promo_piece_overrides_id_seq OWNED BY public.promo_piece_overrides.id;


--
-- Name: promo_pieces; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.promo_pieces (
    id bigint NOT NULL,
    kind character varying(24) DEFAULT 'news'::character varying NOT NULL,
    origin character varying(12) DEFAULT 'bot'::character varying NOT NULL,
    title_es character varying(120) DEFAULT ''::character varying NOT NULL,
    title_en character varying(120) DEFAULT ''::character varying NOT NULL,
    body_es character varying(300) DEFAULT ''::character varying NOT NULL,
    body_en character varying(300) DEFAULT ''::character varying NOT NULL,
    link_url character varying(500),
    show_qr boolean DEFAULT false NOT NULL,
    image_url character varying(500),
    icon character varying(40),
    template_id bigint,
    zone character varying(40) DEFAULT 'corner'::character varying NOT NULL,
    priority integer DEFAULT 0 NOT NULL,
    weight integer DEFAULT 1 NOT NULL,
    duration_seconds integer DEFAULT 8 NOT NULL,
    starts_at timestamp with time zone,
    ends_at timestamp with time zone,
    platforms character varying(8) DEFAULT 'all'::character varying NOT NULL,
    only_channels character varying(500),
    status character varying(12) DEFAULT 'draft'::character varying NOT NULL,
    sort_order integer DEFAULT 0 NOT NULL,
    created_by bigint,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    is_pinned boolean DEFAULT false NOT NULL,
    advertiser_name character varying(80),
    advertiser_note character varying(500),
    CONSTRAINT promo_pieces_kind_check CHECK (((kind)::text = ANY ((ARRAY['commands'::character varying, 'module'::character varying, 'qr'::character varying, 'news'::character varying, 'credits'::character varying, 'community'::character varying, 'emergency'::character varying])::text[]))),
    CONSTRAINT promo_pieces_origin_check CHECK (((origin)::text = ANY ((ARRAY['bot'::character varying, 'tercero'::character varying])::text[]))),
    CONSTRAINT promo_pieces_platforms_check CHECK (((platforms)::text = ANY ((ARRAY['all'::character varying, 'twitch'::character varying, 'kick'::character varying])::text[]))),
    CONSTRAINT promo_pieces_status_check CHECK (((status)::text = ANY ((ARRAY['draft'::character varying, 'published'::character varying])::text[])))
);


--
-- Name: promo_pieces_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.promo_pieces_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: promo_pieces_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.promo_pieces_id_seq OWNED BY public.promo_pieces.id;


--
-- Name: promo_settings; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.promo_settings (
    id bigint NOT NULL,
    min_gap_seconds integer DEFAULT 60 NOT NULL,
    hourly_cap_seconds integer DEFAULT 600 NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    min_duration_seconds integer DEFAULT 5 NOT NULL,
    max_duration_seconds integer DEFAULT 60 NOT NULL,
    min_scale_percent integer DEFAULT 60 NOT NULL,
    max_scale_percent integer DEFAULT 150 NOT NULL,
    max_zone_margin integer DEFAULT 600 NOT NULL,
    bot_per_own integer DEFAULT 0 NOT NULL,
    own_min_interval_minutes integer DEFAULT 5 NOT NULL,
    one_at_a_time boolean DEFAULT true NOT NULL,
    free_min_interval_minutes integer DEFAULT 15 NOT NULL,
    free_min_duration_seconds integer DEFAULT 10 NOT NULL,
    commands_auto_count integer DEFAULT 5 NOT NULL,
    commands_excluded text DEFAULT '["dstart","dpause","dplay","dreset","dstop","dtimer","so","raffle","setrango","rankup","rankdown","win","loss"]'::text NOT NULL,
    own_tpl_max_width integer DEFAULT 1920 NOT NULL,
    own_tpl_max_height integer DEFAULT 1080 NOT NULL,
    own_tpl_max_elements integer DEFAULT 30 NOT NULL,
    own_tpl_max_kb integer DEFAULT 64 NOT NULL,
    free_lock_canvas_percent integer DEFAULT 60 NOT NULL,
    free_lock_title_px integer DEFAULT 20 NOT NULL,
    free_lock_qr_px integer DEFAULT 64 NOT NULL,
    free_lock_link_px integer DEFAULT 16 NOT NULL,
    CONSTRAINT promo_settings_bot_per_own_check CHECK (((bot_per_own >= 0) AND (bot_per_own <= 10))),
    CONSTRAINT promo_settings_commands_auto_count_check CHECK (((commands_auto_count >= 1) AND (commands_auto_count <= 10))),
    CONSTRAINT promo_settings_free_lock_canvas_percent_check CHECK (((free_lock_canvas_percent >= 10) AND (free_lock_canvas_percent <= 100))),
    CONSTRAINT promo_settings_free_lock_link_px_check CHECK (((free_lock_link_px >= 6) AND (free_lock_link_px <= 200))),
    CONSTRAINT promo_settings_free_lock_qr_px_check CHECK (((free_lock_qr_px >= 16) AND (free_lock_qr_px <= 600))),
    CONSTRAINT promo_settings_free_lock_title_px_check CHECK (((free_lock_title_px >= 6) AND (free_lock_title_px <= 200))),
    CONSTRAINT promo_settings_free_min_duration_seconds_check CHECK (((free_min_duration_seconds >= 3) AND (free_min_duration_seconds <= 60))),
    CONSTRAINT promo_settings_free_min_interval_minutes_check CHECK (((free_min_interval_minutes >= 5) AND (free_min_interval_minutes <= 240))),
    CONSTRAINT promo_settings_max_duration_seconds_check CHECK (((max_duration_seconds >= 1) AND (max_duration_seconds <= 300))),
    CONSTRAINT promo_settings_max_scale_percent_check CHECK (((max_scale_percent >= 20) AND (max_scale_percent <= 300))),
    CONSTRAINT promo_settings_max_zone_margin_check CHECK (((max_zone_margin >= 0) AND (max_zone_margin <= 1000))),
    CONSTRAINT promo_settings_min_duration_seconds_check CHECK (((min_duration_seconds >= 1) AND (min_duration_seconds <= 300))),
    CONSTRAINT promo_settings_min_scale_percent_check CHECK (((min_scale_percent >= 20) AND (min_scale_percent <= 300))),
    CONSTRAINT promo_settings_own_min_interval_minutes_check CHECK (((own_min_interval_minutes >= 1) AND (own_min_interval_minutes <= 240))),
    CONSTRAINT promo_settings_own_tpl_max_elements_check CHECK (((own_tpl_max_elements >= 1) AND (own_tpl_max_elements <= 60))),
    CONSTRAINT promo_settings_own_tpl_max_height_check CHECK (((own_tpl_max_height >= 40) AND (own_tpl_max_height <= 2160))),
    CONSTRAINT promo_settings_own_tpl_max_kb_check CHECK (((own_tpl_max_kb >= 8) AND (own_tpl_max_kb <= 96))),
    CONSTRAINT promo_settings_own_tpl_max_width_check CHECK (((own_tpl_max_width >= 100) AND (own_tpl_max_width <= 3840)))
);


--
-- Name: promo_template_overrides; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.promo_template_overrides (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    template_id bigint NOT NULL,
    style text DEFAULT '{}'::text NOT NULL,
    updated_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: promo_template_overrides_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.promo_template_overrides_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: promo_template_overrides_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.promo_template_overrides_id_seq OWNED BY public.promo_template_overrides.id;


--
-- Name: promo_templates; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.promo_templates (
    id bigint NOT NULL,
    key character varying(40) NOT NULL,
    name_es character varying(80) DEFAULT ''::character varying NOT NULL,
    name_en character varying(80) DEFAULT ''::character varying NOT NULL,
    zone character varying(40) DEFAULT 'corner'::character varying NOT NULL,
    is_enabled boolean DEFAULT true NOT NULL,
    sort_order integer DEFAULT 0 NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    design jsonb DEFAULT '{}'::jsonb NOT NULL
);


--
-- Name: promo_templates_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.promo_templates_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: promo_templates_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.promo_templates_id_seq OWNED BY public.promo_templates.id;


--
-- Name: promo_view_counts; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.promo_view_counts (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    piece_id bigint NOT NULL,
    day date NOT NULL,
    views integer DEFAULT 0 NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    seconds integer DEFAULT 0 NOT NULL,
    clicks integer DEFAULT 0 NOT NULL,
    live_views integer DEFAULT 0 NOT NULL,
    viewers_sum bigint DEFAULT 0 NOT NULL
);


--
-- Name: promo_view_counts_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.promo_view_counts_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: promo_view_counts_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.promo_view_counts_id_seq OWNED BY public.promo_view_counts.id;


--
-- Name: promo_zone_overrides; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.promo_zone_overrides (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    zone_key character varying(40) NOT NULL,
    anchor character varying(16) NOT NULL,
    margin_x integer NOT NULL,
    margin_y integer NOT NULL,
    updated_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT promo_zone_overrides_margin_x_check CHECK (((margin_x >= 0) AND (margin_x <= 1000))),
    CONSTRAINT promo_zone_overrides_margin_y_check CHECK (((margin_y >= 0) AND (margin_y <= 1000)))
);


--
-- Name: promo_zone_overrides_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.promo_zone_overrides_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: promo_zone_overrides_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.promo_zone_overrides_id_seq OWNED BY public.promo_zone_overrides.id;


--
-- Name: promo_zones; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.promo_zones (
    id bigint NOT NULL,
    key character varying(40) NOT NULL,
    name_es character varying(80) DEFAULT ''::character varying NOT NULL,
    name_en character varying(80) DEFAULT ''::character varying NOT NULL,
    anchor character varying(16) DEFAULT 'top-right'::character varying NOT NULL,
    margin_x integer DEFAULT 96 NOT NULL,
    margin_y integer DEFAULT 54 NOT NULL,
    is_enabled boolean DEFAULT true NOT NULL,
    sort_order integer DEFAULT 0 NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT promo_zones_anchor_check CHECK (((anchor)::text = ANY ((ARRAY['top-left'::character varying, 'top-center'::character varying, 'top-right'::character varying, 'middle-left'::character varying, 'center'::character varying, 'middle-right'::character varying, 'bottom-left'::character varying, 'bottom-center'::character varying, 'bottom-right'::character varying])::text[])))
);


--
-- Name: promo_zones_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.promo_zones_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: promo_zones_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.promo_zones_id_seq OWNED BY public.promo_zones.id;


--
-- Name: public_command_overrides; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.public_command_overrides (
    id integer NOT NULL,
    user_id bigint NOT NULL,
    category character varying(20) NOT NULL,
    command_key character varying(100) NOT NULL,
    hidden boolean DEFAULT false NOT NULL,
    public_description text,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: public_command_overrides_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.public_command_overrides_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: public_command_overrides_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.public_command_overrides_id_seq OWNED BY public.public_command_overrides.id;


--
-- Name: raffle_participants; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.raffle_participants (
    id integer NOT NULL,
    raffle_id integer NOT NULL,
    username character varying(100) NOT NULL,
    twitch_user_id bigint,
    tickets integer DEFAULT 1 NOT NULL,
    entry_method character varying(50) DEFAULT 'command'::character varying NOT NULL,
    metadata_json jsonb,
    joined_at timestamp without time zone DEFAULT now() NOT NULL,
    is_disqualified boolean DEFAULT false NOT NULL,
    disqualification_reason character varying(255),
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT raffle_participants_entry_method_check CHECK (((entry_method)::text = ANY (ARRAY[('command'::character varying)::text, ('automatic'::character varying)::text, ('bits'::character varying)::text, ('subscription'::character varying)::text, ('channelpoints'::character varying)::text, ('watchtime'::character varying)::text])))
);


--
-- Name: raffle_participants_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.raffle_participants_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: raffle_participants_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.raffle_participants_id_seq OWNED BY public.raffle_participants.id;


--
-- Name: raffle_winners; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.raffle_winners (
    id integer NOT NULL,
    raffle_id integer NOT NULL,
    participant_id integer NOT NULL,
    username character varying(100) NOT NULL,
    "position" integer NOT NULL,
    won_at timestamp without time zone DEFAULT now() NOT NULL,
    has_confirmed boolean DEFAULT false NOT NULL,
    confirmed_at timestamp without time zone,
    was_rerolled boolean DEFAULT false NOT NULL,
    reroll_reason character varying(255),
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: raffle_winners_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.raffle_winners_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: raffle_winners_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.raffle_winners_id_seq OWNED BY public.raffle_winners.id;


--
-- Name: raffles; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.raffles (
    id integer NOT NULL,
    channel_name character varying(100) NOT NULL,
    name character varying(200) NOT NULL,
    description character varying(500),
    winners_count integer DEFAULT 1 NOT NULL,
    status character varying(20) DEFAULT 'open'::character varying NOT NULL,
    config_json jsonb DEFAULT '{}'::jsonb NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    closed_at timestamp without time zone,
    drawn_at timestamp without time zone,
    created_by bigint NOT NULL,
    total_participants integer DEFAULT 0 NOT NULL,
    total_tickets integer DEFAULT 0 NOT NULL,
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT raffles_status_check CHECK (((status)::text = ANY (ARRAY[('open'::character varying)::text, ('closed'::character varying)::text, ('completed'::character varying)::text, ('cancelled'::character varying)::text])))
);


--
-- Name: raffles_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.raffles_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: raffles_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.raffles_id_seq OWNED BY public.raffles.id;


--
-- Name: rank_card_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.rank_card_configs (
    id bigint NOT NULL,
    guild_id text NOT NULL,
    config_json jsonb DEFAULT '{}'::jsonb NOT NULL,
    background_url text,
    template_id text DEFAULT 'default'::text,
    width integer DEFAULT 1400 NOT NULL,
    height integer DEFAULT 400 NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: rank_card_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.rank_card_configs_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: rank_card_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.rank_card_configs_id_seq OWNED BY public.rank_card_configs.id;


--
-- Name: rank_card_level_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.rank_card_level_configs (
    id bigint NOT NULL,
    guild_id text NOT NULL,
    level_min integer DEFAULT 0 NOT NULL,
    level_max integer,
    role_id bigint,
    config_json jsonb DEFAULT '{}'::jsonb NOT NULL,
    background_url text,
    template_id text DEFAULT 'default'::text,
    enabled boolean DEFAULT true NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: rank_card_level_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.rank_card_level_configs_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: rank_card_level_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.rank_card_level_configs_id_seq OWNED BY public.rank_card_level_configs.id;


--
-- Name: ruleta_command_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.ruleta_command_configs (
    id integer NOT NULL,
    user_id bigint NOT NULL,
    enabled boolean DEFAULT true NOT NULL,
    command_name character varying(50) DEFAULT '!ruleta'::character varying NOT NULL,
    chance_percent integer DEFAULT 17 NOT NULL,
    min_timeout_seconds integer DEFAULT 60 NOT NULL,
    max_timeout_seconds integer DEFAULT 60 NOT NULL,
    cooldown_global integer DEFAULT 10 NOT NULL,
    cooldown_user integer DEFAULT 30 NOT NULL,
    permission character varying(20) DEFAULT 'everyone'::character varying NOT NULL,
    allow_self_target boolean DEFAULT true NOT NULL,
    allow_target_moderators boolean DEFAULT false NOT NULL,
    use_self_messages boolean DEFAULT true NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    hit_messages jsonb DEFAULT '["🔫💥 BANG! @{shooter} le disparó a @{target} — {seconds}s de timeout"]'::jsonb NOT NULL,
    miss_messages jsonb DEFAULT '["🔫 *click* @{shooter} apuntó a @{target}... y sobrevivió"]'::jsonb NOT NULL,
    self_hit_messages jsonb DEFAULT '["🔫💥 @{shooter} se apuntó a sí mismo... BANG! {seconds}s de timeout"]'::jsonb NOT NULL,
    self_miss_messages jsonb DEFAULT '["🔫 @{shooter} se apuntó a sí mismo... *click* sobrevivió de milagro"]'::jsonb NOT NULL,
    protected_users jsonb DEFAULT '[]'::jsonb NOT NULL,
    blocked_users jsonb DEFAULT '[]'::jsonb NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: ruleta_command_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.ruleta_command_configs_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: ruleta_command_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.ruleta_command_configs_id_seq OWNED BY public.ruleta_command_configs.id;


--
-- Name: ruleta_mod_restores; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.ruleta_mod_restores (
    id integer NOT NULL,
    channel_login character varying(255) NOT NULL,
    target_username character varying(255) NOT NULL,
    expires_at timestamp without time zone NOT NULL,
    processed boolean DEFAULT false NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: ruleta_mod_restores_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.ruleta_mod_restores_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: ruleta_mod_restores_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.ruleta_mod_restores_id_seq OWNED BY public.ruleta_mod_restores.id;


--
-- Name: scripted_commands; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.scripted_commands (
    "Id" bigint NOT NULL,
    user_id bigint NOT NULL,
    channel_name character varying(100) NOT NULL,
    command_name character varying(100) NOT NULL,
    script_content text NOT NULL,
    is_active boolean DEFAULT true NOT NULL,
    created_at timestamp with time zone NOT NULL,
    updated_at timestamp with time zone NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: scripted_commands_Id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

ALTER TABLE public.scripted_commands ALTER COLUMN "Id" ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public."scripted_commands_Id_seq"
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);


--
-- Name: shoutout_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.shoutout_configs (
    id bigint NOT NULL,
    username character varying(100) NOT NULL,
    duration integer NOT NULL,
    cooldown integer NOT NULL,
    show_debug_timer boolean NOT NULL,
    shoutout_text character varying(500),
    text_lines jsonb NOT NULL,
    styles jsonb NOT NULL,
    layout jsonb NOT NULL,
    animation_type character varying(50) NOT NULL,
    animation_speed character varying(50) NOT NULL,
    text_outline_enabled boolean NOT NULL,
    text_outline_color character varying(50) NOT NULL,
    text_outline_width integer NOT NULL,
    container_border_enabled boolean NOT NULL,
    container_border_color character varying(50) NOT NULL,
    container_border_width integer NOT NULL,
    blacklist jsonb NOT NULL,
    whitelist jsonb NOT NULL,
    created_at timestamp with time zone NOT NULL,
    updated_at timestamp with time zone NOT NULL,
    user_id bigint NOT NULL,
    settings jsonb DEFAULT '{}'::jsonb NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: shoutout_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

ALTER TABLE public.shoutout_configs ALTER COLUMN id ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public.shoutout_configs_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);


--
-- Name: shoutout_history; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.shoutout_history (
    id bigint NOT NULL,
    channel_name character varying(100) NOT NULL,
    target_user character varying(100) NOT NULL,
    executed_by character varying(100) NOT NULL,
    clip_url character varying(500),
    clip_id character varying(100),
    clip_local_path character varying(500),
    profile_image_url character varying(500),
    game_name character varying(200),
    executed_at timestamp with time zone NOT NULL,
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: shoutout_history_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

ALTER TABLE public.shoutout_history ALTER COLUMN id ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public.shoutout_history_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);


--
-- Name: song_request_bans; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.song_request_bans (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    ban_type character varying(20) NOT NULL,
    value character varying(200) NOT NULL,
    label character varying(300) DEFAULT ''::character varying NOT NULL,
    created_by character varying(100),
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_song_request_bans_type CHECK (((ban_type)::text = ANY ((ARRAY['track'::character varying, 'author'::character varying, 'user'::character varying])::text[])))
);


--
-- Name: song_request_bans_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.song_request_bans_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: song_request_bans_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.song_request_bans_id_seq OWNED BY public.song_request_bans.id;


--
-- Name: song_request_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.song_request_configs (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    channel_name character varying(100) NOT NULL,
    enabled boolean DEFAULT false NOT NULL,
    requests_open boolean DEFAULT true NOT NULL,
    settings jsonb DEFAULT '{}'::jsonb NOT NULL,
    overlay_config jsonb DEFAULT '{}'::jsonb NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    is_paused boolean DEFAULT false NOT NULL,
    player_key character varying(64),
    volume integer DEFAULT 50 NOT NULL,
    fallback_cursor integer DEFAULT 0 NOT NULL,
    active_playlist_id bigint,
    is_stopped boolean DEFAULT false NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: song_request_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.song_request_configs_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: song_request_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.song_request_configs_id_seq OWNED BY public.song_request_configs.id;


--
-- Name: song_request_history; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.song_request_history (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    track_id bigint NOT NULL,
    requested_platform character varying(20),
    requested_by_login character varying(100),
    requested_by_name character varying(100),
    origin_source character varying(30),
    origin_url character varying(500),
    end_reason character varying(20) DEFAULT 'finished'::character varying NOT NULL,
    is_favorite boolean DEFAULT false NOT NULL,
    played_at timestamp with time zone DEFAULT now() NOT NULL,
    requested_at timestamp with time zone,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: song_request_history_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.song_request_history_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: song_request_history_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.song_request_history_id_seq OWNED BY public.song_request_history.id;


--
-- Name: song_request_listen_daily; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.song_request_listen_daily (
    playlist_id bigint NOT NULL,
    day date NOT NULL,
    listens integer DEFAULT 0 NOT NULL,
    seconds bigint DEFAULT 0 NOT NULL,
    web_requests integer DEFAULT 0 NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: song_request_listen_tracks; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.song_request_listen_tracks (
    playlist_id bigint NOT NULL,
    track_id bigint NOT NULL,
    day date NOT NULL,
    listens integer DEFAULT 0 NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: song_request_listen_unplayable; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.song_request_listen_unplayable (
    playlist_id bigint NOT NULL,
    track_id bigint NOT NULL,
    reports integer DEFAULT 1 NOT NULL,
    first_reported timestamp with time zone DEFAULT now() NOT NULL,
    last_reported timestamp with time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: song_request_listen_visitors; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.song_request_listen_visitors (
    playlist_id bigint NOT NULL,
    day date NOT NULL,
    visitor_id character varying(36) NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: song_request_pending; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.song_request_pending (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    playlist_id bigint,
    track_id bigint NOT NULL,
    requested_platform character varying(20) NOT NULL,
    requested_by_id character varying(100),
    requested_by_login character varying(100) NOT NULL,
    requested_by_name character varying(100) NOT NULL,
    reply_channel character varying(100),
    origin_source character varying(30),
    origin_url character varying(500),
    origin_title character varying(300),
    origin_artist character varying(200),
    origin_thumbnail_url character varying(500),
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: song_request_pending_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.song_request_pending_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: song_request_pending_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.song_request_pending_id_seq OWNED BY public.song_request_pending.id;


--
-- Name: song_request_playlist_items; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.song_request_playlist_items (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    track_id bigint NOT NULL,
    "position" integer NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    playlist_id bigint NOT NULL,
    added_by_platform character varying(10),
    added_by_id character varying(64),
    added_by_login character varying(100),
    added_by_name character varying(100),
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: song_request_playlist_items_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.song_request_playlist_items_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: song_request_playlist_items_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.song_request_playlist_items_id_seq OWNED BY public.song_request_playlist_items.id;


--
-- Name: song_request_playlist_votes; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.song_request_playlist_votes (
    id bigint NOT NULL,
    playlist_id bigint NOT NULL,
    item_id bigint NOT NULL,
    platform character varying(20) NOT NULL,
    login character varying(100) NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: song_request_playlist_votes_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.song_request_playlist_votes_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: song_request_playlist_votes_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.song_request_playlist_votes_id_seq OWNED BY public.song_request_playlist_votes.id;


--
-- Name: song_request_playlists; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.song_request_playlists (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    name character varying(60) NOT NULL,
    visibility character varying(10) DEFAULT 'private'::character varying NOT NULL,
    contribution character varying(10) DEFAULT 'owner'::character varying NOT NULL,
    is_fallback boolean DEFAULT false NOT NULL,
    shuffle boolean DEFAULT false NOT NULL,
    cursor integer DEFAULT 0 NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    requirements jsonb DEFAULT '{}'::jsonb NOT NULL,
    voting_enabled boolean DEFAULT false NOT NULL,
    sort_by_votes boolean DEFAULT false NOT NULL,
    share_code character varying(16) NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: song_request_playlists_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.song_request_playlists_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: song_request_playlists_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.song_request_playlists_id_seq OWNED BY public.song_request_playlists.id;


--
-- Name: song_request_queue; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.song_request_queue (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    track_id bigint NOT NULL,
    "position" integer NOT NULL,
    status character varying(20) DEFAULT 'queued'::character varying NOT NULL,
    requested_platform character varying(20) NOT NULL,
    requested_by_id character varying(100),
    requested_by_login character varying(100) NOT NULL,
    requested_by_name character varying(100) DEFAULT ''::character varying NOT NULL,
    origin_source character varying(30),
    origin_url character varying(500),
    origin_title character varying(300),
    origin_artist character varying(200),
    origin_thumbnail_url character varying(500),
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_song_request_queue_status CHECK (((status)::text = ANY ((ARRAY['queued'::character varying, 'playing'::character varying])::text[])))
);


--
-- Name: song_request_queue_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.song_request_queue_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: song_request_queue_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.song_request_queue_id_seq OWNED BY public.song_request_queue.id;


--
-- Name: song_request_tracks; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.song_request_tracks (
    id bigint NOT NULL,
    source character varying(30) NOT NULL,
    source_id character varying(100) NOT NULL,
    title character varying(300) DEFAULT ''::character varying NOT NULL,
    artist character varying(200) DEFAULT ''::character varying NOT NULL,
    author_id character varying(100),
    duration_seconds integer,
    view_count bigint,
    thumbnail_url character varying(500),
    availability character varying(30),
    live_status character varying(30),
    is_embeddable boolean DEFAULT true NOT NULL,
    age_restricted boolean DEFAULT false NOT NULL,
    resolved_at timestamp with time zone DEFAULT now() NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL
);


--
-- Name: song_request_tracks_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.song_request_tracks_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: song_request_tracks_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.song_request_tracks_id_seq OWNED BY public.song_request_tracks.id;


--
-- Name: song_request_trusted; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.song_request_trusted (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    platform character varying(20) NOT NULL,
    login character varying(100) NOT NULL,
    display_name character varying(100) NOT NULL,
    created_by character varying(100),
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: song_request_trusted_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.song_request_trusted_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: song_request_trusted_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.song_request_trusted_id_seq OWNED BY public.song_request_trusted.id;


--
-- Name: sound_alert_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.sound_alert_configs (
    id bigint NOT NULL,
    username character varying(100) NOT NULL,
    global_volume integer DEFAULT 70 NOT NULL,
    global_enabled boolean DEFAULT true NOT NULL,
    duration integer DEFAULT 10 NOT NULL,
    text_lines jsonb DEFAULT '[]'::jsonb NOT NULL,
    styles jsonb DEFAULT '{}'::jsonb NOT NULL,
    layout jsonb DEFAULT '{}'::jsonb NOT NULL,
    animation_type character varying(50) DEFAULT 'fade'::character varying NOT NULL,
    animation_speed character varying(50) DEFAULT 'normal'::character varying NOT NULL,
    text_outline_enabled boolean DEFAULT false NOT NULL,
    text_outline_color character varying(50) DEFAULT '#000000'::character varying NOT NULL,
    text_outline_width integer DEFAULT 2 NOT NULL,
    cooldown_ms integer DEFAULT 500 NOT NULL,
    created_at timestamp with time zone DEFAULT CURRENT_TIMESTAMP NOT NULL,
    updated_at timestamp with time zone DEFAULT CURRENT_TIMESTAMP NOT NULL,
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT sound_alert_configs_cooldown_ms_check CHECK ((cooldown_ms >= 0)),
    CONSTRAINT sound_alert_configs_duration_check CHECK (((duration >= 3) AND (duration <= 30))),
    CONSTRAINT sound_alert_configs_global_volume_check CHECK (((global_volume >= 0) AND (global_volume <= 100)))
);


--
-- Name: sound_alert_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.sound_alert_configs_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: sound_alert_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.sound_alert_configs_id_seq OWNED BY public.sound_alert_configs.id;


--
-- Name: sound_alert_files; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.sound_alert_files (
    id bigint NOT NULL,
    username character varying(100) NOT NULL,
    reward_id character varying(100) NOT NULL,
    reward_title character varying(200) NOT NULL,
    file_type character varying(20) NOT NULL,
    file_path character varying(500) NOT NULL,
    file_name character varying(255) NOT NULL,
    file_size bigint DEFAULT 0 NOT NULL,
    duration_seconds numeric(10,2) DEFAULT 0 NOT NULL,
    volume integer,
    enabled boolean DEFAULT true NOT NULL,
    play_count integer DEFAULT 0 NOT NULL,
    created_at timestamp with time zone DEFAULT CURRENT_TIMESTAMP NOT NULL,
    updated_at timestamp with time zone DEFAULT CURRENT_TIMESTAMP NOT NULL,
    image_path character varying(500),
    image_name character varying(255),
    is_system_file boolean DEFAULT false,
    user_id bigint NOT NULL,
    show_image boolean DEFAULT true NOT NULL,
    image_url character varying(1000),
    image_source character varying(20) DEFAULT 'upload'::character varying NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT sound_alert_files_file_type_check CHECK (((file_type)::text = ANY ((ARRAY['sound'::character varying, 'video'::character varying, 'image'::character varying])::text[]))),
    CONSTRAINT sound_alert_files_volume_check CHECK (((volume IS NULL) OR ((volume >= 0) AND (volume <= 100))))
);


--
-- Name: sound_alert_files_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.sound_alert_files_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: sound_alert_files_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.sound_alert_files_id_seq OWNED BY public.sound_alert_files.id;


--
-- Name: sound_alert_history; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.sound_alert_history (
    id bigint NOT NULL,
    channel_name character varying(100) NOT NULL,
    reward_id character varying(100) NOT NULL,
    reward_title character varying(200) NOT NULL,
    file_path character varying(500),
    redeemed_by character varying(100) NOT NULL,
    redeemed_by_id character varying(100),
    redeemed_at timestamp with time zone DEFAULT CURRENT_TIMESTAMP NOT NULL,
    played_successfully boolean DEFAULT true NOT NULL,
    error_message character varying(500),
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: sound_alert_history_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.sound_alert_history_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: sound_alert_history_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.sound_alert_history_id_seq OWNED BY public.sound_alert_history.id;


--
-- Name: sound_alert_reward_files; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.sound_alert_reward_files (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    reward_id character varying(100) NOT NULL,
    reward_title character varying(200) DEFAULT ''::character varying NOT NULL,
    media_file_id integer,
    system_file_path character varying(500),
    volume integer,
    enabled boolean DEFAULT true NOT NULL,
    image_path character varying(500),
    image_name character varying(255),
    show_image boolean DEFAULT true NOT NULL,
    image_url character varying(1000),
    image_source character varying(20) DEFAULT 'upload'::character varying NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_sound_alert_reward_files_exactly_one_source CHECK (((((media_file_id IS NOT NULL))::integer + ((system_file_path IS NOT NULL))::integer) = 1))
);


--
-- Name: sound_alert_reward_files_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.sound_alert_reward_files_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: sound_alert_reward_files_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.sound_alert_reward_files_id_seq OWNED BY public.sound_alert_reward_files.id;


--
-- Name: sound_board_bits_transactions; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.sound_board_bits_transactions (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    transaction_id character varying(100) NOT NULL,
    channel_owner_id bigint NOT NULL,
    channel_twitch_id character varying(20) NOT NULL,
    button_id bigint NOT NULL,
    button_name character varying(60) DEFAULT ''::character varying NOT NULL,
    viewer_id character varying(64) NOT NULL,
    viewer_login character varying(100),
    sku character varying(100) NOT NULL,
    bits integer NOT NULL,
    status character varying(10) DEFAULT 'pending'::character varying NOT NULL,
    reason character varying(20),
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    updated_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL
);


--
-- Name: sound_board_bits_transactions_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.sound_board_bits_transactions_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: sound_board_bits_transactions_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.sound_board_bits_transactions_id_seq OWNED BY public.sound_board_bits_transactions.id;


--
-- Name: sound_board_button_effects; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.sound_board_button_effects (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    button_id bigint NOT NULL,
    sound_id bigint NOT NULL,
    with_sound boolean DEFAULT false NOT NULL,
    volume smallint DEFAULT 80 NOT NULL,
    layer character varying(10) DEFAULT 'behind'::character varying NOT NULL,
    fit character varying(10) DEFAULT 'cover'::character varying NOT NULL
);


--
-- Name: sound_board_button_effects_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.sound_board_button_effects_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: sound_board_button_effects_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.sound_board_button_effects_id_seq OWNED BY public.sound_board_button_effects.id;


--
-- Name: sound_board_button_media; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.sound_board_button_media (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    button_id bigint NOT NULL,
    sound_id bigint NOT NULL,
    volume smallint DEFAULT 80 NOT NULL,
    sort_order smallint DEFAULT 0 NOT NULL
);


--
-- Name: sound_board_button_media_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.sound_board_button_media_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: sound_board_button_media_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.sound_board_button_media_id_seq OWNED BY public.sound_board_button_media.id;


--
-- Name: sound_board_button_rewards; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.sound_board_button_rewards (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    channel_owner_id bigint NOT NULL,
    button_id bigint NOT NULL,
    platform character varying(10) NOT NULL,
    reward_id character varying(64) NOT NULL,
    reward_title character varying(100) NOT NULL,
    board_id bigint NOT NULL
);


--
-- Name: sound_board_button_rewards_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.sound_board_button_rewards_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: sound_board_button_rewards_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.sound_board_button_rewards_id_seq OWNED BY public.sound_board_button_rewards.id;


--
-- Name: sound_board_buttons; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.sound_board_buttons (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    channel_owner_id bigint NOT NULL,
    board_id bigint NOT NULL,
    name character varying(60) NOT NULL,
    enabled boolean DEFAULT true NOT NULL,
    sort_order integer DEFAULT 0 NOT NULL,
    allowed_role character varying(20) DEFAULT 'everyone'::character varying NOT NULL,
    command character varying(40),
    command_enabled boolean DEFAULT true NOT NULL,
    tip_min numeric(10,2),
    bits_amount integer,
    cooldown_s integer DEFAULT 30 NOT NULL,
    user_cooldown_s integer DEFAULT 120 NOT NULL,
    per_stream_limit integer,
    volume smallint,
    settings jsonb DEFAULT '{}'::jsonb NOT NULL,
    thumbnail_path character varying(500),
    legacy_reward_file_id bigint,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    updated_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    extension_free boolean DEFAULT false NOT NULL
);


--
-- Name: sound_board_buttons_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.sound_board_buttons_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: sound_board_buttons_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.sound_board_buttons_id_seq OWNED BY public.sound_board_buttons.id;


--
-- Name: sound_board_channels; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.sound_board_channels (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    channel_owner_id bigint NOT NULL,
    enabled boolean DEFAULT false NOT NULL,
    active_board_id bigint,
    queue_paused boolean DEFAULT false NOT NULL,
    settings jsonb DEFAULT '{}'::jsonb NOT NULL,
    migrated_at timestamp without time zone,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    updated_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    access character varying(10)
);


--
-- Name: sound_board_channels_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.sound_board_channels_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: sound_board_channels_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.sound_board_channels_id_seq OWNED BY public.sound_board_channels.id;


--
-- Name: sound_board_plays; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.sound_board_plays (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    channel_owner_id bigint NOT NULL,
    button_id bigint,
    sound_id bigint,
    button_name character varying(60) NOT NULL,
    platform character varying(10) NOT NULL,
    via character varying(12) NOT NULL,
    viewer_id character varying(64),
    viewer_login character varying(100),
    amount numeric(10,2),
    currency character varying(10),
    status character varying(10) NOT NULL,
    reason character varying(20),
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    viewer_role character varying(10),
    viewer_role_exact boolean,
    wait_left_s integer,
    provider character varying(20)
);


--
-- Name: sound_board_plays_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.sound_board_plays_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: sound_board_plays_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.sound_board_plays_id_seq OWNED BY public.sound_board_plays.id;


--
-- Name: sound_board_queue_events; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.sound_board_queue_events (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    channel_owner_id bigint NOT NULL,
    action character varying(10) NOT NULL,
    via character varying(10) NOT NULL,
    platform character varying(10),
    actor_id character varying(64),
    actor_login character varying(100),
    affected integer DEFAULT 0 NOT NULL,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL
);


--
-- Name: sound_board_queue_events_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.sound_board_queue_events_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: sound_board_queue_events_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.sound_board_queue_events_id_seq OWNED BY public.sound_board_queue_events.id;


--
-- Name: sound_board_redemptions; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.sound_board_redemptions (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    channel_owner_id bigint NOT NULL,
    channel_user_id bigint NOT NULL,
    overlay_key character varying(100) NOT NULL,
    platform character varying(10) NOT NULL,
    redemption_id character varying(100) NOT NULL,
    reward_id character varying(64) NOT NULL,
    reward_title character varying(100) DEFAULT ''::character varying NOT NULL,
    button_id bigint NOT NULL,
    button_name character varying(60) DEFAULT ''::character varying NOT NULL,
    viewer_id character varying(64),
    viewer_login character varying(100) DEFAULT ''::character varying NOT NULL,
    state character varying(12) NOT NULL,
    reason character varying(20),
    alert_id character varying(40),
    play_id bigint,
    points_rule character varying(10) DEFAULT 'manual'::character varying NOT NULL,
    points character varying(10) DEFAULT 'none'::character varying NOT NULL,
    points_error character varying(20),
    tries integer DEFAULT 0 NOT NULL,
    due_at timestamp without time zone NOT NULL,
    expires_at timestamp without time zone NOT NULL,
    sent_at timestamp without time zone,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    updated_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL
);


--
-- Name: sound_board_redemptions_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.sound_board_redemptions_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: sound_board_redemptions_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.sound_board_redemptions_id_seq OWNED BY public.sound_board_redemptions.id;


--
-- Name: sound_boards; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.sound_boards (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    channel_owner_id bigint NOT NULL,
    name character varying(40) NOT NULL,
    sort_order smallint DEFAULT 0 NOT NULL,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    updated_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL
);


--
-- Name: sound_boards_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.sound_boards_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: sound_boards_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.sound_boards_id_seq OWNED BY public.sound_boards.id;


--
-- Name: sound_library_favorites; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.sound_library_favorites (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    user_id bigint NOT NULL,
    sound_id bigint NOT NULL,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL
);


--
-- Name: sound_library_favorites_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.sound_library_favorites_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: sound_library_favorites_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.sound_library_favorites_id_seq OWNED BY public.sound_library_favorites.id;


--
-- Name: sound_library_notices; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.sound_library_notices (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    channel_owner_id bigint NOT NULL,
    kind character varying(30) NOT NULL,
    sound_id bigint,
    report_id bigint,
    sound_name character varying(100) DEFAULT ''::character varying NOT NULL,
    detail jsonb DEFAULT '{}'::jsonb NOT NULL,
    seen_at timestamp without time zone,
    dm_status character varying(10) DEFAULT 'pending'::character varying NOT NULL,
    dm_at timestamp without time zone,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL
);


--
-- Name: sound_library_notices_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.sound_library_notices_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: sound_library_notices_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.sound_library_notices_id_seq OWNED BY public.sound_library_notices.id;


--
-- Name: sound_library_reports; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.sound_library_reports (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    sound_id bigint NOT NULL,
    kind character varying(10) NOT NULL,
    reason character varying(30) NOT NULL,
    detail text DEFAULT ''::text NOT NULL,
    reporter_user_id bigint,
    claimant_name character varying(100),
    claimant_email character varying(200),
    status character varying(20) DEFAULT 'open'::character varying NOT NULL,
    appeal_text text,
    appeal_deadline timestamp without time zone,
    decided_by bigint,
    decided_at timestamp without time zone,
    strike_expires_at timestamp without time zone,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    updated_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    original_url character varying(500),
    statement_at timestamp without time zone,
    confirm_token_hash character varying(64),
    confirm_expires_at timestamp without time zone,
    confirmed_at timestamp without time zone,
    ip_hash character varying(64),
    locale character varying(5),
    decision_email_at timestamp without time zone
);


--
-- Name: sound_library_reports_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.sound_library_reports_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: sound_library_reports_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.sound_library_reports_id_seq OWNED BY public.sound_library_reports.id;


--
-- Name: sound_library_settings; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.sound_library_settings (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    takedowns_enabled boolean DEFAULT false NOT NULL,
    takedown_max_per_email_day integer DEFAULT 3 NOT NULL,
    takedown_max_per_ip_day integer DEFAULT 10 NOT NULL,
    takedown_max_emails_day integer DEFAULT 40 NOT NULL,
    updated_by bigint,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    updated_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    report_max_per_user_day integer DEFAULT 10 NOT NULL,
    open_to_all boolean DEFAULT false NOT NULL
);


--
-- Name: sound_library_settings_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.sound_library_settings_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: sound_library_settings_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.sound_library_settings_id_seq OWNED BY public.sound_library_settings.id;


--
-- Name: sound_library_sounds; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.sound_library_sounds (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    origin character varying(10) NOT NULL,
    owner_user_id bigint,
    media_file_id integer,
    file_path character varying(500),
    media_type character varying(10) NOT NULL,
    name character varying(60) NOT NULL,
    category character varying(40),
    moods jsonb DEFAULT '[]'::jsonb NOT NULL,
    tags jsonb DEFAULT '[]'::jsonb NOT NULL,
    adult boolean DEFAULT false NOT NULL,
    visibility character varying(10) DEFAULT 'private'::character varying NOT NULL,
    status character varying(12) DEFAULT 'active'::character varying NOT NULL,
    duration_ms integer,
    size_bytes bigint,
    processed boolean DEFAULT false NOT NULL,
    rights_confirmed boolean DEFAULT false NOT NULL,
    license character varying(30),
    source_url character varying(500),
    plays_count integer DEFAULT 0 NOT NULL,
    adds_count integer DEFAULT 0 NOT NULL,
    favorites_count integer DEFAULT 0 NOT NULL,
    featured boolean DEFAULT false NOT NULL,
    published_at timestamp without time zone,
    removed_at timestamp without time zone,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    updated_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    CONSTRAINT ck_sound_library_sounds_source CHECK (((media_file_id IS NOT NULL) <> (file_path IS NOT NULL)))
);


--
-- Name: sound_library_sounds_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.sound_library_sounds_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: sound_library_sounds_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.sound_library_sounds_id_seq OWNED BY public.sound_library_sounds.id;


--
-- Name: sound_library_tags; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.sound_library_tags (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    kind character varying(10) NOT NULL,
    slug character varying(40) NOT NULL,
    name_es character varying(60) NOT NULL,
    name_en character varying(60) NOT NULL,
    sort_order smallint DEFAULT 0 NOT NULL,
    active boolean DEFAULT true NOT NULL,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL
);


--
-- Name: sound_library_tags_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.sound_library_tags_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: sound_library_tags_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.sound_library_tags_id_seq OWNED BY public.sound_library_tags.id;


--
-- Name: sound_library_terms_acceptances; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.sound_library_terms_acceptances (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    user_id bigint NOT NULL,
    channel_owner_id bigint NOT NULL,
    version character varying(20) NOT NULL,
    language character varying(5) DEFAULT 'es'::character varying NOT NULL,
    accepted_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL
);


--
-- Name: sound_library_terms_acceptances_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.sound_library_terms_acceptances_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: sound_library_terms_acceptances_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.sound_library_terms_acceptances_id_seq OWNED BY public.sound_library_terms_acceptances.id;


--
-- Name: speak_chat_config_history; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.speak_chat_config_history (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    channel_name character varying(100) NOT NULL,
    changed_by_user_id bigint DEFAULT 0 NOT NULL,
    changed_by_login character varying(100) DEFAULT ''::character varying NOT NULL,
    changes jsonb DEFAULT '[]'::jsonb NOT NULL,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: speak_chat_config_history_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.speak_chat_config_history_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: speak_chat_config_history_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.speak_chat_config_history_id_seq OWNED BY public.speak_chat_config_history.id;


--
-- Name: speak_chat_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.speak_chat_configs (
    id integer NOT NULL,
    user_id bigint NOT NULL,
    channel_name character varying(100) NOT NULL,
    is_enabled boolean DEFAULT false NOT NULL,
    config_json jsonb DEFAULT '{}'::jsonb NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: speak_chat_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.speak_chat_configs_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: speak_chat_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.speak_chat_configs_id_seq OWNED BY public.speak_chat_configs.id;


--
-- Name: speak_chat_usage_backup; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.speak_chat_usage_backup (
    id integer NOT NULL,
    user_id bigint NOT NULL,
    year integer NOT NULL,
    month integer NOT NULL,
    chars_used bigint DEFAULT 0 NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: speak_chat_usage_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.speak_chat_usage_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: speak_chat_usage_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.speak_chat_usage_id_seq OWNED BY public.speak_chat_usage_backup.id;


--
-- Name: speak_chat_usage_log; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.speak_chat_usage_log (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    channel_name character varying(100) NOT NULL,
    platform character varying(10) DEFAULT 'twitch'::character varying NOT NULL,
    username character varying(100) DEFAULT ''::character varying NOT NULL,
    rule_type character varying(20) DEFAULT ''::character varying NOT NULL,
    command character varying(100) DEFAULT ''::character varying NOT NULL,
    outcome character varying(30) NOT NULL,
    engine character varying(10) DEFAULT ''::character varying NOT NULL,
    voice character varying(100) DEFAULT ''::character varying NOT NULL,
    chars integer DEFAULT 0 NOT NULL,
    credits bigint,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: speak_chat_usage_log_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.speak_chat_usage_log_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: speak_chat_usage_log_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.speak_chat_usage_log_id_seq OWNED BY public.speak_chat_usage_log.id;


--
-- Name: stream_chat_activities; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.stream_chat_activities (
    id integer NOT NULL,
    channel_id character varying(255) NOT NULL,
    user_id character varying(255) NOT NULL,
    username character varying(100) NOT NULL,
    stream_id character varying(255),
    message_count integer DEFAULT 0 NOT NULL,
    last_message_at timestamp without time zone DEFAULT now() NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: stream_chat_activities_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.stream_chat_activities_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: stream_chat_activities_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.stream_chat_activities_id_seq OWNED BY public.stream_chat_activities.id;


--
-- Name: supporter_payments; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.supporter_payments (
    id integer NOT NULL,
    user_id bigint,
    twitch_login character varying(100),
    amount numeric(10,2) NOT NULL,
    currency character varying(10) DEFAULT 'USD'::character varying,
    paypal_order_id character varying(255),
    tier character varying(50),
    billing_type character varying(20),
    discount_code_id integer,
    payment_type character varying(20) DEFAULT 'tier'::character varying,
    captured_at timestamp without time zone DEFAULT now() NOT NULL,
    charged_amount numeric(10,2),
    charged_currency character varying(3),
    provider character varying(20),
    customer_email character varying(255),
    customer_name character varying(200),
    customer_country character varying(2),
    customer_doc_type character varying(30),
    customer_doc_number character varying(20),
    invoice_status character varying(20),
    invoice_document_id integer,
    invoice_type character varying(20),
    invoice_series character varying(10),
    invoice_number integer,
    invoice_error text,
    invoice_attempts integer DEFAULT 0 NOT NULL,
    invoice_last_attempt_at timestamp without time zone,
    prefer_factura boolean DEFAULT false NOT NULL,
    is_test boolean DEFAULT false NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: supporter_payments_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.supporter_payments_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: supporter_payments_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.supporter_payments_id_seq OWNED BY public.supporter_payments.id;


--
-- Name: supporters_page_config; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.supporters_page_config (
    id integer NOT NULL,
    config_json text DEFAULT '{}'::text NOT NULL,
    tiers_json text DEFAULT '[]'::text NOT NULL,
    updated_at timestamp with time zone DEFAULT now()
);


--
-- Name: supporters_page_config_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.supporters_page_config_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: supporters_page_config_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.supporters_page_config_id_seq OWNED BY public.supporters_page_config.id;


--
-- Name: system_admins; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.system_admins (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    username character varying(100) NOT NULL,
    role character varying(50) DEFAULT 'admin'::character varying NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: system_admins_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.system_admins_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: system_admins_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.system_admins_id_seq OWNED BY public.system_admins.id;


--
-- Name: system_settings; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.system_settings (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    bot_enabled boolean DEFAULT true NOT NULL,
    commands_enabled boolean DEFAULT true NOT NULL,
    command_cooldown integer DEFAULT 5 NOT NULL,
    timers_enabled boolean DEFAULT true NOT NULL,
    timer_min_messages integer DEFAULT 5 NOT NULL,
    auto_moderation_enabled boolean DEFAULT true NOT NULL,
    created_at timestamp with time zone NOT NULL,
    updated_at timestamp with time zone NOT NULL,
    timer_global_cooldown_seconds integer DEFAULT 30 NOT NULL,
    message_count_since_last_timer integer DEFAULT 0 NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: system_settings_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

ALTER TABLE public.system_settings ALTER COLUMN id ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public.system_settings_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);


--
-- Name: tcg_free_pack_claims; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tcg_free_pack_claims (
    owner_account_id bigint NOT NULL,
    sobre_tier_id integer NOT NULL,
    claimed_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tenant_addons; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tenant_addons (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    capability_key character varying(80) NOT NULL,
    value numeric,
    starts_at timestamp with time zone DEFAULT now() NOT NULL,
    ends_at timestamp with time zone,
    source character varying(10) DEFAULT 'purchase'::character varying NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT tenant_addons_source_check CHECK (((source)::text = ANY ((ARRAY['purchase'::character varying, 'gift'::character varying, 'pilot'::character varying])::text[])))
);


--
-- Name: tenant_addons_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tenant_addons_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tenant_addons_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tenant_addons_id_seq OWNED BY public.tenant_addons.id;


--
-- Name: tenant_autopay_attempts; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tenant_autopay_attempts (
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    cycle_ends timestamp with time zone NOT NULL,
    attempt smallint NOT NULL,
    status character varying(8) NOT NULL,
    error character varying(200),
    payment_id bigint,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT tenant_autopay_attempts_attempt_check CHECK (((attempt >= 1) AND (attempt <= 3))),
    CONSTRAINT tenant_autopay_attempts_status_check CHECK (((status)::text = ANY ((ARRAY['started'::character varying, 'paid'::character varying, 'failed'::character varying, 'review'::character varying])::text[])))
);


--
-- Name: tenant_billing_profile; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tenant_billing_profile (
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    legal_name character varying(200),
    country character varying(2),
    doc_type character varying(12),
    doc_number character varying(30),
    billing_email character varying(254),
    pay_mode character varying(6) DEFAULT 'manual'::character varying NOT NULL,
    culqi_customer_id character varying(80),
    culqi_card_id character varying(80),
    auto_enabled_at timestamp with time zone,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    card_last4 character varying(4),
    card_brand character varying(20),
    CONSTRAINT tenant_billing_profile_pay_mode_check CHECK (((pay_mode)::text = ANY ((ARRAY['manual'::character varying, 'auto'::character varying])::text[])))
);


--
-- Name: tenant_billing_reminders; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tenant_billing_reminders (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    ends_at timestamp with time zone NOT NULL,
    kind character varying(8) NOT NULL,
    sent_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT tenant_billing_reminders_kind_check CHECK (((kind)::text = ANY ((ARRAY['d7'::character varying, 'd3'::character varying, 'd1'::character varying, 'grace'::character varying])::text[])))
);


--
-- Name: tenant_billing_reminders_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tenant_billing_reminders_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tenant_billing_reminders_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tenant_billing_reminders_id_seq OWNED BY public.tenant_billing_reminders.id;


--
-- Name: tenant_buyer_mfa; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tenant_buyer_mfa (
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    user_id bigint NOT NULL,
    secret_enc text NOT NULL,
    enabled boolean DEFAULT false NOT NULL,
    enabled_at timestamp with time zone,
    last_step bigint DEFAULT 0 NOT NULL,
    failed_count integer DEFAULT 0 NOT NULL,
    locked_until timestamp with time zone,
    created_at timestamp with time zone DEFAULT now() NOT NULL
);


--
-- Name: tenant_buyer_recovery_codes; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tenant_buyer_recovery_codes (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    user_id bigint NOT NULL,
    code_hash character varying(64) NOT NULL,
    used_at timestamp with time zone,
    created_at timestamp with time zone DEFAULT now() NOT NULL
);


--
-- Name: tenant_buyer_recovery_codes_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tenant_buyer_recovery_codes_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tenant_buyer_recovery_codes_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tenant_buyer_recovery_codes_id_seq OWNED BY public.tenant_buyer_recovery_codes.id;


--
-- Name: tenant_credentials; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tenant_credentials (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    provider character varying(40) NOT NULL,
    kind character varying(40) NOT NULL,
    secret_enc text NOT NULL,
    key_version integer DEFAULT 1 NOT NULL,
    hint character varying(8),
    status character varying(16) DEFAULT 'pending'::character varying NOT NULL,
    last_validated_at timestamp with time zone,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL
);


--
-- Name: tenant_credentials_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tenant_credentials_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tenant_credentials_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tenant_credentials_id_seq OWNED BY public.tenant_credentials.id;


--
-- Name: tenant_entitlement_overrides; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tenant_entitlement_overrides (
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    capability_key character varying(80) NOT NULL,
    value numeric,
    reason character varying(200),
    source character varying(10) DEFAULT 'custom'::character varying NOT NULL,
    expires_at timestamp with time zone,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT tenant_entitlement_overrides_source_check CHECK (((source)::text = ANY ((ARRAY['custom'::character varying, 'gift'::character varying, 'pilot'::character varying])::text[])))
);


--
-- Name: tenant_invitations; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tenant_invitations (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    email character varying(254) NOT NULL,
    role character varying(12) DEFAULT 'admin'::character varying NOT NULL,
    token_hash character varying(64) NOT NULL,
    locale character varying(5) DEFAULT 'es'::character varying NOT NULL,
    invited_by bigint NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    expires_at timestamp with time zone NOT NULL,
    used_at timestamp with time zone,
    accepted_user_id bigint,
    cancelled_at timestamp with time zone,
    CONSTRAINT tenant_invitations_role_check CHECK (((role)::text = 'admin'::text))
);


--
-- Name: tenant_invitations_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tenant_invitations_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tenant_invitations_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tenant_invitations_id_seq OWNED BY public.tenant_invitations.id;


--
-- Name: tenant_keys; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tenant_keys (
    tenant_id bigint NOT NULL,
    version integer DEFAULT 1 NOT NULL,
    wrapped_key text NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL
);


--
-- Name: tenant_members; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tenant_members (
    tenant_id bigint NOT NULL,
    user_id bigint NOT NULL,
    role character varying(12) NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT tenant_members_role_check CHECK (((role)::text = ANY ((ARRAY['owner'::character varying, 'admin'::character varying, 'viewer'::character varying])::text[])))
);


--
-- Name: tenant_payments; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tenant_payments (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    purpose character varying(12) NOT NULL,
    plan_id bigint,
    capability_key character varying(80),
    period_months smallint NOT NULL,
    provider character varying(16) NOT NULL,
    provider_charge_id character varying(120),
    amount_usd numeric(10,2) NOT NULL,
    pen_per_usd numeric(10,4),
    amount_pen numeric(12,2),
    tax_treatment character varying(12) DEFAULT 'igv'::character varying NOT NULL,
    status character varying(10) DEFAULT 'pending'::character varying NOT NULL,
    is_test boolean DEFAULT false NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    paid_at timestamp with time zone,
    addons text[] DEFAULT '{}'::text[] NOT NULL,
    period_starts timestamp with time zone,
    period_ends timestamp with time zone,
    tax_country character varying(2),
    customer_name character varying(200),
    customer_doc_type character varying(12),
    customer_doc_number character varying(30),
    customer_email character varying(254),
    prefer_factura boolean DEFAULT false NOT NULL,
    invoice_status character varying(12),
    invoice_document_id integer,
    invoice_type character varying(12),
    invoice_series character varying(8),
    invoice_number integer,
    invoice_error text,
    invoice_attempts integer DEFAULT 0 NOT NULL,
    invoice_last_attempt_at timestamp with time zone,
    CONSTRAINT tenant_payments_amount_usd_check CHECK ((amount_usd >= (0)::numeric)),
    CONSTRAINT tenant_payments_period_months_check CHECK ((period_months = ANY (ARRAY[1, 3, 6, 9, 12]))),
    CONSTRAINT tenant_payments_provider_check CHECK (((provider)::text = ANY ((ARRAY['culqi'::character varying, 'paypal'::character varying, 'mercadopago'::character varying, 'manual'::character varying])::text[]))),
    CONSTRAINT tenant_payments_purpose_check CHECK (((purpose)::text = ANY ((ARRAY['plan'::character varying, 'addon'::character varying, 'renewal'::character varying])::text[]))),
    CONSTRAINT tenant_payments_status_check CHECK (((status)::text = ANY ((ARRAY['pending'::character varying, 'paid'::character varying, 'failed'::character varying, 'refunded'::character varying])::text[]))),
    CONSTRAINT tenant_payments_tax_treatment_check CHECK (((tax_treatment)::text = ANY ((ARRAY['igv'::character varying, 'export'::character varying])::text[])))
);


--
-- Name: tenant_payments_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tenant_payments_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tenant_payments_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tenant_payments_id_seq OWNED BY public.tenant_payments.id;


--
-- Name: tenant_provider_config; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tenant_provider_config (
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    provider character varying(40) NOT NULL,
    config jsonb DEFAULT '{}'::jsonb NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL
);


--
-- Name: tenant_subscriptions; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tenant_subscriptions (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    plan_id bigint NOT NULL,
    period_months smallint,
    status character varying(12) DEFAULT 'sandbox'::character varying NOT NULL,
    starts_at timestamp with time zone DEFAULT now() NOT NULL,
    ends_at timestamp with time zone,
    grace_until timestamp with time zone,
    sandbox_ends_at timestamp with time zone,
    suspended_reason character varying(200),
    tax_country character varying(2),
    tax_treatment character varying(10),
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT tenant_subscriptions_period_months_check CHECK ((period_months = ANY (ARRAY[1, 3, 6, 9, 12]))),
    CONSTRAINT tenant_subscriptions_status_check CHECK (((status)::text = ANY ((ARRAY['sandbox'::character varying, 'active'::character varying, 'past_due'::character varying, 'suspended'::character varying, 'cancelled'::character varying])::text[]))),
    CONSTRAINT tenant_subscriptions_tax_treatment_check CHECK (((tax_treatment)::text = ANY ((ARRAY['igv_18'::character varying, 'export_0'::character varying])::text[])))
);


--
-- Name: tenant_subscriptions_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tenant_subscriptions_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tenant_subscriptions_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tenant_subscriptions_id_seq OWNED BY public.tenant_subscriptions.id;


--
-- Name: tenants; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tenants (
    id bigint NOT NULL,
    slug character varying(40) NOT NULL,
    name character varying(120) NOT NULL,
    status character varying(12) DEFAULT 'active'::character varying NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    credentials_mode character varying(10) DEFAULT 'legacy'::character varying NOT NULL,
    CONSTRAINT tenants_status_check CHECK (((status)::text = ANY ((ARRAY['active'::character varying, 'suspended'::character varying, 'closed'::character varying])::text[])))
);


--
-- Name: tenants_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tenants_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tenants_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tenants_id_seq OWNED BY public.tenants.id;


--
-- Name: tier_features; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tier_features (
    id integer NOT NULL,
    tier character varying(20) NOT NULL,
    feature_key character varying(50) NOT NULL,
    feature_value character varying(255) NOT NULL,
    description text,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL
);


--
-- Name: tier_features_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tier_features_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tier_features_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tier_features_id_seq OWNED BY public.tier_features.id;


--
-- Name: tier_history; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tier_history (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    previous_tier character varying(20),
    new_tier character varying(20) NOT NULL,
    change_reason character varying(100),
    source character varying(50),
    source_reference character varying(255),
    changed_by bigint,
    changed_at timestamp with time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tier_history_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tier_history_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tier_history_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tier_history_id_seq OWNED BY public.tier_history.id;


--
-- Name: timer_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.timer_configs (
    id integer NOT NULL,
    user_id bigint NOT NULL,
    channel_name character varying(100) NOT NULL,
    default_duration integer DEFAULT 300 NOT NULL,
    auto_start boolean DEFAULT false NOT NULL,
    display_config jsonb DEFAULT '{}'::jsonb NOT NULL,
    progressbar_config jsonb DEFAULT '{}'::jsonb NOT NULL,
    style_config jsonb DEFAULT '{}'::jsonb NOT NULL,
    animation_config jsonb DEFAULT '{}'::jsonb NOT NULL,
    theme_config jsonb DEFAULT '{}'::jsonb NOT NULL,
    events_config jsonb DEFAULT '{}'::jsonb NOT NULL,
    commands_config jsonb DEFAULT '{}'::jsonb NOT NULL,
    alerts_config jsonb DEFAULT '{}'::jsonb NOT NULL,
    goal_config jsonb DEFAULT '{}'::jsonb NOT NULL,
    advanced_config jsonb DEFAULT '{}'::jsonb NOT NULL,
    history_config jsonb DEFAULT '{}'::jsonb NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    canvas_width integer DEFAULT 1000 NOT NULL,
    canvas_height integer DEFAULT 300 NOT NULL,
    time_zone character varying(100) DEFAULT 'UTC'::character varying,
    max_chances integer DEFAULT 0 NOT NULL,
    resurrection_message text,
    game_over_message text,
    widgets_config jsonb DEFAULT '{}'::jsonb NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: timer_configs_backup_tiers; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.timer_configs_backup_tiers (
    id integer,
    channel_name character varying(100),
    events_config jsonb,
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: timer_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.timer_configs_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: timer_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.timer_configs_id_seq OWNED BY public.timer_configs.id;


--
-- Name: timer_event_cooldowns; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.timer_event_cooldowns (
    id bigint NOT NULL,
    channel_name character varying(255) NOT NULL,
    event_type character varying(50) NOT NULL,
    user_id character varying(255) NOT NULL,
    user_name character varying(255),
    last_triggered_at timestamp with time zone NOT NULL,
    created_at timestamp with time zone DEFAULT CURRENT_TIMESTAMP,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: timer_event_cooldowns_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.timer_event_cooldowns_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: timer_event_cooldowns_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.timer_event_cooldowns_id_seq OWNED BY public.timer_event_cooldowns.id;


--
-- Name: timer_event_logs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.timer_event_logs (
    id integer NOT NULL,
    channel_name character varying(100) NOT NULL,
    event_type character varying(50) NOT NULL,
    username character varying(100) NOT NULL,
    user_id character varying(50),
    time_added integer NOT NULL,
    details character varying(500),
    event_data jsonb,
    occurred_at timestamp with time zone DEFAULT now() NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    timer_session_id integer,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: timer_event_logs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.timer_event_logs_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: timer_event_logs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.timer_event_logs_id_seq OWNED BY public.timer_event_logs.id;


--
-- Name: timer_happyhour; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.timer_happyhour (
    id integer NOT NULL,
    user_id bigint NOT NULL,
    name character varying(100) NOT NULL,
    description character varying(255),
    start_time time without time zone NOT NULL,
    end_time time without time zone NOT NULL,
    multiplier numeric(5,2) DEFAULT 2.0 NOT NULL,
    days_of_week jsonb DEFAULT '[true, true, true, true, true, true, true]'::jsonb NOT NULL,
    enabled boolean DEFAULT true NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    event_types jsonb,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    mode character varying(16) DEFAULT 'schedule'::character varying NOT NULL,
    start_after_seconds integer,
    end_after_seconds integer,
    duration_seconds integer,
    repeat_every_seconds integer,
    end_mode character varying(16) DEFAULT 'above'::character varying NOT NULL,
    latched_elapsed_seconds bigint
);


--
-- Name: timer_happyhour_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.timer_happyhour_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: timer_happyhour_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.timer_happyhour_id_seq OWNED BY public.timer_happyhour.id;


--
-- Name: timer_manual_happyhour; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.timer_manual_happyhour (
    id integer NOT NULL,
    user_id bigint NOT NULL,
    channel_name character varying(100) NOT NULL,
    multiplier double precision DEFAULT 2.0 NOT NULL,
    expires_at timestamp with time zone NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    event_types jsonb,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: timer_manual_happyhour_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.timer_manual_happyhour_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: timer_manual_happyhour_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.timer_manual_happyhour_id_seq OWNED BY public.timer_manual_happyhour.id;


--
-- Name: timer_media_files; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.timer_media_files (
    id integer NOT NULL,
    channel_name character varying(100) NOT NULL,
    file_type character varying(20) NOT NULL,
    file_path character varying(500) NOT NULL,
    file_name character varying(255) NOT NULL,
    file_size bigint NOT NULL,
    duration_seconds double precision,
    uploaded_at timestamp with time zone DEFAULT now() NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    original_file_name character varying(255) DEFAULT ''::character varying NOT NULL,
    category character varying(100),
    thumbnail_path character varying(500),
    usage_count integer DEFAULT 0 NOT NULL,
    updated_at timestamp without time zone,
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: timer_media_files_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.timer_media_files_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: timer_media_files_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.timer_media_files_id_seq OWNED BY public.timer_media_files.id;


--
-- Name: timer_schedules; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.timer_schedules (
    id integer NOT NULL,
    user_id bigint NOT NULL,
    name character varying(100) NOT NULL,
    reason character varying(255),
    start_time time without time zone NOT NULL,
    end_time time without time zone NOT NULL,
    days_of_week jsonb DEFAULT '[true, true, true, true, true, true, true]'::jsonb NOT NULL,
    enabled boolean DEFAULT true NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: timer_schedules_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.timer_schedules_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: timer_schedules_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.timer_schedules_id_seq OWNED BY public.timer_schedules.id;


--
-- Name: timer_session_backups; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.timer_session_backups (
    id integer NOT NULL,
    channel_name character varying(100) NOT NULL,
    remaining_seconds integer NOT NULL,
    total_elapsed_seconds integer NOT NULL,
    total_duration_at_snapshot integer NOT NULL,
    reason character varying(255),
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    timer_session_id integer,
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: timer_session_backups_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.timer_session_backups_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: timer_session_backups_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.timer_session_backups_id_seq OWNED BY public.timer_session_backups.id;


--
-- Name: timer_sessions; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.timer_sessions (
    id integer NOT NULL,
    channel_name character varying(100) NOT NULL,
    started_at timestamp with time zone NOT NULL,
    ended_at timestamp with time zone,
    initial_duration integer NOT NULL,
    total_added_time integer DEFAULT 0 NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: timer_sessions_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.timer_sessions_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: timer_sessions_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.timer_sessions_id_seq OWNED BY public.timer_sessions.id;


--
-- Name: timer_states; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.timer_states (
    id integer NOT NULL,
    channel_name character varying(100) NOT NULL,
    status character varying(20) DEFAULT 'stopped'::character varying NOT NULL,
    time_remaining integer DEFAULT 0 NOT NULL,
    total_time integer DEFAULT 0 NOT NULL,
    started_at timestamp with time zone,
    paused_at timestamp with time zone,
    stopped_at timestamp with time zone,
    elapsed_paused_time integer DEFAULT 0 NOT NULL,
    is_visible boolean DEFAULT false NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    current_session_id integer,
    used_chances integer DEFAULT 0 NOT NULL,
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: timer_states_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.timer_states_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: timer_states_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.timer_states_id_seq OWNED BY public.timer_states.id;


--
-- Name: timer_templates; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.timer_templates (
    id integer NOT NULL,
    user_id bigint NOT NULL,
    name character varying(100) NOT NULL,
    description character varying(255),
    icon character varying(10) DEFAULT '📋'::character varying NOT NULL,
    default_duration integer NOT NULL,
    auto_start boolean DEFAULT false NOT NULL,
    canvas_width integer DEFAULT 1000 NOT NULL,
    canvas_height integer DEFAULT 300 NOT NULL,
    display_config jsonb DEFAULT '{}'::jsonb NOT NULL,
    progressbar_config jsonb DEFAULT '{}'::jsonb NOT NULL,
    style_config jsonb DEFAULT '{}'::jsonb NOT NULL,
    animation_config jsonb DEFAULT '{}'::jsonb NOT NULL,
    theme_config jsonb DEFAULT '{}'::jsonb NOT NULL,
    events_config jsonb DEFAULT '{}'::jsonb NOT NULL,
    alerts_config jsonb DEFAULT '{}'::jsonb NOT NULL,
    goal_config jsonb DEFAULT '{}'::jsonb NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: timer_templates_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.timer_templates_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: timer_templates_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.timer_templates_id_seq OWNED BY public.timer_templates.id;


--
-- Name: timers; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.timers (
    id integer NOT NULL,
    channel_name character varying(100) NOT NULL,
    name character varying(100) NOT NULL,
    message character varying(500) NOT NULL,
    interval_minutes integer DEFAULT 0 NOT NULL,
    interval_messages integer DEFAULT 0 NOT NULL,
    stream_status character varying(20) DEFAULT 'online'::character varying NOT NULL,
    priority integer DEFAULT 1 NOT NULL,
    is_active boolean DEFAULT true NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    created_by bigint NOT NULL,
    last_executed_at timestamp without time zone,
    execution_count integer DEFAULT 0 NOT NULL,
    messages_since_last_execution integer DEFAULT 0 NOT NULL,
    category_name character varying(255),
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT timers_min_interval_messages CHECK ((interval_messages >= 5)),
    CONSTRAINT timers_min_interval_minutes CHECK ((interval_minutes >= 5))
);


--
-- Name: timers_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.timers_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: timers_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.timers_id_seq OWNED BY public.timers.id;


--
-- Name: tips_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tips_configs (
    id integer NOT NULL,
    user_id bigint NOT NULL,
    channel_name character varying(100) NOT NULL,
    is_enabled boolean DEFAULT false NOT NULL,
    paypal_email character varying(500),
    paypal_connected boolean DEFAULT false NOT NULL,
    currency character varying(10) DEFAULT 'USD'::character varying NOT NULL,
    min_amount numeric(10,2) DEFAULT 1.00 NOT NULL,
    max_amount numeric(10,2) DEFAULT 500.00 NOT NULL,
    suggested_amounts character varying(100) DEFAULT '5,10,25,50,100'::character varying NOT NULL,
    page_title character varying(200) DEFAULT 'Support My Stream!'::character varying NOT NULL,
    page_description character varying(1000),
    page_accent_color character varying(50) DEFAULT '#9146FF'::character varying NOT NULL,
    page_background_image character varying(500),
    alert_config jsonb DEFAULT '{}'::jsonb NOT NULL,
    timer_integration_enabled boolean DEFAULT false NOT NULL,
    seconds_per_currency integer DEFAULT 60 NOT NULL,
    max_message_length integer DEFAULT 255 NOT NULL,
    cooldown_seconds integer DEFAULT 0 NOT NULL,
    bad_words_filter boolean DEFAULT true NOT NULL,
    require_message boolean DEFAULT false NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    alert_mode character varying(20) DEFAULT 'timer'::character varying,
    basic_alert_sound character varying(500),
    basic_alert_volume integer DEFAULT 80,
    basic_alert_duration integer DEFAULT 5000,
    basic_alert_animation character varying(20) DEFAULT 'fade'::character varying,
    basic_alert_message character varying(500) DEFAULT '¡{donorName} donó {amount}! {message}'::character varying,
    basic_alert_tts jsonb,
    basic_alert_overlay jsonb,
    tips_alert_config jsonb,
    time_unit character varying(20) DEFAULT 'seconds'::character varying NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tips_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tips_configs_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tips_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tips_configs_id_seq OWNED BY public.tips_configs.id;


--
-- Name: tips_history; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tips_history (
    id integer NOT NULL,
    channel_name character varying(100) NOT NULL,
    donor_name character varying(100) NOT NULL,
    donor_email character varying(255),
    amount numeric(10,2) NOT NULL,
    currency character varying(10) DEFAULT 'USD'::character varying NOT NULL,
    message character varying(500),
    paypal_transaction_id character varying(100),
    status character varying(50) DEFAULT 'completed'::character varying NOT NULL,
    time_added integer DEFAULT 0 NOT NULL,
    alert_shown boolean DEFAULT false NOT NULL,
    donated_at timestamp with time zone DEFAULT now() NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    payment_provider character varying(20) DEFAULT 'paypal'::character varying NOT NULL
);


--
-- Name: tips_history_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tips_history_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tips_history_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tips_history_id_seq OWNED BY public.tips_history.id;


--
-- Name: title_game_sync_settings; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.title_game_sync_settings (
    user_id bigint NOT NULL,
    enabled boolean DEFAULT false NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: title_history; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.title_history (
    id bigint NOT NULL,
    channel_login character varying(100) NOT NULL,
    title character varying(500) NOT NULL,
    changed_by character varying(100) NOT NULL,
    changed_at timestamp with time zone NOT NULL,
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: title_history_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

ALTER TABLE public.title_history ALTER COLUMN id ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public.title_history_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);


--
-- Name: tournament_blue_shell_rules; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_blue_shell_rules (
    id bigint NOT NULL,
    tournament_edition_id bigint NOT NULL,
    cooldown_by_rank jsonb DEFAULT '[]'::jsonb NOT NULL,
    reverse_chance_by_rank jsonb DEFAULT '[]'::jsonb NOT NULL,
    max_inventory smallint DEFAULT 3 NOT NULL,
    throw_block_window_minutes smallint DEFAULT 15 NOT NULL,
    disable_last_n_hours smallint DEFAULT 48 NOT NULL,
    daily_drop_enabled boolean DEFAULT false NOT NULL,
    daily_drop_challenge_template character varying(500),
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tournament_blue_shell_rules_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tournament_blue_shell_rules_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tournament_blue_shell_rules_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tournament_blue_shell_rules_id_seq OWNED BY public.tournament_blue_shell_rules.id;


--
-- Name: tournament_call_applications; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_call_applications (
    id bigint NOT NULL,
    identity_key character varying(80) NOT NULL,
    user_id bigint NOT NULL,
    channel_user_id bigint NOT NULL,
    kind character varying(20) NOT NULL,
    display_name text NOT NULL,
    channel_url text NOT NULL,
    avatar_url text DEFAULT ''::text NOT NULL,
    contact character varying(254) NOT NULL,
    notes character varying(1500) DEFAULT ''::character varying NOT NULL,
    contribution_type character varying(20) DEFAULT ''::character varying NOT NULL,
    amount numeric(18,2),
    currency character varying(3) DEFAULT ''::character varying NOT NULL,
    public_listing boolean DEFAULT false NOT NULL,
    uses_bot boolean DEFAULT false NOT NULL,
    will_stream boolean DEFAULT false NOT NULL,
    accepted_at timestamp with time zone NOT NULL,
    rules_snapshot jsonb NOT NULL,
    status character varying(20) DEFAULT 'pending'::character varying NOT NULL,
    review_note character varying(1000) DEFAULT ''::character varying NOT NULL,
    reviewed_at timestamp with time zone,
    reviewed_by bigint,
    revision bigint DEFAULT 1 NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    origin character varying(20) DEFAULT 'form'::character varying NOT NULL,
    custody_accepted_at timestamp with time zone,
    custody_notice_version character varying(64) DEFAULT ''::character varying NOT NULL,
    public_offer boolean DEFAULT false NOT NULL,
    CONSTRAINT ck_call_application_contribution CHECK ((((kind)::text = 'participant'::text) OR (((contribution_type)::text = ANY ((ARRAY['money'::character varying, 'giftcard'::character varying, 'vbucks'::character varying])::text[])) AND (amount > (0)::numeric) AND ((((contribution_type)::text = 'vbucks'::text) AND (amount = trunc(amount)) AND ((currency)::text = ''::text)) OR (((contribution_type)::text = ANY ((ARRAY['money'::character varying, 'giftcard'::character varying])::text[])) AND ((currency)::text ~ '^[A-Z]{3}$'::text)))))),
    CONSTRAINT ck_call_application_origin CHECK (((origin)::text = ANY ((ARRAY['form'::character varying, 'payment'::character varying])::text[]))),
    CONSTRAINT tournament_call_applications_kind_check CHECK (((kind)::text = ANY ((ARRAY['participant'::character varying, 'collaborator'::character varying])::text[]))),
    CONSTRAINT tournament_call_applications_status_check CHECK (((status)::text = ANY ((ARRAY['pending'::character varying, 'approved'::character varying, 'rejected'::character varying, 'withdrawn'::character varying])::text[])))
);


--
-- Name: tournament_call_applications_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

ALTER TABLE public.tournament_call_applications ALTER COLUMN id ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public.tournament_call_applications_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);


--
-- Name: tournament_call_contribution_events; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_call_contribution_events (
    id bigint NOT NULL,
    contribution_id bigint NOT NULL,
    actor_id bigint,
    action character varying(40) NOT NULL,
    snapshot jsonb NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL
);


--
-- Name: tournament_call_contribution_events_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

ALTER TABLE public.tournament_call_contribution_events ALTER COLUMN id ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public.tournament_call_contribution_events_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);


--
-- Name: tournament_call_contributions; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_call_contributions (
    id bigint NOT NULL,
    reference character varying(150) NOT NULL,
    payment_id integer,
    payment_reference character varying(300) DEFAULT ''::character varying NOT NULL,
    application_id bigint,
    donor_name character varying(100) NOT NULL,
    channel_url text DEFAULT ''::text NOT NULL,
    description_es character varying(600) NOT NULL,
    description_en character varying(600) NOT NULL,
    kind character varying(20) NOT NULL,
    currency character varying(3) DEFAULT ''::character varying NOT NULL,
    gross_amount numeric(18,2),
    received_amount numeric(18,2),
    prize_amount numeric(18,2),
    custodian character varying(150) DEFAULT ''::character varying NOT NULL,
    delivered_by character varying(150) DEFAULT ''::character varying NOT NULL,
    evidence character varying(1500) DEFAULT ''::character varying NOT NULL,
    public_identity boolean DEFAULT false NOT NULL,
    consent_evidence character varying(1000) DEFAULT ''::character varying NOT NULL,
    status character varying(20) DEFAULT 'pending'::character varying NOT NULL,
    confirmed_at timestamp with time zone,
    confirmed_by bigint,
    revision bigint DEFAULT 1 NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    CONSTRAINT tournament_call_contributions_check CHECK (((((kind)::text = 'item'::text) AND ((currency)::text = ''::text)) OR (((kind)::text = ANY ((ARRAY['money'::character varying, 'giftcard'::character varying])::text[])) AND ((currency)::text ~ '^[A-Z]{3}$'::text)))),
    CONSTRAINT tournament_call_contributions_check1 CHECK (((prize_amount IS NULL) OR ((prize_amount > (0)::numeric) AND (received_amount IS NOT NULL) AND (prize_amount <= received_amount)))),
    CONSTRAINT tournament_call_contributions_check2 CHECK ((((kind)::text <> 'item'::text) OR (((received_amount IS NULL) OR (received_amount = trunc(received_amount))) AND ((prize_amount IS NULL) OR (prize_amount = trunc(prize_amount)))))),
    CONSTRAINT tournament_call_contributions_check3 CHECK (((NOT public_identity) OR ((consent_evidence)::text <> ''::text))),
    CONSTRAINT tournament_call_contributions_check4 CHECK ((((status)::text <> 'confirmed'::text) OR ((received_amount IS NOT NULL) AND (prize_amount IS NOT NULL) AND ((custodian)::text <> ''::text) AND ((delivered_by)::text <> ''::text) AND ((evidence)::text <> ''::text) AND (confirmed_at IS NOT NULL)))),
    CONSTRAINT tournament_call_contributions_kind_check CHECK (((kind)::text = ANY ((ARRAY['money'::character varying, 'giftcard'::character varying, 'item'::character varying])::text[]))),
    CONSTRAINT tournament_call_contributions_received_amount_check CHECK (((received_amount IS NULL) OR (received_amount > (0)::numeric))),
    CONSTRAINT tournament_call_contributions_status_check CHECK (((status)::text = ANY ((ARRAY['pending'::character varying, 'confirmed'::character varying, 'reversed'::character varying])::text[])))
);


--
-- Name: tournament_call_contributions_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

ALTER TABLE public.tournament_call_contributions ALTER COLUMN id ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public.tournament_call_contributions_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);


--
-- Name: tournament_call_donation_intents; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_call_donation_intents (
    id uuid NOT NULL,
    receipt_hash character varying(64) NOT NULL,
    reference character varying(150) NOT NULL,
    amount_usd numeric(18,2) NOT NULL,
    amount_pen numeric(18,2) NOT NULL,
    public_identity boolean DEFAULT false NOT NULL,
    display_name character varying(100) DEFAULT ''::character varying NOT NULL,
    consented_at timestamp with time zone,
    token_hash character varying(64) DEFAULT ''::character varying NOT NULL,
    device_hash character varying(64) DEFAULT ''::character varying NOT NULL,
    payment_key_hash character varying(64) DEFAULT ''::character varying NOT NULL,
    state character varying(30) DEFAULT 'prepared'::character varying NOT NULL,
    charge_id character varying(255) DEFAULT ''::character varying NOT NULL,
    is_test boolean DEFAULT false NOT NULL,
    contribution_id bigint,
    revision bigint DEFAULT 1 NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    user_id bigint,
    channel_user_id bigint,
    CONSTRAINT tournament_call_donation_intents_amount_pen_check CHECK ((amount_pen > (0)::numeric)),
    CONSTRAINT tournament_call_donation_intents_amount_usd_check CHECK (((amount_usd >= (1)::numeric) AND (amount_usd <= (10000)::numeric))),
    CONSTRAINT tournament_call_donation_intents_check CHECK (((NOT public_identity) OR (((display_name)::text <> ''::text) AND (consented_at IS NOT NULL)))),
    CONSTRAINT tournament_call_donation_intents_state_check CHECK (((state)::text = ANY ((ARRAY['prepared'::character varying, 'processing'::character varying, 'authenticating'::character varying, 'charged'::character varying, 'uncertain'::character varying, 'failed'::character varying])::text[])))
);


--
-- Name: tournament_call_page; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_call_page (
    id integer NOT NULL,
    draft jsonb DEFAULT '{}'::jsonb NOT NULL,
    published jsonb,
    revision bigint DEFAULT 0 NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    applications_open boolean DEFAULT false NOT NULL,
    donations_open boolean DEFAULT false NOT NULL,
    CONSTRAINT tournament_call_page_id_check CHECK ((id = 1))
);


--
-- Name: tournament_divisions; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_divisions (
    id bigint NOT NULL,
    tournament_edition_id bigint NOT NULL,
    name character varying(100) DEFAULT 'General'::character varying NOT NULL,
    sort_order smallint DEFAULT 0 NOT NULL,
    min_lp_threshold integer,
    max_lp_threshold integer,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tournament_divisions_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tournament_divisions_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tournament_divisions_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tournament_divisions_id_seq OWNED BY public.tournament_divisions.id;


--
-- Name: tournament_editions; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_editions (
    id bigint NOT NULL,
    channel_owner_id bigint NOT NULL,
    name character varying(255) NOT NULL,
    slug character varying(100) NOT NULL,
    short_label character varying(50),
    mode character varying(30) DEFAULT 'solo_q_climb'::character varying NOT NULL,
    bracket_format character varying(30),
    status character varying(30) DEFAULT 'draft'::character varying NOT NULL,
    game character varying(30) DEFAULT 'lol'::character varying NOT NULL,
    region character varying(20) DEFAULT 'euw1'::character varying NOT NULL,
    starts_at timestamp without time zone,
    ends_at timestamp without time zone,
    check_in_opens_at timestamp without time zone,
    check_in_closes_at timestamp without time zone,
    team_size smallint,
    best_of smallint,
    logo_url character varying(500),
    primary_color character varying(20),
    secondary_color character varying(20),
    prize_pool_total numeric(12,2),
    meta_title character varying(200),
    meta_description character varying(500),
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    shell_item_name character varying(60) DEFAULT 'Ficha de Castigo'::character varying NOT NULL,
    aegis_mechanic_name character varying(60) DEFAULT 'Factor Suerte'::character varying NOT NULL,
    banner_url character varying(500),
    theme character varying(10) DEFAULT 'dark'::character varying NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tournament_editions_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tournament_editions_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tournament_editions_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tournament_editions_id_seq OWNED BY public.tournament_editions.id;


--
-- Name: tournament_fortnite_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_fortnite_configs (
    id bigint NOT NULL,
    tournament_edition_id bigint NOT NULL,
    placement_points jsonb DEFAULT '[]'::jsonb NOT NULL,
    points_per_elimination integer DEFAULT 1 NOT NULL,
    tiebreakers text[] DEFAULT '{wins,eliminations,avg_placement,last_game_placement}'::text[] NOT NULL,
    max_players_per_lobby smallint DEFAULT 100 NOT NULL,
    fill_solos_randomly boolean DEFAULT true NOT NULL,
    match_point_threshold integer,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    proof_mode character varying(20) DEFAULT 'always'::character varying NOT NULL,
    report_window_minutes integer DEFAULT 30 NOT NULL,
    missing_report_zero boolean DEFAULT true NOT NULL,
    public_screenshots boolean DEFAULT false NOT NULL,
    ai_screenshot_reading boolean DEFAULT false NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tournament_fortnite_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tournament_fortnite_configs_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tournament_fortnite_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tournament_fortnite_configs_id_seq OWNED BY public.tournament_fortnite_configs.id;


--
-- Name: tournament_fortnite_files; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_fortnite_files (
    id bigint NOT NULL,
    tournament_edition_id bigint NOT NULL,
    file_name character varying(80) NOT NULL,
    content_type character varying(40) NOT NULL,
    kind character varying(20) NOT NULL,
    uploaded_by_user_id bigint NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    ai_placement smallint,
    ai_eliminations smallint,
    ai_note character varying(200),
    ai_read_at timestamp without time zone,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tournament_fortnite_files_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tournament_fortnite_files_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tournament_fortnite_files_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tournament_fortnite_files_id_seq OWNED BY public.tournament_fortnite_files.id;


--
-- Name: tournament_fortnite_games; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_fortnite_games (
    id bigint NOT NULL,
    session_id bigint NOT NULL,
    game_number smallint NOT NULL,
    status character varying(20) DEFAULT 'waiting'::character varying NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    custom_code character varying(60),
    revealed_at timestamp without time zone,
    started_at timestamp without time zone,
    ended_at timestamp without time zone,
    shells_evaluated_at timestamp without time zone,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tournament_fortnite_games_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tournament_fortnite_games_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tournament_fortnite_games_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tournament_fortnite_games_id_seq OWNED BY public.tournament_fortnite_games.id;


--
-- Name: tournament_fortnite_group_teams; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_fortnite_group_teams (
    id bigint NOT NULL,
    group_id bigint NOT NULL,
    team_id bigint NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tournament_fortnite_group_teams_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tournament_fortnite_group_teams_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tournament_fortnite_group_teams_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tournament_fortnite_group_teams_id_seq OWNED BY public.tournament_fortnite_group_teams.id;


--
-- Name: tournament_fortnite_groups; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_fortnite_groups (
    id bigint NOT NULL,
    tournament_edition_id bigint NOT NULL,
    name character varying(60) NOT NULL,
    sort_order smallint DEFAULT 0 NOT NULL,
    is_final boolean DEFAULT false NOT NULL,
    qualify_count smallint,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tournament_fortnite_groups_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tournament_fortnite_groups_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tournament_fortnite_groups_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tournament_fortnite_groups_id_seq OWNED BY public.tournament_fortnite_groups.id;


--
-- Name: tournament_fortnite_reports; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_fortnite_reports (
    id bigint NOT NULL,
    game_id bigint NOT NULL,
    participant_id bigint NOT NULL,
    team_id bigint,
    placement smallint NOT NULL,
    eliminations smallint NOT NULL,
    screenshot_file_id bigint,
    submitted_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tournament_fortnite_reports_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tournament_fortnite_reports_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tournament_fortnite_reports_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tournament_fortnite_reports_id_seq OWNED BY public.tournament_fortnite_reports.id;


--
-- Name: tournament_fortnite_result_audit; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_fortnite_result_audit (
    id bigint NOT NULL,
    tournament_edition_id bigint NOT NULL,
    game_id bigint NOT NULL,
    team_id bigint NOT NULL,
    action character varying(20) NOT NULL,
    actor_user_id bigint,
    actor_name character varying(100) DEFAULT ''::character varying NOT NULL,
    before_json jsonb,
    after_json jsonb,
    reason text,
    evidence_file_ids bigint[] DEFAULT '{}'::bigint[] NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tournament_fortnite_result_audit_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tournament_fortnite_result_audit_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tournament_fortnite_result_audit_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tournament_fortnite_result_audit_id_seq OWNED BY public.tournament_fortnite_result_audit.id;


--
-- Name: tournament_fortnite_results; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_fortnite_results (
    id bigint NOT NULL,
    game_id bigint NOT NULL,
    team_id bigint NOT NULL,
    placement smallint,
    eliminations smallint DEFAULT 0 NOT NULL,
    status character varying(20) NOT NULL,
    source character varying(20) NOT NULL,
    reviewed_by_user_id bigint,
    reviewed_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tournament_fortnite_results_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tournament_fortnite_results_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tournament_fortnite_results_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tournament_fortnite_results_id_seq OWNED BY public.tournament_fortnite_results.id;


--
-- Name: tournament_fortnite_session_checkins; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_fortnite_session_checkins (
    id bigint NOT NULL,
    session_id bigint NOT NULL,
    participant_id bigint NOT NULL,
    checked_in_by character varying(10) DEFAULT 'self'::character varying NOT NULL,
    checked_in_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tournament_fortnite_session_checkins_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tournament_fortnite_session_checkins_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tournament_fortnite_session_checkins_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tournament_fortnite_session_checkins_id_seq OWNED BY public.tournament_fortnite_session_checkins.id;


--
-- Name: tournament_fortnite_sessions; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_fortnite_sessions (
    id bigint NOT NULL,
    tournament_edition_id bigint NOT NULL,
    group_id bigint,
    name character varying(80) NOT NULL,
    scheduled_at timestamp without time zone,
    status character varying(20) DEFAULT 'scheduled'::character varying NOT NULL,
    sort_order smallint DEFAULT 0 NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    shells_evaluated_at timestamp without time zone,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tournament_fortnite_sessions_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tournament_fortnite_sessions_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tournament_fortnite_sessions_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tournament_fortnite_sessions_id_seq OWNED BY public.tournament_fortnite_sessions.id;


--
-- Name: tournament_games; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_games (
    id bigint NOT NULL,
    tournament_match_id bigint NOT NULL,
    game_number smallint NOT NULL,
    winner_team_id bigint,
    riot_match_id character varying(50),
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tournament_games_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tournament_games_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tournament_games_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tournament_games_id_seq OWNED BY public.tournament_games.id;


--
-- Name: tournament_lp_snapshots; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_lp_snapshots (
    id bigint NOT NULL,
    tournament_participant_id bigint NOT NULL,
    riot_match_id character varying(50) NOT NULL,
    occurred_at timestamp without time zone NOT NULL,
    lp_before integer,
    lp_after integer,
    result character varying(10) NOT NULL,
    champion character varying(50),
    kills smallint DEFAULT 0 NOT NULL,
    deaths smallint DEFAULT 0 NOT NULL,
    assists smallint DEFAULT 0 NOT NULL,
    cs_per_min numeric(5,2),
    damage_dealt integer,
    vision_score smallint,
    duration_seconds integer DEFAULT 0 NOT NULL,
    aegis_triggered boolean DEFAULT false NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    blue_shell_evaluated_at timestamp without time zone,
    penta_kills smallint DEFAULT 0 NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tournament_lp_snapshots_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tournament_lp_snapshots_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tournament_lp_snapshots_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tournament_lp_snapshots_id_seq OWNED BY public.tournament_lp_snapshots.id;


--
-- Name: tournament_matches; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_matches (
    id bigint NOT NULL,
    tournament_edition_id bigint NOT NULL,
    round_number smallint NOT NULL,
    bracket_position smallint NOT NULL,
    team_a_id bigint,
    team_b_id bigint,
    winner_team_id bigint,
    status character varying(20) DEFAULT 'scheduled'::character varying NOT NULL,
    scheduled_at timestamp without time zone,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    bracket_side character varying(20),
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tournament_matches_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tournament_matches_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tournament_matches_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tournament_matches_id_seq OWNED BY public.tournament_matches.id;


--
-- Name: tournament_overlay_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_overlay_configs (
    id bigint NOT NULL,
    tournament_participant_id bigint NOT NULL,
    token character varying(64) NOT NULL,
    enabled_widgets jsonb DEFAULT '["lp-actual", "shell-inventory", "racha"]'::jsonb NOT NULL,
    theme character varying(20) DEFAULT 'dark'::character varying NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tournament_overlay_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tournament_overlay_configs_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tournament_overlay_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tournament_overlay_configs_id_seq OWNED BY public.tournament_overlay_configs.id;


--
-- Name: tournament_participants; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_participants (
    id bigint NOT NULL,
    tournament_edition_id bigint NOT NULL,
    tournament_division_id bigint,
    account_id bigint,
    discord_user_id character varying(30),
    display_name character varying(150) NOT NULL,
    riot_id character varying(50),
    riot_tag_line character varying(10),
    riot_puuid character varying(100),
    primary_role character varying(20),
    nationality character varying(5),
    twitch_channel character varying(100),
    kick_channel character varying(100),
    twitter_handle character varying(100),
    team_id bigint,
    is_captain boolean DEFAULT false NOT NULL,
    eligibility_flags text[] DEFAULT '{}'::text[] NOT NULL,
    status character varying(30) DEFAULT 'pending_approval'::character varying NOT NULL,
    registered_via character varying(20) DEFAULT 'web'::character varying NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    approved_at timestamp without time zone,
    is_substitute boolean DEFAULT false NOT NULL,
    linked_riot_account_id bigint,
    smurf_flag_note text,
    game_account_id bigint,
    game_account_name character varying(100),
    game_account_verified boolean DEFAULT false NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tournament_participants_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tournament_participants_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tournament_participants_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tournament_participants_id_seq OWNED BY public.tournament_participants.id;


--
-- Name: tournament_prize_tiers; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_prize_tiers (
    id bigint NOT NULL,
    tournament_edition_id bigint NOT NULL,
    tournament_division_id bigint,
    name character varying(150) NOT NULL,
    amount numeric(12,2),
    amount_hidden boolean DEFAULT false NOT NULL,
    scope character varying(20) DEFAULT 'by_rank'::character varying NOT NULL,
    rank smallint,
    role character varying(20),
    metric_key character varying(40),
    sort_order smallint DEFAULT 0 NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    description text,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tournament_prize_tiers_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tournament_prize_tiers_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tournament_prize_tiers_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tournament_prize_tiers_id_seq OWNED BY public.tournament_prize_tiers.id;


--
-- Name: tournament_punishment_types; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_punishment_types (
    id bigint NOT NULL,
    tournament_edition_id bigint NOT NULL,
    name character varying(150) NOT NULL,
    description character varying(500),
    allows_reverse boolean DEFAULT true NOT NULL,
    is_active boolean DEFAULT true NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tournament_punishment_types_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tournament_punishment_types_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tournament_punishment_types_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tournament_punishment_types_id_seq OWNED BY public.tournament_punishment_types.id;


--
-- Name: tournament_riot_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_riot_configs (
    id bigint NOT NULL,
    channel_owner_id bigint NOT NULL,
    api_key character varying(500) NOT NULL,
    key_type character varying(20) DEFAULT 'development'::character varying NOT NULL,
    is_active boolean DEFAULT true NOT NULL,
    last_validated_at timestamp without time zone,
    last_error_at timestamp without time zone,
    last_error_message character varying(500),
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tournament_riot_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tournament_riot_configs_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tournament_riot_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tournament_riot_configs_id_seq OWNED BY public.tournament_riot_configs.id;


--
-- Name: tournament_rule_documents; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_rule_documents (
    id bigint NOT NULL,
    tournament_edition_id bigint NOT NULL,
    type character varying(20) NOT NULL,
    content_markdown text DEFAULT ''::text NOT NULL,
    version integer DEFAULT 1 NOT NULL,
    updated_by_user_id bigint,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tournament_rule_documents_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tournament_rule_documents_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tournament_rule_documents_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tournament_rule_documents_id_seq OWNED BY public.tournament_rule_documents.id;


--
-- Name: tournament_shell_events; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_shell_events (
    id bigint NOT NULL,
    tournament_edition_id bigint NOT NULL,
    type character varying(20) NOT NULL,
    source_participant_id bigint NOT NULL,
    target_participant_id bigint,
    trigger_id bigint,
    punishment_type_id bigint,
    was_reverse boolean DEFAULT false NOT NULL,
    was_lost_full boolean DEFAULT false NOT NULL,
    fulfilled_at timestamp without time zone,
    fulfilled_by_staff_id bigint,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tournament_shell_events_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tournament_shell_events_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tournament_shell_events_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tournament_shell_events_id_seq OWNED BY public.tournament_shell_events.id;


--
-- Name: tournament_shell_inventories; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_shell_inventories (
    id bigint NOT NULL,
    tournament_participant_id bigint NOT NULL,
    count smallint DEFAULT 0 NOT NULL,
    total_obtained integer DEFAULT 0 NOT NULL,
    total_thrown integer DEFAULT 0 NOT NULL,
    total_received integer DEFAULT 0 NOT NULL,
    total_stolen integer DEFAULT 0 NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tournament_shell_inventories_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tournament_shell_inventories_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tournament_shell_inventories_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tournament_shell_inventories_id_seq OWNED BY public.tournament_shell_inventories.id;


--
-- Name: tournament_shell_triggers; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_shell_triggers (
    id bigint NOT NULL,
    tournament_edition_id bigint NOT NULL,
    name character varying(150) NOT NULL,
    condition_type character varying(40) NOT NULL,
    stat_field character varying(20),
    threshold_value numeric(10,2) DEFAULT 0 NOT NULL,
    shells_granted smallint DEFAULT 1 NOT NULL,
    is_active boolean DEFAULT true NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    streak_length smallint,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tournament_shell_triggers_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tournament_shell_triggers_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tournament_shell_triggers_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tournament_shell_triggers_id_seq OWNED BY public.tournament_shell_triggers.id;


--
-- Name: tournament_sponsors; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_sponsors (
    id bigint NOT NULL,
    tournament_edition_id bigint NOT NULL,
    name character varying(150) NOT NULL,
    logo_url character varying(500),
    cta_text character varying(150),
    cta_url character varying(500),
    amount_sponsored numeric(12,2),
    slots jsonb DEFAULT '[]'::jsonb NOT NULL,
    status character varying(20) DEFAULT 'active'::character varying NOT NULL,
    sort_order smallint DEFAULT 0 NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tournament_sponsors_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tournament_sponsors_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tournament_sponsors_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tournament_sponsors_id_seq OWNED BY public.tournament_sponsors.id;


--
-- Name: tournament_teams; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_teams (
    id bigint NOT NULL,
    tournament_edition_id bigint NOT NULL,
    name character varying(150) NOT NULL,
    logo_url character varying(500),
    seed smallint,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    join_code character varying(12),
    seed_locked boolean DEFAULT false NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tournament_teams_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tournament_teams_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tournament_teams_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tournament_teams_id_seq OWNED BY public.tournament_teams.id;


--
-- Name: tournament_win_conditions; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tournament_win_conditions (
    id bigint NOT NULL,
    tournament_edition_id bigint NOT NULL,
    condition_type character varying(40) DEFAULT 'first_tower'::character varying NOT NULL,
    threshold_value numeric DEFAULT 1 NOT NULL,
    is_active boolean DEFAULT true NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    name character varying(100) DEFAULT ''::character varying NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tournament_win_conditions_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tournament_win_conditions_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tournament_win_conditions_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tournament_win_conditions_id_seq OWNED BY public.tournament_win_conditions.id;


--
-- Name: tts_cache_entries; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tts_cache_entries (
    id integer NOT NULL,
    hash character varying(64) NOT NULL,
    voice_id character varying(50) NOT NULL,
    engine character varying(20) NOT NULL,
    language_code character varying(20) NOT NULL,
    text_content text NOT NULL,
    file_path character varying(500) NOT NULL,
    file_size_bytes bigint DEFAULT 0 NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    last_used_at timestamp without time zone DEFAULT now() NOT NULL,
    usage_count integer DEFAULT 1 NOT NULL
);


--
-- Name: tts_cache_entries_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tts_cache_entries_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tts_cache_entries_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tts_cache_entries_id_seq OWNED BY public.tts_cache_entries.id;


--
-- Name: tts_credit_balances; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tts_credit_balances (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    monthly_period date NOT NULL,
    monthly_granted bigint DEFAULT 0 NOT NULL,
    monthly_used bigint DEFAULT 0 NOT NULL,
    purchased_balance bigint DEFAULT 0 NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    standard_granted bigint DEFAULT 0 NOT NULL,
    standard_used bigint DEFAULT 0 NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tts_credit_balances_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tts_credit_balances_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tts_credit_balances_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tts_credit_balances_id_seq OWNED BY public.tts_credit_balances.id;


--
-- Name: tts_credit_ledger; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tts_credit_ledger (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    type character varying(20) NOT NULL,
    credits bigint NOT NULL,
    bucket character varying(20) DEFAULT 'none'::character varying NOT NULL,
    feature character varying(30),
    engine character varying(20),
    chars integer,
    voice character varying(50),
    language character varying(20),
    gateway character varying(20),
    external_id character varying(120),
    granted_by bigint,
    note text,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: tts_credit_ledger_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tts_credit_ledger_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tts_credit_ledger_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tts_credit_ledger_id_seq OWNED BY public.tts_credit_ledger.id;


--
-- Name: tts_fish_user_voices; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tts_fish_user_voices (
    user_id bigint NOT NULL,
    reference_id character varying(32) NOT NULL,
    name text NOT NULL,
    languages text DEFAULT ''::text NOT NULL,
    author text,
    sample_url text,
    active boolean DEFAULT true NOT NULL,
    inactive_reason character varying(20),
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    last_checked_at timestamp with time zone
);


--
-- Name: tts_fish_voice_requests; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tts_fish_voice_requests (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    description text NOT NULL,
    reference_id character varying(32),
    status character varying(10) DEFAULT 'pending'::character varying NOT NULL,
    admin_note text,
    voice_id character varying(32),
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    resolved_at timestamp with time zone,
    title character varying(200),
    sample_url text,
    CONSTRAINT chk_tts_fish_voice_requests_status CHECK (((status)::text = ANY ((ARRAY['pending'::character varying, 'approved'::character varying, 'rejected'::character varying])::text[])))
);


--
-- Name: tts_fish_voice_requests_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.tts_fish_voice_requests_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: tts_fish_voice_requests_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.tts_fish_voice_requests_id_seq OWNED BY public.tts_fish_voice_requests.id;


--
-- Name: tts_fish_voices; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.tts_fish_voices (
    reference_id character varying(32) NOT NULL,
    name text NOT NULL,
    languages text DEFAULT ''::text NOT NULL,
    author text,
    sample_url text,
    license character varying(20) DEFAULT 'unknown'::character varying NOT NULL,
    license_note text,
    active boolean DEFAULT true NOT NULL,
    inactive_reason character varying(20),
    source character varying(20) DEFAULT 'admin'::character varying NOT NULL,
    created_by bigint,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    last_checked_at timestamp with time zone,
    CONSTRAINT chk_tts_fish_voices_license CHECK (((license)::text = ANY ((ARRAY['commercial'::character varying, 'noncommercial'::character varying, 'unknown'::character varying])::text[])))
);


--
-- Name: twitch_lead_moderators_seen; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.twitch_lead_moderators_seen (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    broadcaster_twitch_id character varying(64) NOT NULL,
    user_twitch_id character varying(64) NOT NULL,
    last_seen_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL
);


--
-- Name: twitch_lead_moderators_seen_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.twitch_lead_moderators_seen_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: twitch_lead_moderators_seen_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.twitch_lead_moderators_seen_id_seq OWNED BY public.twitch_lead_moderators_seen.id;


--
-- Name: upgrade_attempt_log; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.upgrade_attempt_log (
    id bigint NOT NULL,
    instance_id bigint NOT NULL,
    owner_account_id bigint NOT NULL,
    card_id uuid NOT NULL,
    from_level smallint NOT NULL,
    to_level smallint NOT NULL,
    result character varying(30) NOT NULL,
    success_probability_used numeric(5,2) NOT NULL,
    cost_charged integer,
    rolled_at timestamp without time zone DEFAULT now() NOT NULL,
    resolved_at timestamp without time zone,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_ual_from_level CHECK ((from_level = 0)),
    CONSTRAINT chk_ual_result CHECK (((result)::text = ANY ((ARRAY['fail'::character varying, 'success_paid'::character varying, 'success_expired_unpaid'::character varying])::text[]))),
    CONSTRAINT chk_ual_to_level CHECK (((to_level >= 0) AND (to_level <= 10)))
);


--
-- Name: upgrade_attempt_log_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.upgrade_attempt_log_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: upgrade_attempt_log_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.upgrade_attempt_log_id_seq OWNED BY public.upgrade_attempt_log.id;


--
-- Name: usage_counters; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.usage_counters (
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    capability_key character varying(80) NOT NULL,
    period_start date NOT NULL,
    used bigint DEFAULT 0 NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL
);


--
-- Name: user_access; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.user_access (
    "Id" bigint NOT NULL,
    user_id bigint NOT NULL,
    authorized_user_id bigint NOT NULL,
    permission_level character varying(50) NOT NULL,
    created_at timestamp with time zone NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: user_access_Id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

ALTER TABLE public.user_access ALTER COLUMN "Id" ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public."user_access_Id_seq"
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);


--
-- Name: user_achievements; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.user_achievements (
    id bigint NOT NULL,
    guild_id character varying(30) NOT NULL,
    user_id character varying(30) NOT NULL,
    achievement_id bigint NOT NULL,
    unlocked_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: user_achievements_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.user_achievements_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: user_achievements_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.user_achievements_id_seq OWNED BY public.user_achievements.id;


--
-- Name: user_channel_permissions; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.user_channel_permissions (
    "Id" bigint NOT NULL,
    channel_owner_id bigint NOT NULL,
    granted_user_id bigint NOT NULL,
    access_level character varying(50) NOT NULL,
    is_active boolean DEFAULT true NOT NULL,
    granted_by bigint NOT NULL,
    created_at timestamp with time zone NOT NULL,
    updated_at timestamp with time zone NOT NULL,
    is_hidden boolean DEFAULT false NOT NULL,
    alias character varying(30),
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: user_channel_permissions_Id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

ALTER TABLE public.user_channel_permissions ALTER COLUMN "Id" ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public."user_channel_permissions_Id_seq"
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);


--
-- Name: user_coins; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.user_coins (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    balance bigint DEFAULT 0 NOT NULL,
    total_earned bigint DEFAULT 0 NOT NULL,
    total_spent bigint DEFAULT 0 NOT NULL,
    total_transferred_in bigint DEFAULT 0 NOT NULL,
    total_transferred_out bigint DEFAULT 0 NOT NULL,
    first_purchase_at timestamp without time zone,
    economy_status text DEFAULT 'normal'::text NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_economy_status CHECK ((economy_status = ANY (ARRAY['normal'::text, 'flagged'::text, 'banned_economy'::text])))
);


--
-- Name: user_coins_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.user_coins_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: user_coins_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.user_coins_id_seq OWNED BY public.user_coins.id;


--
-- Name: user_fortnite_sprites; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.user_fortnite_sprites (
    id integer NOT NULL,
    user_id bigint NOT NULL,
    sprite_id integer NOT NULL,
    obtained_at timestamp without time zone DEFAULT now() NOT NULL,
    platform character varying(20) DEFAULT 'web'::character varying NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: user_fortnite_sprites_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.user_fortnite_sprites_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: user_fortnite_sprites_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.user_fortnite_sprites_id_seq OWNED BY public.user_fortnite_sprites.id;


--
-- Name: user_riot_accounts; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.user_riot_accounts (
    id bigint NOT NULL,
    account_id bigint NOT NULL,
    riot_id character varying(64) NOT NULL,
    riot_tag_line character varying(16) NOT NULL,
    region character varying(8) NOT NULL,
    puuid character varying(128) NOT NULL,
    verification_challenge_icon_id integer,
    verification_started_at timestamp with time zone,
    verified_at timestamp with time zone,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: user_riot_accounts_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.user_riot_accounts_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: user_riot_accounts_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.user_riot_accounts_id_seq OWNED BY public.user_riot_accounts.id;


--
-- Name: user_spirit_notification_prefs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.user_spirit_notification_prefs (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    notify_twitch_chat boolean DEFAULT false NOT NULL,
    notify_discord_dm boolean DEFAULT false NOT NULL,
    last_notified_twitch_at timestamp without time zone,
    last_notified_discord_at timestamp without time zone,
    last_seen_dashboard_at timestamp without time zone,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: user_spirit_notification_prefs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.user_spirit_notification_prefs_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: user_spirit_notification_prefs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.user_spirit_notification_prefs_id_seq OWNED BY public.user_spirit_notification_prefs.id;


--
-- Name: user_strikes; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.user_strikes (
    id bigint NOT NULL,
    channel_name character varying(100) NOT NULL,
    username character varying(100) NOT NULL,
    strike_level integer DEFAULT 1 NOT NULL,
    last_infraction_at timestamp without time zone DEFAULT now() NOT NULL,
    expires_at timestamp without time zone,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    user_id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_strike_level CHECK (((strike_level >= 0) AND (strike_level <= 5)))
);


--
-- Name: user_strikes_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.user_strikes_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: user_strikes_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.user_strikes_id_seq OWNED BY public.user_strikes.id;


--
-- Name: user_subscription_tiers; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.user_subscription_tiers (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    tier character varying(20) DEFAULT 'free'::character varying NOT NULL,
    tier_started_at timestamp with time zone DEFAULT now() NOT NULL,
    tier_expires_at timestamp with time zone,
    source character varying(50),
    source_reference character varying(255),
    amount_paid numeric(10,2),
    currency character varying(10),
    notes text,
    granted_by bigint,
    created_at timestamp with time zone DEFAULT now() NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_valid_tier CHECK (((tier)::text = ANY ((ARRAY['free'::character varying, 'supporter'::character varying, 'premium'::character varying, 'patrocinador'::character varying, 'fundador'::character varying, 'admin'::character varying])::text[])))
);


--
-- Name: user_subscription_tiers_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.user_subscription_tiers_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: user_subscription_tiers_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.user_subscription_tiers_id_seq OWNED BY public.user_subscription_tiers.id;


--
-- Name: user_xp; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.user_xp (
    id bigint NOT NULL,
    guild_id character varying(30) NOT NULL,
    user_id character varying(30) NOT NULL,
    username character varying(100) DEFAULT ''::character varying NOT NULL,
    avatar_url character varying(500),
    xp bigint DEFAULT 0 NOT NULL,
    level integer DEFAULT 0 NOT NULL,
    total_messages bigint DEFAULT 0 NOT NULL,
    voice_minutes bigint DEFAULT 0 NOT NULL,
    last_xp_at timestamp without time zone,
    streak_days integer DEFAULT 0 NOT NULL,
    last_active_date date,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: user_xp_global; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.user_xp_global (
    id bigint NOT NULL,
    user_id character varying(30) NOT NULL,
    xp bigint DEFAULT 0 NOT NULL,
    level integer DEFAULT 0 NOT NULL,
    total_servers_active integer DEFAULT 0 NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: user_xp_global_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.user_xp_global_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: user_xp_global_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.user_xp_global_id_seq OWNED BY public.user_xp_global.id;


--
-- Name: user_xp_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.user_xp_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: user_xp_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.user_xp_id_seq OWNED BY public.user_xp.id;


--
-- Name: username_history; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.username_history (
    id bigint NOT NULL,
    user_id bigint NOT NULL,
    old_login character varying(100) NOT NULL,
    new_login character varying(100) NOT NULL,
    changed_at timestamp without time zone DEFAULT now() NOT NULL,
    detected_by character varying(50) DEFAULT 'auth'::character varying NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: username_history_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.username_history_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: username_history_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.username_history_id_seq OWNED BY public.username_history.id;


--
-- Name: users; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.users (
    id bigint NOT NULL,
    twitch_id character varying(50),
    login character varying(100),
    display_name character varying(150) NOT NULL,
    email character varying(255) NOT NULL,
    profile_image_url character varying(500) NOT NULL,
    offline_image_url character varying(500) NOT NULL,
    broadcaster_type character varying(50) NOT NULL,
    view_count integer NOT NULL,
    description character varying(500) NOT NULL,
    access_token character varying(500) NOT NULL,
    refresh_token character varying(500) NOT NULL,
    token_expiration timestamp with time zone NOT NULL,
    created_at timestamp with time zone NOT NULL,
    updated_at timestamp with time zone NOT NULL,
    is_active boolean NOT NULL,
    unique_id character varying(50) NOT NULL,
    preferred_language character varying(10) DEFAULT NULL::character varying,
    language_preference_updated_at timestamp without time zone,
    discord_id text,
    discord_username text,
    discord_avatar text,
    discord_email text,
    discord_access_token text,
    discord_refresh_token text,
    discord_token_expiration timestamp without time zone,
    auth_provider text DEFAULT 'twitch'::text NOT NULL,
    referral_code text,
    kick_id character varying(50),
    kick_username character varying(150),
    kick_profile_pic character varying(500),
    kick_access_token text,
    kick_refresh_token text,
    kick_token_expiration timestamp with time zone,
    account_id bigint,
    is_hidden_from_carousel boolean DEFAULT false NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: users_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

ALTER TABLE public.users ALTER COLUMN id ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public.users_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);


--
-- Name: viewer_role_channels; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.viewer_role_channels (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    platform character varying(10) NOT NULL,
    broadcaster_id character varying(64) NOT NULL,
    owner_user_id bigint NOT NULL,
    enabled boolean DEFAULT true NOT NULL,
    subs_status character varying(20),
    subs_synced_at timestamp without time zone,
    subs_count integer,
    vips_status character varying(20),
    vips_synced_at timestamp without time zone,
    vips_count integer,
    mods_status character varying(20),
    mods_synced_at timestamp without time zone,
    mods_count integer,
    events_status character varying(20),
    events_missing character varying(300),
    events_checked_at timestamp without time zone,
    last_error character varying(300),
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    updated_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL
);


--
-- Name: viewer_role_channels_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.viewer_role_channels_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: viewer_role_channels_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.viewer_role_channels_id_seq OWNED BY public.viewer_role_channels.id;


--
-- Name: viewer_roles; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.viewer_roles (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    platform character varying(10) NOT NULL,
    broadcaster_id character varying(64) NOT NULL,
    user_id character varying(64) NOT NULL,
    user_login character varying(100),
    sub_tier smallint,
    sub_is_gift boolean,
    sub_source character varying(10),
    sub_at timestamp without time zone,
    is_vip boolean,
    vip_source character varying(10),
    vip_at timestamp without time zone,
    is_mod boolean,
    mod_source character varying(10),
    mod_at timestamp without time zone,
    is_lead_mod boolean,
    lead_at timestamp without time zone,
    updated_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL
);


--
-- Name: viewer_roles_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.viewer_roles_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: viewer_roles_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.viewer_roles_id_seq OWNED BY public.viewer_roles.id;


--
-- Name: viewer_token_epoch; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.viewer_token_epoch (
    user_id bigint NOT NULL,
    epoch integer DEFAULT 0 NOT NULL,
    updated_at timestamp with time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: watchtime_adjustments; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.watchtime_adjustments (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    platform character varying(10) DEFAULT 'twitch'::character varying NOT NULL,
    channel_id character varying(50) NOT NULL,
    user_id character varying(50) NOT NULL,
    username character varying(100) DEFAULT ''::character varying NOT NULL,
    seconds_before bigint NOT NULL,
    seconds_after bigint NOT NULL,
    month_delta bigint DEFAULT 0 NOT NULL,
    reason character varying(200) DEFAULT ''::character varying NOT NULL,
    actor_id bigint NOT NULL,
    actor_name character varying(100) DEFAULT ''::character varying NOT NULL,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    CONSTRAINT watchtime_adjustments_seconds_after_check CHECK ((seconds_after >= 0))
);


--
-- Name: watchtime_adjustments_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.watchtime_adjustments_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: watchtime_adjustments_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.watchtime_adjustments_id_seq OWNED BY public.watchtime_adjustments.id;


--
-- Name: watchtime_command_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.watchtime_command_configs (
    id integer NOT NULL,
    user_id bigint NOT NULL,
    enabled boolean DEFAULT true NOT NULL,
    command_name character varying(50) DEFAULT '!watchtime'::character varying NOT NULL,
    cooldown_global integer DEFAULT 5 NOT NULL,
    cooldown_user integer DEFAULT 30 NOT NULL,
    permission character varying(20) DEFAULT 'everyone'::character varying NOT NULL,
    track_lurkers boolean DEFAULT true NOT NULL,
    min_minutes_to_respond integer DEFAULT 0 NOT NULL,
    time_format character varying(20) DEFAULT 'full'::character varying NOT NULL,
    show_position boolean DEFAULT true NOT NULL,
    only_when_live boolean DEFAULT false NOT NULL,
    custom_message text DEFAULT '@{user} llevas {total} viendo el canal ({position})'::text NOT NULL,
    use_first_time_message boolean DEFAULT true NOT NULL,
    first_time_message text DEFAULT '@{user} ¡es tu primera vez en el canal! Ya llevas {total} — ¡bienvenido/a!'::text NOT NULL,
    use_not_enough_time_message boolean DEFAULT true NOT NULL,
    not_enough_time_message text DEFAULT '@{user} aún llevas muy poco tiempo, ¡sigue viendo el stream!'::text NOT NULL,
    use_offline_message boolean DEFAULT false NOT NULL,
    offline_message text DEFAULT '@{user} el stream no está en vivo ahora mismo'::text NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    top_message text DEFAULT ''::text NOT NULL,
    top_empty_message text DEFAULT ''::text NOT NULL,
    other_message text DEFAULT ''::text NOT NULL,
    not_found_message text DEFAULT ''::text NOT NULL,
    public_ranking boolean DEFAULT false NOT NULL,
    milestones_enabled boolean DEFAULT false NOT NULL,
    milestones text DEFAULT ''::text NOT NULL,
    milestone_every_hours integer DEFAULT 1000 NOT NULL,
    milestone_message text DEFAULT ''::text NOT NULL,
    milestone_lurkers boolean DEFAULT false NOT NULL,
    ranks_enabled boolean DEFAULT false NOT NULL,
    ranks text DEFAULT ''::text NOT NULL
);


--
-- Name: watchtime_command_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.watchtime_command_configs_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: watchtime_command_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.watchtime_command_configs_id_seq OWNED BY public.watchtime_command_configs.id;


--
-- Name: watchtime_streams; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.watchtime_streams (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    platform character varying(10) DEFAULT 'twitch'::character varying NOT NULL,
    channel_id character varying(50) NOT NULL,
    stream_id character varying(50) NOT NULL,
    stream_started_at timestamp without time zone NOT NULL,
    user_id character varying(50) NOT NULL,
    username character varying(100) DEFAULT ''::character varying NOT NULL,
    seconds integer DEFAULT 0 NOT NULL,
    first_seen_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    last_seen_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    CONSTRAINT watchtime_streams_seconds_check CHECK ((seconds >= 0))
);


--
-- Name: watchtime_streams_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.watchtime_streams_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: watchtime_streams_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.watchtime_streams_id_seq OWNED BY public.watchtime_streams.id;


--
-- Name: watchtime_totals; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.watchtime_totals (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    platform character varying(10) DEFAULT 'twitch'::character varying NOT NULL,
    channel_id character varying(50) NOT NULL,
    user_id character varying(50) NOT NULL,
    username character varying(100) DEFAULT ''::character varying NOT NULL,
    total_seconds bigint DEFAULT 0 NOT NULL,
    first_seen_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    last_seen_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    updated_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    CONSTRAINT watchtime_totals_total_seconds_check CHECK ((total_seconds >= 0))
);


--
-- Name: watchtime_totals_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.watchtime_totals_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: watchtime_totals_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.watchtime_totals_id_seq OWNED BY public.watchtime_totals.id;


--
-- Name: wheel_pending_deliveries; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.wheel_pending_deliveries (
    id integer NOT NULL,
    wheel_id integer NOT NULL,
    spin_id bigint NOT NULL,
    viewer_user_id bigint,
    viewer_login character varying(100) NOT NULL,
    prize jsonb NOT NULL,
    status character varying(20) DEFAULT 'pending'::character varying NOT NULL,
    resolved_by bigint,
    resolved_at timestamp without time zone,
    notes character varying(500),
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    reason character varying(200),
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_wheel_deliveries_resolved CHECK ((((status)::text = 'pending'::text) OR (resolved_at IS NOT NULL))),
    CONSTRAINT chk_wheel_deliveries_status CHECK (((status)::text = ANY ((ARRAY['pending'::character varying, 'done'::character varying, 'cancelled'::character varying])::text[])))
);


--
-- Name: wheel_pending_deliveries_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.wheel_pending_deliveries_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: wheel_pending_deliveries_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.wheel_pending_deliveries_id_seq OWNED BY public.wheel_pending_deliveries.id;


--
-- Name: wheel_raffle_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.wheel_raffle_configs (
    id integer NOT NULL,
    wheel_id integer NOT NULL,
    entry_command character varying(30) DEFAULT '!djoin'::character varying NOT NULL,
    entry_methods jsonb DEFAULT '["command"]'::jsonb NOT NULL,
    window_mode character varying(20) DEFAULT 'manual'::character varying NOT NULL,
    window_seconds integer,
    entry_cost_credits integer DEFAULT 0 NOT NULL,
    max_entries_per_viewer integer DEFAULT 1 NOT NULL,
    weight_sources jsonb DEFAULT '{}'::jsonb NOT NULL,
    requirements jsonb DEFAULT '{}'::jsonb NOT NULL,
    winners_count integer DEFAULT 1 NOT NULL,
    draw_mode character varying(20) DEFAULT 'single'::character varying NOT NULL,
    remove_winner_from_pool boolean DEFAULT true NOT NULL,
    clear_on_stream_end boolean DEFAULT false NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    is_open boolean DEFAULT false NOT NULL,
    window_opened_at timestamp without time zone,
    window_closes_at timestamp without time zone,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_wheel_raffle_command CHECK (((entry_command)::text ~ '^![a-zA-Z0-9_-]+$'::text)),
    CONSTRAINT chk_wheel_raffle_cost CHECK ((entry_cost_credits >= 0)),
    CONSTRAINT chk_wheel_raffle_draw CHECK (((draw_mode)::text = ANY ((ARRAY['single'::character varying, 'multi'::character varying, 'remove_and_continue'::character varying])::text[]))),
    CONSTRAINT chk_wheel_raffle_max CHECK ((max_entries_per_viewer > 0)),
    CONSTRAINT chk_wheel_raffle_secs CHECK ((((window_mode)::text <> 'timed'::text) OR ((window_seconds IS NOT NULL) AND (window_seconds > 0)))),
    CONSTRAINT chk_wheel_raffle_window CHECK (((window_mode)::text = ANY ((ARRAY['manual'::character varying, 'timed'::character varying, 'always_open'::character varying])::text[]))),
    CONSTRAINT chk_wheel_raffle_winners CHECK ((winners_count > 0))
);


--
-- Name: wheel_raffle_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.wheel_raffle_configs_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: wheel_raffle_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.wheel_raffle_configs_id_seq OWNED BY public.wheel_raffle_configs.id;


--
-- Name: wheel_raffle_entries; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.wheel_raffle_entries (
    id integer NOT NULL,
    wheel_id integer NOT NULL,
    viewer_user_id bigint,
    viewer_login character varying(100) NOT NULL,
    entries integer DEFAULT 1 NOT NULL,
    weight numeric(7,3) DEFAULT 1 NOT NULL,
    weight_breakdown jsonb DEFAULT '{}'::jsonb NOT NULL,
    joined_at timestamp without time zone DEFAULT now() NOT NULL,
    has_won boolean DEFAULT false NOT NULL,
    won_at timestamp without time zone,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_wheel_raffle_entries CHECK ((entries > 0)),
    CONSTRAINT chk_wheel_raffle_weight CHECK ((weight >= (0)::numeric))
);


--
-- Name: wheel_raffle_entries_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.wheel_raffle_entries_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: wheel_raffle_entries_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.wheel_raffle_entries_id_seq OWNED BY public.wheel_raffle_entries.id;


--
-- Name: wheel_segments; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.wheel_segments (
    id integer NOT NULL,
    wheel_id integer NOT NULL,
    label character varying(60) NOT NULL,
    weight numeric(7,3) DEFAULT 1 NOT NULL,
    color character varying(9),
    icon character varying(100),
    display_order integer DEFAULT 0 NOT NULL,
    prize jsonb DEFAULT '{"type": "nothing", "params": {}}'::jsonb NOT NULL,
    stock_total integer,
    stock_per_viewer integer,
    stock_window character varying(20) DEFAULT 'ever'::character varying NOT NULL,
    stock_remaining integer,
    is_enabled boolean DEFAULT true NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    stock_reset_at timestamp without time zone,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_wheel_segments_color CHECK (((color IS NULL) OR ((color)::text ~ '^#[0-9A-Fa-f]{6}([0-9A-Fa-f]{2})?$'::text))),
    CONSTRAINT chk_wheel_segments_label CHECK ((length(TRIM(BOTH FROM label)) > 0)),
    CONSTRAINT chk_wheel_segments_stock CHECK (((stock_total IS NULL) OR (stock_total >= 0))),
    CONSTRAINT chk_wheel_segments_weight CHECK ((weight >= (0)::numeric)),
    CONSTRAINT chk_wheel_segments_window CHECK (((stock_window)::text = ANY ((ARRAY['stream'::character varying, 'day'::character varying, 'ever'::character varying])::text[])))
);


--
-- Name: wheel_segments_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.wheel_segments_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: wheel_segments_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.wheel_segments_id_seq OWNED BY public.wheel_segments.id;


--
-- Name: wheel_spins; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.wheel_spins (
    id bigint NOT NULL,
    wheel_id integer NOT NULL,
    mode character varying(10) NOT NULL,
    spinner_user_id bigint,
    spinner_login character varying(100),
    trigger_source character varying(20) NOT NULL,
    credits_spent integer DEFAULT 0 NOT NULL,
    result_segment_id integer,
    result_prize jsonb,
    delivery_status character varying(20) DEFAULT 'delivered'::character varying NOT NULL,
    raffle_winner jsonb,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_wheel_spins_credits CHECK ((credits_spent >= 0)),
    CONSTRAINT chk_wheel_spins_mode CHECK (((mode)::text = ANY ((ARRAY['prizes'::character varying, 'raffle'::character varying])::text[]))),
    CONSTRAINT chk_wheel_spins_status CHECK (((delivery_status)::text = ANY ((ARRAY['delivered'::character varying, 'pending'::character varying, 'failed'::character varying])::text[]))),
    CONSTRAINT chk_wheel_spins_trigger CHECK (((trigger_source)::text = ANY ((ARRAY['command'::character varying, 'panel'::character varying, 'auto'::character varying, 'raffle_draw'::character varying])::text[])))
);


--
-- Name: wheel_spins_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.wheel_spins_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: wheel_spins_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.wheel_spins_id_seq OWNED BY public.wheel_spins.id;


--
-- Name: wheel_wallet_sources; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.wheel_wallet_sources (
    id integer NOT NULL,
    wheel_id integer NOT NULL,
    source character varying(20) NOT NULL,
    is_enabled boolean DEFAULT false NOT NULL,
    rate_numerator integer DEFAULT 1 NOT NULL,
    rate_denominator integer DEFAULT 1 NOT NULL,
    cap_per_event integer,
    channel_points_reward_id character varying(100),
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    channel_points_reward_title character varying(150),
    tier2_multiplier numeric(5,2) DEFAULT 1 NOT NULL,
    tier3_multiplier numeric(5,2) DEFAULT 1 NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_wheel_sources_cap CHECK (((cap_per_event IS NULL) OR (cap_per_event > 0))),
    CONSTRAINT chk_wheel_sources_den CHECK ((rate_denominator > 0)),
    CONSTRAINT chk_wheel_sources_name CHECK (((source)::text = ANY ((ARRAY['bits'::character varying, 'gift_sub'::character varying, 'donation'::character varying, 'channel_points'::character varying, 'deca_coins'::character varying])::text[]))),
    CONSTRAINT chk_wheel_sources_num CHECK ((rate_numerator > 0)),
    CONSTRAINT chk_wheel_sources_reward CHECK ((((source)::text <> 'channel_points'::text) OR (NOT is_enabled) OR (channel_points_reward_id IS NOT NULL)))
);


--
-- Name: wheel_wallet_sources_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.wheel_wallet_sources_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: wheel_wallet_sources_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.wheel_wallet_sources_id_seq OWNED BY public.wheel_wallet_sources.id;


--
-- Name: wheel_wallets; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.wheel_wallets (
    id integer NOT NULL,
    channel_id bigint NOT NULL,
    viewer_user_id bigint,
    viewer_login character varying(100) NOT NULL,
    credits integer DEFAULT 0 NOT NULL,
    lifetime_credits integer DEFAULT 0 NOT NULL,
    last_activity_at timestamp without time zone DEFAULT now() NOT NULL,
    pity_counter integer DEFAULT 0 NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    spins_this_stream integer DEFAULT 0 NOT NULL,
    last_spin_at timestamp without time zone,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_wheel_wallets_credits CHECK ((credits >= 0)),
    CONSTRAINT chk_wheel_wallets_lifetime CHECK ((lifetime_credits >= 0)),
    CONSTRAINT chk_wheel_wallets_pity CHECK ((pity_counter >= 0)),
    CONSTRAINT chk_wheel_wallets_spins_stream CHECK ((spins_this_stream >= 0))
);


--
-- Name: wheel_wallets_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.wheel_wallets_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: wheel_wallets_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.wheel_wallets_id_seq OWNED BY public.wheel_wallets.id;


--
-- Name: wheels; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.wheels (
    id integer NOT NULL,
    channel_id bigint NOT NULL,
    name character varying(80) NOT NULL,
    mode character varying(10) NOT NULL,
    is_enabled boolean DEFAULT true NOT NULL,
    is_active boolean DEFAULT false NOT NULL,
    credit_label character varying(30) DEFAULT 'creditos'::character varying NOT NULL,
    spin_price integer DEFAULT 100 NOT NULL,
    is_accumulable boolean DEFAULT true NOT NULL,
    overflow_policy character varying(20) DEFAULT 'discard'::character varying NOT NULL,
    multi_fit_policy character varying(20) DEFAULT 'most_spins'::character varying NOT NULL,
    credit_expiry character varying(20) DEFAULT 'never'::character varying NOT NULL,
    credit_expiry_days integer,
    no_repeat_scope character varying(20) DEFAULT 'off'::character varying NOT NULL,
    pity_enabled boolean DEFAULT false NOT NULL,
    pity_threshold integer,
    allow_multi_spin boolean DEFAULT false NOT NULL,
    max_multi_spin integer DEFAULT 10 NOT NULL,
    slug character varying(40) NOT NULL,
    credits_public boolean DEFAULT false NOT NULL,
    visual_config jsonb DEFAULT '{}'::jsonb NOT NULL,
    announce_config jsonb DEFAULT '{}'::jsonb NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    spin_command character varying(30) DEFAULT '!dgirar'::character varying NOT NULL,
    balance_command character varying(30) DEFAULT '!dcreditos'::character varying NOT NULL,
    command_enabled boolean DEFAULT true NOT NULL,
    auto_spin boolean DEFAULT false NOT NULL,
    spin_cooldown_seconds integer DEFAULT 0 NOT NULL,
    max_spins_per_stream integer,
    max_coins_per_hour integer,
    buy_command character varying(50) DEFAULT '!dcomprar'::character varying NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    CONSTRAINT chk_wheels_balance_command CHECK (((balance_command)::text ~ '^![a-zA-Z0-9_-]+$'::text)),
    CONSTRAINT chk_wheels_buy_command CHECK (((buy_command)::text ~ '^![a-zA-Z0-9_-]+$'::text)),
    CONSTRAINT chk_wheels_commands_differ CHECK (((spin_command)::text <> (balance_command)::text)),
    CONSTRAINT chk_wheels_cooldown CHECK ((spin_cooldown_seconds >= 0)),
    CONSTRAINT chk_wheels_expiry CHECK (((credit_expiry)::text = ANY ((ARRAY['never'::character varying, 'stream_end'::character varying, 'days'::character varying])::text[]))),
    CONSTRAINT chk_wheels_expiry_days CHECK ((((credit_expiry)::text <> 'days'::text) OR ((credit_expiry_days IS NOT NULL) AND (credit_expiry_days > 0)))),
    CONSTRAINT chk_wheels_max_coins CHECK (((max_coins_per_hour IS NULL) OR (max_coins_per_hour > 0))),
    CONSTRAINT chk_wheels_max_spins CHECK (((max_spins_per_stream IS NULL) OR (max_spins_per_stream > 0))),
    CONSTRAINT chk_wheels_mode CHECK (((mode)::text = ANY ((ARRAY['prizes'::character varying, 'raffle'::character varying])::text[]))),
    CONSTRAINT chk_wheels_multifit CHECK (((multi_fit_policy)::text = ANY ((ARRAY['most_expensive'::character varying, 'most_spins'::character varying, 'viewer_choice'::character varying])::text[]))),
    CONSTRAINT chk_wheels_multispin CHECK (((max_multi_spin >= 1) AND (max_multi_spin <= 100))),
    CONSTRAINT chk_wheels_name CHECK ((length(TRIM(BOTH FROM name)) > 0)),
    CONSTRAINT chk_wheels_norepeat CHECK (((no_repeat_scope)::text = ANY ((ARRAY['off'::character varying, 'per_viewer'::character varying, 'global'::character varying])::text[]))),
    CONSTRAINT chk_wheels_overflow CHECK (((overflow_policy)::text = ANY ((ARRAY['discard'::character varying, 'cheapest_spins'::character varying])::text[]))),
    CONSTRAINT chk_wheels_pity CHECK (((NOT pity_enabled) OR ((pity_threshold IS NOT NULL) AND (pity_threshold > 0)))),
    CONSTRAINT chk_wheels_price CHECK ((spin_price > 0)),
    CONSTRAINT chk_wheels_slug CHECK (((slug)::text ~ '^[a-z0-9][a-z0-9-]*$'::text)),
    CONSTRAINT chk_wheels_spin_command CHECK (((spin_command)::text ~ '^![a-zA-Z0-9_-]+$'::text))
);


--
-- Name: wheels_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.wheels_id_seq
    AS integer
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: wheels_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.wheels_id_seq OWNED BY public.wheels.id;


--
-- Name: xp_achievements; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.xp_achievements (
    id bigint NOT NULL,
    guild_id character varying(30),
    achievement_key character varying(50) NOT NULL,
    name character varying(100) NOT NULL,
    description character varying(300) DEFAULT ''::character varying NOT NULL,
    icon character varying(10) DEFAULT '🏆'::character varying NOT NULL,
    condition_type character varying(30) DEFAULT 'messages'::character varying NOT NULL,
    condition_value integer DEFAULT 1 NOT NULL,
    is_system boolean DEFAULT false NOT NULL,
    enabled boolean DEFAULT true NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: xp_achievements_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.xp_achievements_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: xp_achievements_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.xp_achievements_id_seq OWNED BY public.xp_achievements.id;


--
-- Name: xp_boosts; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.xp_boosts (
    id bigint NOT NULL,
    guild_id character varying(30) NOT NULL,
    multiplier double precision DEFAULT 2.0 NOT NULL,
    activated_by_user_id character varying(30) NOT NULL,
    activated_by_username character varying(100) DEFAULT ''::character varying NOT NULL,
    starts_at timestamp without time zone DEFAULT now() NOT NULL,
    expires_at timestamp without time zone NOT NULL,
    is_active boolean DEFAULT true NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: xp_boosts_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.xp_boosts_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: xp_boosts_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.xp_boosts_id_seq OWNED BY public.xp_boosts.id;


--
-- Name: xp_configs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.xp_configs (
    id bigint NOT NULL,
    guild_id character varying(30) NOT NULL,
    enabled boolean DEFAULT true NOT NULL,
    difficulty_preset character varying(20) DEFAULT 'normal'::character varying NOT NULL,
    custom_multiplier double precision DEFAULT 1.0 NOT NULL,
    xp_min integer DEFAULT 15 NOT NULL,
    xp_max integer DEFAULT 25 NOT NULL,
    cooldown_seconds integer DEFAULT 60 NOT NULL,
    max_xp_per_hour integer DEFAULT 500 NOT NULL,
    min_message_length integer DEFAULT 5 NOT NULL,
    excluded_channels jsonb DEFAULT '[]'::jsonb NOT NULL,
    night_mode_enabled boolean DEFAULT false NOT NULL,
    night_mode_multiplier double precision DEFAULT 1.5 NOT NULL,
    levelup_channel_id character varying(30),
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    achievement_channel_id character varying(30),
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: xp_configs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.xp_configs_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: xp_configs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.xp_configs_id_seq OWNED BY public.xp_configs.id;


--
-- Name: xp_roles; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.xp_roles (
    id bigint NOT NULL,
    guild_id character varying(30) NOT NULL,
    level_required integer DEFAULT 1 NOT NULL,
    role_name character varying(100) NOT NULL,
    role_color character varying(10) DEFAULT '#95a5a6'::character varying NOT NULL,
    discord_role_id character varying(30),
    "position" integer DEFAULT 0 NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: xp_roles_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.xp_roles_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: xp_roles_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.xp_roles_id_seq OWNED BY public.xp_roles.id;


--
-- Name: xp_seasonal; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.xp_seasonal (
    id bigint NOT NULL,
    guild_id character varying(30) NOT NULL,
    user_id character varying(30) NOT NULL,
    username character varying(100) DEFAULT ''::character varying NOT NULL,
    year_month character varying(7) NOT NULL,
    xp_gained integer DEFAULT 0 NOT NULL,
    messages_count integer DEFAULT 0 NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: xp_seasonal_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.xp_seasonal_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: xp_seasonal_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.xp_seasonal_id_seq OWNED BY public.xp_seasonal.id;


--
-- Name: xp_store_items; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.xp_store_items (
    id bigint NOT NULL,
    guild_id character varying(30) NOT NULL,
    name character varying(100) NOT NULL,
    description character varying(300) DEFAULT ''::character varying NOT NULL,
    icon character varying(10) DEFAULT '🎁'::character varying NOT NULL,
    cost integer DEFAULT 100 NOT NULL,
    item_type character varying(30) DEFAULT 'custom'::character varying NOT NULL,
    duration_hours double precision,
    max_stock integer DEFAULT 0 NOT NULL,
    current_stock integer DEFAULT 0 NOT NULL,
    role_id character varying(30),
    channel_id character varying(30),
    enabled boolean DEFAULT true NOT NULL,
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    updated_at timestamp without time zone DEFAULT now() NOT NULL,
    announcement_channel_id character varying(30),
    custom_message character varying(500),
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: xp_store_items_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.xp_store_items_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: xp_store_items_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.xp_store_items_id_seq OWNED BY public.xp_store_items.id;


--
-- Name: xp_store_purchases; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.xp_store_purchases (
    id bigint NOT NULL,
    guild_id character varying(30) NOT NULL,
    user_id character varying(30) NOT NULL,
    username character varying(100) DEFAULT ''::character varying NOT NULL,
    item_id bigint NOT NULL,
    cost_paid integer NOT NULL,
    purchased_at timestamp without time zone DEFAULT now() NOT NULL,
    expires_at timestamp without time zone,
    is_active boolean DEFAULT true NOT NULL,
    status character varying(20) DEFAULT 'completed'::character varying NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: xp_store_purchases_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.xp_store_purchases_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: xp_store_purchases_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.xp_store_purchases_id_seq OWNED BY public.xp_store_purchases.id;


--
-- Name: xp_transactions; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.xp_transactions (
    id bigint NOT NULL,
    guild_id character varying(30) NOT NULL,
    user_id character varying(30) NOT NULL,
    xp_amount integer NOT NULL,
    source character varying(30) DEFAULT 'message'::character varying NOT NULL,
    description character varying(200),
    created_at timestamp without time zone DEFAULT now() NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL
);


--
-- Name: xp_transactions_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.xp_transactions_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: xp_transactions_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.xp_transactions_id_seq OWNED BY public.xp_transactions.id;


--
-- Name: account_link_events id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.account_link_events ALTER COLUMN id SET DEFAULT nextval('public.account_link_events_id_seq'::regclass);


--
-- Name: accounts id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.accounts ALTER COLUMN id SET DEFAULT nextval('public.accounts_id_seq'::regclass);


--
-- Name: admin_mod_actions id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.admin_mod_actions ALTER COLUMN id SET DEFAULT nextval('public.admin_mod_actions_id_seq'::regclass);


--
-- Name: ai_usage_logs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.ai_usage_logs ALTER COLUMN id SET DEFAULT nextval('public.ai_usage_logs_id_seq'::regclass);


--
-- Name: banned_words id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.banned_words ALTER COLUMN id SET DEFAULT nextval('public.banned_words_id_seq'::regclass);


--
-- Name: billing_profiles id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.billing_profiles ALTER COLUMN id SET DEFAULT nextval('public.billing_profiles_id_seq'::regclass);


--
-- Name: bot_catalog id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.bot_catalog ALTER COLUMN id SET DEFAULT nextval('public.bot_catalog_id_seq'::regclass);


--
-- Name: brand_assets id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.brand_assets ALTER COLUMN id SET DEFAULT nextval('public.brand_assets_id_seq'::regclass);


--
-- Name: card_event_banners id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.card_event_banners ALTER COLUMN id SET DEFAULT nextval('public.card_event_banners_id_seq'::regclass);


--
-- Name: card_level_art id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.card_level_art ALTER COLUMN id SET DEFAULT nextval('public.card_level_art_id_seq'::regclass);


--
-- Name: card_sobre_tiers id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.card_sobre_tiers ALTER COLUMN id SET DEFAULT nextval('public.card_sobre_tiers_id_seq'::regclass);


--
-- Name: channel_bot_entries id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.channel_bot_entries ALTER COLUMN id SET DEFAULT nextval('public.channel_bot_entries_id_seq'::regclass);


--
-- Name: channel_emote_reports id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.channel_emote_reports ALTER COLUMN id SET DEFAULT nextval('public.channel_emote_reports_id_seq'::regclass);


--
-- Name: channel_emote_settings id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.channel_emote_settings ALTER COLUMN id SET DEFAULT nextval('public.channel_emote_settings_id_seq'::regclass);


--
-- Name: channel_emote_uploaders id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.channel_emote_uploaders ALTER COLUMN id SET DEFAULT nextval('public.channel_emote_uploaders_id_seq'::regclass);


--
-- Name: channel_emotes id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.channel_emotes ALTER COLUMN id SET DEFAULT nextval('public.channel_emotes_id_seq'::regclass);


--
-- Name: channel_followers id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.channel_followers ALTER COLUMN id SET DEFAULT nextval('public.channel_followers_id_seq'::regclass);


--
-- Name: channels id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.channels ALTER COLUMN id SET DEFAULT nextval('public.channels_id_seq'::regclass);


--
-- Name: chat_overlay_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.chat_overlay_configs ALTER COLUMN id SET DEFAULT nextval('public.chat_overlay_configs_id_seq'::regclass);


--
-- Name: clip_command_blocks id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.clip_command_blocks ALTER COLUMN id SET DEFAULT nextval('public.clip_command_blocks_id_seq'::regclass);


--
-- Name: clip_command_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.clip_command_configs ALTER COLUMN id SET DEFAULT nextval('public.clip_command_configs_id_seq'::regclass);


--
-- Name: clip_command_history id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.clip_command_history ALTER COLUMN id SET DEFAULT nextval('public.clip_command_history_id_seq'::regclass);


--
-- Name: coin_discount_codes id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_discount_codes ALTER COLUMN id SET DEFAULT nextval('public.coin_discount_codes_id_seq'::regclass);


--
-- Name: coin_discount_uses id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_discount_uses ALTER COLUMN id SET DEFAULT nextval('public.coin_discount_uses_id_seq'::regclass);


--
-- Name: coin_flags id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_flags ALTER COLUMN id SET DEFAULT nextval('public.coin_flags_id_seq'::regclass);


--
-- Name: coin_packages id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_packages ALTER COLUMN id SET DEFAULT nextval('public.coin_packages_id_seq'::regclass);


--
-- Name: coin_pending_orders id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_pending_orders ALTER COLUMN id SET DEFAULT nextval('public.coin_pending_orders_id_seq'::regclass);


--
-- Name: coin_purchases id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_purchases ALTER COLUMN id SET DEFAULT nextval('public.coin_purchases_id_seq'::regclass);


--
-- Name: coin_referrals id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_referrals ALTER COLUMN id SET DEFAULT nextval('public.coin_referrals_id_seq'::regclass);


--
-- Name: coin_settings id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_settings ALTER COLUMN id SET DEFAULT nextval('public.coin_settings_id_seq'::regclass);


--
-- Name: coin_transactions id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_transactions ALTER COLUMN id SET DEFAULT nextval('public.coin_transactions_id_seq'::regclass);


--
-- Name: coin_transfers id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_transfers ALTER COLUMN id SET DEFAULT nextval('public.coin_transfers_id_seq'::regclass);


--
-- Name: credential_access_log id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.credential_access_log ALTER COLUMN id SET DEFAULT nextval('public.credential_access_log_id_seq'::regclass);


--
-- Name: credit_packages id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.credit_packages ALTER COLUMN id SET DEFAULT nextval('public.credit_packages_id_seq'::regclass);


--
-- Name: credit_purchases id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.credit_purchases ALTER COLUMN id SET DEFAULT nextval('public.credit_purchases_id_seq'::regclass);


--
-- Name: decatron_ai_channel_config id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.decatron_ai_channel_config ALTER COLUMN id SET DEFAULT nextval('public.decatron_ai_channel_config_id_seq'::regclass);


--
-- Name: decatron_ai_channel_permissions id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.decatron_ai_channel_permissions ALTER COLUMN id SET DEFAULT nextval('public.decatron_ai_channel_permissions_id_seq'::regclass);


--
-- Name: decatron_ai_global_config id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.decatron_ai_global_config ALTER COLUMN id SET DEFAULT nextval('public.decatron_ai_global_config_id_seq'::regclass);


--
-- Name: decatron_ai_usage id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.decatron_ai_usage ALTER COLUMN id SET DEFAULT nextval('public.decatron_ai_usage_id_seq'::regclass);


--
-- Name: decatron_chat_config id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.decatron_chat_config ALTER COLUMN id SET DEFAULT nextval('public.decatron_chat_config_id_seq'::regclass);


--
-- Name: decatron_chat_messages id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.decatron_chat_messages ALTER COLUMN id SET DEFAULT nextval('public.decatron_chat_messages_id_seq'::regclass);


--
-- Name: decatron_chat_permissions id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.decatron_chat_permissions ALTER COLUMN id SET DEFAULT nextval('public.decatron_chat_permissions_id_seq'::regclass);


--
-- Name: design_versions id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.design_versions ALTER COLUMN id SET DEFAULT nextval('public.design_versions_id_seq'::regclass);


--
-- Name: desktop_devices id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.desktop_devices ALTER COLUMN id SET DEFAULT nextval('public.live_translation_devices_id_seq'::regclass);


--
-- Name: discord_alert_messages id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_alert_messages ALTER COLUMN id SET DEFAULT nextval('public.discord_alert_messages_id_seq'::regclass);


--
-- Name: discord_design_templates id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_design_templates ALTER COLUMN id SET DEFAULT nextval('public.discord_design_templates_id_seq'::regclass);


--
-- Name: discord_guild_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_guild_configs ALTER COLUMN id SET DEFAULT nextval('public.discord_guild_configs_id_seq'::regclass);


--
-- Name: discord_live_alerts id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_live_alerts ALTER COLUMN id SET DEFAULT nextval('public.discord_live_alerts_id_seq'::regclass);


--
-- Name: discord_member_actions id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_member_actions ALTER COLUMN id SET DEFAULT nextval('public.discord_member_actions_id_seq'::regclass);


--
-- Name: discord_member_logs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_member_logs ALTER COLUMN id SET DEFAULT nextval('public.discord_member_logs_id_seq'::regclass);


--
-- Name: discord_server_applies id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_server_applies ALTER COLUMN id SET DEFAULT nextval('public.discord_server_applies_id_seq'::regclass);


--
-- Name: discord_server_drafts id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_server_drafts ALTER COLUMN id SET DEFAULT nextval('public.discord_server_drafts_id_seq'::regclass);


--
-- Name: discord_template_bindings id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_template_bindings ALTER COLUMN id SET DEFAULT nextval('public.discord_template_bindings_id_seq'::regclass);


--
-- Name: discord_template_publications id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_template_publications ALTER COLUMN id SET DEFAULT nextval('public.discord_template_publications_id_seq'::regclass);


--
-- Name: discord_template_reports id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_template_reports ALTER COLUMN id SET DEFAULT nextval('public.discord_template_reports_id_seq'::regclass);


--
-- Name: discord_template_uses id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_template_uses ALTER COLUMN id SET DEFAULT nextval('public.discord_template_uses_id_seq'::regclass);


--
-- Name: discord_welcome_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_welcome_configs ALTER COLUMN id SET DEFAULT nextval('public.discord_welcome_configs_id_seq'::regclass);


--
-- Name: discount_codes id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discount_codes ALTER COLUMN id SET DEFAULT nextval('public.discount_codes_id_seq'::regclass);


--
-- Name: email_campaigns id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.email_campaigns ALTER COLUMN id SET DEFAULT nextval('public.email_campaigns_id_seq'::regclass);


--
-- Name: email_logs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.email_logs ALTER COLUMN id SET DEFAULT nextval('public.email_logs_id_seq'::regclass);


--
-- Name: email_templates id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.email_templates ALTER COLUMN id SET DEFAULT nextval('public.email_templates_id_seq'::regclass);


--
-- Name: entitlement_events id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.entitlement_events ALTER COLUMN id SET DEFAULT nextval('public.entitlement_events_id_seq'::regclass);


--
-- Name: event_alerts_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.event_alerts_configs ALTER COLUMN id SET DEFAULT nextval('public.event_alerts_configs_id_seq'::regclass);


--
-- Name: fixed_costs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.fixed_costs ALTER COLUMN id SET DEFAULT nextval('public.fixed_costs_id_seq'::regclass);


--
-- Name: follow_alert_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.follow_alert_configs ALTER COLUMN id SET DEFAULT nextval('public.follow_alert_configs_id_seq'::regclass);


--
-- Name: follow_alert_history id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.follow_alert_history ALTER COLUMN id SET DEFAULT nextval('public.follow_alert_history_id_seq'::regclass);


--
-- Name: follower_history id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.follower_history ALTER COLUMN id SET DEFAULT nextval('public.follower_history_id_seq'::regclass);


--
-- Name: follower_sync_status id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.follower_sync_status ALTER COLUMN id SET DEFAULT nextval('public.follower_sync_status_id_seq'::regclass);


--
-- Name: fortnite_sprites id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.fortnite_sprites ALTER COLUMN id SET DEFAULT nextval('public.fortnite_sprites_id_seq'::regclass);


--
-- Name: gacha_achievements id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_achievements ALTER COLUMN id SET DEFAULT nextval('public.gacha_achievements_id_seq'::regclass);


--
-- Name: gacha_banners id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_banners ALTER COLUMN id SET DEFAULT nextval('public.gacha_banners_id_seq'::regclass);


--
-- Name: gacha_command_aliases id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_command_aliases ALTER COLUMN id SET DEFAULT nextval('public.gacha_command_aliases_id_seq'::regclass);


--
-- Name: gacha_command_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_command_configs ALTER COLUMN id SET DEFAULT nextval('public.gacha_command_configs_id_seq'::regclass);


--
-- Name: gacha_integration_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_integration_configs ALTER COLUMN id SET DEFAULT nextval('public.gacha_integration_configs_id_seq'::regclass);


--
-- Name: gacha_inventory id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_inventory ALTER COLUMN id SET DEFAULT nextval('public.gacha_inventory_id_seq'::regclass);


--
-- Name: gacha_item_restrictions id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_item_restrictions ALTER COLUMN id SET DEFAULT nextval('public.gacha_item_restrictions_id_seq'::regclass);


--
-- Name: gacha_items id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_items ALTER COLUMN id SET DEFAULT nextval('public.gacha_items_id_seq'::regclass);


--
-- Name: gacha_overlay_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_overlay_configs ALTER COLUMN id SET DEFAULT nextval('public.gacha_overlay_configs_id_seq'::regclass);


--
-- Name: gacha_participants id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_participants ALTER COLUMN id SET DEFAULT nextval('public.gacha_participants_id_seq'::regclass);


--
-- Name: gacha_preferences id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_preferences ALTER COLUMN id SET DEFAULT nextval('public.gacha_preferences_id_seq'::regclass);


--
-- Name: gacha_pull_logs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_pull_logs ALTER COLUMN id SET DEFAULT nextval('public.gacha_pull_logs_id_seq'::regclass);


--
-- Name: gacha_rarity_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_rarity_configs ALTER COLUMN id SET DEFAULT nextval('public.gacha_rarity_configs_id_seq'::regclass);


--
-- Name: gacha_rarity_restrictions id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_rarity_restrictions ALTER COLUMN id SET DEFAULT nextval('public.gacha_rarity_restrictions_id_seq'::regclass);


--
-- Name: gacha_showcases id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_showcases ALTER COLUMN id SET DEFAULT nextval('public.gacha_showcases_id_seq'::regclass);


--
-- Name: gacha_sound_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_sound_configs ALTER COLUMN id SET DEFAULT nextval('public.gacha_sound_configs_id_seq'::regclass);


--
-- Name: gacha_user_achievements id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_user_achievements ALTER COLUMN id SET DEFAULT nextval('public.gacha_user_achievements_id_seq'::regclass);


--
-- Name: gacha_viewer_settings id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_viewer_settings ALTER COLUMN id SET DEFAULT nextval('public.gacha_viewer_settings_id_seq'::regclass);


--
-- Name: gacha_wishlists id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_wishlists ALTER COLUMN id SET DEFAULT nextval('public.gacha_wishlists_id_seq'::regclass);


--
-- Name: game_category_mappings id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_category_mappings ALTER COLUMN id SET DEFAULT nextval('public.game_category_mappings_id_seq'::regclass);


--
-- Name: game_data_cache id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_data_cache ALTER COLUMN id SET DEFAULT nextval('public.game_data_cache_id_seq'::regclass);


--
-- Name: game_overlay_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_overlay_configs ALTER COLUMN id SET DEFAULT nextval('public.game_overlay_configs_id_seq'::regclass);


--
-- Name: game_overlay_promos id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_overlay_promos ALTER COLUMN id SET DEFAULT nextval('public.game_overlay_promos_id_seq'::regclass);


--
-- Name: game_series id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_series ALTER COLUMN id SET DEFAULT nextval('public.game_series_id_seq'::regclass);


--
-- Name: game_series_blocks id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_series_blocks ALTER COLUMN id SET DEFAULT nextval('public.game_series_blocks_id_seq'::regclass);


--
-- Name: game_series_members id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_series_members ALTER COLUMN id SET DEFAULT nextval('public.game_series_members_id_seq'::regclass);


--
-- Name: game_session_snapshots id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_session_snapshots ALTER COLUMN id SET DEFAULT nextval('public.game_session_snapshots_id_seq'::regclass);


--
-- Name: gift_tree_blocks id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gift_tree_blocks ALTER COLUMN id SET DEFAULT nextval('public.gift_tree_blocks_id_seq'::regclass);


--
-- Name: gift_tree_chat_sent id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gift_tree_chat_sent ALTER COLUMN id SET DEFAULT nextval('public.gift_tree_chat_sent_id_seq'::regclass);


--
-- Name: gift_tree_events id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gift_tree_events ALTER COLUMN id SET DEFAULT nextval('public.gift_tree_events_id_seq'::regclass);


--
-- Name: gift_tree_gifts id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gift_tree_gifts ALTER COLUMN id SET DEFAULT nextval('public.gift_tree_gifts_id_seq'::regclass);


--
-- Name: gift_tree_goals id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gift_tree_goals ALTER COLUMN id SET DEFAULT nextval('public.gift_tree_goals_id_seq'::regclass);


--
-- Name: gift_tree_reports id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gift_tree_reports ALTER COLUMN id SET DEFAULT nextval('public.gift_tree_reports_id_seq'::regclass);


--
-- Name: giveaway_blacklist id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.giveaway_blacklist ALTER COLUMN id SET DEFAULT nextval('public.giveaway_blacklist_id_seq'::regclass);


--
-- Name: giveaway_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.giveaway_configs ALTER COLUMN id SET DEFAULT nextval('public.giveaway_configs_id_seq'::regclass);


--
-- Name: giveaway_participants id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.giveaway_participants ALTER COLUMN id SET DEFAULT nextval('public.giveaway_participants_id_seq'::regclass);


--
-- Name: giveaway_sessions id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.giveaway_sessions ALTER COLUMN id SET DEFAULT nextval('public.giveaway_sessions_id_seq'::regclass);


--
-- Name: giveaway_winner_cooldowns id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.giveaway_winner_cooldowns ALTER COLUMN id SET DEFAULT nextval('public.giveaway_winner_cooldowns_id_seq'::regclass);


--
-- Name: giveaway_winners id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.giveaway_winners ALTER COLUMN id SET DEFAULT nextval('public.giveaway_winners_id_seq'::regclass);


--
-- Name: global_emote_log id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.global_emote_log ALTER COLUMN id SET DEFAULT nextval('public.global_emote_log_id_seq'::regclass);


--
-- Name: global_emote_managers id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.global_emote_managers ALTER COLUMN id SET DEFAULT nextval('public.global_emote_managers_id_seq'::regclass);


--
-- Name: global_emote_requests id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.global_emote_requests ALTER COLUMN id SET DEFAULT nextval('public.global_emote_requests_id_seq'::regclass);


--
-- Name: global_emotes id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.global_emotes ALTER COLUMN id SET DEFAULT nextval('public.global_emotes_id_seq'::regclass);


--
-- Name: integration_requests id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.integration_requests ALTER COLUMN id SET DEFAULT nextval('public.integration_requests_id_seq'::regclass);


--
-- Name: linked_game_accounts id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.linked_game_accounts ALTER COLUMN id SET DEFAULT nextval('public.linked_game_accounts_id_seq'::regclass);


--
-- Name: live_overlay_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.live_overlay_configs ALTER COLUMN id SET DEFAULT nextval('public.live_overlay_configs_id_seq'::regclass);


--
-- Name: live_translation_access id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.live_translation_access ALTER COLUMN id SET DEFAULT nextval('public.live_translation_access_id_seq'::regclass);


--
-- Name: live_translation_sessions id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.live_translation_sessions ALTER COLUMN id SET DEFAULT nextval('public.live_translation_sessions_id_seq'::regclass);


--
-- Name: live_translation_settings id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.live_translation_settings ALTER COLUMN id SET DEFAULT nextval('public.live_translation_settings_id_seq'::regclass);


--
-- Name: lol_coach_settings id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.lol_coach_settings ALTER COLUMN id SET DEFAULT nextval('public.lol_coach_settings_id_seq'::regclass);


--
-- Name: lol_prediction_bets id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.lol_prediction_bets ALTER COLUMN id SET DEFAULT nextval('public.lol_prediction_bets_id_seq'::regclass);


--
-- Name: lol_prediction_points id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.lol_prediction_points ALTER COLUMN id SET DEFAULT nextval('public.lol_prediction_points_id_seq'::regclass);


--
-- Name: lol_predictions id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.lol_predictions ALTER COLUMN id SET DEFAULT nextval('public.lol_predictions_id_seq'::regclass);


--
-- Name: mercadopago_connections id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.mercadopago_connections ALTER COLUMN id SET DEFAULT nextval('public.mercadopago_connections_id_seq'::regclass);


--
-- Name: mercadopago_payments id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.mercadopago_payments ALTER COLUMN id SET DEFAULT nextval('public.mercadopago_payments_id_seq'::regclass);


--
-- Name: mercadopago_test_channels id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.mercadopago_test_channels ALTER COLUMN id SET DEFAULT nextval('public.mercadopago_test_channels_id_seq'::regclass);


--
-- Name: moderation_command_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.moderation_command_configs ALTER COLUMN id SET DEFAULT nextval('public.moderation_command_configs_id_seq'::regclass);


--
-- Name: moderation_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.moderation_configs ALTER COLUMN id SET DEFAULT nextval('public.moderation_configs_id_seq'::regclass);


--
-- Name: moderation_filters id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.moderation_filters ALTER COLUMN id SET DEFAULT nextval('public.moderation_filters_id_seq'::regclass);


--
-- Name: moderation_logs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.moderation_logs ALTER COLUMN id SET DEFAULT nextval('public.moderation_logs_id_seq'::regclass);


--
-- Name: multiview_layouts id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.multiview_layouts ALTER COLUMN id SET DEFAULT nextval('public.multiview_layouts_id_seq'::regclass);


--
-- Name: now_playing_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.now_playing_configs ALTER COLUMN id SET DEFAULT nextval('public.now_playing_configs_id_seq'::regclass);


--
-- Name: pet_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.pet_configs ALTER COLUMN id SET DEFAULT nextval('public.pet_configs_id_seq'::regclass);


--
-- Name: plans id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.plans ALTER COLUMN id SET DEFAULT nextval('public.plans_id_seq'::regclass);


--
-- Name: platform_billing_emails id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.platform_billing_emails ALTER COLUMN id SET DEFAULT nextval('public.platform_billing_emails_id_seq'::regclass);


--
-- Name: platform_signups id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.platform_signups ALTER COLUMN id SET DEFAULT nextval('public.platform_signups_id_seq'::regclass);


--
-- Name: platform_waitlist id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.platform_waitlist ALTER COLUMN id SET DEFAULT nextval('public.platform_waitlist_id_seq'::regclass);


--
-- Name: platform_waitlist_emails id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.platform_waitlist_emails ALTER COLUMN id SET DEFAULT nextval('public.platform_waitlist_emails_id_seq'::regclass);


--
-- Name: platform_webhook_events id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.platform_webhook_events ALTER COLUMN id SET DEFAULT nextval('public.platform_webhook_events_id_seq'::regclass);


--
-- Name: player_card_instances id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.player_card_instances ALTER COLUMN id SET DEFAULT nextval('public.player_card_instances_id_seq'::regclass);


--
-- Name: player_pack_inventory id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.player_pack_inventory ALTER COLUMN id SET DEFAULT nextval('public.player_pack_inventory_id_seq'::regclass);


--
-- Name: player_queue_channels id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.player_queue_channels ALTER COLUMN id SET DEFAULT nextval('public.player_queue_channels_id_seq'::regclass);


--
-- Name: player_queue_designs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.player_queue_designs ALTER COLUMN id SET DEFAULT nextval('public.player_queue_designs_id_seq'::regclass);


--
-- Name: player_queue_entries id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.player_queue_entries ALTER COLUMN id SET DEFAULT nextval('public.player_queue_entries_id_seq'::regclass);


--
-- Name: player_queue_modes id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.player_queue_modes ALTER COLUMN id SET DEFAULT nextval('public.player_queue_modes_id_seq'::regclass);


--
-- Name: player_queue_plays id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.player_queue_plays ALTER COLUMN id SET DEFAULT nextval('public.player_queue_plays_id_seq'::regclass);


--
-- Name: player_queue_profiles id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.player_queue_profiles ALTER COLUMN id SET DEFAULT nextval('public.player_queue_profiles_id_seq'::regclass);


--
-- Name: promo_channel_settings id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_channel_settings ALTER COLUMN id SET DEFAULT nextval('public.promo_channel_settings_id_seq'::regclass);


--
-- Name: promo_own_card_counts id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_own_card_counts ALTER COLUMN id SET DEFAULT nextval('public.promo_own_card_counts_id_seq'::regclass);


--
-- Name: promo_own_cards id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_own_cards ALTER COLUMN id SET DEFAULT nextval('public.promo_own_cards_id_seq'::regclass);


--
-- Name: promo_own_templates id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_own_templates ALTER COLUMN id SET DEFAULT nextval('public.promo_own_templates_id_seq'::regclass);


--
-- Name: promo_piece_overrides id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_piece_overrides ALTER COLUMN id SET DEFAULT nextval('public.promo_piece_overrides_id_seq'::regclass);


--
-- Name: promo_pieces id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_pieces ALTER COLUMN id SET DEFAULT nextval('public.promo_pieces_id_seq'::regclass);


--
-- Name: promo_template_overrides id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_template_overrides ALTER COLUMN id SET DEFAULT nextval('public.promo_template_overrides_id_seq'::regclass);


--
-- Name: promo_templates id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_templates ALTER COLUMN id SET DEFAULT nextval('public.promo_templates_id_seq'::regclass);


--
-- Name: promo_view_counts id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_view_counts ALTER COLUMN id SET DEFAULT nextval('public.promo_view_counts_id_seq'::regclass);


--
-- Name: promo_zone_overrides id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_zone_overrides ALTER COLUMN id SET DEFAULT nextval('public.promo_zone_overrides_id_seq'::regclass);


--
-- Name: promo_zones id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_zones ALTER COLUMN id SET DEFAULT nextval('public.promo_zones_id_seq'::regclass);


--
-- Name: public_command_overrides id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.public_command_overrides ALTER COLUMN id SET DEFAULT nextval('public.public_command_overrides_id_seq'::regclass);


--
-- Name: raffle_participants id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.raffle_participants ALTER COLUMN id SET DEFAULT nextval('public.raffle_participants_id_seq'::regclass);


--
-- Name: raffle_winners id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.raffle_winners ALTER COLUMN id SET DEFAULT nextval('public.raffle_winners_id_seq'::regclass);


--
-- Name: raffles id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.raffles ALTER COLUMN id SET DEFAULT nextval('public.raffles_id_seq'::regclass);


--
-- Name: rank_card_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.rank_card_configs ALTER COLUMN id SET DEFAULT nextval('public.rank_card_configs_id_seq'::regclass);


--
-- Name: rank_card_level_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.rank_card_level_configs ALTER COLUMN id SET DEFAULT nextval('public.rank_card_level_configs_id_seq'::regclass);


--
-- Name: ruleta_command_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.ruleta_command_configs ALTER COLUMN id SET DEFAULT nextval('public.ruleta_command_configs_id_seq'::regclass);


--
-- Name: ruleta_mod_restores id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.ruleta_mod_restores ALTER COLUMN id SET DEFAULT nextval('public.ruleta_mod_restores_id_seq'::regclass);


--
-- Name: song_request_bans id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_bans ALTER COLUMN id SET DEFAULT nextval('public.song_request_bans_id_seq'::regclass);


--
-- Name: song_request_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_configs ALTER COLUMN id SET DEFAULT nextval('public.song_request_configs_id_seq'::regclass);


--
-- Name: song_request_history id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_history ALTER COLUMN id SET DEFAULT nextval('public.song_request_history_id_seq'::regclass);


--
-- Name: song_request_pending id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_pending ALTER COLUMN id SET DEFAULT nextval('public.song_request_pending_id_seq'::regclass);


--
-- Name: song_request_playlist_items id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_playlist_items ALTER COLUMN id SET DEFAULT nextval('public.song_request_playlist_items_id_seq'::regclass);


--
-- Name: song_request_playlist_votes id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_playlist_votes ALTER COLUMN id SET DEFAULT nextval('public.song_request_playlist_votes_id_seq'::regclass);


--
-- Name: song_request_playlists id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_playlists ALTER COLUMN id SET DEFAULT nextval('public.song_request_playlists_id_seq'::regclass);


--
-- Name: song_request_queue id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_queue ALTER COLUMN id SET DEFAULT nextval('public.song_request_queue_id_seq'::regclass);


--
-- Name: song_request_tracks id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_tracks ALTER COLUMN id SET DEFAULT nextval('public.song_request_tracks_id_seq'::regclass);


--
-- Name: song_request_trusted id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_trusted ALTER COLUMN id SET DEFAULT nextval('public.song_request_trusted_id_seq'::regclass);


--
-- Name: sound_alert_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_alert_configs ALTER COLUMN id SET DEFAULT nextval('public.sound_alert_configs_id_seq'::regclass);


--
-- Name: sound_alert_files id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_alert_files ALTER COLUMN id SET DEFAULT nextval('public.sound_alert_files_id_seq'::regclass);


--
-- Name: sound_alert_history id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_alert_history ALTER COLUMN id SET DEFAULT nextval('public.sound_alert_history_id_seq'::regclass);


--
-- Name: sound_alert_reward_files id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_alert_reward_files ALTER COLUMN id SET DEFAULT nextval('public.sound_alert_reward_files_id_seq'::regclass);


--
-- Name: sound_board_bits_transactions id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_bits_transactions ALTER COLUMN id SET DEFAULT nextval('public.sound_board_bits_transactions_id_seq'::regclass);


--
-- Name: sound_board_button_effects id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_button_effects ALTER COLUMN id SET DEFAULT nextval('public.sound_board_button_effects_id_seq'::regclass);


--
-- Name: sound_board_button_media id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_button_media ALTER COLUMN id SET DEFAULT nextval('public.sound_board_button_media_id_seq'::regclass);


--
-- Name: sound_board_button_rewards id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_button_rewards ALTER COLUMN id SET DEFAULT nextval('public.sound_board_button_rewards_id_seq'::regclass);


--
-- Name: sound_board_buttons id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_buttons ALTER COLUMN id SET DEFAULT nextval('public.sound_board_buttons_id_seq'::regclass);


--
-- Name: sound_board_channels id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_channels ALTER COLUMN id SET DEFAULT nextval('public.sound_board_channels_id_seq'::regclass);


--
-- Name: sound_board_plays id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_plays ALTER COLUMN id SET DEFAULT nextval('public.sound_board_plays_id_seq'::regclass);


--
-- Name: sound_board_queue_events id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_queue_events ALTER COLUMN id SET DEFAULT nextval('public.sound_board_queue_events_id_seq'::regclass);


--
-- Name: sound_board_redemptions id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_redemptions ALTER COLUMN id SET DEFAULT nextval('public.sound_board_redemptions_id_seq'::regclass);


--
-- Name: sound_boards id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_boards ALTER COLUMN id SET DEFAULT nextval('public.sound_boards_id_seq'::regclass);


--
-- Name: sound_library_favorites id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_library_favorites ALTER COLUMN id SET DEFAULT nextval('public.sound_library_favorites_id_seq'::regclass);


--
-- Name: sound_library_notices id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_library_notices ALTER COLUMN id SET DEFAULT nextval('public.sound_library_notices_id_seq'::regclass);


--
-- Name: sound_library_reports id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_library_reports ALTER COLUMN id SET DEFAULT nextval('public.sound_library_reports_id_seq'::regclass);


--
-- Name: sound_library_settings id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_library_settings ALTER COLUMN id SET DEFAULT nextval('public.sound_library_settings_id_seq'::regclass);


--
-- Name: sound_library_sounds id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_library_sounds ALTER COLUMN id SET DEFAULT nextval('public.sound_library_sounds_id_seq'::regclass);


--
-- Name: sound_library_tags id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_library_tags ALTER COLUMN id SET DEFAULT nextval('public.sound_library_tags_id_seq'::regclass);


--
-- Name: sound_library_terms_acceptances id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_library_terms_acceptances ALTER COLUMN id SET DEFAULT nextval('public.sound_library_terms_acceptances_id_seq'::regclass);


--
-- Name: speak_chat_config_history id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.speak_chat_config_history ALTER COLUMN id SET DEFAULT nextval('public.speak_chat_config_history_id_seq'::regclass);


--
-- Name: speak_chat_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.speak_chat_configs ALTER COLUMN id SET DEFAULT nextval('public.speak_chat_configs_id_seq'::regclass);


--
-- Name: speak_chat_usage_backup id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.speak_chat_usage_backup ALTER COLUMN id SET DEFAULT nextval('public.speak_chat_usage_id_seq'::regclass);


--
-- Name: speak_chat_usage_log id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.speak_chat_usage_log ALTER COLUMN id SET DEFAULT nextval('public.speak_chat_usage_log_id_seq'::regclass);


--
-- Name: stream_chat_activities id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.stream_chat_activities ALTER COLUMN id SET DEFAULT nextval('public.stream_chat_activities_id_seq'::regclass);


--
-- Name: supporter_payments id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.supporter_payments ALTER COLUMN id SET DEFAULT nextval('public.supporter_payments_id_seq'::regclass);


--
-- Name: supporters_page_config id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.supporters_page_config ALTER COLUMN id SET DEFAULT nextval('public.supporters_page_config_id_seq'::regclass);


--
-- Name: system_admins id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.system_admins ALTER COLUMN id SET DEFAULT nextval('public.system_admins_id_seq'::regclass);


--
-- Name: tenant_addons id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_addons ALTER COLUMN id SET DEFAULT nextval('public.tenant_addons_id_seq'::regclass);


--
-- Name: tenant_billing_reminders id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_billing_reminders ALTER COLUMN id SET DEFAULT nextval('public.tenant_billing_reminders_id_seq'::regclass);


--
-- Name: tenant_buyer_recovery_codes id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_buyer_recovery_codes ALTER COLUMN id SET DEFAULT nextval('public.tenant_buyer_recovery_codes_id_seq'::regclass);


--
-- Name: tenant_credentials id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_credentials ALTER COLUMN id SET DEFAULT nextval('public.tenant_credentials_id_seq'::regclass);


--
-- Name: tenant_invitations id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_invitations ALTER COLUMN id SET DEFAULT nextval('public.tenant_invitations_id_seq'::regclass);


--
-- Name: tenant_payments id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_payments ALTER COLUMN id SET DEFAULT nextval('public.tenant_payments_id_seq'::regclass);


--
-- Name: tenant_subscriptions id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_subscriptions ALTER COLUMN id SET DEFAULT nextval('public.tenant_subscriptions_id_seq'::regclass);


--
-- Name: tenants id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenants ALTER COLUMN id SET DEFAULT nextval('public.tenants_id_seq'::regclass);


--
-- Name: tier_features id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tier_features ALTER COLUMN id SET DEFAULT nextval('public.tier_features_id_seq'::regclass);


--
-- Name: tier_history id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tier_history ALTER COLUMN id SET DEFAULT nextval('public.tier_history_id_seq'::regclass);


--
-- Name: timer_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_configs ALTER COLUMN id SET DEFAULT nextval('public.timer_configs_id_seq'::regclass);


--
-- Name: timer_event_cooldowns id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_event_cooldowns ALTER COLUMN id SET DEFAULT nextval('public.timer_event_cooldowns_id_seq'::regclass);


--
-- Name: timer_event_logs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_event_logs ALTER COLUMN id SET DEFAULT nextval('public.timer_event_logs_id_seq'::regclass);


--
-- Name: timer_happyhour id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_happyhour ALTER COLUMN id SET DEFAULT nextval('public.timer_happyhour_id_seq'::regclass);


--
-- Name: timer_manual_happyhour id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_manual_happyhour ALTER COLUMN id SET DEFAULT nextval('public.timer_manual_happyhour_id_seq'::regclass);


--
-- Name: timer_media_files id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_media_files ALTER COLUMN id SET DEFAULT nextval('public.timer_media_files_id_seq'::regclass);


--
-- Name: timer_schedules id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_schedules ALTER COLUMN id SET DEFAULT nextval('public.timer_schedules_id_seq'::regclass);


--
-- Name: timer_session_backups id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_session_backups ALTER COLUMN id SET DEFAULT nextval('public.timer_session_backups_id_seq'::regclass);


--
-- Name: timer_sessions id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_sessions ALTER COLUMN id SET DEFAULT nextval('public.timer_sessions_id_seq'::regclass);


--
-- Name: timer_states id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_states ALTER COLUMN id SET DEFAULT nextval('public.timer_states_id_seq'::regclass);


--
-- Name: timer_templates id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_templates ALTER COLUMN id SET DEFAULT nextval('public.timer_templates_id_seq'::regclass);


--
-- Name: timers id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timers ALTER COLUMN id SET DEFAULT nextval('public.timers_id_seq'::regclass);


--
-- Name: tips_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tips_configs ALTER COLUMN id SET DEFAULT nextval('public.tips_configs_id_seq'::regclass);


--
-- Name: tips_history id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tips_history ALTER COLUMN id SET DEFAULT nextval('public.tips_history_id_seq'::regclass);


--
-- Name: tournament_blue_shell_rules id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_blue_shell_rules ALTER COLUMN id SET DEFAULT nextval('public.tournament_blue_shell_rules_id_seq'::regclass);


--
-- Name: tournament_divisions id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_divisions ALTER COLUMN id SET DEFAULT nextval('public.tournament_divisions_id_seq'::regclass);


--
-- Name: tournament_editions id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_editions ALTER COLUMN id SET DEFAULT nextval('public.tournament_editions_id_seq'::regclass);


--
-- Name: tournament_fortnite_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_configs ALTER COLUMN id SET DEFAULT nextval('public.tournament_fortnite_configs_id_seq'::regclass);


--
-- Name: tournament_fortnite_files id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_files ALTER COLUMN id SET DEFAULT nextval('public.tournament_fortnite_files_id_seq'::regclass);


--
-- Name: tournament_fortnite_games id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_games ALTER COLUMN id SET DEFAULT nextval('public.tournament_fortnite_games_id_seq'::regclass);


--
-- Name: tournament_fortnite_group_teams id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_group_teams ALTER COLUMN id SET DEFAULT nextval('public.tournament_fortnite_group_teams_id_seq'::regclass);


--
-- Name: tournament_fortnite_groups id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_groups ALTER COLUMN id SET DEFAULT nextval('public.tournament_fortnite_groups_id_seq'::regclass);


--
-- Name: tournament_fortnite_reports id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_reports ALTER COLUMN id SET DEFAULT nextval('public.tournament_fortnite_reports_id_seq'::regclass);


--
-- Name: tournament_fortnite_result_audit id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_result_audit ALTER COLUMN id SET DEFAULT nextval('public.tournament_fortnite_result_audit_id_seq'::regclass);


--
-- Name: tournament_fortnite_results id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_results ALTER COLUMN id SET DEFAULT nextval('public.tournament_fortnite_results_id_seq'::regclass);


--
-- Name: tournament_fortnite_session_checkins id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_session_checkins ALTER COLUMN id SET DEFAULT nextval('public.tournament_fortnite_session_checkins_id_seq'::regclass);


--
-- Name: tournament_fortnite_sessions id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_sessions ALTER COLUMN id SET DEFAULT nextval('public.tournament_fortnite_sessions_id_seq'::regclass);


--
-- Name: tournament_games id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_games ALTER COLUMN id SET DEFAULT nextval('public.tournament_games_id_seq'::regclass);


--
-- Name: tournament_lp_snapshots id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_lp_snapshots ALTER COLUMN id SET DEFAULT nextval('public.tournament_lp_snapshots_id_seq'::regclass);


--
-- Name: tournament_matches id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_matches ALTER COLUMN id SET DEFAULT nextval('public.tournament_matches_id_seq'::regclass);


--
-- Name: tournament_overlay_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_overlay_configs ALTER COLUMN id SET DEFAULT nextval('public.tournament_overlay_configs_id_seq'::regclass);


--
-- Name: tournament_participants id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_participants ALTER COLUMN id SET DEFAULT nextval('public.tournament_participants_id_seq'::regclass);


--
-- Name: tournament_prize_tiers id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_prize_tiers ALTER COLUMN id SET DEFAULT nextval('public.tournament_prize_tiers_id_seq'::regclass);


--
-- Name: tournament_punishment_types id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_punishment_types ALTER COLUMN id SET DEFAULT nextval('public.tournament_punishment_types_id_seq'::regclass);


--
-- Name: tournament_riot_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_riot_configs ALTER COLUMN id SET DEFAULT nextval('public.tournament_riot_configs_id_seq'::regclass);


--
-- Name: tournament_rule_documents id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_rule_documents ALTER COLUMN id SET DEFAULT nextval('public.tournament_rule_documents_id_seq'::regclass);


--
-- Name: tournament_shell_events id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_shell_events ALTER COLUMN id SET DEFAULT nextval('public.tournament_shell_events_id_seq'::regclass);


--
-- Name: tournament_shell_inventories id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_shell_inventories ALTER COLUMN id SET DEFAULT nextval('public.tournament_shell_inventories_id_seq'::regclass);


--
-- Name: tournament_shell_triggers id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_shell_triggers ALTER COLUMN id SET DEFAULT nextval('public.tournament_shell_triggers_id_seq'::regclass);


--
-- Name: tournament_sponsors id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_sponsors ALTER COLUMN id SET DEFAULT nextval('public.tournament_sponsors_id_seq'::regclass);


--
-- Name: tournament_teams id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_teams ALTER COLUMN id SET DEFAULT nextval('public.tournament_teams_id_seq'::regclass);


--
-- Name: tournament_win_conditions id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_win_conditions ALTER COLUMN id SET DEFAULT nextval('public.tournament_win_conditions_id_seq'::regclass);


--
-- Name: tts_cache_entries id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tts_cache_entries ALTER COLUMN id SET DEFAULT nextval('public.tts_cache_entries_id_seq'::regclass);


--
-- Name: tts_credit_balances id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tts_credit_balances ALTER COLUMN id SET DEFAULT nextval('public.tts_credit_balances_id_seq'::regclass);


--
-- Name: tts_credit_ledger id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tts_credit_ledger ALTER COLUMN id SET DEFAULT nextval('public.tts_credit_ledger_id_seq'::regclass);


--
-- Name: tts_fish_voice_requests id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tts_fish_voice_requests ALTER COLUMN id SET DEFAULT nextval('public.tts_fish_voice_requests_id_seq'::regclass);


--
-- Name: twitch_lead_moderators_seen id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.twitch_lead_moderators_seen ALTER COLUMN id SET DEFAULT nextval('public.twitch_lead_moderators_seen_id_seq'::regclass);


--
-- Name: upgrade_attempt_log id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.upgrade_attempt_log ALTER COLUMN id SET DEFAULT nextval('public.upgrade_attempt_log_id_seq'::regclass);


--
-- Name: user_achievements id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.user_achievements ALTER COLUMN id SET DEFAULT nextval('public.user_achievements_id_seq'::regclass);


--
-- Name: user_coins id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.user_coins ALTER COLUMN id SET DEFAULT nextval('public.user_coins_id_seq'::regclass);


--
-- Name: user_fortnite_sprites id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.user_fortnite_sprites ALTER COLUMN id SET DEFAULT nextval('public.user_fortnite_sprites_id_seq'::regclass);


--
-- Name: user_riot_accounts id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.user_riot_accounts ALTER COLUMN id SET DEFAULT nextval('public.user_riot_accounts_id_seq'::regclass);


--
-- Name: user_spirit_notification_prefs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.user_spirit_notification_prefs ALTER COLUMN id SET DEFAULT nextval('public.user_spirit_notification_prefs_id_seq'::regclass);


--
-- Name: user_strikes id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.user_strikes ALTER COLUMN id SET DEFAULT nextval('public.user_strikes_id_seq'::regclass);


--
-- Name: user_subscription_tiers id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.user_subscription_tiers ALTER COLUMN id SET DEFAULT nextval('public.user_subscription_tiers_id_seq'::regclass);


--
-- Name: user_xp id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.user_xp ALTER COLUMN id SET DEFAULT nextval('public.user_xp_id_seq'::regclass);


--
-- Name: user_xp_global id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.user_xp_global ALTER COLUMN id SET DEFAULT nextval('public.user_xp_global_id_seq'::regclass);


--
-- Name: username_history id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.username_history ALTER COLUMN id SET DEFAULT nextval('public.username_history_id_seq'::regclass);


--
-- Name: viewer_role_channels id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.viewer_role_channels ALTER COLUMN id SET DEFAULT nextval('public.viewer_role_channels_id_seq'::regclass);


--
-- Name: viewer_roles id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.viewer_roles ALTER COLUMN id SET DEFAULT nextval('public.viewer_roles_id_seq'::regclass);


--
-- Name: watchtime_adjustments id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.watchtime_adjustments ALTER COLUMN id SET DEFAULT nextval('public.watchtime_adjustments_id_seq'::regclass);


--
-- Name: watchtime_command_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.watchtime_command_configs ALTER COLUMN id SET DEFAULT nextval('public.watchtime_command_configs_id_seq'::regclass);


--
-- Name: watchtime_streams id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.watchtime_streams ALTER COLUMN id SET DEFAULT nextval('public.watchtime_streams_id_seq'::regclass);


--
-- Name: watchtime_totals id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.watchtime_totals ALTER COLUMN id SET DEFAULT nextval('public.watchtime_totals_id_seq'::regclass);


--
-- Name: wheel_pending_deliveries id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.wheel_pending_deliveries ALTER COLUMN id SET DEFAULT nextval('public.wheel_pending_deliveries_id_seq'::regclass);


--
-- Name: wheel_raffle_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.wheel_raffle_configs ALTER COLUMN id SET DEFAULT nextval('public.wheel_raffle_configs_id_seq'::regclass);


--
-- Name: wheel_raffle_entries id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.wheel_raffle_entries ALTER COLUMN id SET DEFAULT nextval('public.wheel_raffle_entries_id_seq'::regclass);


--
-- Name: wheel_segments id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.wheel_segments ALTER COLUMN id SET DEFAULT nextval('public.wheel_segments_id_seq'::regclass);


--
-- Name: wheel_spins id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.wheel_spins ALTER COLUMN id SET DEFAULT nextval('public.wheel_spins_id_seq'::regclass);


--
-- Name: wheel_wallet_sources id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.wheel_wallet_sources ALTER COLUMN id SET DEFAULT nextval('public.wheel_wallet_sources_id_seq'::regclass);


--
-- Name: wheel_wallets id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.wheel_wallets ALTER COLUMN id SET DEFAULT nextval('public.wheel_wallets_id_seq'::regclass);


--
-- Name: wheels id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.wheels ALTER COLUMN id SET DEFAULT nextval('public.wheels_id_seq'::regclass);


--
-- Name: xp_achievements id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.xp_achievements ALTER COLUMN id SET DEFAULT nextval('public.xp_achievements_id_seq'::regclass);


--
-- Name: xp_boosts id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.xp_boosts ALTER COLUMN id SET DEFAULT nextval('public.xp_boosts_id_seq'::regclass);


--
-- Name: xp_configs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.xp_configs ALTER COLUMN id SET DEFAULT nextval('public.xp_configs_id_seq'::regclass);


--
-- Name: xp_roles id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.xp_roles ALTER COLUMN id SET DEFAULT nextval('public.xp_roles_id_seq'::regclass);


--
-- Name: xp_seasonal id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.xp_seasonal ALTER COLUMN id SET DEFAULT nextval('public.xp_seasonal_id_seq'::regclass);


--
-- Name: xp_store_items id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.xp_store_items ALTER COLUMN id SET DEFAULT nextval('public.xp_store_items_id_seq'::regclass);


--
-- Name: xp_store_purchases id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.xp_store_purchases ALTER COLUMN id SET DEFAULT nextval('public.xp_store_purchases_id_seq'::regclass);


--
-- Name: xp_transactions id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.xp_transactions ALTER COLUMN id SET DEFAULT nextval('public.xp_transactions_id_seq'::regclass);


--
-- Name: __EFMigrationsHistory PK___EFMigrationsHistory; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public."__EFMigrationsHistory"
    ADD CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId");


--
-- Name: bot_tokens PK_bot_tokens; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.bot_tokens
    ADD CONSTRAINT "PK_bot_tokens" PRIMARY KEY ("Id");


--
-- Name: categories PK_categories; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.categories
    ADD CONSTRAINT "PK_categories" PRIMARY KEY ("Id");


--
-- Name: chat_messages PK_chat_messages; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.chat_messages
    ADD CONSTRAINT "PK_chat_messages" PRIMARY KEY ("Id");


--
-- Name: command_counters PK_command_counters; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.command_counters
    ADD CONSTRAINT "PK_command_counters" PRIMARY KEY (id);


--
-- Name: command_settings PK_command_settings; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.command_settings
    ADD CONSTRAINT "PK_command_settings" PRIMARY KEY ("Id");


--
-- Name: command_uses PK_command_uses; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.command_uses
    ADD CONSTRAINT "PK_command_uses" PRIMARY KEY (id);


--
-- Name: custom_commands PK_custom_commands; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.custom_commands
    ADD CONSTRAINT "PK_custom_commands" PRIMARY KEY ("Id");


--
-- Name: discord_design_templates discord_design_templates_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_design_templates
    ADD CONSTRAINT discord_design_templates_pkey PRIMARY KEY (id);


--
-- Name: discord_template_publications discord_template_publications_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_template_publications
    ADD CONSTRAINT discord_template_publications_pkey PRIMARY KEY (id);


--
-- Name: discord_template_reports discord_template_reports_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_template_reports
    ADD CONSTRAINT discord_template_reports_pkey PRIMARY KEY (id);


--
-- Name: discord_template_uses discord_template_uses_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_template_uses
    ADD CONSTRAINT discord_template_uses_pkey PRIMARY KEY (id);


--
-- Name: discord_template_publications uq_discord_template_publications; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_template_publications
    ADD CONSTRAINT uq_discord_template_publications UNIQUE (template_id, status);


--
-- Name: discord_template_reports uq_discord_template_reports; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_template_reports
    ADD CONSTRAINT uq_discord_template_reports UNIQUE (template_id, user_id);


--
-- Name: discord_template_uses uq_discord_template_uses; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_template_uses
    ADD CONSTRAINT uq_discord_template_uses UNIQUE (template_id, user_id);


--
-- Name: discord_member_actions discord_member_actions_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_member_actions
    ADD CONSTRAINT discord_member_actions_pkey PRIMARY KEY (id);


--
-- Name: discord_member_logs discord_member_logs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_member_logs
    ADD CONSTRAINT discord_member_logs_pkey PRIMARY KEY (id);


--
-- Name: discord_server_applies discord_server_applies_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_server_applies
    ADD CONSTRAINT discord_server_applies_pkey PRIMARY KEY (id);


--
-- Name: discord_server_drafts discord_server_drafts_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_server_drafts
    ADD CONSTRAINT discord_server_drafts_pkey PRIMARY KEY (id);


--
-- Name: discord_design_templates uq_discord_design_templates_link; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_design_templates
    ADD CONSTRAINT uq_discord_design_templates_link UNIQUE (tenant_id, link_code);


--
-- Name: discord_member_logs uq_discord_member_logs; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_member_logs
    ADD CONSTRAINT uq_discord_member_logs UNIQUE (tenant_id, guild_id);


--
-- Name: discord_server_drafts uq_discord_server_drafts; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_server_drafts
    ADD CONSTRAINT uq_discord_server_drafts UNIQUE (tenant_id, guild_id);


--
-- Name: gacha_linked_accounts PK_gacha_linked_accounts; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_linked_accounts
    ADD CONSTRAINT "PK_gacha_linked_accounts" PRIMARY KEY (id);


--
-- Name: game_aliases PK_game_aliases; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_aliases
    ADD CONSTRAINT "PK_game_aliases" PRIMARY KEY (alias);


--
-- Name: game_cache PK_game_cache; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_cache
    ADD CONSTRAINT "PK_game_cache" PRIMARY KEY (game_id);


--
-- Name: game_history PK_game_history; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_history
    ADD CONSTRAINT "PK_game_history" PRIMARY KEY ("Id");


--
-- Name: micro_game_commands PK_micro_game_commands; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.micro_game_commands
    ADD CONSTRAINT "PK_micro_game_commands" PRIMARY KEY ("Id");


--
-- Name: scripted_commands PK_scripted_commands; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.scripted_commands
    ADD CONSTRAINT "PK_scripted_commands" PRIMARY KEY ("Id");


--
-- Name: shoutout_configs PK_shoutout_configs; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.shoutout_configs
    ADD CONSTRAINT "PK_shoutout_configs" PRIMARY KEY (id);


--
-- Name: shoutout_history PK_shoutout_history; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.shoutout_history
    ADD CONSTRAINT "PK_shoutout_history" PRIMARY KEY (id);


--
-- Name: system_settings PK_system_settings; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.system_settings
    ADD CONSTRAINT "PK_system_settings" PRIMARY KEY (id);


--
-- Name: title_history PK_title_history; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.title_history
    ADD CONSTRAINT "PK_title_history" PRIMARY KEY (id);


--
-- Name: user_access PK_user_access; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.user_access
    ADD CONSTRAINT "PK_user_access" PRIMARY KEY ("Id");


--
-- Name: user_channel_permissions PK_user_channel_permissions; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.user_channel_permissions
    ADD CONSTRAINT "PK_user_channel_permissions" PRIMARY KEY ("Id");


--
-- Name: users PK_users; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.users
    ADD CONSTRAINT "PK_users" PRIMARY KEY (id);


--
-- Name: account_link_events account_link_events_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.account_link_events
    ADD CONSTRAINT account_link_events_pkey PRIMARY KEY (id);


--
-- Name: accounts accounts_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.accounts
    ADD CONSTRAINT accounts_pkey PRIMARY KEY (id);


--
-- Name: addon_prices addon_prices_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.addon_prices
    ADD CONSTRAINT addon_prices_pkey PRIMARY KEY (capability_key, period_months);


--
-- Name: admin_mod_actions admin_mod_actions_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.admin_mod_actions
    ADD CONSTRAINT admin_mod_actions_pkey PRIMARY KEY (id);


--
-- Name: ai_usage_logs ai_usage_logs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.ai_usage_logs
    ADD CONSTRAINT ai_usage_logs_pkey PRIMARY KEY (id);


--
-- Name: banned_words banned_words_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.banned_words
    ADD CONSTRAINT banned_words_pkey PRIMARY KEY (id);


--
-- Name: billing_profiles billing_profiles_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.billing_profiles
    ADD CONSTRAINT billing_profiles_pkey PRIMARY KEY (id);


--
-- Name: bot_catalog bot_catalog_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.bot_catalog
    ADD CONSTRAINT bot_catalog_pkey PRIMARY KEY (id);


--
-- Name: brand_assets brand_assets_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.brand_assets
    ADD CONSTRAINT brand_assets_pkey PRIMARY KEY (id);


--
-- Name: brand_slots brand_slots_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.brand_slots
    ADD CONSTRAINT brand_slots_pkey PRIMARY KEY (slot_key);


--
-- Name: capabilities capabilities_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.capabilities
    ADD CONSTRAINT capabilities_pkey PRIMARY KEY (key);


--
-- Name: card_event_banners card_event_banners_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.card_event_banners
    ADD CONSTRAINT card_event_banners_pkey PRIMARY KEY (id);


--
-- Name: card_level_art card_level_art_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.card_level_art
    ADD CONSTRAINT card_level_art_pkey PRIMARY KEY (id);


--
-- Name: card_sobre_tiers card_sobre_tiers_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.card_sobre_tiers
    ADD CONSTRAINT card_sobre_tiers_pkey PRIMARY KEY (id);


--
-- Name: cards cards_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.cards
    ADD CONSTRAINT cards_pkey PRIMARY KEY (id);


--
-- Name: channel_bot_entries channel_bot_entries_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.channel_bot_entries
    ADD CONSTRAINT channel_bot_entries_pkey PRIMARY KEY (id);


--
-- Name: channel_emote_reports channel_emote_reports_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.channel_emote_reports
    ADD CONSTRAINT channel_emote_reports_pkey PRIMARY KEY (id);


--
-- Name: channel_emote_settings channel_emote_settings_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.channel_emote_settings
    ADD CONSTRAINT channel_emote_settings_pkey PRIMARY KEY (id);


--
-- Name: channel_emote_uploaders channel_emote_uploaders_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.channel_emote_uploaders
    ADD CONSTRAINT channel_emote_uploaders_pkey PRIMARY KEY (id);


--
-- Name: channel_emotes channel_emotes_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.channel_emotes
    ADD CONSTRAINT channel_emotes_pkey PRIMARY KEY (id);


--
-- Name: channel_followers channel_followers_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.channel_followers
    ADD CONSTRAINT channel_followers_pkey PRIMARY KEY (id);


--
-- Name: channels channels_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.channels
    ADD CONSTRAINT channels_pkey PRIMARY KEY (id);


--
-- Name: chat_overlay_configs chat_overlay_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.chat_overlay_configs
    ADD CONSTRAINT chat_overlay_configs_pkey PRIMARY KEY (id);


--
-- Name: clip_command_blocks clip_command_blocks_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.clip_command_blocks
    ADD CONSTRAINT clip_command_blocks_pkey PRIMARY KEY (id);


--
-- Name: clip_command_configs clip_command_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.clip_command_configs
    ADD CONSTRAINT clip_command_configs_pkey PRIMARY KEY (id);


--
-- Name: clip_command_history clip_command_history_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.clip_command_history
    ADD CONSTRAINT clip_command_history_pkey PRIMARY KEY (id);


--
-- Name: coin_discount_codes coin_discount_codes_code_key; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_discount_codes
    ADD CONSTRAINT coin_discount_codes_code_key UNIQUE (code);


--
-- Name: coin_discount_codes coin_discount_codes_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_discount_codes
    ADD CONSTRAINT coin_discount_codes_pkey PRIMARY KEY (id);


--
-- Name: coin_discount_uses coin_discount_uses_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_discount_uses
    ADD CONSTRAINT coin_discount_uses_pkey PRIMARY KEY (id);


--
-- Name: coin_flags coin_flags_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_flags
    ADD CONSTRAINT coin_flags_pkey PRIMARY KEY (id);


--
-- Name: coin_packages coin_packages_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_packages
    ADD CONSTRAINT coin_packages_pkey PRIMARY KEY (id);


--
-- Name: coin_pending_orders coin_pending_orders_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_pending_orders
    ADD CONSTRAINT coin_pending_orders_pkey PRIMARY KEY (id);


--
-- Name: coin_purchases coin_purchases_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_purchases
    ADD CONSTRAINT coin_purchases_pkey PRIMARY KEY (id);


--
-- Name: coin_referrals coin_referrals_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_referrals
    ADD CONSTRAINT coin_referrals_pkey PRIMARY KEY (id);


--
-- Name: coin_settings coin_settings_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_settings
    ADD CONSTRAINT coin_settings_pkey PRIMARY KEY (id);


--
-- Name: coin_transactions coin_transactions_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_transactions
    ADD CONSTRAINT coin_transactions_pkey PRIMARY KEY (id);


--
-- Name: coin_transfers coin_transfers_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_transfers
    ADD CONSTRAINT coin_transfers_pkey PRIMARY KEY (id);


--
-- Name: credential_access_log credential_access_log_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.credential_access_log
    ADD CONSTRAINT credential_access_log_pkey PRIMARY KEY (id);


--
-- Name: credit_packages credit_packages_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.credit_packages
    ADD CONSTRAINT credit_packages_pkey PRIMARY KEY (id);


--
-- Name: credit_purchases credit_purchases_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.credit_purchases
    ADD CONSTRAINT credit_purchases_pkey PRIMARY KEY (id);


--
-- Name: credit_rates credit_rates_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.credit_rates
    ADD CONSTRAINT credit_rates_pkey PRIMARY KEY (engine);


--
-- Name: decatron_ai_channel_config decatron_ai_channel_config_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.decatron_ai_channel_config
    ADD CONSTRAINT decatron_ai_channel_config_pkey PRIMARY KEY (id);


--
-- Name: decatron_ai_channel_permissions decatron_ai_channel_permissions_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.decatron_ai_channel_permissions
    ADD CONSTRAINT decatron_ai_channel_permissions_pkey PRIMARY KEY (id);


--
-- Name: decatron_ai_global_config decatron_ai_global_config_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.decatron_ai_global_config
    ADD CONSTRAINT decatron_ai_global_config_pkey PRIMARY KEY (id);


--
-- Name: decatron_ai_usage decatron_ai_usage_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.decatron_ai_usage
    ADD CONSTRAINT decatron_ai_usage_pkey PRIMARY KEY (id);


--
-- Name: decatron_chat_config decatron_chat_config_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.decatron_chat_config
    ADD CONSTRAINT decatron_chat_config_pkey PRIMARY KEY (id);


--
-- Name: decatron_chat_conversations decatron_chat_conversations_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.decatron_chat_conversations
    ADD CONSTRAINT decatron_chat_conversations_pkey PRIMARY KEY (id);


--
-- Name: decatron_chat_messages decatron_chat_messages_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.decatron_chat_messages
    ADD CONSTRAINT decatron_chat_messages_pkey PRIMARY KEY (id);


--
-- Name: decatron_chat_permissions decatron_chat_permissions_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.decatron_chat_permissions
    ADD CONSTRAINT decatron_chat_permissions_pkey PRIMARY KEY (id);


--
-- Name: design_versions design_versions_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.design_versions
    ADD CONSTRAINT design_versions_pkey PRIMARY KEY (id);


--
-- Name: discord_alert_messages discord_alert_messages_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_alert_messages
    ADD CONSTRAINT discord_alert_messages_pkey PRIMARY KEY (id);


--
-- Name: discord_guild_configs discord_guild_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_guild_configs
    ADD CONSTRAINT discord_guild_configs_pkey PRIMARY KEY (id);


--
-- Name: discord_live_alerts discord_live_alerts_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_live_alerts
    ADD CONSTRAINT discord_live_alerts_pkey PRIMARY KEY (id);


--
-- Name: discord_template_bindings discord_template_bindings_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_template_bindings
    ADD CONSTRAINT discord_template_bindings_pkey PRIMARY KEY (id);


--
-- Name: discord_welcome_configs discord_welcome_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_welcome_configs
    ADD CONSTRAINT discord_welcome_configs_pkey PRIMARY KEY (id);


--
-- Name: discount_codes discount_codes_code_key; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discount_codes
    ADD CONSTRAINT discount_codes_code_key UNIQUE (code);


--
-- Name: discount_codes discount_codes_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discount_codes
    ADD CONSTRAINT discount_codes_pkey PRIMARY KEY (id);


--
-- Name: email_campaigns email_campaigns_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.email_campaigns
    ADD CONSTRAINT email_campaigns_pkey PRIMARY KEY (id);


--
-- Name: email_logs email_logs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.email_logs
    ADD CONSTRAINT email_logs_pkey PRIMARY KEY (id);


--
-- Name: email_templates email_templates_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.email_templates
    ADD CONSTRAINT email_templates_pkey PRIMARY KEY (id);


--
-- Name: entitlement_events entitlement_events_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.entitlement_events
    ADD CONSTRAINT entitlement_events_pkey PRIMARY KEY (id);


--
-- Name: event_alerts_configs event_alerts_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.event_alerts_configs
    ADD CONSTRAINT event_alerts_configs_pkey PRIMARY KEY (id);


--
-- Name: finance_settings finance_settings_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.finance_settings
    ADD CONSTRAINT finance_settings_pkey PRIMARY KEY (id);


--
-- Name: fixed_costs fixed_costs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.fixed_costs
    ADD CONSTRAINT fixed_costs_pkey PRIMARY KEY (id);


--
-- Name: follow_alert_configs follow_alert_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.follow_alert_configs
    ADD CONSTRAINT follow_alert_configs_pkey PRIMARY KEY (id);


--
-- Name: follow_alert_history follow_alert_history_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.follow_alert_history
    ADD CONSTRAINT follow_alert_history_pkey PRIMARY KEY (id);


--
-- Name: follower_history follower_history_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.follower_history
    ADD CONSTRAINT follower_history_pkey PRIMARY KEY (id);


--
-- Name: follower_sync_status follower_sync_status_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.follower_sync_status
    ADD CONSTRAINT follower_sync_status_pkey PRIMARY KEY (id);


--
-- Name: fortnite_settings fortnite_settings_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.fortnite_settings
    ADD CONSTRAINT fortnite_settings_pkey PRIMARY KEY (id);


--
-- Name: fortnite_sprites fortnite_sprites_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.fortnite_sprites
    ADD CONSTRAINT fortnite_sprites_pkey PRIMARY KEY (id);


--
-- Name: fortnite_sprites fortnite_sprites_sprite_key_key; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.fortnite_sprites
    ADD CONSTRAINT fortnite_sprites_sprite_key_key UNIQUE (sprite_key);


--
-- Name: gacha_achievements gacha_achievements_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_achievements
    ADD CONSTRAINT gacha_achievements_pkey PRIMARY KEY (id);


--
-- Name: gacha_banners gacha_banners_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_banners
    ADD CONSTRAINT gacha_banners_pkey PRIMARY KEY (id);


--
-- Name: gacha_command_aliases gacha_command_aliases_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_command_aliases
    ADD CONSTRAINT gacha_command_aliases_pkey PRIMARY KEY (id);


--
-- Name: gacha_command_configs gacha_command_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_command_configs
    ADD CONSTRAINT gacha_command_configs_pkey PRIMARY KEY (id);


--
-- Name: gacha_integration_configs gacha_integration_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_integration_configs
    ADD CONSTRAINT gacha_integration_configs_pkey PRIMARY KEY (id);


--
-- Name: gacha_inventory gacha_inventory_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_inventory
    ADD CONSTRAINT gacha_inventory_pkey PRIMARY KEY (id);


--
-- Name: gacha_item_restrictions gacha_item_restrictions_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_item_restrictions
    ADD CONSTRAINT gacha_item_restrictions_pkey PRIMARY KEY (id);


--
-- Name: gacha_items gacha_items_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_items
    ADD CONSTRAINT gacha_items_pkey PRIMARY KEY (id);


--
-- Name: gacha_overlay_configs gacha_overlay_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_overlay_configs
    ADD CONSTRAINT gacha_overlay_configs_pkey PRIMARY KEY (id);


--
-- Name: gacha_participants gacha_participants_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_participants
    ADD CONSTRAINT gacha_participants_pkey PRIMARY KEY (id);


--
-- Name: gacha_preferences gacha_preferences_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_preferences
    ADD CONSTRAINT gacha_preferences_pkey PRIMARY KEY (id);


--
-- Name: gacha_pull_logs gacha_pull_logs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_pull_logs
    ADD CONSTRAINT gacha_pull_logs_pkey PRIMARY KEY (id);


--
-- Name: gacha_rarity_configs gacha_rarity_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_rarity_configs
    ADD CONSTRAINT gacha_rarity_configs_pkey PRIMARY KEY (id);


--
-- Name: gacha_rarity_restrictions gacha_rarity_restrictions_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_rarity_restrictions
    ADD CONSTRAINT gacha_rarity_restrictions_pkey PRIMARY KEY (id);


--
-- Name: gacha_showcases gacha_showcases_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_showcases
    ADD CONSTRAINT gacha_showcases_pkey PRIMARY KEY (id);


--
-- Name: gacha_sound_configs gacha_sound_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_sound_configs
    ADD CONSTRAINT gacha_sound_configs_pkey PRIMARY KEY (id);


--
-- Name: gacha_user_achievements gacha_user_achievements_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_user_achievements
    ADD CONSTRAINT gacha_user_achievements_pkey PRIMARY KEY (id);


--
-- Name: gacha_viewer_settings gacha_viewer_settings_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_viewer_settings
    ADD CONSTRAINT gacha_viewer_settings_pkey PRIMARY KEY (id);


--
-- Name: gacha_wishlists gacha_wishlists_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_wishlists
    ADD CONSTRAINT gacha_wishlists_pkey PRIMARY KEY (id);


--
-- Name: game_category_mappings game_category_mappings_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_category_mappings
    ADD CONSTRAINT game_category_mappings_pkey PRIMARY KEY (id);


--
-- Name: game_category_mappings game_category_mappings_platform_category_id_key; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_category_mappings
    ADD CONSTRAINT game_category_mappings_platform_category_id_key UNIQUE (platform, category_id);


--
-- Name: game_data_cache game_data_cache_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_data_cache
    ADD CONSTRAINT game_data_cache_pkey PRIMARY KEY (id);


--
-- Name: game_data_cache game_data_cache_provider_external_id_kind_key; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_data_cache
    ADD CONSTRAINT game_data_cache_provider_external_id_kind_key UNIQUE (provider, external_id, kind);


--
-- Name: game_overlay_configs game_overlay_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_overlay_configs
    ADD CONSTRAINT game_overlay_configs_pkey PRIMARY KEY (id);


--
-- Name: game_overlay_promo_settings game_overlay_promo_settings_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_overlay_promo_settings
    ADD CONSTRAINT game_overlay_promo_settings_pkey PRIMARY KEY (id);


--
-- Name: game_overlay_promos game_overlay_promos_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_overlay_promos
    ADD CONSTRAINT game_overlay_promos_pkey PRIMARY KEY (id);


--
-- Name: game_session_snapshots game_session_snapshots_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_session_snapshots
    ADD CONSTRAINT game_session_snapshots_pkey PRIMARY KEY (id);


--
-- Name: gift_tree_blocks gift_tree_blocks_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gift_tree_blocks
    ADD CONSTRAINT gift_tree_blocks_pkey PRIMARY KEY (id);


--
-- Name: gift_tree_chat_sent gift_tree_chat_sent_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gift_tree_chat_sent
    ADD CONSTRAINT gift_tree_chat_sent_pkey PRIMARY KEY (id);


--
-- Name: gift_tree_events gift_tree_events_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gift_tree_events
    ADD CONSTRAINT gift_tree_events_pkey PRIMARY KEY (id);


--
-- Name: gift_tree_gifts gift_tree_gifts_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gift_tree_gifts
    ADD CONSTRAINT gift_tree_gifts_pkey PRIMARY KEY (id);


--
-- Name: gift_tree_goals gift_tree_goals_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gift_tree_goals
    ADD CONSTRAINT gift_tree_goals_pkey PRIMARY KEY (id);


--
-- Name: gift_tree_reports gift_tree_reports_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gift_tree_reports
    ADD CONSTRAINT gift_tree_reports_pkey PRIMARY KEY (id);


--
-- Name: giveaway_blacklist giveaway_blacklist_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.giveaway_blacklist
    ADD CONSTRAINT giveaway_blacklist_pkey PRIMARY KEY (id);


--
-- Name: giveaway_configs giveaway_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.giveaway_configs
    ADD CONSTRAINT giveaway_configs_pkey PRIMARY KEY (id);


--
-- Name: giveaway_participants giveaway_participants_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.giveaway_participants
    ADD CONSTRAINT giveaway_participants_pkey PRIMARY KEY (id);


--
-- Name: giveaway_sessions giveaway_sessions_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.giveaway_sessions
    ADD CONSTRAINT giveaway_sessions_pkey PRIMARY KEY (id);


--
-- Name: giveaway_winner_cooldowns giveaway_winner_cooldowns_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.giveaway_winner_cooldowns
    ADD CONSTRAINT giveaway_winner_cooldowns_pkey PRIMARY KEY (id);


--
-- Name: giveaway_winners giveaway_winners_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.giveaway_winners
    ADD CONSTRAINT giveaway_winners_pkey PRIMARY KEY (id);


--
-- Name: global_emote_log global_emote_log_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.global_emote_log
    ADD CONSTRAINT global_emote_log_pkey PRIMARY KEY (id);


--
-- Name: global_emote_managers global_emote_managers_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.global_emote_managers
    ADD CONSTRAINT global_emote_managers_pkey PRIMARY KEY (id);


--
-- Name: global_emote_requests global_emote_requests_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.global_emote_requests
    ADD CONSTRAINT global_emote_requests_pkey PRIMARY KEY (id);


--
-- Name: global_emotes global_emotes_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.global_emotes
    ADD CONSTRAINT global_emotes_pkey PRIMARY KEY (id);


--
-- Name: integration_request_votes integration_request_votes_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.integration_request_votes
    ADD CONSTRAINT integration_request_votes_pkey PRIMARY KEY (request_id, user_id);


--
-- Name: integration_requests integration_requests_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.integration_requests
    ADD CONSTRAINT integration_requests_pkey PRIMARY KEY (id);


--
-- Name: invoicing_settings invoicing_settings_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.invoicing_settings
    ADD CONSTRAINT invoicing_settings_pkey PRIMARY KEY (id);


--
-- Name: kick_category_cache kick_category_cache_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.kick_category_cache
    ADD CONSTRAINT kick_category_cache_pkey PRIMARY KEY (category_id);


--
-- Name: linked_game_accounts linked_game_accounts_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.linked_game_accounts
    ADD CONSTRAINT linked_game_accounts_pkey PRIMARY KEY (id);


--
-- Name: live_overlay_configs live_overlay_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.live_overlay_configs
    ADD CONSTRAINT live_overlay_configs_pkey PRIMARY KEY (id);


--
-- Name: live_translation_access live_translation_access_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.live_translation_access
    ADD CONSTRAINT live_translation_access_pkey PRIMARY KEY (id);


--
-- Name: desktop_devices live_translation_devices_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.desktop_devices
    ADD CONSTRAINT live_translation_devices_pkey PRIMARY KEY (id);


--
-- Name: desktop_devices live_translation_devices_token_hash_key; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.desktop_devices
    ADD CONSTRAINT live_translation_devices_token_hash_key UNIQUE (token_hash);


--
-- Name: live_translation_sessions live_translation_sessions_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.live_translation_sessions
    ADD CONSTRAINT live_translation_sessions_pkey PRIMARY KEY (id);


--
-- Name: live_translation_settings live_translation_settings_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.live_translation_settings
    ADD CONSTRAINT live_translation_settings_pkey PRIMARY KEY (id);


--
-- Name: lol_coach_settings lol_coach_settings_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.lol_coach_settings
    ADD CONSTRAINT lol_coach_settings_pkey PRIMARY KEY (id);


--
-- Name: lol_prediction_bets lol_prediction_bets_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.lol_prediction_bets
    ADD CONSTRAINT lol_prediction_bets_pkey PRIMARY KEY (id);


--
-- Name: lol_prediction_points lol_prediction_points_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.lol_prediction_points
    ADD CONSTRAINT lol_prediction_points_pkey PRIMARY KEY (id);


--
-- Name: lol_predictions lol_predictions_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.lol_predictions
    ADD CONSTRAINT lol_predictions_pkey PRIMARY KEY (id);


--
-- Name: mercadopago_connections mercadopago_connections_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.mercadopago_connections
    ADD CONSTRAINT mercadopago_connections_pkey PRIMARY KEY (id);


--
-- Name: mercadopago_payments mercadopago_payments_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.mercadopago_payments
    ADD CONSTRAINT mercadopago_payments_pkey PRIMARY KEY (id);


--
-- Name: mercadopago_test_channels mercadopago_test_channels_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.mercadopago_test_channels
    ADD CONSTRAINT mercadopago_test_channels_pkey PRIMARY KEY (id);


--
-- Name: moderation_command_configs moderation_command_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.moderation_command_configs
    ADD CONSTRAINT moderation_command_configs_pkey PRIMARY KEY (id);


--
-- Name: moderation_configs moderation_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.moderation_configs
    ADD CONSTRAINT moderation_configs_pkey PRIMARY KEY (id);


--
-- Name: moderation_filters moderation_filters_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.moderation_filters
    ADD CONSTRAINT moderation_filters_pkey PRIMARY KEY (id);


--
-- Name: moderation_logs moderation_logs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.moderation_logs
    ADD CONSTRAINT moderation_logs_pkey PRIMARY KEY (id);


--
-- Name: moderation_panic moderation_panic_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.moderation_panic
    ADD CONSTRAINT moderation_panic_pkey PRIMARY KEY (tenant_id, channel_name);


--
-- Name: multiview_layouts multiview_layouts_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.multiview_layouts
    ADD CONSTRAINT multiview_layouts_pkey PRIMARY KEY (id);


--
-- Name: now_playing_configs now_playing_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.now_playing_configs
    ADD CONSTRAINT now_playing_configs_pkey PRIMARY KEY (id);


--
-- Name: oauth_access_tokens oauth_access_tokens_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.oauth_access_tokens
    ADD CONSTRAINT oauth_access_tokens_pkey PRIMARY KEY (id);


--
-- Name: oauth_access_tokens oauth_access_tokens_token_key; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.oauth_access_tokens
    ADD CONSTRAINT oauth_access_tokens_token_key UNIQUE (token);


--
-- Name: oauth_applications oauth_applications_client_id_key; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.oauth_applications
    ADD CONSTRAINT oauth_applications_client_id_key UNIQUE (client_id);


--
-- Name: oauth_applications oauth_applications_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.oauth_applications
    ADD CONSTRAINT oauth_applications_pkey PRIMARY KEY (id);


--
-- Name: oauth_authorization_codes oauth_authorization_codes_code_key; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.oauth_authorization_codes
    ADD CONSTRAINT oauth_authorization_codes_code_key UNIQUE (code);


--
-- Name: oauth_authorization_codes oauth_authorization_codes_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.oauth_authorization_codes
    ADD CONSTRAINT oauth_authorization_codes_pkey PRIMARY KEY (id);


--
-- Name: oauth_refresh_tokens oauth_refresh_tokens_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.oauth_refresh_tokens
    ADD CONSTRAINT oauth_refresh_tokens_pkey PRIMARY KEY (id);


--
-- Name: oauth_refresh_tokens oauth_refresh_tokens_token_key; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.oauth_refresh_tokens
    ADD CONSTRAINT oauth_refresh_tokens_token_key UNIQUE (token);


--
-- Name: personal_page_click_stats personal_page_click_stats_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.personal_page_click_stats
    ADD CONSTRAINT personal_page_click_stats_pkey PRIMARY KEY (page_id, day, target);


--
-- Name: personal_page_daily_stats personal_page_daily_stats_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.personal_page_daily_stats
    ADD CONSTRAINT personal_page_daily_stats_pkey PRIMARY KEY (page_id, day);


--
-- Name: personal_page_domains personal_page_domains_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.personal_page_domains
    ADD CONSTRAINT personal_page_domains_pkey PRIMARY KEY (domain);


--
-- Name: personal_page_handle_appeals personal_page_handle_appeals_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.personal_page_handle_appeals
    ADD CONSTRAINT personal_page_handle_appeals_pkey PRIMARY KEY (id);


--
-- Name: personal_page_handle_history personal_page_handle_history_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.personal_page_handle_history
    ADD CONSTRAINT personal_page_handle_history_pkey PRIMARY KEY (id);


--
-- Name: personal_page_reports personal_page_reports_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.personal_page_reports
    ADD CONSTRAINT personal_page_reports_pkey PRIMARY KEY (id);


--
-- Name: personal_page_reserved_handles personal_page_reserved_handles_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.personal_page_reserved_handles
    ADD CONSTRAINT personal_page_reserved_handles_pkey PRIMARY KEY (handle);


--
-- Name: personal_pages personal_pages_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.personal_pages
    ADD CONSTRAINT personal_pages_pkey PRIMARY KEY (id);


--
-- Name: pet_configs pet_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.pet_configs
    ADD CONSTRAINT pet_configs_pkey PRIMARY KEY (id);


--
-- Name: pet_seen_chatters pet_seen_chatters_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.pet_seen_chatters
    ADD CONSTRAINT pet_seen_chatters_pkey PRIMARY KEY (tenant_id, channel_user_id, chatter_login);


--
-- Name: plan_entitlements plan_entitlements_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.plan_entitlements
    ADD CONSTRAINT plan_entitlements_pkey PRIMARY KEY (plan_id, capability_key);


--
-- Name: plan_prices plan_prices_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.plan_prices
    ADD CONSTRAINT plan_prices_pkey PRIMARY KEY (plan_id, period_months);


--
-- Name: plans plans_key_key; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.plans
    ADD CONSTRAINT plans_key_key UNIQUE (key);


--
-- Name: plans plans_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.plans
    ADD CONSTRAINT plans_pkey PRIMARY KEY (id);


--
-- Name: platform_approved_emails platform_approved_emails_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.platform_approved_emails
    ADD CONSTRAINT platform_approved_emails_pkey PRIMARY KEY (email);


--
-- Name: platform_billing_emails platform_billing_emails_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.platform_billing_emails
    ADD CONSTRAINT platform_billing_emails_pkey PRIMARY KEY (id);


--
-- Name: platform_mail_settings platform_mail_settings_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.platform_mail_settings
    ADD CONSTRAINT platform_mail_settings_pkey PRIMARY KEY (id);


--
-- Name: platform_signups platform_signups_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.platform_signups
    ADD CONSTRAINT platform_signups_pkey PRIMARY KEY (id);


--
-- Name: platform_waitlist_emails platform_waitlist_emails_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.platform_waitlist_emails
    ADD CONSTRAINT platform_waitlist_emails_pkey PRIMARY KEY (id);


--
-- Name: platform_waitlist platform_waitlist_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.platform_waitlist
    ADD CONSTRAINT platform_waitlist_pkey PRIMARY KEY (id);


--
-- Name: platform_webhook_events platform_webhook_events_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.platform_webhook_events
    ADD CONSTRAINT platform_webhook_events_pkey PRIMARY KEY (id);


--
-- Name: player_card_instances player_card_instances_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.player_card_instances
    ADD CONSTRAINT player_card_instances_pkey PRIMARY KEY (id);


--
-- Name: player_pack_inventory player_pack_inventory_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.player_pack_inventory
    ADD CONSTRAINT player_pack_inventory_pkey PRIMARY KEY (id);


--
-- Name: player_pity_counter player_pity_counter_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.player_pity_counter
    ADD CONSTRAINT player_pity_counter_pkey PRIMARY KEY (owner_account_id);


--
-- Name: player_queue_channels player_queue_channels_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.player_queue_channels
    ADD CONSTRAINT player_queue_channels_pkey PRIMARY KEY (id);


--
-- Name: player_queue_designs player_queue_designs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.player_queue_designs
    ADD CONSTRAINT player_queue_designs_pkey PRIMARY KEY (id);


--
-- Name: player_queue_entries player_queue_entries_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.player_queue_entries
    ADD CONSTRAINT player_queue_entries_pkey PRIMARY KEY (id);


--
-- Name: player_queue_modes player_queue_modes_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.player_queue_modes
    ADD CONSTRAINT player_queue_modes_pkey PRIMARY KEY (id);


--
-- Name: player_queue_plays player_queue_plays_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.player_queue_plays
    ADD CONSTRAINT player_queue_plays_pkey PRIMARY KEY (id);


--
-- Name: player_queue_profiles player_queue_profiles_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.player_queue_profiles
    ADD CONSTRAINT player_queue_profiles_pkey PRIMARY KEY (id);


--
-- Name: promo_channel_settings promo_channel_settings_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_channel_settings
    ADD CONSTRAINT promo_channel_settings_pkey PRIMARY KEY (id);


--
-- Name: promo_channel_settings promo_channel_settings_user_id_key; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_channel_settings
    ADD CONSTRAINT promo_channel_settings_user_id_key UNIQUE (user_id);


--
-- Name: promo_own_card_counts promo_own_card_counts_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_own_card_counts
    ADD CONSTRAINT promo_own_card_counts_pkey PRIMARY KEY (id);


--
-- Name: promo_own_card_counts promo_own_card_counts_user_id_card_id_day_key; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_own_card_counts
    ADD CONSTRAINT promo_own_card_counts_user_id_card_id_day_key UNIQUE (user_id, card_id, day);


--
-- Name: promo_own_cards promo_own_cards_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_own_cards
    ADD CONSTRAINT promo_own_cards_pkey PRIMARY KEY (id);


--
-- Name: promo_own_templates promo_own_templates_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_own_templates
    ADD CONSTRAINT promo_own_templates_pkey PRIMARY KEY (id);


--
-- Name: promo_piece_daily promo_piece_daily_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_piece_daily
    ADD CONSTRAINT promo_piece_daily_pkey PRIMARY KEY (piece_id, day);


--
-- Name: promo_piece_overrides promo_piece_overrides_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_piece_overrides
    ADD CONSTRAINT promo_piece_overrides_pkey PRIMARY KEY (id);


--
-- Name: promo_piece_overrides promo_piece_overrides_user_id_piece_id_key; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_piece_overrides
    ADD CONSTRAINT promo_piece_overrides_user_id_piece_id_key UNIQUE (user_id, piece_id);


--
-- Name: promo_pieces promo_pieces_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_pieces
    ADD CONSTRAINT promo_pieces_pkey PRIMARY KEY (id);


--
-- Name: promo_settings promo_settings_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_settings
    ADD CONSTRAINT promo_settings_pkey PRIMARY KEY (id);


--
-- Name: promo_template_overrides promo_template_overrides_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_template_overrides
    ADD CONSTRAINT promo_template_overrides_pkey PRIMARY KEY (id);


--
-- Name: promo_template_overrides promo_template_overrides_user_id_template_id_key; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_template_overrides
    ADD CONSTRAINT promo_template_overrides_user_id_template_id_key UNIQUE (user_id, template_id);


--
-- Name: promo_templates promo_templates_key_key; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_templates
    ADD CONSTRAINT promo_templates_key_key UNIQUE (key);


--
-- Name: promo_templates promo_templates_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_templates
    ADD CONSTRAINT promo_templates_pkey PRIMARY KEY (id);


--
-- Name: promo_view_counts promo_view_counts_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_view_counts
    ADD CONSTRAINT promo_view_counts_pkey PRIMARY KEY (id);


--
-- Name: promo_view_counts promo_view_counts_user_id_piece_id_day_key; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_view_counts
    ADD CONSTRAINT promo_view_counts_user_id_piece_id_day_key UNIQUE (user_id, piece_id, day);


--
-- Name: promo_zone_overrides promo_zone_overrides_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_zone_overrides
    ADD CONSTRAINT promo_zone_overrides_pkey PRIMARY KEY (id);


--
-- Name: promo_zone_overrides promo_zone_overrides_user_id_zone_key_key; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_zone_overrides
    ADD CONSTRAINT promo_zone_overrides_user_id_zone_key_key UNIQUE (user_id, zone_key);


--
-- Name: promo_zones promo_zones_key_key; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_zones
    ADD CONSTRAINT promo_zones_key_key UNIQUE (key);


--
-- Name: promo_zones promo_zones_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_zones
    ADD CONSTRAINT promo_zones_pkey PRIMARY KEY (id);


--
-- Name: public_command_overrides public_command_overrides_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.public_command_overrides
    ADD CONSTRAINT public_command_overrides_pkey PRIMARY KEY (id);


--
-- Name: raffle_participants raffle_participants_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.raffle_participants
    ADD CONSTRAINT raffle_participants_pkey PRIMARY KEY (id);


--
-- Name: raffle_winners raffle_winners_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.raffle_winners
    ADD CONSTRAINT raffle_winners_pkey PRIMARY KEY (id);


--
-- Name: raffles raffles_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.raffles
    ADD CONSTRAINT raffles_pkey PRIMARY KEY (id);


--
-- Name: rank_card_configs rank_card_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.rank_card_configs
    ADD CONSTRAINT rank_card_configs_pkey PRIMARY KEY (id);


--
-- Name: rank_card_level_configs rank_card_level_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.rank_card_level_configs
    ADD CONSTRAINT rank_card_level_configs_pkey PRIMARY KEY (id);


--
-- Name: ruleta_command_configs ruleta_command_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.ruleta_command_configs
    ADD CONSTRAINT ruleta_command_configs_pkey PRIMARY KEY (id);


--
-- Name: ruleta_mod_restores ruleta_mod_restores_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.ruleta_mod_restores
    ADD CONSTRAINT ruleta_mod_restores_pkey PRIMARY KEY (id);


--
-- Name: song_request_bans song_request_bans_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_bans
    ADD CONSTRAINT song_request_bans_pkey PRIMARY KEY (id);


--
-- Name: song_request_configs song_request_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_configs
    ADD CONSTRAINT song_request_configs_pkey PRIMARY KEY (id);


--
-- Name: song_request_playlist_items song_request_fallback_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_playlist_items
    ADD CONSTRAINT song_request_fallback_pkey PRIMARY KEY (id);


--
-- Name: song_request_history song_request_history_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_history
    ADD CONSTRAINT song_request_history_pkey PRIMARY KEY (id);


--
-- Name: song_request_listen_daily song_request_listen_daily_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_listen_daily
    ADD CONSTRAINT song_request_listen_daily_pkey PRIMARY KEY (playlist_id, day);


--
-- Name: song_request_listen_tracks song_request_listen_tracks_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_listen_tracks
    ADD CONSTRAINT song_request_listen_tracks_pkey PRIMARY KEY (playlist_id, track_id, day);


--
-- Name: song_request_listen_unplayable song_request_listen_unplayable_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_listen_unplayable
    ADD CONSTRAINT song_request_listen_unplayable_pkey PRIMARY KEY (playlist_id, track_id);


--
-- Name: song_request_listen_visitors song_request_listen_visitors_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_listen_visitors
    ADD CONSTRAINT song_request_listen_visitors_pkey PRIMARY KEY (playlist_id, day, visitor_id);


--
-- Name: song_request_pending song_request_pending_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_pending
    ADD CONSTRAINT song_request_pending_pkey PRIMARY KEY (id);


--
-- Name: song_request_playlist_votes song_request_playlist_votes_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_playlist_votes
    ADD CONSTRAINT song_request_playlist_votes_pkey PRIMARY KEY (id);


--
-- Name: song_request_playlists song_request_playlists_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_playlists
    ADD CONSTRAINT song_request_playlists_pkey PRIMARY KEY (id);


--
-- Name: song_request_queue song_request_queue_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_queue
    ADD CONSTRAINT song_request_queue_pkey PRIMARY KEY (id);


--
-- Name: song_request_tracks song_request_tracks_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_tracks
    ADD CONSTRAINT song_request_tracks_pkey PRIMARY KEY (id);


--
-- Name: song_request_trusted song_request_trusted_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_trusted
    ADD CONSTRAINT song_request_trusted_pkey PRIMARY KEY (id);


--
-- Name: sound_alert_configs sound_alert_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_alert_configs
    ADD CONSTRAINT sound_alert_configs_pkey PRIMARY KEY (id);


--
-- Name: sound_alert_files sound_alert_files_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_alert_files
    ADD CONSTRAINT sound_alert_files_pkey PRIMARY KEY (id);


--
-- Name: sound_alert_history sound_alert_history_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_alert_history
    ADD CONSTRAINT sound_alert_history_pkey PRIMARY KEY (id);


--
-- Name: sound_alert_reward_files sound_alert_reward_files_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_alert_reward_files
    ADD CONSTRAINT sound_alert_reward_files_pkey PRIMARY KEY (id);


--
-- Name: sound_board_bits_transactions sound_board_bits_transactions_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_bits_transactions
    ADD CONSTRAINT sound_board_bits_transactions_pkey PRIMARY KEY (id);


--
-- Name: sound_board_button_effects sound_board_button_effects_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_button_effects
    ADD CONSTRAINT sound_board_button_effects_pkey PRIMARY KEY (id);


--
-- Name: sound_board_button_media sound_board_button_media_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_button_media
    ADD CONSTRAINT sound_board_button_media_pkey PRIMARY KEY (id);


--
-- Name: sound_board_button_rewards sound_board_button_rewards_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_button_rewards
    ADD CONSTRAINT sound_board_button_rewards_pkey PRIMARY KEY (id);


--
-- Name: sound_board_buttons sound_board_buttons_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_buttons
    ADD CONSTRAINT sound_board_buttons_pkey PRIMARY KEY (id);


--
-- Name: sound_board_channels sound_board_channels_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_channels
    ADD CONSTRAINT sound_board_channels_pkey PRIMARY KEY (id);


--
-- Name: sound_board_plays sound_board_plays_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_plays
    ADD CONSTRAINT sound_board_plays_pkey PRIMARY KEY (id);


--
-- Name: sound_board_queue_events sound_board_queue_events_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_queue_events
    ADD CONSTRAINT sound_board_queue_events_pkey PRIMARY KEY (id);


--
-- Name: sound_board_redemptions sound_board_redemptions_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_redemptions
    ADD CONSTRAINT sound_board_redemptions_pkey PRIMARY KEY (id);


--
-- Name: sound_boards sound_boards_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_boards
    ADD CONSTRAINT sound_boards_pkey PRIMARY KEY (id);


--
-- Name: sound_library_favorites sound_library_favorites_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_library_favorites
    ADD CONSTRAINT sound_library_favorites_pkey PRIMARY KEY (id);


--
-- Name: sound_library_notices sound_library_notices_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_library_notices
    ADD CONSTRAINT sound_library_notices_pkey PRIMARY KEY (id);


--
-- Name: sound_library_reports sound_library_reports_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_library_reports
    ADD CONSTRAINT sound_library_reports_pkey PRIMARY KEY (id);


--
-- Name: sound_library_settings sound_library_settings_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_library_settings
    ADD CONSTRAINT sound_library_settings_pkey PRIMARY KEY (id);


--
-- Name: sound_library_sounds sound_library_sounds_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_library_sounds
    ADD CONSTRAINT sound_library_sounds_pkey PRIMARY KEY (id);


--
-- Name: sound_library_tags sound_library_tags_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_library_tags
    ADD CONSTRAINT sound_library_tags_pkey PRIMARY KEY (id);


--
-- Name: sound_library_terms_acceptances sound_library_terms_acceptances_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_library_terms_acceptances
    ADD CONSTRAINT sound_library_terms_acceptances_pkey PRIMARY KEY (id);


--
-- Name: speak_chat_config_history speak_chat_config_history_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.speak_chat_config_history
    ADD CONSTRAINT speak_chat_config_history_pkey PRIMARY KEY (id);


--
-- Name: speak_chat_configs speak_chat_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.speak_chat_configs
    ADD CONSTRAINT speak_chat_configs_pkey PRIMARY KEY (id);


--
-- Name: speak_chat_usage_log speak_chat_usage_log_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.speak_chat_usage_log
    ADD CONSTRAINT speak_chat_usage_log_pkey PRIMARY KEY (id);


--
-- Name: speak_chat_usage_backup speak_chat_usage_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.speak_chat_usage_backup
    ADD CONSTRAINT speak_chat_usage_pkey PRIMARY KEY (id);


--
-- Name: stream_chat_activities stream_chat_activities_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.stream_chat_activities
    ADD CONSTRAINT stream_chat_activities_pkey PRIMARY KEY (id);


--
-- Name: supporter_payments supporter_payments_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.supporter_payments
    ADD CONSTRAINT supporter_payments_pkey PRIMARY KEY (id);


--
-- Name: supporters_page_config supporters_page_config_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.supporters_page_config
    ADD CONSTRAINT supporters_page_config_pkey PRIMARY KEY (id);


--
-- Name: system_admins system_admins_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.system_admins
    ADD CONSTRAINT system_admins_pkey PRIMARY KEY (id);


--
-- Name: tcg_free_pack_claims tcg_free_pack_claims_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tcg_free_pack_claims
    ADD CONSTRAINT tcg_free_pack_claims_pkey PRIMARY KEY (owner_account_id, sobre_tier_id);


--
-- Name: tenant_addons tenant_addons_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_addons
    ADD CONSTRAINT tenant_addons_pkey PRIMARY KEY (id);


--
-- Name: tenant_autopay_attempts tenant_autopay_attempts_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_autopay_attempts
    ADD CONSTRAINT tenant_autopay_attempts_pkey PRIMARY KEY (tenant_id, cycle_ends, attempt);


--
-- Name: tenant_billing_profile tenant_billing_profile_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_billing_profile
    ADD CONSTRAINT tenant_billing_profile_pkey PRIMARY KEY (tenant_id);


--
-- Name: tenant_billing_reminders tenant_billing_reminders_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_billing_reminders
    ADD CONSTRAINT tenant_billing_reminders_pkey PRIMARY KEY (id);


--
-- Name: tenant_billing_reminders tenant_billing_reminders_tenant_id_ends_at_kind_key; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_billing_reminders
    ADD CONSTRAINT tenant_billing_reminders_tenant_id_ends_at_kind_key UNIQUE (tenant_id, ends_at, kind);


--
-- Name: tenant_buyer_mfa tenant_buyer_mfa_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_buyer_mfa
    ADD CONSTRAINT tenant_buyer_mfa_pkey PRIMARY KEY (tenant_id, user_id);


--
-- Name: tenant_buyer_recovery_codes tenant_buyer_recovery_codes_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_buyer_recovery_codes
    ADD CONSTRAINT tenant_buyer_recovery_codes_pkey PRIMARY KEY (id);


--
-- Name: tenant_credentials tenant_credentials_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_credentials
    ADD CONSTRAINT tenant_credentials_pkey PRIMARY KEY (id);


--
-- Name: tenant_credentials tenant_credentials_uq; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_credentials
    ADD CONSTRAINT tenant_credentials_uq UNIQUE (tenant_id, provider, kind);


--
-- Name: tenant_entitlement_overrides tenant_entitlement_overrides_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_entitlement_overrides
    ADD CONSTRAINT tenant_entitlement_overrides_pkey PRIMARY KEY (tenant_id, capability_key);


--
-- Name: tenant_invitations tenant_invitations_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_invitations
    ADD CONSTRAINT tenant_invitations_pkey PRIMARY KEY (id);


--
-- Name: tenant_keys tenant_keys_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_keys
    ADD CONSTRAINT tenant_keys_pkey PRIMARY KEY (tenant_id, version);


--
-- Name: tenant_members tenant_members_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_members
    ADD CONSTRAINT tenant_members_pkey PRIMARY KEY (tenant_id, user_id);


--
-- Name: tenant_payments tenant_payments_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_payments
    ADD CONSTRAINT tenant_payments_pkey PRIMARY KEY (id);


--
-- Name: tenant_provider_config tenant_provider_config_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_provider_config
    ADD CONSTRAINT tenant_provider_config_pkey PRIMARY KEY (tenant_id, provider);


--
-- Name: tenant_subscriptions tenant_subscriptions_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_subscriptions
    ADD CONSTRAINT tenant_subscriptions_pkey PRIMARY KEY (id);


--
-- Name: tenants tenants_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenants
    ADD CONSTRAINT tenants_pkey PRIMARY KEY (id);


--
-- Name: tenants tenants_slug_key; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenants
    ADD CONSTRAINT tenants_slug_key UNIQUE (slug);


--
-- Name: tier_features tier_features_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tier_features
    ADD CONSTRAINT tier_features_pkey PRIMARY KEY (id);


--
-- Name: tier_features tier_features_tier_feature_key_key; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tier_features
    ADD CONSTRAINT tier_features_tier_feature_key_key UNIQUE (tier, feature_key);


--
-- Name: tier_history tier_history_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tier_history
    ADD CONSTRAINT tier_history_pkey PRIMARY KEY (id);


--
-- Name: timer_configs timer_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_configs
    ADD CONSTRAINT timer_configs_pkey PRIMARY KEY (id);


--
-- Name: timer_event_cooldowns timer_event_cooldowns_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_event_cooldowns
    ADD CONSTRAINT timer_event_cooldowns_pkey PRIMARY KEY (id);


--
-- Name: timer_event_logs timer_event_logs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_event_logs
    ADD CONSTRAINT timer_event_logs_pkey PRIMARY KEY (id);


--
-- Name: timer_happyhour timer_happyhour_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_happyhour
    ADD CONSTRAINT timer_happyhour_pkey PRIMARY KEY (id);


--
-- Name: timer_manual_happyhour timer_manual_happyhour_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_manual_happyhour
    ADD CONSTRAINT timer_manual_happyhour_pkey PRIMARY KEY (id);


--
-- Name: timer_media_files timer_media_files_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_media_files
    ADD CONSTRAINT timer_media_files_pkey PRIMARY KEY (id);


--
-- Name: timer_schedules timer_schedules_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_schedules
    ADD CONSTRAINT timer_schedules_pkey PRIMARY KEY (id);


--
-- Name: timer_session_backups timer_session_backups_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_session_backups
    ADD CONSTRAINT timer_session_backups_pkey PRIMARY KEY (id);


--
-- Name: timer_sessions timer_sessions_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_sessions
    ADD CONSTRAINT timer_sessions_pkey PRIMARY KEY (id);


--
-- Name: timer_states timer_states_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_states
    ADD CONSTRAINT timer_states_pkey PRIMARY KEY (id);


--
-- Name: timer_templates timer_templates_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_templates
    ADD CONSTRAINT timer_templates_pkey PRIMARY KEY (id);


--
-- Name: timers timers_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timers
    ADD CONSTRAINT timers_pkey PRIMARY KEY (id);


--
-- Name: tips_configs tips_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tips_configs
    ADD CONSTRAINT tips_configs_pkey PRIMARY KEY (id);


--
-- Name: tips_history tips_history_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tips_history
    ADD CONSTRAINT tips_history_pkey PRIMARY KEY (id);


--
-- Name: title_game_sync_settings title_game_sync_settings_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.title_game_sync_settings
    ADD CONSTRAINT title_game_sync_settings_pkey PRIMARY KEY (tenant_id, user_id);


--
-- Name: tournament_blue_shell_rules tournament_blue_shell_rules_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_blue_shell_rules
    ADD CONSTRAINT tournament_blue_shell_rules_pkey PRIMARY KEY (id);


--
-- Name: tournament_call_applications tournament_call_applications_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_call_applications
    ADD CONSTRAINT tournament_call_applications_pkey PRIMARY KEY (id);


--
-- Name: tournament_call_contribution_events tournament_call_contribution_events_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_call_contribution_events
    ADD CONSTRAINT tournament_call_contribution_events_pkey PRIMARY KEY (id);


--
-- Name: tournament_call_contributions tournament_call_contributions_payment_id_key; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_call_contributions
    ADD CONSTRAINT tournament_call_contributions_payment_id_key UNIQUE (payment_id);


--
-- Name: tournament_call_contributions tournament_call_contributions_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_call_contributions
    ADD CONSTRAINT tournament_call_contributions_pkey PRIMARY KEY (id);


--
-- Name: tournament_call_contributions tournament_call_contributions_reference_key; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_call_contributions
    ADD CONSTRAINT tournament_call_contributions_reference_key UNIQUE (reference);


--
-- Name: tournament_call_donation_intents tournament_call_donation_intents_contribution_id_key; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_call_donation_intents
    ADD CONSTRAINT tournament_call_donation_intents_contribution_id_key UNIQUE (contribution_id);


--
-- Name: tournament_call_donation_intents tournament_call_donation_intents_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_call_donation_intents
    ADD CONSTRAINT tournament_call_donation_intents_pkey PRIMARY KEY (id);


--
-- Name: tournament_call_donation_intents tournament_call_donation_intents_receipt_hash_key; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_call_donation_intents
    ADD CONSTRAINT tournament_call_donation_intents_receipt_hash_key UNIQUE (receipt_hash);


--
-- Name: tournament_call_donation_intents tournament_call_donation_intents_reference_key; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_call_donation_intents
    ADD CONSTRAINT tournament_call_donation_intents_reference_key UNIQUE (reference);


--
-- Name: tournament_call_page tournament_call_page_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_call_page
    ADD CONSTRAINT tournament_call_page_pkey PRIMARY KEY (id);


--
-- Name: tournament_divisions tournament_divisions_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_divisions
    ADD CONSTRAINT tournament_divisions_pkey PRIMARY KEY (id);


--
-- Name: tournament_editions tournament_editions_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_editions
    ADD CONSTRAINT tournament_editions_pkey PRIMARY KEY (id);


--
-- Name: tournament_fortnite_configs tournament_fortnite_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_configs
    ADD CONSTRAINT tournament_fortnite_configs_pkey PRIMARY KEY (id);


--
-- Name: tournament_fortnite_files tournament_fortnite_files_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_files
    ADD CONSTRAINT tournament_fortnite_files_pkey PRIMARY KEY (id);


--
-- Name: tournament_fortnite_games tournament_fortnite_games_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_games
    ADD CONSTRAINT tournament_fortnite_games_pkey PRIMARY KEY (id);


--
-- Name: tournament_fortnite_group_teams tournament_fortnite_group_teams_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_group_teams
    ADD CONSTRAINT tournament_fortnite_group_teams_pkey PRIMARY KEY (id);


--
-- Name: tournament_fortnite_groups tournament_fortnite_groups_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_groups
    ADD CONSTRAINT tournament_fortnite_groups_pkey PRIMARY KEY (id);


--
-- Name: tournament_fortnite_reports tournament_fortnite_reports_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_reports
    ADD CONSTRAINT tournament_fortnite_reports_pkey PRIMARY KEY (id);


--
-- Name: tournament_fortnite_result_audit tournament_fortnite_result_audit_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_result_audit
    ADD CONSTRAINT tournament_fortnite_result_audit_pkey PRIMARY KEY (id);


--
-- Name: tournament_fortnite_results tournament_fortnite_results_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_results
    ADD CONSTRAINT tournament_fortnite_results_pkey PRIMARY KEY (id);


--
-- Name: tournament_fortnite_session_checkins tournament_fortnite_session_checkins_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_session_checkins
    ADD CONSTRAINT tournament_fortnite_session_checkins_pkey PRIMARY KEY (id);


--
-- Name: tournament_fortnite_sessions tournament_fortnite_sessions_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_sessions
    ADD CONSTRAINT tournament_fortnite_sessions_pkey PRIMARY KEY (id);


--
-- Name: tournament_games tournament_games_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_games
    ADD CONSTRAINT tournament_games_pkey PRIMARY KEY (id);


--
-- Name: tournament_lp_snapshots tournament_lp_snapshots_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_lp_snapshots
    ADD CONSTRAINT tournament_lp_snapshots_pkey PRIMARY KEY (id);


--
-- Name: tournament_matches tournament_matches_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_matches
    ADD CONSTRAINT tournament_matches_pkey PRIMARY KEY (id);


--
-- Name: tournament_overlay_configs tournament_overlay_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_overlay_configs
    ADD CONSTRAINT tournament_overlay_configs_pkey PRIMARY KEY (id);


--
-- Name: tournament_overlay_configs tournament_overlay_configs_token_key; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_overlay_configs
    ADD CONSTRAINT tournament_overlay_configs_token_key UNIQUE (token);


--
-- Name: tournament_participants tournament_participants_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_participants
    ADD CONSTRAINT tournament_participants_pkey PRIMARY KEY (id);


--
-- Name: tournament_prize_tiers tournament_prize_tiers_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_prize_tiers
    ADD CONSTRAINT tournament_prize_tiers_pkey PRIMARY KEY (id);


--
-- Name: tournament_punishment_types tournament_punishment_types_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_punishment_types
    ADD CONSTRAINT tournament_punishment_types_pkey PRIMARY KEY (id);


--
-- Name: tournament_riot_configs tournament_riot_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_riot_configs
    ADD CONSTRAINT tournament_riot_configs_pkey PRIMARY KEY (id);


--
-- Name: tournament_rule_documents tournament_rule_documents_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_rule_documents
    ADD CONSTRAINT tournament_rule_documents_pkey PRIMARY KEY (id);


--
-- Name: tournament_shell_events tournament_shell_events_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_shell_events
    ADD CONSTRAINT tournament_shell_events_pkey PRIMARY KEY (id);


--
-- Name: tournament_shell_inventories tournament_shell_inventories_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_shell_inventories
    ADD CONSTRAINT tournament_shell_inventories_pkey PRIMARY KEY (id);


--
-- Name: tournament_shell_triggers tournament_shell_triggers_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_shell_triggers
    ADD CONSTRAINT tournament_shell_triggers_pkey PRIMARY KEY (id);


--
-- Name: tournament_sponsors tournament_sponsors_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_sponsors
    ADD CONSTRAINT tournament_sponsors_pkey PRIMARY KEY (id);


--
-- Name: tournament_teams tournament_teams_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_teams
    ADD CONSTRAINT tournament_teams_pkey PRIMARY KEY (id);


--
-- Name: tournament_win_conditions tournament_win_conditions_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_win_conditions
    ADD CONSTRAINT tournament_win_conditions_pkey PRIMARY KEY (id);


--
-- Name: tts_cache_entries tts_cache_entries_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tts_cache_entries
    ADD CONSTRAINT tts_cache_entries_pkey PRIMARY KEY (id);


--
-- Name: tts_credit_balances tts_credit_balances_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tts_credit_balances
    ADD CONSTRAINT tts_credit_balances_pkey PRIMARY KEY (id);


--
-- Name: tts_credit_ledger tts_credit_ledger_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tts_credit_ledger
    ADD CONSTRAINT tts_credit_ledger_pkey PRIMARY KEY (id);


--
-- Name: tts_fish_user_voices tts_fish_user_voices_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tts_fish_user_voices
    ADD CONSTRAINT tts_fish_user_voices_pkey PRIMARY KEY (user_id, reference_id);


--
-- Name: tts_fish_voice_requests tts_fish_voice_requests_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tts_fish_voice_requests
    ADD CONSTRAINT tts_fish_voice_requests_pkey PRIMARY KEY (id);


--
-- Name: tts_fish_voices tts_fish_voices_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tts_fish_voices
    ADD CONSTRAINT tts_fish_voices_pkey PRIMARY KEY (reference_id);


--
-- Name: twitch_lead_moderators_seen twitch_lead_moderators_seen_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.twitch_lead_moderators_seen
    ADD CONSTRAINT twitch_lead_moderators_seen_pkey PRIMARY KEY (id);


--
-- Name: upgrade_attempt_log upgrade_attempt_log_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.upgrade_attempt_log
    ADD CONSTRAINT upgrade_attempt_log_pkey PRIMARY KEY (id);


--
-- Name: bot_catalog uq_bot_catalog; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.bot_catalog
    ADD CONSTRAINT uq_bot_catalog UNIQUE (platform, username);


--
-- Name: tournament_call_applications uq_call_application_identity; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_call_applications
    ADD CONSTRAINT uq_call_application_identity UNIQUE (identity_key, kind);


--
-- Name: card_level_art uq_cla_card_level; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.card_level_art
    ADD CONSTRAINT uq_cla_card_level UNIQUE (card_id, level);


--
-- Name: game_series_blocks game_series_blocks_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_series_blocks
    ADD CONSTRAINT game_series_blocks_pkey PRIMARY KEY (id);


--
-- Name: game_series_members game_series_members_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_series_members
    ADD CONSTRAINT game_series_members_pkey PRIMARY KEY (id);


--
-- Name: game_series game_series_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_series
    ADD CONSTRAINT game_series_pkey PRIMARY KEY (id);


--
-- Name: game_series_gates game_series_gates_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_series_gates
    ADD CONSTRAINT game_series_gates_pkey PRIMARY KEY (series_id);


--
-- Name: global_emote_managers uq_global_emote_managers; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.global_emote_managers
    ADD CONSTRAINT uq_global_emote_managers UNIQUE (login);


--
-- Name: personal_pages uq_personal_pages_channel; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.personal_pages
    ADD CONSTRAINT uq_personal_pages_channel UNIQUE (channel_user_id);


--
-- Name: personal_pages uq_personal_pages_handle; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.personal_pages
    ADD CONSTRAINT uq_personal_pages_handle UNIQUE (handle);


--
-- Name: song_request_tracks uq_song_request_tracks_source; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_tracks
    ADD CONSTRAINT uq_song_request_tracks_source UNIQUE (source, source_id);


--
-- Name: tts_cache_entries uq_tts_hash; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tts_cache_entries
    ADD CONSTRAINT uq_tts_hash UNIQUE (hash);


--
-- Name: usage_counters usage_counters_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.usage_counters
    ADD CONSTRAINT usage_counters_pkey PRIMARY KEY (tenant_id, capability_key, period_start);


--
-- Name: user_achievements user_achievements_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.user_achievements
    ADD CONSTRAINT user_achievements_pkey PRIMARY KEY (id);


--
-- Name: user_coins user_coins_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.user_coins
    ADD CONSTRAINT user_coins_pkey PRIMARY KEY (id);


--
-- Name: user_fortnite_sprites user_fortnite_sprites_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.user_fortnite_sprites
    ADD CONSTRAINT user_fortnite_sprites_pkey PRIMARY KEY (id);


--
-- Name: user_riot_accounts user_riot_accounts_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.user_riot_accounts
    ADD CONSTRAINT user_riot_accounts_pkey PRIMARY KEY (id);


--
-- Name: user_spirit_notification_prefs user_spirit_notification_prefs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.user_spirit_notification_prefs
    ADD CONSTRAINT user_spirit_notification_prefs_pkey PRIMARY KEY (id);


--
-- Name: user_strikes user_strikes_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.user_strikes
    ADD CONSTRAINT user_strikes_pkey PRIMARY KEY (id);


--
-- Name: user_subscription_tiers user_subscription_tiers_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.user_subscription_tiers
    ADD CONSTRAINT user_subscription_tiers_pkey PRIMARY KEY (id);


--
-- Name: user_xp_global user_xp_global_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.user_xp_global
    ADD CONSTRAINT user_xp_global_pkey PRIMARY KEY (id);


--
-- Name: user_xp user_xp_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.user_xp
    ADD CONSTRAINT user_xp_pkey PRIMARY KEY (id);


--
-- Name: username_history username_history_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.username_history
    ADD CONSTRAINT username_history_pkey PRIMARY KEY (id);


--
-- Name: viewer_role_channels viewer_role_channels_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.viewer_role_channels
    ADD CONSTRAINT viewer_role_channels_pkey PRIMARY KEY (id);


--
-- Name: viewer_roles viewer_roles_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.viewer_roles
    ADD CONSTRAINT viewer_roles_pkey PRIMARY KEY (id);


--
-- Name: viewer_token_epoch viewer_token_epoch_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.viewer_token_epoch
    ADD CONSTRAINT viewer_token_epoch_pkey PRIMARY KEY (tenant_id, user_id);


--
-- Name: watchtime_adjustments watchtime_adjustments_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.watchtime_adjustments
    ADD CONSTRAINT watchtime_adjustments_pkey PRIMARY KEY (id);


--
-- Name: watchtime_command_configs watchtime_command_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.watchtime_command_configs
    ADD CONSTRAINT watchtime_command_configs_pkey PRIMARY KEY (id);


--
-- Name: watchtime_streams watchtime_streams_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.watchtime_streams
    ADD CONSTRAINT watchtime_streams_pkey PRIMARY KEY (id);


--
-- Name: watchtime_totals watchtime_totals_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.watchtime_totals
    ADD CONSTRAINT watchtime_totals_pkey PRIMARY KEY (id);


--
-- Name: wheel_pending_deliveries wheel_pending_deliveries_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.wheel_pending_deliveries
    ADD CONSTRAINT wheel_pending_deliveries_pkey PRIMARY KEY (id);


--
-- Name: wheel_raffle_configs wheel_raffle_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.wheel_raffle_configs
    ADD CONSTRAINT wheel_raffle_configs_pkey PRIMARY KEY (id);


--
-- Name: wheel_raffle_entries wheel_raffle_entries_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.wheel_raffle_entries
    ADD CONSTRAINT wheel_raffle_entries_pkey PRIMARY KEY (id);


--
-- Name: wheel_segments wheel_segments_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.wheel_segments
    ADD CONSTRAINT wheel_segments_pkey PRIMARY KEY (id);


--
-- Name: wheel_spins wheel_spins_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.wheel_spins
    ADD CONSTRAINT wheel_spins_pkey PRIMARY KEY (id);


--
-- Name: wheel_wallet_sources wheel_wallet_sources_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.wheel_wallet_sources
    ADD CONSTRAINT wheel_wallet_sources_pkey PRIMARY KEY (id);


--
-- Name: wheel_wallets wheel_wallets_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.wheel_wallets
    ADD CONSTRAINT wheel_wallets_pkey PRIMARY KEY (id);


--
-- Name: wheels wheels_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.wheels
    ADD CONSTRAINT wheels_pkey PRIMARY KEY (id);


--
-- Name: xp_achievements xp_achievements_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.xp_achievements
    ADD CONSTRAINT xp_achievements_pkey PRIMARY KEY (id);


--
-- Name: xp_boosts xp_boosts_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.xp_boosts
    ADD CONSTRAINT xp_boosts_pkey PRIMARY KEY (id);


--
-- Name: xp_configs xp_configs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.xp_configs
    ADD CONSTRAINT xp_configs_pkey PRIMARY KEY (id);


--
-- Name: xp_roles xp_roles_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.xp_roles
    ADD CONSTRAINT xp_roles_pkey PRIMARY KEY (id);


--
-- Name: xp_seasonal xp_seasonal_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.xp_seasonal
    ADD CONSTRAINT xp_seasonal_pkey PRIMARY KEY (id);


--
-- Name: xp_store_items xp_store_items_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.xp_store_items
    ADD CONSTRAINT xp_store_items_pkey PRIMARY KEY (id);


--
-- Name: xp_store_purchases xp_store_purchases_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.xp_store_purchases
    ADD CONSTRAINT xp_store_purchases_pkey PRIMARY KEY (id);


--
-- Name: xp_transactions xp_transactions_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.xp_transactions
    ADD CONSTRAINT xp_transactions_pkey PRIMARY KEY (id);


--
-- Name: IX_bot_tokens_bot_username; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX "IX_bot_tokens_bot_username" ON public.bot_tokens USING btree (bot_username);


--
-- Name: IX_chat_messages_channel_timestamp; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX "IX_chat_messages_channel_timestamp" ON public.chat_messages USING btree (channel, "timestamp");


--
-- Name: IX_chat_messages_username; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX "IX_chat_messages_username" ON public.chat_messages USING btree (username);


--
-- Name: IX_command_settings_command_name; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX "IX_command_settings_command_name" ON public.command_settings USING btree (command_name);


--
-- Name: IX_command_settings_user_id_command_name_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX "IX_command_settings_user_id_command_name_t" ON public.command_settings USING btree (tenant_id, user_id, command_name);


--
-- Name: IX_scripted_commands_channel_name_command_name_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX "IX_scripted_commands_channel_name_command_name_t" ON public.scripted_commands USING btree (tenant_id, channel_name, command_name);


--
-- Name: IX_system_settings_user_id_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX "IX_system_settings_user_id_t" ON public.system_settings USING btree (tenant_id, user_id);


--
-- Name: IX_user_access_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX "IX_user_access_user_id" ON public.user_access USING btree (user_id);


--
-- Name: IX_user_channel_permissions_granted_by; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX "IX_user_channel_permissions_granted_by" ON public.user_channel_permissions USING btree (granted_by);


--
-- Name: IX_users_email; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX "IX_users_email" ON public.users USING btree (email);


--
-- Name: IX_users_unique_id; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX "IX_users_unique_id" ON public.users USING btree (unique_id);


--
-- Name: billing_profiles_user_id_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX billing_profiles_user_id_key_t ON public.billing_profiles USING btree (tenant_id, user_id);


--
-- Name: cards_combo_hash_uidx; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX cards_combo_hash_uidx ON public.cards USING btree (combo_hash);


--
-- Name: channels_platform_external_id_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX channels_platform_external_id_key_t ON public.channels USING btree (tenant_id, platform, external_id);


--
-- Name: channels_user_id_platform_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX channels_user_id_platform_key_t ON public.channels USING btree (tenant_id, user_id, platform);


--
-- Name: decatron_chat_permissions_channel_owner_id_user_id_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX decatron_chat_permissions_channel_owner_id_user_id_key_t ON public.decatron_chat_permissions USING btree (tenant_id, channel_owner_id, user_id);


--
-- Name: discord_live_alerts_guild_id_channel_name_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX discord_live_alerts_guild_id_channel_name_key_t ON public.discord_live_alerts USING btree (tenant_id, guild_id, channel_name);


--
-- Name: discord_welcome_configs_guild_id_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX discord_welcome_configs_guild_id_key_t ON public.discord_welcome_configs USING btree (tenant_id, guild_id);


--
-- Name: game_overlay_configs_user_id_slug_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX game_overlay_configs_user_id_slug_key_t ON public.game_overlay_configs USING btree (tenant_id, user_id, slug);


--
-- Name: giveaway_blacklist_channel_id_user_id_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX giveaway_blacklist_channel_id_user_id_key_t ON public.giveaway_blacklist USING btree (tenant_id, channel_id, platform, user_id);


--
-- Name: idx_access_level; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_access_level ON public.user_channel_permissions USING btree (access_level);


--
-- Name: idx_ai_usage_logs_module_date; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_ai_usage_logs_module_date ON public.ai_usage_logs USING btree (module, used_at);


--
-- Name: idx_ai_usage_logs_used_at; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_ai_usage_logs_used_at ON public.ai_usage_logs USING btree (used_at);


--
-- Name: idx_ai_usage_logs_user_date; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_ai_usage_logs_user_date ON public.ai_usage_logs USING btree (user_id, used_at);


--
-- Name: idx_alert_msgs_active; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_alert_msgs_active ON public.discord_alert_messages USING btree (channel_name) WHERE (is_active = true);


--
-- Name: idx_banned_word_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_banned_word_channel ON public.banned_words USING btree (channel_name);


--
-- Name: idx_banned_word_channel_word_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX idx_banned_word_channel_word_t ON public.banned_words USING btree (tenant_id, channel_name, word);


--
-- Name: idx_billing_profiles_doc; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_billing_profiles_doc ON public.billing_profiles USING btree (doc_type, doc_number);


--
-- Name: idx_ceb_active; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_ceb_active ON public.card_event_banners USING btree (event_id, active);


--
-- Name: idx_channel_bot_entries_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_channel_bot_entries_user_id ON public.channel_bot_entries USING btree (user_id);


--
-- Name: idx_channel_emotes_uploader; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_channel_emotes_uploader ON public.channel_emotes USING btree (uploaded_by);


--
-- Name: idx_channel_emotes_user_status; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_channel_emotes_user_status ON public.channel_emotes USING btree (user_id, status);


--
-- Name: idx_channel_followers_broadcaster; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_channel_followers_broadcaster ON public.channel_followers USING btree (broadcaster_id);


--
-- Name: idx_channel_followers_date; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_channel_followers_date ON public.channel_followers USING btree (followed_at);


--
-- Name: idx_channel_followers_platform_broadcaster_user_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX idx_channel_followers_platform_broadcaster_user_t ON public.channel_followers USING btree (tenant_id, platform, broadcaster_id, user_id);


--
-- Name: idx_channel_followers_status; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_channel_followers_status ON public.channel_followers USING btree (is_following);


--
-- Name: idx_channel_followers_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_channel_followers_user ON public.channel_followers USING btree (user_id);


--
-- Name: idx_channel_granted_user_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX idx_channel_granted_user_t ON public.user_channel_permissions USING btree (tenant_id, channel_owner_id, granted_user_id);


--
-- Name: idx_channel_name; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_channel_name ON public.custom_commands USING btree (channel_name);


--
-- Name: idx_channel_owner; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_channel_owner ON public.user_channel_permissions USING btree (channel_owner_id);


--
-- Name: idx_chat_activity_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_chat_activity_channel ON public.stream_chat_activities USING btree (channel_id);


--
-- Name: idx_chat_activity_stream; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_chat_activity_stream ON public.stream_chat_activities USING btree (stream_id);


--
-- Name: idx_chat_activity_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_chat_activity_user ON public.stream_chat_activities USING btree (user_id);


--
-- Name: idx_chat_conversation_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_chat_conversation_channel ON public.decatron_chat_conversations USING btree (channel_owner_id);


--
-- Name: idx_chat_conversation_channel_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_chat_conversation_channel_user ON public.decatron_chat_conversations USING btree (channel_owner_id, user_id, created_at DESC);


--
-- Name: idx_chat_conversation_created; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_chat_conversation_created ON public.decatron_chat_conversations USING btree (created_at DESC);


--
-- Name: idx_chat_conversation_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_chat_conversation_user ON public.decatron_chat_conversations USING btree (user_id);


--
-- Name: idx_chat_message_conversation; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_chat_message_conversation ON public.decatron_chat_messages USING btree (conversation_id);


--
-- Name: idx_chat_message_conversation_created; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_chat_message_conversation_created ON public.decatron_chat_messages USING btree (conversation_id, created_at);


--
-- Name: idx_chat_message_created; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_chat_message_created ON public.decatron_chat_messages USING btree (created_at DESC);


--
-- Name: idx_chat_message_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_chat_message_user ON public.decatron_chat_messages USING btree (user_id);


--
-- Name: idx_chat_permission_can_chat; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_chat_permission_can_chat ON public.decatron_chat_permissions USING btree (can_chat);


--
-- Name: idx_chat_permission_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_chat_permission_channel ON public.decatron_chat_permissions USING btree (channel_owner_id);


--
-- Name: idx_chat_permission_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_chat_permission_user ON public.decatron_chat_permissions USING btree (user_id);


--
-- Name: idx_cla_pending; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_cla_pending ON public.card_level_art USING btree (requested_at) WHERE ((status)::text <> 'done'::text);


--
-- Name: idx_clip_cmd_history_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_clip_cmd_history_channel ON public.clip_command_history USING btree (user_id, created_at DESC);


--
-- Name: idx_clip_cmd_history_requester; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_clip_cmd_history_requester ON public.clip_command_history USING btree (user_id, requested_by_id, created_at DESC);


--
-- Name: idx_coin_discount_code; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_coin_discount_code ON public.coin_discount_codes USING btree (code);


--
-- Name: idx_coin_discount_uses_code; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_coin_discount_uses_code ON public.coin_discount_uses USING btree (code_id);


--
-- Name: idx_coin_discount_uses_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_coin_discount_uses_user ON public.coin_discount_uses USING btree (user_id);


--
-- Name: idx_coin_flags_status; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_coin_flags_status ON public.coin_flags USING btree (status);


--
-- Name: idx_coin_flags_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_coin_flags_user ON public.coin_flags USING btree (user_id);


--
-- Name: idx_coin_pending_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_coin_pending_user ON public.coin_pending_orders USING btree (user_id, status);


--
-- Name: idx_coin_purchases_invoice_pending; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_coin_purchases_invoice_pending ON public.coin_purchases USING btree (created_at) WHERE (invoice_status = 'PENDING'::text);


--
-- Name: idx_coin_purchases_paypal; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_coin_purchases_paypal ON public.coin_purchases USING btree (paypal_order_id);


--
-- Name: idx_coin_purchases_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_coin_purchases_user ON public.coin_purchases USING btree (user_id);


--
-- Name: idx_coin_referrals_referred_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX idx_coin_referrals_referred_t ON public.coin_referrals USING btree (tenant_id, referred_user_id);


--
-- Name: idx_coin_referrals_referrer; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_coin_referrals_referrer ON public.coin_referrals USING btree (referrer_user_id);


--
-- Name: idx_coin_transactions_created; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_coin_transactions_created ON public.coin_transactions USING btree (created_at);


--
-- Name: idx_coin_transactions_type; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_coin_transactions_type ON public.coin_transactions USING btree (type);


--
-- Name: idx_coin_transactions_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_coin_transactions_user ON public.coin_transactions USING btree (user_id);


--
-- Name: idx_coin_transfers_from; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_coin_transfers_from ON public.coin_transfers USING btree (from_user_id);


--
-- Name: idx_coin_transfers_to; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_coin_transfers_to ON public.coin_transfers USING btree (to_user_id);


--
-- Name: idx_command_counters_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_command_counters_user_id ON public.command_counters USING btree (user_id);


--
-- Name: idx_command_name; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_command_name ON public.custom_commands USING btree (command_name);


--
-- Name: idx_command_uses_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_command_uses_user_id ON public.command_uses USING btree (user_id);


--
-- Name: idx_cooldowns_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_cooldowns_channel ON public.timer_event_cooldowns USING btree (channel_name);


--
-- Name: idx_cooldowns_date; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_cooldowns_date ON public.timer_event_cooldowns USING btree (last_triggered_at);


--
-- Name: idx_cooldowns_lookup; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_cooldowns_lookup ON public.timer_event_cooldowns USING btree (channel_name, event_type, user_id);


--
-- Name: idx_custom_commands_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_custom_commands_user_id ON public.custom_commands USING btree (user_id);


--
-- Name: idx_dai_channel_config_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_dai_channel_config_channel ON public.decatron_ai_channel_config USING btree (channel_name);


--
-- Name: idx_dai_channel_perm_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_dai_channel_perm_channel ON public.decatron_ai_channel_permissions USING btree (channel_name);


--
-- Name: idx_dai_channel_perm_enabled; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_dai_channel_perm_enabled ON public.decatron_ai_channel_permissions USING btree (enabled);


--
-- Name: idx_dai_usage_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_dai_usage_channel ON public.decatron_ai_usage USING btree (channel_name);


--
-- Name: idx_dai_usage_channel_time; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_dai_usage_channel_time ON public.decatron_ai_usage USING btree (channel_name, used_at DESC);


--
-- Name: idx_dai_usage_used_at; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_dai_usage_used_at ON public.decatron_ai_usage USING btree (used_at);


--
-- Name: idx_dai_usage_user_time; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_dai_usage_user_time ON public.decatron_ai_usage USING btree (channel_name, username, used_at DESC);


--
-- Name: idx_dai_usage_username; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_dai_usage_username ON public.decatron_ai_usage USING btree (username);


--
-- Name: idx_decatron_ai_channel_config_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_decatron_ai_channel_config_user_id ON public.decatron_ai_channel_config USING btree (user_id);


--
-- Name: idx_decatron_ai_channel_permissions_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_decatron_ai_channel_permissions_user_id ON public.decatron_ai_channel_permissions USING btree (user_id);


--
-- Name: idx_decatron_ai_usage_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_decatron_ai_usage_user_id ON public.decatron_ai_usage USING btree (user_id);


--
-- Name: idx_discord_guild_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_discord_guild_channel ON public.discord_guild_configs USING btree (channel_name);


--
-- Name: idx_discord_guild_default; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_discord_guild_default ON public.discord_guild_configs USING btree (guild_id, is_default) WHERE (is_active = true);


--
-- Name: idx_discord_guild_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_discord_guild_id ON public.discord_guild_configs USING btree (guild_id);


--
-- Name: idx_discount_codes_active; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_discount_codes_active ON public.discount_codes USING btree (active);


--
-- Name: idx_discount_codes_code; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_discount_codes_code ON public.discount_codes USING btree (code);


--
-- Name: idx_email_campaigns_status; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_email_campaigns_status ON public.email_campaigns USING btree (status);


--
-- Name: idx_email_campaigns_template; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_email_campaigns_template ON public.email_campaigns USING btree (template_id);


--
-- Name: idx_email_logs_campaign; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_email_logs_campaign ON public.email_logs USING btree (campaign_id);


--
-- Name: idx_email_logs_recipient; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_email_logs_recipient ON public.email_logs USING btree (recipient_user_id);


--
-- Name: idx_email_logs_status; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_email_logs_status ON public.email_logs USING btree (status);


--
-- Name: idx_event_alerts_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_event_alerts_channel ON public.event_alerts_configs USING btree (channel_name);


--
-- Name: idx_event_alerts_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_event_alerts_user_id ON public.event_alerts_configs USING btree (user_id);


--
-- Name: idx_follow_alert_configs_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_follow_alert_configs_channel ON public.follow_alert_configs USING btree (channel_name);


--
-- Name: idx_follow_alert_history_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_follow_alert_history_channel ON public.follow_alert_history USING btree (channel_name);


--
-- Name: idx_follow_alert_history_date; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_follow_alert_history_date ON public.follow_alert_history USING btree (followed_at);


--
-- Name: idx_follow_alert_history_follower; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_follow_alert_history_follower ON public.follow_alert_history USING btree (channel_name, follower_username);


--
-- Name: idx_follow_alert_history_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_follow_alert_history_user_id ON public.follow_alert_history USING btree (user_id);


--
-- Name: idx_follower_history_broadcaster; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_follower_history_broadcaster ON public.follower_history USING btree (broadcaster_id);


--
-- Name: idx_follower_history_broadcaster_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_follower_history_broadcaster_user ON public.follower_history USING btree (broadcaster_id, user_id);


--
-- Name: idx_follower_history_platform_broadcaster_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_follower_history_platform_broadcaster_user ON public.follower_history USING btree (platform, broadcaster_id, user_id);


--
-- Name: idx_follower_history_timestamp; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_follower_history_timestamp ON public.follower_history USING btree (action_timestamp);


--
-- Name: idx_gacha_achievements_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_gacha_achievements_user_id ON public.gacha_achievements USING btree (user_id);


--
-- Name: idx_gacha_banners_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_gacha_banners_channel ON public.gacha_banners USING btree (channel_name);


--
-- Name: idx_gacha_banners_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_gacha_banners_user_id ON public.gacha_banners USING btree (user_id);


--
-- Name: idx_gacha_command_aliases_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_gacha_command_aliases_user_id ON public.gacha_command_aliases USING btree (user_id);


--
-- Name: idx_gacha_command_configs_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_gacha_command_configs_user_id ON public.gacha_command_configs USING btree (user_id);


--
-- Name: idx_gacha_integration_configs_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_gacha_integration_configs_user_id ON public.gacha_integration_configs USING btree (user_id);


--
-- Name: idx_gacha_inventory_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_gacha_inventory_channel ON public.gacha_inventory USING btree (channel_name);


--
-- Name: idx_gacha_inventory_item; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_gacha_inventory_item ON public.gacha_inventory USING btree (item_id);


--
-- Name: idx_gacha_inventory_participant; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_gacha_inventory_participant ON public.gacha_inventory USING btree (participant_id);


--
-- Name: idx_gacha_inventory_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_gacha_inventory_user_id ON public.gacha_inventory USING btree (user_id);


--
-- Name: idx_gacha_item_restrictions_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_gacha_item_restrictions_user_id ON public.gacha_item_restrictions USING btree (user_id);


--
-- Name: idx_gacha_items_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_gacha_items_channel ON public.gacha_items USING btree (channel_name);


--
-- Name: idx_gacha_items_channel_rarity; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_gacha_items_channel_rarity ON public.gacha_items USING btree (channel_name, rarity);


--
-- Name: idx_gacha_items_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_gacha_items_user_id ON public.gacha_items USING btree (user_id);


--
-- Name: idx_gacha_overlay_configs_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_gacha_overlay_configs_user_id ON public.gacha_overlay_configs USING btree (user_id);


--
-- Name: idx_gacha_participants_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_gacha_participants_channel ON public.gacha_participants USING btree (channel_name);


--
-- Name: idx_gacha_participants_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_gacha_participants_user_id ON public.gacha_participants USING btree (user_id);


--
-- Name: idx_gacha_preferences_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_gacha_preferences_channel ON public.gacha_preferences USING btree (channel_name);


--
-- Name: idx_gacha_preferences_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_gacha_preferences_user_id ON public.gacha_preferences USING btree (user_id);


--
-- Name: idx_gacha_pull_logs_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_gacha_pull_logs_channel ON public.gacha_pull_logs USING btree (channel_name);


--
-- Name: idx_gacha_pull_logs_date; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_gacha_pull_logs_date ON public.gacha_pull_logs USING btree (occurred_at);


--
-- Name: idx_gacha_pull_logs_participant; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_gacha_pull_logs_participant ON public.gacha_pull_logs USING btree (participant_id);


--
-- Name: idx_gacha_pull_logs_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_gacha_pull_logs_user_id ON public.gacha_pull_logs USING btree (user_id);


--
-- Name: idx_gacha_rarity_configs_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_gacha_rarity_configs_user_id ON public.gacha_rarity_configs USING btree (user_id);


--
-- Name: idx_gacha_rarity_restrictions_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_gacha_rarity_restrictions_channel ON public.gacha_rarity_restrictions USING btree (channel_name);


--
-- Name: idx_gacha_rarity_restrictions_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_gacha_rarity_restrictions_user_id ON public.gacha_rarity_restrictions USING btree (user_id);


--
-- Name: idx_gacha_showcase_participant; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_gacha_showcase_participant ON public.gacha_showcases USING btree (participant_id);


--
-- Name: idx_gacha_sound_configs_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_gacha_sound_configs_channel ON public.gacha_sound_configs USING btree (channel_name);


--
-- Name: idx_gacha_sound_configs_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_gacha_sound_configs_user_id ON public.gacha_sound_configs USING btree (user_id);


--
-- Name: idx_gacha_viewer_twitch; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_gacha_viewer_twitch ON public.gacha_viewer_settings USING btree (twitch_username);


--
-- Name: idx_game_alias_game_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_game_alias_game_id ON public.game_aliases USING btree (game_id);


--
-- Name: idx_game_alias_type; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_game_alias_type ON public.game_aliases USING btree (alias_type);


--
-- Name: idx_game_cache_name; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_game_cache_name ON public.game_cache USING btree (name);


--
-- Name: idx_game_cache_popularity; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_game_cache_popularity ON public.game_cache USING btree (popularity_rank);


--
-- Name: idx_game_cache_usage; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_game_cache_usage ON public.game_cache USING btree (usage_count);


--
-- Name: idx_game_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_game_channel ON public.game_history USING btree (channel_login);


--
-- Name: idx_game_data_cache_expires; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_game_data_cache_expires ON public.game_data_cache USING btree (expires_at);


--
-- Name: idx_game_date; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_game_date ON public.game_history USING btree (changed_at);


--
-- Name: idx_game_history_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_game_history_user_id ON public.game_history USING btree (user_id);


--
-- Name: idx_game_session_snapshots_account; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_game_session_snapshots_account ON public.game_session_snapshots USING btree (linked_account_id, stream_started_at DESC);


--
-- Name: idx_game_session_snapshots_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_game_session_snapshots_channel ON public.game_session_snapshots USING btree (user_id, game, stream_started_at DESC);


--
-- Name: idx_giveaway_blacklist_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_giveaway_blacklist_channel ON public.giveaway_blacklist USING btree (channel_id);


--
-- Name: idx_giveaway_configs_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_giveaway_configs_channel ON public.giveaway_configs USING btree (channel_id);


--
-- Name: idx_giveaway_cooldowns_channel_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_giveaway_cooldowns_channel_user ON public.giveaway_winner_cooldowns USING btree (channel_id, user_id);


--
-- Name: idx_giveaway_cooldowns_until; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_giveaway_cooldowns_until ON public.giveaway_winner_cooldowns USING btree (cooldown_until);


--
-- Name: idx_giveaway_participants_session; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_giveaway_participants_session ON public.giveaway_participants USING btree (session_id);


--
-- Name: idx_giveaway_participants_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_giveaway_participants_user ON public.giveaway_participants USING btree (user_id);


--
-- Name: idx_giveaway_participants_weight; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_giveaway_participants_weight ON public.giveaway_participants USING btree (calculated_weight);


--
-- Name: idx_giveaway_sessions_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_giveaway_sessions_channel ON public.giveaway_sessions USING btree (channel_id);


--
-- Name: idx_giveaway_sessions_started_at; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_giveaway_sessions_started_at ON public.giveaway_sessions USING btree (started_at);


--
-- Name: idx_giveaway_sessions_status; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_giveaway_sessions_status ON public.giveaway_sessions USING btree (status);


--
-- Name: idx_giveaway_winners_backup_promotion; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_giveaway_winners_backup_promotion ON public.giveaway_winners USING btree (session_id, is_backup, "position") WHERE (is_backup = true);


--
-- Name: idx_giveaway_winners_participant; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_giveaway_winners_participant ON public.giveaway_winners USING btree (participant_id);


--
-- Name: idx_giveaway_winners_position; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_giveaway_winners_position ON public.giveaway_winners USING btree ("position");


--
-- Name: idx_giveaway_winners_session; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_giveaway_winners_session ON public.giveaway_winners USING btree (session_id);


--
-- Name: idx_giveaway_winners_timeout; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_giveaway_winners_timeout ON public.giveaway_winners USING btree (session_id, has_responded, timeout_processed) WHERE ((NOT timeout_processed) AND (NOT has_responded));


--
-- Name: idx_global_emote_log_created; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_global_emote_log_created ON public.global_emote_log USING btree (created_at DESC);


--
-- Name: idx_global_emote_requests_status; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_global_emote_requests_status ON public.global_emote_requests USING btree (status, created_at DESC);


--
-- Name: idx_granted_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_granted_user ON public.user_channel_permissions USING btree (granted_user_id);


--
-- Name: idx_is_active; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_is_active ON public.custom_commands USING btree (is_active);


--
-- Name: idx_kick_category_cache_name; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_kick_category_cache_name ON public.kick_category_cache USING btree (lower((name)::text));


--
-- Name: idx_linked_game_accounts_account; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_linked_game_accounts_account ON public.linked_game_accounts USING btree (account_id, game);


--
-- Name: idx_linked_game_accounts_unique_external_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX idx_linked_game_accounts_unique_external_t ON public.linked_game_accounts USING btree (tenant_id, account_id, game, provider, external_id) WHERE ((external_id)::text <> ''::text);


--
-- Name: idx_linked_game_accounts_verified_external; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX idx_linked_game_accounts_verified_external ON public.linked_game_accounts USING btree (provider, game, external_id) WHERE ((verified_at IS NOT NULL) AND ((external_id)::text <> ''::text));


--
-- Name: idx_live_alerts_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_live_alerts_channel ON public.discord_live_alerts USING btree (channel_name) WHERE (enabled = true);


--
-- Name: idx_live_alerts_guild; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_live_alerts_guild ON public.discord_live_alerts USING btree (guild_id) WHERE (enabled = true);


--
-- Name: idx_live_overlay_configs_user_slug_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX idx_live_overlay_configs_user_slug_t ON public.live_overlay_configs USING btree (tenant_id, user_id, slug);


--
-- Name: idx_lol_predictions_game_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX idx_lol_predictions_game_t ON public.lol_predictions USING btree (tenant_id, user_id, game_key);


--
-- Name: idx_lol_predictions_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_lol_predictions_user ON public.lol_predictions USING btree (user_id, resolved_at);


--
-- Name: idx_micro_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_micro_channel ON public.micro_game_commands USING btree (channel_name);


--
-- Name: idx_micro_game_commands_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_micro_game_commands_user_id ON public.micro_game_commands USING btree (user_id);


--
-- Name: idx_moderation_command_configs_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_moderation_command_configs_user_id ON public.moderation_command_configs USING btree (user_id);


--
-- Name: idx_moderation_config_channel_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX idx_moderation_config_channel_t ON public.moderation_configs USING btree (tenant_id, channel_name);


--
-- Name: idx_moderation_filters_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_moderation_filters_user_id ON public.moderation_filters USING btree (user_id);


--
-- Name: idx_moderation_log_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_moderation_log_channel ON public.moderation_logs USING btree (channel_name);


--
-- Name: idx_moderation_log_channel_date; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_moderation_log_channel_date ON public.moderation_logs USING btree (channel_name, created_at);


--
-- Name: idx_moderation_log_date; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_moderation_log_date ON public.moderation_logs USING btree (created_at);


--
-- Name: idx_moderation_logs_channel_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_moderation_logs_channel_user ON public.moderation_logs USING btree (channel_name, username);


--
-- Name: idx_moderation_logs_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_moderation_logs_user_id ON public.moderation_logs USING btree (user_id);


--
-- Name: idx_moderation_panic_active; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_moderation_panic_active ON public.moderation_panic USING btree (active) WHERE active;


--
-- Name: idx_moderation_panic_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_moderation_panic_user_id ON public.moderation_panic USING btree (user_id);


--
-- Name: idx_name; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX idx_name ON public.categories USING btree (name);


--
-- Name: idx_now_playing_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_now_playing_channel ON public.now_playing_configs USING btree (channel_name);


--
-- Name: idx_now_playing_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_now_playing_user_id ON public.now_playing_configs USING btree (user_id);


--
-- Name: idx_oauth_apps_client_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_oauth_apps_client_id ON public.oauth_applications USING btree (client_id);


--
-- Name: idx_oauth_apps_is_active; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_oauth_apps_is_active ON public.oauth_applications USING btree (is_active) WHERE (is_active = true);


--
-- Name: idx_oauth_apps_owner_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_oauth_apps_owner_id ON public.oauth_applications USING btree (owner_id);


--
-- Name: idx_oauth_codes_app_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_oauth_codes_app_id ON public.oauth_authorization_codes USING btree (application_id);


--
-- Name: idx_oauth_codes_code; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_oauth_codes_code ON public.oauth_authorization_codes USING btree (code);


--
-- Name: idx_oauth_codes_expires; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_oauth_codes_expires ON public.oauth_authorization_codes USING btree (expires_at);


--
-- Name: idx_oauth_codes_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_oauth_codes_user_id ON public.oauth_authorization_codes USING btree (user_id);


--
-- Name: idx_oauth_codes_valid; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_oauth_codes_valid ON public.oauth_authorization_codes USING btree (code, used, expires_at) WHERE (used = false);


--
-- Name: idx_oauth_refresh_access_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_oauth_refresh_access_id ON public.oauth_refresh_tokens USING btree (access_token_id);


--
-- Name: idx_oauth_refresh_expires; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_oauth_refresh_expires ON public.oauth_refresh_tokens USING btree (expires_at);


--
-- Name: idx_oauth_refresh_token; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_oauth_refresh_token ON public.oauth_refresh_tokens USING btree (token);


--
-- Name: idx_oauth_refresh_valid; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_oauth_refresh_valid ON public.oauth_refresh_tokens USING btree (token, revoked, expires_at) WHERE (revoked = false);


--
-- Name: idx_oauth_tokens_app_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_oauth_tokens_app_id ON public.oauth_access_tokens USING btree (application_id);


--
-- Name: idx_oauth_tokens_expires; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_oauth_tokens_expires ON public.oauth_access_tokens USING btree (expires_at);


--
-- Name: idx_oauth_tokens_token; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_oauth_tokens_token ON public.oauth_access_tokens USING btree (token);


--
-- Name: idx_oauth_tokens_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_oauth_tokens_user_id ON public.oauth_access_tokens USING btree (user_id);


--
-- Name: idx_oauth_tokens_valid; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_oauth_tokens_valid ON public.oauth_access_tokens USING btree (token, revoked, expires_at) WHERE (revoked = false);


--
-- Name: idx_pci_card; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_pci_card ON public.player_card_instances USING btree (card_id);


--
-- Name: idx_pci_owner; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_pci_owner ON public.player_card_instances USING btree (owner_account_id);


--
-- Name: idx_pci_pending_payment; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_pci_pending_payment ON public.player_card_instances USING btree (payment_deadline_at) WHERE ((status)::text = 'frozen_pending_payment'::text);


--
-- Name: idx_pet_configs_user_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX idx_pet_configs_user_t ON public.pet_configs USING btree (tenant_id, user_id);


--
-- Name: idx_ppi_owner; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_ppi_owner ON public.player_pack_inventory USING btree (owner_account_id, purchased_at);


--
-- Name: idx_priority; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_priority ON public.categories USING btree (priority);


--
-- Name: idx_raffle_participants_disqualified; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_raffle_participants_disqualified ON public.raffle_participants USING btree (is_disqualified) WHERE (is_disqualified = false);


--
-- Name: idx_raffle_participants_joined_at; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_raffle_participants_joined_at ON public.raffle_participants USING btree (joined_at DESC);


--
-- Name: idx_raffle_participants_raffle_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_raffle_participants_raffle_id ON public.raffle_participants USING btree (raffle_id);


--
-- Name: idx_raffle_participants_username; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_raffle_participants_username ON public.raffle_participants USING btree (username);


--
-- Name: idx_raffle_winners_participant_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_raffle_winners_participant_id ON public.raffle_winners USING btree (participant_id);


--
-- Name: idx_raffle_winners_position; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_raffle_winners_position ON public.raffle_winners USING btree ("position");


--
-- Name: idx_raffle_winners_raffle_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_raffle_winners_raffle_id ON public.raffle_winners USING btree (raffle_id);


--
-- Name: idx_raffle_winners_won_at; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_raffle_winners_won_at ON public.raffle_winners USING btree (won_at DESC);


--
-- Name: idx_raffles_channel_name; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_raffles_channel_name ON public.raffles USING btree (channel_name);


--
-- Name: idx_raffles_created_at; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_raffles_created_at ON public.raffles USING btree (created_at DESC);


--
-- Name: idx_raffles_created_by; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_raffles_created_by ON public.raffles USING btree (created_by);


--
-- Name: idx_raffles_status; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_raffles_status ON public.raffles USING btree (status);


--
-- Name: idx_raffles_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_raffles_user_id ON public.raffles USING btree (user_id);


--
-- Name: idx_rank_card_configs_guild; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_rank_card_configs_guild ON public.rank_card_configs USING btree (guild_id);


--
-- Name: idx_rank_card_level_guild; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_rank_card_level_guild ON public.rank_card_level_configs USING btree (guild_id);


--
-- Name: idx_rank_card_level_unique_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX idx_rank_card_level_unique_t ON public.rank_card_level_configs USING btree (tenant_id, guild_id, level_min);


--
-- Name: idx_ruleta_mod_restores_pending; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_ruleta_mod_restores_pending ON public.ruleta_mod_restores USING btree (processed, expires_at) WHERE (NOT processed);


--
-- Name: idx_shoutout_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_shoutout_channel ON public.shoutout_history USING btree (channel_name);


--
-- Name: idx_shoutout_configs_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_shoutout_configs_user_id ON public.shoutout_configs USING btree (user_id);


--
-- Name: idx_shoutout_date; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_shoutout_date ON public.shoutout_history USING btree (executed_at);


--
-- Name: idx_shoutout_history_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_shoutout_history_user_id ON public.shoutout_history USING btree (user_id);


--
-- Name: idx_shoutout_target; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_shoutout_target ON public.shoutout_history USING btree (target_user);


--
-- Name: idx_song_request_configs_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_song_request_configs_channel ON public.song_request_configs USING btree (channel_name);


--
-- Name: idx_song_request_history_requested; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_song_request_history_requested ON public.song_request_history USING btree (user_id, requested_platform, requested_by_login, requested_at) WHERE (requested_at IS NOT NULL);


--
-- Name: idx_song_request_history_user_date; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_song_request_history_user_date ON public.song_request_history USING btree (user_id, played_at DESC);


--
-- Name: idx_song_request_listen_visitors_day; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_song_request_listen_visitors_day ON public.song_request_listen_visitors USING btree (day);


--
-- Name: idx_song_request_pending_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_song_request_pending_user ON public.song_request_pending USING btree (user_id, created_at);


--
-- Name: idx_song_request_playlist_items_added_by; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_song_request_playlist_items_added_by ON public.song_request_playlist_items USING btree (playlist_id, added_by_platform, added_by_login) WHERE (added_by_login IS NOT NULL);


--
-- Name: idx_song_request_playlist_items_position; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_song_request_playlist_items_position ON public.song_request_playlist_items USING btree (playlist_id, "position");


--
-- Name: idx_song_request_playlist_votes_playlist; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_song_request_playlist_votes_playlist ON public.song_request_playlist_votes USING btree (playlist_id);


--
-- Name: idx_song_request_playlists_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_song_request_playlists_user ON public.song_request_playlists USING btree (user_id);


--
-- Name: idx_song_request_queue_user_position; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_song_request_queue_user_position ON public.song_request_queue USING btree (user_id, "position");


--
-- Name: idx_sound_alert_configs_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_sound_alert_configs_user_id ON public.sound_alert_configs USING btree (user_id);


--
-- Name: idx_sound_alert_file_reward; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_sound_alert_file_reward ON public.sound_alert_files USING btree (reward_id);


--
-- Name: idx_sound_alert_file_username; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_sound_alert_file_username ON public.sound_alert_files USING btree (username);


--
-- Name: idx_sound_alert_files_is_system; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_sound_alert_files_is_system ON public.sound_alert_files USING btree (is_system_file) WHERE (is_system_file = true);


--
-- Name: idx_sound_alert_files_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_sound_alert_files_user_id ON public.sound_alert_files USING btree (user_id);


--
-- Name: idx_sound_alert_history_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_sound_alert_history_channel ON public.sound_alert_history USING btree (channel_name);


--
-- Name: idx_sound_alert_history_channel_date; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_sound_alert_history_channel_date ON public.sound_alert_history USING btree (channel_name, redeemed_at);


--
-- Name: idx_sound_alert_history_date; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_sound_alert_history_date ON public.sound_alert_history USING btree (redeemed_at);


--
-- Name: idx_sound_alert_history_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_sound_alert_history_user_id ON public.sound_alert_history USING btree (user_id);


--
-- Name: idx_sound_alert_reward_files_media_file; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_sound_alert_reward_files_media_file ON public.sound_alert_reward_files USING btree (media_file_id);


--
-- Name: idx_speak_chat_config_history_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_speak_chat_config_history_user ON public.speak_chat_config_history USING btree (user_id, created_at DESC);


--
-- Name: idx_speak_chat_usage_log_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_speak_chat_usage_log_user ON public.speak_chat_usage_log USING btree (user_id, created_at DESC);


--
-- Name: idx_supporter_payments_captured; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_supporter_payments_captured ON public.supporter_payments USING btree (captured_at);


--
-- Name: idx_supporter_payments_invoice_status; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_supporter_payments_invoice_status ON public.supporter_payments USING btree (invoice_status) WHERE ((invoice_status IS NOT NULL) AND ((invoice_status)::text <> 'ACCEPTED'::text));


--
-- Name: idx_supporter_payments_order; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX idx_supporter_payments_order ON public.supporter_payments USING btree (paypal_order_id) WHERE (paypal_order_id IS NOT NULL);


--
-- Name: idx_supporter_payments_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_supporter_payments_user ON public.supporter_payments USING btree (user_id);


--
-- Name: idx_system_admins_role; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_system_admins_role ON public.system_admins USING btree (role);


--
-- Name: idx_system_admins_username; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_system_admins_username ON public.system_admins USING btree (username);


--
-- Name: idx_tier_expires; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tier_expires ON public.user_subscription_tiers USING btree (tier_expires_at);


--
-- Name: idx_tier_feature_key; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tier_feature_key ON public.tier_features USING btree (feature_key);


--
-- Name: idx_tier_feature_tier; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tier_feature_tier ON public.tier_features USING btree (tier);


--
-- Name: idx_tier_history_date; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tier_history_date ON public.tier_history USING btree (changed_at);


--
-- Name: idx_tier_history_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tier_history_user ON public.tier_history USING btree (user_id);


--
-- Name: idx_tier_source; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tier_source ON public.user_subscription_tiers USING btree (source);


--
-- Name: idx_timer_active; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_active ON public.timers USING btree (is_active);


--
-- Name: idx_timer_backup_channel_date; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_backup_channel_date ON public.timer_session_backups USING btree (channel_name, created_at DESC);


--
-- Name: idx_timer_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_channel ON public.timers USING btree (channel_name);


--
-- Name: idx_timer_channel_active; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_channel_active ON public.timers USING btree (channel_name, is_active);


--
-- Name: idx_timer_config_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_config_channel ON public.timer_configs USING btree (channel_name);


--
-- Name: idx_timer_config_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_config_user ON public.timer_configs USING btree (user_id);


--
-- Name: idx_timer_configs_backup_tiers_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_configs_backup_tiers_user_id ON public.timer_configs_backup_tiers USING btree (user_id);


--
-- Name: idx_timer_event_log_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_event_log_channel ON public.timer_event_logs USING btree (channel_name);


--
-- Name: idx_timer_event_log_channel_date; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_event_log_channel_date ON public.timer_event_logs USING btree (channel_name, occurred_at);


--
-- Name: idx_timer_event_log_date; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_event_log_date ON public.timer_event_logs USING btree (occurred_at);


--
-- Name: idx_timer_event_log_session; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_event_log_session ON public.timer_event_logs USING btree (timer_session_id);


--
-- Name: idx_timer_event_log_type; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_event_log_type ON public.timer_event_logs USING btree (event_type);


--
-- Name: idx_timer_happyhour_enabled; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_happyhour_enabled ON public.timer_happyhour USING btree (user_id, enabled);


--
-- Name: idx_timer_happyhour_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_happyhour_user_id ON public.timer_happyhour USING btree (user_id);


--
-- Name: idx_timer_manual_happyhour_expires; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_manual_happyhour_expires ON public.timer_manual_happyhour USING btree (expires_at);


--
-- Name: idx_timer_media_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_media_channel ON public.timer_media_files USING btree (channel_name);


--
-- Name: idx_timer_media_channel_type; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_media_channel_type ON public.timer_media_files USING btree (channel_name, file_type);


--
-- Name: idx_timer_media_files_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_media_files_user_id ON public.timer_media_files USING btree (user_id);


--
-- Name: idx_timer_media_type; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_media_type ON public.timer_media_files USING btree (file_type);


--
-- Name: idx_timer_priority; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_priority ON public.timers USING btree (priority);


--
-- Name: idx_timer_schedules_enabled; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_schedules_enabled ON public.timer_schedules USING btree (enabled);


--
-- Name: idx_timer_schedules_time; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_schedules_time ON public.timer_schedules USING btree (start_time, end_time);


--
-- Name: idx_timer_schedules_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_schedules_user_id ON public.timer_schedules USING btree (user_id);


--
-- Name: idx_timer_session_backups_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_session_backups_user_id ON public.timer_session_backups USING btree (user_id);


--
-- Name: idx_timer_session_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_session_channel ON public.timer_sessions USING btree (channel_name);


--
-- Name: idx_timer_session_channel_start; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_session_channel_start ON public.timer_sessions USING btree (channel_name, started_at);


--
-- Name: idx_timer_session_start; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_session_start ON public.timer_sessions USING btree (started_at);


--
-- Name: idx_timer_sessions_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_sessions_user_id ON public.timer_sessions USING btree (user_id);


--
-- Name: idx_timer_state_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_state_channel ON public.timer_states USING btree (channel_name);


--
-- Name: idx_timer_state_current_session; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_state_current_session ON public.timer_states USING btree (current_session_id);


--
-- Name: idx_timer_state_status; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_state_status ON public.timer_states USING btree (status);


--
-- Name: idx_timer_states_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_states_user_id ON public.timer_states USING btree (user_id);


--
-- Name: idx_timer_templates_updated_at; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_templates_updated_at ON public.timer_templates USING btree (updated_at);


--
-- Name: idx_timer_templates_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timer_templates_user_id ON public.timer_templates USING btree (user_id);


--
-- Name: idx_timer_templates_user_name_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX idx_timer_templates_user_name_t ON public.timer_templates USING btree (tenant_id, user_id, name);


--
-- Name: idx_timers_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_timers_user_id ON public.timers USING btree (user_id);


--
-- Name: idx_tips_config_channel_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX idx_tips_config_channel_t ON public.tips_configs USING btree (tenant_id, channel_name);


--
-- Name: idx_tips_config_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tips_config_user ON public.tips_configs USING btree (user_id);


--
-- Name: idx_tips_history_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tips_history_channel ON public.tips_history USING btree (channel_name);


--
-- Name: idx_tips_history_channel_date; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tips_history_channel_date ON public.tips_history USING btree (channel_name, donated_at);


--
-- Name: idx_tips_history_date; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tips_history_date ON public.tips_history USING btree (donated_at);


--
-- Name: idx_tips_history_transaction; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tips_history_transaction ON public.tips_history USING btree (paypal_transaction_id);


--
-- Name: idx_tips_history_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tips_history_user_id ON public.tips_history USING btree (user_id);


--
-- Name: idx_title_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_title_channel ON public.title_history USING btree (channel_login);


--
-- Name: idx_title_date; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_title_date ON public.title_history USING btree (changed_at);


--
-- Name: idx_title_history_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_title_history_user_id ON public.title_history USING btree (user_id);


--
-- Name: idx_tournament_divisions_edition; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tournament_divisions_edition ON public.tournament_divisions USING btree (tournament_edition_id);


--
-- Name: idx_tournament_editions_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tournament_editions_channel ON public.tournament_editions USING btree (channel_owner_id);


--
-- Name: idx_tournament_editions_status; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tournament_editions_status ON public.tournament_editions USING btree (channel_owner_id, status);


--
-- Name: idx_tournament_fortnite_files_edition; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tournament_fortnite_files_edition ON public.tournament_fortnite_files USING btree (tournament_edition_id);


--
-- Name: idx_tournament_fortnite_group_teams_team; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tournament_fortnite_group_teams_team ON public.tournament_fortnite_group_teams USING btree (team_id);


--
-- Name: idx_tournament_fortnite_groups_edition; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tournament_fortnite_groups_edition ON public.tournament_fortnite_groups USING btree (tournament_edition_id, sort_order);


--
-- Name: idx_tournament_fortnite_reports_team; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tournament_fortnite_reports_team ON public.tournament_fortnite_reports USING btree (game_id, team_id);


--
-- Name: idx_tournament_fortnite_result_audit_edition; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tournament_fortnite_result_audit_edition ON public.tournament_fortnite_result_audit USING btree (tournament_edition_id, created_at);


--
-- Name: idx_tournament_fortnite_sessions_edition; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tournament_fortnite_sessions_edition ON public.tournament_fortnite_sessions USING btree (tournament_edition_id, sort_order);


--
-- Name: idx_tournament_lp_snapshots_participant; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tournament_lp_snapshots_participant ON public.tournament_lp_snapshots USING btree (tournament_participant_id, occurred_at);


--
-- Name: idx_tournament_matches_edition; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tournament_matches_edition ON public.tournament_matches USING btree (tournament_edition_id, round_number);


--
-- Name: idx_tournament_participants_discord; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tournament_participants_discord ON public.tournament_participants USING btree (discord_user_id);


--
-- Name: idx_tournament_participants_edition; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tournament_participants_edition ON public.tournament_participants USING btree (tournament_edition_id);


--
-- Name: idx_tournament_participants_status; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tournament_participants_status ON public.tournament_participants USING btree (tournament_edition_id, status);


--
-- Name: idx_tournament_prize_tiers_edition; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tournament_prize_tiers_edition ON public.tournament_prize_tiers USING btree (tournament_edition_id, sort_order);


--
-- Name: idx_tournament_punishment_types_edition; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tournament_punishment_types_edition ON public.tournament_punishment_types USING btree (tournament_edition_id);


--
-- Name: idx_tournament_shell_events_edition; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tournament_shell_events_edition ON public.tournament_shell_events USING btree (tournament_edition_id, created_at DESC);


--
-- Name: idx_tournament_shell_events_source; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tournament_shell_events_source ON public.tournament_shell_events USING btree (source_participant_id);


--
-- Name: idx_tournament_shell_events_target; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tournament_shell_events_target ON public.tournament_shell_events USING btree (target_participant_id);


--
-- Name: idx_tournament_shell_triggers_edition; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tournament_shell_triggers_edition ON public.tournament_shell_triggers USING btree (tournament_edition_id, is_active);


--
-- Name: idx_tournament_sponsors_edition; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tournament_sponsors_edition ON public.tournament_sponsors USING btree (tournament_edition_id, status);


--
-- Name: idx_tournament_teams_edition; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tournament_teams_edition ON public.tournament_teams USING btree (tournament_edition_id);


--
-- Name: idx_tournament_win_conditions_edition; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tournament_win_conditions_edition ON public.tournament_win_conditions USING btree (tournament_edition_id, is_active);


--
-- Name: idx_tts_credit_balances_user_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX idx_tts_credit_balances_user_t ON public.tts_credit_balances USING btree (tenant_id, user_id);


--
-- Name: idx_tts_credit_ledger_external; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX idx_tts_credit_ledger_external ON public.tts_credit_ledger USING btree (gateway, external_id) WHERE (external_id IS NOT NULL);


--
-- Name: idx_tts_credit_ledger_feature; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tts_credit_ledger_feature ON public.tts_credit_ledger USING btree (feature, created_at DESC);


--
-- Name: idx_tts_credit_ledger_user_date; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tts_credit_ledger_user_date ON public.tts_credit_ledger USING btree (user_id, created_at DESC);


--
-- Name: idx_tts_hash; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tts_hash ON public.tts_cache_entries USING btree (hash);


--
-- Name: idx_tts_last_used; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tts_last_used ON public.tts_cache_entries USING btree (last_used_at);


--
-- Name: idx_tts_voice; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_tts_voice ON public.tts_cache_entries USING btree (voice_id, engine);


--
-- Name: idx_ual_card; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_ual_card ON public.upgrade_attempt_log USING btree (card_id);


--
-- Name: idx_ual_owner; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_ual_owner ON public.upgrade_attempt_log USING btree (owner_account_id);


--
-- Name: idx_user_achievements_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_user_achievements_user ON public.user_achievements USING btree (guild_id, user_id);


--
-- Name: idx_user_coins_economy_status; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_user_coins_economy_status ON public.user_coins USING btree (economy_status);


--
-- Name: idx_user_coins_user_id_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX idx_user_coins_user_id_t ON public.user_coins USING btree (tenant_id, user_id);


--
-- Name: idx_user_fortnite_sprites_sprite_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_user_fortnite_sprites_sprite_id ON public.user_fortnite_sprites USING btree (sprite_id);


--
-- Name: idx_user_fortnite_sprites_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_user_fortnite_sprites_user_id ON public.user_fortnite_sprites USING btree (user_id);


--
-- Name: idx_user_riot_accounts_account_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_user_riot_accounts_account_id ON public.user_riot_accounts USING btree (account_id);


--
-- Name: idx_user_riot_accounts_puuid_verified; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX idx_user_riot_accounts_puuid_verified ON public.user_riot_accounts USING btree (puuid) WHERE (verified_at IS NOT NULL);


--
-- Name: idx_user_strike_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_user_strike_channel ON public.user_strikes USING btree (channel_name);


--
-- Name: idx_user_strikes_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_user_strikes_user_id ON public.user_strikes USING btree (user_id);


--
-- Name: idx_user_tier; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_user_tier ON public.user_subscription_tiers USING btree (tier);


--
-- Name: idx_user_xp_leaderboard; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_user_xp_leaderboard ON public.user_xp USING btree (guild_id, level DESC, xp DESC);


--
-- Name: idx_user_xp_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_user_xp_user_id ON public.user_xp USING btree (user_id);


--
-- Name: idx_username_history_changed_at; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_username_history_changed_at ON public.username_history USING btree (changed_at DESC);


--
-- Name: idx_username_history_old_login; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_username_history_old_login ON public.username_history USING btree (old_login);


--
-- Name: idx_username_history_user_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_username_history_user_id ON public.username_history USING btree (user_id);


--
-- Name: idx_users_account_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_users_account_id ON public.users USING btree (account_id);


--
-- Name: idx_users_auth_provider; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_users_auth_provider ON public.users USING btree (auth_provider);


--
-- Name: idx_users_preferred_language; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_users_preferred_language ON public.users USING btree (preferred_language);


--
-- Name: idx_users_referral_code; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX idx_users_referral_code ON public.users USING btree (referral_code) WHERE (referral_code IS NOT NULL);


--
-- Name: idx_wheel_deliveries_pending; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_wheel_deliveries_pending ON public.wheel_pending_deliveries USING btree (wheel_id) WHERE ((status)::text = 'pending'::text);


--
-- Name: idx_wheel_deliveries_wheel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_wheel_deliveries_wheel ON public.wheel_pending_deliveries USING btree (wheel_id, status);


--
-- Name: idx_wheel_raffle_entries_pool; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_wheel_raffle_entries_pool ON public.wheel_raffle_entries USING btree (wheel_id) WHERE (has_won = false);


--
-- Name: idx_wheel_raffle_entries_wheel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_wheel_raffle_entries_wheel ON public.wheel_raffle_entries USING btree (wheel_id);


--
-- Name: idx_wheel_segments_wheel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_wheel_segments_wheel ON public.wheel_segments USING btree (wheel_id);


--
-- Name: idx_wheel_segments_wheel_order; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_wheel_segments_wheel_order ON public.wheel_segments USING btree (wheel_id, display_order);


--
-- Name: idx_wheel_spins_recent; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_wheel_spins_recent ON public.wheel_spins USING btree (wheel_id, created_at DESC);


--
-- Name: idx_wheel_spins_spinner; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_wheel_spins_spinner ON public.wheel_spins USING btree (spinner_login);


--
-- Name: idx_wheel_spins_status; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_wheel_spins_status ON public.wheel_spins USING btree (delivery_status) WHERE ((delivery_status)::text <> 'delivered'::text);


--
-- Name: idx_wheel_spins_wheel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_wheel_spins_wheel ON public.wheel_spins USING btree (wheel_id, created_at DESC);


--
-- Name: idx_wheel_wallet_sources_wheel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_wheel_wallet_sources_wheel ON public.wheel_wallet_sources USING btree (wheel_id);


--
-- Name: idx_wheel_wallets_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_wheel_wallets_channel ON public.wheel_wallets USING btree (channel_id);


--
-- Name: idx_wheel_wallets_viewer; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_wheel_wallets_viewer ON public.wheel_wallets USING btree (viewer_user_id);


--
-- Name: idx_wheels_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_wheels_channel ON public.wheels USING btree (channel_id);


--
-- Name: idx_xp_achievements_guild; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_xp_achievements_guild ON public.xp_achievements USING btree (guild_id, achievement_key);


--
-- Name: idx_xp_boosts_guild_active; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_xp_boosts_guild_active ON public.xp_boosts USING btree (guild_id, is_active, expires_at);


--
-- Name: idx_xp_roles_guild_level; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_xp_roles_guild_level ON public.xp_roles USING btree (guild_id, level_required);


--
-- Name: idx_xp_seasonal_leaderboard; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_xp_seasonal_leaderboard ON public.xp_seasonal USING btree (guild_id, year_month, xp_gained DESC);


--
-- Name: idx_xp_store_items_guild; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_xp_store_items_guild ON public.xp_store_items USING btree (guild_id, enabled);


--
-- Name: idx_xp_store_purchases_guild; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_xp_store_purchases_guild ON public.xp_store_purchases USING btree (guild_id, user_id);


--
-- Name: idx_xp_transactions_created; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_xp_transactions_created ON public.xp_transactions USING btree (created_at DESC);


--
-- Name: idx_xp_transactions_user_guild; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX idx_xp_transactions_user_guild ON public.xp_transactions USING btree (guild_id, user_id, created_at DESC);


--
-- Name: ix_account_link_events_account; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_account_link_events_account ON public.account_link_events USING btree (tenant_id, account_id, id DESC);


--
-- Name: ix_admin_mod_actions_created; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_admin_mod_actions_created ON public.admin_mod_actions USING btree (created_at DESC);


--
-- Name: ix_buyer_recovery_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_buyer_recovery_user ON public.tenant_buyer_recovery_codes USING btree (tenant_id, user_id);


--
-- Name: ix_call_applications_origin; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_call_applications_origin ON public.tournament_call_applications USING btree (origin) WHERE ((origin)::text <> 'form'::text);


--
-- Name: ix_call_applications_review; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_call_applications_review ON public.tournament_call_applications USING btree (kind, status, created_at, id);


--
-- Name: ix_call_applications_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_call_applications_user ON public.tournament_call_applications USING btree (user_id);


--
-- Name: ix_call_contribution_events; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_call_contribution_events ON public.tournament_call_contribution_events USING btree (contribution_id, id);


--
-- Name: ix_call_contribution_status; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_call_contribution_status ON public.tournament_call_contributions USING btree (status, id);


--
-- Name: ix_call_donation_recovery; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_call_donation_recovery ON public.tournament_call_donation_intents USING btree (state, created_at);


--
-- Name: ix_call_intents_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_call_intents_user ON public.tournament_call_donation_intents USING btree (user_id) WHERE (user_id IS NOT NULL);


--
-- Name: ix_channel_followers_tenant_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_channel_followers_tenant_id ON public.channel_followers USING btree (tenant_id);


--
-- Name: ix_channels_login; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_channels_login ON public.channels USING btree (lower((login)::text));


--
-- Name: ix_channels_tenant; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_channels_tenant ON public.channels USING btree (tenant_id);


--
-- Name: ix_chat_messages_tenant_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_chat_messages_tenant_id ON public.chat_messages USING btree (tenant_id);


--
-- Name: ix_credential_access_log_tenant_at; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_credential_access_log_tenant_at ON public.credential_access_log USING btree (tenant_id, at DESC);


--
-- Name: ix_credit_purchases_invoice; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_credit_purchases_invoice ON public.credit_purchases USING btree (invoice_status) WHERE (invoice_status = 'PENDING'::text);


--
-- Name: ix_credit_purchases_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_credit_purchases_user ON public.credit_purchases USING btree (user_id, created_at DESC);


--
-- Name: ix_desktop_devices_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_desktop_devices_user ON public.desktop_devices USING btree (user_id);


--
-- Name: ix_discord_design_templates_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_discord_design_templates_user ON public.discord_design_templates USING btree (tenant_id, user_id);


--
-- Name: ix_discord_template_publications_status; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_discord_template_publications_status ON public.discord_template_publications USING btree (tenant_id, status);


--
-- Name: ix_discord_member_actions_guild; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_discord_member_actions_guild ON public.discord_member_actions USING btree (tenant_id, guild_id, id DESC);


--
-- Name: ix_discord_server_applies_guild; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_discord_server_applies_guild ON public.discord_server_applies USING btree (tenant_id, guild_id, id DESC);


--
-- Name: ix_entitlement_events_tenant_at; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_entitlement_events_tenant_at ON public.entitlement_events USING btree (tenant_id, at DESC);


--
-- Name: ix_fixed_costs_range; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_fixed_costs_range ON public.fixed_costs USING btree (starts_on, ends_on);


--
-- Name: ix_follower_history_tenant_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_follower_history_tenant_id ON public.follower_history USING btree (tenant_id);


--
-- Name: ix_game_series_members_status; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_game_series_members_status ON public.game_series_members USING btree (tenant_id, series_id, status, requested_at);


--
-- Name: ix_game_series_owner; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_game_series_owner ON public.game_series USING btree (tenant_id, channel_owner_id, status);


--
-- Name: ix_gift_tree_events_name; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_gift_tree_events_name ON public.gift_tree_events USING btree (tenant_id, lower((channel_name)::text), year);


--
-- Name: ix_gift_tree_gifts_donor; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_gift_tree_gifts_donor ON public.gift_tree_gifts USING btree (event_id, donor_platform, donor_user_id);


--
-- Name: ix_gift_tree_gifts_event; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_gift_tree_gifts_event ON public.gift_tree_gifts USING btree (event_id, status, day);


--
-- Name: ix_gift_tree_gifts_notified; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_gift_tree_gifts_notified ON public.gift_tree_gifts USING btree (notified_at) WHERE ((notify_status)::text = 'sent'::text);


--
-- Name: ix_gift_tree_gifts_notify; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_gift_tree_gifts_notify ON public.gift_tree_gifts USING btree (opened_at) WHERE ((notify_email IS NOT NULL) AND (notify_status IS NULL) AND ((status)::text = 'opened'::text));


--
-- Name: ix_integration_request_votes_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_integration_request_votes_user ON public.integration_request_votes USING btree (user_id, created_at);


--
-- Name: ix_integration_requests_catalog; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_integration_requests_catalog ON public.integration_requests USING btree (catalog_id) WHERE (catalog_id IS NOT NULL);


--
-- Name: ix_integration_requests_list; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_integration_requests_list ON public.integration_requests USING btree (status, created_at DESC) WHERE ((hidden = false) AND (merged_into IS NULL));


--
-- Name: ix_integration_requests_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_integration_requests_user ON public.integration_requests USING btree (user_id, created_at);


--
-- Name: ix_live_translation_sessions_user_started; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_live_translation_sessions_user_started ON public.live_translation_sessions USING btree (user_id, started_at DESC);


--
-- Name: ix_mercadopago_connections_mp_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_mercadopago_connections_mp_user ON public.mercadopago_connections USING btree (mp_user_id);


--
-- Name: ix_mercadopago_payments_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_mercadopago_payments_channel ON public.mercadopago_payments USING btree (tenant_id, channel_owner_id, created_at DESC);


--
-- Name: ix_personal_page_appeals_review; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_personal_page_appeals_review ON public.personal_page_handle_appeals USING btree (status, created_at, id);


--
-- Name: ix_personal_page_history_handle; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_personal_page_history_handle ON public.personal_page_handle_history USING btree (handle, valid_until);


--
-- Name: ix_personal_page_history_page; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_personal_page_history_page ON public.personal_page_handle_history USING btree (page_id);


--
-- Name: ix_personal_page_reports_reporter; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_personal_page_reports_reporter ON public.personal_page_reports USING btree (reporter_user_id, created_at);


--
-- Name: ix_personal_page_reports_review; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_personal_page_reports_review ON public.personal_page_reports USING btree (status, created_at, id);


--
-- Name: ix_platform_billing_emails_sent; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_platform_billing_emails_sent ON public.platform_billing_emails USING btree (sent_at);


--
-- Name: ix_platform_signups_email; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_platform_signups_email ON public.platform_signups USING btree (email, created_at DESC);


--
-- Name: ix_platform_signups_ip; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_platform_signups_ip ON public.platform_signups USING btree (ip_hash, created_at DESC);


--
-- Name: ix_platform_signups_token; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_platform_signups_token ON public.platform_signups USING btree (token_hash);


--
-- Name: ix_platform_waitlist_emails_sent; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_platform_waitlist_emails_sent ON public.platform_waitlist_emails USING btree (sent_at);


--
-- Name: ix_platform_waitlist_ip; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_platform_waitlist_ip ON public.platform_waitlist USING btree (ip_hash, created_at);


--
-- Name: ix_platform_waitlist_token; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_platform_waitlist_token ON public.platform_waitlist USING btree (confirm_token_hash) WHERE ((confirm_token_hash)::text <> ''::text);


--
-- Name: ix_platform_webhook_events_received; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_platform_webhook_events_received ON public.platform_webhook_events USING btree (received_at);


--
-- Name: ix_player_queue_designs_owner; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_player_queue_designs_owner ON public.player_queue_designs USING btree (tenant_id, channel_owner_id);


--
-- Name: ix_player_queue_entries_active; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_player_queue_entries_active ON public.player_queue_entries USING btree (tenant_id, channel_owner_id, status, sort_key);


--
-- Name: ix_player_queue_entries_redemption; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_player_queue_entries_redemption ON public.player_queue_entries USING btree (tenant_id, redemption_state) WHERE ((redemption_state)::text = ANY ((ARRAY['fulfill'::character varying, 'refund'::character varying])::text[]));


--
-- Name: ix_player_queue_modes_owner; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_player_queue_modes_owner ON public.player_queue_modes USING btree (tenant_id, channel_owner_id);


--
-- Name: ix_player_queue_plays_time; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_player_queue_plays_time ON public.player_queue_plays USING btree (tenant_id, channel_owner_id, played_at);


--
-- Name: ix_player_queue_plays_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_player_queue_plays_user ON public.player_queue_plays USING btree (tenant_id, channel_owner_id, platform, platform_user_id, match_number DESC);


--
-- Name: ix_promo_own_card_counts_user_day; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_promo_own_card_counts_user_day ON public.promo_own_card_counts USING btree (user_id, day);


--
-- Name: ix_promo_own_cards_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_promo_own_cards_user ON public.promo_own_cards USING btree (user_id);


--
-- Name: ix_promo_own_templates_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_promo_own_templates_user ON public.promo_own_templates USING btree (user_id);


--
-- Name: ix_promo_pieces_status; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_promo_pieces_status ON public.promo_pieces USING btree (status, sort_order);


--
-- Name: ix_promo_view_counts_user_day; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_promo_view_counts_user_day ON public.promo_view_counts USING btree (user_id, day);


--
-- Name: ix_sound_alert_history_tenant_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_sound_alert_history_tenant_id ON public.sound_alert_history USING btree (tenant_id);


--
-- Name: ix_sound_board_bits_transactions_owner; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_sound_board_bits_transactions_owner ON public.sound_board_bits_transactions USING btree (tenant_id, channel_owner_id, created_at DESC);


--
-- Name: ix_sound_board_button_effects_sound; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_sound_board_button_effects_sound ON public.sound_board_button_effects USING btree (tenant_id, sound_id);


--
-- Name: ix_sound_board_button_media_button; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_sound_board_button_media_button ON public.sound_board_button_media USING btree (tenant_id, button_id);


--
-- Name: ix_sound_board_button_media_sound; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_sound_board_button_media_sound ON public.sound_board_button_media USING btree (tenant_id, sound_id);


--
-- Name: ix_sound_board_buttons_board; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_sound_board_buttons_board ON public.sound_board_buttons USING btree (tenant_id, board_id, sort_order);


--
-- Name: ix_sound_board_buttons_command; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_sound_board_buttons_command ON public.sound_board_buttons USING btree (tenant_id, channel_owner_id, command) WHERE (command IS NOT NULL);


--
-- Name: ix_sound_board_buttons_owner; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_sound_board_buttons_owner ON public.sound_board_buttons USING btree (tenant_id, channel_owner_id);


--
-- Name: ix_sound_board_plays_button; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_sound_board_plays_button ON public.sound_board_plays USING btree (tenant_id, button_id, created_at DESC);


--
-- Name: ix_sound_board_plays_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_sound_board_plays_channel ON public.sound_board_plays USING btree (tenant_id, channel_owner_id, created_at DESC);


--
-- Name: ix_sound_board_plays_sound; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_sound_board_plays_sound ON public.sound_board_plays USING btree (tenant_id, sound_id);


--
-- Name: ix_sound_board_queue_events_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_sound_board_queue_events_channel ON public.sound_board_queue_events USING btree (tenant_id, channel_owner_id, created_at DESC);


--
-- Name: ix_sound_board_redemptions_open; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_sound_board_redemptions_open ON public.sound_board_redemptions USING btree (tenant_id, due_at) WHERE (((state)::text = ANY ((ARRAY['waiting'::character varying, 'sent'::character varying])::text[])) OR ((points)::text = ANY ((ARRAY['fulfill'::character varying, 'refund'::character varying])::text[])));


--
-- Name: ix_sound_board_redemptions_owner; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_sound_board_redemptions_owner ON public.sound_board_redemptions USING btree (tenant_id, channel_owner_id, created_at DESC);


--
-- Name: ix_sound_boards_owner; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_sound_boards_owner ON public.sound_boards USING btree (tenant_id, channel_owner_id);


--
-- Name: ix_sound_library_notices_dm; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_sound_library_notices_dm ON public.sound_library_notices USING btree (tenant_id, created_at) WHERE ((dm_status)::text = 'pending'::text);


--
-- Name: ix_sound_library_notices_owner; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_sound_library_notices_owner ON public.sound_library_notices USING btree (tenant_id, channel_owner_id, created_at DESC);


--
-- Name: ix_sound_library_reports_email; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_sound_library_reports_email ON public.sound_library_reports USING btree (tenant_id, claimant_email, created_at);


--
-- Name: ix_sound_library_reports_ip; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_sound_library_reports_ip ON public.sound_library_reports USING btree (tenant_id, ip_hash, created_at);


--
-- Name: ix_sound_library_reports_reporter; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_sound_library_reports_reporter ON public.sound_library_reports USING btree (tenant_id, reporter_user_id, created_at) WHERE (reporter_user_id IS NOT NULL);


--
-- Name: ix_sound_library_reports_sound; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_sound_library_reports_sound ON public.sound_library_reports USING btree (tenant_id, sound_id);


--
-- Name: ix_sound_library_reports_status; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_sound_library_reports_status ON public.sound_library_reports USING btree (tenant_id, status, created_at);


--
-- Name: ix_sound_library_sounds_owner; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_sound_library_sounds_owner ON public.sound_library_sounds USING btree (tenant_id, owner_user_id);


--
-- Name: ix_sound_library_sounds_public; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_sound_library_sounds_public ON public.sound_library_sounds USING btree (tenant_id, visibility, status, category);


--
-- Name: ix_stream_chat_activities_tenant_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_stream_chat_activities_tenant_id ON public.stream_chat_activities USING btree (tenant_id);


--
-- Name: ix_tenant_addons_tenant; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_tenant_addons_tenant ON public.tenant_addons USING btree (tenant_id, capability_key);


--
-- Name: ix_tenant_invitations_tenant; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_tenant_invitations_tenant ON public.tenant_invitations USING btree (tenant_id, created_at DESC);


--
-- Name: ix_tenant_invitations_token; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_tenant_invitations_token ON public.tenant_invitations USING btree (token_hash);


--
-- Name: ix_tenant_payments_tenant; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_tenant_payments_tenant ON public.tenant_payments USING btree (tenant_id, created_at DESC);


--
-- Name: ix_tts_fish_user_voices_ref; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_tts_fish_user_voices_ref ON public.tts_fish_user_voices USING btree (reference_id);


--
-- Name: ix_tts_fish_voice_requests_status; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_tts_fish_voice_requests_status ON public.tts_fish_voice_requests USING btree (status, created_at);


--
-- Name: ix_tts_fish_voice_requests_user; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_tts_fish_voice_requests_user ON public.tts_fish_voice_requests USING btree (user_id);


--
-- Name: ix_tts_fish_voices_active; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_tts_fish_voices_active ON public.tts_fish_voices USING btree (active);


--
-- Name: ix_users_tenant_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_users_tenant_id ON public.users USING btree (tenant_id);


--
-- Name: ix_watchtime_adjustments_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_watchtime_adjustments_channel ON public.watchtime_adjustments USING btree (tenant_id, platform, channel_id, id DESC);


--
-- Name: ix_watchtime_streams_month; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_watchtime_streams_month ON public.watchtime_streams USING btree (tenant_id, platform, channel_id, stream_started_at);


--
-- Name: ix_watchtime_streams_rank; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_watchtime_streams_rank ON public.watchtime_streams USING btree (tenant_id, platform, channel_id, stream_id, seconds DESC);


--
-- Name: ix_watchtime_streams_tenant_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_watchtime_streams_tenant_id ON public.watchtime_streams USING btree (tenant_id);


--
-- Name: ix_watchtime_totals_rank; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_watchtime_totals_rank ON public.watchtime_totals USING btree (tenant_id, platform, channel_id, total_seconds DESC);


--
-- Name: ix_watchtime_totals_tenant_id; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_watchtime_totals_tenant_id ON public.watchtime_totals USING btree (tenant_id);


--
-- Name: live_translation_access_user_id_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX live_translation_access_user_id_key_t ON public.live_translation_access USING btree (tenant_id, user_id);


--
-- Name: live_translation_settings_user_id_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX live_translation_settings_user_id_key_t ON public.live_translation_settings USING btree (tenant_id, user_id);


--
-- Name: lol_coach_settings_user_id_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX lol_coach_settings_user_id_key_t ON public.lol_coach_settings USING btree (tenant_id, user_id);


--
-- Name: lol_prediction_bets_prediction_id_viewer_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX lol_prediction_bets_prediction_id_viewer_key_t ON public.lol_prediction_bets USING btree (tenant_id, prediction_id, viewer);


--
-- Name: lol_prediction_points_user_id_viewer_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX lol_prediction_points_user_id_viewer_key_t ON public.lol_prediction_points USING btree (tenant_id, user_id, viewer);


--
-- Name: moderation_command_configs_channel_name_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX moderation_command_configs_channel_name_key_t ON public.moderation_command_configs USING btree (tenant_id, channel_name);


--
-- Name: rank_card_configs_guild_id_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX rank_card_configs_guild_id_key_t ON public.rank_card_configs USING btree (tenant_id, guild_id);


--
-- Name: speak_chat_usage_user_id_year_month_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX speak_chat_usage_user_id_year_month_key_t ON public.speak_chat_usage_backup USING btree (tenant_id, user_id, year, month);


--
-- Name: system_admins_user_id_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX system_admins_user_id_key_t ON public.system_admins USING btree (tenant_id, user_id);


--
-- Name: timer_manual_happyhour_channel_name_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX timer_manual_happyhour_channel_name_key_t ON public.timer_manual_happyhour USING btree (tenant_id, channel_name);


--
-- Name: tournament_blue_shell_rules_tournament_edition_id_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX tournament_blue_shell_rules_tournament_edition_id_key_t ON public.tournament_blue_shell_rules USING btree (tenant_id, tournament_edition_id);


--
-- Name: tournament_fortnite_configs_tournament_edition_id_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX tournament_fortnite_configs_tournament_edition_id_key_t ON public.tournament_fortnite_configs USING btree (tenant_id, tournament_edition_id);


--
-- Name: tournament_fortnite_games_session_id_game_number_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX tournament_fortnite_games_session_id_game_number_key_t ON public.tournament_fortnite_games USING btree (tenant_id, session_id, game_number);


--
-- Name: tournament_fortnite_group_teams_group_id_team_id_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX tournament_fortnite_group_teams_group_id_team_id_key_t ON public.tournament_fortnite_group_teams USING btree (tenant_id, group_id, team_id);


--
-- Name: tournament_fortnite_reports_game_id_participant_id_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX tournament_fortnite_reports_game_id_participant_id_key_t ON public.tournament_fortnite_reports USING btree (tenant_id, game_id, participant_id);


--
-- Name: tournament_fortnite_results_game_id_team_id_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX tournament_fortnite_results_game_id_team_id_key_t ON public.tournament_fortnite_results USING btree (tenant_id, game_id, team_id);


--
-- Name: tournament_fortnite_session_check_session_id_participant_id__t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX tournament_fortnite_session_check_session_id_participant_id__t ON public.tournament_fortnite_session_checkins USING btree (tenant_id, session_id, participant_id);


--
-- Name: tournament_overlay_configs_tournament_participant_id_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX tournament_overlay_configs_tournament_participant_id_key_t ON public.tournament_overlay_configs USING btree (tenant_id, tournament_participant_id);


--
-- Name: tournament_shell_inventories_tournament_participant_id_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX tournament_shell_inventories_tournament_participant_id_key_t ON public.tournament_shell_inventories USING btree (tenant_id, tournament_participant_id);


--
-- Name: uk_timer_config_channel_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uk_timer_config_channel_t ON public.timer_configs USING btree (tenant_id, channel_name);


--
-- Name: unique_channel_user_chat_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX unique_channel_user_chat_t ON public.stream_chat_activities USING btree (tenant_id, channel_id, user_id);


--
-- Name: unique_event_cooldown_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX unique_event_cooldown_t ON public.timer_event_cooldowns USING btree (tenant_id, channel_name, event_type, user_id);


--
-- Name: unique_follow_alert_channel_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX unique_follow_alert_channel_t ON public.follow_alert_configs USING btree (tenant_id, channel_name);


--
-- Name: uq_call_donation_charge; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_call_donation_charge ON public.tournament_call_donation_intents USING btree (charge_id) WHERE ((charge_id)::text <> ''::text);


--
-- Name: uq_call_payment_reference; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_call_payment_reference ON public.tournament_call_contributions USING btree (payment_reference) WHERE ((payment_reference)::text <> ''::text);


--
-- Name: uq_channel_bot_entries_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_channel_bot_entries_t ON public.channel_bot_entries USING btree (tenant_id, user_id, platform, username);


--
-- Name: uq_channel_emote_reports_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_channel_emote_reports_t ON public.channel_emote_reports USING btree (tenant_id, emote_id, reporter_user_id);


--
-- Name: uq_channel_emote_settings_user_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_channel_emote_settings_user_t ON public.channel_emote_settings USING btree (tenant_id, user_id);


--
-- Name: uq_channel_emote_uploaders_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_channel_emote_uploaders_t ON public.channel_emote_uploaders USING btree (tenant_id, user_id, platform, login);


--
-- Name: uq_channel_emotes_live_name_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_channel_emotes_live_name_t ON public.channel_emotes USING btree (tenant_id, user_id, lower((name)::text)) WHERE ((status)::text = ANY (ARRAY[('pending'::character varying)::text, ('approved'::character varying)::text, ('hidden'::character varying)::text]));


--
-- Name: uq_chat_overlay_configs_user_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_chat_overlay_configs_user_t ON public.chat_overlay_configs USING btree (tenant_id, user_id);


--
-- Name: uq_clip_cmd_history_clip_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_clip_cmd_history_clip_t ON public.clip_command_history USING btree (tenant_id, user_id, clip_id) WHERE (clip_id IS NOT NULL);


--
-- Name: uq_clip_command_blocks_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_clip_command_blocks_t ON public.clip_command_blocks USING btree (tenant_id, user_id, twitch_user_id);


--
-- Name: uq_clip_command_configs_user_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_clip_command_configs_user_t ON public.clip_command_configs USING btree (tenant_id, user_id);


--
-- Name: uq_cmd_counters_userid_cmd_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_cmd_counters_userid_cmd_t ON public.command_counters USING btree (tenant_id, user_id, command_name);


--
-- Name: uq_cmd_uses_userid_cmd_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_cmd_uses_userid_cmd_t ON public.command_uses USING btree (tenant_id, user_id, command_name);


--
-- Name: uq_custom_commands_userid_cmd_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_custom_commands_userid_cmd_t ON public.custom_commands USING btree (tenant_id, user_id, command_name);


--
-- Name: uq_decatron_ai_config_userid_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_decatron_ai_config_userid_t ON public.decatron_ai_channel_config USING btree (tenant_id, user_id);


--
-- Name: uq_decatron_ai_permissions_userid_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_decatron_ai_permissions_userid_t ON public.decatron_ai_channel_permissions USING btree (tenant_id, user_id);


--
-- Name: uq_discord_member_actions_running; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_discord_member_actions_running ON public.discord_member_actions USING btree (tenant_id, guild_id) WHERE ((status)::text = 'running'::text);


--
-- Name: uq_discord_member_actions_undo; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_discord_member_actions_undo ON public.discord_member_actions USING btree (undo_of) WHERE (undo_of IS NOT NULL);


--
-- Name: uq_discord_server_applies_running; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_discord_server_applies_running ON public.discord_server_applies USING btree (tenant_id, guild_id) WHERE ((status)::text = 'running'::text);


--
-- Name: uq_discord_template_bindings_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_discord_template_bindings_t ON public.discord_template_bindings USING btree (tenant_id, guild_id, template_key, object_key);


--
-- Name: uq_event_alerts_user_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_event_alerts_user_t ON public.event_alerts_configs USING btree (tenant_id, user_id);


--
-- Name: uq_gacha_achievement_userid_code_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_gacha_achievement_userid_code_t ON public.gacha_achievements USING btree (tenant_id, user_id, code) WHERE (user_id IS NOT NULL);


--
-- Name: uq_gacha_cmd_alias_userid_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_gacha_cmd_alias_userid_t ON public.gacha_command_aliases USING btree (tenant_id, user_id, alias);


--
-- Name: uq_gacha_cmd_config_userid_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_gacha_cmd_config_userid_t ON public.gacha_command_configs USING btree (tenant_id, user_id, command);


--
-- Name: uq_gacha_integration_userid_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_gacha_integration_userid_t ON public.gacha_integration_configs USING btree (tenant_id, user_id);


--
-- Name: uq_gacha_overlay_userid_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_gacha_overlay_userid_t ON public.gacha_overlay_configs USING btree (tenant_id, user_id);


--
-- Name: uq_gacha_participant_userid_name_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_gacha_participant_userid_name_t ON public.gacha_participants USING btree (tenant_id, user_id, name);


--
-- Name: uq_gacha_preference_userid_item_part_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_gacha_preference_userid_item_part_t ON public.gacha_preferences USING btree (tenant_id, user_id, item_id, participant_id);


--
-- Name: uq_gacha_rarity_userid_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_gacha_rarity_userid_t ON public.gacha_rarity_configs USING btree (tenant_id, user_id, rarity);


--
-- Name: uq_gacha_restriction_userid_item_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_gacha_restriction_userid_item_t ON public.gacha_item_restrictions USING btree (tenant_id, user_id, item_id);


--
-- Name: uq_gacha_sound_userid_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_gacha_sound_userid_t ON public.gacha_sound_configs USING btree (tenant_id, user_id);


--
-- Name: uq_gacha_user_achievement_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_gacha_user_achievement_t ON public.gacha_user_achievements USING btree (tenant_id, participant_id, achievement_id);


--
-- Name: uq_gacha_viewer_user_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_gacha_viewer_user_t ON public.gacha_viewer_settings USING btree (tenant_id, user_id);


--
-- Name: uq_gacha_wishlist_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_gacha_wishlist_t ON public.gacha_wishlists USING btree (tenant_id, participant_id, item_id);


--
-- Name: uq_global_emote_requests_pending_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_global_emote_requests_pending_t ON public.global_emote_requests USING btree (tenant_id, login) WHERE ((status)::text = 'pending'::text);


--
-- Name: uq_global_emotes_name; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_global_emotes_name ON public.global_emotes USING btree (lower((name)::text)) WHERE ((status)::text <> 'removed'::text);


--
-- Name: uq_micro_game_userid_cmd_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_micro_game_userid_cmd_t ON public.micro_game_commands USING btree (tenant_id, user_id, short_command);


--
-- Name: uq_moderation_filter_channel_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_moderation_filter_channel_key_t ON public.moderation_filters USING btree (tenant_id, channel_name, filter_key);


--
-- Name: uq_multiview_layouts_owner_name_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_multiview_layouts_owner_name_t ON public.multiview_layouts USING btree (tenant_id, owner_user_id, lower((name)::text));


--
-- Name: uq_personal_page_appeals_pending; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_personal_page_appeals_pending ON public.personal_page_handle_appeals USING btree (requester_channel_user_id, handle) WHERE ((status)::text = 'pending'::text);


--
-- Name: uq_personal_page_reports_open; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_personal_page_reports_open ON public.personal_page_reports USING btree (page_id, reporter_user_id) WHERE ((status)::text = 'open'::text);


--
-- Name: uq_public_command_overrides_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_public_command_overrides_key_t ON public.public_command_overrides USING btree (tenant_id, user_id, category, command_key);


--
-- Name: uq_raffle_participant_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_raffle_participant_t ON public.raffle_participants USING btree (tenant_id, raffle_id, username);


--
-- Name: uq_raffle_winner_position_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_raffle_winner_position_t ON public.raffle_winners USING btree (tenant_id, raffle_id, "position");


--
-- Name: uq_ruleta_command_configs_userid_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_ruleta_command_configs_userid_t ON public.ruleta_command_configs USING btree (tenant_id, user_id);


--
-- Name: uq_shoutout_configs_userid_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_shoutout_configs_userid_t ON public.shoutout_configs USING btree (tenant_id, user_id);


--
-- Name: uq_song_request_bans_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_song_request_bans_t ON public.song_request_bans USING btree (tenant_id, user_id, ban_type, value);


--
-- Name: uq_song_request_configs_user_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_song_request_configs_user_t ON public.song_request_configs USING btree (tenant_id, user_id);


--
-- Name: uq_song_request_playlist_items_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_song_request_playlist_items_t ON public.song_request_playlist_items USING btree (tenant_id, playlist_id, track_id);


--
-- Name: uq_song_request_playlist_votes_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_song_request_playlist_votes_t ON public.song_request_playlist_votes USING btree (tenant_id, item_id, platform, login);


--
-- Name: uq_song_request_playlists_fallback_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_song_request_playlists_fallback_t ON public.song_request_playlists USING btree (tenant_id, user_id) WHERE is_fallback;


--
-- Name: uq_song_request_trusted_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_song_request_trusted_t ON public.song_request_trusted USING btree (tenant_id, user_id, platform, login);


--
-- Name: uq_sound_alert_configs_userid_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_sound_alert_configs_userid_t ON public.sound_alert_configs USING btree (tenant_id, user_id);


--
-- Name: uq_sound_alert_file_userid_reward_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_sound_alert_file_userid_reward_t ON public.sound_alert_files USING btree (tenant_id, user_id, reward_id);


--
-- Name: uq_sound_alert_reward_files_userid_reward_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_sound_alert_reward_files_userid_reward_t ON public.sound_alert_reward_files USING btree (tenant_id, user_id, reward_id);


--
-- Name: uq_speak_chat_configs_user_id_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_speak_chat_configs_user_id_t ON public.speak_chat_configs USING btree (tenant_id, user_id);


--
-- Name: uq_tenant_subscriptions_vigente; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_tenant_subscriptions_vigente ON public.tenant_subscriptions USING btree (tenant_id) WHERE ((status)::text <> 'cancelled'::text);


--
-- Name: uq_timer_states_userid_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_timer_states_userid_t ON public.timer_states USING btree (tenant_id, user_id);


--
-- Name: uq_tournament_editions_channel_slug_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_tournament_editions_channel_slug_t ON public.tournament_editions USING btree (tenant_id, channel_owner_id, slug);


--
-- Name: uq_tournament_games_match_number_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_tournament_games_match_number_t ON public.tournament_games USING btree (tenant_id, tournament_match_id, game_number);


--
-- Name: uq_tournament_lp_snapshots_participant_match_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_tournament_lp_snapshots_participant_match_t ON public.tournament_lp_snapshots USING btree (tenant_id, tournament_participant_id, riot_match_id);


--
-- Name: uq_tournament_participants_edition_account_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_tournament_participants_edition_account_t ON public.tournament_participants USING btree (tenant_id, tournament_edition_id, account_id) WHERE (account_id IS NOT NULL);


--
-- Name: uq_tournament_participants_edition_game_account_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_tournament_participants_edition_game_account_t ON public.tournament_participants USING btree (tenant_id, tournament_edition_id, lower((game_account_name)::text)) WHERE (game_account_name IS NOT NULL);


--
-- Name: uq_tournament_participants_edition_puuid_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_tournament_participants_edition_puuid_t ON public.tournament_participants USING btree (tenant_id, tournament_edition_id, riot_puuid);


--
-- Name: uq_tournament_riot_configs_channel_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_tournament_riot_configs_channel_t ON public.tournament_riot_configs USING btree (tenant_id, channel_owner_id);


--
-- Name: uq_tournament_rule_documents_edition_type_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_tournament_rule_documents_edition_type_t ON public.tournament_rule_documents USING btree (tenant_id, tournament_edition_id, type);


--
-- Name: uq_tournament_teams_join_code; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_tournament_teams_join_code ON public.tournament_teams USING btree (join_code) WHERE (join_code IS NOT NULL);


--
-- Name: uq_user_achievement_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_user_achievement_t ON public.user_achievements USING btree (tenant_id, guild_id, user_id, achievement_id);


--
-- Name: uq_user_strike_userid_username_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_user_strike_userid_username_t ON public.user_strikes USING btree (tenant_id, user_id, username);


--
-- Name: uq_user_xp_guild_user_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_user_xp_guild_user_t ON public.user_xp USING btree (tenant_id, guild_id, user_id);


--
-- Name: uq_watchtime_command_configs_userid_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_watchtime_command_configs_userid_t ON public.watchtime_command_configs USING btree (tenant_id, user_id);


--
-- Name: uq_wheel_raffle_entry_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_wheel_raffle_entry_t ON public.wheel_raffle_entries USING btree (tenant_id, wheel_id, viewer_login);


--
-- Name: uq_wheel_wallet_sources_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_wheel_wallet_sources_t ON public.wheel_wallet_sources USING btree (tenant_id, wheel_id, source, COALESCE(channel_points_reward_id, ''::character varying));


--
-- Name: uq_wheel_wallets_channel_viewer_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_wheel_wallets_channel_viewer_t ON public.wheel_wallets USING btree (tenant_id, channel_id, viewer_login);


--
-- Name: uq_wheels_channel_slug_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_wheels_channel_slug_t ON public.wheels USING btree (tenant_id, channel_id, slug);


--
-- Name: uq_xp_seasonal_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX uq_xp_seasonal_t ON public.xp_seasonal USING btree (tenant_id, guild_id, user_id, year_month);


--
-- Name: user_fortnite_sprites_user_id_sprite_id_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX user_fortnite_sprites_user_id_sprite_id_key_t ON public.user_fortnite_sprites USING btree (tenant_id, user_id, sprite_id);


--
-- Name: user_spirit_notification_prefs_user_id_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX user_spirit_notification_prefs_user_id_key_t ON public.user_spirit_notification_prefs USING btree (tenant_id, user_id);


--
-- Name: user_subscription_tiers_user_id_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX user_subscription_tiers_user_id_key_t ON public.user_subscription_tiers USING btree (tenant_id, user_id);


--
-- Name: user_xp_global_user_id_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX user_xp_global_user_id_key_t ON public.user_xp_global USING btree (tenant_id, user_id);


--
-- Name: ux_design_versions_draft; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_design_versions_draft ON public.design_versions USING btree (status) WHERE ((status)::text = 'draft'::text);


--
-- Name: ux_design_versions_published; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_design_versions_published ON public.design_versions USING btree (status) WHERE ((status)::text = 'published'::text);


--
-- Name: ux_follower_sync_status; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_follower_sync_status ON public.follower_sync_status USING btree (tenant_id, platform, broadcaster_id);


--
-- Name: ux_game_series_blocks; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_game_series_blocks ON public.game_series_blocks USING btree (tenant_id, channel_owner_id, COALESCE(series_id, (0)::bigint), login);


--
-- Name: ux_game_series_code; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_game_series_code ON public.game_series USING btree (tenant_id, code);


--
-- Name: ux_game_series_gates_key; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_game_series_gates_key ON public.game_series_gates USING btree (tenant_id, key_hash);


--
-- Name: ux_game_series_members_mc; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_game_series_members_mc ON public.game_series_members USING btree (tenant_id, series_id, mc_uuid);


--
-- Name: ux_game_series_members_person; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_game_series_members_person ON public.game_series_members USING btree (tenant_id, series_id, person_id);


--
-- Name: ux_gift_tree_blocks; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_gift_tree_blocks ON public.gift_tree_blocks USING btree (tenant_id, channel_owner_id, donor_platform, donor_user_id);


--
-- Name: ux_gift_tree_chat_sent; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_gift_tree_chat_sent ON public.gift_tree_chat_sent USING btree (tenant_id, event_id, kind, platform, ref_key);


--
-- Name: ux_gift_tree_events_channel_year; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_gift_tree_events_channel_year ON public.gift_tree_events USING btree (tenant_id, channel_owner_id, occasion, year);


--
-- Name: ux_gift_tree_gifts_payment; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_gift_tree_gifts_payment ON public.gift_tree_gifts USING btree (payment_provider, payment_ref) WHERE (payment_ref IS NOT NULL);


--
-- Name: ux_gift_tree_gifts_slot; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_gift_tree_gifts_slot ON public.gift_tree_gifts USING btree (event_id, zone, slot) WHERE (slot IS NOT NULL);


--
-- Name: ux_gift_tree_goals_threshold; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_gift_tree_goals_threshold ON public.gift_tree_goals USING btree (event_id, threshold);


--
-- Name: ux_gift_tree_reports_once; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_gift_tree_reports_once ON public.gift_tree_reports USING btree (gift_id, reporter_platform, reporter_user_id);


--
-- Name: ux_mercadopago_connections_channel; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_mercadopago_connections_channel ON public.mercadopago_connections USING btree (tenant_id, channel_owner_id);


--
-- Name: ux_mercadopago_payments_payment; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_mercadopago_payments_payment ON public.mercadopago_payments USING btree (mp_payment_id) WHERE (mp_payment_id IS NOT NULL);


--
-- Name: ux_mercadopago_payments_ref; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_mercadopago_payments_ref ON public.mercadopago_payments USING btree (external_reference);


--
-- Name: ux_mercadopago_test_channels; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_mercadopago_test_channels ON public.mercadopago_test_channels USING btree (tenant_id, channel_owner_id);


--
-- Name: ux_platform_waitlist_email; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_platform_waitlist_email ON public.platform_waitlist USING btree (email);


--
-- Name: ux_player_queue_channels_owner; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_player_queue_channels_owner ON public.player_queue_channels USING btree (tenant_id, channel_owner_id);


--
-- Name: ux_player_queue_designs_active; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_player_queue_designs_active ON public.player_queue_designs USING btree (tenant_id, channel_owner_id) WHERE is_active;


--
-- Name: ux_player_queue_entries_one_active; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_player_queue_entries_one_active ON public.player_queue_entries USING btree (tenant_id, channel_owner_id, platform, platform_user_id) WHERE ((status)::text = ANY ((ARRAY['waiting'::character varying, 'called'::character varying, 'playing'::character varying])::text[]));


--
-- Name: ux_player_queue_modes_template; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_player_queue_modes_template ON public.player_queue_modes USING btree (tenant_id, channel_owner_id, template_key) WHERE (template_key IS NOT NULL);


--
-- Name: ux_player_queue_profiles; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_player_queue_profiles ON public.player_queue_profiles USING btree (tenant_id, channel_owner_id, platform, platform_user_id, game);


--
-- Name: ux_song_request_playlists_share_code; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_song_request_playlists_share_code ON public.song_request_playlists USING btree (share_code);


--
-- Name: ux_sound_board_bits_transactions_tx; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_sound_board_bits_transactions_tx ON public.sound_board_bits_transactions USING btree (tenant_id, transaction_id);


--
-- Name: ux_sound_board_button_effects_button; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_sound_board_button_effects_button ON public.sound_board_button_effects USING btree (tenant_id, button_id);


--
-- Name: ux_sound_board_button_rewards_board; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_sound_board_button_rewards_board ON public.sound_board_button_rewards USING btree (tenant_id, channel_owner_id, board_id, platform, reward_id);


--
-- Name: ux_sound_board_channels_owner; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_sound_board_channels_owner ON public.sound_board_channels USING btree (tenant_id, channel_owner_id);


--
-- Name: ux_sound_board_redemptions_id; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_sound_board_redemptions_id ON public.sound_board_redemptions USING btree (tenant_id, platform, redemption_id);


--
-- Name: ux_sound_library_favorites; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_sound_library_favorites ON public.sound_library_favorites USING btree (tenant_id, user_id, sound_id);


--
-- Name: ux_sound_library_reports_token; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_sound_library_reports_token ON public.sound_library_reports USING btree (confirm_token_hash) WHERE (confirm_token_hash IS NOT NULL);


--
-- Name: ux_sound_library_settings_tenant; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_sound_library_settings_tenant ON public.sound_library_settings USING btree (tenant_id);


--
-- Name: ux_sound_library_sounds_media; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_sound_library_sounds_media ON public.sound_library_sounds USING btree (tenant_id, media_file_id) WHERE (media_file_id IS NOT NULL);


--
-- Name: ux_sound_library_tags; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_sound_library_tags ON public.sound_library_tags USING btree (tenant_id, kind, slug);


--
-- Name: ux_sound_library_terms; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_sound_library_terms ON public.sound_library_terms_acceptances USING btree (tenant_id, channel_owner_id, version);


--
-- Name: ux_t_accounts_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_accounts_b80bb7740288fda1f201890375a60c8f ON public.accounts USING btree (tenant_id, id);


--
-- Name: ux_t_channel_emotes_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_channel_emotes_b80bb7740288fda1f201890375a60c8f ON public.channel_emotes USING btree (tenant_id, id);


--
-- Name: ux_t_coin_purchases_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_coin_purchases_b80bb7740288fda1f201890375a60c8f ON public.coin_purchases USING btree (tenant_id, id);


--
-- Name: ux_t_decatron_chat_conversations_b80bb7740288fda1f201890375a60c; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_decatron_chat_conversations_b80bb7740288fda1f201890375a60c ON public.decatron_chat_conversations USING btree (tenant_id, id);


--
-- Name: ux_t_desktop_devices_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_desktop_devices_b80bb7740288fda1f201890375a60c8f ON public.desktop_devices USING btree (tenant_id, id);


--
-- Name: ux_t_discord_guild_configs_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_discord_guild_configs_b80bb7740288fda1f201890375a60c8f ON public.discord_guild_configs USING btree (tenant_id, id);


--
-- Name: ux_t_discord_live_alerts_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_discord_live_alerts_b80bb7740288fda1f201890375a60c8f ON public.discord_live_alerts USING btree (tenant_id, id);


--
-- Name: ux_t_gacha_achievements_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_gacha_achievements_b80bb7740288fda1f201890375a60c8f ON public.gacha_achievements USING btree (tenant_id, id);


--
-- Name: ux_t_gacha_items_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_gacha_items_b80bb7740288fda1f201890375a60c8f ON public.gacha_items USING btree (tenant_id, id);


--
-- Name: ux_t_gacha_participants_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_gacha_participants_b80bb7740288fda1f201890375a60c8f ON public.gacha_participants USING btree (tenant_id, id);


--
-- Name: ux_t_giveaway_configs_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_giveaway_configs_b80bb7740288fda1f201890375a60c8f ON public.giveaway_configs USING btree (tenant_id, id);


--
-- Name: ux_t_giveaway_participants_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_giveaway_participants_b80bb7740288fda1f201890375a60c8f ON public.giveaway_participants USING btree (tenant_id, id);


--
-- Name: ux_t_giveaway_sessions_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_giveaway_sessions_b80bb7740288fda1f201890375a60c8f ON public.giveaway_sessions USING btree (tenant_id, id);


--
-- Name: ux_t_linked_game_accounts_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_linked_game_accounts_b80bb7740288fda1f201890375a60c8f ON public.linked_game_accounts USING btree (tenant_id, id);


--
-- Name: ux_t_lol_predictions_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_lol_predictions_b80bb7740288fda1f201890375a60c8f ON public.lol_predictions USING btree (tenant_id, id);


--
-- Name: ux_t_oauth_access_tokens_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_oauth_access_tokens_b80bb7740288fda1f201890375a60c8f ON public.oauth_access_tokens USING btree (tenant_id, id);


--
-- Name: ux_t_oauth_applications_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_oauth_applications_b80bb7740288fda1f201890375a60c8f ON public.oauth_applications USING btree (tenant_id, id);


--
-- Name: ux_t_player_card_instances_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_player_card_instances_b80bb7740288fda1f201890375a60c8f ON public.player_card_instances USING btree (tenant_id, id);


--
-- Name: ux_t_raffle_participants_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_raffle_participants_b80bb7740288fda1f201890375a60c8f ON public.raffle_participants USING btree (tenant_id, id);


--
-- Name: ux_t_raffles_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_raffles_b80bb7740288fda1f201890375a60c8f ON public.raffles USING btree (tenant_id, id);


--
-- Name: ux_t_song_request_playlist_items_b80bb7740288fda1f201890375a60c; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_song_request_playlist_items_b80bb7740288fda1f201890375a60c ON public.song_request_playlist_items USING btree (tenant_id, id);


--
-- Name: ux_t_song_request_playlists_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_song_request_playlists_b80bb7740288fda1f201890375a60c8f ON public.song_request_playlists USING btree (tenant_id, id);


--
-- Name: ux_t_timer_media_files_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_timer_media_files_b80bb7740288fda1f201890375a60c8f ON public.timer_media_files USING btree (tenant_id, id);


--
-- Name: ux_t_timer_sessions_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_timer_sessions_b80bb7740288fda1f201890375a60c8f ON public.timer_sessions USING btree (tenant_id, id);


--
-- Name: ux_t_tournament_divisions_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_tournament_divisions_b80bb7740288fda1f201890375a60c8f ON public.tournament_divisions USING btree (tenant_id, id);


--
-- Name: ux_t_tournament_editions_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_tournament_editions_b80bb7740288fda1f201890375a60c8f ON public.tournament_editions USING btree (tenant_id, id);


--
-- Name: ux_t_tournament_fortnite_files_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_tournament_fortnite_files_b80bb7740288fda1f201890375a60c8f ON public.tournament_fortnite_files USING btree (tenant_id, id);


--
-- Name: ux_t_tournament_fortnite_games_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_tournament_fortnite_games_b80bb7740288fda1f201890375a60c8f ON public.tournament_fortnite_games USING btree (tenant_id, id);


--
-- Name: ux_t_tournament_fortnite_groups_b80bb7740288fda1f201890375a60c8; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_tournament_fortnite_groups_b80bb7740288fda1f201890375a60c8 ON public.tournament_fortnite_groups USING btree (tenant_id, id);


--
-- Name: ux_t_tournament_fortnite_sessions_b80bb7740288fda1f201890375a60; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_tournament_fortnite_sessions_b80bb7740288fda1f201890375a60 ON public.tournament_fortnite_sessions USING btree (tenant_id, id);


--
-- Name: ux_t_tournament_matches_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_tournament_matches_b80bb7740288fda1f201890375a60c8f ON public.tournament_matches USING btree (tenant_id, id);


--
-- Name: ux_t_tournament_participants_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_tournament_participants_b80bb7740288fda1f201890375a60c8f ON public.tournament_participants USING btree (tenant_id, id);


--
-- Name: ux_t_tournament_punishment_types_b80bb7740288fda1f201890375a60c; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_tournament_punishment_types_b80bb7740288fda1f201890375a60c ON public.tournament_punishment_types USING btree (tenant_id, id);


--
-- Name: ux_t_tournament_shell_triggers_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_tournament_shell_triggers_b80bb7740288fda1f201890375a60c8f ON public.tournament_shell_triggers USING btree (tenant_id, id);


--
-- Name: ux_t_tournament_teams_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_tournament_teams_b80bb7740288fda1f201890375a60c8f ON public.tournament_teams USING btree (tenant_id, id);


--
-- Name: ux_t_wheel_segments_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_wheel_segments_b80bb7740288fda1f201890375a60c8f ON public.wheel_segments USING btree (tenant_id, id);


--
-- Name: ux_t_wheel_spins_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_wheel_spins_b80bb7740288fda1f201890375a60c8f ON public.wheel_spins USING btree (tenant_id, id);


--
-- Name: ux_t_wheels_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_wheels_b80bb7740288fda1f201890375a60c8f ON public.wheels USING btree (tenant_id, id);


--
-- Name: ux_t_xp_achievements_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_xp_achievements_b80bb7740288fda1f201890375a60c8f ON public.xp_achievements USING btree (tenant_id, id);


--
-- Name: ux_t_xp_store_items_b80bb7740288fda1f201890375a60c8f; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_t_xp_store_items_b80bb7740288fda1f201890375a60c8f ON public.xp_store_items USING btree (tenant_id, id);


--
-- Name: ux_tenant_invitations_live; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_tenant_invitations_live ON public.tenant_invitations USING btree (tenant_id, lower((email)::text)) WHERE ((used_at IS NULL) AND (cancelled_at IS NULL));


--
-- Name: ux_tenant_payments_charge; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_tenant_payments_charge ON public.tenant_payments USING btree (provider, provider_charge_id) WHERE (provider_charge_id IS NOT NULL);


--
-- Name: ux_twitch_lead_moderators_seen; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_twitch_lead_moderators_seen ON public.twitch_lead_moderators_seen USING btree (tenant_id, broadcaster_twitch_id, user_twitch_id);


--
-- Name: ux_users_tenant_discord_id; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_users_tenant_discord_id ON public.users USING btree (tenant_id, discord_id) WHERE (discord_id IS NOT NULL);


--
-- Name: ux_users_tenant_kick_id; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_users_tenant_kick_id ON public.users USING btree (tenant_id, kick_id) WHERE (kick_id IS NOT NULL);


--
-- Name: ux_users_tenant_login; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_users_tenant_login ON public.users USING btree (tenant_id, login);


--
-- Name: ux_users_tenant_twitch_id; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_users_tenant_twitch_id ON public.users USING btree (tenant_id, twitch_id);


--
-- Name: ux_viewer_role_channels; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_viewer_role_channels ON public.viewer_role_channels USING btree (tenant_id, platform, broadcaster_id);


--
-- Name: ux_viewer_roles; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_viewer_roles ON public.viewer_roles USING btree (tenant_id, platform, broadcaster_id, user_id);


--
-- Name: ux_watchtime_streams; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_watchtime_streams ON public.watchtime_streams USING btree (tenant_id, platform, channel_id, stream_id, user_id);


--
-- Name: ux_watchtime_totals; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX ux_watchtime_totals ON public.watchtime_totals USING btree (tenant_id, platform, channel_id, user_id);


--
-- Name: wheel_raffle_configs_wheel_id_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX wheel_raffle_configs_wheel_id_key_t ON public.wheel_raffle_configs USING btree (tenant_id, wheel_id);


--
-- Name: xp_configs_guild_id_key_t; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX xp_configs_guild_id_key_t ON public.xp_configs USING btree (tenant_id, guild_id);


--
-- Name: timer_configs trg_timer_config_updated_at; Type: TRIGGER; Schema: public; Owner: -
--

CREATE TRIGGER trg_timer_config_updated_at BEFORE UPDATE ON public.timer_configs FOR EACH ROW EXECUTE FUNCTION public.update_timer_config_updated_at();


--
-- Name: timer_states trg_timer_state_updated_at; Type: TRIGGER; Schema: public; Owner: -
--

CREATE TRIGGER trg_timer_state_updated_at BEFORE UPDATE ON public.timer_states FOR EACH ROW EXECUTE FUNCTION public.update_timer_config_updated_at();


--
-- Name: command_settings FK_command_settings_users_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.command_settings
    ADD CONSTRAINT "FK_command_settings_users_user_id" FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: discord_design_templates discord_design_templates_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_design_templates
    ADD CONSTRAINT discord_design_templates_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: discord_template_publications discord_template_publications_template_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_template_publications
    ADD CONSTRAINT discord_template_publications_template_id_fkey FOREIGN KEY (template_id) REFERENCES public.discord_design_templates(id) ON DELETE CASCADE;


--
-- Name: discord_template_publications discord_template_publications_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_template_publications
    ADD CONSTRAINT discord_template_publications_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: discord_template_reports discord_template_reports_template_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_template_reports
    ADD CONSTRAINT discord_template_reports_template_id_fkey FOREIGN KEY (template_id) REFERENCES public.discord_design_templates(id) ON DELETE CASCADE;


--
-- Name: discord_template_reports discord_template_reports_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_template_reports
    ADD CONSTRAINT discord_template_reports_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: discord_template_uses discord_template_uses_template_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_template_uses
    ADD CONSTRAINT discord_template_uses_template_id_fkey FOREIGN KEY (template_id) REFERENCES public.discord_design_templates(id) ON DELETE CASCADE;


--
-- Name: discord_template_uses discord_template_uses_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_template_uses
    ADD CONSTRAINT discord_template_uses_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: discord_member_actions discord_member_actions_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_member_actions
    ADD CONSTRAINT discord_member_actions_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: discord_member_actions discord_member_actions_undo_of_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_member_actions
    ADD CONSTRAINT discord_member_actions_undo_of_fkey FOREIGN KEY (undo_of) REFERENCES public.discord_member_actions(id) ON DELETE SET NULL;


--
-- Name: discord_member_logs discord_member_logs_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_member_logs
    ADD CONSTRAINT discord_member_logs_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: discord_server_applies discord_server_applies_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_server_applies
    ADD CONSTRAINT discord_server_applies_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: discord_server_drafts discord_server_drafts_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_server_drafts
    ADD CONSTRAINT discord_server_drafts_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: game_aliases FK_game_aliases_game_cache_game_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_aliases
    ADD CONSTRAINT "FK_game_aliases_game_cache_game_id" FOREIGN KEY (game_id) REFERENCES public.game_cache(game_id) ON DELETE CASCADE;


--
-- Name: account_link_events account_link_events_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.account_link_events
    ADD CONSTRAINT account_link_events_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: addon_prices addon_prices_capability_key_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.addon_prices
    ADD CONSTRAINT addon_prices_capability_key_fkey FOREIGN KEY (capability_key) REFERENCES public.capabilities(key) ON UPDATE CASCADE ON DELETE CASCADE;


--
-- Name: admin_mod_actions admin_mod_actions_admin_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.admin_mod_actions
    ADD CONSTRAINT admin_mod_actions_admin_user_id_fkey FOREIGN KEY (admin_user_id) REFERENCES public.users(id);


--
-- Name: admin_mod_actions admin_mod_actions_channel_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.admin_mod_actions
    ADD CONSTRAINT admin_mod_actions_channel_user_id_fkey FOREIGN KEY (channel_user_id) REFERENCES public.users(id);


--
-- Name: billing_profiles billing_profiles_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.billing_profiles
    ADD CONSTRAINT billing_profiles_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: card_level_art card_level_art_card_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.card_level_art
    ADD CONSTRAINT card_level_art_card_id_fkey FOREIGN KEY (card_id) REFERENCES public.cards(id);


--
-- Name: channel_bot_entries channel_bot_entries_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.channel_bot_entries
    ADD CONSTRAINT channel_bot_entries_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: channel_emote_reports channel_emote_reports_emote_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.channel_emote_reports
    ADD CONSTRAINT channel_emote_reports_emote_id_fkey_t FOREIGN KEY (tenant_id, emote_id) REFERENCES public.channel_emotes(tenant_id, id) ON DELETE CASCADE;


--
-- Name: channel_emote_reports channel_emote_reports_reporter_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.channel_emote_reports
    ADD CONSTRAINT channel_emote_reports_reporter_user_id_fkey FOREIGN KEY (reporter_user_id) REFERENCES public.users(id);


--
-- Name: channel_emote_settings channel_emote_settings_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.channel_emote_settings
    ADD CONSTRAINT channel_emote_settings_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: channel_emote_uploaders channel_emote_uploaders_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.channel_emote_uploaders
    ADD CONSTRAINT channel_emote_uploaders_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: channel_emotes channel_emotes_uploaded_by_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.channel_emotes
    ADD CONSTRAINT channel_emotes_uploaded_by_fkey FOREIGN KEY (uploaded_by) REFERENCES public.users(id);


--
-- Name: channel_emotes channel_emotes_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.channel_emotes
    ADD CONSTRAINT channel_emotes_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: channels channels_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.channels
    ADD CONSTRAINT channels_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: channels channels_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.channels
    ADD CONSTRAINT channels_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: chat_overlay_configs chat_overlay_configs_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.chat_overlay_configs
    ADD CONSTRAINT chat_overlay_configs_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: clip_command_blocks clip_command_blocks_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.clip_command_blocks
    ADD CONSTRAINT clip_command_blocks_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: clip_command_configs clip_command_configs_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.clip_command_configs
    ADD CONSTRAINT clip_command_configs_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: clip_command_history clip_command_history_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.clip_command_history
    ADD CONSTRAINT clip_command_history_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: coin_discount_codes coin_discount_codes_applicable_package_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_discount_codes
    ADD CONSTRAINT coin_discount_codes_applicable_package_id_fkey FOREIGN KEY (applicable_package_id) REFERENCES public.coin_packages(id);


--
-- Name: coin_discount_codes coin_discount_codes_assigned_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_discount_codes
    ADD CONSTRAINT coin_discount_codes_assigned_user_id_fkey FOREIGN KEY (assigned_user_id) REFERENCES public.users(id);


--
-- Name: coin_discount_codes coin_discount_codes_created_by_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_discount_codes
    ADD CONSTRAINT coin_discount_codes_created_by_fkey FOREIGN KEY (created_by) REFERENCES public.users(id);


--
-- Name: coin_discount_uses coin_discount_uses_code_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_discount_uses
    ADD CONSTRAINT coin_discount_uses_code_id_fkey FOREIGN KEY (code_id) REFERENCES public.coin_discount_codes(id);


--
-- Name: coin_discount_uses coin_discount_uses_purchase_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_discount_uses
    ADD CONSTRAINT coin_discount_uses_purchase_id_fkey_t FOREIGN KEY (tenant_id, purchase_id) REFERENCES public.coin_purchases(tenant_id, id);


--
-- Name: coin_discount_uses coin_discount_uses_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_discount_uses
    ADD CONSTRAINT coin_discount_uses_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: coin_flags coin_flags_resolved_by_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_flags
    ADD CONSTRAINT coin_flags_resolved_by_fkey FOREIGN KEY (resolved_by) REFERENCES public.users(id);


--
-- Name: coin_flags coin_flags_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_flags
    ADD CONSTRAINT coin_flags_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: coin_pending_orders coin_pending_orders_package_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_pending_orders
    ADD CONSTRAINT coin_pending_orders_package_id_fkey FOREIGN KEY (package_id) REFERENCES public.coin_packages(id);


--
-- Name: coin_pending_orders coin_pending_orders_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_pending_orders
    ADD CONSTRAINT coin_pending_orders_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: coin_purchases coin_purchases_package_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_purchases
    ADD CONSTRAINT coin_purchases_package_id_fkey FOREIGN KEY (package_id) REFERENCES public.coin_packages(id);


--
-- Name: coin_purchases coin_purchases_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_purchases
    ADD CONSTRAINT coin_purchases_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: coin_referrals coin_referrals_referred_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_referrals
    ADD CONSTRAINT coin_referrals_referred_user_id_fkey FOREIGN KEY (referred_user_id) REFERENCES public.users(id);


--
-- Name: coin_referrals coin_referrals_referrer_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_referrals
    ADD CONSTRAINT coin_referrals_referrer_user_id_fkey FOREIGN KEY (referrer_user_id) REFERENCES public.users(id);


--
-- Name: coin_transactions coin_transactions_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_transactions
    ADD CONSTRAINT coin_transactions_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: coin_transfers coin_transfers_from_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_transfers
    ADD CONSTRAINT coin_transfers_from_user_id_fkey FOREIGN KEY (from_user_id) REFERENCES public.users(id);


--
-- Name: coin_transfers coin_transfers_to_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.coin_transfers
    ADD CONSTRAINT coin_transfers_to_user_id_fkey FOREIGN KEY (to_user_id) REFERENCES public.users(id);


--
-- Name: credit_purchases credit_purchases_package_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.credit_purchases
    ADD CONSTRAINT credit_purchases_package_id_fkey FOREIGN KEY (package_id) REFERENCES public.credit_packages(id);


--
-- Name: decatron_chat_conversations decatron_chat_conversations_channel_owner_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.decatron_chat_conversations
    ADD CONSTRAINT decatron_chat_conversations_channel_owner_id_fkey FOREIGN KEY (channel_owner_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: decatron_chat_conversations decatron_chat_conversations_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.decatron_chat_conversations
    ADD CONSTRAINT decatron_chat_conversations_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: decatron_chat_messages decatron_chat_messages_conversation_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.decatron_chat_messages
    ADD CONSTRAINT decatron_chat_messages_conversation_id_fkey_t FOREIGN KEY (tenant_id, conversation_id) REFERENCES public.decatron_chat_conversations(tenant_id, id) ON DELETE CASCADE;


--
-- Name: decatron_chat_messages decatron_chat_messages_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.decatron_chat_messages
    ADD CONSTRAINT decatron_chat_messages_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: decatron_chat_permissions decatron_chat_permissions_channel_owner_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.decatron_chat_permissions
    ADD CONSTRAINT decatron_chat_permissions_channel_owner_id_fkey FOREIGN KEY (channel_owner_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: decatron_chat_permissions decatron_chat_permissions_granted_by_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.decatron_chat_permissions
    ADD CONSTRAINT decatron_chat_permissions_granted_by_fkey FOREIGN KEY (granted_by) REFERENCES public.users(id) ON DELETE RESTRICT;


--
-- Name: decatron_chat_permissions decatron_chat_permissions_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.decatron_chat_permissions
    ADD CONSTRAINT decatron_chat_permissions_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: discord_alert_messages discord_alert_messages_alert_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_alert_messages
    ADD CONSTRAINT discord_alert_messages_alert_id_fkey_t FOREIGN KEY (tenant_id, alert_id) REFERENCES public.discord_live_alerts(tenant_id, id) ON DELETE CASCADE;


--
-- Name: discord_live_alerts discord_live_alerts_guild_config_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_live_alerts
    ADD CONSTRAINT discord_live_alerts_guild_config_id_fkey_t FOREIGN KEY (tenant_id, guild_config_id) REFERENCES public.discord_guild_configs(tenant_id, id) ON DELETE CASCADE;


--
-- Name: discord_welcome_configs discord_welcome_configs_guild_config_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.discord_welcome_configs
    ADD CONSTRAINT discord_welcome_configs_guild_config_id_fkey_t FOREIGN KEY (tenant_id, guild_config_id) REFERENCES public.discord_guild_configs(tenant_id, id) ON DELETE CASCADE;


--
-- Name: email_campaigns email_campaigns_template_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.email_campaigns
    ADD CONSTRAINT email_campaigns_template_id_fkey FOREIGN KEY (template_id) REFERENCES public.email_templates(id) ON DELETE RESTRICT;


--
-- Name: email_logs email_logs_campaign_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.email_logs
    ADD CONSTRAINT email_logs_campaign_id_fkey FOREIGN KEY (campaign_id) REFERENCES public.email_campaigns(id) ON DELETE CASCADE;


--
-- Name: event_alerts_configs event_alerts_configs_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.event_alerts_configs
    ADD CONSTRAINT event_alerts_configs_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: command_counters fk_command_counters_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.command_counters
    ADD CONSTRAINT fk_command_counters_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: command_uses fk_command_uses_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.command_uses
    ADD CONSTRAINT fk_command_uses_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: custom_commands fk_custom_commands_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.custom_commands
    ADD CONSTRAINT fk_custom_commands_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: decatron_ai_channel_config fk_decatron_ai_channel_config_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.decatron_ai_channel_config
    ADD CONSTRAINT fk_decatron_ai_channel_config_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: decatron_ai_channel_permissions fk_decatron_ai_channel_permissions_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.decatron_ai_channel_permissions
    ADD CONSTRAINT fk_decatron_ai_channel_permissions_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: decatron_ai_usage fk_decatron_ai_usage_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.decatron_ai_usage
    ADD CONSTRAINT fk_decatron_ai_usage_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: follow_alert_history fk_follow_alert_history_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.follow_alert_history
    ADD CONSTRAINT fk_follow_alert_history_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: follow_alert_configs fk_follow_alert_user; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.follow_alert_configs
    ADD CONSTRAINT fk_follow_alert_user FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: gacha_achievements fk_gacha_achievements_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_achievements
    ADD CONSTRAINT fk_gacha_achievements_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: gacha_banners fk_gacha_banners_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_banners
    ADD CONSTRAINT fk_gacha_banners_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: gacha_command_aliases fk_gacha_command_aliases_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_command_aliases
    ADD CONSTRAINT fk_gacha_command_aliases_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: gacha_command_configs fk_gacha_command_configs_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_command_configs
    ADD CONSTRAINT fk_gacha_command_configs_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: gacha_integration_configs fk_gacha_integration_configs_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_integration_configs
    ADD CONSTRAINT fk_gacha_integration_configs_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: gacha_inventory fk_gacha_inventory_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_inventory
    ADD CONSTRAINT fk_gacha_inventory_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: gacha_item_restrictions fk_gacha_item_restrictions_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_item_restrictions
    ADD CONSTRAINT fk_gacha_item_restrictions_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: gacha_items fk_gacha_items_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_items
    ADD CONSTRAINT fk_gacha_items_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: gacha_overlay_configs fk_gacha_overlay_configs_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_overlay_configs
    ADD CONSTRAINT fk_gacha_overlay_configs_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: gacha_participants fk_gacha_participants_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_participants
    ADD CONSTRAINT fk_gacha_participants_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: gacha_preferences fk_gacha_preferences_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_preferences
    ADD CONSTRAINT fk_gacha_preferences_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: gacha_pull_logs fk_gacha_pull_logs_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_pull_logs
    ADD CONSTRAINT fk_gacha_pull_logs_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: gacha_rarity_configs fk_gacha_rarity_configs_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_rarity_configs
    ADD CONSTRAINT fk_gacha_rarity_configs_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: gacha_rarity_restrictions fk_gacha_rarity_restrictions_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_rarity_restrictions
    ADD CONSTRAINT fk_gacha_rarity_restrictions_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: gacha_sound_configs fk_gacha_sound_configs_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_sound_configs
    ADD CONSTRAINT fk_gacha_sound_configs_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: game_history fk_game_history_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_history
    ADD CONSTRAINT fk_game_history_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: micro_game_commands fk_micro_game_commands_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.micro_game_commands
    ADD CONSTRAINT fk_micro_game_commands_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: moderation_logs fk_moderation_logs_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.moderation_logs
    ADD CONSTRAINT fk_moderation_logs_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: now_playing_configs fk_now_playing_user; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.now_playing_configs
    ADD CONSTRAINT fk_now_playing_user FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: raffle_participants fk_raffle_participants_raffle_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.raffle_participants
    ADD CONSTRAINT fk_raffle_participants_raffle_t FOREIGN KEY (tenant_id, raffle_id) REFERENCES public.raffles(tenant_id, id) ON DELETE CASCADE;


--
-- Name: raffle_winners fk_raffle_winners_participant_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.raffle_winners
    ADD CONSTRAINT fk_raffle_winners_participant_t FOREIGN KEY (tenant_id, participant_id) REFERENCES public.raffle_participants(tenant_id, id) ON DELETE CASCADE;


--
-- Name: raffle_winners fk_raffle_winners_raffle_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.raffle_winners
    ADD CONSTRAINT fk_raffle_winners_raffle_t FOREIGN KEY (tenant_id, raffle_id) REFERENCES public.raffles(tenant_id, id) ON DELETE CASCADE;


--
-- Name: raffles fk_raffles_created_by; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.raffles
    ADD CONSTRAINT fk_raffles_created_by FOREIGN KEY (created_by) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: raffles fk_raffles_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.raffles
    ADD CONSTRAINT fk_raffles_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: shoutout_configs fk_shoutout_configs_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.shoutout_configs
    ADD CONSTRAINT fk_shoutout_configs_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: shoutout_history fk_shoutout_history_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.shoutout_history
    ADD CONSTRAINT fk_shoutout_history_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: sound_alert_configs fk_sound_alert_configs_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_alert_configs
    ADD CONSTRAINT fk_sound_alert_configs_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: sound_alert_files fk_sound_alert_files_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_alert_files
    ADD CONSTRAINT fk_sound_alert_files_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: sound_alert_history fk_sound_alert_history_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_alert_history
    ADD CONSTRAINT fk_sound_alert_history_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: timer_session_backups fk_timer_backup_channel_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_session_backups
    ADD CONSTRAINT fk_timer_backup_channel_t FOREIGN KEY (tenant_id, channel_name) REFERENCES public.timer_configs(tenant_id, channel_name) ON DELETE CASCADE;


--
-- Name: timer_configs fk_timer_config_user; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_configs
    ADD CONSTRAINT fk_timer_config_user FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: timer_configs_backup_tiers fk_timer_configs_backup_tiers_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_configs_backup_tiers
    ADD CONSTRAINT fk_timer_configs_backup_tiers_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: timers fk_timer_created_by; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timers
    ADD CONSTRAINT fk_timer_created_by FOREIGN KEY (created_by) REFERENCES public.users(id) ON DELETE RESTRICT;


--
-- Name: timer_event_logs fk_timer_event_logs_timer_sessions_timer_session_id_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_event_logs
    ADD CONSTRAINT fk_timer_event_logs_timer_sessions_timer_session_id_t FOREIGN KEY (tenant_id, timer_session_id) REFERENCES public.timer_sessions(tenant_id, id) ON DELETE CASCADE;


--
-- Name: timer_happyhour fk_timer_happyhour_user; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_happyhour
    ADD CONSTRAINT fk_timer_happyhour_user FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: timer_media_files fk_timer_media_files_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_media_files
    ADD CONSTRAINT fk_timer_media_files_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: timer_schedules fk_timer_schedules_user; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_schedules
    ADD CONSTRAINT fk_timer_schedules_user FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: timer_session_backups fk_timer_session_backups_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_session_backups
    ADD CONSTRAINT fk_timer_session_backups_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: timer_sessions fk_timer_sessions_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_sessions
    ADD CONSTRAINT fk_timer_sessions_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: timer_states fk_timer_states_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_states
    ADD CONSTRAINT fk_timer_states_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: timer_templates fk_timer_templates_user; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_templates
    ADD CONSTRAINT fk_timer_templates_user FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: timers fk_timers_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timers
    ADD CONSTRAINT fk_timers_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: tips_history fk_tips_history_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tips_history
    ADD CONSTRAINT fk_tips_history_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: title_history fk_title_history_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.title_history
    ADD CONSTRAINT fk_title_history_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: user_channel_permissions fk_user_channel_permissions_channel_owner; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.user_channel_permissions
    ADD CONSTRAINT fk_user_channel_permissions_channel_owner FOREIGN KEY (channel_owner_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: user_channel_permissions fk_user_channel_permissions_granted_by; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.user_channel_permissions
    ADD CONSTRAINT fk_user_channel_permissions_granted_by FOREIGN KEY (granted_by) REFERENCES public.users(id) ON DELETE RESTRICT;


--
-- Name: user_channel_permissions fk_user_channel_permissions_granted_user; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.user_channel_permissions
    ADD CONSTRAINT fk_user_channel_permissions_granted_user FOREIGN KEY (granted_user_id) REFERENCES public.users(id) ON DELETE RESTRICT;


--
-- Name: user_strikes fk_user_strikes_user_id; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.user_strikes
    ADD CONSTRAINT fk_user_strikes_user_id FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: follower_sync_status follower_sync_status_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.follower_sync_status
    ADD CONSTRAINT follower_sync_status_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: gacha_inventory gacha_inventory_item_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_inventory
    ADD CONSTRAINT gacha_inventory_item_id_fkey_t FOREIGN KEY (tenant_id, item_id) REFERENCES public.gacha_items(tenant_id, id) ON DELETE CASCADE;


--
-- Name: gacha_inventory gacha_inventory_participant_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_inventory
    ADD CONSTRAINT gacha_inventory_participant_id_fkey_t FOREIGN KEY (tenant_id, participant_id) REFERENCES public.gacha_participants(tenant_id, id) ON DELETE CASCADE;


--
-- Name: gacha_item_restrictions gacha_item_restrictions_item_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_item_restrictions
    ADD CONSTRAINT gacha_item_restrictions_item_id_fkey_t FOREIGN KEY (tenant_id, item_id) REFERENCES public.gacha_items(tenant_id, id) ON DELETE CASCADE;


--
-- Name: gacha_participants gacha_participants_forced_item_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_participants
    ADD CONSTRAINT gacha_participants_forced_item_id_fkey_t FOREIGN KEY (tenant_id, forced_item_id) REFERENCES public.gacha_items(tenant_id, id) ON DELETE SET NULL (forced_item_id);


--
-- Name: gacha_preferences gacha_preferences_item_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_preferences
    ADD CONSTRAINT gacha_preferences_item_id_fkey_t FOREIGN KEY (tenant_id, item_id) REFERENCES public.gacha_items(tenant_id, id) ON DELETE CASCADE;


--
-- Name: gacha_preferences gacha_preferences_participant_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_preferences
    ADD CONSTRAINT gacha_preferences_participant_id_fkey_t FOREIGN KEY (tenant_id, participant_id) REFERENCES public.gacha_participants(tenant_id, id) ON DELETE CASCADE;


--
-- Name: gacha_pull_logs gacha_pull_logs_item_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_pull_logs
    ADD CONSTRAINT gacha_pull_logs_item_id_fkey_t FOREIGN KEY (tenant_id, item_id) REFERENCES public.gacha_items(tenant_id, id) ON DELETE CASCADE;


--
-- Name: gacha_pull_logs gacha_pull_logs_participant_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_pull_logs
    ADD CONSTRAINT gacha_pull_logs_participant_id_fkey_t FOREIGN KEY (tenant_id, participant_id) REFERENCES public.gacha_participants(tenant_id, id) ON DELETE CASCADE;


--
-- Name: gacha_rarity_restrictions gacha_rarity_restrictions_item_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_rarity_restrictions
    ADD CONSTRAINT gacha_rarity_restrictions_item_id_fkey_t FOREIGN KEY (tenant_id, item_id) REFERENCES public.gacha_items(tenant_id, id) ON DELETE CASCADE;


--
-- Name: gacha_rarity_restrictions gacha_rarity_restrictions_participant_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_rarity_restrictions
    ADD CONSTRAINT gacha_rarity_restrictions_participant_id_fkey_t FOREIGN KEY (tenant_id, participant_id) REFERENCES public.gacha_participants(tenant_id, id) ON DELETE CASCADE;


--
-- Name: gacha_showcases gacha_showcases_item_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_showcases
    ADD CONSTRAINT gacha_showcases_item_id_fkey_t FOREIGN KEY (tenant_id, item_id) REFERENCES public.gacha_items(tenant_id, id) ON DELETE CASCADE;


--
-- Name: gacha_showcases gacha_showcases_participant_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_showcases
    ADD CONSTRAINT gacha_showcases_participant_id_fkey_t FOREIGN KEY (tenant_id, participant_id) REFERENCES public.gacha_participants(tenant_id, id) ON DELETE CASCADE;


--
-- Name: gacha_user_achievements gacha_user_achievements_achievement_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_user_achievements
    ADD CONSTRAINT gacha_user_achievements_achievement_id_fkey_t FOREIGN KEY (tenant_id, achievement_id) REFERENCES public.gacha_achievements(tenant_id, id) ON DELETE CASCADE;


--
-- Name: gacha_user_achievements gacha_user_achievements_participant_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_user_achievements
    ADD CONSTRAINT gacha_user_achievements_participant_id_fkey_t FOREIGN KEY (tenant_id, participant_id) REFERENCES public.gacha_participants(tenant_id, id) ON DELETE CASCADE;


--
-- Name: gacha_viewer_settings gacha_viewer_settings_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_viewer_settings
    ADD CONSTRAINT gacha_viewer_settings_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: gacha_wishlists gacha_wishlists_item_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_wishlists
    ADD CONSTRAINT gacha_wishlists_item_id_fkey_t FOREIGN KEY (tenant_id, item_id) REFERENCES public.gacha_items(tenant_id, id) ON DELETE CASCADE;


--
-- Name: gacha_wishlists gacha_wishlists_participant_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gacha_wishlists
    ADD CONSTRAINT gacha_wishlists_participant_id_fkey_t FOREIGN KEY (tenant_id, participant_id) REFERENCES public.gacha_participants(tenant_id, id) ON DELETE CASCADE;


--
-- Name: game_overlay_configs game_overlay_configs_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_overlay_configs
    ADD CONSTRAINT game_overlay_configs_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: game_session_snapshots game_session_snapshots_linked_account_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_session_snapshots
    ADD CONSTRAINT game_session_snapshots_linked_account_id_fkey_t FOREIGN KEY (tenant_id, linked_account_id) REFERENCES public.linked_game_accounts(tenant_id, id) ON DELETE CASCADE;


--
-- Name: game_session_snapshots game_session_snapshots_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_session_snapshots
    ADD CONSTRAINT game_session_snapshots_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: gift_tree_blocks gift_tree_blocks_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gift_tree_blocks
    ADD CONSTRAINT gift_tree_blocks_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: gift_tree_chat_sent gift_tree_chat_sent_event_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gift_tree_chat_sent
    ADD CONSTRAINT gift_tree_chat_sent_event_id_fkey FOREIGN KEY (event_id) REFERENCES public.gift_tree_events(id) ON DELETE CASCADE;


--
-- Name: gift_tree_chat_sent gift_tree_chat_sent_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gift_tree_chat_sent
    ADD CONSTRAINT gift_tree_chat_sent_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: gift_tree_events gift_tree_events_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gift_tree_events
    ADD CONSTRAINT gift_tree_events_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: gift_tree_gifts gift_tree_gifts_event_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gift_tree_gifts
    ADD CONSTRAINT gift_tree_gifts_event_id_fkey FOREIGN KEY (event_id) REFERENCES public.gift_tree_events(id) ON DELETE CASCADE;


--
-- Name: gift_tree_gifts gift_tree_gifts_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gift_tree_gifts
    ADD CONSTRAINT gift_tree_gifts_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: gift_tree_goals gift_tree_goals_event_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gift_tree_goals
    ADD CONSTRAINT gift_tree_goals_event_id_fkey FOREIGN KEY (event_id) REFERENCES public.gift_tree_events(id) ON DELETE CASCADE;


--
-- Name: gift_tree_goals gift_tree_goals_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gift_tree_goals
    ADD CONSTRAINT gift_tree_goals_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: gift_tree_reports gift_tree_reports_gift_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gift_tree_reports
    ADD CONSTRAINT gift_tree_reports_gift_id_fkey FOREIGN KEY (gift_id) REFERENCES public.gift_tree_gifts(id) ON DELETE CASCADE;


--
-- Name: gift_tree_reports gift_tree_reports_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.gift_tree_reports
    ADD CONSTRAINT gift_tree_reports_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: giveaway_participants giveaway_participants_session_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.giveaway_participants
    ADD CONSTRAINT giveaway_participants_session_id_fkey_t FOREIGN KEY (tenant_id, session_id) REFERENCES public.giveaway_sessions(tenant_id, id) ON DELETE CASCADE;


--
-- Name: giveaway_sessions giveaway_sessions_config_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.giveaway_sessions
    ADD CONSTRAINT giveaway_sessions_config_id_fkey_t FOREIGN KEY (tenant_id, config_id) REFERENCES public.giveaway_configs(tenant_id, id) ON DELETE SET NULL (config_id);


--
-- Name: giveaway_winner_cooldowns giveaway_winner_cooldowns_session_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.giveaway_winner_cooldowns
    ADD CONSTRAINT giveaway_winner_cooldowns_session_id_fkey_t FOREIGN KEY (tenant_id, session_id) REFERENCES public.giveaway_sessions(tenant_id, id) ON DELETE SET NULL (session_id);


--
-- Name: giveaway_winners giveaway_winners_participant_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.giveaway_winners
    ADD CONSTRAINT giveaway_winners_participant_id_fkey_t FOREIGN KEY (tenant_id, participant_id) REFERENCES public.giveaway_participants(tenant_id, id) ON DELETE CASCADE;


--
-- Name: giveaway_winners giveaway_winners_session_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.giveaway_winners
    ADD CONSTRAINT giveaway_winners_session_id_fkey_t FOREIGN KEY (tenant_id, session_id) REFERENCES public.giveaway_sessions(tenant_id, id) ON DELETE CASCADE;


--
-- Name: global_emote_requests global_emote_requests_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.global_emote_requests
    ADD CONSTRAINT global_emote_requests_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: global_emotes global_emotes_uploaded_by_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.global_emotes
    ADD CONSTRAINT global_emotes_uploaded_by_fkey FOREIGN KEY (uploaded_by) REFERENCES public.users(id);


--
-- Name: integration_request_votes integration_request_votes_request_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.integration_request_votes
    ADD CONSTRAINT integration_request_votes_request_id_fkey FOREIGN KEY (request_id) REFERENCES public.integration_requests(id) ON DELETE CASCADE;


--
-- Name: integration_request_votes integration_request_votes_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.integration_request_votes
    ADD CONSTRAINT integration_request_votes_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: integration_requests integration_requests_merged_into_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.integration_requests
    ADD CONSTRAINT integration_requests_merged_into_fkey FOREIGN KEY (merged_into) REFERENCES public.integration_requests(id) ON DELETE SET NULL;


--
-- Name: integration_requests integration_requests_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.integration_requests
    ADD CONSTRAINT integration_requests_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: live_overlay_configs live_overlay_configs_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.live_overlay_configs
    ADD CONSTRAINT live_overlay_configs_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: live_translation_access live_translation_access_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.live_translation_access
    ADD CONSTRAINT live_translation_access_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: desktop_devices live_translation_devices_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.desktop_devices
    ADD CONSTRAINT live_translation_devices_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: game_series_blocks game_series_blocks_series_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_series_blocks
    ADD CONSTRAINT game_series_blocks_series_id_fkey FOREIGN KEY (series_id) REFERENCES public.game_series(id) ON DELETE CASCADE;


--
-- Name: game_series_blocks game_series_blocks_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_series_blocks
    ADD CONSTRAINT game_series_blocks_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: game_series_members game_series_members_series_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_series_members
    ADD CONSTRAINT game_series_members_series_id_fkey FOREIGN KEY (series_id) REFERENCES public.game_series(id) ON DELETE CASCADE;


--
-- Name: game_series_members game_series_members_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_series_members
    ADD CONSTRAINT game_series_members_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: game_series game_series_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_series
    ADD CONSTRAINT game_series_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: game_series_gates game_series_gates_series_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_series_gates
    ADD CONSTRAINT game_series_gates_series_id_fkey FOREIGN KEY (series_id) REFERENCES public.game_series(id) ON DELETE CASCADE;


--
-- Name: game_series_gates game_series_gates_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_series_gates
    ADD CONSTRAINT game_series_gates_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: live_translation_sessions live_translation_sessions_device_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.live_translation_sessions
    ADD CONSTRAINT live_translation_sessions_device_id_fkey_t FOREIGN KEY (tenant_id, device_id) REFERENCES public.desktop_devices(tenant_id, id) ON DELETE SET NULL (device_id);


--
-- Name: live_translation_sessions live_translation_sessions_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.live_translation_sessions
    ADD CONSTRAINT live_translation_sessions_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: live_translation_settings live_translation_settings_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.live_translation_settings
    ADD CONSTRAINT live_translation_settings_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: lol_coach_settings lol_coach_settings_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.lol_coach_settings
    ADD CONSTRAINT lol_coach_settings_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: lol_prediction_bets lol_prediction_bets_prediction_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.lol_prediction_bets
    ADD CONSTRAINT lol_prediction_bets_prediction_id_fkey_t FOREIGN KEY (tenant_id, prediction_id) REFERENCES public.lol_predictions(tenant_id, id) ON DELETE CASCADE;


--
-- Name: lol_prediction_points lol_prediction_points_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.lol_prediction_points
    ADD CONSTRAINT lol_prediction_points_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: lol_predictions lol_predictions_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.lol_predictions
    ADD CONSTRAINT lol_predictions_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: mercadopago_connections mercadopago_connections_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.mercadopago_connections
    ADD CONSTRAINT mercadopago_connections_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: mercadopago_payments mercadopago_payments_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.mercadopago_payments
    ADD CONSTRAINT mercadopago_payments_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: mercadopago_test_channels mercadopago_test_channels_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.mercadopago_test_channels
    ADD CONSTRAINT mercadopago_test_channels_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: moderation_command_configs moderation_command_configs_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.moderation_command_configs
    ADD CONSTRAINT moderation_command_configs_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: moderation_filters moderation_filters_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.moderation_filters
    ADD CONSTRAINT moderation_filters_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: moderation_panic moderation_panic_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.moderation_panic
    ADD CONSTRAINT moderation_panic_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: oauth_access_tokens oauth_access_tokens_application_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.oauth_access_tokens
    ADD CONSTRAINT oauth_access_tokens_application_id_fkey_t FOREIGN KEY (tenant_id, application_id) REFERENCES public.oauth_applications(tenant_id, id) ON DELETE CASCADE;


--
-- Name: oauth_access_tokens oauth_access_tokens_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.oauth_access_tokens
    ADD CONSTRAINT oauth_access_tokens_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: oauth_applications oauth_applications_owner_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.oauth_applications
    ADD CONSTRAINT oauth_applications_owner_id_fkey FOREIGN KEY (owner_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: oauth_authorization_codes oauth_authorization_codes_application_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.oauth_authorization_codes
    ADD CONSTRAINT oauth_authorization_codes_application_id_fkey_t FOREIGN KEY (tenant_id, application_id) REFERENCES public.oauth_applications(tenant_id, id) ON DELETE CASCADE;


--
-- Name: oauth_authorization_codes oauth_authorization_codes_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.oauth_authorization_codes
    ADD CONSTRAINT oauth_authorization_codes_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: oauth_refresh_tokens oauth_refresh_tokens_access_token_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.oauth_refresh_tokens
    ADD CONSTRAINT oauth_refresh_tokens_access_token_id_fkey_t FOREIGN KEY (tenant_id, access_token_id) REFERENCES public.oauth_access_tokens(tenant_id, id) ON DELETE CASCADE;


--
-- Name: personal_page_click_stats personal_page_click_stats_page_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.personal_page_click_stats
    ADD CONSTRAINT personal_page_click_stats_page_id_fkey FOREIGN KEY (page_id) REFERENCES public.personal_pages(id) ON DELETE CASCADE;


--
-- Name: personal_page_daily_stats personal_page_daily_stats_page_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.personal_page_daily_stats
    ADD CONSTRAINT personal_page_daily_stats_page_id_fkey FOREIGN KEY (page_id) REFERENCES public.personal_pages(id) ON DELETE CASCADE;


--
-- Name: personal_page_domains personal_page_domains_created_by_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.personal_page_domains
    ADD CONSTRAINT personal_page_domains_created_by_fkey FOREIGN KEY (created_by) REFERENCES public.users(id) ON DELETE SET NULL;


--
-- Name: personal_page_handle_appeals personal_page_handle_appeals_requester_channel_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.personal_page_handle_appeals
    ADD CONSTRAINT personal_page_handle_appeals_requester_channel_user_id_fkey FOREIGN KEY (requester_channel_user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: personal_page_handle_appeals personal_page_handle_appeals_requester_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.personal_page_handle_appeals
    ADD CONSTRAINT personal_page_handle_appeals_requester_user_id_fkey FOREIGN KEY (requester_user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: personal_page_handle_appeals personal_page_handle_appeals_reviewed_by_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.personal_page_handle_appeals
    ADD CONSTRAINT personal_page_handle_appeals_reviewed_by_fkey FOREIGN KEY (reviewed_by) REFERENCES public.users(id) ON DELETE SET NULL;


--
-- Name: personal_page_handle_history personal_page_handle_history_page_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.personal_page_handle_history
    ADD CONSTRAINT personal_page_handle_history_page_id_fkey FOREIGN KEY (page_id) REFERENCES public.personal_pages(id) ON DELETE CASCADE;


--
-- Name: personal_page_reports personal_page_reports_page_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.personal_page_reports
    ADD CONSTRAINT personal_page_reports_page_id_fkey FOREIGN KEY (page_id) REFERENCES public.personal_pages(id) ON DELETE CASCADE;


--
-- Name: personal_page_reports personal_page_reports_reporter_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.personal_page_reports
    ADD CONSTRAINT personal_page_reports_reporter_user_id_fkey FOREIGN KEY (reporter_user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: personal_page_reports personal_page_reports_reviewed_by_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.personal_page_reports
    ADD CONSTRAINT personal_page_reports_reviewed_by_fkey FOREIGN KEY (reviewed_by) REFERENCES public.users(id) ON DELETE SET NULL;


--
-- Name: personal_page_reserved_handles personal_page_reserved_handles_created_by_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.personal_page_reserved_handles
    ADD CONSTRAINT personal_page_reserved_handles_created_by_fkey FOREIGN KEY (created_by) REFERENCES public.users(id) ON DELETE SET NULL;


--
-- Name: personal_pages personal_pages_channel_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.personal_pages
    ADD CONSTRAINT personal_pages_channel_user_id_fkey FOREIGN KEY (channel_user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: pet_configs pet_configs_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.pet_configs
    ADD CONSTRAINT pet_configs_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: pet_seen_chatters pet_seen_chatters_channel_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.pet_seen_chatters
    ADD CONSTRAINT pet_seen_chatters_channel_user_id_fkey FOREIGN KEY (channel_user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: plan_entitlements plan_entitlements_capability_key_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.plan_entitlements
    ADD CONSTRAINT plan_entitlements_capability_key_fkey FOREIGN KEY (capability_key) REFERENCES public.capabilities(key) ON UPDATE CASCADE ON DELETE CASCADE;


--
-- Name: plan_entitlements plan_entitlements_plan_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.plan_entitlements
    ADD CONSTRAINT plan_entitlements_plan_id_fkey FOREIGN KEY (plan_id) REFERENCES public.plans(id) ON DELETE CASCADE;


--
-- Name: plan_prices plan_prices_plan_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.plan_prices
    ADD CONSTRAINT plan_prices_plan_id_fkey FOREIGN KEY (plan_id) REFERENCES public.plans(id) ON DELETE CASCADE;


--
-- Name: platform_signups platform_signups_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.platform_signups
    ADD CONSTRAINT platform_signups_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id) ON DELETE SET NULL;


--
-- Name: player_card_instances player_card_instances_card_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.player_card_instances
    ADD CONSTRAINT player_card_instances_card_id_fkey FOREIGN KEY (card_id) REFERENCES public.cards(id);


--
-- Name: player_card_instances player_card_instances_owner_account_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.player_card_instances
    ADD CONSTRAINT player_card_instances_owner_account_id_fkey FOREIGN KEY (owner_account_id) REFERENCES public.users(id);


--
-- Name: player_pack_inventory player_pack_inventory_owner_account_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.player_pack_inventory
    ADD CONSTRAINT player_pack_inventory_owner_account_id_fkey FOREIGN KEY (owner_account_id) REFERENCES public.users(id);


--
-- Name: player_pack_inventory player_pack_inventory_sobre_tier_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.player_pack_inventory
    ADD CONSTRAINT player_pack_inventory_sobre_tier_id_fkey FOREIGN KEY (sobre_tier_id) REFERENCES public.card_sobre_tiers(id);


--
-- Name: player_pity_counter player_pity_counter_owner_account_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.player_pity_counter
    ADD CONSTRAINT player_pity_counter_owner_account_id_fkey FOREIGN KEY (owner_account_id) REFERENCES public.users(id);


--
-- Name: player_queue_channels player_queue_channels_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.player_queue_channels
    ADD CONSTRAINT player_queue_channels_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: player_queue_designs player_queue_designs_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.player_queue_designs
    ADD CONSTRAINT player_queue_designs_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: player_queue_entries player_queue_entries_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.player_queue_entries
    ADD CONSTRAINT player_queue_entries_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: player_queue_modes player_queue_modes_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.player_queue_modes
    ADD CONSTRAINT player_queue_modes_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: player_queue_plays player_queue_plays_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.player_queue_plays
    ADD CONSTRAINT player_queue_plays_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: player_queue_profiles player_queue_profiles_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.player_queue_profiles
    ADD CONSTRAINT player_queue_profiles_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: promo_channel_settings promo_channel_settings_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_channel_settings
    ADD CONSTRAINT promo_channel_settings_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: promo_own_card_counts promo_own_card_counts_card_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_own_card_counts
    ADD CONSTRAINT promo_own_card_counts_card_id_fkey FOREIGN KEY (card_id) REFERENCES public.promo_own_cards(id) ON DELETE CASCADE;


--
-- Name: promo_own_card_counts promo_own_card_counts_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_own_card_counts
    ADD CONSTRAINT promo_own_card_counts_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: promo_own_cards promo_own_cards_image_media_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_own_cards
    ADD CONSTRAINT promo_own_cards_image_media_id_fkey FOREIGN KEY (image_media_id) REFERENCES public.timer_media_files(id) ON DELETE SET NULL;


--
-- Name: promo_own_cards promo_own_cards_own_template_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_own_cards
    ADD CONSTRAINT promo_own_cards_own_template_id_fkey FOREIGN KEY (own_template_id) REFERENCES public.promo_own_templates(id) ON DELETE SET NULL;


--
-- Name: promo_own_cards promo_own_cards_template_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_own_cards
    ADD CONSTRAINT promo_own_cards_template_id_fkey FOREIGN KEY (template_id) REFERENCES public.promo_templates(id) ON DELETE SET NULL;


--
-- Name: promo_own_cards promo_own_cards_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_own_cards
    ADD CONSTRAINT promo_own_cards_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: promo_own_templates promo_own_templates_source_template_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_own_templates
    ADD CONSTRAINT promo_own_templates_source_template_id_fkey FOREIGN KEY (source_template_id) REFERENCES public.promo_templates(id) ON DELETE SET NULL;


--
-- Name: promo_own_templates promo_own_templates_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_own_templates
    ADD CONSTRAINT promo_own_templates_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: promo_piece_daily promo_piece_daily_piece_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_piece_daily
    ADD CONSTRAINT promo_piece_daily_piece_id_fkey FOREIGN KEY (piece_id) REFERENCES public.promo_pieces(id) ON DELETE CASCADE;


--
-- Name: promo_piece_overrides promo_piece_overrides_own_template_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_piece_overrides
    ADD CONSTRAINT promo_piece_overrides_own_template_id_fkey FOREIGN KEY (own_template_id) REFERENCES public.promo_own_templates(id) ON DELETE SET NULL;


--
-- Name: promo_piece_overrides promo_piece_overrides_piece_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_piece_overrides
    ADD CONSTRAINT promo_piece_overrides_piece_id_fkey FOREIGN KEY (piece_id) REFERENCES public.promo_pieces(id) ON DELETE CASCADE;


--
-- Name: promo_piece_overrides promo_piece_overrides_template_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_piece_overrides
    ADD CONSTRAINT promo_piece_overrides_template_id_fkey FOREIGN KEY (template_id) REFERENCES public.promo_templates(id) ON DELETE SET NULL;


--
-- Name: promo_piece_overrides promo_piece_overrides_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_piece_overrides
    ADD CONSTRAINT promo_piece_overrides_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: promo_pieces promo_pieces_template_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_pieces
    ADD CONSTRAINT promo_pieces_template_id_fkey FOREIGN KEY (template_id) REFERENCES public.promo_templates(id) ON DELETE SET NULL;


--
-- Name: promo_template_overrides promo_template_overrides_template_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_template_overrides
    ADD CONSTRAINT promo_template_overrides_template_id_fkey FOREIGN KEY (template_id) REFERENCES public.promo_templates(id) ON DELETE CASCADE;


--
-- Name: promo_template_overrides promo_template_overrides_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_template_overrides
    ADD CONSTRAINT promo_template_overrides_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: promo_view_counts promo_view_counts_piece_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_view_counts
    ADD CONSTRAINT promo_view_counts_piece_id_fkey FOREIGN KEY (piece_id) REFERENCES public.promo_pieces(id) ON DELETE CASCADE;


--
-- Name: promo_view_counts promo_view_counts_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_view_counts
    ADD CONSTRAINT promo_view_counts_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: promo_zone_overrides promo_zone_overrides_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.promo_zone_overrides
    ADD CONSTRAINT promo_zone_overrides_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: public_command_overrides public_command_overrides_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.public_command_overrides
    ADD CONSTRAINT public_command_overrides_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: ruleta_command_configs ruleta_command_configs_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.ruleta_command_configs
    ADD CONSTRAINT ruleta_command_configs_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: song_request_bans song_request_bans_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_bans
    ADD CONSTRAINT song_request_bans_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: song_request_configs song_request_configs_active_playlist_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_configs
    ADD CONSTRAINT song_request_configs_active_playlist_id_fkey_t FOREIGN KEY (tenant_id, active_playlist_id) REFERENCES public.song_request_playlists(tenant_id, id) ON DELETE SET NULL (active_playlist_id);


--
-- Name: song_request_configs song_request_configs_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_configs
    ADD CONSTRAINT song_request_configs_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: song_request_playlist_items song_request_fallback_track_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_playlist_items
    ADD CONSTRAINT song_request_fallback_track_id_fkey FOREIGN KEY (track_id) REFERENCES public.song_request_tracks(id);


--
-- Name: song_request_playlist_items song_request_fallback_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_playlist_items
    ADD CONSTRAINT song_request_fallback_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: song_request_history song_request_history_track_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_history
    ADD CONSTRAINT song_request_history_track_id_fkey FOREIGN KEY (track_id) REFERENCES public.song_request_tracks(id);


--
-- Name: song_request_history song_request_history_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_history
    ADD CONSTRAINT song_request_history_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: song_request_listen_daily song_request_listen_daily_playlist_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_listen_daily
    ADD CONSTRAINT song_request_listen_daily_playlist_id_fkey_t FOREIGN KEY (tenant_id, playlist_id) REFERENCES public.song_request_playlists(tenant_id, id) ON DELETE CASCADE;


--
-- Name: song_request_listen_tracks song_request_listen_tracks_playlist_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_listen_tracks
    ADD CONSTRAINT song_request_listen_tracks_playlist_id_fkey_t FOREIGN KEY (tenant_id, playlist_id) REFERENCES public.song_request_playlists(tenant_id, id) ON DELETE CASCADE;


--
-- Name: song_request_listen_unplayable song_request_listen_unplayable_playlist_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_listen_unplayable
    ADD CONSTRAINT song_request_listen_unplayable_playlist_id_fkey_t FOREIGN KEY (tenant_id, playlist_id) REFERENCES public.song_request_playlists(tenant_id, id) ON DELETE CASCADE;


--
-- Name: song_request_listen_visitors song_request_listen_visitors_playlist_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_listen_visitors
    ADD CONSTRAINT song_request_listen_visitors_playlist_id_fkey_t FOREIGN KEY (tenant_id, playlist_id) REFERENCES public.song_request_playlists(tenant_id, id) ON DELETE CASCADE;


--
-- Name: song_request_pending song_request_pending_playlist_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_pending
    ADD CONSTRAINT song_request_pending_playlist_id_fkey_t FOREIGN KEY (tenant_id, playlist_id) REFERENCES public.song_request_playlists(tenant_id, id) ON DELETE CASCADE;


--
-- Name: song_request_pending song_request_pending_track_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_pending
    ADD CONSTRAINT song_request_pending_track_id_fkey FOREIGN KEY (track_id) REFERENCES public.song_request_tracks(id);


--
-- Name: song_request_pending song_request_pending_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_pending
    ADD CONSTRAINT song_request_pending_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: song_request_playlist_items song_request_playlist_items_playlist_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_playlist_items
    ADD CONSTRAINT song_request_playlist_items_playlist_id_fkey_t FOREIGN KEY (tenant_id, playlist_id) REFERENCES public.song_request_playlists(tenant_id, id) ON DELETE CASCADE;


--
-- Name: song_request_playlist_votes song_request_playlist_votes_item_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_playlist_votes
    ADD CONSTRAINT song_request_playlist_votes_item_id_fkey_t FOREIGN KEY (tenant_id, item_id) REFERENCES public.song_request_playlist_items(tenant_id, id) ON DELETE CASCADE;


--
-- Name: song_request_playlist_votes song_request_playlist_votes_playlist_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_playlist_votes
    ADD CONSTRAINT song_request_playlist_votes_playlist_id_fkey_t FOREIGN KEY (tenant_id, playlist_id) REFERENCES public.song_request_playlists(tenant_id, id) ON DELETE CASCADE;


--
-- Name: song_request_playlists song_request_playlists_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_playlists
    ADD CONSTRAINT song_request_playlists_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: song_request_queue song_request_queue_track_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_queue
    ADD CONSTRAINT song_request_queue_track_id_fkey FOREIGN KEY (track_id) REFERENCES public.song_request_tracks(id);


--
-- Name: song_request_queue song_request_queue_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_queue
    ADD CONSTRAINT song_request_queue_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: song_request_trusted song_request_trusted_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.song_request_trusted
    ADD CONSTRAINT song_request_trusted_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: sound_alert_reward_files sound_alert_reward_files_media_file_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_alert_reward_files
    ADD CONSTRAINT sound_alert_reward_files_media_file_id_fkey_t FOREIGN KEY (tenant_id, media_file_id) REFERENCES public.timer_media_files(tenant_id, id) ON DELETE SET NULL (media_file_id);


--
-- Name: sound_alert_reward_files sound_alert_reward_files_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_alert_reward_files
    ADD CONSTRAINT sound_alert_reward_files_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: sound_board_bits_transactions sound_board_bits_transactions_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_bits_transactions
    ADD CONSTRAINT sound_board_bits_transactions_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: sound_board_button_effects sound_board_button_effects_button_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_button_effects
    ADD CONSTRAINT sound_board_button_effects_button_id_fkey FOREIGN KEY (button_id) REFERENCES public.sound_board_buttons(id) ON DELETE CASCADE;


--
-- Name: sound_board_button_effects sound_board_button_effects_sound_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_button_effects
    ADD CONSTRAINT sound_board_button_effects_sound_id_fkey FOREIGN KEY (sound_id) REFERENCES public.sound_library_sounds(id);


--
-- Name: sound_board_button_effects sound_board_button_effects_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_button_effects
    ADD CONSTRAINT sound_board_button_effects_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: sound_board_button_media sound_board_button_media_button_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_button_media
    ADD CONSTRAINT sound_board_button_media_button_id_fkey FOREIGN KEY (button_id) REFERENCES public.sound_board_buttons(id) ON DELETE CASCADE;


--
-- Name: sound_board_button_media sound_board_button_media_sound_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_button_media
    ADD CONSTRAINT sound_board_button_media_sound_id_fkey FOREIGN KEY (sound_id) REFERENCES public.sound_library_sounds(id);


--
-- Name: sound_board_button_media sound_board_button_media_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_button_media
    ADD CONSTRAINT sound_board_button_media_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: sound_board_button_rewards sound_board_button_rewards_board_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_button_rewards
    ADD CONSTRAINT sound_board_button_rewards_board_id_fkey FOREIGN KEY (board_id) REFERENCES public.sound_boards(id) ON DELETE CASCADE;


--
-- Name: sound_board_button_rewards sound_board_button_rewards_button_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_button_rewards
    ADD CONSTRAINT sound_board_button_rewards_button_id_fkey FOREIGN KEY (button_id) REFERENCES public.sound_board_buttons(id) ON DELETE CASCADE;


--
-- Name: sound_board_button_rewards sound_board_button_rewards_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_button_rewards
    ADD CONSTRAINT sound_board_button_rewards_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: sound_board_buttons sound_board_buttons_board_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_buttons
    ADD CONSTRAINT sound_board_buttons_board_id_fkey FOREIGN KEY (board_id) REFERENCES public.sound_boards(id) ON DELETE CASCADE;


--
-- Name: sound_board_buttons sound_board_buttons_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_buttons
    ADD CONSTRAINT sound_board_buttons_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: sound_board_channels sound_board_channels_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_channels
    ADD CONSTRAINT sound_board_channels_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: sound_board_plays sound_board_plays_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_plays
    ADD CONSTRAINT sound_board_plays_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: sound_board_queue_events sound_board_queue_events_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_queue_events
    ADD CONSTRAINT sound_board_queue_events_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: sound_board_redemptions sound_board_redemptions_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_board_redemptions
    ADD CONSTRAINT sound_board_redemptions_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: sound_boards sound_boards_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_boards
    ADD CONSTRAINT sound_boards_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: sound_library_favorites sound_library_favorites_sound_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_library_favorites
    ADD CONSTRAINT sound_library_favorites_sound_id_fkey FOREIGN KEY (sound_id) REFERENCES public.sound_library_sounds(id) ON DELETE CASCADE;


--
-- Name: sound_library_favorites sound_library_favorites_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_library_favorites
    ADD CONSTRAINT sound_library_favorites_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: sound_library_notices sound_library_notices_report_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_library_notices
    ADD CONSTRAINT sound_library_notices_report_id_fkey FOREIGN KEY (report_id) REFERENCES public.sound_library_reports(id);


--
-- Name: sound_library_notices sound_library_notices_sound_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_library_notices
    ADD CONSTRAINT sound_library_notices_sound_id_fkey FOREIGN KEY (sound_id) REFERENCES public.sound_library_sounds(id);


--
-- Name: sound_library_notices sound_library_notices_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_library_notices
    ADD CONSTRAINT sound_library_notices_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: sound_library_reports sound_library_reports_sound_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_library_reports
    ADD CONSTRAINT sound_library_reports_sound_id_fkey FOREIGN KEY (sound_id) REFERENCES public.sound_library_sounds(id);


--
-- Name: sound_library_reports sound_library_reports_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_library_reports
    ADD CONSTRAINT sound_library_reports_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: sound_library_settings sound_library_settings_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_library_settings
    ADD CONSTRAINT sound_library_settings_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: sound_library_sounds sound_library_sounds_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_library_sounds
    ADD CONSTRAINT sound_library_sounds_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: sound_library_tags sound_library_tags_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_library_tags
    ADD CONSTRAINT sound_library_tags_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: sound_library_terms_acceptances sound_library_terms_acceptances_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.sound_library_terms_acceptances
    ADD CONSTRAINT sound_library_terms_acceptances_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: speak_chat_config_history speak_chat_config_history_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.speak_chat_config_history
    ADD CONSTRAINT speak_chat_config_history_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: speak_chat_configs speak_chat_configs_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.speak_chat_configs
    ADD CONSTRAINT speak_chat_configs_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: speak_chat_usage_log speak_chat_usage_log_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.speak_chat_usage_log
    ADD CONSTRAINT speak_chat_usage_log_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: speak_chat_usage_backup speak_chat_usage_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.speak_chat_usage_backup
    ADD CONSTRAINT speak_chat_usage_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: system_admins system_admins_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.system_admins
    ADD CONSTRAINT system_admins_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: tcg_free_pack_claims tcg_free_pack_claims_owner_account_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tcg_free_pack_claims
    ADD CONSTRAINT tcg_free_pack_claims_owner_account_id_fkey FOREIGN KEY (owner_account_id) REFERENCES public.users(id);


--
-- Name: tcg_free_pack_claims tcg_free_pack_claims_sobre_tier_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tcg_free_pack_claims
    ADD CONSTRAINT tcg_free_pack_claims_sobre_tier_id_fkey FOREIGN KEY (sobre_tier_id) REFERENCES public.card_sobre_tiers(id);


--
-- Name: tenant_addons tenant_addons_capability_key_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_addons
    ADD CONSTRAINT tenant_addons_capability_key_fkey FOREIGN KEY (capability_key) REFERENCES public.capabilities(key) ON UPDATE CASCADE;


--
-- Name: tenant_addons tenant_addons_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_addons
    ADD CONSTRAINT tenant_addons_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: tenant_autopay_attempts tenant_autopay_attempts_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_autopay_attempts
    ADD CONSTRAINT tenant_autopay_attempts_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: tenant_billing_profile tenant_billing_profile_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_billing_profile
    ADD CONSTRAINT tenant_billing_profile_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: tenant_billing_reminders tenant_billing_reminders_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_billing_reminders
    ADD CONSTRAINT tenant_billing_reminders_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: tenant_buyer_mfa tenant_buyer_mfa_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_buyer_mfa
    ADD CONSTRAINT tenant_buyer_mfa_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: tenant_buyer_recovery_codes tenant_buyer_recovery_codes_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_buyer_recovery_codes
    ADD CONSTRAINT tenant_buyer_recovery_codes_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: tenant_credentials tenant_credentials_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_credentials
    ADD CONSTRAINT tenant_credentials_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: tenant_entitlement_overrides tenant_entitlement_overrides_capability_key_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_entitlement_overrides
    ADD CONSTRAINT tenant_entitlement_overrides_capability_key_fkey FOREIGN KEY (capability_key) REFERENCES public.capabilities(key) ON UPDATE CASCADE ON DELETE CASCADE;


--
-- Name: tenant_entitlement_overrides tenant_entitlement_overrides_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_entitlement_overrides
    ADD CONSTRAINT tenant_entitlement_overrides_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: tenant_invitations tenant_invitations_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_invitations
    ADD CONSTRAINT tenant_invitations_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: tenant_keys tenant_keys_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_keys
    ADD CONSTRAINT tenant_keys_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: tenant_members tenant_members_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_members
    ADD CONSTRAINT tenant_members_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: tenant_members tenant_members_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_members
    ADD CONSTRAINT tenant_members_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: tenant_payments tenant_payments_plan_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_payments
    ADD CONSTRAINT tenant_payments_plan_id_fkey FOREIGN KEY (plan_id) REFERENCES public.plans(id);


--
-- Name: tenant_payments tenant_payments_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_payments
    ADD CONSTRAINT tenant_payments_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: tenant_provider_config tenant_provider_config_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_provider_config
    ADD CONSTRAINT tenant_provider_config_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: tenant_subscriptions tenant_subscriptions_plan_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_subscriptions
    ADD CONSTRAINT tenant_subscriptions_plan_id_fkey FOREIGN KEY (plan_id) REFERENCES public.plans(id);


--
-- Name: tenant_subscriptions tenant_subscriptions_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tenant_subscriptions
    ADD CONSTRAINT tenant_subscriptions_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: tier_history tier_history_changed_by_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tier_history
    ADD CONSTRAINT tier_history_changed_by_fkey FOREIGN KEY (changed_by) REFERENCES public.users(id);


--
-- Name: tier_history tier_history_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tier_history
    ADD CONSTRAINT tier_history_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: timer_manual_happyhour timer_manual_happyhour_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.timer_manual_happyhour
    ADD CONSTRAINT timer_manual_happyhour_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: tips_configs tips_configs_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tips_configs
    ADD CONSTRAINT tips_configs_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: title_game_sync_settings title_game_sync_settings_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.title_game_sync_settings
    ADD CONSTRAINT title_game_sync_settings_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: tournament_blue_shell_rules tournament_blue_shell_rules_tournament_edition_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_blue_shell_rules
    ADD CONSTRAINT tournament_blue_shell_rules_tournament_edition_id_fkey_t FOREIGN KEY (tenant_id, tournament_edition_id) REFERENCES public.tournament_editions(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_call_applications tournament_call_applications_channel_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_call_applications
    ADD CONSTRAINT tournament_call_applications_channel_user_id_fkey FOREIGN KEY (channel_user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: tournament_call_applications tournament_call_applications_reviewed_by_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_call_applications
    ADD CONSTRAINT tournament_call_applications_reviewed_by_fkey FOREIGN KEY (reviewed_by) REFERENCES public.users(id) ON DELETE SET NULL;


--
-- Name: tournament_call_applications tournament_call_applications_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_call_applications
    ADD CONSTRAINT tournament_call_applications_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: tournament_call_contribution_events tournament_call_contribution_events_actor_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_call_contribution_events
    ADD CONSTRAINT tournament_call_contribution_events_actor_id_fkey FOREIGN KEY (actor_id) REFERENCES public.users(id) ON DELETE SET NULL;


--
-- Name: tournament_call_contribution_events tournament_call_contribution_events_contribution_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_call_contribution_events
    ADD CONSTRAINT tournament_call_contribution_events_contribution_id_fkey FOREIGN KEY (contribution_id) REFERENCES public.tournament_call_contributions(id) ON DELETE RESTRICT;


--
-- Name: tournament_call_contributions tournament_call_contributions_application_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_call_contributions
    ADD CONSTRAINT tournament_call_contributions_application_id_fkey FOREIGN KEY (application_id) REFERENCES public.tournament_call_applications(id) ON DELETE SET NULL;


--
-- Name: tournament_call_contributions tournament_call_contributions_confirmed_by_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_call_contributions
    ADD CONSTRAINT tournament_call_contributions_confirmed_by_fkey FOREIGN KEY (confirmed_by) REFERENCES public.users(id) ON DELETE SET NULL;


--
-- Name: tournament_call_contributions tournament_call_contributions_payment_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_call_contributions
    ADD CONSTRAINT tournament_call_contributions_payment_id_fkey FOREIGN KEY (payment_id) REFERENCES public.supporter_payments(id) ON DELETE RESTRICT;


--
-- Name: tournament_call_donation_intents tournament_call_donation_intents_channel_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_call_donation_intents
    ADD CONSTRAINT tournament_call_donation_intents_channel_user_id_fkey FOREIGN KEY (channel_user_id) REFERENCES public.users(id) ON DELETE SET NULL;


--
-- Name: tournament_call_donation_intents tournament_call_donation_intents_contribution_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_call_donation_intents
    ADD CONSTRAINT tournament_call_donation_intents_contribution_id_fkey FOREIGN KEY (contribution_id) REFERENCES public.tournament_call_contributions(id) ON DELETE RESTRICT;


--
-- Name: tournament_call_donation_intents tournament_call_donation_intents_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_call_donation_intents
    ADD CONSTRAINT tournament_call_donation_intents_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE SET NULL;


--
-- Name: tournament_divisions tournament_divisions_tournament_edition_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_divisions
    ADD CONSTRAINT tournament_divisions_tournament_edition_id_fkey_t FOREIGN KEY (tenant_id, tournament_edition_id) REFERENCES public.tournament_editions(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_editions tournament_editions_channel_owner_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_editions
    ADD CONSTRAINT tournament_editions_channel_owner_id_fkey FOREIGN KEY (channel_owner_id) REFERENCES public.users(id);


--
-- Name: tournament_fortnite_configs tournament_fortnite_configs_tournament_edition_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_configs
    ADD CONSTRAINT tournament_fortnite_configs_tournament_edition_id_fkey_t FOREIGN KEY (tenant_id, tournament_edition_id) REFERENCES public.tournament_editions(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_fortnite_files tournament_fortnite_files_tournament_edition_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_files
    ADD CONSTRAINT tournament_fortnite_files_tournament_edition_id_fkey_t FOREIGN KEY (tenant_id, tournament_edition_id) REFERENCES public.tournament_editions(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_fortnite_games tournament_fortnite_games_session_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_games
    ADD CONSTRAINT tournament_fortnite_games_session_id_fkey_t FOREIGN KEY (tenant_id, session_id) REFERENCES public.tournament_fortnite_sessions(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_fortnite_group_teams tournament_fortnite_group_teams_group_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_group_teams
    ADD CONSTRAINT tournament_fortnite_group_teams_group_id_fkey_t FOREIGN KEY (tenant_id, group_id) REFERENCES public.tournament_fortnite_groups(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_fortnite_group_teams tournament_fortnite_group_teams_team_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_group_teams
    ADD CONSTRAINT tournament_fortnite_group_teams_team_id_fkey_t FOREIGN KEY (tenant_id, team_id) REFERENCES public.tournament_teams(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_fortnite_groups tournament_fortnite_groups_tournament_edition_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_groups
    ADD CONSTRAINT tournament_fortnite_groups_tournament_edition_id_fkey_t FOREIGN KEY (tenant_id, tournament_edition_id) REFERENCES public.tournament_editions(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_fortnite_reports tournament_fortnite_reports_game_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_reports
    ADD CONSTRAINT tournament_fortnite_reports_game_id_fkey_t FOREIGN KEY (tenant_id, game_id) REFERENCES public.tournament_fortnite_games(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_fortnite_reports tournament_fortnite_reports_participant_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_reports
    ADD CONSTRAINT tournament_fortnite_reports_participant_id_fkey_t FOREIGN KEY (tenant_id, participant_id) REFERENCES public.tournament_participants(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_fortnite_reports tournament_fortnite_reports_screenshot_file_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_reports
    ADD CONSTRAINT tournament_fortnite_reports_screenshot_file_id_fkey_t FOREIGN KEY (tenant_id, screenshot_file_id) REFERENCES public.tournament_fortnite_files(tenant_id, id) ON DELETE SET NULL (screenshot_file_id);


--
-- Name: tournament_fortnite_reports tournament_fortnite_reports_team_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_reports
    ADD CONSTRAINT tournament_fortnite_reports_team_id_fkey_t FOREIGN KEY (tenant_id, team_id) REFERENCES public.tournament_teams(tenant_id, id) ON DELETE SET NULL (team_id);


--
-- Name: tournament_fortnite_result_audit tournament_fortnite_result_audit_game_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_result_audit
    ADD CONSTRAINT tournament_fortnite_result_audit_game_id_fkey_t FOREIGN KEY (tenant_id, game_id) REFERENCES public.tournament_fortnite_games(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_fortnite_result_audit tournament_fortnite_result_audit_team_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_result_audit
    ADD CONSTRAINT tournament_fortnite_result_audit_team_id_fkey_t FOREIGN KEY (tenant_id, team_id) REFERENCES public.tournament_teams(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_fortnite_result_audit tournament_fortnite_result_audit_tournament_edition_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_result_audit
    ADD CONSTRAINT tournament_fortnite_result_audit_tournament_edition_id_fkey_t FOREIGN KEY (tenant_id, tournament_edition_id) REFERENCES public.tournament_editions(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_fortnite_results tournament_fortnite_results_game_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_results
    ADD CONSTRAINT tournament_fortnite_results_game_id_fkey_t FOREIGN KEY (tenant_id, game_id) REFERENCES public.tournament_fortnite_games(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_fortnite_results tournament_fortnite_results_team_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_results
    ADD CONSTRAINT tournament_fortnite_results_team_id_fkey_t FOREIGN KEY (tenant_id, team_id) REFERENCES public.tournament_teams(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_fortnite_session_checkins tournament_fortnite_session_checkins_participant_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_session_checkins
    ADD CONSTRAINT tournament_fortnite_session_checkins_participant_id_fkey_t FOREIGN KEY (tenant_id, participant_id) REFERENCES public.tournament_participants(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_fortnite_session_checkins tournament_fortnite_session_checkins_session_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_session_checkins
    ADD CONSTRAINT tournament_fortnite_session_checkins_session_id_fkey_t FOREIGN KEY (tenant_id, session_id) REFERENCES public.tournament_fortnite_sessions(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_fortnite_sessions tournament_fortnite_sessions_group_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_sessions
    ADD CONSTRAINT tournament_fortnite_sessions_group_id_fkey_t FOREIGN KEY (tenant_id, group_id) REFERENCES public.tournament_fortnite_groups(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_fortnite_sessions tournament_fortnite_sessions_tournament_edition_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_fortnite_sessions
    ADD CONSTRAINT tournament_fortnite_sessions_tournament_edition_id_fkey_t FOREIGN KEY (tenant_id, tournament_edition_id) REFERENCES public.tournament_editions(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_games tournament_games_tournament_match_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_games
    ADD CONSTRAINT tournament_games_tournament_match_id_fkey_t FOREIGN KEY (tenant_id, tournament_match_id) REFERENCES public.tournament_matches(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_games tournament_games_winner_team_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_games
    ADD CONSTRAINT tournament_games_winner_team_id_fkey_t FOREIGN KEY (tenant_id, winner_team_id) REFERENCES public.tournament_teams(tenant_id, id);


--
-- Name: tournament_lp_snapshots tournament_lp_snapshots_tournament_participant_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_lp_snapshots
    ADD CONSTRAINT tournament_lp_snapshots_tournament_participant_id_fkey_t FOREIGN KEY (tenant_id, tournament_participant_id) REFERENCES public.tournament_participants(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_matches tournament_matches_team_a_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_matches
    ADD CONSTRAINT tournament_matches_team_a_id_fkey_t FOREIGN KEY (tenant_id, team_a_id) REFERENCES public.tournament_teams(tenant_id, id);


--
-- Name: tournament_matches tournament_matches_team_b_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_matches
    ADD CONSTRAINT tournament_matches_team_b_id_fkey_t FOREIGN KEY (tenant_id, team_b_id) REFERENCES public.tournament_teams(tenant_id, id);


--
-- Name: tournament_matches tournament_matches_tournament_edition_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_matches
    ADD CONSTRAINT tournament_matches_tournament_edition_id_fkey_t FOREIGN KEY (tenant_id, tournament_edition_id) REFERENCES public.tournament_editions(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_matches tournament_matches_winner_team_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_matches
    ADD CONSTRAINT tournament_matches_winner_team_id_fkey_t FOREIGN KEY (tenant_id, winner_team_id) REFERENCES public.tournament_teams(tenant_id, id);


--
-- Name: tournament_overlay_configs tournament_overlay_configs_tournament_participant_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_overlay_configs
    ADD CONSTRAINT tournament_overlay_configs_tournament_participant_id_fkey_t FOREIGN KEY (tenant_id, tournament_participant_id) REFERENCES public.tournament_participants(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_participants tournament_participants_account_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_participants
    ADD CONSTRAINT tournament_participants_account_id_fkey_t FOREIGN KEY (tenant_id, account_id) REFERENCES public.accounts(tenant_id, id);


--
-- Name: tournament_participants tournament_participants_game_account_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_participants
    ADD CONSTRAINT tournament_participants_game_account_id_fkey_t FOREIGN KEY (tenant_id, game_account_id) REFERENCES public.linked_game_accounts(tenant_id, id) ON DELETE SET NULL (game_account_id);


--
-- Name: tournament_participants tournament_participants_team_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_participants
    ADD CONSTRAINT tournament_participants_team_id_fkey_t FOREIGN KEY (tenant_id, team_id) REFERENCES public.tournament_teams(tenant_id, id);


--
-- Name: tournament_participants tournament_participants_tournament_division_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_participants
    ADD CONSTRAINT tournament_participants_tournament_division_id_fkey_t FOREIGN KEY (tenant_id, tournament_division_id) REFERENCES public.tournament_divisions(tenant_id, id);


--
-- Name: tournament_participants tournament_participants_tournament_edition_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_participants
    ADD CONSTRAINT tournament_participants_tournament_edition_id_fkey_t FOREIGN KEY (tenant_id, tournament_edition_id) REFERENCES public.tournament_editions(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_prize_tiers tournament_prize_tiers_tournament_division_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_prize_tiers
    ADD CONSTRAINT tournament_prize_tiers_tournament_division_id_fkey_t FOREIGN KEY (tenant_id, tournament_division_id) REFERENCES public.tournament_divisions(tenant_id, id);


--
-- Name: tournament_prize_tiers tournament_prize_tiers_tournament_edition_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_prize_tiers
    ADD CONSTRAINT tournament_prize_tiers_tournament_edition_id_fkey_t FOREIGN KEY (tenant_id, tournament_edition_id) REFERENCES public.tournament_editions(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_punishment_types tournament_punishment_types_tournament_edition_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_punishment_types
    ADD CONSTRAINT tournament_punishment_types_tournament_edition_id_fkey_t FOREIGN KEY (tenant_id, tournament_edition_id) REFERENCES public.tournament_editions(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_riot_configs tournament_riot_configs_channel_owner_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_riot_configs
    ADD CONSTRAINT tournament_riot_configs_channel_owner_id_fkey FOREIGN KEY (channel_owner_id) REFERENCES public.users(id);


--
-- Name: tournament_rule_documents tournament_rule_documents_tournament_edition_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_rule_documents
    ADD CONSTRAINT tournament_rule_documents_tournament_edition_id_fkey_t FOREIGN KEY (tenant_id, tournament_edition_id) REFERENCES public.tournament_editions(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_rule_documents tournament_rule_documents_updated_by_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_rule_documents
    ADD CONSTRAINT tournament_rule_documents_updated_by_user_id_fkey FOREIGN KEY (updated_by_user_id) REFERENCES public.users(id);


--
-- Name: tournament_shell_events tournament_shell_events_fulfilled_by_staff_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_shell_events
    ADD CONSTRAINT tournament_shell_events_fulfilled_by_staff_id_fkey FOREIGN KEY (fulfilled_by_staff_id) REFERENCES public.users(id);


--
-- Name: tournament_shell_events tournament_shell_events_punishment_type_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_shell_events
    ADD CONSTRAINT tournament_shell_events_punishment_type_id_fkey_t FOREIGN KEY (tenant_id, punishment_type_id) REFERENCES public.tournament_punishment_types(tenant_id, id);


--
-- Name: tournament_shell_events tournament_shell_events_source_participant_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_shell_events
    ADD CONSTRAINT tournament_shell_events_source_participant_id_fkey_t FOREIGN KEY (tenant_id, source_participant_id) REFERENCES public.tournament_participants(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_shell_events tournament_shell_events_target_participant_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_shell_events
    ADD CONSTRAINT tournament_shell_events_target_participant_id_fkey_t FOREIGN KEY (tenant_id, target_participant_id) REFERENCES public.tournament_participants(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_shell_events tournament_shell_events_tournament_edition_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_shell_events
    ADD CONSTRAINT tournament_shell_events_tournament_edition_id_fkey_t FOREIGN KEY (tenant_id, tournament_edition_id) REFERENCES public.tournament_editions(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_shell_events tournament_shell_events_trigger_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_shell_events
    ADD CONSTRAINT tournament_shell_events_trigger_id_fkey_t FOREIGN KEY (tenant_id, trigger_id) REFERENCES public.tournament_shell_triggers(tenant_id, id);


--
-- Name: tournament_shell_inventories tournament_shell_inventories_tournament_participant_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_shell_inventories
    ADD CONSTRAINT tournament_shell_inventories_tournament_participant_id_fkey_t FOREIGN KEY (tenant_id, tournament_participant_id) REFERENCES public.tournament_participants(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_shell_triggers tournament_shell_triggers_tournament_edition_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_shell_triggers
    ADD CONSTRAINT tournament_shell_triggers_tournament_edition_id_fkey_t FOREIGN KEY (tenant_id, tournament_edition_id) REFERENCES public.tournament_editions(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_sponsors tournament_sponsors_tournament_edition_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_sponsors
    ADD CONSTRAINT tournament_sponsors_tournament_edition_id_fkey_t FOREIGN KEY (tenant_id, tournament_edition_id) REFERENCES public.tournament_editions(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_teams tournament_teams_tournament_edition_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_teams
    ADD CONSTRAINT tournament_teams_tournament_edition_id_fkey_t FOREIGN KEY (tenant_id, tournament_edition_id) REFERENCES public.tournament_editions(tenant_id, id) ON DELETE CASCADE;


--
-- Name: tournament_win_conditions tournament_win_conditions_tournament_edition_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.tournament_win_conditions
    ADD CONSTRAINT tournament_win_conditions_tournament_edition_id_fkey_t FOREIGN KEY (tenant_id, tournament_edition_id) REFERENCES public.tournament_editions(tenant_id, id) ON DELETE CASCADE;


--
-- Name: twitch_lead_moderators_seen twitch_lead_moderators_seen_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.twitch_lead_moderators_seen
    ADD CONSTRAINT twitch_lead_moderators_seen_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: upgrade_attempt_log upgrade_attempt_log_card_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.upgrade_attempt_log
    ADD CONSTRAINT upgrade_attempt_log_card_id_fkey FOREIGN KEY (card_id) REFERENCES public.cards(id);


--
-- Name: upgrade_attempt_log upgrade_attempt_log_instance_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.upgrade_attempt_log
    ADD CONSTRAINT upgrade_attempt_log_instance_id_fkey_t FOREIGN KEY (tenant_id, instance_id) REFERENCES public.player_card_instances(tenant_id, id);


--
-- Name: upgrade_attempt_log upgrade_attempt_log_owner_account_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.upgrade_attempt_log
    ADD CONSTRAINT upgrade_attempt_log_owner_account_id_fkey FOREIGN KEY (owner_account_id) REFERENCES public.users(id);


--
-- Name: usage_counters usage_counters_capability_key_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.usage_counters
    ADD CONSTRAINT usage_counters_capability_key_fkey FOREIGN KEY (capability_key) REFERENCES public.capabilities(key) ON UPDATE CASCADE ON DELETE CASCADE;


--
-- Name: usage_counters usage_counters_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.usage_counters
    ADD CONSTRAINT usage_counters_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: user_achievements user_achievements_achievement_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.user_achievements
    ADD CONSTRAINT user_achievements_achievement_id_fkey_t FOREIGN KEY (tenant_id, achievement_id) REFERENCES public.xp_achievements(tenant_id, id) ON DELETE CASCADE;


--
-- Name: user_coins user_coins_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.user_coins
    ADD CONSTRAINT user_coins_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id);


--
-- Name: user_fortnite_sprites user_fortnite_sprites_sprite_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.user_fortnite_sprites
    ADD CONSTRAINT user_fortnite_sprites_sprite_id_fkey FOREIGN KEY (sprite_id) REFERENCES public.fortnite_sprites(id) ON DELETE CASCADE;


--
-- Name: user_fortnite_sprites user_fortnite_sprites_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.user_fortnite_sprites
    ADD CONSTRAINT user_fortnite_sprites_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: user_spirit_notification_prefs user_spirit_notification_prefs_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.user_spirit_notification_prefs
    ADD CONSTRAINT user_spirit_notification_prefs_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: user_subscription_tiers user_subscription_tiers_granted_by_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.user_subscription_tiers
    ADD CONSTRAINT user_subscription_tiers_granted_by_fkey FOREIGN KEY (granted_by) REFERENCES public.users(id);


--
-- Name: user_subscription_tiers user_subscription_tiers_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.user_subscription_tiers
    ADD CONSTRAINT user_subscription_tiers_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: username_history username_history_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.username_history
    ADD CONSTRAINT username_history_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: users users_account_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.users
    ADD CONSTRAINT users_account_id_fkey FOREIGN KEY (account_id) REFERENCES public.accounts(id);


--
-- Name: users users_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.users
    ADD CONSTRAINT users_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: viewer_role_channels viewer_role_channels_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.viewer_role_channels
    ADD CONSTRAINT viewer_role_channels_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: viewer_roles viewer_roles_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.viewer_roles
    ADD CONSTRAINT viewer_roles_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: viewer_token_epoch viewer_token_epoch_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.viewer_token_epoch
    ADD CONSTRAINT viewer_token_epoch_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: watchtime_adjustments watchtime_adjustments_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.watchtime_adjustments
    ADD CONSTRAINT watchtime_adjustments_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: watchtime_command_configs watchtime_command_configs_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.watchtime_command_configs
    ADD CONSTRAINT watchtime_command_configs_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: watchtime_streams watchtime_streams_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.watchtime_streams
    ADD CONSTRAINT watchtime_streams_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: watchtime_totals watchtime_totals_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.watchtime_totals
    ADD CONSTRAINT watchtime_totals_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: wheel_pending_deliveries wheel_pending_deliveries_resolved_by_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.wheel_pending_deliveries
    ADD CONSTRAINT wheel_pending_deliveries_resolved_by_fkey FOREIGN KEY (resolved_by) REFERENCES public.users(id) ON DELETE SET NULL;


--
-- Name: wheel_pending_deliveries wheel_pending_deliveries_spin_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.wheel_pending_deliveries
    ADD CONSTRAINT wheel_pending_deliveries_spin_id_fkey_t FOREIGN KEY (tenant_id, spin_id) REFERENCES public.wheel_spins(tenant_id, id) ON DELETE CASCADE;


--
-- Name: wheel_pending_deliveries wheel_pending_deliveries_viewer_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.wheel_pending_deliveries
    ADD CONSTRAINT wheel_pending_deliveries_viewer_user_id_fkey FOREIGN KEY (viewer_user_id) REFERENCES public.users(id) ON DELETE SET NULL;


--
-- Name: wheel_pending_deliveries wheel_pending_deliveries_wheel_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.wheel_pending_deliveries
    ADD CONSTRAINT wheel_pending_deliveries_wheel_id_fkey_t FOREIGN KEY (tenant_id, wheel_id) REFERENCES public.wheels(tenant_id, id) ON DELETE CASCADE;


--
-- Name: wheel_raffle_configs wheel_raffle_configs_wheel_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.wheel_raffle_configs
    ADD CONSTRAINT wheel_raffle_configs_wheel_id_fkey_t FOREIGN KEY (tenant_id, wheel_id) REFERENCES public.wheels(tenant_id, id) ON DELETE CASCADE;


--
-- Name: wheel_raffle_entries wheel_raffle_entries_viewer_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.wheel_raffle_entries
    ADD CONSTRAINT wheel_raffle_entries_viewer_user_id_fkey FOREIGN KEY (viewer_user_id) REFERENCES public.users(id) ON DELETE SET NULL;


--
-- Name: wheel_raffle_entries wheel_raffle_entries_wheel_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.wheel_raffle_entries
    ADD CONSTRAINT wheel_raffle_entries_wheel_id_fkey_t FOREIGN KEY (tenant_id, wheel_id) REFERENCES public.wheels(tenant_id, id) ON DELETE CASCADE;


--
-- Name: wheel_segments wheel_segments_wheel_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.wheel_segments
    ADD CONSTRAINT wheel_segments_wheel_id_fkey_t FOREIGN KEY (tenant_id, wheel_id) REFERENCES public.wheels(tenant_id, id) ON DELETE CASCADE;


--
-- Name: wheel_spins wheel_spins_result_segment_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.wheel_spins
    ADD CONSTRAINT wheel_spins_result_segment_id_fkey_t FOREIGN KEY (tenant_id, result_segment_id) REFERENCES public.wheel_segments(tenant_id, id) ON DELETE SET NULL (result_segment_id);


--
-- Name: wheel_spins wheel_spins_spinner_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.wheel_spins
    ADD CONSTRAINT wheel_spins_spinner_user_id_fkey FOREIGN KEY (spinner_user_id) REFERENCES public.users(id) ON DELETE SET NULL;


--
-- Name: wheel_spins wheel_spins_wheel_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.wheel_spins
    ADD CONSTRAINT wheel_spins_wheel_id_fkey_t FOREIGN KEY (tenant_id, wheel_id) REFERENCES public.wheels(tenant_id, id) ON DELETE CASCADE;


--
-- Name: wheel_wallet_sources wheel_wallet_sources_wheel_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.wheel_wallet_sources
    ADD CONSTRAINT wheel_wallet_sources_wheel_id_fkey_t FOREIGN KEY (tenant_id, wheel_id) REFERENCES public.wheels(tenant_id, id) ON DELETE CASCADE;


--
-- Name: wheel_wallets wheel_wallets_channel_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.wheel_wallets
    ADD CONSTRAINT wheel_wallets_channel_id_fkey FOREIGN KEY (channel_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: wheel_wallets wheel_wallets_viewer_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.wheel_wallets
    ADD CONSTRAINT wheel_wallets_viewer_user_id_fkey FOREIGN KEY (viewer_user_id) REFERENCES public.users(id) ON DELETE SET NULL;


--
-- Name: wheels wheels_channel_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.wheels
    ADD CONSTRAINT wheels_channel_id_fkey FOREIGN KEY (channel_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: xp_store_purchases xp_store_purchases_item_id_fkey_t; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.xp_store_purchases
    ADD CONSTRAINT xp_store_purchases_item_id_fkey_t FOREIGN KEY (tenant_id, item_id) REFERENCES public.xp_store_items(tenant_id, id) ON DELETE CASCADE;


--
-- Name: account_link_events; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.account_link_events ENABLE ROW LEVEL SECURITY;

--
-- Name: accounts; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.accounts ENABLE ROW LEVEL SECURITY;

--
-- Name: admin_mod_actions; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.admin_mod_actions ENABLE ROW LEVEL SECURITY;

--
-- Name: ai_usage_logs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.ai_usage_logs ENABLE ROW LEVEL SECURITY;

--
-- Name: banned_words; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.banned_words ENABLE ROW LEVEL SECURITY;

--
-- Name: billing_profiles; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.billing_profiles ENABLE ROW LEVEL SECURITY;

--
-- Name: bot_tokens; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.bot_tokens ENABLE ROW LEVEL SECURITY;

--
-- Name: channel_bot_entries; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.channel_bot_entries ENABLE ROW LEVEL SECURITY;

--
-- Name: channel_emote_reports; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.channel_emote_reports ENABLE ROW LEVEL SECURITY;

--
-- Name: channel_emote_settings; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.channel_emote_settings ENABLE ROW LEVEL SECURITY;

--
-- Name: channel_emote_uploaders; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.channel_emote_uploaders ENABLE ROW LEVEL SECURITY;

--
-- Name: channel_emotes; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.channel_emotes ENABLE ROW LEVEL SECURITY;

--
-- Name: channel_followers; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.channel_followers ENABLE ROW LEVEL SECURITY;

--
-- Name: chat_messages; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.chat_messages ENABLE ROW LEVEL SECURITY;

--
-- Name: chat_overlay_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.chat_overlay_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: clip_command_blocks; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.clip_command_blocks ENABLE ROW LEVEL SECURITY;

--
-- Name: clip_command_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.clip_command_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: clip_command_history; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.clip_command_history ENABLE ROW LEVEL SECURITY;

--
-- Name: coin_discount_uses; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.coin_discount_uses ENABLE ROW LEVEL SECURITY;

--
-- Name: coin_flags; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.coin_flags ENABLE ROW LEVEL SECURITY;

--
-- Name: coin_pending_orders; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.coin_pending_orders ENABLE ROW LEVEL SECURITY;

--
-- Name: coin_purchases; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.coin_purchases ENABLE ROW LEVEL SECURITY;

--
-- Name: coin_referrals; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.coin_referrals ENABLE ROW LEVEL SECURITY;

--
-- Name: coin_transactions; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.coin_transactions ENABLE ROW LEVEL SECURITY;

--
-- Name: coin_transfers; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.coin_transfers ENABLE ROW LEVEL SECURITY;

--
-- Name: command_counters; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.command_counters ENABLE ROW LEVEL SECURITY;

--
-- Name: command_settings; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.command_settings ENABLE ROW LEVEL SECURITY;

--
-- Name: command_uses; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.command_uses ENABLE ROW LEVEL SECURITY;

--
-- Name: credential_access_log; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.credential_access_log ENABLE ROW LEVEL SECURITY;

--
-- Name: credit_purchases; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.credit_purchases ENABLE ROW LEVEL SECURITY;

--
-- Name: custom_commands; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.custom_commands ENABLE ROW LEVEL SECURITY;

--
-- Name: decatron_ai_channel_config; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.decatron_ai_channel_config ENABLE ROW LEVEL SECURITY;

--
-- Name: decatron_ai_channel_permissions; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.decatron_ai_channel_permissions ENABLE ROW LEVEL SECURITY;

--
-- Name: decatron_ai_usage; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.decatron_ai_usage ENABLE ROW LEVEL SECURITY;

--
-- Name: decatron_chat_conversations; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.decatron_chat_conversations ENABLE ROW LEVEL SECURITY;

--
-- Name: decatron_chat_messages; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.decatron_chat_messages ENABLE ROW LEVEL SECURITY;

--
-- Name: decatron_chat_permissions; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.decatron_chat_permissions ENABLE ROW LEVEL SECURITY;

--
-- Name: desktop_devices; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.desktop_devices ENABLE ROW LEVEL SECURITY;

--
-- Name: discord_alert_messages; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.discord_alert_messages ENABLE ROW LEVEL SECURITY;

--
-- Name: discord_design_templates; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.discord_design_templates ENABLE ROW LEVEL SECURITY;

--
-- Name: discord_guild_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.discord_guild_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: discord_live_alerts; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.discord_live_alerts ENABLE ROW LEVEL SECURITY;

--
-- Name: discord_member_actions; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.discord_member_actions ENABLE ROW LEVEL SECURITY;

--
-- Name: discord_member_logs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.discord_member_logs ENABLE ROW LEVEL SECURITY;

--
-- Name: discord_server_applies; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.discord_server_applies ENABLE ROW LEVEL SECURITY;

--
-- Name: discord_server_drafts; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.discord_server_drafts ENABLE ROW LEVEL SECURITY;

--
-- Name: discord_template_bindings; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.discord_template_bindings ENABLE ROW LEVEL SECURITY;

--
-- Name: discord_template_publications; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.discord_template_publications ENABLE ROW LEVEL SECURITY;

--
-- Name: discord_template_reports; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.discord_template_reports ENABLE ROW LEVEL SECURITY;

--
-- Name: discord_template_uses; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.discord_template_uses ENABLE ROW LEVEL SECURITY;

--
-- Name: discord_welcome_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.discord_welcome_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: entitlement_events; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.entitlement_events ENABLE ROW LEVEL SECURITY;

--
-- Name: event_alerts_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.event_alerts_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: follow_alert_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.follow_alert_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: follow_alert_history; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.follow_alert_history ENABLE ROW LEVEL SECURITY;

--
-- Name: follower_history; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.follower_history ENABLE ROW LEVEL SECURITY;

--
-- Name: follower_sync_status; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.follower_sync_status ENABLE ROW LEVEL SECURITY;

--
-- Name: gacha_achievements; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.gacha_achievements ENABLE ROW LEVEL SECURITY;

--
-- Name: gacha_banners; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.gacha_banners ENABLE ROW LEVEL SECURITY;

--
-- Name: gacha_command_aliases; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.gacha_command_aliases ENABLE ROW LEVEL SECURITY;

--
-- Name: gacha_command_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.gacha_command_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: gacha_integration_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.gacha_integration_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: gacha_inventory; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.gacha_inventory ENABLE ROW LEVEL SECURITY;

--
-- Name: gacha_item_restrictions; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.gacha_item_restrictions ENABLE ROW LEVEL SECURITY;

--
-- Name: gacha_items; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.gacha_items ENABLE ROW LEVEL SECURITY;

--
-- Name: gacha_linked_accounts; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.gacha_linked_accounts ENABLE ROW LEVEL SECURITY;

--
-- Name: gacha_overlay_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.gacha_overlay_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: gacha_participants; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.gacha_participants ENABLE ROW LEVEL SECURITY;

--
-- Name: gacha_preferences; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.gacha_preferences ENABLE ROW LEVEL SECURITY;

--
-- Name: gacha_pull_logs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.gacha_pull_logs ENABLE ROW LEVEL SECURITY;

--
-- Name: gacha_rarity_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.gacha_rarity_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: gacha_rarity_restrictions; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.gacha_rarity_restrictions ENABLE ROW LEVEL SECURITY;

--
-- Name: gacha_showcases; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.gacha_showcases ENABLE ROW LEVEL SECURITY;

--
-- Name: gacha_sound_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.gacha_sound_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: gacha_user_achievements; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.gacha_user_achievements ENABLE ROW LEVEL SECURITY;

--
-- Name: gacha_viewer_settings; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.gacha_viewer_settings ENABLE ROW LEVEL SECURITY;

--
-- Name: gacha_wishlists; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.gacha_wishlists ENABLE ROW LEVEL SECURITY;

--
-- Name: game_history; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.game_history ENABLE ROW LEVEL SECURITY;

--
-- Name: game_overlay_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.game_overlay_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: game_series; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.game_series ENABLE ROW LEVEL SECURITY;


--
-- Name: game_series_blocks; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.game_series_blocks ENABLE ROW LEVEL SECURITY;


--
-- Name: game_series_gates; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.game_series_gates ENABLE ROW LEVEL SECURITY;


--
-- Name: game_series_members; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.game_series_members ENABLE ROW LEVEL SECURITY;


--
-- Name: game_session_snapshots; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.game_session_snapshots ENABLE ROW LEVEL SECURITY;

--
-- Name: gift_tree_blocks; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.gift_tree_blocks ENABLE ROW LEVEL SECURITY;

--
-- Name: gift_tree_chat_sent; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.gift_tree_chat_sent ENABLE ROW LEVEL SECURITY;

--
-- Name: gift_tree_events; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.gift_tree_events ENABLE ROW LEVEL SECURITY;

--
-- Name: gift_tree_gifts; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.gift_tree_gifts ENABLE ROW LEVEL SECURITY;

--
-- Name: gift_tree_goals; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.gift_tree_goals ENABLE ROW LEVEL SECURITY;

--
-- Name: gift_tree_reports; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.gift_tree_reports ENABLE ROW LEVEL SECURITY;

--
-- Name: giveaway_blacklist; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.giveaway_blacklist ENABLE ROW LEVEL SECURITY;

--
-- Name: giveaway_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.giveaway_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: giveaway_participants; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.giveaway_participants ENABLE ROW LEVEL SECURITY;

--
-- Name: giveaway_sessions; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.giveaway_sessions ENABLE ROW LEVEL SECURITY;

--
-- Name: giveaway_winner_cooldowns; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.giveaway_winner_cooldowns ENABLE ROW LEVEL SECURITY;

--
-- Name: giveaway_winners; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.giveaway_winners ENABLE ROW LEVEL SECURITY;

--
-- Name: global_emote_requests; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.global_emote_requests ENABLE ROW LEVEL SECURITY;

--
-- Name: global_emotes; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.global_emotes ENABLE ROW LEVEL SECURITY;

--
-- Name: linked_game_accounts; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.linked_game_accounts ENABLE ROW LEVEL SECURITY;

--
-- Name: live_overlay_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.live_overlay_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: live_translation_access; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.live_translation_access ENABLE ROW LEVEL SECURITY;

--
-- Name: live_translation_sessions; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.live_translation_sessions ENABLE ROW LEVEL SECURITY;

--
-- Name: live_translation_settings; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.live_translation_settings ENABLE ROW LEVEL SECURITY;

--
-- Name: lol_coach_settings; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.lol_coach_settings ENABLE ROW LEVEL SECURITY;

--
-- Name: lol_prediction_bets; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.lol_prediction_bets ENABLE ROW LEVEL SECURITY;

--
-- Name: lol_prediction_points; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.lol_prediction_points ENABLE ROW LEVEL SECURITY;

--
-- Name: lol_predictions; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.lol_predictions ENABLE ROW LEVEL SECURITY;

--
-- Name: mercadopago_connections; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.mercadopago_connections ENABLE ROW LEVEL SECURITY;

--
-- Name: mercadopago_payments; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.mercadopago_payments ENABLE ROW LEVEL SECURITY;

--
-- Name: mercadopago_test_channels; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.mercadopago_test_channels ENABLE ROW LEVEL SECURITY;

--
-- Name: micro_game_commands; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.micro_game_commands ENABLE ROW LEVEL SECURITY;

--
-- Name: moderation_command_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.moderation_command_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: moderation_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.moderation_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: moderation_filters; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.moderation_filters ENABLE ROW LEVEL SECURITY;

--
-- Name: moderation_logs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.moderation_logs ENABLE ROW LEVEL SECURITY;

--
-- Name: moderation_panic; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.moderation_panic ENABLE ROW LEVEL SECURITY;

--
-- Name: multiview_layouts; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.multiview_layouts ENABLE ROW LEVEL SECURITY;

--
-- Name: now_playing_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.now_playing_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: oauth_access_tokens; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.oauth_access_tokens ENABLE ROW LEVEL SECURITY;

--
-- Name: oauth_applications; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.oauth_applications ENABLE ROW LEVEL SECURITY;

--
-- Name: oauth_authorization_codes; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.oauth_authorization_codes ENABLE ROW LEVEL SECURITY;

--
-- Name: oauth_refresh_tokens; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.oauth_refresh_tokens ENABLE ROW LEVEL SECURITY;

--
-- Name: pet_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.pet_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: pet_seen_chatters; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.pet_seen_chatters ENABLE ROW LEVEL SECURITY;

--
-- Name: player_card_instances; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.player_card_instances ENABLE ROW LEVEL SECURITY;

--
-- Name: player_pack_inventory; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.player_pack_inventory ENABLE ROW LEVEL SECURITY;

--
-- Name: player_pity_counter; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.player_pity_counter ENABLE ROW LEVEL SECURITY;

--
-- Name: player_queue_channels; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.player_queue_channels ENABLE ROW LEVEL SECURITY;

--
-- Name: player_queue_designs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.player_queue_designs ENABLE ROW LEVEL SECURITY;

--
-- Name: player_queue_entries; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.player_queue_entries ENABLE ROW LEVEL SECURITY;

--
-- Name: player_queue_modes; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.player_queue_modes ENABLE ROW LEVEL SECURITY;

--
-- Name: player_queue_plays; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.player_queue_plays ENABLE ROW LEVEL SECURITY;

--
-- Name: player_queue_profiles; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.player_queue_profiles ENABLE ROW LEVEL SECURITY;

--
-- Name: promo_channel_settings; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.promo_channel_settings ENABLE ROW LEVEL SECURITY;

--
-- Name: promo_own_card_counts; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.promo_own_card_counts ENABLE ROW LEVEL SECURITY;

--
-- Name: promo_own_cards; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.promo_own_cards ENABLE ROW LEVEL SECURITY;

--
-- Name: promo_own_templates; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.promo_own_templates ENABLE ROW LEVEL SECURITY;

--
-- Name: promo_piece_overrides; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.promo_piece_overrides ENABLE ROW LEVEL SECURITY;

--
-- Name: promo_template_overrides; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.promo_template_overrides ENABLE ROW LEVEL SECURITY;

--
-- Name: promo_view_counts; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.promo_view_counts ENABLE ROW LEVEL SECURITY;

--
-- Name: promo_zone_overrides; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.promo_zone_overrides ENABLE ROW LEVEL SECURITY;

--
-- Name: public_command_overrides; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.public_command_overrides ENABLE ROW LEVEL SECURITY;

--
-- Name: raffle_participants; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.raffle_participants ENABLE ROW LEVEL SECURITY;

--
-- Name: raffle_winners; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.raffle_winners ENABLE ROW LEVEL SECURITY;

--
-- Name: raffles; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.raffles ENABLE ROW LEVEL SECURITY;

--
-- Name: rank_card_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.rank_card_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: rank_card_level_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.rank_card_level_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: ruleta_command_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.ruleta_command_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: ruleta_mod_restores; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.ruleta_mod_restores ENABLE ROW LEVEL SECURITY;

--
-- Name: scripted_commands; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.scripted_commands ENABLE ROW LEVEL SECURITY;

--
-- Name: shoutout_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.shoutout_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: shoutout_history; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.shoutout_history ENABLE ROW LEVEL SECURITY;

--
-- Name: song_request_bans; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.song_request_bans ENABLE ROW LEVEL SECURITY;

--
-- Name: song_request_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.song_request_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: song_request_history; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.song_request_history ENABLE ROW LEVEL SECURITY;

--
-- Name: song_request_listen_daily; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.song_request_listen_daily ENABLE ROW LEVEL SECURITY;

--
-- Name: song_request_listen_tracks; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.song_request_listen_tracks ENABLE ROW LEVEL SECURITY;

--
-- Name: song_request_listen_unplayable; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.song_request_listen_unplayable ENABLE ROW LEVEL SECURITY;

--
-- Name: song_request_listen_visitors; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.song_request_listen_visitors ENABLE ROW LEVEL SECURITY;

--
-- Name: song_request_pending; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.song_request_pending ENABLE ROW LEVEL SECURITY;

--
-- Name: song_request_playlist_items; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.song_request_playlist_items ENABLE ROW LEVEL SECURITY;

--
-- Name: song_request_playlist_votes; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.song_request_playlist_votes ENABLE ROW LEVEL SECURITY;

--
-- Name: song_request_playlists; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.song_request_playlists ENABLE ROW LEVEL SECURITY;

--
-- Name: song_request_queue; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.song_request_queue ENABLE ROW LEVEL SECURITY;

--
-- Name: song_request_trusted; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.song_request_trusted ENABLE ROW LEVEL SECURITY;

--
-- Name: sound_alert_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.sound_alert_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: sound_alert_files; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.sound_alert_files ENABLE ROW LEVEL SECURITY;

--
-- Name: sound_alert_history; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.sound_alert_history ENABLE ROW LEVEL SECURITY;

--
-- Name: sound_alert_reward_files; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.sound_alert_reward_files ENABLE ROW LEVEL SECURITY;

--
-- Name: sound_board_bits_transactions; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.sound_board_bits_transactions ENABLE ROW LEVEL SECURITY;

--
-- Name: sound_board_button_effects; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.sound_board_button_effects ENABLE ROW LEVEL SECURITY;

--
-- Name: sound_board_button_media; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.sound_board_button_media ENABLE ROW LEVEL SECURITY;

--
-- Name: sound_board_button_rewards; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.sound_board_button_rewards ENABLE ROW LEVEL SECURITY;

--
-- Name: sound_board_buttons; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.sound_board_buttons ENABLE ROW LEVEL SECURITY;

--
-- Name: sound_board_channels; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.sound_board_channels ENABLE ROW LEVEL SECURITY;

--
-- Name: sound_board_plays; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.sound_board_plays ENABLE ROW LEVEL SECURITY;

--
-- Name: sound_board_queue_events; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.sound_board_queue_events ENABLE ROW LEVEL SECURITY;

--
-- Name: sound_board_redemptions; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.sound_board_redemptions ENABLE ROW LEVEL SECURITY;

--
-- Name: sound_boards; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.sound_boards ENABLE ROW LEVEL SECURITY;

--
-- Name: sound_library_favorites; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.sound_library_favorites ENABLE ROW LEVEL SECURITY;

--
-- Name: sound_library_notices; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.sound_library_notices ENABLE ROW LEVEL SECURITY;

--
-- Name: sound_library_reports; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.sound_library_reports ENABLE ROW LEVEL SECURITY;

--
-- Name: sound_library_settings; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.sound_library_settings ENABLE ROW LEVEL SECURITY;

--
-- Name: sound_library_sounds; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.sound_library_sounds ENABLE ROW LEVEL SECURITY;

--
-- Name: sound_library_tags; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.sound_library_tags ENABLE ROW LEVEL SECURITY;

--
-- Name: sound_library_terms_acceptances; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.sound_library_terms_acceptances ENABLE ROW LEVEL SECURITY;

--
-- Name: speak_chat_config_history; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.speak_chat_config_history ENABLE ROW LEVEL SECURITY;

--
-- Name: speak_chat_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.speak_chat_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: speak_chat_usage_backup; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.speak_chat_usage_backup ENABLE ROW LEVEL SECURITY;

--
-- Name: speak_chat_usage_log; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.speak_chat_usage_log ENABLE ROW LEVEL SECURITY;

--
-- Name: stream_chat_activities; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.stream_chat_activities ENABLE ROW LEVEL SECURITY;

--
-- Name: supporter_payments; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.supporter_payments ENABLE ROW LEVEL SECURITY;

--
-- Name: system_admins; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.system_admins ENABLE ROW LEVEL SECURITY;

--
-- Name: system_settings; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.system_settings ENABLE ROW LEVEL SECURITY;

--
-- Name: tcg_free_pack_claims; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tcg_free_pack_claims ENABLE ROW LEVEL SECURITY;

--
-- Name: tenant_addons; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tenant_addons ENABLE ROW LEVEL SECURITY;

--
-- Name: tenant_autopay_attempts; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tenant_autopay_attempts ENABLE ROW LEVEL SECURITY;

--
-- Name: tenant_billing_profile; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tenant_billing_profile ENABLE ROW LEVEL SECURITY;

--
-- Name: tenant_billing_reminders; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tenant_billing_reminders ENABLE ROW LEVEL SECURITY;

--
-- Name: tenant_buyer_mfa; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tenant_buyer_mfa ENABLE ROW LEVEL SECURITY;

--
-- Name: tenant_buyer_recovery_codes; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tenant_buyer_recovery_codes ENABLE ROW LEVEL SECURITY;

--
-- Name: tenant_credentials; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tenant_credentials ENABLE ROW LEVEL SECURITY;

--
-- Name: tenant_entitlement_overrides; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tenant_entitlement_overrides ENABLE ROW LEVEL SECURITY;

--
-- Name: tenant_invitations; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tenant_invitations ENABLE ROW LEVEL SECURITY;

--
-- Name: account_link_events tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.account_link_events USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: accounts tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.accounts USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: admin_mod_actions tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.admin_mod_actions USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: ai_usage_logs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.ai_usage_logs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: banned_words tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.banned_words USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: billing_profiles tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.billing_profiles USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: bot_tokens tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.bot_tokens USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: channel_bot_entries tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.channel_bot_entries USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: channel_emote_reports tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.channel_emote_reports USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: channel_emote_settings tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.channel_emote_settings USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: channel_emote_uploaders tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.channel_emote_uploaders USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: channel_emotes tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.channel_emotes USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: channel_followers tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.channel_followers USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: chat_messages tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.chat_messages USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: chat_overlay_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.chat_overlay_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: clip_command_blocks tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.clip_command_blocks USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: clip_command_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.clip_command_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: clip_command_history tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.clip_command_history USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: coin_discount_uses tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.coin_discount_uses USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: coin_flags tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.coin_flags USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: coin_pending_orders tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.coin_pending_orders USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: coin_purchases tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.coin_purchases USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: coin_referrals tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.coin_referrals USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: coin_transactions tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.coin_transactions USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: coin_transfers tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.coin_transfers USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: command_counters tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.command_counters USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: command_settings tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.command_settings USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: command_uses tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.command_uses USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: credential_access_log tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.credential_access_log USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: credit_purchases tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.credit_purchases USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: custom_commands tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.custom_commands USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: decatron_ai_channel_config tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.decatron_ai_channel_config USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: decatron_ai_channel_permissions tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.decatron_ai_channel_permissions USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: decatron_ai_usage tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.decatron_ai_usage USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: decatron_chat_conversations tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.decatron_chat_conversations USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: decatron_chat_messages tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.decatron_chat_messages USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: decatron_chat_permissions tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.decatron_chat_permissions USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: desktop_devices tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.desktop_devices USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: discord_alert_messages tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.discord_alert_messages USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: discord_design_templates tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.discord_design_templates USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: discord_guild_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.discord_guild_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: discord_live_alerts tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.discord_live_alerts USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: discord_member_actions tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.discord_member_actions USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: discord_member_logs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.discord_member_logs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: discord_server_applies tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.discord_server_applies USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: discord_server_drafts tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.discord_server_drafts USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: discord_template_bindings tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.discord_template_bindings USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: discord_template_publications tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.discord_template_publications USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: discord_template_reports tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.discord_template_reports USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: discord_template_uses tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.discord_template_uses USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: discord_welcome_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.discord_welcome_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: entitlement_events tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.entitlement_events USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: event_alerts_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.event_alerts_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: follow_alert_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.follow_alert_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: follow_alert_history tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.follow_alert_history USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: follower_history tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.follower_history USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: follower_sync_status tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.follower_sync_status USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: gacha_achievements tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.gacha_achievements USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: gacha_banners tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.gacha_banners USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: gacha_command_aliases tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.gacha_command_aliases USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: gacha_command_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.gacha_command_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: gacha_integration_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.gacha_integration_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: gacha_inventory tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.gacha_inventory USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: gacha_item_restrictions tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.gacha_item_restrictions USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: gacha_items tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.gacha_items USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: gacha_linked_accounts tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.gacha_linked_accounts USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: gacha_overlay_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.gacha_overlay_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: gacha_participants tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.gacha_participants USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: gacha_preferences tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.gacha_preferences USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: gacha_pull_logs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.gacha_pull_logs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: gacha_rarity_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.gacha_rarity_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: gacha_rarity_restrictions tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.gacha_rarity_restrictions USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: gacha_showcases tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.gacha_showcases USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: gacha_sound_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.gacha_sound_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: gacha_user_achievements tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.gacha_user_achievements USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: gacha_viewer_settings tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.gacha_viewer_settings USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: gacha_wishlists tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.gacha_wishlists USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: game_history tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.game_history USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: game_overlay_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.game_overlay_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: game_series tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.game_series USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: game_series_blocks tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.game_series_blocks USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: game_series_gates tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.game_series_gates USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: game_series_members tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.game_series_members USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: game_session_snapshots tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.game_session_snapshots USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: gift_tree_blocks tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.gift_tree_blocks USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: gift_tree_chat_sent tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.gift_tree_chat_sent USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: gift_tree_events tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.gift_tree_events USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: gift_tree_gifts tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.gift_tree_gifts USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: gift_tree_goals tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.gift_tree_goals USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: gift_tree_reports tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.gift_tree_reports USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: giveaway_blacklist tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.giveaway_blacklist USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: giveaway_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.giveaway_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: giveaway_participants tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.giveaway_participants USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: giveaway_sessions tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.giveaway_sessions USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: giveaway_winner_cooldowns tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.giveaway_winner_cooldowns USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: giveaway_winners tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.giveaway_winners USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: global_emote_requests tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.global_emote_requests USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: global_emotes tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.global_emotes USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: linked_game_accounts tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.linked_game_accounts USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: live_overlay_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.live_overlay_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: live_translation_access tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.live_translation_access USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: live_translation_sessions tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.live_translation_sessions USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: live_translation_settings tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.live_translation_settings USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: lol_coach_settings tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.lol_coach_settings USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: lol_prediction_bets tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.lol_prediction_bets USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: lol_prediction_points tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.lol_prediction_points USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: lol_predictions tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.lol_predictions USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: mercadopago_connections tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.mercadopago_connections USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: mercadopago_payments tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.mercadopago_payments USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: mercadopago_test_channels tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.mercadopago_test_channels USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: micro_game_commands tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.micro_game_commands USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: moderation_command_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.moderation_command_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: moderation_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.moderation_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: moderation_filters tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.moderation_filters USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: moderation_logs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.moderation_logs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: moderation_panic tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.moderation_panic USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: multiview_layouts tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.multiview_layouts USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: now_playing_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.now_playing_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: oauth_access_tokens tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.oauth_access_tokens USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: oauth_applications tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.oauth_applications USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: oauth_authorization_codes tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.oauth_authorization_codes USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: oauth_refresh_tokens tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.oauth_refresh_tokens USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: pet_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.pet_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: pet_seen_chatters tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.pet_seen_chatters USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: player_card_instances tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.player_card_instances USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: player_pack_inventory tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.player_pack_inventory USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: player_pity_counter tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.player_pity_counter USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: player_queue_channels tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.player_queue_channels USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: player_queue_designs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.player_queue_designs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: player_queue_entries tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.player_queue_entries USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: player_queue_modes tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.player_queue_modes USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: player_queue_plays tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.player_queue_plays USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: player_queue_profiles tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.player_queue_profiles USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: promo_channel_settings tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.promo_channel_settings USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: promo_own_card_counts tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.promo_own_card_counts USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: promo_own_cards tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.promo_own_cards USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: promo_own_templates tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.promo_own_templates USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: promo_piece_overrides tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.promo_piece_overrides USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: promo_template_overrides tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.promo_template_overrides USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: promo_view_counts tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.promo_view_counts USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: promo_zone_overrides tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.promo_zone_overrides USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: public_command_overrides tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.public_command_overrides USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: raffle_participants tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.raffle_participants USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: raffle_winners tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.raffle_winners USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: raffles tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.raffles USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: rank_card_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.rank_card_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: rank_card_level_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.rank_card_level_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: ruleta_command_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.ruleta_command_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: ruleta_mod_restores tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.ruleta_mod_restores USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: scripted_commands tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.scripted_commands USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: shoutout_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.shoutout_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: shoutout_history tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.shoutout_history USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: song_request_bans tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.song_request_bans USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: song_request_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.song_request_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: song_request_history tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.song_request_history USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: song_request_listen_daily tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.song_request_listen_daily USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: song_request_listen_tracks tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.song_request_listen_tracks USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: song_request_listen_unplayable tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.song_request_listen_unplayable USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: song_request_listen_visitors tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.song_request_listen_visitors USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: song_request_pending tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.song_request_pending USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: song_request_playlist_items tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.song_request_playlist_items USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: song_request_playlist_votes tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.song_request_playlist_votes USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: song_request_playlists tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.song_request_playlists USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: song_request_queue tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.song_request_queue USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: song_request_trusted tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.song_request_trusted USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: sound_alert_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.sound_alert_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: sound_alert_files tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.sound_alert_files USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: sound_alert_history tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.sound_alert_history USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: sound_alert_reward_files tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.sound_alert_reward_files USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: sound_board_bits_transactions tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.sound_board_bits_transactions USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: sound_board_button_effects tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.sound_board_button_effects USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: sound_board_button_media tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.sound_board_button_media USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: sound_board_button_rewards tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.sound_board_button_rewards USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: sound_board_buttons tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.sound_board_buttons USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: sound_board_channels tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.sound_board_channels USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: sound_board_plays tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.sound_board_plays USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: sound_board_queue_events tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.sound_board_queue_events USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: sound_board_redemptions tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.sound_board_redemptions USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: sound_boards tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.sound_boards USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: sound_library_favorites tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.sound_library_favorites USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: sound_library_notices tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.sound_library_notices USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: sound_library_reports tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.sound_library_reports USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: sound_library_settings tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.sound_library_settings USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: sound_library_sounds tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.sound_library_sounds USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: sound_library_tags tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.sound_library_tags USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: sound_library_terms_acceptances tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.sound_library_terms_acceptances USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: speak_chat_config_history tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.speak_chat_config_history USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: speak_chat_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.speak_chat_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: speak_chat_usage_backup tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.speak_chat_usage_backup USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: speak_chat_usage_log tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.speak_chat_usage_log USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: stream_chat_activities tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.stream_chat_activities USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: supporter_payments tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.supporter_payments USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: system_admins tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.system_admins USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: system_settings tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.system_settings USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tcg_free_pack_claims tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tcg_free_pack_claims USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tenant_addons tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tenant_addons USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tenant_autopay_attempts tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tenant_autopay_attempts USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tenant_billing_profile tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tenant_billing_profile USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tenant_billing_reminders tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tenant_billing_reminders USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tenant_buyer_mfa tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tenant_buyer_mfa USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tenant_buyer_recovery_codes tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tenant_buyer_recovery_codes USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tenant_credentials tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tenant_credentials USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tenant_entitlement_overrides tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tenant_entitlement_overrides USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tenant_invitations tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tenant_invitations USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tenant_keys tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tenant_keys USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tenant_payments tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tenant_payments USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tenant_provider_config tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tenant_provider_config USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tenant_subscriptions tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tenant_subscriptions USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tier_history tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tier_history USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: timer_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.timer_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: timer_configs_backup_tiers tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.timer_configs_backup_tiers USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: timer_event_cooldowns tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.timer_event_cooldowns USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: timer_event_logs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.timer_event_logs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: timer_happyhour tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.timer_happyhour USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: timer_manual_happyhour tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.timer_manual_happyhour USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: timer_media_files tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.timer_media_files USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: timer_schedules tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.timer_schedules USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: timer_session_backups tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.timer_session_backups USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: timer_sessions tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.timer_sessions USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: timer_states tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.timer_states USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: timer_templates tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.timer_templates USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: timers tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.timers USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tips_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tips_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tips_history tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tips_history USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: title_game_sync_settings tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.title_game_sync_settings USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: title_history tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.title_history USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tournament_blue_shell_rules tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tournament_blue_shell_rules USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tournament_divisions tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tournament_divisions USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tournament_editions tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tournament_editions USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tournament_fortnite_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tournament_fortnite_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tournament_fortnite_files tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tournament_fortnite_files USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tournament_fortnite_games tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tournament_fortnite_games USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tournament_fortnite_group_teams tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tournament_fortnite_group_teams USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tournament_fortnite_groups tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tournament_fortnite_groups USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tournament_fortnite_reports tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tournament_fortnite_reports USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tournament_fortnite_result_audit tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tournament_fortnite_result_audit USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tournament_fortnite_results tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tournament_fortnite_results USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tournament_fortnite_session_checkins tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tournament_fortnite_session_checkins USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tournament_fortnite_sessions tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tournament_fortnite_sessions USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tournament_games tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tournament_games USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tournament_lp_snapshots tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tournament_lp_snapshots USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tournament_matches tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tournament_matches USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tournament_overlay_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tournament_overlay_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tournament_participants tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tournament_participants USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tournament_prize_tiers tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tournament_prize_tiers USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tournament_punishment_types tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tournament_punishment_types USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tournament_riot_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tournament_riot_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tournament_rule_documents tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tournament_rule_documents USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tournament_shell_events tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tournament_shell_events USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tournament_shell_inventories tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tournament_shell_inventories USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tournament_shell_triggers tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tournament_shell_triggers USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tournament_sponsors tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tournament_sponsors USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tournament_teams tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tournament_teams USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tournament_win_conditions tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tournament_win_conditions USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tts_credit_balances tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tts_credit_balances USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tts_credit_ledger tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.tts_credit_ledger USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: twitch_lead_moderators_seen tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.twitch_lead_moderators_seen USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: upgrade_attempt_log tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.upgrade_attempt_log USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: usage_counters tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.usage_counters USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: user_access tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.user_access USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: user_achievements tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.user_achievements USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: user_channel_permissions tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.user_channel_permissions USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: user_coins tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.user_coins USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: user_fortnite_sprites tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.user_fortnite_sprites USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: user_riot_accounts tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.user_riot_accounts USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: user_spirit_notification_prefs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.user_spirit_notification_prefs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: user_strikes tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.user_strikes USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: user_subscription_tiers tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.user_subscription_tiers USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: user_xp tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.user_xp USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: user_xp_global tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.user_xp_global USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: username_history tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.username_history USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: users tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.users USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: viewer_role_channels tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.viewer_role_channels USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: viewer_roles tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.viewer_roles USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: viewer_token_epoch tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.viewer_token_epoch USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: watchtime_adjustments tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.watchtime_adjustments USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: watchtime_command_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.watchtime_command_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: watchtime_streams tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.watchtime_streams USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: watchtime_totals tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.watchtime_totals USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: wheel_pending_deliveries tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.wheel_pending_deliveries USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: wheel_raffle_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.wheel_raffle_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: wheel_raffle_entries tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.wheel_raffle_entries USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: wheel_segments tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.wheel_segments USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: wheel_spins tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.wheel_spins USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: wheel_wallet_sources tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.wheel_wallet_sources USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: wheel_wallets tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.wheel_wallets USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: wheels tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.wheels USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: xp_achievements tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.xp_achievements USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: xp_boosts tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.xp_boosts USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: xp_configs tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.xp_configs USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: xp_roles tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.xp_roles USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: xp_seasonal tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.xp_seasonal USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: xp_store_items tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.xp_store_items USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: xp_store_purchases tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.xp_store_purchases USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: xp_transactions tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.xp_transactions USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));


--
-- Name: tenant_keys; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tenant_keys ENABLE ROW LEVEL SECURITY;

--
-- Name: tenant_payments; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tenant_payments ENABLE ROW LEVEL SECURITY;

--
-- Name: tenant_provider_config; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tenant_provider_config ENABLE ROW LEVEL SECURITY;

--
-- Name: tenant_subscriptions; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tenant_subscriptions ENABLE ROW LEVEL SECURITY;

--
-- Name: tier_history; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tier_history ENABLE ROW LEVEL SECURITY;

--
-- Name: timer_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.timer_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: timer_configs_backup_tiers; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.timer_configs_backup_tiers ENABLE ROW LEVEL SECURITY;

--
-- Name: timer_event_cooldowns; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.timer_event_cooldowns ENABLE ROW LEVEL SECURITY;

--
-- Name: timer_event_logs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.timer_event_logs ENABLE ROW LEVEL SECURITY;

--
-- Name: timer_happyhour; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.timer_happyhour ENABLE ROW LEVEL SECURITY;

--
-- Name: timer_manual_happyhour; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.timer_manual_happyhour ENABLE ROW LEVEL SECURITY;

--
-- Name: timer_media_files; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.timer_media_files ENABLE ROW LEVEL SECURITY;

--
-- Name: timer_schedules; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.timer_schedules ENABLE ROW LEVEL SECURITY;

--
-- Name: timer_session_backups; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.timer_session_backups ENABLE ROW LEVEL SECURITY;

--
-- Name: timer_sessions; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.timer_sessions ENABLE ROW LEVEL SECURITY;

--
-- Name: timer_states; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.timer_states ENABLE ROW LEVEL SECURITY;

--
-- Name: timer_templates; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.timer_templates ENABLE ROW LEVEL SECURITY;

--
-- Name: timers; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.timers ENABLE ROW LEVEL SECURITY;

--
-- Name: tips_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tips_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: tips_history; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tips_history ENABLE ROW LEVEL SECURITY;

--
-- Name: title_game_sync_settings; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.title_game_sync_settings ENABLE ROW LEVEL SECURITY;

--
-- Name: title_history; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.title_history ENABLE ROW LEVEL SECURITY;

--
-- Name: tournament_blue_shell_rules; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tournament_blue_shell_rules ENABLE ROW LEVEL SECURITY;

--
-- Name: tournament_divisions; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tournament_divisions ENABLE ROW LEVEL SECURITY;

--
-- Name: tournament_editions; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tournament_editions ENABLE ROW LEVEL SECURITY;

--
-- Name: tournament_fortnite_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tournament_fortnite_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: tournament_fortnite_files; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tournament_fortnite_files ENABLE ROW LEVEL SECURITY;

--
-- Name: tournament_fortnite_games; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tournament_fortnite_games ENABLE ROW LEVEL SECURITY;

--
-- Name: tournament_fortnite_group_teams; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tournament_fortnite_group_teams ENABLE ROW LEVEL SECURITY;

--
-- Name: tournament_fortnite_groups; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tournament_fortnite_groups ENABLE ROW LEVEL SECURITY;

--
-- Name: tournament_fortnite_reports; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tournament_fortnite_reports ENABLE ROW LEVEL SECURITY;

--
-- Name: tournament_fortnite_result_audit; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tournament_fortnite_result_audit ENABLE ROW LEVEL SECURITY;

--
-- Name: tournament_fortnite_results; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tournament_fortnite_results ENABLE ROW LEVEL SECURITY;

--
-- Name: tournament_fortnite_session_checkins; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tournament_fortnite_session_checkins ENABLE ROW LEVEL SECURITY;

--
-- Name: tournament_fortnite_sessions; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tournament_fortnite_sessions ENABLE ROW LEVEL SECURITY;

--
-- Name: tournament_games; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tournament_games ENABLE ROW LEVEL SECURITY;

--
-- Name: tournament_lp_snapshots; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tournament_lp_snapshots ENABLE ROW LEVEL SECURITY;

--
-- Name: tournament_matches; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tournament_matches ENABLE ROW LEVEL SECURITY;

--
-- Name: tournament_overlay_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tournament_overlay_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: tournament_participants; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tournament_participants ENABLE ROW LEVEL SECURITY;

--
-- Name: tournament_prize_tiers; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tournament_prize_tiers ENABLE ROW LEVEL SECURITY;

--
-- Name: tournament_punishment_types; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tournament_punishment_types ENABLE ROW LEVEL SECURITY;

--
-- Name: tournament_riot_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tournament_riot_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: tournament_rule_documents; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tournament_rule_documents ENABLE ROW LEVEL SECURITY;

--
-- Name: tournament_shell_events; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tournament_shell_events ENABLE ROW LEVEL SECURITY;

--
-- Name: tournament_shell_inventories; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tournament_shell_inventories ENABLE ROW LEVEL SECURITY;

--
-- Name: tournament_shell_triggers; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tournament_shell_triggers ENABLE ROW LEVEL SECURITY;

--
-- Name: tournament_sponsors; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tournament_sponsors ENABLE ROW LEVEL SECURITY;

--
-- Name: tournament_teams; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tournament_teams ENABLE ROW LEVEL SECURITY;

--
-- Name: tournament_win_conditions; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tournament_win_conditions ENABLE ROW LEVEL SECURITY;

--
-- Name: tts_credit_balances; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tts_credit_balances ENABLE ROW LEVEL SECURITY;

--
-- Name: tts_credit_ledger; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.tts_credit_ledger ENABLE ROW LEVEL SECURITY;

--
-- Name: twitch_lead_moderators_seen; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.twitch_lead_moderators_seen ENABLE ROW LEVEL SECURITY;

--
-- Name: upgrade_attempt_log; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.upgrade_attempt_log ENABLE ROW LEVEL SECURITY;

--
-- Name: usage_counters; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.usage_counters ENABLE ROW LEVEL SECURITY;

--
-- Name: user_access; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.user_access ENABLE ROW LEVEL SECURITY;

--
-- Name: user_achievements; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.user_achievements ENABLE ROW LEVEL SECURITY;

--
-- Name: user_channel_permissions; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.user_channel_permissions ENABLE ROW LEVEL SECURITY;

--
-- Name: user_coins; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.user_coins ENABLE ROW LEVEL SECURITY;

--
-- Name: user_fortnite_sprites; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.user_fortnite_sprites ENABLE ROW LEVEL SECURITY;

--
-- Name: user_riot_accounts; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.user_riot_accounts ENABLE ROW LEVEL SECURITY;

--
-- Name: user_spirit_notification_prefs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.user_spirit_notification_prefs ENABLE ROW LEVEL SECURITY;

--
-- Name: user_strikes; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.user_strikes ENABLE ROW LEVEL SECURITY;

--
-- Name: user_subscription_tiers; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.user_subscription_tiers ENABLE ROW LEVEL SECURITY;

--
-- Name: user_xp; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.user_xp ENABLE ROW LEVEL SECURITY;

--
-- Name: user_xp_global; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.user_xp_global ENABLE ROW LEVEL SECURITY;

--
-- Name: username_history; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.username_history ENABLE ROW LEVEL SECURITY;

--
-- Name: users; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.users ENABLE ROW LEVEL SECURITY;

--
-- Name: viewer_role_channels; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.viewer_role_channels ENABLE ROW LEVEL SECURITY;

--
-- Name: viewer_roles; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.viewer_roles ENABLE ROW LEVEL SECURITY;

--
-- Name: viewer_token_epoch; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.viewer_token_epoch ENABLE ROW LEVEL SECURITY;

--
-- Name: watchtime_adjustments; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.watchtime_adjustments ENABLE ROW LEVEL SECURITY;

--
-- Name: watchtime_command_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.watchtime_command_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: watchtime_streams; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.watchtime_streams ENABLE ROW LEVEL SECURITY;

--
-- Name: watchtime_totals; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.watchtime_totals ENABLE ROW LEVEL SECURITY;

--
-- Name: wheel_pending_deliveries; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.wheel_pending_deliveries ENABLE ROW LEVEL SECURITY;

--
-- Name: wheel_raffle_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.wheel_raffle_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: wheel_raffle_entries; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.wheel_raffle_entries ENABLE ROW LEVEL SECURITY;

--
-- Name: wheel_segments; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.wheel_segments ENABLE ROW LEVEL SECURITY;

--
-- Name: wheel_spins; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.wheel_spins ENABLE ROW LEVEL SECURITY;

--
-- Name: wheel_wallet_sources; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.wheel_wallet_sources ENABLE ROW LEVEL SECURITY;

--
-- Name: wheel_wallets; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.wheel_wallets ENABLE ROW LEVEL SECURITY;

--
-- Name: wheels; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.wheels ENABLE ROW LEVEL SECURITY;

--
-- Name: xp_achievements; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.xp_achievements ENABLE ROW LEVEL SECURITY;

--
-- Name: xp_boosts; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.xp_boosts ENABLE ROW LEVEL SECURITY;

--
-- Name: xp_configs; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.xp_configs ENABLE ROW LEVEL SECURITY;

--
-- Name: xp_roles; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.xp_roles ENABLE ROW LEVEL SECURITY;

--
-- Name: xp_seasonal; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.xp_seasonal ENABLE ROW LEVEL SECURITY;

--
-- Name: xp_store_items; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.xp_store_items ENABLE ROW LEVEL SECURITY;

--
-- Name: xp_store_purchases; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.xp_store_purchases ENABLE ROW LEVEL SECURITY;

--
-- Name: xp_transactions; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.xp_transactions ENABLE ROW LEVEL SECURITY;

--
-- PostgreSQL database dump complete
--

-- Privileges (pg_dump runs with --no-privileges): the application role needs these on the tables added by migrations.
GRANT SELECT,INSERT,REFERENCES,TRIGGER ON TABLE public.tournament_call_contribution_events TO decatron_user;
GRANT SELECT,INSERT ON TABLE public.tournament_call_contribution_events TO decatron_app;
GRANT ALL ON SEQUENCE public.tournament_call_contribution_events_id_seq TO decatron_user;
GRANT SELECT,USAGE ON SEQUENCE public.tournament_call_contribution_events_id_seq TO decatron_app;
GRANT SELECT,INSERT,REFERENCES,TRIGGER,UPDATE ON TABLE public.tournament_call_contributions TO decatron_user;
GRANT SELECT,INSERT,UPDATE ON TABLE public.tournament_call_contributions TO decatron_app;
GRANT ALL ON SEQUENCE public.tournament_call_contributions_id_seq TO decatron_user;
GRANT SELECT,USAGE ON SEQUENCE public.tournament_call_contributions_id_seq TO decatron_app;
GRANT SELECT,INSERT,REFERENCES,TRIGGER,UPDATE ON TABLE public.tournament_call_donation_intents TO decatron_user;
GRANT SELECT,INSERT,UPDATE ON TABLE public.tournament_call_donation_intents TO decatron_app;
GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.promo_own_templates TO decatron_user;
GRANT SELECT,INSERT,DELETE,UPDATE ON TABLE public.promo_own_templates TO decatron_app;
GRANT SELECT,USAGE ON SEQUENCE public.promo_own_templates_id_seq TO decatron_user;
GRANT SELECT,USAGE ON SEQUENCE public.promo_own_templates_id_seq TO decatron_app;
REVOKE ALL ON FUNCTION public.promo_own_templates_all() FROM PUBLIC;
REVOKE ALL ON FUNCTION public.promo_own_template_set_hidden(bigint, boolean) FROM PUBLIC;
REVOKE ALL ON FUNCTION public.promo_media_public(integer[]) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.promo_own_templates_all() TO decatron_user, decatron_app;
GRANT EXECUTE ON FUNCTION public.promo_own_template_set_hidden(bigint, boolean) TO decatron_user, decatron_app;
GRANT EXECUTE ON FUNCTION public.promo_media_public(integer[]) TO decatron_user, decatron_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON public.integration_requests, public.integration_request_votes TO decatron_user, decatron_app;
GRANT USAGE, SELECT ON SEQUENCE public.integration_requests_id_seq TO decatron_user, decatron_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON public.watchtime_totals, public.watchtime_streams TO decatron_user, decatron_app;
GRANT USAGE, SELECT ON SEQUENCE public.watchtime_totals_id_seq, public.watchtime_streams_id_seq TO decatron_user, decatron_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON public.watchtime_adjustments TO decatron_user, decatron_app;
GRANT USAGE, SELECT ON SEQUENCE public.watchtime_adjustments_id_seq TO decatron_user, decatron_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON public.mercadopago_connections, public.mercadopago_payments, public.mercadopago_test_channels TO decatron_user, decatron_app;
GRANT USAGE, SELECT ON SEQUENCE public.mercadopago_connections_id_seq, public.mercadopago_payments_id_seq, public.mercadopago_test_channels_id_seq TO decatron_user, decatron_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON public.gift_tree_events, public.gift_tree_gifts, public.gift_tree_goals, public.gift_tree_reports, public.gift_tree_blocks, public.gift_tree_chat_sent, public.twitch_lead_moderators_seen TO decatron_user, decatron_app;
GRANT USAGE, SELECT ON SEQUENCE public.gift_tree_events_id_seq, public.gift_tree_gifts_id_seq, public.gift_tree_goals_id_seq, public.gift_tree_reports_id_seq, public.gift_tree_blocks_id_seq, public.gift_tree_chat_sent_id_seq, public.twitch_lead_moderators_seen_id_seq TO decatron_user, decatron_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON public.player_queue_channels, public.player_queue_modes, public.player_queue_entries, public.player_queue_profiles, public.player_queue_plays, public.player_queue_designs TO decatron_user, decatron_app;
GRANT USAGE, SELECT ON SEQUENCE public.player_queue_channels_id_seq, public.player_queue_modes_id_seq, public.player_queue_entries_id_seq, public.player_queue_profiles_id_seq, public.player_queue_plays_id_seq, public.player_queue_designs_id_seq TO decatron_user, decatron_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON public.sound_library_tags, public.sound_library_sounds, public.sound_library_favorites, public.sound_board_channels, public.sound_boards, public.sound_board_buttons, public.sound_board_button_media, public.sound_board_button_rewards, public.sound_board_plays, public.sound_library_reports TO decatron_user, decatron_app;
GRANT USAGE, SELECT ON SEQUENCE public.sound_library_tags_id_seq, public.sound_library_sounds_id_seq, public.sound_library_favorites_id_seq, public.sound_board_channels_id_seq, public.sound_boards_id_seq, public.sound_board_buttons_id_seq, public.sound_board_button_media_id_seq, public.sound_board_button_rewards_id_seq, public.sound_board_plays_id_seq, public.sound_library_reports_id_seq TO decatron_user, decatron_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON public.sound_library_terms_acceptances TO decatron_user, decatron_app;
GRANT USAGE, SELECT ON SEQUENCE public.sound_library_terms_acceptances_id_seq TO decatron_user, decatron_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON public.sound_board_queue_events TO decatron_user, decatron_app;
GRANT USAGE, SELECT ON SEQUENCE public.sound_board_queue_events_id_seq TO decatron_user, decatron_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON public.viewer_role_channels, public.viewer_roles TO decatron_user, decatron_app;
GRANT USAGE, SELECT ON SEQUENCE public.viewer_role_channels_id_seq, public.viewer_roles_id_seq TO decatron_user, decatron_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON public.sound_library_settings TO decatron_user, decatron_app;
GRANT USAGE, SELECT ON SEQUENCE public.sound_library_settings_id_seq TO decatron_user, decatron_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON public.sound_board_bits_transactions TO decatron_user, decatron_app;
GRANT USAGE, SELECT ON SEQUENCE public.sound_board_bits_transactions_id_seq TO decatron_user, decatron_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON public.sound_board_button_effects TO decatron_user, decatron_app;
GRANT USAGE, SELECT ON SEQUENCE public.sound_board_button_effects_id_seq TO decatron_user, decatron_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON public.game_series, public.game_series_members, public.game_series_blocks TO decatron_user, decatron_app;
GRANT USAGE, SELECT ON SEQUENCE public.game_series_id_seq, public.game_series_members_id_seq, public.game_series_blocks_id_seq TO decatron_user, decatron_app;

-- Noticias de las series (Add_Series_News.sql)
-- Name: game_series_news; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.game_series_news (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    series_id bigint NOT NULL,
    title character varying(80) NOT NULL,
    body character varying(1500) DEFAULT ''::character varying NOT NULL,
    image_url character varying(200),
    pinned boolean DEFAULT false NOT NULL,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL,
    updated_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL
);


--
-- Name: game_series_news_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

ALTER TABLE public.game_series_news ALTER COLUMN id ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public.game_series_news_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);


--
-- Name: game_series_news game_series_news_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_series_news
    ADD CONSTRAINT game_series_news_pkey PRIMARY KEY (id);


--
-- Name: ix_game_series_news_series; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_game_series_news_series ON public.game_series_news USING btree (series_id, created_at DESC);


--
-- Name: game_series_news game_series_news_series_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_series_news
    ADD CONSTRAINT game_series_news_series_id_fkey FOREIGN KEY (series_id) REFERENCES public.game_series(id) ON DELETE CASCADE;


--
-- Name: game_series_news game_series_news_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_series_news
    ADD CONSTRAINT game_series_news_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: game_series_news; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.game_series_news ENABLE ROW LEVEL SECURITY;

--
-- Name: game_series_news tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.game_series_news USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));

GRANT SELECT, INSERT, UPDATE, DELETE ON public.game_series_news TO decatron_user, decatron_app;

-- Plantillas propias de las pantallas de Minecraft (Add_Series_Game_Look.sql)
-- Name: game_series_templates; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.game_series_templates (
    id bigint NOT NULL,
    tenant_id bigint DEFAULT public.app_tenant_id() NOT NULL,
    channel_owner_id bigint NOT NULL,
    name character varying(40) NOT NULL,
    design jsonb NOT NULL,
    created_at timestamp without time zone DEFAULT (now() AT TIME ZONE 'utc'::text) NOT NULL
);


--
-- Name: game_series_templates_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

ALTER TABLE public.game_series_templates ALTER COLUMN id ADD GENERATED BY DEFAULT AS IDENTITY (
    SEQUENCE NAME public.game_series_templates_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1
);


--
-- Name: game_series_templates game_series_templates_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_series_templates
    ADD CONSTRAINT game_series_templates_pkey PRIMARY KEY (id);


--
-- Name: ix_game_series_templates_owner; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX ix_game_series_templates_owner ON public.game_series_templates USING btree (channel_owner_id, created_at DESC);


--
-- Name: game_series_templates game_series_templates_tenant_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.game_series_templates
    ADD CONSTRAINT game_series_templates_tenant_id_fkey FOREIGN KEY (tenant_id) REFERENCES public.tenants(id);


--
-- Name: game_series_templates; Type: ROW SECURITY; Schema: public; Owner: -
--

ALTER TABLE public.game_series_templates ENABLE ROW LEVEL SECURITY;

--
-- Name: game_series_templates tenant_isolation; Type: POLICY; Schema: public; Owner: -
--

CREATE POLICY tenant_isolation ON public.game_series_templates USING ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id))) WITH CHECK ((tenant_id = ( SELECT public.app_tenant_id() AS app_tenant_id)));

GRANT SELECT, INSERT, UPDATE, DELETE ON public.game_series_templates TO decatron_user, decatron_app;
