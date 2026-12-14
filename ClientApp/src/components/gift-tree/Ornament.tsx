// Adornos del árbol en SVG (A2). viewBox 0 0 40 52: el gancho está arriba al centro (20,0),
// así que se posicionan por ese punto y se mecen desde ahí.
import { useId, type CSSProperties, type ReactNode } from 'react';
import type { GiftSize } from './art';
import './giftTree.css';

interface Props {
    kind: string;
    size?: GiftSize;
    /** Desfase de la animación (para que no se muevan todos juntos). */
    delay?: string;
    still?: boolean;
    className?: string;
    style?: CSSProperties;
    title?: string;
}

const BALLS: Record<string, [string, string, string]> = {
    // claro, medio, oscuro
    'ball-red': ['#ff7a7a', '#d3263a', '#7d0f1f'],
    'ball-gold': ['#fff0a8', '#e2b23a', '#8a5a12'],
    'ball-blue': ['#9fd0ff', '#2f6fd6', '#16306e'],
    'ball-striped': ['#ffffff', '#e9e3dc', '#a89c90'],
    'ball-silver': ['#ffffff', '#b9c3cf', '#5d6875'],
};

function Cap({ color = '#c9a24a' }: { color?: string }) {
    return (
        <g>
            <path d="M20 0 V7" stroke="#d8c38a" strokeWidth="1" />
            <rect x="15.5" y="7" width="9" height="5" rx="1.2" fill={color} stroke="#6b5420" strokeWidth=".6" />
            <path d="M16.5 8.6 H23.5 M16.5 10.4 H23.5" stroke="#6b5420" strokeWidth=".4" opacity=".6" />
        </g>
    );
}

function Shine({ id }: { id: string }) {
    return (
        <g clipPath={`url(#${id}-clip)`}>
            <rect className="gt-shine" x="8" y="10" width="6" height="40" fill="#fff" opacity=".35" />
        </g>
    );
}

