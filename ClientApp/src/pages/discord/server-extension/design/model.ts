// Borrador del diseñador. Mismo formato que ServerDesign.cs; los permisos son texto y se operan con BigInt.
export interface Overwrite { target: string; allow: string; deny: string }
export interface DRole { key: string; id?: string | null; name: string; color?: string | null; hoist: boolean; mentionable: boolean; permissions: string; managed: boolean; delete?: boolean }
export interface DChannel { key: string; id?: string | null; name: string; type: number; topic?: string | null; slowmode: number; sync: boolean; overwrites: Overwrite[]; delete?: boolean }
export interface DCategory { key: string; id?: string | null; name: string; overwrites: Overwrite[]; channels: DChannel[]; delete?: boolean }
export interface Design { community: boolean; roles: DRole[]; categories: DCategory[] }

export const LOOSE = 'loose';
export const LIMITS = { roles: 250, channels: 500, perCategory: 50, name: 100, topic: 1024, forumTopic: 4096 };
export const newKey = () => 'n' + Array.from(crypto.getRandomValues(new Uint8Array(12)), b => (b % 36).toString(36)).join('');
export const isVoice = (type: number) => type === 2 || type === 13;
export const channelCount = (d: Design) => d.categories.reduce((n, c) => n + c.channels.length, 0) + d.categories.length - 1;

// ── Permisos ───────────────────────────────────────────────
const SHIFT: Record<string, number> = {
    CREATE_INSTANT_INVITE: 0, KICK_MEMBERS: 1, BAN_MEMBERS: 2, ADMINISTRATOR: 3, MANAGE_CHANNELS: 4, MANAGE_GUILD: 5, ADD_REACTIONS: 6, VIEW_AUDIT_LOG: 7, PRIORITY_SPEAKER: 8, STREAM: 9,
    VIEW_CHANNEL: 10, SEND_MESSAGES: 11, SEND_TTS_MESSAGES: 12, MANAGE_MESSAGES: 13, EMBED_LINKS: 14, ATTACH_FILES: 15, READ_MESSAGE_HISTORY: 16, MENTION_EVERYONE: 17, USE_EXTERNAL_EMOJIS: 18,
    VIEW_GUILD_INSIGHTS: 19, CONNECT: 20, SPEAK: 21, MUTE_MEMBERS: 22, DEAFEN_MEMBERS: 23, MOVE_MEMBERS: 24, USE_VAD: 25, CHANGE_NICKNAME: 26, MANAGE_NICKNAMES: 27, MANAGE_ROLES: 28,
    MANAGE_WEBHOOKS: 29, MANAGE_GUILD_EXPRESSIONS: 30, USE_APPLICATION_COMMANDS: 31, REQUEST_TO_SPEAK: 32, MANAGE_EVENTS: 33, MANAGE_THREADS: 34, CREATE_PUBLIC_THREADS: 35,
    CREATE_PRIVATE_THREADS: 36, USE_EXTERNAL_STICKERS: 37, SEND_MESSAGES_IN_THREADS: 38, USE_EMBEDDED_ACTIVITIES: 39, MODERATE_MEMBERS: 40, VIEW_CREATOR_MONETIZATION_ANALYTICS: 41,
    USE_SOUNDBOARD: 42, CREATE_GUILD_EXPRESSIONS: 43, CREATE_EVENTS: 44, USE_EXTERNAL_SOUNDS: 45, SEND_VOICE_MESSAGES: 46, SET_VOICE_CHANNEL_STATUS: 48, SEND_POLLS: 49, USE_EXTERNAL_APPS: 50,
    PIN_MESSAGES: 51, BYPASS_SLOWMODE: 52,
};
export const bit = (name: string) => 1n << BigInt(SHIFT[name]);
export const has = (bits: string, name: string) => (BigInt(bits) & bit(name)) !== 0n;
export const setBit = (bits: string, name: string, on: boolean) => (on ? BigInt(bits) | bit(name) : BigInt(bits) & ~bit(name)).toString();

