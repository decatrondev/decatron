import { loadFontCss, loadImage, weightOf } from '../banner';
import { GAME, LOGO, SCREENS, layersOf, shown, sourcesOf, type GameDesign, type GameItem, type GamePart, type GameScreen, type Live, type Words } from './model';

// Dibuja una pantalla igual que el mod (Stage.java, Lines.java y Motion.java): si cambia uno, cambia el otro.

export interface GameEnv { seriesId: number; name: string; logoUrl: string | null; version: string; lang: 'es' | 'en'; /** Los datos de la serie que se ven ahora. */ live: Live }
/** ms = tiempo desde que se abrió la pantalla; sin él, todo quieto y en su sitio. */
export interface GameMoment { ms?: number; mouse?: number; hover?: string | null; progress?: number }

export const urlOf = (src: string, e: GameEnv) => (src === LOGO ? e.logoUrl : src.startsWith('game-') ? `/api/public/series/assets/${e.seriesId}/${src}` : `/series-templates/${src}`);

const ready = new Map<string, HTMLImageElement>();
const fontOf = (font: string, bold: boolean, size: number) => `${weightOf(font, bold)} ${size}px "${font}", sans-serif`;
const wait = <T,>(work: Promise<T>) => Promise.race([work, new Promise<null>(done => setTimeout(() => done(null), 4000))]);

/** Trae lo que hace falta de esas pantallas. Devuelve los MB de cada una y los archivos que no se pudieron leer. */
export async function prepare(d: GameDesign, e: GameEnv, screens: readonly GameScreen[] = SCREENS) {
    const missing = new Set<string>(), mb = {} as Record<GameScreen, number>;
    await Promise.all([...new Set(screens.flatMap(s => sourcesOf(d, s)))].map(async src => {
        const url = urlOf(src, e);
        const img = url ? await loadImage(url) : null;
        if (img) ready.set(url!, img); else if (src !== LOGO) missing.add(src);
    }));
    for (const s of screens) mb[s] = sourcesOf(d, s).reduce((n, src) => {
        if (src === LOGO) return n + 1;   // hasta 512 × 512
        const i = ready.get(urlOf(src, e) ?? '');
        return n + (i ? i.naturalWidth * i.naturalHeight * 4 / 1048576 : 0);
    }, 0);
    await wait(loadFontCss());
    const fonts = new Set(['Inter|', 'Inter|1', ...screens.flatMap(s => d.screens[s].parts.filter(p => p.font).map(p => `${p.font}|${p.bold ? 1 : ''}`))]);
    await wait(Promise.all([...fonts].map(f => { const [name, bold] = f.split('|'); return document.fonts.load(fontOf(name, !!bold, 40), 'Aaáñ0').catch(() => null); })));
    return { missing: [...missing], mb };
}

const clamp01 = (v: number) => Math.max(0, Math.min(1, v));
const ease = (t: number) => 1 - (1 - clamp01(t)) ** 3;
const zoomAt = (ms: number) => 1 + 0.09 * (1 - Math.cos(Math.PI * (ms % 48000) / 24000)) / 2;
const COLORS = { none: '#000000', dust: '#cfe0ff', snow: '#ffffff', embers: '#ff7a2e' };
const rgba = (hex: string, a: number) => `rgba(${[1, 3, 5].map(i => parseInt(hex.slice(i, i + 2), 16)).join()},${a})`;
const mix = (hex: string, to: number, t: number) => '#' + [1, 3, 5].map(i => { const v = parseInt(hex.slice(i, i + 2), 16); return Math.round(v + (to - v) * t).toString(16).padStart(2, '0'); }).join('');
const random = (i: number, salt: number) => {
    let h = (Math.imul(i, 0x9E3779B1) + Math.imul(salt, 0x85EBCA6B)) | 0;
    h = Math.imul(h ^ (h >>> 15), 0x2C1B3C6D); h = Math.imul(h ^ (h >>> 12), 0x297A2D39); h ^= h >>> 15;
    return (h >>> 8) / (1 << 24);
};

const say = (w: Words | undefined, e: GameEnv) => (w?.[e.lang] || w?.en || w?.es || '').replaceAll('{name}', e.name).replaceAll('{NAME}', e.name.toUpperCase());

interface Paragraph { text: string; font: string; bold: boolean; size: number; color: string; height: number; gap: number }
interface Row extends Paragraph { top: number; width: number }

