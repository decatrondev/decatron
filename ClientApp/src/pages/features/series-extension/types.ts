export type SeriesStatus = 'draft' | 'open' | 'closed' | 'ended';
export type EntryMode = 'everyone' | 'followers' | 'subscribers' | 'vip' | 'mods' | 'list';
export type Loader = 'vanilla' | 'fabric' | 'quilt' | 'forge' | 'neoforge';
export type MemberStatus = 'pending' | 'accepted' | 'rejected' | 'removed' | 'left';

export interface SeriesEntry { mode: EntryMode; minSubTier: number; minFollowDays: number; approval: 'manual' | 'auto'; allowNames: string }

export interface SeriesSummary {
    id: number; code: string; name: string; imageUrl: string | null; status: SeriesStatus; visibility: 'public' | 'link'; maxPlayers: number;
    mcVersion: string; loader: Loader; packTitle: string | null; startsAt: string | null; endsAt: string | null; hasAddress: boolean; accepted: number; pending: number;
}

export interface SeriesDetail {
    id: number; code: string; name: string; description: string; imageUrl: string | null; status: SeriesStatus; visibility: 'public' | 'link'; maxPlayers: number;
    startsAt: string | null; endsAt: string | null; mcVersion: string; loader: Loader; packProjectId: string | null; packVersionId: string | null;
    packTitle: string | null; packVersionName: string | null; serverAddress: string | null; rules: string; question: string; entry: SeriesEntry;
}

/** Quien pide entrar. El rol no viaja nunca: solo needsCheck, cuando el requisito no se pudo comprobar. */
export interface SeriesMember {
    id: number; platform: 'twitch' | 'kick' | 'other'; login: string; displayName: string; mcName: string; answer: string; needsCheck: boolean;
    status: MemberStatus; requestedAt: string; decidedAt: string | null;
}

export interface SeriesBlock { id: number; seriesId: number | null; login: string; mcName: string | null; note: string; createdAt: string }

export interface SeriesServer {
    channel: string; hasTwitch: boolean; hasKick: boolean;
    limits: { tier: string; maxActive: number; maxSaved: number; maxPlayers: number };
    twitchLevels: { tokenValid: boolean; missing: string[] };
    series: SeriesSummary[]; blocks: SeriesBlock[];
}

export interface PackHit { projectId: string; title: string; description: string; iconUrl: string | null; downloads: number }
export interface PackVersion { id: string; name: string; channel: string; published: string; mcVersions: string[]; loader: Loader }

export type MainTab = 'guide' | 'series' | 'blocks';
export type SeriesTab = 'general' | 'game' | 'entry' | 'requests' | 'players';
