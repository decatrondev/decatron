import { bit, LIMITS, LOOSE, channelCount, newKey, settle, withAccess, type DCategory, type DChannel, type Design, type DRole, type Overwrite } from './model';

// Plantillas del diseñador: solo añaden al borrador, nunca quitan. Los nombres salen de discordmanage.json (templates.names).
type Access = 'public' | 'readonly' | 'private';
interface TChannel { name: string; n?: number; type?: number; /** Tipo si el servidor es de comunidad. */ community?: number }
interface TCategory { name: string; n?: number; access: Access; /** Roles que participan (solo lectura) o que lo ven (privada). */ roles?: string[]; channels: TChannel[] }
interface TRole { id: string; name: string; n?: number; color: string; permissions?: string[] }
interface Template { roles: TRole[]; categories: TCategory[] }

export const TEMPLATES = ['basic', 'streamer', 'teams'] as const;
export type TemplateId = typeof TEMPLATES[number];
export const TEAMS = { min: 2, max: 12, start: 4 };

const VOICE = 2, NEWS = 5;
const MODERATE = ['MANAGE_MESSAGES', 'MANAGE_THREADS', 'KICK_MEMBERS', 'MODERATE_MEMBERS', 'MUTE_MEMBERS', 'MOVE_MEMBERS'];
const mod: TRole = { id: 'mod', name: 'mod', color: '#4caf7d', permissions: MODERATE };
const info = (roles: string[], ...more: TChannel[]): TCategory => ({ name: 'info', access: 'readonly', roles, channels: [{ name: 'rules' }, { name: 'news', community: NEWS }, ...more] });

function template(id: TemplateId, teams: number): Template {
    if (id === 'basic') return {
        roles: [mod],
        categories: [info(['mod']), { name: 'chat', access: 'public', channels: [{ name: 'general' }, { name: 'pictures' }] },
            { name: 'voice', access: 'public', channels: [{ name: 'room', n: 1, type: VOICE }, { name: 'room', n: 2, type: VOICE }] }],
    };
    if (id === 'streamer') return {
        roles: [mod, { id: 'subs', name: 'subs', color: '#9b6bd6' }],
        categories: [info(['mod'], { name: 'live' }), { name: 'community', access: 'public', channels: [{ name: 'general' }, { name: 'intros' }, { name: 'clips' }, { name: 'ideas' }] },
            { name: 'subs', access: 'private', roles: ['mod', 'subs'], channels: [{ name: 'subsChat' }, { name: 'subsVoice', type: VOICE }] },
            { name: 'voice', access: 'public', channels: [{ name: 'room', n: 1, type: VOICE }, { name: 'room', n: 2, type: VOICE }] }],
    };
    const list = Array.from({ length: teams }, (_, i) => i + 1);
    return {
        roles: [{ id: 'staff', name: 'staff', color: '#3161d8', permissions: MODERATE }, ...list.map(n => ({ id: `team${n}`, name: 'team', n, color: '#99aab5' }))],
        categories: [info(['staff'], { name: 'results' }), { name: 'staff', access: 'private', roles: ['staff'], channels: [{ name: 'staffChat' }, { name: 'staffVoice', type: VOICE }] },
            { name: 'chat', access: 'public', channels: [{ name: 'general' }, { name: 'findTeam' }, { name: 'waiting', type: VOICE }] },
            ...list.map((n): TCategory => ({ name: 'team', n, access: 'private', roles: ['staff', `team${n}`], channels: [{ name: 'teamChat', n }, { name: 'teamVoice', n, type: VOICE }] }))],
    };
}

export interface Preview { categories: DCategory[]; /** Canales sin categoría: solo en plantillas propias. */ loose?: DChannel[]; roles: DRole[]; /** Roles del servidor con el mismo nombre: se usan esos. */ reused: DRole[] }
type Names = (key: string, n?: number) => string;
const same = (a: string, b: string) => a.trim().toLowerCase() === b.trim().toLowerCase();

/** Lo que añadiría la plantilla a este borrador. */
export function build(d: Design, id: TemplateId, teams: number, names: Names): Preview {
    const t = template(id, teams), everyone = d.roles[d.roles.length - 1].key;
    const keys = new Map<string, string>(), roles: DRole[] = [], reused: DRole[] = [];
    for (const r of t.roles) {
        const name = names(r.name, r.n), found = d.roles.find(x => !x.delete && x.key !== everyone && same(x.name, name));
        if (found) { keys.set(r.id, found.key); reused.push(found); continue; }
        const role: DRole = { key: newKey(), name, color: r.color, hoist: true, mentionable: false, managed: false, permissions: (r.permissions ?? []).reduce((v, p) => v | bit(p), 0n).toString() };
        keys.set(r.id, role.key); roles.push(role);
    }
    const categories = t.categories.map((c): DCategory => {
        const allow = bit(c.access === 'private' ? 'VIEW_CHANNEL' : 'SEND_MESSAGES').toString();
        const overwrites: Overwrite[] = [...withAccess([], everyone, null, c.access), ...(c.roles ?? []).map(r => ({ target: keys.get(r)!, allow, deny: '0' }))];
        const channels = c.channels.map((x): DChannel => ({ key: newKey(), name: names(x.name, x.n), type: d.community ? x.community ?? x.type ?? 0 : x.type ?? 0, topic: null, slowmode: 0, sync: true, overwrites: [] }));
        return { key: newKey(), name: names(c.name === 'team' || c.name === 'staff' || c.name === 'subs' ? `cat_${c.name}` : c.name, c.n), overwrites, channels };
    });
    return { categories, roles, reused };
}

/** Lo marcado para borrar también cuenta: ocupa sitio hasta que se borra. */
export const fits = (d: Design, p: Preview) =>
    channelCount(d) + p.categories.reduce((n, c) => n + 1 + c.channels.length, p.loose?.length ?? 0) <= LIMITS.channels && d.roles.length + p.roles.length <= LIMITS.roles;

export const add = (d: Design, p: Preview): Design => ({ ...d, categories: [...d.categories.map(c => c.key === LOOSE && p.loose?.length ? settle({ ...c, channels: [...c.channels, ...p.loose] }) : c), ...p.categories], roles: [...d.roles.slice(0, -1), ...p.roles, d.roles[d.roles.length - 1]] });

/** Empezar de cero: marca todo lo que se puede borrar. Lo nuevo del borrador y lo que Discord protege se queda. */
export const markAll = (d: Design, locked: Set<string>, required: Set<string>): Design => ({
    ...d,
    roles: d.roles.map((r, i) => r.id && !r.managed && !locked.has(r.key) && i < d.roles.length - 1 ? { ...r, delete: true } : r),
    categories: d.categories.map(c => ({ ...c, delete: c.delete || (!!c.id && c.channels.every(x => x.id)), channels: c.channels.map(x => x.id && !required.has(x.key) ? { ...x, delete: true } : x) })),
});