function body(kind: string, id: string): ReactNode {
    if (BALLS[kind]) {
        const [l, m, d] = BALLS[kind];
        return (
            <>
                <defs>
                    <radialGradient id={`${id}-g`} cx="38%" cy="34%" r="70%">
                        <stop offset="0" stopColor={l} /><stop offset=".55" stopColor={m} /><stop offset="1" stopColor={d} />
                    </radialGradient>
                    <clipPath id={`${id}-clip`}><circle cx="20" cy="30" r="16" /></clipPath>
                </defs>
                <Cap />
                <circle cx="20" cy="30" r="16" fill={`url(#${id}-g)`} />
                {kind === 'ball-striped' && (
                    <g clipPath={`url(#${id}-clip)`}>
                        {[-12, -2, 8, 18, 28].map(x => <path key={x} d={`M${x} 10 l18 40 h5 l-18 -40z`} fill="#d3263a" opacity=".9" />)}
                    </g>
                )}
                {kind === 'ball-silver' && (
                    <g fill="#fff" className="gt-twinkle">
                        {[[13, 26], [25, 22], [27, 36], [16, 38], [21, 31]].map(([x, y], i) => <circle key={i} cx={x} cy={y} r={0.9 + (i % 2) * 0.5} />)}
                    </g>
                )}
                {kind === 'ball-gold' && <path d="M5 30 Q20 38 35 30" stroke="#8a5a12" strokeWidth="1.2" fill="none" opacity=".5" />}
                {kind === 'ball-blue' && <path d="M20 22 l1.6 4.4 4.6.2-3.6 2.9 1.3 4.5L20 31.4 16.1 34l1.3-4.5-3.6-2.9 4.6-.2z" fill="#e8f3ff" opacity=".85" />}
                <ellipse cx="14" cy="23" rx="4" ry="2.6" fill="#fff" opacity=".55" transform="rotate(-30 14 23)" />
                <Shine id={id} />
            </>
        );
    }
    switch (kind) {
        case 'bell':
            return (
                <>
                    <defs><linearGradient id={`${id}-g`} x1="0" x2="1"><stop offset="0" stopColor="#fff0a8" /><stop offset=".5" stopColor="#e2b23a" /><stop offset="1" stopColor="#8a5a12" /></linearGradient>
                        <clipPath id={`${id}-clip`}><path d="M20 10 C10 10 9 22 8 34 L5 40 H35 L32 34 C31 22 30 10 20 10z" /></clipPath></defs>
                    <path d="M20 0 V8" stroke="#d8c38a" strokeWidth="1" />
                    <path d="M14 8 q6 -5 12 0" stroke="#c0392b" strokeWidth="2.4" fill="none" />
                    <path d="M20 10 C10 10 9 22 8 34 L5 40 H35 L32 34 C31 22 30 10 20 10z" fill={`url(#${id}-g)`} stroke="#6b4a10" strokeWidth=".7" />
                    <circle cx="20" cy="43" r="3.4" fill="#b8862a" />
                    <path d="M12 20 q2 -6 6 -7" stroke="#fff" strokeWidth="1.6" fill="none" opacity=".6" strokeLinecap="round" />
                    <Shine id={id} />
                </>
            );
        case 'mini-star':
            return (
                <>
                    <defs><radialGradient id={`${id}-g`}><stop offset="0" stopColor="#fffbe0" /><stop offset=".6" stopColor="#ffd34d" /><stop offset="1" stopColor="#d18f00" /></radialGradient>
                        <clipPath id={`${id}-clip`}><path d="M20 8 l4.4 9.6 10.5 1.2-7.8 7.1 2.2 10.3L20 31 10.7 36.2l2.2-10.3-7.8-7.1 10.5-1.2z" /></clipPath></defs>
                    <path d="M20 0 V9" stroke="#d8c38a" strokeWidth="1" />
                    <circle cx="20" cy="24" r="15" fill="#ffe27a" opacity=".25" className="gt-twinkle" />
                    <path d="M20 8 l4.4 9.6 10.5 1.2-7.8 7.1 2.2 10.3L20 31 10.7 36.2l2.2-10.3-7.8-7.1 10.5-1.2z" fill={`url(#${id}-g)`} stroke="#b07400" strokeWidth=".7" strokeLinejoin="round" />
                    <Shine id={id} />
                </>
            );
        case 'candy-cane':
            return (
                <>
                    <defs><clipPath id={`${id}-clip`}><path d="M24 48 V18 a6 6 0 0 0 -12 0" stroke="#000" strokeWidth="6" fill="none" /></clipPath>
                        <mask id={`${id}-m`}><path d="M24 48 V18 a6 6 0 0 0 -12 0 v2" stroke="#fff" strokeWidth="6" fill="none" strokeLinecap="round" /></mask></defs>
                    <path d="M18 0 V8" stroke="#d8c38a" strokeWidth="1" />
                    <path d="M24 48 V18 a6 6 0 0 0 -12 0 v2" stroke="#fbf7f2" strokeWidth="6" fill="none" strokeLinecap="round" />
                    <g mask={`url(#${id}-m)`}>
                        {[0, 1, 2, 3, 4, 5, 6, 7, 8].map(i => <path key={i} d={`M4 ${10 + i * 5} l30 -10 v3.4 l-30 10z`} fill="#d3263a" />)}
                    </g>
                    <path d="M22.6 46 V19" stroke="#fff" strokeWidth="1" opacity=".55" strokeLinecap="round" />
                </>
            );
        case 'gingerbread':
            return (
                <>
                    <path d="M20 0 V7" stroke="#d8c38a" strokeWidth="1" />
                    <path d="M20 6 a6 6 0 0 1 4.6 9.8 l7.4 3.2 a2.6 2.6 0 0 1 -1.8 4.8 l-5.4-1.4 1.6 9.6 4.2 7.2 a2.8 2.8 0 0 1 -4.8 2.8 L20 36 14.2 42 a2.8 2.8 0 0 1 -4.8-2.8 l4.2-7.2 1.6-9.6 -5.4 1.4 a2.6 2.6 0 0 1 -1.8-4.8 l7.4-3.2 A6 6 0 0 1 20 6z" fill="#b8692e" stroke="#6e3a14" strokeWidth=".8" strokeLinejoin="round" />
                    <circle cx="17.8" cy="11.4" r=".9" fill="#2b1608" /><circle cx="22.2" cy="11.4" r=".9" fill="#2b1608" />
                    <path d="M17.6 14 q2.4 2 4.8 0" stroke="#fff" strokeWidth=".9" fill="none" strokeLinecap="round" />
                    <path d="M11.5 20.6 q1 1 2 0 M26.5 20.6 q1 1 2 0 M13.6 37.4 q1 1 2 0 M24.4 37.4 q1 1 2 0" stroke="#fff" strokeWidth=".9" fill="none" strokeLinecap="round" />
                    <circle cx="20" cy="22" r="1.3" fill="#d3263a" /><circle cx="20" cy="27" r="1.3" fill="#2a9d55" />
                </>
            );
        case 'snowflake':
            return (
                <>
                    <path d="M20 0 V10" stroke="#d8c38a" strokeWidth="1" />
                    <g stroke="#e8f6ff" strokeWidth="2.2" strokeLinecap="round" fill="none">
                        {[0, 60, 120].map(a => (
                            <g key={a} transform={`rotate(${a} 20 28)`}>
                                <path d="M20 12 V44" />
                                <path d="M16 16 l4 3 4-3 M16 40 l4-3 4 3 M17 22 l3 2 3-2 M17 34 l3-2 3 2" strokeWidth="1.5" />
                            </g>
                        ))}
                    </g>
                    <circle cx="20" cy="28" r="2.6" fill="#bfe6ff" />
                    <circle cx="20" cy="28" r="17" fill="#bfe6ff" opacity=".18" className="gt-twinkle" />
                </>
            );
        case 'heart':
            return (
                <>
                    <defs><radialGradient id={`${id}-g`} cx="35%" cy="30%" r="80%"><stop offset="0" stopColor="#ff9fb4" /><stop offset=".55" stopColor="#e23a62" /><stop offset="1" stopColor="#7d0f2c" /></radialGradient>
                        <clipPath id={`${id}-clip`}><path d="M20 46 C6 36 3 28 4 21 c1-7 10-9 16-2 c6-7 15-5 16 2 c1 7 -2 15 -16 25z" /></clipPath></defs>
                    <path d="M20 0 V16" stroke="#d8c38a" strokeWidth="1" />
                    <path d="M20 46 C6 36 3 28 4 21 c1-7 10-9 16-2 c6-7 15-5 16 2 c1 7 -2 15 -16 25z" fill={`url(#${id}-g)`} />
                    <ellipse cx="11" cy="23" rx="3" ry="2" fill="#fff" opacity=".5" transform="rotate(-35 11 23)" />
                    <Shine id={id} />
                </>
            );
        case 'pinecone':
            return (
                <>
                    <path d="M20 0 V6" stroke="#d8c38a" strokeWidth="1" />
                    <path d="M15 8 q5 -4 10 0" stroke="#2a7a3e" strokeWidth="3" fill="none" strokeLinecap="round" />
                    <path d="M20 9 C30 12 32 26 29 36 C27 43 23 48 20 48 C17 48 13 43 11 36 C8 26 10 12 20 9z" fill="#7a4a24" />
                    <g fill="#a8693a" stroke="#4e2c12" strokeWidth=".5">
                        {[[20, 14], [15, 20], [25, 20], [20, 25], [13, 28], [27, 28], [20, 32], [15, 36], [25, 36], [20, 40], [20, 45]].map(([x, y], i) => (
                            <path key={i} d={`M${x - 3.6} ${y} q3.6 4.4 7.2 0 q-3.6 -2 -7.2 0z`} />
                        ))}
                    </g>
                    <g fill="#fff" opacity=".85">{[[17, 13], [24, 19], [14, 27]].map(([x, y], i) => <circle key={i} cx={x} cy={y} r="1.1" />)}</g>
                </>
            );
        default:
            return body('ball-red', id);
    }
}

