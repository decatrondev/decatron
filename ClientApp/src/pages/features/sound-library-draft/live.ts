import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import api from '../../../services/api';
import { setSoundRegistry, type ActivityItem, type BoardButton, type Category, type ChannelReward, type LibrarySound, type Mood, type Profile, type Role } from './data';
import { newButton, type Draft, type PanelPlan } from './store';

// Panel REAL de la biblioteca de sonidos (F3.3): mismos tipos y pestañas que el borrador, con datos de /api/sound-library.
// Favoritos, +18 y términos se guardan al momento; el tablero (perfiles y botones) se guarda con «Guardar».
// Desde F4 el tablero suena (recompensas y comando del chat); F4.3 suma la moderación de la cola, que vive en el overlay de OBS.

/* eslint-disable @typescript-eslint/no-explicit-any */

export interface LiveStatus { enabled: boolean; termsAccepted: boolean; boardReady: boolean; canAcceptTerms: boolean; termsVersion: string }

export interface ClipItem { id: string; title: string; thumbnailUrl: string; durationMs: number; viewCount: number; createdAt: string; importedSoundIds: number[] }

export interface NewSoundMeta { name: string; category: string; moods: string[]; tags: string[]; adult: boolean }

/** Acciones del panel real que no existen en el borrador (las usa LibraryTab cuando d.live). */
export interface LiveActions {
    publish: (id: number, rights: boolean) => Promise<string | null>;
    unpublish: (id: number) => Promise<string | null>;
    upload: (file: File, type: string, meta: NewSoundMeta, publish: boolean, rights: boolean) => Promise<string | null>;
    clips: (cursor?: string | null) => Promise<{ clips: ClipItem[]; cursor: string | null; error?: string }>;
    importClip: (clipId: string, mode: 'sound' | 'video', startMs: number, endMs: number, meta: NewSoundMeta, publish: boolean, rights: boolean) => Promise<string | null>;
}

/** Lo que escribe el bot al empezar un sonido, salvo que el botón diga otra cosa. */
export interface ChatMessage { enabled: boolean; text: string }
const DEFAULT_CHAT: ChatMessage = { enabled: false, text: '🔊 {usuario} pidió «{sonido}»' };

/** Comando del chat de la cuenta (F4.2). Rol y esperas son los valores de los botones nuevos; manda lo de cada botón. */
export interface CommandSettings { enabled: boolean; name: string; aliases: string[]; role: Role; userCooldownS: number; soundCooldownS: number; listCommand: string }

/** Comando del tablero que choca con uno que ya existe (gana el existente). with: bot | custom | board */
export interface CommandConflict { command: string; with: 'bot' | 'custom' | 'board'; buttonId: number | null }

/** Ajustes de disparo de la cuenta (F4). Base: lo pagado (recompensas, propinas) suena siempre. */
export interface TriggerSettings {
    rewardsUseLimits: boolean; tipsUseLimits: boolean;
    /** Con las esperas activas: el canje frenado espera su turno (true) o no suena. */
    rewardsWait: boolean; rewardsWaitMaxMin: number; rewardsPoints: PointsRule;
}
/** Puntos de un canje: manual = los resuelve el streamer; charge = se cobran siempre; played = solo si sonó (si no, se devuelven). */
export type PointsRule = 'manual' | 'charge' | 'played';
export const DEFAULT_TRIGGER: TriggerSettings = { rewardsUseLimits: false, tipsUseLimits: false, rewardsWait: true, rewardsWaitMaxMin: 10, rewardsPoints: 'manual' };

/** F4.3 — Cola de un overlay de Sound Alerts conectado, tal como la informó (la cola vive en OBS). */
export interface QueueOverlay { variant: string; playing: boolean; current: string | null; waiting: number; paused: boolean; dropped: number; reportedAt: string }

/** F4.3 — Una orden de moderación de la cola. */
export interface QueueEvent { at: string; action: QueueAction; via: 'panel' | 'chat'; platform: string | null; actor: string | null; affected: number }

export type QueueAction = 'skip' | 'pause' | 'resume' | 'clear';

/** Quién modera la cola: mods = moderadores, Lead Moderators y el canal; lead = Lead Moderators y el canal; owner = solo el canal. */
export type QueueModerators = 'mods' | 'lead' | 'owner';

