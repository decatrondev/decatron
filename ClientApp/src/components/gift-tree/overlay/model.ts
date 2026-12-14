// Overlay de OBS del Árbol de regalos (A6): tipos de lo que manda el servidor y la apariencia editable.
// Los valores por defecto son los mismos que GiftTreeOverlaySettings (Decatron.Services/GiftTree/GiftTreeOverlay.cs):
// si cambias uno, cambia el otro.
import { FONT_FAMILIES } from '../../music-overlay/defaults';
import type { OverlayTheme, ShowHideAnimation, TextShadow } from '../../music-overlay/types';
import type { GiftSize, Zone } from '../art';

export { FONT_FAMILIES };
export type { OverlayTheme, ShowHideAnimation, TextShadow };

export const OVERLAY_CANVAS = { width: 1920, height: 1080 };

export interface OverlayBlock { enabled: boolean; x: number; y: number; width: number; height: number }

export type BlockId = 'scene' | 'alert' | 'opening' | 'goal' | 'qr' | 'brand';
export const BLOCKS: BlockId[] = ['scene', 'alert', 'opening', 'goal', 'qr', 'brand'];

export type SceneMode = 'full' | 'tree' | 'snow';
export interface SceneStyle {
    mode: SceneMode;
    showUnder: boolean; showRoom: boolean; showSack: boolean; showDecorations: boolean;
    snowGround: boolean; groundColor: string; snowfall: boolean; snowDensity: number; snowColor: string;
    lights: boolean; glow: boolean; glowColor: string;
}
export type AlertKind = 'gift' | 'star' | 'goal';
export interface AlertStyle {
    enabled: boolean; title: string; layout: 'row' | 'column';
    showName: boolean; showAmount: boolean; showDay: boolean; showAvatar: boolean;
    iconSize: number; titleSize: number; nameSize: number; minUsd: number;
}
export type OpeningLayout = 'side' | 'top' | 'message' | 'drawing';
export interface OpeningStyle {
    title: string; waitingText: string;
    shakeEnabled: boolean; shakeMs: number; burstEnabled: boolean; burstMs: number;
    layout: OpeningLayout; messageSize: number; drawingSize: number; iconSize: number; boxSize: number;
    titleSize: number; nameSize: number;
    showName: boolean; showAmount: boolean; showDay: boolean; showAvatar: boolean;
}

export interface GiftTreeOverlayAppearance {
    scene: OverlayBlock;
    alert: OverlayBlock;
    opening: OverlayBlock;
    goal: OverlayBlock;
    qr: OverlayBlock;
    brand: OverlayBlock;
    sceneStyle: SceneStyle;
    giftAlert: AlertStyle;
    starAlert: AlertStyle;
    goalAlert: AlertStyle;
    openingStyle: OpeningStyle;
    alertSeconds: number;
    openingSeconds: number;
    maxVoicesInRow: number;
    theme: OverlayTheme;
    font: string;
    textColor: string;
    secondaryColor: string;
    textShadow: TextShadow;
    enter: ShowHideAnimation;
    exit: ShowHideAnimation;
    qrCaption: string;
    volume: number;
    dropSound: boolean;
    openSound: boolean;
    starSound: boolean;
    goalSound: boolean;
    confetti: boolean;
}

const DEFAULT_ALERT: AlertStyle = {
    enabled: true, title: '', layout: 'row', showName: true, showAmount: true, showDay: true, showAvatar: true,
    iconSize: 150, titleSize: 24, nameSize: 40, minUsd: 0,
};

