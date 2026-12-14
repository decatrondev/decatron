// Escena completa del árbol (A2): fondo, decoraciones del salón, árbol, adornos en sus lugares,
// cajas bajo el árbol, pila del salón, saco y estrella. Ocupa el ancho que le den, en 16:9.
// La usan la vista previa del panel, la página pública (A4) y el overlay (A6).
import type { ReactNode } from 'react';
import { layout, sceneLayout, sceneUrl, treeLayout, treeUrl, SIZE_SCALE, phase, type GiftSize, type SceneLayout, type Zone } from './art';
import Ornament from './Ornament';
import GiftBox from './GiftBox';
import TreeStar from './TreeStar';
import Decoration, { decorPlace } from './Decoration';
import './giftTree.css';

export interface PlacedGift {
    id: string | number;
    zone: Zone;
    /** Lugar dentro de la zona (árbol 0..39, bajo el árbol 0..15). En salón y saco, el orden. */
    slot: number;
    kind: string;
    size: GiftSize;
    title?: string;
    /** Regalo recién llegado: entra cayendo. */
    fresh?: boolean;
    dimmed?: boolean;
}

interface Props {
    scene: string;
    tree: string;
    gifts?: PlacedGift[];
    star?: { enabled: boolean; avatarUrl?: string | null; holder?: string | null };
    decorations?: string[];
    /** Cuántos regalos hay en el saco (se muestra el contador). */
    sackCount?: number;
    /** Muestra los lugares libres (elegir lugar en el modal, vista previa del panel). */
    showSlots?: boolean;
    selectedSlot?: { zone: Zone; slot: number } | null;
    onSlotClick?: (zone: Zone, slot: number) => void;
    onGiftClick?: (g: PlacedGift) => void;
    still?: boolean;
    /** Sin el dibujo del salón: solo el árbol, los regalos y las decoraciones (overlay sobre el directo). */
    hideBackground?: boolean;
    /** Ubicación propia del árbol (escena de nieve del overlay, que toma la forma del bloque). */
    sceneOverride?: SceneLayout;
    /** Capas detrás del árbol (suelo nevado, brillo, luces de la escena de nieve). */
    backdrop?: ReactNode;
    className?: string;
    children?: ReactNode;
    /** Regalo resaltado con un aro (imagen «Mi regalo» para compartir). */
    highlightId?: string | number | null;
    labels?: { star?: string; sack?: string; freeSlot?: (n: number) => string };
}

/** Ancho base de un adorno y de una caja, como fracción del ancho del lienzo del árbol. */
const ORN_W = 0.085;
const BOX_W = 0.15;

/** Lugares del salón: una pila a la izquierda del árbol, sobre el suelo. Fracciones de la escena. */
function roomPlace(i: number, treeX: number, floor: number): [number, number] {
    const perRow = 7;
    const row = Math.floor(i / perRow) % 4;
    const col = i % perRow;
    const x = treeX - 0.2 - col * 0.06 + (row % 2) * 0.03;
    return [Math.max(0.04, x), Math.min(0.985, floor + 0.035 + row * 0.028)];
}

