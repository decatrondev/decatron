// Revisión de compatibilidad. Pura: recibe las fichas ya leídas y dice qué va mal.
// block = el juego no abrirá; warn = puede que algo no funcione.
import { fitsFabric, fitsMaven } from './versions';
import type { ModInfo, Rule } from './jar';
import type { Loader } from '../types';

export type ProblemCode = 'needs' | 'version' | 'breaks' | 'duplicate' | 'mc' | 'mc_maybe' | 'loader' | 'conflicts' | 'wrong_loader' | 'other_mc' | 'needs_maybe';
export interface Problem { level: 'block' | 'warn'; code: ProblemCode; mod: string; other?: string; need?: string; has?: string }

export interface CheckMod {
    key: string; title: string; serverOnly: boolean; /** null: no se pudo leer su ficha. */ infos: ModInfo[] | null; /** Mods que lleva dentro, si ya se leyeron. */ inner?: ModInfo[];
    modrinth?: { projectId: string; gameVersions: string[]; loaders: string[]; deps: { projectId: string; type: string; title: string }[] };
}
export interface CheckTarget { mc: string; loader: Loader; loaderVersion: string }

/** Qué fichas lee cada loader. NeoForge para 1.20.1 todavía usaba la de Forge. */
const PLATFORMS: Record<Loader, (mc: string) => string[]> = {
    vanilla: () => [], fabric: () => ['fabric'], quilt: () => ['quilt', 'fabric'], forge: () => ['forge'],
    neoforge: mc => (/^1\.20(\.[1-4])?$/.test(mc) ? ['neoforge', 'forge'] : ['neoforge']),
};
const LOADER_IDS: Record<string, Loader> = { fabricloader: 'fabric', 'fabric-loader': 'fabric', quilt_loader: 'quilt', forge: 'forge', neoforge: 'neoforge' };
/** Vienen con el juego o con el loader. */
const BUILT_IN = new Set(['java', 'mixinextras', 'javafml', 'lowcodefml', 'mcp', 'quilted_loader']);

/** Forge y NeoForge dan por buenas además estas versiones (VersionSupportMatrix, en su propio código). */
const ALSO: Record<string, { mc?: string; loader?: string }> = {
    'neoforge 1.21.1': { mc: '1.21', loader: '21.0.166' }, 'neoforge 1.21.8': { mc: '1.21.7', loader: '21.7.26-beta' }, 'forge 1.20.1': { loader: '47.1.79' },
};
const fits = (version: string, r: Rule) => (r.kind === 'fabric' ? fitsFabric(version, r.range) : fitsMaven(version, r.range[0] ?? ''));
/** «*» y vacío no dicen nada a una persona. */
const show = (r: Rule) => r.range.filter(x => x && x !== '*').join(' / ') || undefined;
/** Forge pasa los ids a minúsculas; en Fabric, «fabric» y «fabric-api» son lo mismo. */
const norm = (id: string) => { const x = id.toLowerCase(); return x === 'fabric' ? 'fabric-api' : x; };

/** La ficha que usará este loader, o null si el mod es de otro. */
export function active(m: CheckMod, t: CheckTarget): ModInfo[] | null {
    if (!m.infos) return null;
    for (const p of PLATFORMS[t.loader](t.mc)) { const found = m.infos.filter(i => i.platform === p); if (found.length) return found; }
    return [];
}

