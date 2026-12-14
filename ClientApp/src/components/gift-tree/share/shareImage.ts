// Árbol de regalos — imágenes para compartir (A8a). Se generan en el navegador con html-to-image:
// la tarjeta se dibuja a tamaño real fuera de la pantalla y se pasa a PNG. Nada sale a otro servicio.
import { toBlob } from 'html-to-image';
import QRCode from 'qrcode';

export type ShareFormat = 'story' | 'square' | 'wide';

export const SHARE_FORMATS: Record<ShareFormat, { w: number; h: number }> = {
    story: { w: 1080, h: 1920 },
    square: { w: 1080, h: 1080 },
    wide: { w: 1920, h: 1080 },
};

/** Píxel transparente: si una foto no se puede leer, la imagen sale igual (sin esa foto). */
const EMPTY_PNG = 'data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=';

const isSafari = () => typeof navigator !== 'undefined' && /^((?!chrome|android|crios|fxios).)*safari/i.test(navigator.userAgent);

/**
 * La letra de la tarjeta (Onest, la misma que ya carga la página desde Google Fonts), incrustada una sola vez:
 * solo latín y latín extendido. Sin esto html-to-image baja todas las fuentes de la página en cada imagen (varios segundos).
 */
const FONT_CSS = 'https://fonts.googleapis.com/css2?family=Onest:wght@400;700;800&display=swap';
let fontCss: Promise<string> | null = null;
function cardFontCss(): Promise<string> {
    fontCss ??= (async () => {
        const css = await (await fetch(FONT_CSS)).text();
        const blocks = css.split(/(?=\/\*)/).filter(b => /^\/\*\s*latin(-ext)?\s*\*\//.test(b));
        const files = new Map<string, string>();
        const out: string[] = [];
        for (const block of blocks) {
            const m = block.match(/url\((https:[^)]+)\)/);
            if (!m) continue;
            if (!files.has(m[1])) files.set(m[1], await blobToDataUrl(await (await fetch(m[1])).blob()));
            out.push(block.replace(m[1], files.get(m[1])!));
        }
        return out.join('\n');
    })().catch(() => { fontCss = null; return ''; });
    return fontCss;
}

const blobToDataUrl = (blob: Blob) => new Promise<string>((resolve, reject) => {
    const r = new FileReader();
    r.onload = () => resolve(String(r.result));
    r.onerror = () => reject(r.error);
    r.readAsDataURL(blob);
});

/** Pasa la tarjeta a PNG. Safari a veces deja las imágenes en blanco la primera vez: ahí se genera dos veces. */
export async function renderPng(node: HTMLElement, size: { w: number; h: number }): Promise<Blob> {
    try { await document.fonts?.ready; } catch { /* sin fuentes web */ }
    const fontEmbedCSS = await cardFontCss();
    const opts = { width: size.w, height: size.h, pixelRatio: 1, cacheBust: false, imagePlaceholder: EMPTY_PNG, backgroundColor: '#0b1020', fontEmbedCSS };
    if (isSafari()) { try { await toBlob(node, opts); } catch { /* el segundo intento manda */ } }
    const blob = await toBlob(node, opts);
    if (!blob) throw new Error('empty');
    return blob;
}

export const qrDataUrl = (url: string) => QRCode.toDataURL(url, { margin: 1, width: 360, errorCorrectionLevel: 'M', color: { dark: '#0b1020', light: '#ffffff' } });

export function downloadBlob(blob: Blob, name: string) {
    const href = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = href; a.download = name;
    document.body.appendChild(a); a.click(); a.remove();
    window.setTimeout(() => URL.revokeObjectURL(href), 10_000);
}

/** ¿El teléfono deja compartir archivos (menú de historias, WhatsApp…)? */
export function canShareFiles(): boolean {
    try {
        const probe = new File([new Blob(['x'], { type: 'image/png' })], 'x.png', { type: 'image/png' });
        return typeof navigator.canShare === 'function' && navigator.canShare({ files: [probe] });
    } catch { return false; }
}

/** Abre el menú de compartir del teléfono con la imagen. Devuelve false si el usuario lo cerró o no se pudo. */
export async function shareBlob(blob: Blob, name: string, text: string): Promise<boolean> {
    try {
        const file = new File([blob], name, { type: 'image/png' });
        await navigator.share({ files: [file], text });
        return true;
    } catch { return false; }
}

/** Nombre de archivo seguro: arbol-canal-2026-historia.png */
export function fileName(parts: (string | number)[]) {
    return `${parts.map(p => String(p).toLowerCase().replace(/[^a-z0-9_-]+/g, '-').replace(/^-+|-+$/g, '')).filter(Boolean).join('-')}.png`;
}
