import { useCallback, useEffect, useRef, useState, type PointerEvent as ReactPointerEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Check, Circle, Eraser, Minus, Pencil, Smile, Square, Trash2, Undo2, X } from 'lucide-react';
import { STICKER_KEYS, stickerUrl } from './stickers';

// Árbol de regalos A4d: lienzo de dibujo propio (sin subir archivos). Mano alzada, línea, rectángulo, círculo, goma y stickers;
// 7 colores + selector libre, 3 grosores, deshacer y borrar todo. Lo dibujado se guarda como lista de trazos (para seguir
// editando) y se exporta a 600×400 (WebP, o PNG si el navegador no sabe WebP). El servidor lo vuelve a codificar.

export const DRAW_W = 600;
export const DRAW_H = 400;

type Tool = 'pen' | 'line' | 'rect' | 'circle' | 'eraser' | 'sticker';

type Stroke = { c: string; w: number; pts: number[] };
type Shape = { c: string; w: number; x1: number; y1: number; x2: number; y2: number };
export type DrawOp =
    | ({ k: 'pen' } & Stroke) | ({ k: 'eraser' } & Stroke)
    | ({ k: 'line' } & Shape) | ({ k: 'rect' } & Shape) | ({ k: 'circle' } & Shape)
    | { k: 'sticker'; s: string; x: number; y: number; size: number };

const COLORS = ['#111827', '#d62839', '#f18f01', '#f7c948', '#2f9e6e', '#2b7fa8', '#7b2cbf'];
const WIDTHS = [4, 10, 20];
const STICKER_SIZES = [56, 96, 140];
export const MAX_OPS = 600;

// Imágenes de los stickers, cargadas una vez para todo el sitio.
const stickerImages = new Map<string, HTMLImageElement>();
function loadStickers(): Promise<void> {
    return Promise.all(STICKER_KEYS.map(key => new Promise<void>(resolve => {
        if (stickerImages.get(key)?.complete) return resolve();
        const img = new Image();
        img.onload = () => resolve();
        img.onerror = () => resolve();
        img.src = stickerUrl(key);
        stickerImages.set(key, img);
    }))).then(() => undefined);
}

function drawOp(ctx: CanvasRenderingContext2D, op: DrawOp) {
    if (op.k === 'sticker') {
        const img = stickerImages.get(op.s);
        if (img?.complete) ctx.drawImage(img, op.x - op.size / 2, op.y - op.size / 2, op.size, op.size);
        return;
    }
    ctx.lineCap = 'round';
    ctx.lineJoin = 'round';
    ctx.lineWidth = op.w;
    ctx.strokeStyle = op.k === 'eraser' ? '#ffffff' : op.c;
    ctx.beginPath();
    if (op.k === 'pen' || op.k === 'eraser') {
        const p = op.pts;
        if (p.length < 2) return;
        ctx.moveTo(p[0], p[1]);
        if (p.length === 2) ctx.lineTo(p[0] + 0.1, p[1] + 0.1);
        for (let i = 2; i < p.length; i += 2) ctx.lineTo(p[i], p[i + 1]);
    } else if (op.k === 'line') {
        ctx.moveTo(op.x1, op.y1); ctx.lineTo(op.x2, op.y2);
    } else if (op.k === 'rect') {
        ctx.rect(Math.min(op.x1, op.x2), Math.min(op.y1, op.y2), Math.abs(op.x2 - op.x1), Math.abs(op.y2 - op.y1));
    } else {
        const cx = (op.x1 + op.x2) / 2, cy = (op.y1 + op.y2) / 2;
        ctx.ellipse(cx, cy, Math.abs(op.x2 - op.x1) / 2, Math.abs(op.y2 - op.y1) / 2, 0, 0, Math.PI * 2);
    }
    ctx.stroke();
}

