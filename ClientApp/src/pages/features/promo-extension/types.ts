import type { PromoDesign, TextElement } from '../../../components/promo-overlay/types';
import type { ZonePlacement } from '../../../components/promo-overlay/PromoPreview';

export interface Piece {
    id: number; kind: string; titleEs: string; titleEn: string; bodyEs: string; bodyEn: string; zone: string; platforms: string;
    durationSeconds: number; priority: number; weight: number; startsAt: string | null; endsAt: string | null; templateId: number | null;
    linkUrl: string | null; showQr: boolean; imageUrl: string | null; icon: string | null; isPinned?: boolean;
    /** 'tercero' = publicidad de un anunciante (el canal solo la recibe si la aceptó). */
    origin?: string; advertiserName?: string | null;
}
export interface Template { id: number; zone: string; nameEs?: string; nameEn?: string; design: PromoDesign }
/** Nombre de la plantilla para listas; si el servidor no lo trae, «Plantilla N». */
export const templateLabel = (t: Template, lang: string, fallback: string) => (lang === 'en' ? t.nameEn : t.nameEs) || fallback;
/** ¿La plantilla tiene un hueco de imagen de la pieza? Sin él, la imagen de una tarjeta propia no se ve. */
export const hasPieceImage = (t: Template | undefined) => !!t && (t.design.elements ?? []).some(e => e.kind === 'image' && e.source === 'piece');
export interface Zone extends ZonePlacement { key: string; nameEs: string; nameEn: string }
export interface Limits {
    minGapSeconds: number; hourlyCapSeconds: number;
    minDurationSeconds: number; maxDurationSeconds: number; minScalePercent: number; maxScalePercent: number; maxZoneMargin: number; botPerOwn: number; ownMinIntervalMinutes: number; oneAtATime: boolean; freeMinIntervalMinutes: number; freeMinDurationSeconds: number;
    /** Topes del editor de plantillas propias (F11a). */
    ownTplMaxWidth: number; ownTplMaxHeight: number; ownTplMaxElements: number; ownTplMaxKb: number;
    /** Candado del plan gratis para la pieza obligatoria con plantilla propia (F11b). */
    freeLockCanvasPercent: number; freeLockTitlePx: number; freeLockQrPx: number; freeLockLinkPx: number;
}
/** Tarjeta propia del streamer (solo texto). */
export interface OwnCard {
    id: number; title: string; body: string; icon: string | null; linkUrl: string | null; showQr: boolean; zone: string; templateId: number | null;
    /** Plantilla propia (F11a); si sirve (de la zona, no oculta), manda sobre templateId. */
    ownTemplateId: number | null;
    durationSeconds: number; intervalMinutes: number; isEnabled: boolean; hiddenByAdmin: boolean; imageUrl: string | null;
}
/** Lo que el streamer cambió de una pieza; null = usa el valor del dueño. */
export interface PieceOv { durationSeconds: number | null; templateId: number | null; scalePercent: number | null; /** Plantilla propia (F11b). */ ownTemplateId?: number | null }
/** Dónde puso el streamer una zona; si no hay entrada, usa la del dueño. */
export interface ZoneOv { anchor: ZonePlacement['anchor']; marginX: number; marginY: number }

export const emptyPieceOv: PieceOv = { durationSeconds: null, templateId: null, scalePercent: null, ownTemplateId: null };
export const isEmptyPieceOv = (o: PieceOv | undefined) => !o || (o.durationSeconds == null && o.templateId == null && o.scalePercent == null && o.ownTemplateId == null);

export interface PieceChange { piece: Piece; ov: PieceOv | undefined; set: (patch: Partial<PieceOv>) => void; reset: () => void }

/** Pieza fija en el plan gratis: el streamer no la puede apagar ni dejar por debajo de la duración y el tamaño del dueño (en los planes de pago, sí). */
export const isPinnedLocked = (p: Piece, freeLocked: boolean) => !!p.isPinned && freeLocked;

/** Mínimo del plan gratis: la pieza fija sale cada `intervalMinutes` durante `durationSeconds` (solo si `active`). */
export interface FreeMinimum { active: boolean; intervalMinutes: number; durationSeconds: number }

export const pieceTitle = (p: Piece, lang: string) => (lang === 'en' && p.titleEn) || p.titleEs || p.bodyEs;

/** {{commands}} del canal (F10): modo, elegidos (nombres en minúsculas, sin «!»), opciones y el texto que sale ahora. */
export interface CommandOption { name: string; category: string; forEveryone: boolean; excluded: boolean; hidden: boolean }
export interface CommandsInfo { mode: 'auto' | 'pick'; pick: string[]; maxPick: number; options: CommandOption[]; text: string; autoText: string }

