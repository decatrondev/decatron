import type { GameDesign } from './game/model';
import type { Problem } from './pack/check';

export type SeriesStatus = 'draft' | 'open' | 'closed' | 'ended';
export type EntryMode = 'everyone' | 'followers' | 'subscribers' | 'vip' | 'mods' | 'list';
export type Loader = 'vanilla' | 'fabric' | 'quilt' | 'forge' | 'neoforge';
export type MemberStatus = 'pending' | 'accepted' | 'rejected' | 'removed' | 'left';

export interface SeriesEntry { mode: EntryMode; minSubTier: number; minFollowDays: number; approval: 'manual' | 'auto'; allowNames: string }

export interface BannerBackground { kind: 'color' | 'gradient' | 'image'; color: string; color2: string; image: string | null; focusX: number; focusY: number; shade: number }
export interface BannerLayer {
    id: string; kind: 'text' | 'image'; enabled: boolean; x: number; y: number; width: number; height: number;
    text: string; font: string; size: number; color: string; align: 'left' | 'center' | 'right'; bold: boolean; shadow: boolean; image: string | null;
}
/** Diseño del banner de la ficha; las capas van de atrás hacia delante. */
export interface BannerDesign { background: BannerBackground; layers: BannerLayer[] }

/** Redes de la serie, en el orden en que se muestran. */
export const LINK_KINDS = ['twitch', 'kick', 'youtube', 'discord', 'tiktok', 'instagram', 'x', 'web'] as const;
export type LinkKind = (typeof LINK_KINDS)[number];
export interface SeriesLink { kind: LinkKind; url: string }

/** Página y logo son opcionales. */
export interface SeriesSponsor { name: string; url: string; logo: string | null }
export interface SeriesNews { id: number; title: string; body: string; imageUrl: string | null; pinned: boolean; createdAt: string }

/** Una fecha próxima. «date» es el día que tocaba, aunque se haya movido. */
export interface SeriesEventDate { date: string; startsAt: string; canceled: boolean; moved: boolean }
/** start, until: en la hora de timeZone. Sin fechas: ya terminó. */
export interface SeriesEvent { id: number; title: string; note: string; start: string; timeZone: string; minutes?: number | null; weekly: boolean; until?: string | null; dates: SeriesEventDate[] }

export type NoticeKind = 'before' | 'moved' | 'canceled' | 'news' | 'chat' | 'launcher';
/** Avisos de la serie. Un texto vacío es el de fábrica; sin roleId no se menciona a nadie. */
export interface SeriesNotices {
    discord: {
        guildId?: string | null; guildName: string; channelId?: string | null; channelName: string; roleId?: string | null; roleName: string;
        before: boolean; changes: boolean; news: boolean; minutes: number; beforeText: string; movedText: string; canceledText: string; newsText: string;
    };
    chat: { twitch: boolean; kick: boolean; minutes: number; text: string };
    /** En el launcher de los aceptados, con un texto por idioma. */
    launcher: { on: boolean; minutes: number; textEs: string; textEn: string };
}
/** Lo que hace falta para elegir. guilds: los vinculados al canal; defaults: en el idioma del canal; last: el último aviso de cada sitio. */
export interface NoticeOptions {
    canDiscord: boolean; guilds: { id: string; name: string }[]; chats: { platform: 'twitch' | 'kick'; botEnabled: boolean }[]; defaults: Record<Exclude<NoticeKind, 'launcher'>, string>; /** Los de fábrica del launcher, en los dos idiomas. */ launcher: { es: string; en: string };
    last: { target: string; title: string; state: string; error?: string | null; at: string }[];
}
export interface NoticeGuild { channels: { id: string; name: string; group?: string | null; canPost: boolean }[]; roles: { id: string; name: string; canMention: boolean }[] }

