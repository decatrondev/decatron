// Overlays de OBS de la biblioteca de sonidos (F8, .dev/plans/biblioteca-sonidos/F8_PROPUESTA.md): lo que manda el servidor y la
// apariencia editable. El servidor guarda la apariencia tal cual: los valores por defecto viven aquí.
import { FONT_FAMILIES } from '../music-overlay/defaults';
import type { OverlayTheme, ShowHideAnimation, TextShadow } from '../music-overlay/types';

export { FONT_FAMILIES };
export type { OverlayTheme, ShowHideAnimation, TextShadow };

export interface OverlayBlock { enabled: boolean; x: number; y: number; width: number; height: number }

/** Lo que comparten los overlays de la biblioteca. */
export interface OverlaySkin {
    canvas: { width: number; height: number };
    theme: OverlayTheme;
    font: string;
    fontSize: number;
    textColor: string;
    secondaryColor: string;
    textShadow: TextShadow;
    enter: ShowHideAnimation;
    exit: ShowHideAnimation;
}

const SKIN: Omit<OverlaySkin, 'canvas'> = {
    theme: {
        panelBackground: 'rgba(12, 14, 20, 0.86)', panelBorderColor: 'rgba(59, 130, 246, 0.40)', panelBorderWidth: 1,
        panelRadius: 16, panelBlur: 8, panelShadow: true, accent: '#3b82f6', coverRadius: 12,
    },
    font: 'Inter',
    fontSize: 26,
    textColor: '#ffffff',
    secondaryColor: '#cbd5e1',
    textShadow: 'soft',
    enter: { type: 'fade', direction: 'top', durationMs: 500, easing: 'ease-out' },
    exit: { type: 'fade', direction: 'top', durationMs: 400, easing: 'ease-in' },
};

export type RankPeriod = 'stream' | 'week' | 'month' | 'all';
export const RANK_PERIODS: RankPeriod[] = ['stream', 'week', 'month', 'all'];
export const RANK_SIZE = { min: 1, max: 25 };

export type RankBlockId = 'title' | 'list';
export const RANK_BLOCKS: RankBlockId[] = ['title', 'list'];

export interface RankDesign extends OverlaySkin {
    title: OverlayBlock;
    list: OverlayBlock;
    show: { period: boolean; platform: boolean; count: boolean };
    /** Vacío = el texto de siempre en el idioma del canal. */
    titles: { title: string; empty: string };
    /** Sin nadie todavía: mostrar el aviso o esconder el overlay. */
    empty: 'show' | 'hide';
    /** Quien entra o sube de puesto se resalta un momento. */
    animateChanges: boolean;
}

export function defaultRankDesign(): RankDesign {
    return {
        ...structuredClone(SKIN),
        canvas: { width: 480, height: 420 },
        title: { enabled: true, x: 0, y: 0, width: 480, height: 90 },
        list: { enabled: true, x: 0, y: 100, width: 480, height: 320 },
        show: { period: true, platform: true, count: true },
        titles: { title: '', empty: '' },
        empty: 'show',
        animateChanges: true,
    };
}

/** Mezcla lo guardado (puede venir incompleto o de una versión vieja) con los valores por defecto. */
export function mergeRankDesign(loaded?: Partial<RankDesign> | null): RankDesign {
    const d = defaultRankDesign();
    const l = loaded ?? {};
    return {
        ...d, ...l,
        canvas: { ...d.canvas, ...l.canvas }, title: { ...d.title, ...l.title }, list: { ...d.list, ...l.list },
        show: { ...d.show, ...l.show }, titles: { ...d.titles, ...l.titles },
        theme: { ...d.theme, ...l.theme }, enter: { ...d.enter, ...l.enter }, exit: { ...d.exit, ...l.exit },
    };
}

export interface RankRow { position: number; name: string; platform: string | null; count: number }
export interface RankList { platform: string | null; rows: RankRow[] }
export interface RankSettings { period: RankPeriod; size: number; split: boolean; design: Partial<RankDesign> | null }

/** GET /api/public/sound-overlays/{canal}/rank */
export interface RankState {
    found: boolean;
    overlayKey?: string;
    lang: 'es' | 'en';
    design: Partial<RankDesign> | null;
    period: RankPeriod;
    /** false = «directo actual» sin directo en curso: el overlay se esconde. */
    live: boolean;
    lists: RankList[];
}

const SAMPLE = ['Camila', 'Rodrigo', 'Luna', 'Toto', 'Nacho', 'Valentina', 'Pablito', 'Sofi', 'Matias', 'Ana', 'Diego', 'Lucas'];

/** Ranking de ejemplo para la vista previa del panel. */
export function demoRank(s: Pick<RankSettings, 'period' | 'size' | 'split'>, lang: 'es' | 'en', empty = false): RankState {
    const rows: RankRow[] = empty ? [] : Array.from({ length: s.size }, (_, i) => ({
        position: i + 1, name: SAMPLE[i % SAMPLE.length] + (i >= SAMPLE.length ? String(i + 1) : ''), platform: i % 3 === 2 ? 'kick' : 'twitch', count: Math.max(1, 48 - i * 2 - (i % 3)),
    }));
    return {
        found: true, lang, design: null, period: s.period, live: true,
        lists: s.split ? ['twitch', 'kick'].map(p => ({ platform: p, rows: rows.map(r => ({ ...r, platform: p })) })) : [{ platform: null, rows }],
    };
}

// ── F8.2: último sonido ──

export type LastBlockId = 'card' | 'title' | 'sound' | 'viewer';
export const LAST_BLOCKS: LastBlockId[] = ['card', 'title', 'sound', 'viewer'];
/** 0 = queda fijo hasta el siguiente. */
export const LAST_HIDE = { min: 0, max: 3600 };

export interface LastDesign extends OverlaySkin {
    /** Fondo. */
    card: OverlayBlock;
    title: OverlayBlock;
    sound: OverlayBlock;
    viewer: OverlayBlock;
    /** Vacío = el texto de siempre en el idioma del canal. */
    titleText: string;
    showPlatform: boolean;
}

export function defaultLastDesign(): LastDesign {
    return {
        ...structuredClone(SKIN),
        canvas: { width: 480, height: 150 },
        card: { enabled: true, x: 0, y: 0, width: 480, height: 150 },
        title: { enabled: true, x: 24, y: 14, width: 432, height: 28 },
        sound: { enabled: true, x: 24, y: 46, width: 432, height: 46 },
        viewer: { enabled: true, x: 24, y: 98, width: 432, height: 34 },
        titleText: '',
        showPlatform: true,
    };
}

export function mergeLastDesign(loaded?: Partial<LastDesign> | null): LastDesign {
    const d = defaultLastDesign();
    const l = loaded ?? {};
    return {
        ...d, ...l,
        canvas: { ...d.canvas, ...l.canvas }, card: { ...d.card, ...l.card }, title: { ...d.title, ...l.title }, sound: { ...d.sound, ...l.sound }, viewer: { ...d.viewer, ...l.viewer },
        theme: { ...d.theme, ...l.theme }, enter: { ...d.enter, ...l.enter }, exit: { ...d.exit, ...l.exit },
    };
}

/** GET /api/public/sound-overlays/{canal}/last */
export interface LastState {
    found: boolean;
    overlayKey?: string;
    lang: 'es' | 'en';
    design?: Partial<LastDesign> | null;
    hideAfterS: number;
    /** Sin viewer: persona oculta o anónima. Sin platform: propina. */
    sound?: { name: string; viewer?: string | null; platform?: string | null; startedAt: number; ageMs: number } | null;
}
