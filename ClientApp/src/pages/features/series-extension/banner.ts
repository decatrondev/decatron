import type { BannerDesign, BannerLayer } from './types';

// El banner se dibuja con esta única función: lo que se ve en el editor es exactamente la imagen que se guarda.

export const BANNER = { width: 1920, height: 480 };
/** En ventanas bajas el launcher recorta un poco arriba y abajo: lo que quede dentro de esta franja se ve siempre. */
export const SAFE = { top: 72, bottom: 408 };
export const MAX_LAYERS = 12;
export const BANNER_FONTS = [
    'Inter', 'Montserrat', 'Poppins', 'Oswald', 'Bebas Neue', 'Anton', 'Bangers', 'Press Start 2P', 'Orbitron', 'Russo One', 'Fredoka', 'Permanent Marker',
];
/** Solo tienen un grosor: pedirles negrita haría que el navegador la invente. */
const SINGLE = ['Bebas Neue', 'Anton', 'Bangers', 'Press Start 2P', 'Russo One', 'Permanent Marker'];
export const weightOf = (font: string, bold: boolean) => (SINGLE.includes(font) || !bold ? 400 : 700);
const fontOf = (l: BannerLayer, size: number) => `${weightOf(l.font, l.bold)} ${size}px "${l.font}", sans-serif`;

const images = new Map<string, Promise<HTMLImageElement | null>>();
export function loadImage(url: string) {
    let p = images.get(url);
    if (!p) {
        p = new Promise(done => {
            const img = new Image();
            img.onload = () => done(img);
            img.onerror = () => { images.delete(url); done(null); };
            img.src = url;
        });
        images.set(url, p);
    }
    return p;
}

let fontCss: Promise<unknown> | null = null;
/** Hoja con las letras del editor; si no carga, se dibuja con la letra del sistema. */
export function loadFontCss() {
    return (fontCss ??= new Promise(done => {
        const link = document.createElement('link');
        link.rel = 'stylesheet';
        link.href = `https://fonts.googleapis.com/css2?${BANNER_FONTS.map(f => `family=${f.replace(/ /g, '+')}${SINGLE.includes(f) ? '' : ':wght@400;700'}`).join('&')}&display=swap`;
        link.onload = done;
        link.onerror = done;
        document.head.appendChild(link);
    }));
}

const within = <T,>(work: Promise<T>, ms: number) => Promise.race([work, new Promise<null>(done => setTimeout(() => done(null), ms))]);

function lines(ctx: CanvasRenderingContext2D, text: string, width: number) {
    const out: string[] = [];
    for (const part of text.split('\n')) {
        let line = '';
        for (const word of part.split(' ')) {
            const next = line ? `${line} ${word}` : word;
            if (line && ctx.measureText(next).width > width) { out.push(line); line = word; } else line = next;
        }
        out.push(line);
    }
    return out;
}

/** Tamaño de letra pedido o el mayor que entra en su caja, y sus líneas. */
function fit(ctx: CanvasRenderingContext2D, l: BannerLayer) {
    for (let size = l.size; ; size = Math.max(12, Math.floor(size * 0.94))) {
        ctx.font = fontOf(l, size);
        const rows = lines(ctx, l.text, l.width);
        if (size <= 12 || (rows.length * size * 1.15 <= l.height && rows.every(r => ctx.measureText(r).width <= l.width))) return { size, rows };
    }
}

