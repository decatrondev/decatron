// Cajas de regalo en SVG (A2): bajo el árbol, salón y saco. viewBox 0 0 60 64 con la base
// en y=62, así que se posicionan por el centro de abajo. Grande = lazo dorado; gigante = lazo
// dorado, aura y chispas (decisión 41).
import { useId, type CSSProperties, type ReactNode } from 'react';
import type { GiftSize } from './art';
import './giftTree.css';

interface Props {
    wrap: string;
    size?: GiftSize;
    delay?: string;
    still?: boolean;
    /** Animación de entrada (cuando llega un regalo nuevo). */
    drop?: boolean;
    className?: string;
    style?: CSSProperties;
    title?: string;
}

// papel claro, papel oscuro, cinta
const WRAPS: Record<string, [string, string, string]> = {
    'wrap-red': ['#e0414f', '#9c1b2a', '#f4d27a'],
    'wrap-green': ['#2f9a57', '#17592f', '#e0414f'],
    'wrap-blue': ['#3a78d8', '#1b3f84', '#f2f6ff'],
    'wrap-gold': ['#f0c75a', '#a7781c', '#c0392b'],
    'wrap-candy': ['#fbf7f2', '#d9d0c6', '#d3263a'],
    'wrap-purple': ['#8a55d6', '#4b2685', '#ffd34d'],
    'wrap-silver': ['#dfe6ee', '#8995a3', '#3a78d8'],
    'wrap-kraft': ['#c99a63', '#86592c', '#e9dfcf'],
};
const GOLD = '#ffcf3f';

function pattern(wrap: string, id: string): ReactNode {
    switch (wrap) {
        case 'wrap-blue':
            return <pattern id={`${id}-p`} width="12" height="12" patternUnits="userSpaceOnUse">
                <path d="M6 2 V10 M2 6 H10 M3.2 3.2 L8.8 8.8 M8.8 3.2 L3.2 8.8" stroke="#fff" strokeWidth=".8" opacity=".55" />
            </pattern>;
        case 'wrap-candy':
            return <pattern id={`${id}-p`} width="10" height="10" patternUnits="userSpaceOnUse" patternTransform="rotate(35)">
                <rect width="4" height="10" fill="#d3263a" opacity=".85" />
            </pattern>;
        case 'wrap-purple':
            return <pattern id={`${id}-p`} width="10" height="10" patternUnits="userSpaceOnUse">
                <circle cx="2.5" cy="2.5" r="1.6" fill="#fff" opacity=".45" /><circle cx="7.5" cy="7.5" r="1.6" fill="#fff" opacity=".45" />
            </pattern>;
        case 'wrap-green':
            return <pattern id={`${id}-p`} width="14" height="14" patternUnits="userSpaceOnUse">
                <path d="M7 2 l1.5 3.4 3.6.3-2.8 2.4.9 3.6L7 9.8 3.8 11.7l.9-3.6L1.9 5.7l3.6-.3z" fill="#fff" opacity=".22" />
            </pattern>;
        case 'wrap-kraft':
            return <pattern id={`${id}-p`} width="8" height="8" patternUnits="userSpaceOnUse">
                <path d="M0 4 H8" stroke="#6e4720" strokeWidth=".4" opacity=".35" />
            </pattern>;
        default:
            return null;
    }
}