function rows(ctx: CanvasRenderingContext2D, text: Paragraph[], width: number, k: number, wrap: boolean) {
    const out: Row[] = [];
    let y = 0;
    for (const p of text) {
        const size = p.size * k;
        ctx.font = fontOf(p.font, p.bold, size);
        for (const hard of p.text.split('\n')) {
            let line = '';
            const push = (t: string) => { out.push({ ...p, text: t, size, top: y, width: ctx.measureText(t).width }); y += size * p.height; };
            if (wrap) for (const word of hard.split(' ')) {
                const next = line ? `${line} ${word}` : word;
                if (line && ctx.measureText(next).width > width) { push(line); line = word; } else line = next;
            } else line = hard;
            push(line);
        }
        y += p.gap * k;
    }
    return { out, height: y - (text.at(-1)?.gap ?? 0) * k };
}

/** Parte los renglones y, si no entran, achica la letra. */
function block(ctx: CanvasRenderingContext2D, text: Paragraph[], x: number, y: number, w: number, h: number, align: GamePart['align'], middle: boolean, wrap: boolean, shadow: boolean) {
    if (!text.some(p => p.text.trim()) || w < 4) return;
    let b = rows(ctx, text, w, 1, wrap);
    for (let k = 0.94; k > 0.35 && !(b.out.every(r => r.width <= w + 0.5) && b.height - b.out[0].size * 0.35 <= h); k *= 0.94) b = rows(ctx, text, w, k, wrap);
    const top = y + (middle ? (h - b.height) / 2 : 0);
    ctx.save();
    if (shadow) { ctx.shadowColor = 'rgba(0,0,0,.73)'; ctx.shadowBlur = 14; ctx.shadowOffsetY = 4; }
    ctx.textAlign = 'left';
    ctx.textBaseline = 'alphabetic';
    for (const r of b.out) {
        ctx.font = fontOf(r.font, r.bold, r.size);
        ctx.fillStyle = r.color;
        const m = ctx.measureText(r.text || ' '), up = m.fontBoundingBoxAscent, down = m.fontBoundingBoxDescent;
        ctx.fillText(r.text, x + (align === 'left' || !align ? 0 : (w - r.width) / (align === 'center' ? 2 : 1)), top + r.top + (r.size * r.height - up - down) / 2 + up);
    }
    ctx.restore();
}

function box(ctx: CanvasRenderingContext2D, x: number, y: number, w: number, h: number, radius: number, fill: string) {
    ctx.fillStyle = fill;
    ctx.beginPath();
    ctx.roundRect(x, y, w, h, Math.min(radius, w / 2, h / 2));
    ctx.fill();
}

function button(ctx: CanvasRenderingContext2D, p: GamePart, label: string, x: number, y: number, w: number, h: number, glow: boolean, solid = 1, o: Partial<GamePart> = {}) {
    const q = { ...p, ...o }, fill = q.fill ?? '#0d1224', bright = (c: string) => (glow ? mix(c, 255, 0.25) : c);
    if (glow) x += 8;
    if (q.style === 'block') {
        box(ctx, x - 4, y - 4, w + 8, h + 8, 0, 'rgba(0,0,0,.6)');
        box(ctx, x, y, w, h, 0, bright(fill));
        box(ctx, x, y, w, 6, 0, 'rgba(255,255,255,.33)');
        box(ctx, x, y + h - 8, w, 8, 0, 'rgba(0,0,0,.4)');
    } else if (q.style === 'line') {
        box(ctx, x, y, w, h, 0, rgba(bright(fill), glow ? 0.8 : 0.6));
        box(ctx, x, y, 10, h, 0, bright(q.line ?? '#ffffff'));
    } else box(ctx, x, y, w, h, q.radius ?? 0, rgba(bright(fill), solid));
    const pad = Math.min(30, w * 0.12), side = q.align === 'left' && q.style === 'line' ? 40 : pad;
    block(ctx, [{ text: label, font: q.font ?? 'Inter', bold: !!q.bold, size: q.size ?? 36, color: q.color ?? '#ffffff', height: 1.1, gap: 0 }], x + side, y, w - side - pad, h, q.align, true, false, false);
}

/** Dónde está cada enlace de una parte de redes. */
export const socialBoxes = (p: GamePart) => { const n = p.items?.length || 1, each = (p.w - 16 * (n - 1)) / n; return (p.items ?? []).map((_, i) => ({ x: p.x + i * (each + 16), y: p.y, w: each, h: p.h })); };

