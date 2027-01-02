// ¿Una versión cumple lo que pide un mod? Fabric y Quilt escriben «>=1.2 <2»; Forge y NeoForge, rangos de Maven «[1.2,2)».
// Devuelve null cuando no se puede saber (una versión escrita a su manera): en ese caso no se avisa nada.

interface Sem { parts: number[]; wild: boolean; pre: string | null }

function sem(raw: string): Sem | null {
    const m = /^v?(\d+(?:\.(?:\d+|[xX*]))*)(-[^+]*)?(?:\+.*)?$/.exec(raw.trim());
    if (!m) return null;
    const all = m[1].split('.'), cut = all.findIndex(p => !/^\d+$/.test(p));
    return { parts: (cut < 0 ? all : all.slice(0, cut)).map(Number), wild: cut >= 0, pre: m[2] == null ? null : m[2].slice(1) };
}

function comparePre(a: string | null, b: string | null): number {
    if (a === b) return 0;
    if (a == null) return 1;
    if (b == null) return -1;
    const x = a ? a.split('.') : [], y = b ? b.split('.') : [];
    for (let i = 0; i < Math.max(x.length, y.length); i++) {
        if (x[i] == null) return -1;
        if (y[i] == null) return 1;
        const nx = /^\d+$/.test(x[i]), ny = /^\d+$/.test(y[i]);
        const d = nx && ny ? Number(x[i]) - Number(y[i]) : nx !== ny ? (nx ? -1 : 1) : x[i] < y[i] ? -1 : x[i] > y[i] ? 1 : 0;
        if (d) return d;
    }
    return 0;
}

function compareSem(a: Sem, b: Sem): number {
    for (let i = 0; i < Math.max(a.parts.length, b.parts.length); i++) {
        const d = (a.parts[i] ?? 0) - (b.parts[i] ?? 0);
        if (d) return d;
    }
    return comparePre(a.pre, b.pre);
}

/** Una condición de Fabric: «>=1.2», «~1.2», «1.20.x», «*»… */
function oneFabric(version: string, v: Sem | null, rule: string): boolean | null {
    if (rule === '*') return true;
    const m = /^(>=|<=|>|<|=|~|\^)?(.*)$/.exec(rule)!, op = m[1] ?? '=', want = sem(m[2]);
    if (!want || !v) return op === '=' && version === m[2] ? true : null;
    const same = (n: number) => want.parts.slice(0, n).every((p, i) => p === (v.parts[i] ?? 0));
    if (want.wild) return op === '=' ? same(want.parts.length) : null;
    const d = compareSem(v, want);
    switch (op) {
        case '>=': return d >= 0;
        case '<=': return d <= 0;
        case '>': return d > 0;
        case '<': return d < 0;
        case '~': return d >= 0 && same(2);
        case '^': return d >= 0 && same(1);
        default: return d === 0;
    }
}

export function fitsFabric(version: string, rules: string[]): boolean | null {
    if (rules.length === 0) return true;
    const v = sem(version);
    let unsure = false;
    for (const rule of rules) {
        const all = rule.trim().split(/\s+/).filter(Boolean).map(r => oneFabric(version, v, r));
        if (all.every(x => x === true)) return true;
        if (!all.includes(false)) unsure = true;
    }
    return unsure ? null : false;
}

// El orden de versiones de Maven, que es el que usan Forge y NeoForge: un guion abre una lista aparte, así «1.20.1-1.3» es más nueva que «1.20-1.9».
type Item = number | string | Item[];
const WORDS = ['alpha', 'beta', 'milestone', 'rc', 'snapshot', '', 'sp'];
const ALIAS: Record<string, string> = { ga: '', final: '', release: '', cr: 'rc' };
const SHORT: Record<string, string> = { a: 'alpha', b: 'beta', m: 'milestone' };

