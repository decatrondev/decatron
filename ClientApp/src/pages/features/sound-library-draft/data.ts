// Tipos del panel de la biblioteca y DATOS DE EJEMPLO del borrador (.dev/plans/biblioteca-sonidos). El panel real (live.ts)
// usa los mismos tipos con datos de la API; soundById mira primero el registro que llena el panel real.

export type TabId =
    | 'guide' | 'library' | 'board' | 'rewards' | 'requests' | 'activity' | 'stats' | 'takedowns'
    | 'obsLink' | 'obsBasic' | 'obsTexts' | 'obsBackground' | 'obsAnimation' | 'obsEditor' | 'obsWidgets';

export type Origin = 'decatron' | 'community' | 'mine';
export type Visibility = 'private' | 'public';
export type MediaType = 'sound' | 'video' | 'image' | 'gif';
export const MEDIA_TYPES: MediaType[] = ['sound', 'video', 'image', 'gif'];

export const CATEGORIES = [
    'memes', 'reactions', 'laughs', 'applause', 'fails', 'scares', 'effects', 'explosions', 'voices', 'music',
    'instruments', 'animals', 'games', 'anime', 'movies', 'sports', 'cartoons', 'notifications', 'ambient', 'season',
] as const;
export type Category = typeof CATEGORIES[number];

export const MOODS = ['happy', 'party', 'surprised', 'angry', 'sad', 'scared', 'funny', 'calm'] as const;
export type Mood = typeof MOODS[number];

export interface LibrarySound {
    id: number;
    name: string;
    type: MediaType;
    origin: Origin;
    author: string;
    category: Category;
    moods: Mood[];
    tags: string[];
    duration: number; // segundos
    plays: number;
    subPlays: number;
    followerPlays: number;
    trend: number;
    adult: boolean;
    featured: boolean;
    visibility: Visibility;
    takedown?: 'hidden' | 'removed';
    /** Panel real: URL del archivo (escuchar antes). */
    fileUrl?: string | null;
    /** Panel real: cuándo se publicó (orden «Nuevos»). */
    publishedAt?: string | null;
}

const s = (id: number, name: string, origin: Origin, author: string, category: Category, moods: Mood[], tags: string[], duration: number, plays: number, trend: number, extra: Partial<LibrarySound> = {}): LibrarySound => ({
    id, name, type: 'sound', origin, author, category, moods, tags, duration, plays,
    subPlays: Math.round(plays * (0.2 + (id % 5) / 10)), followerPlays: Math.round(plays * (0.5 + (id % 3) / 10)),
    trend, adult: false, featured: false, visibility: 'public', ...extra,
});

