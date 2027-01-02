// La ficha de un mod: quién es, qué necesita y con qué no funciona. La escribe su autor dentro del .jar.
import { openZip, fromBlob, readEntry, readText, type Source, type Zip } from './zip';
import type { Loader } from '../types';

export interface Rule { id: string; kind: 'fabric' | 'maven'; range: string[] }
export interface ModInfo {
    platform: Exclude<Loader, 'vanilla'>; id: string; name: string; version: string | null; provides: { id: string; version: string | null }[];
    needs: Rule[]; breaks: Rule[]; conflicts: Rule[]; /** Solo se carga en el servidor. */ serverOnly: boolean;
}
export interface JarInfo { mods: ModInfo[]; /** Otros mods que lleva dentro, por su ruta en el .jar. */ inner: string[] }

const words = (v: unknown): string[] => (Array.isArray(v) ? v.filter(x => typeof x === 'string') : typeof v === 'string' ? [v] : []);
const rules = (v: unknown): Rule[] => Object.entries(v && typeof v === 'object' ? v : {}).map(([id, r]) => ({ id, kind: 'fabric', range: words(r) }));

/** Fabric acepta saltos de línea dentro de un texto; JSON.parse, no. */
export function looseJson(text: string): unknown {
    try { return JSON.parse(text); } catch { /* se intenta escapándolos */ }
    return JSON.parse(text.replace(/"(?:[^"\\]|\\[\s\S])*"/g, s => s.replace(/\n/g, '\\n').replace(/\r/g, '').replace(/\t/g, '\\t')));
}

export function readFabric(text: string): ModInfo | null {
    const j = looseJson(text) as Record<string, unknown>;
    if (!j || typeof j.id !== 'string') return null;
    const version = typeof j.version === 'string' ? j.version : null;
    return {
        platform: 'fabric', id: j.id, name: typeof j.name === 'string' ? j.name : j.id, version, provides: words(j.provides).map(id => ({ id, version })),
        needs: rules(j.depends), breaks: rules(j.breaks), conflicts: rules(j.conflicts), serverOnly: j.environment === 'server',
    };
}

/** Quilt: solo lo que se puede comprobar con seguridad. */
export function readQuilt(text: string): ModInfo | null {
    const q = (looseJson(text) as { quilt_loader?: Record<string, unknown> })?.quilt_loader;
    if (!q || typeof q.id !== 'string') return null;
    const version = typeof q.version === 'string' ? q.version : null;
    const list = (v: unknown): Rule[] => (Array.isArray(v) ? v : []).flatMap(d => {
        if (typeof d === 'string') return [{ id: d.split(':').pop()!, kind: 'fabric' as const, range: [] }];
        if (!d || typeof d.id !== 'string' || d.optional || d.unless) return [];
        return [{ id: d.id.split(':').pop()!, kind: 'fabric' as const, range: words(d.versions) }];
    });
    const provides = (Array.isArray(q.provides) ? q.provides : []).map(p => (typeof p === 'string' ? { id: p, version } : { id: String(p?.id ?? ''), version: p?.version ?? version }));
    const name = (q.metadata as { name?: unknown } | undefined)?.name;
    return { platform: 'quilt', id: q.id, name: typeof name === 'string' ? name : q.id, version, provides, needs: list(q.depends), breaks: list(q.breaks), conflicts: [], serverOnly: false };
}

