// El paquete del streamer: se lee en el navegador, se cambia cada mod por su dirección en Modrinth y se arma un .mrpack liviano.
import { check, type CheckMod, type CheckTarget, type Problem } from './check';
import { readInner, readJar } from './jar';
import { each, fromBlob, fromUrl, openZip, readEntry, readText, sha, writeZip, type Source, type Zip, type ZipEntry, type ZipInput } from './zip';
import type { Loader } from '../types';

/** Lo que responde el bot por cada huella que Modrinth conoce. */
export interface Found {
    projectId: string; versionId: string; title: string; url: string; fileName: string; size: number; sha512: string; client: string; server: string;
    gameVersions: string[]; loaders: string[]; deps: { projectId: string; type: string; title: string }[];
}
export type Lookup = (hashes: string[]) => Promise<Record<string, Found>>;

export type Origin = 'modrinth' | 'own' | 'missing';
export interface PackFile {
    path: string; sha1: string; size: number; origin: Origin; title: string; found?: Found; env?: { client?: string; server?: string }; sha512?: string; url?: string;
    /** El archivo, si vino en el paquete. */ source?: Source; input?: { zip: Zip; entry: ZipEntry } | { bytes: Uint8Array };
}
export interface Extra { path: string; size: number; side: 'overrides' | 'client-overrides'; input: { zip: Zip; entry: ZipEntry } }
export interface PackDraft {
    name: string; mc: string; loader: Loader; loaderVersion: string; files: PackFile[]; extras: Extra[];
    /** Carpetas y archivos que no se incluyen. */ skipped: string[]; checks: Map<string, CheckMod>; problems: Problem[]; /** Mods cuya ficha no se pudo leer. */ unread: number;
}
export type Step = { step: 'open' | 'search' | 'check'; done?: number; total?: number };

export class PackError extends Error { code: string; constructor(code: string) { super(code); this.code = code; } }

const HASHED = /^(mods|resourcepacks|shaderpacks)\/[^/]+\.(jar|zip)$/i;
export const isMod = (path: string) => /^mods\/.+\.jar$/i.test(path);
/** De una instancia entera solo se toma esto: el resto es de quien la usa (mundos, capturas, cuentas, chats). */
const FROM_INSTANCE = new Set(['mods', 'config', 'defaultconfigs', 'kubejs', 'scripts', 'resourcepacks', 'shaderpacks', 'global_packs', 'global_data_packs', 'global_resource_packs', 'datapacks', 'openloader', 'tacz', 'patchouli_books']);
/** Nunca viajan, aunque estén en un .mrpack. */
const PRIVATE = new Set(['saves', 'screenshots', 'logs', 'crash-reports', 'backups', 'backup', 'schematics', 'journeymap', 'xaero', 'xaeroworldmap', 'xaerowaypoints', 'replay_recordings', 'replay_videos', 'downloads', 'automodpack', 'essential',
    'servers.dat', 'servers.dat_old', 'usercache.json', 'usernamecache.json', 'command_history.txt', 'launcher_profiles.json', 'launcher_accounts.json', 'realms_persistence.json', '.mixin.out', '.cache', '.fabric', '.quilt', '.decatron']);
/** Programas: no van en un paquete de Minecraft. */
const PROGRAM = /\.(exe|dll|so|dylib|bat|cmd|com|scr|msi|ps1|psm1|sh|vbs|vbe|wsf|hta|lnk|pif|reg|cpl|class|app|dmg|pkg|deb|rpm|appimage|py)$/i;