export interface QueueState { loaded: boolean; paused: boolean; moderators: QueueModerators; overlays: QueueOverlay[]; events: QueueEvent[] }

/** F4.4 — Tips del canal: el mínimo de propina de cada botón va en esta moneda. */
export interface TipsInfo { currency: string; enabled: boolean; channel: string }

export type LiveDraft = Draft & {
    actions: LiveActions;
    /** Plataforma con la que se entró al panel. */
    sessionPlatform: 'twitch' | 'kick';
    /** El tablero ya suena (está armado): los canjes salen del botón del perfil activo. */
    sounding: boolean;
    trigger: TriggerSettings;
    setTrigger: (patch: Partial<TriggerSettings>) => void;
    /** Crea la recompensa en la plataforma y la suma a la lista; devuelve el código de error o null. */
    createReward: (platform: 'twitch' | 'kick', title: string, cost: number) => Promise<string | null>;
    chatMessage: ChatMessage;
    /** Guarda el mensaje general del chat; devuelve el código de error o null. */
    saveChatMessage: (c: ChatMessage) => Promise<string | null>;
    command: CommandSettings;
    /** Guarda el comando del chat; devuelve el código de error o null. */
    saveCommand: (c: CommandSettings) => Promise<string | null>;
    commandConflicts: CommandConflict[];
    /** Tips del canal (null = todavía no lo configuró). */
    tips: TipsInfo | null;
    queue: QueueState;
    /** Orden de moderación de la cola; devuelve el código de error o null. */
    queueAction: (a: QueueAction) => Promise<string | null>;
    setQueueModerators: (m: QueueModerators) => Promise<string | null>;
    /** F4.5b — qué cuenta en «Populares entre suscriptores / seguidores»: ese rol y los de arriba (base) o solo ese rol. */
    exploreRoleMode: ExploreRoleMode;
    setExploreRoleMode: (m: ExploreRoleMode) => void;
    /** F7 — Interruptor general de la extensión de Twitch. */
    extensionOn: boolean;
    /** F7.6: precios en Bits que existen en Twitch. */
    bitsPrices: number[];
    setExtensionOn: (on: boolean) => void;
    ranking: RankingSettings;
    /** Guarda el ranking; devuelve el código de error o null. */
    saveRanking: (r: RankingSettings) => Promise<string | null>;
    page: PageSettings;
    setPage: (patch: Partial<Pick<PageSettings, 'enabled' | 'showAdult'>>) => void;
};

/** F6.1 — Página pública /sonidos/{canal}: encendida, con o sin los +18, y su enlace. */
export interface PageSettings { enabled: boolean; showAdult: boolean; url: string }

/** F6.2 — Ranking de la página pública. */
export type RankingPeriod = 'stream' | 'week' | 'month' | 'all';
export interface RankingSettings { enabled: boolean; periods: RankingPeriod[]; defaultPeriod: RankingPeriod; split: boolean; size: number; hidden: string[]; tips: boolean; tipAmounts: boolean; countOwn: boolean; countBots: boolean }
const DEFAULT_RANKING: RankingSettings = { enabled: true, periods: ['stream', 'week', 'month', 'all'], defaultPeriod: 'month', split: false, size: 10, hidden: [], tips: false, tipAmounts: false, countOwn: false, countBots: false };

export type ExploreRoleMode = 'and_up' | 'only';

const DEFAULT_COMMAND: CommandSettings = { enabled: true, name: 'sonido', aliases: ['sound'], role: 'subs', userCooldownS: 120, soundCooldownS: 30, listCommand: 'sonidos' };

const errCode = (e: any): string => e?.response?.data?.error || e?.response?.data?.message || 'unknown';

/** Fechas del servidor: las que vienen sin zona son UTC. */
const parseAt = (s: string) => new Date(/[zZ]|[+-]\d\d:\d\d$/.test(s) ? s : `${s}Z`);

