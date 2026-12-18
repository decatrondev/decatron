// Overlay de OBS de la Cola de jugadores (F6, .dev/plans/cola-jugadores/PLAN.md §11): tipos de lo que manda el servidor
// (PlayerQueueOverlay.SnapshotAsync) y la apariencia editable. El servidor guarda la apariencia tal cual (solo valida tamaño
// y que layout sea list, bar o card): los valores por defecto viven aquí.
import { FONT_FAMILIES } from '../../music-overlay/defaults';
import type { OverlayTheme, ShowHideAnimation, TextShadow } from '../../music-overlay/types';

export { FONT_FAMILIES };
export type { OverlayTheme, ShowHideAnimation, TextShadow };

export type QueueLayout = 'list' | 'bar' | 'card';
export const LAYOUTS: QueueLayout[] = ['list', 'bar', 'card'];

export interface QueueBlock { enabled: boolean; x: number; y: number; width: number; height: number }
export type BlockId = 'header' | 'playing' | 'next' | 'call';
export const BLOCKS: BlockId[] = ['header', 'playing', 'next', 'call'];

export interface QueueShow {
    /** Encabezado: nombre del modo, cupos libres y estado (abierta o cerrada). */
    mode: boolean; slots: boolean; status: boolean;
    /** En cada persona: ícono de plataforma, rol, ⭐ de prioridad y su puesto en la fila. */
    platform: boolean; role: boolean; priority: boolean; position: boolean;
    /** Cuenta regresiva de !listo cuando a alguien le toca. */
    countdown: boolean;
    /** Cuántos esperan en total, junto al título de «Siguen». */
    waitingCount: boolean;
}

/** Títulos propios. Vacío = el texto de siempre en el idioma del canal. */
export interface QueueTitles {
    header: string; playing: string; next: string; call: string; closed: string; empty: string; more: string;
}

export interface QueueAnimations {
    /** Alguien entra a la fila. */
    join: boolean;
    /** A alguien le toca: se resalta mientras corre su cuenta regresiva. */
    called: boolean;
    /** Alguien pasa al final de la fila (no respondió o el streamer lo movió). */
    toEnd: boolean;
    /** Cambio de modo: el encabezado destella. */
    modeChange: boolean;
    durationMs: number;
}

export interface QueueOverlayDesign {
    layout: QueueLayout;
    canvas: { width: number; height: number };
    header: QueueBlock;
    playing: QueueBlock;
    next: QueueBlock;
    call: QueueBlock;
    show: QueueShow;
    /** Personas de la fila que se ven; el resto sale como «… y N más». */
    nextCount: number;
    titles: QueueTitles;
    /** Con la cola cerrada (o apagada): ocultar todo o mostrar «Cola cerrada». */
    closed: 'hide' | 'show';
    /** Sin nadie en la fila ni jugando: mostrar el aviso de fila vacía (si no, el bloque queda solo con su título). */
    showEmpty: boolean;
    anim: QueueAnimations;
    /** Al abrir y cerrar la cola (solo con «ocultar» la cola cerrada). */
    enter: ShowHideAnimation;
    exit: ShowHideAnimation;
    theme: OverlayTheme;
    font: string;
    fontSize: number;
    textColor: string;
    secondaryColor: string;
    textShadow: TextShadow;
}

const block = (x: number, y: number, width: number, height: number, enabled = true): QueueBlock => ({ enabled, x, y, width, height });

const COMMON = {
    show: { mode: true, slots: true, status: true, platform: true, role: true, priority: true, position: true, countdown: true, waitingCount: true },
    titles: { header: '', playing: '', next: '', call: '', closed: '', empty: '', more: '' },
    closed: 'show' as const,
    showEmpty: true,
    anim: { join: true, called: true, toEnd: true, modeChange: true, durationMs: 600 },
    enter: { type: 'fade', direction: 'top', durationMs: 500, easing: 'ease-out' } as ShowHideAnimation,
    exit: { type: 'fade', direction: 'top', durationMs: 400, easing: 'ease-in' } as ShowHideAnimation,
    theme: {
        panelBackground: 'rgba(12, 14, 20, 0.86)', panelBorderColor: 'rgba(59, 130, 246, 0.40)', panelBorderWidth: 1,
        panelRadius: 16, panelBlur: 8, panelShadow: true, accent: '#3b82f6', coverRadius: 12,
    } as OverlayTheme,
    font: 'Inter',
    textColor: '#ffffff',
    secondaryColor: '#cbd5e1',
    textShadow: 'soft' as TextShadow,
};

/** Cada diseño parte con su lienzo y sus bloques; todo lo demás es común y se puede cambiar. */
export function defaultDesign(layout: QueueLayout = 'list'): QueueOverlayDesign {
    const c = structuredClone(COMMON);
    if (layout === 'bar') {
        return {
            ...c, layout, canvas: { width: 1920, height: 110 }, nextCount: 3, fontSize: 22,
            header: block(0, 0, 300, 110), playing: block(310, 0, 700, 110), next: block(1020, 0, 660, 110), call: block(1690, 0, 230, 110),
        };
    }
    if (layout === 'card') {
        return {
            ...c, layout, canvas: { width: 440, height: 390 }, nextCount: 3, fontSize: 22,
            header: block(0, 0, 440, 70), playing: block(0, 78, 440, 140), next: block(0, 226, 440, 160), call: block(0, 330, 440, 56, false),
        };
    }
    return {
        ...c, layout: 'list', canvas: { width: 520, height: 780 }, nextCount: 5, fontSize: 26,
        header: block(0, 0, 520, 110), playing: block(0, 120, 520, 250), next: block(0, 380, 520, 320), call: block(0, 710, 520, 70),
    };
}