export const SOUNDS: LibrarySound[] = [
    s(1, 'Aplausos del público', 'decatron', 'Decatron', 'applause', ['happy', 'party'], ['aplausos', 'victoria'], 4, 12840, 92, { featured: true }),
    s(2, 'Risa malvada', 'decatron', 'Decatron', 'laughs', ['funny'], ['risa', 'villano'], 3, 9310, 71, { featured: true }),
    s(3, 'Grillos', 'decatron', 'Decatron', 'reactions', ['calm'], ['silencio', 'incómodo'], 5, 8420, 88),
    s(4, 'Redoble de tambores', 'decatron', 'Decatron', 'instruments', ['surprised'], ['suspenso', 'tambor'], 6, 7730, 54, { featured: true }),
    s(5, 'Error del sistema', 'community', 'nico_dev', 'fails', ['funny'], ['error', 'fallo'], 1.4, 6620, 96),
    s(6, 'Ups', 'community', 'sofi_arte', 'fails', ['funny', 'surprised'], ['ups', 'error'], 0.9, 5980, 64),
    s(7, 'Bocina de fiesta', 'decatron', 'Decatron', 'effects', ['party', 'happy'], ['fiesta', 'bocina'], 2, 5410, 77),
    s(8, 'Susto repentino', 'community', 'mateo_juega', 'scares', ['scared'], ['susto', 'terror'], 2.5, 4890, 90, { type: 'video' }),
    s(9, 'Música de victoria', 'decatron', 'Decatron', 'music', ['happy', 'party'], ['victoria', 'ganar'], 8, 4320, 58),
    s(10, 'Campana de ring', 'community', 'lucas77', 'sports', ['surprised'], ['pelea', 'ring'], 3, 3980, 43),
    s(11, 'Trompeta triste', 'decatron', 'Decatron', 'fails', ['sad', 'funny'], ['perder', 'triste'], 4, 3770, 81),
    s(12, 'Gato sorprendido', 'community', 'cami.toca', 'animals', ['surprised', 'funny'], ['gato', 'miau'], 1.2, 3510, 85, { type: 'gif' }),
    s(13, 'Golpe seco', 'community', 'valen', 'effects', ['angry'], ['golpe', 'impacto'], 0.6, 3120, 39),
    s(14, 'Puerta que cruje', 'decatron', 'Decatron', 'scares', ['scared'], ['puerta', 'terror'], 3.5, 2870, 47),
    s(15, 'Lluvia tranquila', 'community', 'sofi_arte', 'ambient', ['calm'], ['lluvia', 'relajar'], 12, 2440, 22),
    s(16, 'Cohete despegando', 'community', 'nico_dev', 'explosions', ['party'], ['cohete', 'despegue'], 5, 2210, 51, { type: 'video' }),
    s(17, 'Moneda de juego', 'decatron', 'Decatron', 'games', ['happy'], ['moneda', 'retro'], 0.7, 2090, 68),
    s(18, 'Silbido de árbitro', 'community', 'lucas77', 'sports', ['angry'], ['árbitro', 'falta'], 1.5, 1860, 33),
    s(19, 'Explosión lejana', 'decatron', 'Decatron', 'explosions', ['surprised'], ['explosión', 'boom'], 3, 1710, 44),
    s(20, 'Ladrido feliz', 'community', 'cami.toca', 'animals', ['happy'], ['perro', 'guau'], 1.1, 1590, 29),
    s(21, 'Cascabeles', 'decatron', 'Decatron', 'season', ['happy', 'party'], ['navidad', 'fiesta'], 4, 1480, 99, { featured: true }),
    s(22, 'Notificación suave', 'decatron', 'Decatron', 'notifications', ['calm'], ['aviso', 'ding'], 1, 1320, 36),
    s(23, 'Grito de caricatura', 'community', 'mateo_juega', 'cartoons', ['scared', 'funny'], ['grito', 'caricatura'], 1.8, 1210, 62),
    s(24, 'Frase épica', 'community', 'valen', 'voices', ['angry'], ['frase', 'épico'], 3, 980, 57, { adult: true }),
    s(25, 'Final de película', 'community', 'nico_dev', 'movies', ['sad'], ['final', 'cine'], 9, 870, 18),
    s(26, 'Poder especial', 'community', 'sofi_arte', 'anime', ['angry', 'party'], ['poder', 'ataque'], 4, 760, 73, { type: 'gif' }),
    s(27, 'Cartel de victoria', 'decatron', 'Decatron', 'applause', ['happy'], ['cartel', 'ganar'], 3, 690, 41, { type: 'image' }),
    // Subidos por el streamer de ejemplo («Mis subidas»)
    s(101, 'Mi risa', 'mine', 'tu_canal', 'laughs', ['funny'], ['risa'], 2, 342, 40, { visibility: 'private' }),
    s(102, 'Saludo del canal', 'mine', 'tu_canal', 'voices', ['happy'], ['saludo', 'hola'], 3, 218, 31, { visibility: 'public' }),
    s(103, 'Alarma de la cocina', 'mine', 'tu_canal', 'effects', ['surprised'], ['alarma'], 2, 97, 12, { visibility: 'public', takedown: 'hidden' }),
    s(104, 'Tema de entrada', 'mine', 'tu_canal', 'music', ['party'], ['intro'], 14, 45, 5, { visibility: 'private' }),
    s(105, 'Baile del gato', 'mine', 'tu_canal', 'memes', ['party', 'funny'], ['baile'], 6, 30, 3, { visibility: 'private', type: 'video' }),
];

