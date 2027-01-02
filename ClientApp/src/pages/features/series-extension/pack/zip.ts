// Lector y escritor de zip mínimos. Lee por partes, así un paquete de cientos de MB no entra entero en memoria, y de un mod que está en
// internet se baja solo su ficha.

export interface Source { size: number; read(from: number, to: number): Promise<Uint8Array> }

export const fromBlob = (b: Blob): Source => ({ size: b.size, read: async (from, to) => new Uint8Array(await b.slice(from, to).arrayBuffer()) });

/** Un archivo en internet, pidiendo solo los pedazos que hacen falta. */
export function fromUrl(url: string, size: number, signal?: AbortSignal): Source {
    return {
        size,
        read: async (from, to) => {
            const res = await fetch(url, { headers: { Range: `bytes=${from}-${to - 1}` }, signal, credentials: 'omit' });
            if (res.status !== 206) throw new Error('zip');
            return new Uint8Array(await res.arrayBuffer());
        },
    };
}

export interface ZipEntry { name: string; dir: boolean; link: boolean; method: number; crc: number; packed: number; size: number; at: number; utf8: boolean }
export interface Zip { source: Source; entries: ZipEntry[] }

const TAIL = 65557;
const view = (b: Uint8Array) => new DataView(b.buffer, b.byteOffset, b.byteLength);

export async function openZip(source: Source): Promise<Zip> {
    const start = Math.max(0, source.size - TAIL), tail = await source.read(start, source.size), t = view(tail);
    let end = tail.length - 22;
    while (end >= 0 && t.getUint32(end, true) !== 0x06054b50) end--;
    if (end < 0) throw new Error('zip');
    const count = t.getUint16(end + 10, true), length = t.getUint32(end + 12, true), from = t.getUint32(end + 16, true);
    if (count === 0xffff || from === 0xffffffff || from + length > source.size) throw new Error('zip');
    const list = from >= start ? tail.subarray(from - start, from - start + length) : await source.read(from, from + length);
    const v = view(list), entries: ZipEntry[] = [], text = new TextDecoder();
    for (let p = 0, i = 0; i < count; i++) {
        if (p + 46 > list.length || v.getUint32(p, true) !== 0x02014b50) throw new Error('zip');
        const n = v.getUint16(p + 28, true), name = text.decode(list.subarray(p + 46, p + 46 + n)).replace(/\\/g, '/');
        entries.push({
            name, dir: name.endsWith('/'), link: (v.getUint32(p + 38, true) >>> 28) === 0xa, utf8: (v.getUint16(p + 8, true) & 0x800) !== 0, method: v.getUint16(p + 10, true),
            crc: v.getUint32(p + 16, true), packed: v.getUint32(p + 20, true), size: v.getUint32(p + 24, true), at: v.getUint32(p + 42, true),
        });
        p += 46 + n + v.getUint16(p + 30, true) + v.getUint16(p + 32, true);
    }
    return { source, entries };
}

/** Los bytes tal como están en el zip, todavía comprimidos. */
export async function readPacked(zip: Zip, e: ZipEntry): Promise<Uint8Array> {
    // La cabecera lleva otra vez el nombre y un extra de largo variable: se pide con margen para no hacer dos viajes
    const guess = 30 + e.name.length * 3 + 256, chunk = await zip.source.read(e.at, Math.min(zip.source.size, e.at + guess + e.packed)), v = view(chunk);
    if (chunk.length < 30 || v.getUint32(0, true) !== 0x04034b50) throw new Error('zip');
    const from = 30 + v.getUint16(26, true) + v.getUint16(28, true);
    return from + e.packed <= chunk.length ? chunk.subarray(from, from + e.packed) : zip.source.read(e.at + from, e.at + from + e.packed);
}