/** Halo y destellos según el tamaño: grande lleva anillo dorado, gigante aura y chispas. */
function Extras({ size }: { size: GiftSize }) {
    if (size === 'small' || size === 'medium') return null;
    return (
        <g pointerEvents="none">
            {size === 'giant' && <circle cx="20" cy="30" r="22" fill="#ffd34d" opacity=".5" className="gt-glow" />}
            <circle cx="20" cy="30" r="18.5" fill="none" stroke="#ffd34d" strokeWidth="1.2" strokeDasharray="2 3" className="gt-twinkle" />
            {size === 'giant' && [[6, 20], [34, 18], [30, 44], [9, 42]].map(([x, y], i) => (
                <path key={i} className="gt-rise" style={{ animationDelay: `${i * 0.5}s` }}
                    d={`M${x} ${y - 3} l.9 2.1 2.1.9-2.1.9-.9 2.1-.9-2.1-2.1-.9 2.1-.9z`} fill="#fff6c2" />
            ))}
        </g>
    );
}

export default function Ornament({ kind, size = 'small', delay, still, className, style, title }: Props) {
    const id = useId().replace(/:/g, '');
    const big = size === 'large' || size === 'giant';
    return (
        <svg viewBox={big ? '-6 -2 52 58' : '0 0 40 52'} className={className} style={style} role="img" aria-label={title} overflow="visible">
            {title && <title>{title}</title>}
            <g className={still ? undefined : 'gt-sway'} style={{ animationDelay: delay }}>
                {body(kind, id)}
                <Extras size={size} />
            </g>
        </svg>
    );
}