const toSound = (x: any, trend = 0): LibrarySound => ({
    id: x.id,
    name: x.name,
    type: x.mediaType,
    origin: x.origin === 'decatron' ? 'decatron' : x.mine || x.origin === undefined ? 'mine' : 'community',
    author: x.author ?? '',
    category: (x.category ?? 'none') as Category,
    moods: (x.moods ?? []) as Mood[],
    tags: x.tags ?? [],
    duration: x.durationMs ? x.durationMs / 1000 : 0,
    plays: x.playsCount ?? 0,
    subPlays: x.subPlays ?? 0,
    followerPlays: x.followerPlays ?? 0,
    trend,
    adult: !!x.adult,
    featured: !!x.featured,
    visibility: x.visibility,
    takedown: x.status === 'hidden' ? 'hidden' : x.status === 'removed' ? 'removed' : undefined,
    fileUrl: x.fileUrl ?? null,
    publishedAt: x.publishedAt ?? null,
});

const DEFAULTS = { custom: false, animation: 'global', animationText: '{usuario} pidió {sonido}', chat: 'global', chatText: '', visual: 'decatron', visualStyle: 'mascot', visualColor: '#3b82f6', ownImage: 'upload', onLimit: 'general', points: 'general', animationType: 'fade', animationSpeed: 'normal', imagePath: '', imageUrl: '' };
const EDITABLE_KEYS = Object.keys(DEFAULTS);

const toButton = (b: any): BoardButton => {
    const s = (b.settings ?? {}) as Record<string, any>;
    const tw = (b.rewards ?? []).find((r: any) => r.platform === 'twitch');
    const kk = (b.rewards ?? []).find((r: any) => r.platform === 'kick');
    return {
        id: b.id, name: b.name, enabled: b.enabled, media: (b.media ?? []).map((m: any) => ({ soundId: m.soundId, volume: m.volume })),
        role: b.allowedRole as Role, rewardTwitch: tw?.rewardTitle ?? null, rewardKick: kk?.rewardTitle ?? null,
        command: b.command ?? '', commandEnabled: b.commandEnabled, extensionFree: b.extensionFree === true, bits: b.bitsAmount ?? null, tipMin: b.tipMin ?? null, cooldown: b.cooldownS, userCooldown: b.userCooldownS,
        perStream: b.perStreamLimit ?? null,
        custom: s.custom ?? DEFAULTS.custom, animation: s.animation ?? DEFAULTS.animation, animationText: s.animationText ?? DEFAULTS.animationText,
        chat: s.chat ?? DEFAULTS.chat, chatText: s.chatText ?? DEFAULTS.chatText, visual: s.visual ?? DEFAULTS.visual,
        visualStyle: s.visualStyle ?? DEFAULTS.visualStyle, visualColor: s.visualColor ?? DEFAULTS.visualColor, ownImage: s.ownImage ?? DEFAULTS.ownImage,
        animationType: s.animationType ?? DEFAULTS.animationType, animationSpeed: s.animationSpeed ?? DEFAULTS.animationSpeed,
        imagePath: s.imagePath ?? '', imageUrl: s.imageUrl ?? '', thumbnail: b.thumbnail ?? '',
        onLimit: s.onLimit ?? 'general', points: s.points ?? 'general',
        effect: b.effect ? { soundId: b.effect.soundId, withSound: b.effect.withSound, volume: b.effect.volume, layer: b.effect.layer, fit: b.effect.fit } : null,
        keep: { volume: b.volume ?? null, settings: s, rewardIds: { twitch: tw?.rewardId, kick: kk?.rewardId } },
    };
};

/** Lo que se manda a la API por un botón (ButtonInput). */
const toInput = (b: BoardButton, snap: BoardButton | undefined, rewards: ChannelReward[], withRewards = true) => {
    const settings: Record<string, unknown> = { ...(b.keep?.settings ?? {}) };
    for (const k of EDITABLE_KEYS) settings[k] = (b as any)[k];
    const reward = (platform: 'twitch' | 'kick', title: string | null) => {
        if (!title) return null;
        const prevTitle = platform === 'twitch' ? snap?.rewardTwitch : snap?.rewardKick;
        const prevId = b.keep?.rewardIds?.[platform];
        const id = prevTitle === title && prevId ? prevId : rewards.find(r => r.platform === platform && r.title === title)?.id;
        return id ? { platform, rewardId: id, rewardTitle: title } : null;
    };
    return {
        name: b.name, enabled: b.enabled, allowedRole: b.role, command: b.command || null, commandEnabled: b.commandEnabled, extensionFree: b.extensionFree, bitsAmount: b.bits ?? 0,
        tipMin: b.tipMin, cooldownS: b.cooldown, userCooldownS: b.userCooldown, perStreamLimit: b.perStream, volume: b.keep?.volume ?? null, thumbnail: b.thumbnail ?? '',
        effect: b.effect ?? { soundId: 0 },
        settings, media: b.media.map(m => ({ soundId: m.soundId, volume: m.volume })),
        rewards: withRewards ? [reward('twitch', b.rewardTwitch), reward('kick', b.rewardKick)].filter(Boolean) : [],
    };
};