const SAMPLE = {
    es: { status: 'Conectando con el servidor…', reason: 'Conexión perdida\nEl servidor se está reiniciando. Vuelve en un momento.', version: 'Minecraft {v}. Copyright Mojang AB. ¡No distribuir!', more: 'Más' },
    en: { status: 'Connecting to the server…', reason: 'Connection Lost\nThe server is restarting. Come back in a moment.', version: 'Minecraft {v}. Copyright Mojang AB. Do not distribute!', more: 'More' },
};

function background(ctx: CanvasRenderingContext2D, d: GameDesign, s: GameScreen, e: GameEnv, t: GameMoment) {
    const { width: W, height: H } = GAME, b = d.screens[s].background, shade = (b.shade ?? 0) / 100;
    if (s === 'pause') {
        // En el juego se ve el mundo: aquí, un campo de muestra
        const g = ctx.createLinearGradient(0, 0, 0, H);
        [[0, '#7fa6e8'], [0.52, '#b6cdf3'], [0.53, '#5d8a3a'], [1, '#3f6527']].forEach(([at, c]) => g.addColorStop(at as number, c as string));
        ctx.fillStyle = g; ctx.fillRect(0, 0, W, H);
        ctx.fillStyle = `rgba(0,0,0,${shade})`; ctx.fillRect(0, 0, W, H);
        return;
    }
    ctx.fillStyle = b.color ?? d.background.color ?? '#101318';
    ctx.fillRect(0, 0, W, H);
    const z = t.ms != null && b.move === 'zoom' ? zoomAt(t.ms) : 1, mouse = b.move === 'parallax' ? t.mouse ?? 0 : 0;
    for (const l of layersOf(d, s)) {
        const img = ready.get(urlOf(l.src, e) ?? '');
        if (!img) continue;
        const { x = 0, y = 0, w = W, h = H, depth = 0 } = l, k = Math.max(w / img.naturalWidth, h / img.naturalHeight), sw = w / k, sh = h / k;
        ctx.drawImage(img, (img.naturalWidth - sw) / 2, (img.naturalHeight - sh) / 2, sw, sh, W / 2 + (x - W / 2 - mouse * 2 * depth) * z, H / 2 + (y - H / 2) * z, w * z, h * z);
    }
    if (shade > 0) { ctx.fillStyle = `rgba(0,0,0,${shade})`; ctx.fillRect(0, 0, W, H); }
    const kind = b.particles ?? 'none';
    if (kind === 'none') return;
    const c = mix(COLORS[kind], 0, shade), sec = ((t.ms ?? 0) + 60000) / 1000;
    for (let i = 0; i < 110; i++) {
        const v = 0.4 + random(i, 1), side = 3 + random(i, 2) * 6, speed = kind === 'snow' ? v * 72 : v * (kind === 'embers' ? -78 : -18), at = (random(i, 3) * 1100 + (speed * sec) % 1100) % 1100;
        const px = random(i, 4) * W - 21.6 * Math.cos(sec / 0.9 + side * 9), py = (at < 0 ? at + 1100 : at) - 15, q = Math.round(kind === 'snow' ? side * 1.4 : side);
        ctx.fillStyle = rgba(c, kind === 'snow' ? 0.8 : 0.35 + 0.35 * Math.sin(sec / 0.5 + random(i, 5) * 6.283));
        ctx.fillRect(Math.round(px), Math.round(py), q, q);
    }
}

