import type { SeriesDetail, SeriesEvent, SeriesGate, SeriesNews } from '../types';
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
    loading: [], connecting: ['cancel'], menu: ['play', 'singleplayer', 'multiplayer', 'online', 'options', 'quit', 'music'],
    pause: ['resume', 'advancements', 'stats', 'options', 'disconnect'], disconnected: ['reconnect', 'back'],
};

export interface Words { es?: string; en?: string }
export interface GameLayer { src: string; x?: number; y?: number; w?: number; h?: number; depth?: number }
export interface GameBackground { color?: string; layers?: GameLayer[]; shade?: number; move?: (typeof MOVES)[number]; particles?: (typeof PARTICLES)[number] }
export interface GameItem { text: Words; size?: number; color?: string; bold?: boolean; url?: string }
export interface GamePart {
    id: string; type: 'text' | 'image' | 'button' | 'bar' | 'panel' | 'social' | 'mojang'; on?: boolean; x: number; y: number; w: number; h: number; anim?: (typeof ANIMS)[number];
    text?: Words; /** Dato del juego (status, reason, version) o de la serie, en vivo. */ bind?: 'status' | 'reason' | 'version' | LiveBind; act?: string; font?: string; bold?: boolean; size?: number; color?: string; align?: 'left' | 'center' | 'right'; shadow?: boolean;
    fill?: string; line?: string; radius?: number; style?: (typeof STYLES)[number]; src?: string; frames?: number; columns?: number; frameMs?: number; items?: GameItem[];
}
/** Datos de la serie que el juego mantiene al día. */
export type LiveBind = 'server' | 'news' | 'rules' | 'links' | 'event';
export type Live = Partial<Record<LiveBind, GameItem[]>>;
/** Qué puede mostrar en vivo cada tipo de parte. */
export const LIVE: Partial<Record<GamePart['type'], readonly LiveBind[]>> = { text: ['server'], panel: ['news', 'rules', 'event'], social: ['links'] };
export const liveBind = (p: GamePart) => LIVE[p.type]?.find(b => b === p.bind);
export interface GamePage { background: GameBackground; parts: GamePart[] }
/** Dónde puede sonar la canción. En la carga no: Minecraft enciende el sonido al terminarla. */
export const MUSIC_SCREENS = ['connecting', 'menu', 'disconnected', 'pause'] as const;
export const MAX_SONG_MB = 20, MAX_SONG_MINUTES = 5;
export interface GameMusic { src: string; name?: string; seconds?: number; volume: number; screens: (typeof MUSIC_SCREENS)[number][] }
export interface GameDesign { v: 1; enabled: boolean; music?: GameMusic; background: GameBackground; screens: Record<GameScreen, GamePage> }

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
export const isFixed = (p: GamePart) => p.type === 'mojang' || p.type === 'bar' || ['status', 'reason', 'version'].includes(p.bind ?? '') || ['cancel', 'options', 'quit', 'disconnect', 'back', 'music'].includes(p.act ?? '');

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

const cut = (t: string, max: number) => { const c = t.slice(0, max - 1).replace(/[\uD800-\uDBFF]$/, ''); return t.length > max ? c.trimEnd() + '…' : t; };

/** Cuánto se muestra un evento que no dice cuánto dura. */
const NO_LENGTH = 2 * 3600_000;
/** «En curso», «Hoy, 20:00 · en 25 min», «Mañana, 20:00» o «Sábado 9 de enero, 20:00»: lo mismo que Soon.java en el mod, en la hora de este equipo. */
export function soon(at: number, now: number, lang: 'es' | 'en'): string {
    const es = lang === 'es';
    if (at <= now) return es ? 'En curso' : 'Happening now';
    const start = new Date(at), noon = (ms: number) => new Date(ms).setHours(12, 0, 0, 0), days = Math.round((noon(at) - noon(now)) / 864e5);
    const hour = start.toLocaleTimeString(es ? 'es-ES' : 'en-US', { hour: 'numeric', minute: '2-digit' }), part = (o: Intl.DateTimeFormatOptions) => start.toLocaleDateString(lang, o);
    const day = days === 0 ? (es ? 'Hoy' : 'Today') : days === 1 ? (es ? 'Mañana' : 'Tomorrow')
        : es ? `${part({ weekday: 'long' })} ${start.getDate()} de ${part({ month: 'long' })}` : `${part({ weekday: 'long' })}, ${part({ month: 'long' })} ${start.getDate()}`;
    const text = `${day[0].toUpperCase()}${day.slice(1)}, ${hour}`, minutes = Math.max(1, Math.round((at - now) / 60_000)), more = es ? ' · en ' : ' · in ';
    return minutes < 60 ? `${text}${more}${minutes} min` : minutes < 720 ? `${text}${more}${Math.round(minutes / 60)} h` : text;
}

/** El primero que no ha terminado, sin los cancelados. */
function nextEvent(events: SeriesEvent[], now: number) {
    return events.flatMap(e => e.dates.filter(d => !d.canceled).map(d => ({ title: e.title, at: Date.parse(d.startsAt), length: e.minutes ? e.minutes * 60_000 : NO_LENGTH })))
        .filter(e => e.at + e.length > now).sort((a, b) => a.at - b.at)[0];
}