export const TRENDING_WORDS = ['navidad', 'error', 'susto', 'gato', 'victoria', 'risa', 'grillos', 'aplausos', 'fiesta', 'perder'];

export type Role = 'everyone' | 'followers' | 'subs' | 'vip' | 'mods';

export interface BoardMedia { soundId: number; volume: number }

/** Efecto de pantalla completa: un video, GIF o imagen de la biblioteca que ocupa todo el overlay mientras sale la alerta. */
export interface ButtonEffect { soundId: number; withSound: boolean; volume: number; layer: 'behind' | 'front'; fit: 'cover' | 'contain' }

export interface BoardButton {
    id: number;
    name: string;
    enabled: boolean;
    media: BoardMedia[];
    role: Role;
    rewardTwitch: string | null;
    rewardKick: string | null;
    command: string;
    commandEnabled: boolean;
    /** F7: suena gratis al tocarlo en la extensión de Twitch. Apagado de base. */
    extensionFree: boolean;
    /** F7.6: Bits que cuesta en la extensión de Twitch. null = no se pide con Bits. */
    bits: number | null;
    tipMin: number | null;
    cooldown: number;
    userCooldown: number;
    perStream: number | null;
    custom: boolean;
    animation: 'global' | 'animation' | 'gif';
    animationText: string;
    /** Panel real: entrada propia (animation = 'animation'), imagen propia y miniatura. */
    animationType?: string;
    animationSpeed?: string;
    imagePath?: string;
    imageUrl?: string;
    thumbnail?: string;
    chat: 'global' | 'custom' | 'none';
    chatText: string;
    /** Qué se ve con un sonido: animación de Decatron, imagen/GIF propio o nada (solo el sonido, como hoy). */
    visual: 'decatron' | 'own' | 'none';
    visualStyle: 'mascot' | 'eq' | 'waves';
    visualColor: string;
    ownImage: 'upload' | 'url';
    /** Panel real. Sin valor = sin efecto. */
    effect?: ButtonEffect | null;
    /** Regla propia para canjes frenados por una espera y para sus puntos. general = lo de Formas de pedir. */
    onLimit: 'general' | 'play' | 'wait' | 'block';
    points: 'general' | 'manual' | 'charge' | 'played';
    /** Panel real: lo que el panel no edita y se conserva al guardar (volumen del botón, otras claves de ajustes, ids de recompensas). */
    keep?: { volume: number | null; settings: Record<string, unknown>; rewardIds: { twitch?: string; kick?: string } };
}

export interface Profile { id: number; name: string; buttons: BoardButton[] }

const b = (id: number, name: string, media: number[], extra: Partial<BoardButton> = {}): BoardButton => ({
    id, name, enabled: true, media: media.map(soundId => ({ soundId, volume: 80 })), role: 'everyone',
    rewardTwitch: null, rewardKick: null, command: name.toLowerCase().split(' ')[0], commandEnabled: true, extensionFree: false, bits: null,
    tipMin: null, cooldown: 30, userCooldown: 120, perStream: null, custom: false,
    animation: 'global', animationText: '{usuario} pidió {sonido}', chat: 'global', chatText: '',
    visual: 'decatron', visualStyle: 'mascot', visualColor: '#3b82f6', ownImage: 'upload', onLimit: 'general', points: 'general', ...extra,
});

export const PROFILES: Profile[] = [
    {
        id: 1, name: 'Jugando', buttons: [
            b(1, 'Aplausos', [1], { rewardTwitch: 'Aplausos', rewardKick: 'Aplausos', tipMin: 2 }),
            b(2, 'Grillos', [3], { rewardTwitch: 'Grillos', cooldown: 60, visual: 'none' }),
            b(3, 'Fallé', [5, 6, 11], { rewardTwitch: 'Fallé otra vez', rewardKick: 'Fallé', custom: true, animation: 'gif', chat: 'custom', chatText: '{usuario} se ríe de tu fallo 😅' }),
            b(4, 'Susto', [8, 14], { role: 'subs', tipMin: 5, perStream: 3 }),
            b(5, 'Redoble', [4], { rewardTwitch: 'Redoble', visualStyle: 'eq' }),
            b(6, 'Victoria', [9], { tipMin: 3 }),
            b(7, 'Gato', [12], { rewardKick: 'Gato' }),
            b(8, 'Moneda', [17], { enabled: false }),
            b(9, 'Mi risa', [101], { role: 'followers', visual: 'own' }),
            b(10, 'Cascabeles', [21], { rewardTwitch: 'Navidad', tipMin: 1 }),
            b(11, 'Ring', [10]),
            b(12, 'Bocina', [7], { rewardTwitch: 'Fiesta', visualStyle: 'waves' }),
            b(13, 'Baile', [105], { rewardTwitch: 'Baile del gato' }),
        ],
    },
    {
        id: 2, name: 'Charlando', buttons: [
            b(21, 'Aplausos', [1]),
            b(22, 'Lluvia', [15], { cooldown: 300 }),
            b(23, 'Saludo', [102]),
        ],
    },
];