export const DEFAULT_OVERLAY: GiftTreeOverlayAppearance = {
    scene: { enabled: true, x: 1180, y: 620, width: 720, height: 405 },
    alert: { enabled: true, x: 560, y: 40, width: 800, height: 200 },
    opening: { enabled: true, x: 200, y: 170, width: 940, height: 720 },
    goal: { enabled: true, x: 40, y: 960, width: 560, height: 80 },
    qr: { enabled: true, x: 40, y: 720, width: 200, height: 220 },
    brand: { enabled: true, x: 1700, y: 20, width: 200, height: 60 },
    sceneStyle: {
        mode: 'full', showUnder: true, showRoom: true, showSack: true, showDecorations: true,
        snowGround: true, groundColor: '#eef4ff', snowfall: true, snowDensity: 60, snowColor: '#ffffff',
        lights: true, glow: true, glowColor: 'rgba(250, 204, 21, 0.30)',
    },
    giftAlert: { ...DEFAULT_ALERT },
    starAlert: { ...DEFAULT_ALERT },
    goalAlert: { ...DEFAULT_ALERT },
    openingStyle: {
        title: '', waitingText: '', shakeEnabled: true, shakeMs: 1600, burstEnabled: true, burstMs: 700,
        layout: 'side', messageSize: 0, drawingSize: 46, iconSize: 120, boxSize: 38, titleSize: 24, nameSize: 42,
        showName: true, showAmount: true, showDay: true, showAvatar: true,
    },
    alertSeconds: 7,
    openingSeconds: 10,
    maxVoicesInRow: 10,
    theme: {
        panelBackground: 'rgba(12, 14, 20, 0.86)', panelBorderColor: 'rgba(250, 204, 21, 0.40)', panelBorderWidth: 1,
        panelRadius: 18, panelBlur: 8, panelShadow: true, accent: '#facc15', coverRadius: 12,
    },
    font: 'Inter',
    textColor: '#ffffff',
    secondaryColor: '#d4d4d8',
    textShadow: 'soft',
    enter: { type: 'bounce', direction: 'top', durationMs: 700, easing: 'ease-out' },
    exit: { type: 'fade', direction: 'top', durationMs: 500, easing: 'ease-in' },
    qrCaption: '',
    volume: 60,
    dropSound: true,
    openSound: true,
    starSound: true,
    goalSound: true,
    confetti: true,
};

/** Mezcla lo que llegó (puede venir incompleto o de una versión vieja) con los valores por defecto, bloque por bloque. */
export function mergeOverlay(loaded?: Partial<GiftTreeOverlayAppearance> | null): GiftTreeOverlayAppearance {
    const d = DEFAULT_OVERLAY;
    const l = loaded ?? {};
    const out = {
        ...d, ...l, theme: { ...d.theme, ...(l.theme ?? {}) }, enter: { ...d.enter, ...(l.enter ?? {}) }, exit: { ...d.exit, ...(l.exit ?? {}) },
        sceneStyle: { ...d.sceneStyle, ...(l.sceneStyle ?? {}) },
        giftAlert: { ...d.giftAlert, ...(l.giftAlert ?? {}) },
        starAlert: { ...d.starAlert, ...(l.starAlert ?? {}) },
        goalAlert: { ...d.goalAlert, ...(l.goalAlert ?? {}) },
        openingStyle: { ...d.openingStyle, ...(l.openingStyle ?? {}) },
    };
    for (const id of BLOCKS) out[id] = { ...d[id], ...(l[id] ?? {}) };
    return out;
}

export interface PlacedOverlayGift { id: number; zone: Zone; slot: number | null; ornament: string; size: GiftSize; view: string }

/** La foto del árbol (GiftTreeOverlayService.BuildSnapshotAsync, en camelCase). */
export interface GiftTreeSnapshot {
    found: boolean;
    channel: string;
    display: string;
    language: 'es' | 'en';
    status: string;
    testMode: boolean;
    scene: string;
    tree: string;
    starEnabled: boolean;
    gifts: PlacedOverlayGift[];
    sackCount: number;
    star: { anonymous: boolean; display: string | null; avatar: string | null } | null;
    goals: { paidGifts: number; reached: string[]; next: { threshold: number; decorationKey: string; label: string | null; remaining: number } | null };
    currentDay: number;
    nextUnlockAt: string | null;
    publicUrl: string;
    showQr: boolean;
    showBrand: boolean;
    overlay: GiftTreeOverlayAppearance;
    serverNow: string;
}

interface AlertBase { id: string; test?: boolean }
export interface GiftAlert extends AlertBase { kind: 'gift'; giftId: number; day: number; zone: Zone | null; slot: number | null; ornament: string; size: GiftSize; anonymous: boolean; donor: string | null; avatar: string | null; amount: string }
export interface StarAlert extends AlertBase { kind: 'star'; giftId: number; anonymous: boolean; donor: string | null; avatar: string | null; amount: string }
export interface GoalAlert extends AlertBase { kind: 'goal'; threshold: number; decoration: string; label: string | null }
export interface OpenAlert extends AlertBase {
    kind: 'open'; giftId: number; day: number; zone: Zone | null; ornament: string; size: GiftSize; anonymous: boolean; donor: string | null; avatar: string | null;
    amount: string; message: string | null; drawingUrl: string | null;
    ttsTemplateUrl: string | null; ttsTemplateVolume: number; ttsMessageUrl: string | null; ttsMessageVolume: number; audioTurnId: string | null;
}
export type GiftTreeAlert = GiftAlert | StarAlert | GoalAlert | OpenAlert;