const sameRewards = (a: BoardButton, b: BoardButton | undefined) => !!b && a.rewardTwitch === b.rewardTwitch && a.rewardKick === b.rewardKick;

export interface LiveBoard {
    d: LiveDraft;
    status: LiveStatus | null;
    loading: boolean;
    /** Ya llegaron los datos al menos una vez. */
    ready: boolean;
    error: string | null;
    dirty: boolean;
    saving: boolean;
    save: () => Promise<string | null>;
    reload: () => Promise<void>;
}

/** active = la cuenta tiene el interruptor prendido. Sin eso no llama a la API. */
export function useLiveBoard(active: boolean): LiveBoard {
    const [status, setStatus] = useState<LiveStatus | null>(null);
    const [loading, setLoading] = useState(false);
    const [error, setError] = useState<string | null>(null);
    const [saving, setSaving] = useState(false);
    const [ready, setReady] = useState(false);
    const [sounds, setSounds] = useState<LibrarySound[]>([]);
    const [profiles, setProfiles] = useState<Profile[]>([]);
    const [activeProfile, setActiveProfileState] = useState(0);
    const [favs, setFavs] = useState<Set<number>>(new Set());
    const [showAdult, setShowAdultState] = useState(false);
    const [exploreRoleMode, setExploreRoleModeState] = useState<ExploreRoleMode>('and_up');
    const [sounding, setSounding] = useState(false);
    const [sessionPlatform, setSessionPlatform] = useState<'twitch' | 'kick'>('twitch');
    const [trigger, setTriggerState] = useState<TriggerSettings>(DEFAULT_TRIGGER);
    const [chatMessage, setChatMessage] = useState<ChatMessage>(DEFAULT_CHAT);
    const [command, setCommand] = useState<CommandSettings>(DEFAULT_COMMAND);
    const [commandConflicts, setCommandConflicts] = useState<CommandConflict[]>([]);
    const [tips, setTips] = useState<TipsInfo | null>(null);
    const [page, setPageState] = useState<PageSettings>({ enabled: true, showAdult: true, url: '' });
    const [extensionOn, setExtensionState] = useState(false);
    const [bitsPrices, setBitsPrices] = useState<number[]>([]);
    const [ranking, setRanking] = useState<RankingSettings>(DEFAULT_RANKING);
    const [plan, setPlan] = useState<PanelPlan>({ active: 30, profiles: 3, storageUsedMb: 0, storageMb: 0 });
    const [channelRewards, setChannelRewards] = useState<ChannelReward[]>([]);
    const [activity, setActivity] = useState<ActivityItem[]>([]);
    const [trendingWords, setTrendingWords] = useState<string[]>([]);
    const [queue, setQueue] = useState<QueueState>({ loaded: false, paused: false, moderators: 'mods', overlays: [], events: [] });
    const [dirty, setDirty] = useState(false);
    const snapshot = useRef<{ profiles: Profile[]; active: number }>({ profiles: [], active: 0 });
    const tempId = useRef(-1);

    const reload = useCallback(async () => {
        if (!active) return;
        setLoading(true);
        try {
            let st = (await api.get('/sound-library/status')).data as LiveStatus;
            if (st.enabled && !st.boardReady) {
                await api.post('/sound-library/board/bootstrap');
                st = (await api.get('/sound-library/status')).data as LiveStatus;
            }
            setStatus(st);
            const [board, explore, mine, favorites, media, rewards, act] = await Promise.all([
                api.get('/sound-library/board'),
                api.get('/sound-library/explore', { params: { sort: 'trending', page: 1 } }),
                api.get('/sound-library/mine'),
                api.get('/sound-library/favorites'),
                api.get('/timer/media').catch(() => null),
                api.get('/soundalerts/channel-points-rewards').catch(() => null),
                api.get('/sound-library/board/activity').catch(() => null),
            ]);
            // Biblioteca: más páginas de Explorar mientras haya (tope de 10 páginas; la búsqueda del servidor queda para cuando crezca).
            const exploreRows: any[] = [...explore.data.sounds];
            const total = explore.data.total as number;
            for (let p = 2; exploreRows.length < total && p <= 10; p++) {
                const more = await api.get('/sound-library/explore', { params: { sort: 'trending', page: p } });
                exploreRows.push(...more.data.sounds);
                if (more.data.sounds.length === 0) break;
            }
            const map = new Map<number, LibrarySound>();
            exploreRows.forEach((x, i) => map.set(x.id, toSound(x, exploreRows.length - i)));
            (favorites.data.sounds as any[]).forEach(x => { if (!map.has(x.id)) map.set(x.id, toSound(x)); });
            (mine.data.sounds as any[]).forEach(x => map.set(x.id, { ...toSound({ ...x, mine: true, origin: 'user' }, map.get(x.id)?.trend ?? 0) }));
            for (const p of board.data.profiles as any[])
                for (const b of p.buttons as any[])
                    for (const m of [...b.media, ...(b.effect ? [b.effect] : [])] as any[]) if (m.sound && !map.has(m.soundId)) map.set(m.soundId, toSound(m.sound));
            for (const f of (explore.data.featured ?? []) as any[]) if (!map.has(f.id)) map.set(f.id, toSound(f));
            const list = [...map.values()];
            setSoundRegistry(list);
            setSounds(list);
            setFavs(new Set((favorites.data.sounds as any[]).map(x => x.id)));
            setTrendingWords(explore.data.trendingWords ?? []);

            const profs: Profile[] = (board.data.profiles as any[]).map(p => ({ id: p.id, name: p.name, buttons: (p.buttons as any[]).map(toButton) }));
            const act0 = board.data.activeBoardId ?? profs[0]?.id ?? 0;
            snapshot.current = { profiles: JSON.parse(JSON.stringify(profs)), active: act0 };
            setProfiles(profs);
            setActiveProfileState(act0);
            setShowAdultState(!!board.data.settings?.showAdult);
            setExploreRoleModeState(board.data.exploreSettings?.roleMode === 'only' ? 'only' : 'and_up');
            setSounding(!!board.data.live);
            setSessionPlatform(board.data.sessionPlatform === 'kick' ? 'kick' : 'twitch');
            setTriggerState({ ...DEFAULT_TRIGGER, ...(board.data.triggerSettings ?? {}) });
            setChatMessage({ ...DEFAULT_CHAT, ...(board.data.chatMessage ?? {}) });
            setCommand({ ...DEFAULT_COMMAND, ...(board.data.commandSettings ?? {}) });
            setCommandConflicts(board.data.commandConflicts ?? []);
            setTips(board.data.tips ?? null);
            setExtensionState(board.data.extensionSettings?.enabled === true);
            setBitsPrices(board.data.bitsPrices ?? []);
            setRanking({ ...DEFAULT_RANKING, ...(board.data.rankingSettings ?? {}) });
            setPageState({ enabled: board.data.pageSettings?.enabled !== false, showAdult: board.data.pageSettings?.showAdult !== false, url: board.data.pageUrl ?? '' });
            const inf = (n: number) => (n < 0 ? Number.POSITIVE_INFINITY : n);
            const mb = (b: number) => Math.round(b / 1024 / 1024);
            setPlan({
                active: inf(board.data.limits.buttonsPerProfile), profiles: inf(board.data.limits.profiles),
                storageUsedMb: media?.data?.totalStorageUsed ? mb(media.data.totalStorageUsed) : 0,
                storageMb: media?.data?.maxStorageAllowed && media.data.maxStorageAllowed > 0 ? mb(media.data.maxStorageAllowed) : Number.POSITIVE_INFINITY,
            });

            // Recompensas: la lista de hoy es de la plataforma de la sesión; las vinculadas de la otra plataforma se conservan.
            const platform = board.data.sessionPlatform as 'twitch' | 'kick';
            const fromApi: ChannelReward[] = rewards?.data?.success
                ? (rewards.data.rewards as any[]).map(r => ({ platform, id: r.id, title: r.title, cost: r.cost, color: r.background_color || '' }))
                : [];
            const linked: ChannelReward[] = [];
            for (const p of board.data.profiles as any[]) for (const b of p.buttons as any[]) for (const r of b.rewards as any[])
                if (!fromApi.some(x => x.platform === r.platform && x.id === r.rewardId) && !linked.some(x => x.platform === r.platform && x.id === r.rewardId))
                    linked.push({ platform: r.platform, id: r.rewardId, title: r.rewardTitle, cost: 0, color: '' });
            setChannelRewards([...fromApi, ...linked]);

            const now = Date.now();
            setActivity(((act?.data?.items ?? []) as any[]).map((a, i) => ({
                id: i + 1, minutesAgo: Math.max(0, Math.floor((now - parseAt(a.at).getTime()) / 60000)), user: a.viewer ?? '',
                platform: a.platform === 'kick' ? 'kick' : 'twitch', button: a.name, via: a.via === 'reward' ? 'reward' : a.via, status: a.status, reasonCode: a.reason, waitLeft: a.waitLeftS ?? undefined, points: a.points ?? undefined, pointsError: a.pointsError ?? undefined,
            })));
            setDirty(false);
            setError(null);
            setReady(true);
        } catch (e) {
            setError(errCode(e));
        } finally {
            setLoading(false);
        }
    }, [active]);

    useEffect(() => { if (active) reload(); else setSoundRegistry(null); return () => setSoundRegistry(null); }, [active, reload]);

    // F4.3 — La cola vive en el overlay de OBS: se pregunta cada pocos segundos lo que informó (solo con la pestaña visible).
    const loadQueue = useCallback(async () => {
        try {
            const r = (await api.get('/sound-library/board/queue')).data;
            setQueue({ loaded: true, paused: !!r.paused, moderators: (r.moderators ?? 'mods') as QueueModerators, overlays: r.overlays ?? [], events: r.events ?? [] });
        } catch { /* se reintenta en la próxima vuelta */ }
    }, []);
    useEffect(() => {
        if (!active || !ready || !sounding) return;
        loadQueue();
        const id = window.setInterval(() => { if (document.visibilityState === 'visible') loadQueue(); }, 4000);
        return () => window.clearInterval(id);
    }, [active, ready, sounding, loadQueue]);

    const markDirty = () => setDirty(true);

    const save = useCallback(async (): Promise<string | null> => {
        setSaving(true);
        try {
            const snap = snapshot.current;
            const snapProfiles = new Map(snap.profiles.map(p => [p.id, p]));
            const idMap = new Map<number, number>();
            for (const p of profiles) {
                if (snapProfiles.has(p.id)) continue;
                const r = await api.post('/sound-library/board/profiles', { name: p.name });
                idMap.set(p.id, r.data.id);
            }
            for (const p of profiles) {
                const boardId = idMap.get(p.id) ?? p.id;
                const old = snapProfiles.get(p.id);
                const oldButtons = new Map((old?.buttons ?? []).map(b => [b.id, b]));
                const keepIds = new Set(p.buttons.map(b => b.id));
                // 1) borrar, 2) soltar recompensas que cambian de botón, 3) editar, 4) crear, 5) ordenar.
                for (const b of old?.buttons ?? []) if (!keepIds.has(b.id)) await api.delete(`/sound-library/board/buttons/${b.id}`);
                const changed = p.buttons.filter(b => oldButtons.has(b.id)
                    && JSON.stringify(toInput(b, oldButtons.get(b.id), channelRewards)) !== JSON.stringify(toInput(oldButtons.get(b.id)!, oldButtons.get(b.id), channelRewards)));
                for (const b of changed.filter(b => !sameRewards(b, oldButtons.get(b.id))))
                    await api.put(`/sound-library/board/profiles/${boardId}/buttons/${b.id}`, toInput(oldButtons.get(b.id)!, oldButtons.get(b.id), channelRewards, false));
                for (const b of changed) await api.put(`/sound-library/board/profiles/${boardId}/buttons/${b.id}`, toInput(b, oldButtons.get(b.id), channelRewards));
                const finalIds: number[] = [];
                for (const b of p.buttons) {
                    if (oldButtons.has(b.id)) { finalIds.push(b.id); continue; }
                    const r = await api.post(`/sound-library/board/profiles/${boardId}/buttons`, toInput(b, undefined, channelRewards));
                    finalIds.push(r.data.id);
                }
                const oldOrder = (old?.buttons ?? []).filter(b => keepIds.has(b.id)).map(b => b.id);
                if (JSON.stringify(oldOrder) !== JSON.stringify(finalIds)) await api.post(`/sound-library/board/profiles/${boardId}/reorder`, { ids: finalIds });
            }
            for (const p of snap.profiles) if (!profiles.some(x => x.id === p.id)) await api.delete(`/sound-library/board/profiles/${p.id}`);
            const act = idMap.get(activeProfile) ?? activeProfile;
            if (act !== snap.active && act > 0) await api.post(`/sound-library/board/profiles/${act}/activate`);
            await reload();
            return null;
        } catch (e) {
            const code = errCode(e);
            await reload(); // queda lo que se guardó hasta el error; el resto se vuelve a mostrar como estaba
            return code;
        } finally {
            setSaving(false);
        }
    }, [profiles, activeProfile, channelRewards, reload]);

    const actions: LiveActions = useMemo(() => ({
        publish: async (id, rights) => {
            try { await api.post(`/sound-library/sounds/${id}/publish`, { rightsConfirmed: rights }); await reload(); return null; } catch (e) { return errCode(e); }
        },
        unpublish: async id => {
            try { await api.post(`/sound-library/sounds/${id}/unpublish`); await reload(); return null; } catch (e) { return errCode(e); }
        },
        upload: async (file, type, meta, publish, rights) => {
            try {
                const fd = new FormData();
                fd.append('file', file); fd.append('fileType', type); fd.append('category', 'sound-alerts');
                const up = await api.post('/timer/media/upload', fd, { headers: { 'Content-Type': 'multipart/form-data' } });
                if (!up.data?.success) return up.data?.message || 'upload_failed';
                const reg = await api.post('/sound-library/sounds', { mediaFileId: up.data.file.id, ...meta, freshUpload: true });
                if (publish) await api.post(`/sound-library/sounds/${reg.data.sound.id}/publish`, { rightsConfirmed: rights });
                await reload();
                return null;
            } catch (e) { await reload(); return errCode(e); }
        },
        clips: async cursor => {
            try {
                const r = await api.get('/sound-library/clips', { params: cursor ? { after: cursor } : undefined });
                return { clips: r.data.clips, cursor: r.data.cursor ?? null };
            } catch (e) { return { clips: [], cursor: null, error: errCode(e) }; }
        },
        importClip: async (clipId, mode, startMs, endMs, meta, publish, rights) => {
            try {
                const r = await api.post('/sound-library/clips/import', { clipId, mode, startMs, endMs, ...meta }, { timeout: 120000 });
                if (publish) await api.post(`/sound-library/sounds/${r.data.sound.id}/publish`, { rightsConfirmed: rights });
                await reload();
                return null;
            } catch (e) { await reload(); return errCode(e); }
        },
    }), [reload]);

    const d: LiveDraft = {
        live: true,
        sounds,
        profiles,
        activeProfile,
        setActiveProfile: id => { setActiveProfileState(id); markDirty(); },
        favs,
        toggleFav: id => {
            const fav = !favs.has(id);
            setFavs(prev => { const n = new Set(prev); if (fav) n.add(id); else n.delete(id); return n; });
            api.post(`/sound-library/sounds/${id}/favorite`, { favorite: fav }).catch(() => reload());
        },
        updateSound: (id, patch) => setSounds(prev => prev.map(s => (s.id === id ? { ...s, ...patch } : s))),
        addSound: s => setSounds(prev => [s, ...prev]),
        updateButton: (profileId, buttonId, patch) => {
            setProfiles(prev => prev.map(p => (p.id !== profileId ? p : { ...p, buttons: p.buttons.map(b => (b.id === buttonId ? { ...b, ...patch } : b)) })));
            markDirty();
        },
        setButtons: (profileId, buttons) => { setProfiles(prev => prev.map(p => (p.id === profileId ? { ...p, buttons } : p))); markDirty(); },
        addToProfiles: (sound, ids) => {
            setProfiles(prev => prev.map(p => (!ids.includes(p.id) ? p : { ...p, buttons: [...p.buttons, newButton(tempId.current--, sound, { role: command.role, cooldown: command.soundCooldownS, userCooldown: command.userCooldownS })] })));
            markDirty();
        },
        addProfile: name => {
            const id = tempId.current--;
            setProfiles(prev => [...prev, { id, name, buttons: [] }]);
            setActiveProfileState(id);
            markDirty();
        },
        queuePaused: queue.paused,
        setQueuePaused: v => { setQueue(q => ({ ...q, paused: v })); api.post(`/sound-library/board/queue/${v ? 'pause' : 'resume'}`).then(loadQueue).catch(loadQueue); },
        showAdult,
        setShowAdult: v => { setShowAdultState(v); api.put('/sound-library/board/settings', { showAdult: v }).catch(() => reload()); },
        sounding,
        sessionPlatform,
        trigger,
        setTrigger: patch => {
            setTriggerState(prev => ({ ...prev, ...patch }));
            api.put('/sound-library/board/settings', patch).catch(() => reload());
        },
        createReward: async (platform, title, cost) => {
            try {
                const { data } = await api.post('/sound-library/board/rewards', { platform, title, cost });
                setChannelRewards(prev => [...prev, { platform, id: data.reward.id, title: data.reward.title, cost, color: '' }]);
                return null;
            } catch (e) { return errCode(e); }
        },
        chatMessage,
        saveChatMessage: async c => {
            const before = chatMessage;
            setChatMessage(c);
            try { await api.put('/sound-library/board/settings', { chat: c }); return null; } catch (e) { setChatMessage(before); return errCode(e); }
        },
        command,
        saveCommand: async c => {
            try {
                await api.put('/sound-library/board/settings', { command: c });
                await reload();
                return null;
            } catch (e) { return errCode(e); }
        },
        commandConflicts,
        tips,
        queue,
        queueAction: async a => {
            try {
                if (a === 'pause' || a === 'resume') setQueue(q => ({ ...q, paused: a === 'pause' }));
                await api.post(`/sound-library/board/queue/${a}`);
                await loadQueue();
                return null;
            } catch (e) { await loadQueue(); return errCode(e); }
        },
        extensionOn,
        bitsPrices,
        setExtensionOn: on => {
            setExtensionState(on);
            api.put('/sound-library/board/settings', { extensionEnabled: on }).catch(() => reload());
        },
        ranking,
        saveRanking: async r => {
            const before = ranking;
            // Los nombres se limpian igual que en el servidor (sin @, en minúsculas, sin repetir)
            const clean = { ...r, hidden: [...new Set(r.hidden.map(n => n.trim().replace(/^@+/, '').toLowerCase()).filter(Boolean))] };
            setRanking(clean);
            try { await api.put('/sound-library/board/settings', { ranking: clean }); return null; } catch (e) { setRanking(before); return errCode(e); }
        },
        page,
        setPage: patch => {
            setPageState(prev => ({ ...prev, ...patch }));
            api.put('/sound-library/board/settings', { pageEnabled: patch.enabled, pageShowAdult: patch.showAdult }).catch(() => reload());
        },
        exploreRoleMode,
        // Los conteos por rol los calcula el servidor con el ajuste guardado: se guarda y se vuelve a cargar
        setExploreRoleMode: m => {
            setExploreRoleModeState(m);
            api.put('/sound-library/board/settings', { exploreRoleMode: m }).then(() => reload()).catch(() => reload());
        },
        setQueueModerators: async m => {
            try {
                setQueue(q => ({ ...q, moderators: m }));
                await api.put('/sound-library/board/settings', { queueModerators: m });
                return null;
            } catch (e) { await loadQueue(); return errCode(e); }
        },
        termsAccepted: !!status?.termsAccepted,
        setTermsAccepted: v => {
            if (!v || !status) return;
            api.post('/sound-library/terms/accept', { version: status.termsVersion, language: document.documentElement.lang?.startsWith('en') ? 'en' : 'es' })
                .then(() => reload()).catch(e => setError(errCode(e)));
        },
        plan,
        twitchRewards: channelRewards.filter(r => r.platform === 'twitch').map(r => r.title),
        kickRewards: channelRewards.filter(r => r.platform === 'kick').map(r => r.title),
        channelRewards,
        activity,
        trendingWords,
        actions,
    };

    return { d, status, loading, ready, error, dirty, saving, save, reload };
}