export default function GiftBox({ wrap, size = 'small', delay, still, drop, className, style, title }: Props) {
    const id = useId().replace(/:/g, '');
    const [light, dark, ribbon0] = WRAPS[wrap] ?? WRAPS['wrap-red'];
    const gold = size === 'large' || size === 'giant';
    const ribbon = gold ? GOLD : ribbon0;
    const pat = pattern(wrap, id);
    const bowScale = size === 'small' ? 0.85 : 1;
    return (
        <svg viewBox="-8 -10 76 74" className={`${drop ? 'gt-drop ' : ''}${className ?? ''}`} style={style} role="img" aria-label={title} overflow="visible">
            {title && <title>{title}</title>}
            <defs>
                <linearGradient id={`${id}-b`} x1="0" x2="1"><stop offset="0" stopColor={light} /><stop offset=".62" stopColor={light} /><stop offset=".63" stopColor={dark} /><stop offset="1" stopColor={dark} /></linearGradient>
                <linearGradient id={`${id}-r`} x1="0" x2="1"><stop offset="0" stopColor={ribbon} /><stop offset=".5" stopColor="#fff" stopOpacity={gold ? 0.9 : 0.4} /><stop offset="1" stopColor={ribbon} /></linearGradient>
                {pat}
                <clipPath id={`${id}-c`}><rect x="7" y="24" width="46" height="38" rx="2" /><rect x="4" y="16" width="52" height="11" rx="2" /></clipPath>
            </defs>
            {size === 'giant' && <ellipse cx="30" cy="38" rx="40" ry="34" fill={GOLD} opacity=".35" className="gt-glow" />}
            <ellipse cx="30" cy="62.5" rx="25" ry="2.6" fill="#000" opacity=".28" />
            <g className={still ? undefined : 'gt-bob'} style={{ animationDelay: delay }}>
                {/* caja */}
                <rect x="7" y="24" width="46" height="38" rx="2" fill={`url(#${id}-b)`} />
                {pat && <rect x="7" y="24" width="46" height="38" fill={`url(#${id}-p)`} />}
                <rect x="7" y="24" width="46" height="5" fill="#000" opacity=".18" />
                {/* tapa */}
                <rect x="4" y="16" width="52" height="11" rx="2" fill={light} />
                {pat && <rect x="4" y="16" width="52" height="11" rx="2" fill={`url(#${id}-p)`} />}
                <rect x="40" y="16" width="16" height="11" rx="2" fill={dark} opacity=".55" />
                {/* cintas */}
                <rect x="25.5" y="16" width="9" height="46" fill={`url(#${id}-r)`} />
                <rect x="4" y="19" width="52" height="5" fill={ribbon} opacity=".95" />
                <g clipPath={`url(#${id}-c)`}><rect className="gt-shine" style={{ animationDelay: delay }} x="10" y="10" width="7" height="60" fill="#fff" opacity=".28" /></g>
                {/* lazo */}
                <g transform={`translate(30 16) scale(${bowScale}) translate(-30 -16)`}>
                    <path d="M30 16 C20 2 8 6 14 14 C17 18 25 17 30 16z" fill={ribbon} stroke="#000" strokeOpacity=".2" strokeWidth=".6" />
                    <path d="M30 16 C40 2 52 6 46 14 C43 18 35 17 30 16z" fill={ribbon} stroke="#000" strokeOpacity=".2" strokeWidth=".6" />
                    <path d="M28 17 l-6 10 M32 17 l6 10" stroke={ribbon} strokeWidth="3" strokeLinecap="round" />
                    <circle cx="30" cy="16" r="3.6" fill={ribbon} stroke="#000" strokeOpacity=".25" strokeWidth=".6" />
                    <path d="M17 11 q4 -4 9 1" stroke="#fff" strokeWidth="1.1" fill="none" opacity=".55" strokeLinecap="round" />
                </g>
            </g>
            {gold && [[2, 10], [58, 14], [60, 44], [0, 50]].slice(0, size === 'giant' ? 4 : 2).map(([x, y], i) => (
                <path key={i} className={size === 'giant' ? 'gt-rise' : 'gt-twinkle'} style={{ animationDelay: `${i * 0.55}s` }}
                    d={`M${x} ${y - 4} l1.2 2.8 2.8 1.2-2.8 1.2-1.2 2.8-1.2-2.8-2.8-1.2 2.8-1.2z`} fill="#fff6c2" />
            ))}
        </svg>
    );
}