/** Variables propias del streamer (F10): nombre → valor y cuántas permite su plan. */
export interface VariablesInfo { values: Record<string, string>; max: number }

const SYSTEM_VARS = ['title', 'body', 'channel', 'commands', 'link'];
const VAR_RX = /\{\{\s*([A-Za-z_][A-Za-z0-9_]*)\s*\}\}/g;

/** Nombres de variables propias (no del sistema) usadas en estos textos. */
export const usedVariables = (texts: (string | null | undefined)[]) =>
    new Set(texts.flatMap(x => [...(x ?? '').matchAll(VAR_RX)].map(m => m[1].toLowerCase())).filter(n => !SYSTEM_VARS.includes(n)));

/** Igual que el servidor (PromoVariables.Apply): reemplaza las propias, deja las del sistema y borra las que no existen. */
export const applyCustomVars = (text: string, vars: Record<string, string>) =>
    text.replace(VAR_RX, (all, k: string) => { const key = k.toLowerCase(); return SYSTEM_VARS.includes(key) ? all : vars[key] ?? ''; });

/** Plantilla propia del streamer (F11a): diseño hecho con el editor del dueño, atado a una zona, solo para su canal. */
export interface OwnTemplate { id: number; name: string; zone: string; design: PromoDesign; sourceTemplateId: number | null; hiddenByAdmin: boolean; updatedAt: string }

/** Imágenes de su galería que usan sus plantillas: "media:<id>" → { url, name }. */
export type MediaImages = Record<string, { url: string; name: string }>;

/** La plantilla propia que dibuja una promo, si sirve (de su zona y no oculta por el dueño); si no, la del bot. */
export const ownTemplateFor = (c: Pick<OwnCard, 'ownTemplateId' | 'zone'>, own: OwnTemplate[]) =>
    own.find(x => x.id === c.ownTemplateId && x.zone === c.zone && !x.hiddenByAdmin);

/** Igual que el servidor (PromoOwnTemplates.ApplyCustomVariables): las variables propias ya reemplazadas en los textos fijos del diseño. */
export const designWithVars = (d: PromoDesign, vars: Record<string, string>): PromoDesign => ({
    ...d, elements: d.elements.map(e => (e.kind === 'text' ? { ...e, template: applyCustomVars((e as TextElement).template, vars) } : e)),
});

/** Referencias "media:<id>" que usa un diseño. */
export const mediaRefs = (d: PromoDesign) => d.elements.flatMap(e => (e.kind === 'image' && e.source === 'library' && e.ref.startsWith('media:') ? [e.ref] : []));

/** Opacidad mínima que exige el candado (fija, igual que PromoOwnTemplates.FreeLockMinOpacity). */
export const FREE_LOCK_MIN_OPACITY = 70;

/**
 * Igual que el servidor (PromoOwnTemplates.FreeLock): qué le falta a una plantilla propia para usarse en la pieza obligatoria del plan gratis.
 * Códigos: freeLockCanvas (lienzo menor que el % de la del bot), freeLockTitle (sin título visible), freeLockLink (sin QR ni enlace visibles).
 */
export function freeLockErrors(d: PromoDesign, bot: { width: number; height: number }, l: Limits): string[] {
    const e: string[] = [];
    const { width: cw, height: ch } = d.canvas;
    if (cw * 100 < bot.width * l.freeLockCanvasPercent - 0.5 || ch * 100 < bot.height * l.freeLockCanvasPercent - 0.5) e.push('freeLockCanvas');
    const visible = (el: PromoDesign['elements'][number]) => el.enabled && el.opacity >= FREE_LOCK_MIN_OPACITY && el.loop?.type !== 'blink'
        && el.x >= 0 && el.y >= 0 && el.width > 0 && el.height > 0 && el.x + el.width <= cw + 0.5 && el.y + el.height <= ch + 0.5;
    const has = (text: string, v: string) => [...text.matchAll(VAR_RX)].some(m => m[1].toLowerCase() === v);
    let title = false, link = false;
    for (const el of d.elements) {
        if (!visible(el)) continue;
        if (el.kind === 'qr' && el.width >= l.freeLockQrPx && el.height >= l.freeLockQrPx) link = true;
        if (el.kind !== 'text') continue;
        const t = el as TextElement;
        if (has(t.template, 'title') && t.fontSize >= l.freeLockTitlePx) title = true;
        if (has(t.template, 'link') && t.fontSize >= l.freeLockLinkPx) link = true;
    }
    if (!title) e.push('freeLockTitle');
    if (!link) e.push('freeLockLink');
    return e;
}