type Table = Record<string, string | boolean>;
/** Lo justo de TOML para mods.toml: tablas y valores sueltos. Lo que no entiende lo salta. */
export function readToml(text: string): { top: Table; tables: { path: string; values: Table }[] } {
    const top: Table = {}, tables: { path: string; values: Table }[] = [];
    let now = top;
    const re = /^[ \t]*(?:\[\[?[ \t]*([^\]\n]+?)[ \t]*\]\]?|("?[\w.-]+"?)[ \t]*=[ \t]*(?:'''([\s\S]*?)'''|"""([\s\S]*?)"""|"((?:[^"\\\n]|\\.)*)"|'([^'\n]*)'|(true|false)|([^\n#]*)))/gm;
    for (let m = re.exec(text); m; m = re.exec(text)) {
        if (m[1] != null) { now = {}; tables.push({ path: m[1].replace(/["'\s]/g, ''), values: now }); continue; }
        const key = m[2].replace(/"/g, '');
        now[key] = m[7] != null ? m[7] === 'true' : m[3] ?? m[4] ?? m[5]?.replace(/\\(.)/g, '$1') ?? m[6] ?? (m[8] ?? '').trim();
    }
    return { top, tables };
}

const str = (v: string | boolean | undefined) => (typeof v === 'string' ? v : '');

export function readForge(text: string, platform: 'forge' | 'neoforge', jarVersion: string | null): ModInfo[] {
    const { tables } = readToml(text);
    return tables.filter(t => t.path === 'mods' && str(t.values.modId)).map(t => {
        const id = str(t.values.modId), raw = str(t.values.version), info: ModInfo = {
            platform, id, name: str(t.values.displayName) || id, version: raw.includes('${') ? jarVersion : raw || null, provides: [], needs: [], breaks: [], conflicts: [], serverOnly: false,
        };
        for (const d of tables.filter(x => x.path.toLowerCase() === `dependencies.${id}`.toLowerCase())) {
            const other = str(d.values.modId), type = (str(d.values.type) || (d.values.mandatory === true ? 'required' : 'optional')).toLowerCase();
            if (!other || str(d.values.side).toUpperCase() === 'SERVER') continue;
            const rule: Rule = { id: other, kind: 'maven', range: [str(d.values.versionRange)] };
            if (type === 'required') info.needs.push(rule);
            else if (type === 'incompatible') info.breaks.push(rule);
            else if (type === 'discouraged') info.conflicts.push(rule);
        }
        return info;
    });
}

async function readOpen(zip: Zip): Promise<JarInfo> {
    const find = (name: string) => zip.entries.find(e => e.name === name), mods: ModInfo[] = [];
    const get = async (name: string, work: (text: string) => void) => { const e = find(name); if (e) { const text = await readText(zip, e); try { work(text); } catch { /* ficha rota: como si no la tuviera */ } } };
    await get('fabric.mod.json', t => { const m = readFabric(t); if (m) mods.push(m); });
    await get('quilt.mod.json', t => { const m = readQuilt(t); if (m) mods.push(m); });
    let jarVersion: string | null = null;
    const forge = find('META-INF/mods.toml') ?? find('META-INF/neoforge.mods.toml');
    if (forge) await get('META-INF/MANIFEST.MF', t => { jarVersion = /^Implementation-Version:\s*(.+?)\s*$/m.exec(t)?.[1] ?? null; });
    await get('META-INF/mods.toml', t => mods.push(...readForge(t, 'forge', jarVersion)));
    await get('META-INF/neoforge.mods.toml', t => mods.push(...readForge(t, 'neoforge', jarVersion)));
    return { mods, inner: zip.entries.filter(e => /^META-INF\/(jars|jarjar)\/[^/]+\.jar$/.test(e.name)).map(e => e.name) };
}

export async function readJar(source: Source): Promise<JarInfo> { return readOpen(await openZip(source)); }

/** Los mods que van dentro de otro, hasta tres niveles. */
export async function readInner(source: Source, depth = 3): Promise<ModInfo[]> {
    const zip = await openZip(source), out: ModInfo[] = [];
    for (const e of zip.entries.filter(x => /^META-INF\/(jars|jarjar)\/[^/]+\.jar$/.test(x.name))) {
        try {
            const inside = fromBlob(new Blob([(await readEntry(zip, e, 64 * 1024 * 1024)) as BlobPart])), info = await readJar(inside);
            out.push(...info.mods);
            if (depth > 1 && info.inner.length) out.push(...await readInner(inside, depth - 1));
        } catch { /* uno roto no impide leer los demás */ }
    }
    return out;
}