export const ROLE_GROUPS: [string, string[]][] = [
    ['server', ['ADMINISTRATOR', 'VIEW_CHANNEL', 'MANAGE_CHANNELS', 'MANAGE_ROLES', 'MANAGE_GUILD', 'MANAGE_GUILD_EXPRESSIONS', 'CREATE_GUILD_EXPRESSIONS', 'MANAGE_WEBHOOKS', 'VIEW_AUDIT_LOG', 'VIEW_GUILD_INSIGHTS', 'VIEW_CREATOR_MONETIZATION_ANALYTICS', 'MANAGE_EVENTS', 'CREATE_EVENTS']],
    ['people', ['CREATE_INSTANT_INVITE', 'CHANGE_NICKNAME', 'MANAGE_NICKNAMES', 'KICK_MEMBERS', 'BAN_MEMBERS', 'MODERATE_MEMBERS']],
    ['text', ['SEND_MESSAGES', 'SEND_MESSAGES_IN_THREADS', 'CREATE_PUBLIC_THREADS', 'CREATE_PRIVATE_THREADS', 'EMBED_LINKS', 'ATTACH_FILES', 'ADD_REACTIONS', 'USE_EXTERNAL_EMOJIS', 'USE_EXTERNAL_STICKERS', 'MENTION_EVERYONE', 'MANAGE_MESSAGES', 'PIN_MESSAGES', 'BYPASS_SLOWMODE', 'MANAGE_THREADS', 'READ_MESSAGE_HISTORY', 'SEND_TTS_MESSAGES', 'SEND_VOICE_MESSAGES', 'SEND_POLLS', 'USE_APPLICATION_COMMANDS', 'USE_EXTERNAL_APPS']],
    ['voice', ['CONNECT', 'SPEAK', 'STREAM', 'USE_EMBEDDED_ACTIVITIES', 'USE_SOUNDBOARD', 'USE_EXTERNAL_SOUNDS', 'USE_VAD', 'PRIORITY_SPEAKER', 'MUTE_MEMBERS', 'DEAFEN_MEMBERS', 'MOVE_MEMBERS', 'SET_VOICE_CHANNEL_STATUS', 'REQUEST_TO_SPEAK']],
];
const COMMON = ['VIEW_CHANNEL', 'MANAGE_CHANNELS', 'MANAGE_ROLES', 'MANAGE_WEBHOOKS', 'CREATE_INSTANT_INVITE'];
const TEXT = ROLE_GROUPS[2][1], VOICE = ROLE_GROUPS[3][1];
export const channelPermissions = (type: number | null) => type === null ? [...COMMON, ...TEXT, ...VOICE] : isVoice(type) ? [...COMMON, ...VOICE] : [...COMMON, ...TEXT];

/** Permiso de participar: escribir en los de texto, conectarse en los de voz; en una categoría, los dos. */
const joinBits = (type: number | null) => type === null ? ['SEND_MESSAGES', 'CONNECT'] : isVoice(type) ? ['CONNECT'] : ['SEND_MESSAGES'];
export type Access = 'public' | 'readonly' | 'private';
export function accessOf(list: Overwrite[], everyone: string, type: number | null): Access {
    const deny = list.find(o => o.target === everyone)?.deny ?? '0';
    return has(deny, 'VIEW_CHANNEL') ? 'private' : joinBits(type).every(p => has(deny, p)) ? 'readonly' : 'public';
}
export function withAccess(list: Overwrite[], everyone: string, type: number | null, access: Access): Overwrite[] {
    const own = list.find(o => o.target === everyone) ?? { target: everyone, allow: '0', deny: '0' };
    const names = ['VIEW_CHANNEL', ...joinBits(type)];
    let next = names.reduce((o, p) => ({ ...o, allow: setBit(o.allow, p, false), deny: setBit(o.deny, p, false) }), own);
    if (access === 'private') next = { ...next, deny: setBit(next.deny, 'VIEW_CHANNEL', true) };
    if (access === 'readonly') next = joinBits(type).reduce((o, p) => ({ ...o, deny: setBit(o.deny, p, true) }), next);
    return clean([...list.filter(o => o.target !== everyone), next]);
}
export const clean = (list: Overwrite[]) => list.filter(o => o.allow !== '0' || o.deny !== '0');

// ── Cambios de sitio ───────────────────────────────────────
/** Discord muestra siempre los canales de voz después de los de texto. */
export const settle = (c: DCategory): DCategory => ({ ...c, channels: [...c.channels.filter(x => !isVoice(x.type)), ...c.channels.filter(x => isVoice(x.type))] });
const placed = (ch: DChannel, from: DCategory | undefined, to: DCategory): DChannel =>
    to.key === LOOSE && ch.sync ? { ...ch, sync: false, overwrites: from?.overwrites ?? [] } : ch; // sin categoría no hay de quién tomar los permisos: se queda con los que tenía