function paint(ctx: CanvasRenderingContext2D, ops: DrawOp[], extra?: DrawOp | null, base?: HTMLImageElement | null) {
    ctx.fillStyle = '#ffffff';
    ctx.fillRect(0, 0, DRAW_W, DRAW_H);
    // Fondo: el dibujo ya guardado de un regalo pagado (A5d), para seguir dibujando encima
    if (base?.complete && base.naturalWidth) ctx.drawImage(base, 0, 0, DRAW_W, DRAW_H);
    for (const op of ops) drawOp(ctx, op);
    if (extra) drawOp(ctx, extra);
}

/** Pinta los trazos en un lienzo aparte y devuelve la imagen (data:URL) que se sube. */
export async function renderDrawing(ops: DrawOp[], base?: HTMLImageElement | null): Promise<string> {
    await loadStickers();
    const canvas = document.createElement('canvas');
    canvas.width = DRAW_W; canvas.height = DRAW_H;
    const ctx = canvas.getContext('2d')!;
    paint(ctx, ops, null, base);
    const webp = canvas.toDataURL('image/webp', 0.85);
    return webp.startsWith('data:image/webp') ? webp : canvas.toDataURL('image/png');
}

interface Props {
    initial: DrawOp[];
    /** El segundo valor dice si el fondo (base) sigue: «Borrar todo» también lo quita. */
    onSave: (ops: DrawOp[], keepBase: boolean) => void;
    onClose: () => void;
    /** Imagen de fondo ya cargada (el dibujo guardado de un regalo pagado). */
    base?: HTMLImageElement | null;
}