export interface ChannelReward { platform: 'twitch' | 'kick'; title: string; cost: number; color: string; id?: string }
export const CHANNEL_REWARDS: ChannelReward[] = [
    { platform: 'twitch', title: 'Aplausos', cost: 300, color: '#3b82f6' },
    { platform: 'twitch', title: 'Grillos', cost: 200, color: '#64748b' },
    { platform: 'twitch', title: 'Fallé otra vez', cost: 500, color: '#ef4444' },
    { platform: 'twitch', title: 'Redoble', cost: 400, color: '#f59e0b' },
    { platform: 'twitch', title: 'Navidad', cost: 250, color: '#22c55e' },
    { platform: 'twitch', title: 'Fiesta', cost: 600, color: '#a855f7' },
    { platform: 'twitch', title: 'Baile del gato', cost: 800, color: '#ec4899' },
    { platform: 'twitch', title: 'Hidratarse', cost: 100, color: '#06b6d4' },
    { platform: 'twitch', title: 'Elegir juego', cost: 5000, color: '#84cc16' },
    { platform: 'twitch', title: 'Saludo especial', cost: 1000, color: '#eab308' },
    { platform: 'kick', title: 'Aplausos', cost: 300, color: '#22c55e' },
    { platform: 'kick', title: 'Fallé', cost: 500, color: '#22c55e' },
    { platform: 'kick', title: 'Saludo', cost: 150, color: '#22c55e' },
];
export const TWITCH_REWARDS = CHANNEL_REWARDS.filter(r => r.platform === 'twitch').map(r => r.title);
export const KICK_REWARDS = CHANNEL_REWARDS.filter(r => r.platform === 'kick').map(r => r.title);

export type Via = 'reward' | 'command' | 'tip' | 'extension' | 'wheel';
export type ActivityStatus = 'played' | 'queued' | 'skipped' | 'playing' | 'failed';

export interface ActivityItem { id: number; minutesAgo: number; user: string; platform: 'twitch' | 'kick'; button: string; via: Via; status: ActivityStatus; amount?: string; reason?: 'noFile' | 'disabled' | 'systemOff' | 'cooldown' | 'role'; reasonText?: string | null;
    /** Panel real: código del motivo, segundos que faltan o faltaban y qué pasó con los puntos. */
    reasonCode?: string | null; waitLeft?: number; points?: string; pointsError?: string }

