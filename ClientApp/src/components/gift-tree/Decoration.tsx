// Decoraciones del salón que se desbloquean con las metas (A2). Cada una trae dónde va en la
// escena (fracciones del ancho y alto de la escena; el árbol está al centro-derecha).
import type { CSSProperties, ReactNode } from 'react';
import './giftTree.css';

/** x, y = centro de abajo; w = ancho; todo como fracción de la escena. */
export const DECOR_PLACES: Record<string, { x: number; y: number; w: number }> = {
    garland: { x: 0.5, y: 0.1, w: 1 },
    lights: { x: 0.5, y: 0.085, w: 1 },
    snow: { x: 0.5, y: 1, w: 1 },
    stockings: { x: 0.2, y: 0.36, w: 0.22 },
    wreath: { x: 0.36, y: 0.32, w: 0.09 },
    candles: { x: 0.08, y: 0.95, w: 0.07 },
    fireplace: { x: 0.12, y: 0.95, w: 0.17 },
    snowman: { x: 0.92, y: 0.97, w: 0.1 },
    reindeer: { x: 0.33, y: 0.97, w: 0.16 },
    elf: { x: 0.45, y: 0.97, w: 0.075 },
    train: { x: 0.62, y: 0.99, w: 0.2 },
    gingerbread: { x: 0.24, y: 0.97, w: 0.09 },
};

/** Ajustes por escena cuando el lugar general choca con lo que ya está pintado. */
export const SCENE_DECOR_PLACES: Record<string, Partial<typeof DECOR_PLACES>> = {
    // la cabaña ya tiene chimenea a la izquierda: la decoración va a la derecha
    cabin: { fireplace: { x: 0.88, y: 0.95, w: 0.14 }, snowman: { x: 0.965, y: 0.97, w: 0.07 } },
    // escena de nieve del overlay (A6e): sin paredes; lo que colgaba de la pared cuelga de las luces de arriba
    snow: {
        garland: { x: 0.5, y: 0.07, w: 1 }, lights: { x: 0.5, y: 0.06, w: 1 },
        stockings: { x: 0.14, y: 0.3, w: 0.2 }, wreath: { x: 0.86, y: 0.28, w: 0.1 },
        fireplace: { x: 0.1, y: 0.93, w: 0.15 }, candles: { x: 0.92, y: 0.93, w: 0.05 },
        snowman: { x: 0.85, y: 0.94, w: 0.11 }, reindeer: { x: 0.2, y: 0.94, w: 0.18 }, elf: { x: 0.33, y: 0.94, w: 0.07 },
        gingerbread: { x: 0.7, y: 0.94, w: 0.07 }, train: { x: 0.5, y: 0.99, w: 0.24 },
    },
};

export const decorPlace = (scene: string, kind: string) => SCENE_DECOR_PLACES[scene]?.[kind] ?? DECOR_PLACES[kind];