export default function DrawingEditor({ initial, onSave, onClose, base }: Props) {
    const { t } = useTranslation('gifttree');
    const canvasRef = useRef<HTMLCanvasElement>(null);
    const [ops, setOps] = useState<DrawOp[]>(initial);
    const [tool, setTool] = useState<Tool>('pen');
    const [color, setColor] = useState(COLORS[0]);
    const [width, setWidth] = useState(1);
    const [sticker, setSticker] = useState(STICKER_KEYS[0]);
    const [ready, setReady] = useState(false);
    const [baseOn, setBaseOn] = useState(!!base);
    const current = useRef<DrawOp | null>(null);
    const drawing = useRef(false);

    useEffect(() => { loadStickers().then(() => setReady(true)); }, []);

    const redraw = useCallback(() => {
        const ctx = canvasRef.current?.getContext('2d');
        if (ctx) paint(ctx, ops, current.current, baseOn ? base : null);
    }, [ops, baseOn, base]);
    useEffect(() => { redraw(); }, [redraw, ready]);

    // Escape cierra sin guardar.
    useEffect(() => {
        const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') { e.stopPropagation(); onClose(); } };
        window.addEventListener('keydown', onKey, true);
        return () => window.removeEventListener('keydown', onKey, true);
    }, [onClose]);

    const point = (e: ReactPointerEvent<HTMLCanvasElement>) => {
        const r = e.currentTarget.getBoundingClientRect();
        const x = Math.round(((e.clientX - r.left) * DRAW_W) / r.width);
        const y = Math.round(((e.clientY - r.top) * DRAW_H) / r.height);
        return [Math.max(0, Math.min(DRAW_W, x)), Math.max(0, Math.min(DRAW_H, y))] as const;
    };

    const full = ops.length >= MAX_OPS;

    const down = (e: ReactPointerEvent<HTMLCanvasElement>) => {
        if (full) return;
        e.preventDefault();
        e.currentTarget.setPointerCapture(e.pointerId);
        const [x, y] = point(e);
        drawing.current = true;
        const w = tool === 'eraser' ? WIDTHS[width] * 2 : WIDTHS[width];
        if (tool === 'pen' || tool === 'eraser') current.current = { k: tool, c: color, w, pts: [x, y] } as DrawOp;
        else if (tool === 'sticker') current.current = { k: 'sticker', s: sticker, x, y, size: STICKER_SIZES[width] };
        else current.current = { k: tool, c: color, w, x1: x, y1: y, x2: x, y2: y } as DrawOp;
        redraw();
    };

    const move = (e: ReactPointerEvent<HTMLCanvasElement>) => {
        const op = current.current;
        if (!drawing.current || !op) return;
        const [x, y] = point(e);
        if (op.k === 'pen' || op.k === 'eraser') {
            const n = op.pts.length;
            if (Math.abs(op.pts[n - 2] - x) + Math.abs(op.pts[n - 1] - y) < 2 || n > 4000) return;
            op.pts.push(x, y);
        } else if (op.k === 'sticker') { op.x = x; op.y = y; }
        else { op.x2 = x; op.y2 = y; }
        redraw();
    };

    const up = () => {
        if (!drawing.current) return;
        drawing.current = false;
        const op = current.current;
        current.current = null;
        if (op) setOps(prev => [...prev, op]);
    };

    const toolBtn = (key: Tool, icon: React.ReactNode, label: string) => (
        <button key={key} type="button" title={label} aria-label={label} aria-pressed={tool === key} onClick={() => setTool(key)}
            className={`w-10 h-10 3xl:w-12 3xl:h-12 5xl:w-16 5xl:h-16 inline-flex items-center justify-center rounded-lg border ${tool === key ? 'border-pub-accent bg-pub-accent/20 text-ds-text' : 'border-pub-border text-ds-soft hover:text-ds-text'}`}>
            {icon}
        </button>
    );
    const ic = 'w-5 h-5 3xl:w-6 3xl:h-6 5xl:w-8 5xl:h-8';

    return (
        <div className="fixed inset-0 z-[110] flex items-stretch sm:items-center justify-center sm:p-4 bg-black/75 backdrop-blur-sm" role="dialog" aria-modal="true" aria-label={t('drawing.title')}>
            <div className="w-full sm:max-w-3xl 3xl:max-w-5xl 4xl:max-w-6xl 5xl:max-w-[100rem] bg-pub-surface sm:rounded-2xl border border-pub-border p-3 sm:p-5 flex flex-col gap-3 overflow-y-auto" onClick={e => e.stopPropagation()}>
                <div className="flex items-center justify-between gap-3">
                    <div>
                        <h2 className="text-lg 3xl:text-xl 5xl:text-3xl font-black text-ds-text">{t('drawing.title')}</h2>
                        <p className="text-xs 3xl:text-sm 5xl:text-lg text-ds-soft">{t('drawing.hint')}</p>
                    </div>
                    <button type="button" onClick={onClose} aria-label={t('public.close')} className="p-1 rounded text-ds-soft hover:text-ds-text"><X className="w-5 h-5" /></button>
                </div>

                <div className="flex flex-wrap items-center gap-2">
                    {toolBtn('pen', <Pencil className={ic} />, t('drawing.tools.pen'))}
                    {toolBtn('line', <Minus className={ic} />, t('drawing.tools.line'))}
                    {toolBtn('rect', <Square className={ic} />, t('drawing.tools.rect'))}
                    {toolBtn('circle', <Circle className={ic} />, t('drawing.tools.circle'))}
                    {toolBtn('eraser', <Eraser className={ic} />, t('drawing.tools.eraser'))}
                    {toolBtn('sticker', <Smile className={ic} />, t('drawing.tools.sticker'))}
                    <span className="mx-1 h-8 w-px bg-pub-border" aria-hidden />
                    <div className="flex items-center gap-1" role="group" aria-label={t('drawing.width')}>
                        {WIDTHS.map((w, i) => (
                            <button key={w} type="button" aria-label={t(`drawing.widths.${i}`)} aria-pressed={width === i} onClick={() => setWidth(i)}
                                className={`w-10 h-10 3xl:w-12 3xl:h-12 5xl:w-16 5xl:h-16 inline-flex items-center justify-center rounded-lg border ${width === i ? 'border-pub-accent bg-pub-accent/20' : 'border-pub-border'}`}>
                                <span className="rounded-full bg-ds-text" style={{ width: 4 + i * 5, height: 4 + i * 5 }} />
                            </button>
                        ))}
                    </div>
                </div>

                {tool === 'sticker' ? (
                    <div className="flex flex-wrap gap-1.5" role="group" aria-label={t('drawing.stickers')}>
                        {STICKER_KEYS.map(key => (
                            <button key={key} type="button" aria-label={t(`drawing.stickerNames.${key}`)} aria-pressed={sticker === key} onClick={() => setSticker(key)}
                                className={`w-11 h-11 3xl:w-14 3xl:h-14 5xl:w-20 5xl:h-20 p-1 rounded-lg border bg-white ${sticker === key ? 'border-pub-accent ring-2 ring-pub-accent' : 'border-pub-border'}`}>
                                <img src={stickerUrl(key)} alt="" className="w-full h-full" draggable={false} />
                            </button>
                        ))}
                    </div>
                ) : tool !== 'eraser' && (
                    <div className="flex flex-wrap items-center gap-1.5" role="group" aria-label={t('drawing.color')}>
                        {COLORS.map(c => (
                            <button key={c} type="button" aria-label={c} aria-pressed={color === c} onClick={() => setColor(c)}
                                className={`w-9 h-9 3xl:w-11 3xl:h-11 5xl:w-14 5xl:h-14 rounded-full border-2 ${color === c ? 'border-white ring-2 ring-pub-accent' : 'border-pub-border'}`} style={{ background: c }} />
                        ))}
                        <label className="inline-flex items-center gap-2 ml-1 text-xs text-ds-soft cursor-pointer">
                            <input type="color" value={color} onChange={e => setColor(e.target.value)} className="w-9 h-9 rounded cursor-pointer bg-transparent" aria-label={t('drawing.customColor')} />
                            {t('drawing.customColor')}
                        </label>
                    </div>
                )}

                <canvas ref={canvasRef} width={DRAW_W} height={DRAW_H}
                    className={`mx-auto h-auto rounded-lg border border-pub-border bg-white touch-none select-none ${full ? 'cursor-not-allowed' : 'cursor-crosshair'}`}
                    style={{ aspectRatio: `${DRAW_W} / ${DRAW_H}`, width: 'min(100%, calc((100dvh - 19rem) * 1.5))' }}
                    onPointerDown={down} onPointerMove={move} onPointerUp={up} onPointerCancel={up} />
                {full && <p className="text-xs text-ds-warn">{t('drawing.full')}</p>}

                <div className="flex flex-wrap items-center gap-2">
                    <button type="button" disabled={!ops.length} onClick={() => setOps(o => o.slice(0, -1))}
                        className="inline-flex items-center gap-1.5 px-3 py-2 rounded-lg border border-pub-border text-sm 5xl:text-xl 5xl:px-5 5xl:py-3 text-ds-text disabled:opacity-40"><Undo2 className="w-4 h-4" />{t('drawing.undo')}</button>
                    <button type="button" disabled={!ops.length && !baseOn} onClick={() => { setOps([]); setBaseOn(false); }}
                        className="inline-flex items-center gap-1.5 px-3 py-2 rounded-lg border border-pub-border text-sm 5xl:text-xl 5xl:px-5 5xl:py-3 text-ds-text hover:border-ds-danger/60 disabled:opacity-40"><Trash2 className="w-4 h-4" />{t('drawing.clear')}</button>
                    <div className="ml-auto flex gap-2">
                        <button type="button" onClick={onClose} className="px-3 py-2 rounded-lg border border-pub-border text-sm 5xl:text-xl 5xl:px-5 5xl:py-3 text-ds-soft hover:text-ds-text">{t('drawing.cancel')}</button>
                        <button type="button" onClick={() => onSave(ops, baseOn)}
                            className="inline-flex items-center gap-1.5 px-4 py-2 rounded-lg bg-pub-accent text-white text-sm 5xl:text-xl 5xl:px-6 5xl:py-3 font-bold"><Check className="w-4 h-4" />{t('drawing.save')}</button>
                    </div>
                </div>
            </div>
        </div>
    );
}