/** Mezcla lo guardado (puede venir incompleto o de una versión vieja) con los valores por defecto de su diseño. */
export function mergeDesign(loaded?: Partial<QueueOverlayDesign> | null): QueueOverlayDesign {
    const l = loaded ?? {};
    const d = defaultDesign(l.layout && LAYOUTS.includes(l.layout) ? l.layout : 'list');
    const out: QueueOverlayDesign = {
        ...d, ...l, layout: d.layout,
        canvas: { ...d.canvas, ...(l.canvas ?? {}) },
        show: { ...d.show, ...(l.show ?? {}) },
        titles: { ...d.titles, ...(l.titles ?? {}) },
        anim: { ...d.anim, ...(l.anim ?? {}) },
        enter: { ...d.enter, ...(l.enter ?? {}) },
        exit: { ...d.exit, ...(l.exit ?? {}) },
        theme: { ...d.theme, ...(l.theme ?? {}) },
    };
    for (const id of BLOCKS) out[id] = { ...d[id], ...(l[id] ?? {}) };
    out.nextCount = Math.max(0, Math.min(30, Math.round(out.nextCount)));
    return out;
}

export interface QueuePerson {
    id: number;
    name: string;
    platform: 'twitch' | 'kick';
    role: string | null;
    prioritized: boolean;
    /** waiting | called | playing */
    status: string;
    callDeadline: string | null;
}

/** Lo que manda el servidor (camelCase). Sin Riot ID ni rango. */
export interface QueueSnapshot {
    found: boolean;
    display: string;
    lang: 'es' | 'en';
    enabled: boolean;
    isOpen: boolean;
    mode: { name: string; slots: number; usesRoles: boolean } | null;
    freeSlots: number;
    maxSize: number;
    waitingCount: number;
    group: QueuePerson[];
    waiting: QueuePerson[];
    joinCommand: string | null;
    designId: number | null;
    design: Partial<QueueOverlayDesign> | null;
    showPromo: boolean;
    promos: unknown;
    serverNow: string;
}

export const parseUtc = (value: string): number => Date.parse(/(?:Z|[+-]\d\d:?\d\d)$/i.test(value) ? value : `${value}Z`);

const SAMPLE_NAMES = ['Camila', 'Rodrigo_GG', 'LunaMid', 'Toto', 'NachoJungla', 'ValeSupp', 'Pablito', 'Sofi', 'Matias', 'Ana', 'Diego', 'Lucas'];
const SAMPLE_ROLES = ['top', 'jungle', 'mid', 'adc', 'support'];

/** Cola de ejemplo para la vista previa del panel. extraWaiting suma gente a la fila (para probar «… y N más»). */
export function demoSnapshot(opts: { lang: 'es' | 'en'; display: string; joinCommand: string | null; modeName: string; usesRoles: boolean; slots: number; extraWaiting?: number; closed?: boolean; showPromo?: boolean }): QueueSnapshot {
    const person = (i: number, status: string): QueuePerson => ({
        id: i + 1, name: SAMPLE_NAMES[i % SAMPLE_NAMES.length] + (i >= SAMPLE_NAMES.length ? String(i) : ''),
        platform: i % 3 === 2 ? 'kick' : 'twitch',
        role: opts.usesRoles ? SAMPLE_ROLES[i % SAMPLE_ROLES.length] : null,
        prioritized: i === 3, status,
        callDeadline: status === 'called' ? new Date(Date.now() + 45_000).toISOString() : null,
    });
    const group = [person(0, 'playing'), person(1, 'called')].slice(0, Math.max(1, opts.slots));
    const waitingTotal = 7 + (opts.extraWaiting ?? 0);
    const waiting = Array.from({ length: waitingTotal }, (_, i) => person(i + 2, 'waiting'));
    return {
        found: true, display: opts.display, lang: opts.lang, enabled: true, isOpen: !opts.closed,
        mode: { name: opts.modeName, slots: opts.slots, usesRoles: opts.usesRoles },
        freeSlots: Math.max(0, opts.slots - group.length), maxSize: 30, waitingCount: waiting.length,
        group, waiting, joinCommand: opts.joinCommand, designId: null, design: null,
        showPromo: !!opts.showPromo, promos: null, serverNow: new Date().toISOString(),
    };
}

/** Reemplaza {command}, {count}, {mode} y {slots} en los títulos propios. */
export function fill(template: string, vars: Record<string, string | number | null | undefined>): string {
    return template.replace(/\{(\w+)\}/g, (m, k: string) => {
        const v = vars[k.toLowerCase()];
        return v == null ? m : String(v);
    });
}
