import type { SeriesDetail, SeriesNews } from '../types';
import cine from './cine.json';
import aventura from './aventura.json';
import terror from './terror.json';

// El diseño de las pantallas de Minecraft. Es el mismo formato que lee el mod (game-look/core/…/Design.java, en el repositorio del launcher)
// y que limpia el servidor (SeriesGameLook.cs): si cambia uno, cambian los tres.

export const GAME = { width: 1920, height: 1080 };
export const SCREENS = ['loading', 'connecting', 'menu', 'pause', 'disconnected'] as const;
export type GameScreen = (typeof SCREENS)[number];
export const PARTICLES = ['none', 'dust', 'snow', 'embers'] as const;
export const MOVES = ['none', 'zoom', 'parallax'] as const;
export const ANIMS = ['none', 'fade', 'slide'] as const;
export const STYLES = ['fill', 'block', 'line'] as const;
export const MAX_PARTS = 60, MAX_ITEMS = 12, MAX_MB = 64, LOGO = 'logo.png';
/** Lo que hace cada botón, por pantalla. Uno de cada uno. */
export const ACTS: Record<GameScreen, readonly string[]> = {
    loading: [], connecting: ['cancel'], menu: ['play', 'singleplayer', 'multiplayer', 'online', 'options', 'quit'],
    pause: ['resume', 'advancements', 'stats', 'options', 'disconnect'], disconnected: ['reconnect', 'back'],
};

export interface Words { es?: string; en?: string }
export interface GameLayer { src: string; x?: number; y?: number; w?: number; h?: number; depth?: number }
export interface GameBackground { color?: string; layers?: GameLayer[]; shade?: number; move?: (typeof MOVES)[number]; particles?: (typeof PARTICLES)[number] }
export interface GameItem { text: Words; size?: number; color?: string; bold?: boolean; url?: string }
export interface GamePart {
    id: string; type: 'text' | 'image' | 'button' | 'bar' | 'panel' | 'social' | 'mojang'; on?: boolean; x: number; y: number; w: number; h: number; anim?: (typeof ANIMS)[number];
    text?: Words; bind?: 'status' | 'reason' | 'version'; act?: string; font?: string; bold?: boolean; size?: number; color?: string; align?: 'left' | 'center' | 'right'; shadow?: boolean;
    fill?: string; line?: string; radius?: number; style?: (typeof STYLES)[number]; src?: string; frames?: number; columns?: number; frameMs?: number; items?: GameItem[];
}
export interface GamePage { background: GameBackground; parts: GamePart[] }
export interface GameDesign { v: 1; enabled: boolean; background: GameBackground; screens: Record<GameScreen, GamePage> }

export const TEMPLATES = ['cine', 'aventura', 'terror', 'blank'] as const;
export type TemplateId = (typeof TEMPLATES)[number];
export const SCENES = ['cine', 'aventura', 'terror'] as const;
const FACTORY = { cine, aventura, terror } as unknown as Record<(typeof SCENES)[number], GameDesign>;

/** Dónde lo muestra el launcher (look_works en crates/core/src/series.rs de su repositorio). Con modpack, la versión y el loader son los suyos. */
const LOOK_VERSIONS: Record<string, string[]> = { fabric: ['1.20.1', '1.21.1', '26.4.1'], neoforge: ['1.21.1', '26.4.1'], forge: ['1.20.1'] };
export const lookWorks = (s: SeriesDetail) =>
    !(s.loader === 'vanilla' && s.packProjectId) && !!LOOK_VERSIONS[s.loader === 'vanilla' ? 'fabric' : s.loader]?.includes(s.mcVersion);

export const newId = () => Math.random().toString(36).slice(2, 12) || 'parte';

/** Se mueven y cambian de estilo, pero no se ocultan ni se quitan: el juego las necesita. */
export const isFixed = (p: GamePart) => p.type === 'mojang' || p.type === 'bar' || !!p.bind || ['cancel', 'options', 'quit', 'disconnect', 'back'].includes(p.act ?? '');

/** La misma cuenta del mod: ninguna parte queda fuera de la pantalla. */
export function inside(p: GamePart): GamePart {
    const clamp = (v: number, a: number, b: number) => Math.round(Math.max(a, Math.min(b, v)));
    const w = clamp(p.w, 20, GAME.width), h = clamp(p.h, 10, GAME.height);
    return { ...p, w, h, x: clamp(p.x, -w / 2, GAME.width - w / 2), y: clamp(p.y, 0, GAME.height - Math.min(h, 40)) };
}

const copy = <T,>(x: T): T => JSON.parse(JSON.stringify(x)) as T;
export const sceneLayers = (k: (typeof SCENES)[number]) => copy(FACTORY[k].background);

const LINK_NAMES: Record<string, string> = { twitch: 'Twitch', kick: 'Kick', youtube: 'YouTube', discord: 'Discord', tiktok: 'TikTok', instagram: 'Instagram', x: 'X', web: 'Web' };
const both = (t: string): Words => ({ es: t, en: t });
/** Las redes guardadas en «Aspecto», listas para un botón cada una. */
export const seriesLinks = (s: SeriesDetail): GameItem[] => s.links.filter(l => l.url.startsWith('https://')).map(l => ({ text: both(LINK_NAMES[l.kind]), url: l.url }));