export function check(mods: CheckMod[], t: CheckTarget): { problems: Problem[]; /** Hace falta leer los mods que van dentro de otros para estar seguros. */ unsure: boolean } {
    const problems: Problem[] = [], list = mods.filter(m => !m.serverOnly).map(m => ({ m, infos: active(m, t) }));
    const here = new Map<string, { version: string | null; title: string }[]>();
    const put = (id: string, version: string | null, title: string) => { const k = norm(id); here.set(k, [...(here.get(k) ?? []), { version, title }]); };
    for (const { m, infos } of list) {
        for (const i of infos ?? []) { if (i.serverOnly) continue; put(i.id, i.version, i.name); i.provides.forEach(p => put(p.id, p.version, i.name)); }
        for (const i of m.inner ?? []) if (PLATFORMS[t.loader](t.mc).includes(i.platform)) { put(i.id, i.version, i.name); i.provides.forEach(p => put(p.id, p.version, i.name)); }
    }
    const projects = new Map(list.flatMap(({ m }) => (m.modrinth ? [[m.modrinth.projectId, m.title] as const] : [])));
    const connector = here.has('connector') || here.has('connectormod');
    const also = ALSO[`${t.loader} ${t.mc}`] ?? {};
    let unsure = false;
    const inner = mods.every(m => m.inner);

    const byId = new Map<string, string[]>();
    for (const { m, infos } of list) {
        if (infos && infos.length === 0 && m.infos!.length > 0) {
            // Con Sinytra Connector, los mods de Fabric también sirven en Forge y NeoForge
            if (!(connector && m.infos!.some(i => i.platform === 'fabric'))) problems.push({ level: 'warn', code: 'wrong_loader', mod: m.title, need: [...new Set(m.infos!.map(i => i.platform))].join(', ') });
            continue;
        }
        let mcSaid = false;
        for (const i of infos ?? []) {
            if (i.serverOnly) continue;
            byId.set(norm(i.id), [...(byId.get(norm(i.id)) ?? []), m.title]);
            for (const r of i.needs) {
                const id = norm(r.id);
                if (id === 'minecraft') {
                    if (fits(t.mc, r) === false && !(also.mc && fits(also.mc, r))) {
                        // Hecho para una versión hermana (1.20 en 1.20.1): a veces abre
                        const family = t.mc.split('.').slice(0, 2).join('.'), last = Number(t.mc.split('.')[2] ?? 0);
                        const near = r.kind === 'maven' && Array.from({ length: last }, (_, n) => (n ? `${family}.${n}` : family)).some(v => fits(v, r) === true);
                        problems.push({ level: near ? 'warn' : 'block', code: near ? 'mc_maybe' : 'mc', mod: i.name, need: show(r), has: t.mc });
                    }
                    // Lo que dice su propia ficha vale más que la lista de Modrinth, que a veces está incompleta
                    if (show(r)) mcSaid = true;
                    continue;
                }
                if (LOADER_IDS[id]) {
                    // Quilt se presenta como Fabric con otra numeración, y un mod de Connector pide el loader de Fabric: ahí no se opina
                    if (LOADER_IDS[id] === t.loader && t.loaderVersion && fits(t.loaderVersion, r) === false && !(also.loader && fits(also.loader, r))) problems.push({ level: 'block', code: 'loader', mod: i.name, other: t.loader, need: show(r), has: t.loaderVersion });
                    continue;
                }
                if (BUILT_IN.has(id)) continue;
                const found = here.get(id);
                if (!found) {
                    if (!inner) unsure = true;
                    problems.push({ level: 'block', code: 'needs', mod: i.name, other: r.id, need: show(r) });
                } else {
                    const all = found.map(f => (f.version == null ? null : fits(f.version, r)));
                    if (all.every(x => x === false)) {
                        if (!inner) unsure = true;
                        problems.push({ level: 'block', code: 'version', mod: i.name, other: found[0].title, need: show(r), has: found[0].version ?? undefined });
                    }
                }
            }
            const clash = (rs: Rule[], level: 'block' | 'warn', code: ProblemCode) => {
                for (const r of rs) {
                    if (norm(r.id) === norm(i.id)) continue;
                    if (norm(r.id) === 'minecraft') {
                        if (level === 'block' && !mcSaid && show(r) && fits(t.mc, r) === true) { problems.push({ level, code: 'mc', mod: i.name, has: t.mc }); mcSaid = true; }
                        continue;
                    }
                    const hit = (here.get(norm(r.id)) ?? []).find(f => !show(r) || (f.version != null && fits(f.version, r) === true));
                    if (hit) problems.push({ level, code, mod: i.name, other: hit.title, need: show(r), has: hit.version ?? undefined });
                }
            };
            clash(i.breaks, 'block', 'breaks');
            clash(i.conflicts, 'warn', 'conflicts');
        }
        const mr = m.modrinth;
        if (!mr) continue;
        for (const d of mr.deps) {
            const other = projects.get(d.projectId);
            if (d.type === 'incompatible' && other && !problems.some(p => (p.code === 'breaks' || p.code === 'conflicts') && [m.title, other].includes(p.mod))) problems.push({ level: 'warn', code: 'conflicts', mod: m.title, other });
            // Con la ficha leída ya se sabe mejor; sin ella solo queda lo que dice Modrinth
            if (d.type === 'required' && !other && infos == null) problems.push({ level: 'warn', code: 'needs_maybe', mod: m.title, other: d.title });
        }
        if (!mcSaid && mr.gameVersions.length && !mr.gameVersions.includes(t.mc)) problems.push({ level: 'warn', code: 'other_mc', mod: m.title, need: mr.gameVersions.slice(-4).join(', '), has: t.mc });
        if (infos == null && mr.loaders.length && !mr.loaders.includes(t.loader) && !(t.loader === 'quilt' && mr.loaders.includes('fabric'))) problems.push({ level: 'warn', code: 'wrong_loader', mod: m.title, need: mr.loaders.join(', ') });
    }
    for (const [, titles] of byId) {
        // Los loaders se quedan con el más nuevo, pero casi siempre es un descuido
        if (titles.length > 1) problems.push({ level: 'warn', code: 'duplicate', mod: titles[0] });
    }
    const seen = new Set<string>();
    const out = problems.filter(p => { const k = [p.code, p.mod, p.other].join('|'); return !seen.has(k) && !!seen.add(k); });
    return { problems: out.sort((a, b) => (a.level === b.level ? 0 : a.level === 'block' ? -1 : 1)), unsure };
}