/** Pone el canal en una categoría, antes de otro canal o al final. */
export function moveChannel(d: Design, key: string, toCategory: string, before: string | null): Design {
    const from = d.categories.find(c => c.channels.some(x => x.key === key));
    const ch = from?.channels.find(x => x.key === key);
    if (!from || !ch || before === key) return d;
    return {
        ...d, categories: d.categories.map(c => {
            const rest = c.channels.filter(x => x.key !== key);
            if (c.key !== toCategory) return rest.length === c.channels.length ? c : { ...c, channels: rest };
            const at = before ? rest.findIndex(x => x.key === before) : -1;
            const next = [...rest];
            next.splice(at < 0 ? rest.length : at, 0, placed(ch, from, c));
            return settle({ ...c, channels: next });
        }),
    };
}
const shift = <T,>(list: T[], i: number, by: number) => {
    const j = i + by;
    if (i < 0 || j < 0 || j >= list.length) return list;
    const next = [...list];
    [next[i], next[j]] = [next[j], next[i]];
    return next;
};
export const nudgeChannel = (d: Design, category: string, key: string, by: number): Design =>
    ({ ...d, categories: d.categories.map(c => c.key === category ? settle({ ...c, channels: shift(c.channels, c.channels.findIndex(x => x.key === key), by) }) : c) });
/** «Sin categoría» va siempre primero. */
export const nudgeCategory = (d: Design, key: string, by: number): Design => {
    const i = d.categories.findIndex(c => c.key === key);
    return i + by < 1 ? d : { ...d, categories: shift(d.categories, i, by) };
};
export function moveCategory(d: Design, key: string, before: string): Design {
    if (key === before || key === LOOSE) return d;
    const item = d.categories.find(c => c.key === key);
    if (!item) return d;
    const rest = d.categories.filter(c => c.key !== key);
    rest.splice(Math.max(1, rest.findIndex(c => c.key === before)), 0, item);
    return { ...d, categories: rest };
}
/** Los roles fuera del alcance de la persona están arriba y @everyone abajo: el resto se mueve entre medias. */
export function placeRole(d: Design, key: string, index: number, locked: Set<string>): Design {
    const role = d.roles.find(r => r.key === key);
    if (!role || locked.has(key) || key === d.roles[d.roles.length - 1].key) return d;
    const rest = d.roles.filter(r => r.key !== key);
    const min = rest.filter(r => locked.has(r.key)).length;
    rest.splice(Math.min(Math.max(index, min), rest.length - 1), 0, role);
    return { ...d, roles: rest };
}
export const saveChannel = (d: Design, category: string, ch: DChannel): Design => {
    const exists = d.categories.some(c => c.channels.some(x => x.key === ch.key));
    const next = { ...d, categories: d.categories.map(c => ({ ...c, channels: c.channels.map(x => x.key === ch.key ? ch : x) })) };
    if (!exists) return { ...d, categories: d.categories.map(c => c.key === category ? settle({ ...c, channels: [...c.channels, ch] }) : c) };
    return next.categories.find(c => c.key === category)?.channels.some(x => x.key === ch.key) ? next : moveChannel(next, ch.key, category, null);
};
export const removeChannel = (d: Design, key: string): Design => ({ ...d, categories: d.categories.map(c => ({ ...c, channels: c.channels.filter(x => x.key !== key) })) });
/** Al quitar una categoría nueva, sus canales pasan a «Sin categoría» con los permisos que tenían. */
export function removeCategory(d: Design, key: string): Design {
    const gone = d.categories.find(c => c.key === key);
    if (!gone) return d;
    return { ...d, categories: d.categories.filter(c => c.key !== key).map(c => c.key === LOOSE ? settle({ ...c, channels: [...c.channels, ...gone.channels.map(x => placed(x, gone, c))] }) : c) };
}
export function removeRole(d: Design, key: string): Design {
    const drop = (l: Overwrite[]) => l.filter(o => o.target !== key);
    return { ...d, roles: d.roles.filter(r => r.key !== key), categories: d.categories.map(c => ({ ...c, overwrites: drop(c.overwrites), channels: c.channels.map(x => ({ ...x, overwrites: drop(x.overwrites) })) })) };
}

// ── Marcar para borrar ─────────────────────────────────────
// Lo que ya existe en Discord no se quita del borrador: se marca, y se borra al aplicar.
export const markRole = (d: Design, key: string, on: boolean): Design => ({ ...d, roles: d.roles.map(r => r.key === key ? { ...r, delete: on } : r) });
export const markChannel = (d: Design, key: string, on: boolean): Design => ({ ...d, categories: d.categories.map(c => ({ ...c, channels: c.channels.map(x => x.key === key ? { ...x, delete: on } : x) })) });
/** withChannels: también sus canales, menos los que Discord no deja borrar; los que aún eran nuevos se quitan. */
export const markCategory = (d: Design, key: string, withChannels: boolean, required: Set<string>): Design => ({
    ...d, categories: d.categories.map(c => c.key !== key ? c : { ...c, delete: true, channels: withChannels ? c.channels.filter(x => x.id).map(x => ({ ...x, delete: !required.has(x.key) })) : c.channels }),
});
export const unmarkCategory = (d: Design, key: string): Design => ({ ...d, categories: d.categories.map(c => c.key !== key ? c : { ...c, delete: false, channels: c.channels.map(x => ({ ...x, delete: false })) }) });