export default function TreeScene({
    scene, tree, gifts = [], star, decorations = [], sackCount = 0, showSlots, selectedSlot,
    onSlotClick, onGiftClick, still, hideBackground, sceneOverride, backdrop, className, children, labels, highlightId,
}: Props) {
    const s = sceneOverride ?? sceneLayout(scene);
    const t = treeLayout(tree);
    const { wC, hC, left, top } = treeCanvas(s, t);
    const toScene = ([x, y]: [number, number]): [number, number] => [left + x * wC, top + y * hC];
    const pct = (v: number) => `${(v * 100).toFixed(3)}%`;

    const taken = new Set(gifts.filter(g => g.zone === 'tree' || g.zone === 'under').map(g => `${g.zone}:${g.slot}`));
    const clickable = (g: PlacedGift) => onGiftClick ? { onClick: () => onGiftClick(g), role: 'button', tabIndex: 0, style: { cursor: 'pointer' } } : {};

    const ring = (g: PlacedGift, round: boolean) => highlightId != null && g.id === highlightId
        ? (
            <svg aria-hidden viewBox="0 0 100 100" className="absolute pointer-events-none" overflow="visible" style={{ left: '-28%', top: '-28%', width: '156%', height: '156%' }}>
                {round
                    ? <><circle cx="50" cy="50" r="46" fill="rgba(255,215,106,.22)" stroke="#ffd76a" strokeWidth="8" /><circle cx="50" cy="50" r="53" fill="none" stroke="#fff3c4" strokeWidth="2.5" opacity=".9" /></>
                    : <><rect x="4" y="4" width="92" height="92" rx="20" fill="rgba(255,215,106,.22)" stroke="#ffd76a" strokeWidth="7" /><rect x="-3" y="-3" width="106" height="106" rx="26" fill="none" stroke="#fff3c4" strokeWidth="2.5" opacity=".9" /></>}
            </svg>
        )
        : null;
    const lift = (g: PlacedGift) => highlightId != null && g.id === highlightId ? 95 : 0;

    const giftNode = (g: PlacedGift) => {
        const sc = SIZE_SCALE[g.size];
        if (g.zone === 'tree') {
            const p = t.slots[g.slot]; if (!p) return null;
            const [x, y] = toScene(p);
            const w = ORN_W * wC * sc;
            return (
                <div key={g.id} className={`absolute ${g.fresh ? 'gt-drop' : ''}`} title={g.title} {...clickable(g)}
                    style={{ left: pct(x - w / 2), top: pct(y - (w * s.aspect) * 0.7), width: pct(w), opacity: g.dimmed ? 0.45 : 1, zIndex: 20 + (g.size === 'giant' ? 5 : 0) + lift(g) }}>
                    {ring(g, true)}
                    <Ornament kind={g.kind} size={g.size} delay={phase(g.slot)} still={still} className="w-full h-auto block" />
                </div>
            );
        }
        let x: number, y: number;
        if (g.zone === 'under') {
            const p = t.under[g.slot]; if (!p) return null;
            [x, y] = toScene(p);
        } else if (g.zone === 'room') {
            [x, y] = roomPlace(g.slot, s.x, s.floor);
        } else return null; // el saco se dibuja aparte, con contador
        const w = BOX_W * wC * sc;
        return (
            <div key={g.id} className="absolute" title={g.title} {...clickable(g)}
                style={{ left: pct(x - w / 2), top: pct(y - (w * s.aspect) * 0.95), width: pct(w), opacity: g.dimmed ? 0.45 : 1, zIndex: 30 + Math.round(y * 20) + lift(g) }}>
                {ring(g, false)}
                <GiftBox wrap={g.kind} size={g.size} delay={phase(g.slot)} still={still} drop={g.fresh} className="w-full h-auto block" />
            </div>
        );
    };

    const [sx, sy] = toScene(t.star);
    const starW = 0.2 * wC;
    const sackW = 0.16 * wC;
    const [ux, uy] = toScene([t.box[2], t.box[3]]);

    return (
        <div className={`relative w-full overflow-hidden select-none ${className ?? ''}`} style={{ aspectRatio: `${s.aspect}` }}>
            {!hideBackground && <img src={sceneUrl(scene)} alt="" className="absolute inset-0 w-full h-full object-cover" draggable={false} />}
            {backdrop}
            {decorations.filter(d => d !== 'snow').map(d => {
                const p = decorPlace(scene, d); if (!p) return null;
                return (
                    <div key={d} className="absolute" style={{ left: pct(p.x - p.w / 2), bottom: pct(1 - p.y), width: pct(p.w), zIndex: 10 }}>
                        <Decoration kind={d} still={still} className="w-full h-auto block" />
                    </div>
                );
            })}
            <img src={treeUrl(tree)} alt="" draggable={false} className="absolute" style={{ left: pct(left), top: pct(top), width: pct(wC), zIndex: 15 }} />
            {star?.enabled && (
                <div className="absolute" title={star.holder ?? labels?.star}
                    style={{ left: pct(sx - starW / 2), top: pct(sy - (starW * s.aspect) / 2), width: pct(starW), zIndex: 60 }}>
                    <TreeStar avatarUrl={star.avatarUrl} lit={!!star.holder} still={still} className="w-full h-auto block" />
                </div>
            )}
            {gifts.map(giftNode)}
            {showSlots && (
                <>
                    {t.slots.map((p, i) => taken.has(`tree:${i}`) ? null : (
                        <SlotDot key={`t${i}`} pos={toScene(p)} size={ORN_W * wC * 0.7} aspect={s.aspect} selected={selectedSlot?.zone === 'tree' && selectedSlot.slot === i}
                            onClick={onSlotClick ? () => onSlotClick('tree', i) : undefined} label={labels?.freeSlot?.(i + 1)} />
                    ))}
                    {t.under.map((p, i) => taken.has(`under:${i}`) ? null : (
                        <SlotDot key={`u${i}`} pos={toScene(p)} size={BOX_W * wC * 0.6} aspect={s.aspect} square selected={selectedSlot?.zone === 'under' && selectedSlot.slot === i}
                            onClick={onSlotClick ? () => onSlotClick('under', i) : undefined} label={labels?.freeSlot?.(i + 1)} />
                    ))}
                </>
            )}
            {sackCount > 0 && (
                <div className="absolute" title={labels?.sack} style={{ left: pct(ux + 0.01), top: pct(uy - sackW * s.aspect * 0.95), width: pct(sackW), zIndex: 70 }}>
                    <Sack count={sackCount} still={still} />
                </div>
            )}
            {decorations.includes('snow') && (
                <div className="absolute inset-0 pointer-events-none" style={{ zIndex: 80 }}>
                    <Decoration kind="snow" still={still} className="w-full h-full block" />
                </div>
            )}
            {children}
        </div>
    );
}