/** Sin la extensión ni los códigos de color de Minecraft (§l). */
const title = (path: string) => path.split('/').pop()!.replace(/\.(jar|zip)$/i, '').replace(/§./g, '').trim() || path;
const safe = (p: string) => p.length > 0 && p.length <= 240 && !p.startsWith('/') && !/[\u0000-\u001f:*?"<>|\\]/.test(p) && p.split('/').every(x => x && x !== '.' && x !== '..' && !/[. ]$/.test(x));
const LOADER_KEYS: Record<string, Loader> = { 'fabric-loader': 'fabric', 'quilt-loader': 'quilt', forge: 'forge', neoforge: 'neoforge' };
const MMC_KEYS: Record<string, Loader> = { 'net.fabricmc.fabric-loader': 'fabric', 'org.quiltmc.quilt-loader': 'quilt', 'net.minecraftforge': 'forge', 'net.neoforged': 'neoforge' };
export const MAX_ENTRIES = 9000;

/** ¿Va en el paquete? null = sí; si no, con qué nombre se muestra lo que queda fuera ('' = no hace falta decirlo). */
function leftOut(path: string, instance: boolean): string | null {
    const top = path.split('/')[0], low = top.toLowerCase();
    if (PRIVATE.has(low)) return top;
    if (instance && !FROM_INSTANCE.has(low)) return top;
    if (PROGRAM.test(path)) return path;
    if (low === 'mods') return isMod(path) ? null : /\.(disabled|index|toml|txt|json)$/i.test(path) || path.startsWith('mods/.') ? '' : path;
    return /\.jar$/i.test(path) ? path : null;
}

interface Opened { name: string; mc: string; loader: Loader; loaderVersion: string; files: PackFile[]; extras: Extra[]; skipped: Set<string>; loose: Extra[] }

async function open(file: Blob, fileName: string): Promise<Opened> {
    let zip: Zip;
    try { zip = await openZip(fromBlob(file)); } catch { throw new PackError('pack_unreadable'); }
    const has = (n: string) => zip.entries.find(e => e.name === n);
    const out: Opened = { name: fileName.replace(/\.(mrpack|zip)$/i, ''), mc: '', loader: 'vanilla', loaderVersion: '', files: [], extras: [], skipped: new Set(), loose: [] };
    const json = async (e: ZipEntry) => { try { return JSON.parse(await readText(zip, e, 8 * 1024 * 1024)); } catch { throw new PackError('pack_unreadable'); } };
    const index = has('modrinth.index.json');
    const roots: { prefix: string; side: Extra['side']; instance: boolean }[] = [];
    if (index) {
        const j = await json(index);
        if (j?.game !== 'minecraft' || !j.dependencies) throw new PackError('pack_unreadable');
        out.name = String(j.name ?? out.name);
        out.mc = String(j.dependencies.minecraft ?? '');
        for (const [k, l] of Object.entries(LOADER_KEYS)) if (j.dependencies[k]) { out.loader = l; out.loaderVersion = String(j.dependencies[k]); }
        for (const f of Array.isArray(j.files) ? j.files : []) {
            const path = String(f?.path ?? ''), sha1 = String(f?.hashes?.sha1 ?? '').toLowerCase();
            if (!safe(path) || !/^[0-9a-f]{40}$/.test(sha1)) throw new PackError('pack_unreadable');
            const why = leftOut(path, false);
            if (why != null) { if (why) out.skipped.add(why); continue; }
            const url = (Array.isArray(f.downloads) ? f.downloads : []).find((u: unknown) => typeof u === 'string' && u.startsWith('https://cdn.modrinth.com/data/'));
            out.files.push({ path, sha1, sha512: String(f.hashes.sha512 ?? '').toLowerCase(), size: Number(f.fileSize) || 0, env: f.env, url, origin: url ? 'modrinth' : 'missing', title: title(path) });
        }
        roots.push({ prefix: 'overrides/', side: 'overrides', instance: false }, { prefix: 'client-overrides/', side: 'client-overrides', instance: false });
    } else if (has('manifest.json') && zip.entries.some(e => e.name.startsWith('overrides/'))) throw new PackError('pack_curseforge');
    else {
        const mmc = zip.entries.find(e => /^([^/]+\/)?mmc-pack\.json$/.test(e.name));
        if (!mmc) throw new PackError('pack_unknown');
        const root = mmc.name.slice(0, -'mmc-pack.json'.length), cfg = has(`${root}instance.cfg`);
        if (cfg) out.name = /^name=(.+)$/m.exec(await readText(zip, cfg))?.[1].trim() || out.name;
        for (const c of (await json(mmc))?.components ?? []) {
            if (c?.uid === 'net.minecraft') out.mc = String(c.version ?? '');
            else if (MMC_KEYS[c?.uid]) { out.loader = MMC_KEYS[c.uid]; out.loaderVersion = String(c.version ?? ''); }
        }
        const game = ['.minecraft/', 'minecraft/'].map(d => root + d).find(d => zip.entries.some(e => e.name.startsWith(d)));
        if (!game) throw new PackError('pack_empty');
        roots.push({ prefix: game, side: 'overrides', instance: true });
    }
    if (!/^\d+\.\d+(\.\d+)?$/.test(out.mc)) throw new PackError('pack_version');
    if (out.loader === 'vanilla') throw new PackError('pack_no_loader');
    for (const { prefix, side, instance } of roots) {
        for (const e of zip.entries) {
            if (e.dir || !e.name.startsWith(prefix)) continue;
            const path = e.name.slice(prefix.length), why = e.link || !safe(path) ? path : leftOut(path, instance);
            if (why != null) { if (why) out.skipped.add(why); continue; }
            (HASHED.test(path) || isMod(path) ? out.loose : out.extras).push({ path, size: e.size, side, input: { zip, entry: e } });
        }
    }
    if (out.files.length + out.extras.length + out.loose.length > MAX_ENTRIES) throw new PackError('pack_too_many');
    return out;
}

/** Una carpeta con muchos archivos fuera se nombra una sola vez. */
const group = (paths: Set<string>) => [...new Set([...paths].map(p => { const x = p.split('/'); return x.length > 2 ? `${x[0]}/${x[1]}/…` : p; }))].sort();

const targetOf = (d: Pick<PackDraft, 'mc' | 'loader' | 'loaderVersion'>): CheckTarget => ({ mc: d.mc, loader: d.loader, loaderVersion: d.loaderVersion });
const sourceOf = (f: PackFile, signal?: AbortSignal) => f.source ?? (f.url && f.size ? fromUrl(f.url, f.size, signal) : null);

function settle(f: PackFile, hit: Found | undefined) {
    if (hit) Object.assign(f, { origin: 'modrinth', found: hit, title: hit.title, url: hit.url, size: hit.size, sha512: hit.sha512, env: f.env ?? { client: hit.client === 'unsupported' ? 'unsupported' : 'required', server: hit.server === 'unsupported' ? 'unsupported' : 'required' } });
    else if (f.input && !f.url) f.origin = 'own';
}

/** Lee las fichas que falten y revisa. Lo ya leído no se vuelve a pedir. */
async function review(d: PackDraft, onStep: (s: Step) => void, signal?: AbortSignal) {
    const mods = d.files.filter(f => isMod(f.path)), todo = mods.filter(f => !d.checks.has(f.sha1));
    let done = 0;
    onStep({ step: 'check', done, total: todo.length });
    await each(todo, 8, async f => {
        const source = sourceOf(f, signal);
        let infos: CheckMod['infos'] = null, inner: CheckMod['inner'];
        try { if (source) { const info = await readJar(source); infos = info.mods; if (!info.inner.length) inner = []; } } catch { signal?.throwIfAborted(); }
        d.checks.set(f.sha1, {
            key: f.sha1, title: infos?.[0]?.name ?? f.title, serverOnly: f.env?.client === 'unsupported', infos, inner: infos == null ? [] : inner,
            modrinth: f.found && { projectId: f.found.projectId, gameVersions: f.found.gameVersions, loaders: f.found.loaders, deps: f.found.deps },
        });
        onStep({ step: 'check', done: ++done, total: todo.length });
    });
    const run = () => check(mods.map(f => d.checks.get(f.sha1)!), targetOf(d));
    let result = run();
    if (result.unsure) {
        // Lo que parece faltar puede venir dentro de otro mod: ahí sí se abren los que llevan mods dentro
        const deep = mods.filter(f => !d.checks.get(f.sha1)!.inner);
        done = 0;
        await each(deep, 6, async f => {
            const source = sourceOf(f, signal), m = d.checks.get(f.sha1)!;
            try { m.inner = source ? await readInner(source) : []; } catch { signal?.throwIfAborted(); m.inner = []; }
            onStep({ step: 'check', done: ++done, total: deep.length });
        });
        result = run();
    }
    d.problems = result.problems;
    d.unread = mods.filter(f => f.origin !== 'missing' && d.checks.get(f.sha1)!.infos == null).length;
}

/** `name` llega del archivo; `lookup` pregunta por las huellas a Modrinth a través del bot. */
export async function readPack(file: Blob, name: string, lookup: Lookup, onStep: (s: Step) => void, signal?: AbortSignal): Promise<PackDraft> {
    onStep({ step: 'open' });
    const o = await open(file, name);
    const d: PackDraft = { name: o.name.slice(0, 80), mc: o.mc, loader: o.loader, loaderVersion: o.loaderVersion, files: o.files, extras: o.extras, skipped: group(o.skipped), checks: new Map(), problems: [], unread: 0 };
    let done = 0;
    await each(o.loose, 4, async x => {
        const bytes = await readEntry(x.input.zip, x.input.entry), source = fromBlob(new Blob([bytes as BlobPart]));
        d.files.push({ path: x.path, sha1: await sha('SHA-1', bytes), size: bytes.length, origin: 'own', title: title(x.path), source, input: x.input });
        onStep({ step: 'open', done: ++done, total: o.loose.length });
        signal?.throwIfAborted();
    });
    onStep({ step: 'search' });
    const found = await lookup([...new Set(d.files.map(f => f.sha1))]);
    d.files.forEach(f => settle(f, found[f.sha1]));
    d.files.sort((a, b) => a.title.localeCompare(b.title));
    await review(d, onStep, signal);
    return d;
}

/** Agrega mods sueltos. Si uno era de los que faltaban, ocupa su lugar. */
export async function addMods(d: PackDraft, files: File[], lookup: Lookup, onStep: (s: Step) => void): Promise<PackDraft> {
    const next: PackDraft = { ...d, files: [...d.files] }, added: PackFile[] = [];
    for (const f of files) {
        const path = `mods/${f.name}`;
        if (!isMod(path) || !safe(path)) throw new PackError('pack_not_mod');
        const bytes = new Uint8Array(await f.arrayBuffer());
        try { await openZip(fromBlob(f)); } catch { throw new PackError('pack_not_mod'); }
        added.push({ path, sha1: await sha('SHA-1', bytes), size: bytes.length, origin: 'own', title: title(path), source: fromBlob(f), input: { bytes } });
    }
    onStep({ step: 'search' });
    const found = await lookup(added.map(f => f.sha1));
    for (const f of added) {
        settle(f, found[f.sha1]);
        const old = next.files.find(x => x.sha1 === f.sha1);
        if (old) f.env = old.env ?? f.env;
        next.files = next.files.filter(x => x.sha1 !== f.sha1 && x.path.toLowerCase() !== f.path.toLowerCase());
        next.files.push(f);
        next.checks.delete(f.sha1);
    }
    next.files.sort((a, b) => a.title.localeCompare(b.title));
    await review(next, onStep);
    return next;
}

export async function removeFile(d: PackDraft, sha1: string): Promise<PackDraft> {
    const next = { ...d, files: d.files.filter(f => f.sha1 !== sha1) };
    await review(next, () => {});
    return next;
}

/** Lo que pesa lo que se sube: los mods propios y los ajustes, ya comprimidos. */
const packed = (i: NonNullable<PackFile['input']>) => ('entry' in i ? i.entry.packed : i.bytes.length);
/** Lo que más pesa de lo que se sube, por carpeta (o por archivo, en mods, texturas y shaders). */
export function heaviest(d: PackDraft, max = 5): { path: string; size: number }[] {
    const sizes = new Map<string, number>();
    const add = (path: string, size: number) => { const p = path.split('/').slice(0, 2).join('/'); sizes.set(p, (sizes.get(p) ?? 0) + size); };
    for (const f of d.files) if (f.origin === 'own' && f.input) add(f.path, packed(f.input));
    for (const x of d.extras) add(x.path, packed(x.input));
    return [...sizes].map(([path, size]) => ({ path, size })).sort((a, b) => b.size - a.size).slice(0, max);
}
export const weight = (d: PackDraft) => {
    return d.files.reduce((n, f) => n + (f.origin === 'own' && f.input ? packed(f.input) : 400), 0) + d.extras.reduce((n, x) => n + packed(x.input) + 150, 0);
};

/** El .mrpack que se sube: la lista con direcciones de Modrinth, los mods propios y los ajustes. */
export async function buildPack(d: PackDraft): Promise<Blob> {
    if (d.files.some(f => f.origin === 'missing')) throw new PackError('pack_missing');
    const key = Object.keys(LOADER_KEYS).find(k => LOADER_KEYS[k] === d.loader)!;
    const index = {
        formatVersion: 1, game: 'minecraft', versionId: '1', name: d.name, dependencies: { minecraft: d.mc, [key]: d.loaderVersion },
        files: d.files.filter(f => f.origin === 'modrinth').map(f => ({ path: f.path, hashes: { sha1: f.sha1, sha512: f.sha512 }, env: { client: f.env?.client ?? 'required', server: f.env?.server ?? 'required' }, downloads: [f.url], fileSize: f.size })),
    };
    const files: ZipInput[] = [{ name: 'modrinth.index.json', bytes: new TextEncoder().encode(JSON.stringify(index)) }];
    for (const f of d.files) if (f.origin === 'own' && f.input) files.push({ name: `overrides/${f.path}`, ...f.input });
    for (const x of d.extras) files.push({ name: `${x.side}/${x.path}`, ...x.input });
    return writeZip(files);
}