export async function readEntry(zip: Zip, e: ZipEntry, max = 512 * 1024 * 1024): Promise<Uint8Array> {
    if (e.size > max || (e.method !== 0 && e.method !== 8)) throw new Error('zip');
    const raw = await readPacked(zip, e);
    if (e.method === 0) return raw;
    const out = new Uint8Array(e.size), reader = new Blob([raw as BlobPart]).stream().pipeThrough(new DecompressionStream('deflate-raw')).getReader();
    let at = 0;
    for (;;) {
        const { done, value } = await reader.read();
        if (done) break;
        // Más de lo que dice el índice: un zip hecho para llenar la memoria
        if (at + value.length > out.length) { await reader.cancel(); throw new Error('zip'); }
        out.set(value, at);
        at += value.length;
    }
    if (at !== out.length) throw new Error('zip');
    return out;
}

export const readText = async (zip: Zip, e: ZipEntry, max = 4 * 1024 * 1024) => new TextDecoder().decode(await readEntry(zip, e, max)).replace(/^\uFEFF/, '');

const CRC = Uint32Array.from({ length: 256 }, (_, n) => { let c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; return c >>> 0; });
export function crc32(b: Uint8Array): number {
    let c = 0xffffffff;
    for (let i = 0; i < b.length; i++) c = CRC[(c ^ b[i]) & 0xff] ^ (c >>> 8);
    return (c ^ 0xffffffff) >>> 0;
}

/** Un archivo nuevo (bytes) o uno de otro zip, que se copia sin volver a comprimirlo. */
export type ZipInput = { name: string; bytes: Uint8Array } | { name: string; zip: Zip; entry: ZipEntry };

export async function writeZip(files: ZipInput[]): Promise<Blob> {
    const parts: BlobPart[] = [], index: BlobPart[] = [], enc = new TextEncoder();
    let at = 0, indexSize = 0;
    for (const f of files) {
        const name = enc.encode(f.name);
        const [body, method, crc, size] = 'entry' in f ? [await readPacked(f.zip, f.entry), f.entry.method, f.entry.crc, f.entry.size] : [f.bytes, 0, crc32(f.bytes), f.bytes.length];
        const common = new DataView(new ArrayBuffer(26));
        common.setUint16(0, 20, true); common.setUint16(2, 0x800, true); common.setUint16(4, method, true); common.setUint16(8, 0x21, true);
        common.setUint32(10, crc, true); common.setUint32(14, body.length, true); common.setUint32(18, size, true); common.setUint16(22, name.length, true);
        // Blob: cada pedazo sale de la memoria en cuanto el navegador lo guarda
        parts.push(new Blob([new Uint8Array([0x50, 0x4b, 3, 4]), common.buffer, name, body as BlobPart]));
        const rest = new DataView(new ArrayBuffer(14));
        rest.setUint32(10, at, true);
        index.push(new Uint8Array([0x50, 0x4b, 1, 2, 20, 0]), common.buffer, rest.buffer, name);
        at += 30 + name.length + body.length;
        indexSize += 46 + name.length;
    }
    const end = new DataView(new ArrayBuffer(22));
    end.setUint32(0, 0x06054b50, true); end.setUint16(8, files.length, true); end.setUint16(10, files.length, true); end.setUint32(12, indexSize, true); end.setUint32(16, at, true);
    return new Blob([...parts, ...index, end.buffer], { type: 'application/zip' });
}

const hex = (b: ArrayBuffer) => Array.from(new Uint8Array(b), x => x.toString(16).padStart(2, '0')).join('');
export const sha = async (kind: 'SHA-1' | 'SHA-512', b: Uint8Array) => hex(await crypto.subtle.digest(kind, b as BufferSource));

/** Hace `work` con cada elemento, de a `n` a la vez. */
export async function each<T>(list: T[], n: number, work: (x: T) => Promise<void>) {
    let next = 0;
    await Promise.all(Array.from({ length: Math.min(n, list.length) }, async () => { while (next < list.length) await work(list[next++]); }));
}