export const ACTIVITY: ActivityItem[] = [
    { id: 1, minutesAgo: 0, user: 'mateo_juega', platform: 'twitch', button: 'Susto', via: 'tip', status: 'playing', amount: '5,00 USD' },
    { id: 2, minutesAgo: 0, user: 'valen', platform: 'kick', button: 'Gato', via: 'reward', status: 'queued' },
    { id: 3, minutesAgo: 0, user: 'lucas77', platform: 'twitch', button: 'Grillos', via: 'command', status: 'queued' },
    { id: 4, minutesAgo: 1, user: 'sofi_arte', platform: 'twitch', button: 'Aplausos', via: 'reward', status: 'played' },
    { id: 5, minutesAgo: 3, user: 'cami.toca', platform: 'kick', button: 'Fallé', via: 'reward', status: 'played' },
    { id: 6, minutesAgo: 4, user: 'nico_dev', platform: 'twitch', button: 'Victoria', via: 'tip', status: 'played', amount: '3,00 USD' },
    { id: 7, minutesAgo: 6, user: 'mateo_juega', platform: 'twitch', button: 'Redoble', via: 'reward', status: 'skipped' },
    { id: 11, minutesAgo: 7, user: 'valen', platform: 'twitch', button: 'Hidratarse', via: 'reward', status: 'failed', reason: 'noFile' },
    { id: 12, minutesAgo: 8, user: 'lucas77', platform: 'twitch', button: 'Moneda', via: 'command', status: 'failed', reason: 'disabled' },
    { id: 13, minutesAgo: 10, user: 'cami.toca', platform: 'kick', button: 'Susto', via: 'command', status: 'failed', reason: 'role' },
    { id: 8, minutesAgo: 9, user: 'valen', platform: 'kick', button: 'Aplausos', via: 'command', status: 'played' },
    { id: 9, minutesAgo: 12, user: 'Rueda de la suerte', platform: 'twitch', button: 'Bocina', via: 'wheel', status: 'played' },
    { id: 10, minutesAgo: 15, user: 'lucas77', platform: 'twitch', button: 'Cascabeles', via: 'reward', status: 'played' },
];

export interface TopUser { user: string; platform: 'twitch' | 'kick'; count: number; tips: number }
export const TOP_USERS: TopUser[] = [
    { user: 'mateo_juega', platform: 'twitch', count: 148, tips: 42 },
    { user: 'valen', platform: 'kick', count: 121, tips: 0 },
    { user: 'sofi_arte', platform: 'twitch', count: 97, tips: 15 },
    { user: 'lucas77', platform: 'twitch', count: 84, tips: 8 },
    { user: 'cami.toca', platform: 'kick', count: 66, tips: 12 },
    { user: 'nico_dev', platform: 'twitch', count: 51, tips: 27 },
    { user: 'decatron_bot', platform: 'twitch', count: 40, tips: 0 },
];

export const MONTHLY = [
    { month: 1, plays: 410, tips: 38 }, { month: 2, plays: 520, tips: 44 }, { month: 3, plays: 480, tips: 31 },
    { month: 4, plays: 610, tips: 52 }, { month: 5, plays: 700, tips: 66 }, { month: 6, plays: 650, tips: 49 },
    { month: 7, plays: 820, tips: 71 }, { month: 8, plays: 790, tips: 63 }, { month: 9, plays: 910, tips: 88 },
    { month: 10, plays: 980, tips: 94 }, { month: 11, plays: 1120, tips: 102 }, { month: 12, plays: 1340, tips: 131 },
];

export interface Takedown { id: number; soundId: number; date: string; reason: 'copyright' | 'offensive'; status: 'hidden' | 'appealed' | 'confirmed' | 'rejected'; daysLeft: number }
export const TAKEDOWNS: Takedown[] = [
    { id: 1, soundId: 103, date: '2026-12-15', reason: 'copyright', status: 'hidden', daysLeft: 11 },
    { id: 2, soundId: 102, date: '2026-09-02', reason: 'offensive', status: 'rejected', daysLeft: 0 },
];

export const LIMITS = {
    free: { active: 30, profiles: 3, storage: '500 MB' },
    supporter: { active: 60, profiles: 5, storage: '2 GB' },
    premium: { active: 100, profiles: 15, storage: '5 GB' },
    patrocinador: { active: 200, profiles: 40, storage: '10 GB' },
    fundador: { active: null, profiles: null, storage: '15 GB' },
} as const;

let registry: LibrarySound[] | null = null;
/** El panel real registra aquí sus sonidos; null = datos de ejemplo del borrador. */
export const setSoundRegistry = (list: LibrarySound[] | null) => { registry = list; };
export const soundById = (id: number) => (registry ?? SOUNDS).find(x => x.id === id);
export const fmtDuration = (sec: number) => (sec < 10 ? `${sec.toString().replace('.', ',')} s` : `${Math.round(sec)} s`);
export const fmtCount = (n: number) => (n >= 1000 ? `${(n / 1000).toFixed(1).replace('.', ',')} k` : `${n}`);