/** Carga lo que hace falta y dibuja. `missing` = alguna imagen no se pudo leer: así no se guarda un banner incompleto. */
export async function drawBanner(canvas: HTMLCanvasElement, d: BannerDesign, alive: () => boolean = () => true): Promise<{ missing: boolean }> {
    const layers = d.layers.filter(l => l.enabled);
    const texts = layers.filter(l => l.kind === 'text' && l.text.trim());
    if (texts.length) {
        await within(loadFontCss(), 4000);
        await within(Promise.all(texts.map(l => document.fonts.load(fontOf(l, 40), l.text).catch(() => null))), 4000);
    }
    const urls = [d.background.kind === 'image' ? d.background.image : null, ...layers.map(l => (l.kind === 'image' ? l.image : null))].filter((u): u is string => !!u);
    const loaded = new Map(await Promise.all(urls.map(async u => [u, await loadImage(u)] as const)));
    const missing = urls.some(u => !loaded.get(u));
    if (!alive()) return { missing };

    const { width: W, height: H } = BANNER, b = d.background;
    canvas.width = W;
    canvas.height = H;
    const ctx = canvas.getContext('2d')!;
    ctx.imageSmoothingQuality = 'high';
    if (b.kind === 'color') ctx.fillStyle = b.color;
    else {
        const g = ctx.createLinearGradient(0, 0, W, H);
        g.addColorStop(0, b.color);
        g.addColorStop(1, b.color2);
        ctx.fillStyle = g;
    }
    ctx.fillRect(0, 0, W, H);
    const back = b.kind === 'image' && b.image ? loaded.get(b.image) : null;
    if (back) {
        const k = Math.max(W / back.naturalWidth, H / back.naturalHeight), w = back.naturalWidth * k, h = back.naturalHeight * k;
        ctx.drawImage(back, (W - w) * b.focusX / 100, (H - h) * b.focusY / 100, w, h);
    }
    if (b.shade > 0) { ctx.fillStyle = `rgba(0,0,0,${b.shade / 100})`; ctx.fillRect(0, 0, W, H); }

    for (const l of layers) {
        ctx.save();
        if (l.shadow) { ctx.shadowColor = 'rgba(0,0,0,.55)'; ctx.shadowBlur = 18; ctx.shadowOffsetY = 5; }
        const img = l.kind === 'image' && l.image ? loaded.get(l.image) : null;
        if (img) {
            const k = Math.min(l.width / img.naturalWidth, l.height / img.naturalHeight), w = img.naturalWidth * k, h = img.naturalHeight * k;
            ctx.drawImage(img, l.x + (l.width - w) / 2, l.y + (l.height - h) / 2, w, h);
        } else if (l.kind === 'text' && l.text.trim()) {
            const { size, rows } = fit(ctx, l), step = size * 1.15;
            ctx.fillStyle = l.color;
            ctx.textAlign = l.align;
            ctx.textBaseline = 'middle';
            const x = l.align === 'left' ? l.x : l.align === 'right' ? l.x + l.width : l.x + l.width / 2;
            rows.forEach((r, i) => ctx.fillText(r, x, l.y + l.height / 2 + (i - (rows.length - 1) / 2) * step));
        }
        ctx.restore();
    }
    return { missing };
}

/** La imagen que se guarda, o null si no se pudo dibujar completa. */
export async function renderBanner(d: BannerDesign): Promise<Blob | null> {
    const canvas = document.createElement('canvas');
    const { missing } = await drawBanner(canvas, d);
    // JPG de alta calidad: el banner no tiene transparencia y un PNG con foto pasaría del máximo de subida
    return missing ? null : new Promise(done => canvas.toBlob(done, 'image/jpeg', 0.95));
}

const newId = () => Math.random().toString(36).slice(2, 10) || 'capa';
export const textLayer = (text: string, o: Partial<BannerLayer> = {}): BannerLayer => ({
    id: newId(), kind: 'text', enabled: true, x: 360, y: 150, width: 1200, height: 180, text, font: 'Montserrat', size: 130, color: '#ffffff', align: 'center', bold: true, shadow: true, image: null, ...o,
});
/** La caja toma la forma de la imagen, dentro de la zona segura. */
export const imageLayer = (image: string, w: number, h: number): BannerLayer => {
    const k = Math.min(420 / w, 300 / h);
    const width = Math.max(8, Math.round(w * k)), height = Math.max(8, Math.round(h * k));
    return textLayer('', { kind: 'image', image, width, height, x: Math.round((BANNER.width - width) / 2), y: Math.round((BANNER.height - height) / 2) });
};

export const TEMPLATES = ['center', 'left', 'pixel', 'photo'] as const;
export type TemplateId = (typeof TEMPLATES)[number];

/** Plantillas de inicio. Se conservan la imagen de fondo y las imágenes que ya se subieron. */
export function template(id: TemplateId, name: string, channel: string, current: BannerDesign | null): BannerDesign {
    const image = current?.background.image ?? null;
    const base = { kind: 'gradient' as const, color: '#2b3140', color2: '#0b0d10', image, focusX: current?.background.focusX ?? 50, focusY: current?.background.focusY ?? 50, shade: 0 };
    const logos = (current?.layers ?? []).filter(l => l.kind === 'image');
    switch (id) {
        case 'center': return { background: base, layers: [...logos, textLayer(name, { y: 110 }), textLayer(channel, { y: 310, height: 70, size: 48, font: 'Inter', bold: false, color: '#c9ced8' })] };
        case 'left': return { background: { ...base, color: '#1d3b36', color2: '#0b1413' }, layers: [...logos, textLayer(name, { x: 110, y: 110, width: 1050, align: 'left', font: 'Oswald', size: 150 }), textLayer(channel, { x: 110, y: 310, width: 1050, height: 70, size: 48, align: 'left', font: 'Inter', bold: false, color: '#c4d6d2' })] };
        case 'pixel': return { background: { ...base, kind: 'color', color: '#2f4a2b' }, layers: [...logos, textLayer(name, { y: 130, height: 200, font: 'Press Start 2P', size: 76 })] };
        case 'photo': return { background: { ...base, kind: image ? 'image' : 'gradient', shade: image ? 45 : 0 }, layers: [...logos, textLayer(name, { y: 140, height: 200, font: 'Bebas Neue', size: 190 })] };
    }
}