/** Lo que recibe el juego ahora mismo: la misma cuenta que SeriesGameLive.cs. Lo que no hay, no va. */
export function live(s: SeriesDetail, news: SeriesNews[], gate: SeriesGate | null, events: SeriesEvent[], now: number): Live {
    const l: Live = {}, n = news.find(x => x.pinned) ?? news[0], say = (es: string, en: string): GameItem => ({ text: { es, en } });
    if (gate?.lastSeenAt) l.server = [!gate.connected ? say('El servidor no responde', 'The server is not responding') : gate.online > 0 ? say(`Servidor encendido. ${gate.online} jugando`, `Server online. ${gate.online} playing`) : say('Servidor encendido', 'Server online')];
    if (n) l.news = [n.title, cut(n.body, 160)].filter(Boolean).map(t => ({ text: both(t) }));
    const rules = s.rules.split('\n').map(x => cut(x.trim(), 200)).filter(Boolean).slice(0, MAX_ITEMS - 1), links = seriesLinks(s);
    if (rules.length) l.rules = rules.map(t => ({ text: both(t) }));
    if (links.length) l.links = links;
    const e = nextEvent(events, now);
    if (e) l.event = [{ text: both(e.title) }, say(soon(e.at, now, 'es'), soon(e.at, now, 'en'))];
    return l;
}

/** La parte como se ve en el juego, con sus datos puestos; null si no hay nada que mostrar. Hace lo mismo que live() en Design.java. */
export function shown(p: GamePart, l: Live): GamePart | null {
    const b = liveBind(p);
    if (!b) return p;
    const lines = l[b] ?? [], own = p.items ?? [];
    if (b === 'server') return { ...p, bind: undefined, text: lines[0]?.text ?? p.text };
    if (!lines.length) return null;
    if (b === 'links') return { ...p, bind: undefined, items: lines };
    return { ...p, bind: undefined, items: [...own.slice(0, 1).filter(i => i.text.es?.trim() || i.text.en?.trim()), ...lines.map((x, i) => ({ ...own[Math.min(i + 1, own.length - 1)], text: x.text }))] };
}

const HEADS = { news: { es: 'Noticias', en: 'News' }, rules: { es: 'Reglas', en: 'Rules' }, event: { es: 'Próximo evento', en: 'Next event' } };
/** Pasa una parte a en vivo, o a texto fijo con lo que se ve ahora. */
export function setLive(p: GamePart, to: LiveBind | undefined, l: Live): Partial<GamePart> {
    if (!to) { const now = shown(p, l); return { bind: undefined, text: now?.text ?? p.text, items: copy(now?.items ?? p.items ?? []) }; }
    if (to !== 'news' && to !== 'rules' && to !== 'event') return { bind: to };
    const [a, b, c] = p.items ?? [], head = { size: 34, color: '#ffffff', bold: true, ...a, text: HEADS[to] }, line = { text: {}, size: 26, color: '#d5dbea', bold: false };
    return { bind: to, items: to === 'rules' ? [head, { ...line, ...(c ?? b), text: {} }] : [head, { ...line, size: 34, color: '#ffffff', bold: true, ...(c && b), text: {} }, { ...line, ...(c ?? b), text: {} }] };
}

/** Plantilla de fábrica, con el servidor, la noticia, las reglas y las redes en vivo. */
export function template(k: TemplateId): GameDesign {
    const d = copy(FACTORY[k === 'blank' ? 'cine' : k]);
    d.enabled = true;
    for (const name of SCREENS) {
        const page = d.screens[name];
        for (const p of page.parts) {
            p.id = newId();
            if (p.type === 'social') Object.assign(p, { bind: 'links', items: [] });
            if (p.type === 'panel') Object.assign(p, setLive(p, name === 'pause' ? 'rules' : 'news', {}));
            // La línea de bienvenida, debajo del nombre
            if (name === 'menu' && p.type === 'text' && !p.bind && p.text?.es !== '{NAME}') p.bind = 'server';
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
export const newSocial = (): GamePart => ({ id: newId(), type: 'social', bind: 'links', x: 660, y: 940, w: 600, h: 68, anim: 'fade', fill: '#0d1224', radius: 6, items: [] });

/** Pone, cambia o quita la canción. Su botón para silenciarla va y viene con ella. */
export function withMusic(d: GameDesign, music: GameMusic | undefined): GameDesign {
    const menu = d.screens.menu, has = menu.parts.some(p => p.act === 'music');
    const parts = !music ? menu.parts.filter(p => p.act !== 'music') : has ? menu.parts
        : [...menu.parts, { ...newButton(menu, 'music'), text: { es: 'Música', en: 'Music' }, x: 1640, y: 24, w: 256, h: 52, size: 26, align: 'center' as const }];
    return { ...d, music, screens: { ...d.screens, menu: { ...menu, parts } } };
}

/** Capas que se ven detrás de una pantalla; en la pausa, el mundo. */
export const layersOf = (d: GameDesign, s: GameScreen): GameLayer[] => (s === 'pause' ? [] : d.screens[s].background.layers ?? d.background.layers ?? []);
/** Imágenes a la vista en una pantalla, sin repetir. */
export const sourcesOf = (d: GameDesign, s: GameScreen) => [...new Set([...layersOf(d, s).map(l => l.src), ...d.screens[s].parts.filter(p => p.on !== false && p.src).map(p => p.src!)])];