export interface SeriesSummary {
    id: number; code: string; name: string; imageUrl: string | null; status: SeriesStatus; visibility: 'public' | 'link'; maxPlayers: number;
    mcVersion: string; loader: Loader; packTitle: string | null; startsAt: string | null; endsAt: string | null; hasAddress: boolean; accepted: number; pending: number;
}

export interface SeriesDetail {
    id: number; code: string; name: string; description: string; imageUrl: string | null; bannerUrl: string | null; bannerDesign: BannerDesign | null;
    logoUrl: string | null; backgroundUrl: string | null; /** #rrggbb; vacío = el color del launcher. */ accent: string; links: SeriesLink[]; sponsors: SeriesSponsor[]; status: SeriesStatus; visibility: 'public' | 'link'; maxPlayers: number;
    startsAt: string | null; endsAt: string | null; mcVersion: string; loader: Loader; packProjectId: string | null; packVersionId: string | null;
    packTitle: string | null; packVersionName: string | null; /** Modpack propio publicado; packProjectId, si hay, manda (todavía sin guardar). */ ownPackId: number | null; serverAddress: string | null; hasAddress: boolean; canSeeAddress: boolean; rules: string; question: string; entry: SeriesEntry; gateMessages: GateMessages;
    /** Pantallas de Minecraft con el aspecto de la serie; null = sin diseño. */
    gameLook: GameDesign | null;
    /** Cualquiera puede leer la lista de jugadores; livesAt: cuándo llegaron las vidas. Se guardan aparte. */
    publicPlayers: boolean; livesAt?: string | null; notices: SeriesNotices;
}

/** Lo que lee quien no puede entrar al servidor; vacío = el texto de fábrica. */
export interface GateMessages { noPass: string; notMember: string; inactive: string; removed: string }

/** Quien pide entrar. El rol no viaja nunca: solo needsCheck, cuando el requisito no se pudo comprobar. */
export interface SeriesMember {
    id: number; platform: 'twitch' | 'kick' | 'other'; login: string; displayName: string; mcName: string; answer: string; needsCheck: boolean;
    status: MemberStatus; /** Las lleva el servidor de Minecraft; sin valor = todavía no ha entrado. */ lives?: number | null; deaths?: number | null; outSince?: string | null; recovered: boolean; hideChannel: boolean; requestedAt: string; decidedAt: string | null;
}

/** Puerta del servidor: la clave completa solo se ve al crearla. */
export interface SeriesGate {
    keyHint: string; createdAt: string; lastSeenAt: string | null; connected: boolean;
    modVersion: string | null; mcVersion: string | null; loader: string | null; online: number;
}

export interface SeriesBlock { id: number; seriesId: number | null; login: string; mcName: string | null; note: string; createdAt: string }

export interface SeriesServer {
    channel: string; hasTwitch: boolean; hasKick: boolean;
    limits: { tier: string; maxActive: number; maxSaved: number; maxPlayers: number; maxSponsors: number; maxPackMb: number; maxNews: number; maxEvents: number };
    twitchLevels: { tokenValid: boolean; missing: string[] };
    series: SeriesSummary[]; blocks: SeriesBlock[];
}

export interface PackHit { projectId: string; title: string; description: string; iconUrl: string | null; downloads: number }
export interface PackVersion { id: string; name: string; channel: string; published: string; mcVersions: string[]; loader: Loader }

/** Una versión del modpack propio; sin publishedAt es el borrador. */
export interface OwnPack {
    id: number; number: number; name: string; note: string; mcVersion: string; loader: Loader; loaderVersion: string; size: number; blocking: number; problems: Problem[]; mods: number; /** Rutas de lo que no está en Modrinth. */ own: string[];
    testedAt: string | null; publishedAt: string | null; createdAt: string;
}

export type MainTab = 'guide' | 'series' | 'blocks';
export type SeriesTab = 'general' | 'look' | 'news' | 'calendar' | 'notices' | 'inside' | 'game' | 'entry' | 'requests' | 'players';