/** Plantilla de fábrica con las redes, la noticia y las reglas de la serie en vez de los ejemplos. */
export function template(k: TemplateId, s: SeriesDetail, news: SeriesNews[]): GameDesign {
    const d = copy(FACTORY[k === 'blank' ? 'cine' : k]), links = seriesLinks(s).slice(0, 4), rules = s.rules.split('\n').map(x => x.trim()).filter(Boolean).slice(0, 8), n = news[0];
    d.enabled = true;
    for (const name of SCREENS) {
        const page = d.screens[name];
        page.parts = page.parts.filter(p => p.type !== 'social' || links.length > 0);
        for (const p of page.parts) {
            p.id = newId();
            if (p.type === 'social') p.items = copy(links);
            if (p.type === 'panel' && p.items) {
                const [a, b, c] = p.items;
                if (name === 'pause') {
                    if (rules.length) p.items = [a, ...rules.map(r => ({ ...b, text: both(r.slice(0, 200)) }))];
                    else p.on = false;
                } else {
                    a.text = n ? { es: 'Noticias', en: 'News' } : { es: 'Aviso', en: 'Notice' };
                    b.text = n ? both(n.title) : { es: 'Bienvenido a {name}', en: 'Welcome to {name}' };
                    c.text = n ? both(n.body.length > 160 ? n.body.slice(0, 157).trimEnd() + '…' : n.body) : { es: 'Lee las reglas antes de empezar.', en: 'Read the rules before you start.' };
                    p.items = [a, b, c].filter(i => i.text.es);
                }
            }
        }
        if (k === 'blank') { page.parts = page.parts.filter(isFixed); page.background = { shade: 0, move: 'none', particles: 'none' }; }
    }
    if (k === 'blank') { d.background = { color: '#1b202b', layers: [] }; d.screens.pause.background.shade = 50; }
    return d;
}

/** Una pantalla de otro diseño dentro de este, con su fondo si es distinto. */
export function takeScreen(to: GameDesign, from: GameDesign, screen: GameScreen): GameDesign {
    const page = copy(from.screens[screen]), b = page.background;
    page.parts.forEach(p => { p.id = newId(); });
    const own = { color: b.color ?? from.background.color, layers: b.layers ?? from.background.layers ?? [] };
    const same = JSON.stringify(own) === JSON.stringify({ color: to.background.color, layers: to.background.layers ?? [] });
    page.background = { ...b, color: same ? undefined : own.color, layers: same ? undefined : own.layers };
    return { ...to, screens: { ...to.screens, [screen]: page } };
}

export const newText = (es: string, en: string): GamePart => ({ id: newId(), type: 'text', x: 660, y: 480, w: 600, h: 100, anim: 'fade', text: { es, en }, font: 'Inter', bold: true, size: 60, color: '#ffffff', align: 'center', shadow: true });
/** La caja toma la forma de la imagen. */
export function newImage(src: string, w: number, h: number, movie: Partial<GamePart> = {}): GamePart {
    const k = Math.min(1, 600 / w, 440 / h);
    return inside({ id: newId(), type: 'image', anim: 'fade', src, w: w * k, h: h * k, x: (GAME.width - w * k) / 2, y: (GAME.height - h * k) / 2, ...movie });
}
/** Un botón con el estilo del último de la pantalla. */
export function newButton(page: GamePage, act: string): GamePart {
    const text = copy(SCREENS.flatMap(s => cine.screens[s].parts as GamePart[]).find(p => p.act === act)?.text ?? both('Minecraft Realms'));
    const like = [...page.parts].reverse().find(p => p.type === 'button');
    return { anim: 'fade', font: 'Inter', size: 36, color: '#ffffff', fill: '#0d1224', line: '#ffffff', style: 'fill', radius: 6, align: 'center', bold: false, ...like, on: undefined, id: newId(), type: 'button', act, text, x: 740, y: 500, w: 440, h: 80 };
}
export const newPanel = (es: string, en: string): GamePart => ({ id: newId(), type: 'panel', x: 1300, y: 600, w: 480, h: 240, anim: 'fade', fill: '#0d1224', radius: 6, items: [{ text: { es, en }, size: 34, color: '#ffffff', bold: true }, { text: { es: '', en: '' }, size: 26, color: '#d5dbea', bold: false }] });
export const newSocial = (items: GameItem[]): GamePart => ({ id: newId(), type: 'social', x: 660, y: 940, w: 600, h: 68, anim: 'fade', fill: '#0d1224', radius: 6, items: items.slice(0, 4) });

/** Capas que se ven detrás de una pantalla; en la pausa, el mundo. */
export const layersOf = (d: GameDesign, s: GameScreen): GameLayer[] => (s === 'pause' ? [] : d.screens[s].background.layers ?? d.background.layers ?? []);
/** Imágenes a la vista en una pantalla, sin repetir. */
export const sourcesOf = (d: GameDesign, s: GameScreen) => [...new Set([...layersOf(d, s).map(l => l.src), ...d.screens[s].parts.filter(p => p.on !== false && p.src).map(p => p.src!)])];