/** ¿La decoración entra entera en el recorte? (en «solo el árbol» no se muestran a medias las de pared o las de lejos). */
export function decorFits(scene: string, kind: string, r: { x0: number; y0: number; x1: number; y1: number }): boolean {
    if (kind === 'snow') return true;
    const p = decorPlace(scene, kind);
    if (!p) return false;
    return p.x - p.w / 2 >= r.x0 && p.x + p.w / 2 <= r.x1 && p.y <= r.y1 + 0.02 && p.y >= r.y0 + (r.y1 - r.y0) * 0.5;
}

/** Lienzo del árbol en fracciones de la escena. */
function treeCanvas(s: SceneLayout, t: ReturnType<typeof treeLayout>) {
    const hC = s.height / (t.box[3] - t.box[1]);
    const wC = (hC * layout.treeAspect) / s.aspect;
    return { hC, wC, left: s.x - wC / 2, top: s.floor - t.box[3] * hC };
}

/**
 * Lo que ocupa el árbol dentro de la escena (fracciones 0..1): de la punta de la estrella al suelo y de lado a lado,
 * con las cajas de abajo, el saco y la pila del salón si se muestran. El overlay lo usa para recortar «solo el árbol».
 */
export function treeBounds(scene: string, tree: string, opts: { under: boolean; sack: boolean; room: number }): { x0: number; y0: number; x1: number; y1: number; aspect: number } {
    const s = sceneLayout(scene);
    const t = treeLayout(tree);
    const { wC, hC, left, top } = treeCanvas(s, t);
    let x0 = left + t.box[0] * wC, x1 = left + t.box[2] * wC;
    const starW = 0.2 * wC;
    const y0 = top + t.star[1] * hC - (starW * s.aspect) / 2 - 0.01;
    let y1 = s.floor + 0.04;
    if (opts.under) {
        const pad = BOX_W * wC * 1.05;
        for (const [ux, uy] of t.under) {
            x0 = Math.min(x0, left + ux * wC - pad); x1 = Math.max(x1, left + ux * wC + pad); y1 = Math.max(y1, top + uy * hC + 0.04);
        }
    }
    if (opts.sack) x1 = Math.max(x1, left + t.box[2] * wC + 0.01 + 0.16 * wC);
    if (opts.room > 0) {
        for (let i = 0; i < Math.min(opts.room, 28); i++) { const [rx, ry] = roomPlace(i, s.x, s.floor); x0 = Math.min(x0, rx - BOX_W * wC); y1 = Math.max(y1, ry + 0.01); }
    }
    const m = 0.015;
    return { x0: Math.max(0, x0 - m), y0: Math.max(0, y0 - m), x1: Math.min(1, x1 + m), y1: Math.min(1, y1), aspect: s.aspect };
}

function SlotDot({ pos: [x, y], size, aspect, square, selected, onClick, label }: {
    pos: [number, number]; size: number; aspect: number; square?: boolean; selected?: boolean; onClick?: () => void; label?: string;
}) {
    const h = size * aspect;
    return (
        <button type="button" onClick={onClick} disabled={!onClick} aria-label={label} title={label}
            className={`absolute border-2 border-dashed transition-transform ${square ? 'rounded-md' : 'rounded-full'} ${selected ? 'border-white bg-white/60 scale-125' : 'border-white/80 bg-white/15 hover:bg-white/40 hover:scale-110'} ${onClick ? 'cursor-pointer' : 'cursor-default'}`}
            style={{ left: `${(x - size / 2) * 100}%`, top: `${(y - (square ? h : h / 2)) * 100}%`, width: `${size * 100}%`, height: `${h * 100}%`, zIndex: 90 }} />
    );
}

/** Saco con contador de los regalos que no cupieron (decisión 39). */
function Sack({ count, still }: { count: number; still?: boolean }) {
    return (
        <svg viewBox="0 0 80 84" className="w-full h-auto block" overflow="visible">
            <ellipse cx="40" cy="82" rx="32" ry="3" fill="#000" opacity=".3" />
            <g className={still ? undefined : 'gt-bob'}>
                <path d="M22 22 C4 40 2 78 20 80 H60 C78 78 76 40 58 22z" fill="#b5373f" />
                <path d="M22 22 C10 40 10 74 24 79" stroke="#fff" strokeWidth="2" fill="none" opacity=".2" />
                <path d="M24 22 q16 8 32 0 l-4 -8 q-12 5 -24 0z" fill="#8c2630" />
                <path d="M28 14 q-6 -12 6 -12 h12 q12 0 6 12" fill="#c99a63" />
                <path d="M22 24 q18 6 36 0" stroke="#f0c75a" strokeWidth="3" fill="none" />
                <circle cx="40" cy="52" r="17" fill="#fff" />
                <text x="40" y="58.5" textAnchor="middle" fontSize={count > 99 ? 13 : 17} fontWeight="800" fill="#8c2630" fontFamily="system-ui, sans-serif">{count > 999 ? '999+' : count}</text>
            </g>
        </svg>
    );
}