// ── Qué cambia ─────────────────────────────────────────────
export interface Change { kind: 'role' | 'category' | 'channel'; op: 'create' | 'update' | 'move' | 'delete'; key: string; name: string; fields: string[]; to?: string }
const sameOverwrites = (a: Overwrite[], b: Overwrite[]) => {
    const text = (l: Overwrite[]) => l.map(o => `${o.target}:${o.allow}:${o.deny}`).sort().join('|');
    return text(a) === text(b);
};
const kept = (l: { key: string; delete?: boolean }[]) => l.filter(x => !x.delete).map(x => x.key);
/** Claves que ya estaban y siguen en el mismo grupo, para saber si se reordenó algo sin contar lo añadido. */
const reordered = (a: string[], b: string[]) => { const x = a.filter(k => b.includes(k)), y = b.filter(k => a.includes(k)); return x.join() !== y.join(); };

export function diff(base: Design, d: Design): Change[] {
    const out: Change[] = [];
    const fields = (pairs: [string, unknown, unknown][]) => pairs.filter(([, a, b]) => (a || null) !== (b || null)).map(([n]) => n);
    const roles = new Map(base.roles.map(r => [r.key, r]));
    for (const r of d.roles) {
        const was = roles.get(r.key);
        if (!was) { out.push({ kind: 'role', op: 'create', key: r.key, name: r.name, fields: [] }); continue; }
        if (r.delete) { out.push({ kind: 'role', op: 'delete', key: r.key, name: was.name, fields: [] }); continue; }
        const f = fields([['name', was.name, r.name], ['color', was.color, r.color], ['hoist', was.hoist, r.hoist], ['mentionable', was.mentionable, r.mentionable], ['permissions', was.permissions, r.permissions]]);
        if (f.length) out.push({ kind: 'role', op: 'update', key: r.key, name: r.name, fields: f });
    }
    if (reordered(base.roles.map(r => r.key), kept(d.roles))) out.push({ kind: 'role', op: 'move', key: '', name: '', fields: ['order'] });

    const categories = new Map(base.categories.map(c => [c.key, c]));
    const channels = new Map(base.categories.flatMap(c => c.channels.map(x => [x.key, { x, parent: c.key }] as const)));
    for (const c of d.categories) {
        const was = categories.get(c.key);
        if (!was) out.push({ kind: 'category', op: 'create', key: c.key, name: c.name, fields: [] });
        else if (c.delete) out.push({ kind: 'category', op: 'delete', key: c.key, name: was.name, fields: [] });
        else {
            const f = fields([['name', was.name, c.name]]);
            if (!sameOverwrites(was.overwrites, c.overwrites)) f.push('permissions');
            if (f.length) out.push({ kind: 'category', op: 'update', key: c.key, name: c.name, fields: f });
            if (reordered(was.channels.map(x => x.key), kept(c.channels))) out.push({ kind: 'channel', op: 'move', key: c.key, name: '', fields: ['order'], to: c.key });
        }
        for (const x of c.channels) {
            const old = channels.get(x.key);
            if (!old) { out.push({ kind: 'channel', op: 'create', key: x.key, name: x.name, fields: [], to: c.key }); continue; }
            if (x.delete) { out.push({ kind: 'channel', op: 'delete', key: x.key, name: old.x.name, fields: [] }); continue; }
            const f = fields([['name', old.x.name, x.name], ['type', old.x.type, x.type], ['topic', old.x.topic, x.topic], ['slowmode', old.x.slowmode, x.slowmode]]);
            if (old.x.sync !== x.sync || !sameOverwrites(old.x.overwrites, x.overwrites)) f.push('permissions');
            if (f.length) out.push({ kind: 'channel', op: 'update', key: x.key, name: x.name, fields: f });
            if (old.parent !== c.key) out.push({ kind: 'channel', op: 'move', key: x.key, name: x.name, fields: x.sync ? ['inherits'] : [], to: c.key });
        }
    }
    if (reordered(base.categories.map(c => c.key), kept(d.categories))) out.push({ kind: 'category', op: 'move', key: '', name: '', fields: ['order'] });
    return out;
}