/** Dibuja lo ya preparado con {@link prepare}. */
export function drawGame(canvas: HTMLCanvasElement, d: GameDesign, s: GameScreen, e: GameEnv, t: GameMoment = {}) {
    const ctx = canvas.getContext('2d')!, words = SAMPLE[e.lang], page = d.screens[s];
    ctx.clearRect(0, 0, GAME.width, GAME.height);
    ctx.imageSmoothingQuality = 'high';
    background(ctx, d, s, e, t);
    let order = 0;
    const enter = (anim: GamePart['anim']) => {
        const at = (t.ms ?? 1e9) - 50 * order++;
        ctx.globalAlpha = anim === 'fade' ? ease(at / 800) : anim === 'slide' ? ease(at / 700) : 1;
        return anim === 'slide' ? -90 * (1 - ease(at / 700)) : 0;
    };
    for (const part of page.parts) {
        const p = part.on === false ? null : shown(part, e.live);
        if (!p) continue;
        ctx.save();
        const x = p.x + enter(p.anim), { y, w, h } = p;
        switch (p.type) {
            case 'text': {
                const text = p.bind ? words[p.bind as 'status'].replace('{v}', e.version) : say(p.text, e);
                block(ctx, [{ text, font: p.font ?? 'Inter', bold: !!p.bold, size: p.size ?? 36, color: p.color ?? '#ffffff', height: 1.1, gap: 0 }], x, y, w, h, p.align, true, true, p.shadow !== false);
                break;
            }
            case 'image': {
                const img = p.src ? ready.get(urlOf(p.src, e) ?? '') : null;
                if (!img) { if (p.src === LOGO) { ctx.setLineDash([14, 10]); ctx.strokeStyle = 'rgba(255,255,255,.6)'; ctx.lineWidth = 4; ctx.strokeRect(x, y, w, h); block(ctx, [{ text: 'Logo', font: 'Inter', bold: true, size: 48, color: '#ffffff', height: 1.1, gap: 0 }], x, y, w, h, 'center', true, false, true); } break; }
                const n = p.frames ?? 1, cols = p.columns ?? n, iw = img.naturalWidth / cols, ih = img.naturalHeight / Math.ceil(n / cols), k = Math.min(w / iw, h / ih);
                const f = n > 1 ? Math.floor((t.ms ?? 0) / (p.frameMs ?? 100)) % n : 0;
                ctx.drawImage(img, (f % cols) * iw, Math.floor(f / cols) * ih, iw, ih, x + (w - iw * k) / 2, y + (h - ih * k) / 2, iw * k, ih * k);
                break;
            }
            case 'panel':
                box(ctx, x, y, w, h, p.radius ?? 0, rgba(p.fill ?? '#0d1224', 0.87));
                block(ctx, (p.items ?? []).map((i: GameItem) => ({ text: say(i.text, e), font: 'Inter', bold: !!i.bold, size: i.size ?? 26, color: i.color ?? '#ffffff', height: 1.35, gap: (i.size ?? 26) * 0.3 })), x + 30, y + 26, w - 60, h - 46, 'left', false, true, false);
                break;
            case 'social':
                socialBoxes({ ...p, x }).forEach((r, i) => button(ctx, p, say(p.items![i].text, e), r.x, r.y, r.w, r.h, t.hover === `${p.id}:${i}`, 0.87, { font: 'Inter', bold: true, size: 26, style: 'fill', align: 'center', color: '#ffffff' }));
                break;
            case 'button': button(ctx, p, p.act === 'music' ? `${say(p.text, e).trim() || (e.lang === 'es' ? 'Música' : 'Music')}: ${e.lang === 'es' ? 'sí' : 'on'}` : say(p.text, e), x, y, w, h, t.hover === p.id); break;
            case 'bar':
                box(ctx, x, y, w, h, h / 2, 'rgba(0,0,0,.5)');
                box(ctx, x, y, Math.max(h, w * (t.progress ?? 0.64)), h, h / 2, p.fill ?? '#ffffff');
                break;
            case 'mojang': {
                // El juego pone aquí el logo de verdad
                const lh = Math.min(h, w / 4), line = (text: string, size: number, top: number, high: number) => block(ctx, [{ text, font: 'Inter', bold: true, size, color: '#ffffff', height: 1, gap: 0 }], x, top, w, high, 'center', true, false, false);
                line('MOJANG', lh * 0.72, y + (h - lh) / 2, lh * 0.66);
                line('S T U D I O S', lh * 0.24, y + (h - lh) / 2 + lh * 0.7, lh * 0.3);
            }
        }
        ctx.restore();
    }
    // Lo que el juego ofrece y el diseño no incluye
    if (s === 'menu' || s === 'pause') {
        const like = page.parts.filter(p => p.type === 'button' && p.on !== false).at(-1);
        ctx.save();
        enter('fade');
        button(ctx, { id: '', type: 'button', fill: '#1b202b', radius: 6, ...like, ...MORE, size: Math.min(26, like?.size ?? 26), align: 'center' }, words.more, MORE.x, MORE.y, MORE.w, MORE.h, false);
        ctx.restore();
    }
}
/** Lugar del botón «Más»: lo pone el juego. */
export const MORE = { x: 1680, y: 1004, w: 200, h: 52 };