function parseMaven(version: string): Item[] {
    const root: Item[] = [], stack = [root];
    let list = root;
    const down = () => { const n: Item[] = []; list.push(n); list = n; stack.push(n); };
    const parts = version.toLowerCase().match(/\d+|[^\d.-]+|[.-]/g) ?? [];
    parts.forEach((p, i) => {
        const before = parts[i - 1];
        if (p === '.' || p === '-') {
            if (before == null || before === '.' || before === '-') list.push(0);
            if (p === '-') down();
            return;
        }
        const digit = /^\d/.test(p);
        // De letra a número y de número a letra también se abre una lista
        if (before != null && before !== '.' && before !== '-') down();
        list.push(digit ? Number(p) : (/^\d/.test(parts[i + 1] ?? '') ? SHORT[p] : undefined) ?? ALIAS[p] ?? p);
    });
    for (const l of stack.reverse()) {
        for (let i = l.length - 1; i >= 0; i--) {
            const x = l[i];
            if (x === 0 || x === '' || (Array.isArray(x) && x.length === 0)) l.splice(i, 1); else if (!Array.isArray(x)) break;
        }
    }
    return root;
}

const word = (s: string) => { const i = WORDS.indexOf(s); return i < 0 ? `${WORDS.length}-${s}` : String(i); };
const order = (a: string, b: string) => (a < b ? -1 : a > b ? 1 : 0);
function compareItem(a: Item | undefined, b: Item | undefined): number {
    if (a === undefined) return b === undefined ? 0 : -compareItem(b, a);
    if (typeof a === 'number') return b === undefined ? a : typeof b === 'number' ? a - b : 1;
    if (typeof a === 'string') return b === undefined ? order(word(a), word('')) : typeof b === 'string' ? order(word(a), word(b)) : -1;
    if (typeof b === 'number') return -1;
    if (typeof b === 'string') return 1;
    for (let i = 0; i < Math.max(a.length, b?.length ?? 0); i++) { const d = compareItem(a[i], b?.[i]); if (d) return d; }
    return 0;
}
export const compareMaven = (a: string, b: string) => compareItem(parseMaven(a), parseMaven(b));

export function fitsMaven(version: string, range: string): boolean | null {
    const r = range.replace(/\s+/g, '');
    // Una versión sola es una recomendación: Forge acepta cualquiera
    if (!r || r === '*' || !/^[[(]/.test(r)) return true;
    if (!/^\d/.test(version)) return null;
    const sets = r.match(/[[(][^\])]*[\])]/g);
    if (!sets) return null;
    return sets.some(s => {
        const body = s.slice(1, -1), cut = body.indexOf(','), lo = cut < 0 ? body : body.slice(0, cut), hi = cut < 0 ? body : body.slice(cut + 1);
        const a = lo ? compareMaven(version, lo) : 1, b = hi ? compareMaven(version, hi) : -1;
        return (s[0] === '[' ? a >= 0 : a > 0) && (s.endsWith(']') ? b <= 0 : b < 0);
    });
}

/** Un rango escrito para una persona: «>=2.1» y «[2.1,)» son «desde 2.1». Lo que no se entiende queda como está. */
export function readable(range: string): { kind: 'from' | 'before' | 'between' | 'raw'; a: string; b?: string } {
    const r = range.trim(), from = /^(?:>=|\[)\s*([^\s,\])]+?)(?:\s*,\s*\))?$/.exec(r);
    if (from && (r.startsWith('>=') || r.endsWith(')'))) return { kind: 'from', a: from[1] };
    const two = /^[[(]\s*([^\s,]+)\s*,\s*([^\s,\])]+)\s*([)\]])$/.exec(r) ?? /^>=\s*(\S+)\s+<\s*(\S+)()$/.exec(r);
    if (two) return { kind: 'between', a: two[1], b: two[2].replace(/-$/, '') };
    const before = /^(?:<\s*|\(\s*,\s*)([^\s,\])]+)\)?$/.exec(r);
    return before ? { kind: 'before', a: before[1].replace(/-$/, '') } : { kind: 'raw', a: r.replace(/^\[([^,]+)\]$/, '$1') };
}