const ART: Record<string, { vb: string; node: (still?: boolean) => ReactNode }> = {
    garland: {
        vb: '0 0 400 40', node: () => (
            <g>
                <path d="M0 6 Q50 40 100 8 Q150 40 200 8 Q250 40 300 8 Q350 40 400 6" stroke="#2a7a3e" strokeWidth="9" fill="none" strokeLinecap="round" />
                <path d="M0 6 Q50 40 100 8 Q150 40 200 8 Q250 40 300 8 Q350 40 400 6" stroke="#4fae63" strokeWidth="3" fill="none" strokeDasharray="2 5" />
                {[50, 150, 250, 350].map(x => <g key={x}><circle cx={x} cy="25" r="5" fill="#d3263a" /><circle cx={x - 2} cy="23" r="1.5" fill="#fff" opacity=".6" /></g>)}
                {[100, 200, 300].map(x => <path key={x} d={`M${x} 8 l-7 -6 h14z M${x} 8 l-9 4 v-8z M${x} 8 l9 4 v-8z`} fill="#c0392b" />)}
            </g>
        ),
    },
    lights: {
        vb: '0 0 400 30', node: () => (
            <g>
                <path d="M0 4 Q100 26 200 6 Q300 26 400 4" stroke="#333" strokeWidth="1.2" fill="none" />
                {Array.from({ length: 19 }, (_, i) => {
                    const x = 10 + i * 20.5; const t = (x % 200) / 200;
                    const y = (1 - t) * (1 - t) * 4 + 2 * (1 - t) * t * 26 + t * t * 6;
                    const c = ['#ff5a5a', '#ffd34d', '#5ad1ff', '#7dff8a', '#ff8adf'][i % 5];
                    return <g key={i}><circle cx={x} cy={y + 4} r="6" fill={c} opacity=".35" className="gt-twinkle" style={{ animationDelay: `${(i % 4) * 0.4}s` }} />
                        <ellipse cx={x} cy={y + 4} rx="2.6" ry="3.6" fill={c} /></g>;
                })}
            </g>
        ),
    },
    snow: {
        vb: '0 0 400 225', node: still => (
            <g fill="#fff">
                {Array.from({ length: 40 }, (_, i) => (
                    <circle key={i} cx={(i * 97) % 400} cy={(i * 53) % 225} r={1 + (i % 3) * 0.7} opacity=".85"
                        className={still ? undefined : 'gt-fall'} style={{ animationDelay: `${(i % 10) * 0.6}s`, animationDuration: `${5 + (i % 4)}s` }} />
                ))}
            </g>
        ),
    },
    stockings: {
        vb: '0 0 120 70', node: () => (
            <g>
                <path d="M0 4 H120" stroke="#6b4423" strokeWidth="4" />
                {[[18, '#d3263a'], [48, '#2a9d55'], [78, '#3a78d8'], [104, '#d3263a']].map(([x, c], i) => (
                    <g key={i} className="gt-sway" style={{ animationDelay: `${i * 0.5}s` }}>
                        <path d={`M${x} 4 V12`} stroke="#c9a24a" strokeWidth="1.2" />
                        <path d={`M${+x - 8} 12 h16 v30 q0 12 -12 12 h-10 q-6 0 -6 -6 q0 -6 6 -6 h6 z`} fill={c as string} />
                        <rect x={+x - 9} y="10" width="18" height="8" rx="3" fill="#fbf7f2" />
                    </g>
                ))}
            </g>
        ),
    },
    wreath: {
        vb: '0 0 60 64', node: () => (
            <g>
                <circle cx="30" cy="30" r="22" fill="none" stroke="#2a7a3e" strokeWidth="12" />
                <circle cx="30" cy="30" r="22" fill="none" stroke="#4fae63" strokeWidth="4" strokeDasharray="3 6" />
                {[0, 72, 144, 216, 288].map(a => <circle key={a} cx={30 + 22 * Math.cos(a * Math.PI / 180)} cy={30 + 22 * Math.sin(a * Math.PI / 180)} r="3" fill="#d3263a" />)}
                <path d="M30 52 l-8 10 M30 52 l8 10" stroke="#d3263a" strokeWidth="3.5" strokeLinecap="round" />
                <path d="M30 52 C22 42 14 48 22 54z M30 52 C38 42 46 48 38 54z" fill="#d3263a" />
            </g>
        ),
    },
    candles: {
        vb: '0 0 50 70', node: still => (
            <g>
                {[[10, 34, 30], [25, 20, 44], [40, 40, 24]].map(([x, top, h], i) => (
                    <g key={i}>
                        <rect x={x - 5} y={top} width="10" height={h} rx="1.5" fill="#f5ecdc" />
                        <rect x={x - 5} y={top} width="3" height={h} fill="#fff" opacity=".5" />
                        <path d={`M${x} ${top} v-3`} stroke="#333" strokeWidth="1" />
                        <path className={still ? undefined : 'gt-flicker'} style={{ animationDelay: `${i * 0.3}s` }} d={`M${x} ${top - 12} q5 6 0 9 q-5 -3 0 -9z`} fill="#ffb53a" />
                        <circle cx={x} cy={top - 6} r="7" fill="#ffd34d" opacity=".25" className={still ? undefined : 'gt-twinkle'} />
                    </g>
                ))}
                <ellipse cx="25" cy="66" rx="24" ry="3" fill="#8a5a12" />
            </g>
        ),
    },
    fireplace: {
        vb: '0 0 100 90', node: still => (
            <g>
                <rect x="0" y="10" width="100" height="80" rx="3" fill="#8b3f2b" />
                <g stroke="#6e2f1f" strokeWidth="1.2">{[25, 40, 55, 70].map(y => <path key={y} d={`M0 ${y} H100`} />)}</g>
                <rect x="-4" y="4" width="108" height="10" rx="2" fill="#5b3a22" />
                <path d="M20 90 V50 a30 30 0 0 1 60 0 V90z" fill="#1d120c" />
                <g className={still ? undefined : 'gt-flicker'}>
                    <path d="M34 88 q-6 -22 10 -32 q-2 12 8 16 q2 -14 10 -20 q8 18 -2 36z" fill="#ff7a1a" />
                    <path d="M42 88 q-2 -12 6 -18 q0 8 6 10 q4 -6 4 -10 q6 12 -2 18z" fill="#ffd34d" />
                </g>
                <rect x="30" y="84" width="40" height="5" rx="2" fill="#6b4423" />
            </g>
        ),
    },
    snowman: {
        vb: '0 0 60 90', node: () => (
            <g className="gt-bob">
                <circle cx="30" cy="68" r="20" fill="#f4f8ff" /><circle cx="30" cy="38" r="14" fill="#f4f8ff" /><circle cx="30" cy="18" r="10" fill="#f4f8ff" />
                <path d="M16 70 a20 20 0 0 0 28 10" stroke="#c9d6e6" strokeWidth="3" fill="none" />
                <rect x="19" y="2" width="22" height="10" fill="#222" /><rect x="15" y="10" width="30" height="3" fill="#222" />
                <path d="M20 26 h20 v4 h-20z" fill="#d3263a" /><path d="M34 28 v12 h4 v-12z" fill="#d3263a" />
                <circle cx="26" cy="16" r="1.4" fill="#222" /><circle cx="34" cy="16" r="1.4" fill="#222" />
                <path d="M30 19 l8 2 -8 1z" fill="#ff8a1a" />
                {[36, 44, 60, 70].map(y => <circle key={y} cx="30" cy={y} r="1.6" fill="#222" />)}
                <path d="M16 38 l-14 -8 M44 38 l14 -8" stroke="#6b4423" strokeWidth="2" strokeLinecap="round" />
            </g>
        ),
    },
    reindeer: {
        vb: '0 0 90 80', node: () => (
            <g className="gt-wiggle">
                <path d="M15 34 h50 q8 0 8 8 v6 q0 6 -8 6 h-50 q-8 0 -8 -6 v-6 q0 -8 8 -8z" fill="#9a6235" />
                {[16, 28, 54, 64].map(x => <rect key={x} x={x} y="50" width="6" height="26" rx="2" fill="#7a4a24" />)}
                <path d="M62 36 l10 -16 h10 l-2 14 -12 6z" fill="#9a6235" />
                <circle cx="84" cy="28" r="4" fill="#d3263a" className="gt-twinkle" />
                <circle cx="74" cy="24" r="1.4" fill="#222" />
                <path d="M72 20 l-4 -12 -6 -2 M72 20 l-1 -10 M76 20 l4 -12 6 -2 M76 20 l2 -10" stroke="#5b3a22" strokeWidth="2" fill="none" strokeLinecap="round" />
                <path d="M8 38 q-6 -2 -6 4" stroke="#7a4a24" strokeWidth="3" fill="none" />
            </g>
        ),
    },
    elf: {
        vb: '0 0 40 80', node: () => (
            <g className="gt-wiggle">
                <path d="M20 2 L32 22 H8z" fill="#2a9d55" /><circle cx="20" cy="2" r="3" fill="#fbf7f2" />
                <rect x="7" y="20" width="26" height="5" rx="2" fill="#fbf7f2" />
                <circle cx="20" cy="31" r="9" fill="#f2c7a5" />
                <circle cx="17" cy="30" r="1.2" fill="#222" /><circle cx="23" cy="30" r="1.2" fill="#222" />
                <path d="M17 34 q3 2 6 0" stroke="#a0522d" strokeWidth="1" fill="none" />
                <path d="M11 29 l-6 -4 4 7z M29 29 l6 -4 -4 7z" fill="#f2c7a5" />
                <path d="M9 40 h22 l3 22 h-28z" fill="#2a9d55" /><rect x="9" y="48" width="22" height="3" fill="#6b4423" />
                <rect x="11" y="62" width="7" height="14" fill="#d3263a" /><rect x="22" y="62" width="7" height="14" fill="#d3263a" />
                <path d="M11 76 h-5 q0 -4 5 -4z M29 76 h5 q0 -4 -5 -4z" fill="#2a9d55" />
            </g>
        ),
    },
    train: {
        vb: '0 0 160 50', node: () => (
            <g>
                <path d="M0 48 H160" stroke="#6b4423" strokeWidth="2" />
                <g className="gt-wiggle">
                    <rect x="4" y="14" width="40" height="26" rx="3" fill="#d3263a" /><rect x="30" y="4" width="14" height="14" fill="#d3263a" />
                    <rect x="10" y="6" width="8" height="10" fill="#333" /><circle cx="14" cy="2" r="4" fill="#ddd" opacity=".7" className="gt-rise" />
                    <rect x="54" y="20" width="44" height="20" rx="2" fill="#2a9d55" /><rect x="106" y="20" width="44" height="20" rx="2" fill="#3a78d8" />
                    <rect x="60" y="12" width="14" height="10" fill="#f0c75a" /><rect x="78" y="14" width="12" height="8" fill="#e0414f" />
                    <rect x="112" y="12" width="16" height="10" fill="#8a55d6" />
                    <path d="M44 34 h10 M98 34 h8" stroke="#333" strokeWidth="2" />
                    {[12, 32, 62, 90, 114, 142].map(x => <circle key={x} cx={x} cy="42" r="5" fill="#333" />)}
                </g>
            </g>
        ),
    },
    gingerbread: {
        vb: '0 0 70 70', node: () => (
            <g>
                <rect x="10" y="30" width="50" height="38" fill="#b8692e" />
                <path d="M4 34 L35 6 L66 34z" fill="#fbf7f2" /><path d="M10 32 L35 10 L60 32z" fill="#9a5426" />
                <path d="M4 34 q4 5 8 0 q4 5 8 0 q4 5 8 0 q4 5 8 0 q4 5 8 0 q4 5 8 0 q4 5 8 0 q4 5 8 0" fill="none" stroke="#fbf7f2" strokeWidth="3" />
                <rect x="28" y="46" width="14" height="22" rx="7" fill="#6e3a14" />
                <rect x="14" y="40" width="10" height="10" fill="#ffd34d" className="gt-twinkle" /><rect x="46" y="40" width="10" height="10" fill="#ffd34d" className="gt-twinkle" />
                {[16, 26, 44, 54].map(x => <circle key={x} cx={x} cy="60" r="2.4" fill={x % 20 ? '#d3263a' : '#2a9d55'} />)}
            </g>
        ),
    },
};

interface Props { kind: string; still?: boolean; className?: string; style?: CSSProperties; title?: string }

export default function Decoration({ kind, still, className, style, title }: Props) {
    const a = ART[kind];
    if (!a) return null;
    return (
        <svg viewBox={a.vb} className={className} style={style} role="img" aria-label={title} overflow="visible" preserveAspectRatio={kind === 'snow' ? 'none' : undefined}>
            {title && <title>{title}</title>}
            {a.node(still)}
        </svg>
    );
}