/** Etapa de la apertura que se ve: sacudida, estallido, contenido. */
export type OpenStage = 'waiting' | 'burst' | 'opened';

/** Árbol de ejemplo para la vista previa del panel (con el árbol y la escena elegidos). */
export function demoSnapshot(overlay: GiftTreeOverlayAppearance, opts: {
    scene: string; tree: string; language: 'es' | 'en'; publicUrl: string; showQr: boolean; showBrand: boolean; starEnabled: boolean; display: string;
}): GiftTreeSnapshot {
    const ornaments = ['ball-red', 'ball-gold', 'bell', 'mini-star', 'candy-cane', 'snowflake', 'heart', 'ball-blue', 'pinecone', 'ball-striped'];
    const wraps = ['wrap-red', 'wrap-green', 'wrap-gold', 'wrap-blue', 'wrap-purple'];
    const sizes: GiftSize[] = ['small', 'medium', 'small', 'large', 'small', 'medium', 'giant', 'small', 'medium', 'small'];
    const gifts: PlacedOverlayGift[] = [
        ...ornaments.map((o, i) => ({ id: i + 1, zone: 'tree' as Zone, slot: i * 3 + 1, ornament: o, size: sizes[i], view: 'locked' })),
        ...wraps.map((w, i) => ({ id: 100 + i, zone: 'under' as Zone, slot: i * 3, ornament: w, size: sizes[(i + 3) % sizes.length], view: 'locked' })),
    ];
    return {
        found: true, channel: 'demo', display: opts.display, language: opts.language, status: 'active', testMode: false,
        scene: opts.scene, tree: opts.tree, starEnabled: opts.starEnabled, gifts, sackCount: 3,
        star: opts.starEnabled ? { anonymous: false, display: 'Camila', avatar: null } : null,
        goals: { paidGifts: 18, reached: ['garland', 'stockings'], next: { threshold: 30, decorationKey: 'snowman', label: null, remaining: 12 } },
        currentDay: 12, nextUnlockAt: null, publicUrl: opts.publicUrl, showQr: opts.showQr, showBrand: opts.showBrand,
        overlay, serverNow: new Date().toISOString(),
    };
}

/** Avisos de ejemplo (los mismos que manda la prueba del servidor). */
export function demoAlert(kind: GiftTreeAlert['kind'], language: 'es' | 'en'): GiftTreeAlert {
    const en = language === 'en';
    const donor = en ? 'Test viewer' : 'Espectador de prueba';
    const id = `demo-${kind}`;
    switch (kind) {
        case 'gift': return { kind, id, giftId: 0, day: 24, zone: 'tree', slot: 0, ornament: 'ball-gold', size: 'large', anonymous: false, donor, avatar: null, amount: '10 USD' };
        case 'star': return { kind, id, giftId: 0, anonymous: false, donor, avatar: null, amount: '50 USD' };
        case 'goal': return { kind, id, threshold: 15, decoration: 'stockings', label: null };
        default: return {
            kind: 'open', id, giftId: 0, day: 24, zone: 'under', ornament: 'wrap-red', size: 'giant', anonymous: false, donor, avatar: null, amount: '50 USD',
            message: en ? '**Merry Christmas!** Thanks for every stream this year.' : '**¡Feliz Navidad!** Gracias por cada directo de este año.',
            drawingUrl: null, ttsTemplateUrl: null, ttsTemplateVolume: 80, ttsMessageUrl: null, ttsMessageVolume: 80, audioTurnId: null,
        };
    }
}

export const parseUtc = (value: string): number => Date.parse(/(?:Z|[+-]\d\d:?\d\d)$/i.test(value) ? value : `${value}Z`);

/** Títulos propios: {username} {amount} {day} {threshold} {decoration}. */
export function fillTitle(template: string, vars: { username?: string; amount?: string; day?: number | string; threshold?: number | string; decoration?: string }): string {
    return template.replace(/\{(username|userName|user|amount|day|threshold|decoration)\}/gi, (_, k: string) => {
        const key = k.toLowerCase();
        const v = key === 'amount' ? vars.amount : key === 'day' ? vars.day : key === 'threshold' ? vars.threshold : key === 'decoration' ? vars.decoration : vars.username;
        return v == null ? '' : String(v);
    }).replace(/\s{2,}/g, ' ').trim();
}

/** Cuánto dura cada fase de la apertura antes de mostrar el contenido (0 si está apagada). */
export function openingPhases(o: OpeningStyle): { shake: number; burst: number } {
    return { shake: o.shakeEnabled ? o.shakeMs : 0, burst: o.burstEnabled ? o.burstMs : 0 };
}
