// La estrella de la punta (decisión 42): la propina más grande se queda con ella; lleva el avatar
// de quien la tiene. Sin dueño se ve apagada. viewBox centrado en (50,50).
import { useId, type CSSProperties } from 'react';
import './giftTree.css';

interface Props {
    avatarUrl?: string | null;
    /** Hay alguien con la estrella: brilla y gira el halo. */
    lit?: boolean;
    still?: boolean;
    className?: string;
    style?: CSSProperties;
    title?: string;
}

const STAR = 'M50 10 l11.8 25.6 28 3.2-20.8 19 5.8 27.6L50 71.6 25.2 85.4 31 57.8 10.2 38.8l28-3.2z';

export default function TreeStar({ avatarUrl, lit = true, still, className, style, title }: Props) {
    const id = useId().replace(/:/g, '');
    const anim = (c: string) => (still ? undefined : c);
    return (
        <svg viewBox="0 0 100 100" className={className} style={style} role="img" aria-label={title} overflow="visible">
            {title && <title>{title}</title>}
            <defs>
                <radialGradient id={`${id}-g`} cx="45%" cy="40%" r="65%">
                    <stop offset="0" stopColor={lit ? '#fffbe0' : '#e7e2d2'} />
                    <stop offset=".55" stopColor={lit ? '#ffd34d' : '#b9ae8e'} />
                    <stop offset="1" stopColor={lit ? '#c98200' : '#6f6650'} />
                </radialGradient>
                <clipPath id={`${id}-a`}><circle cx="50" cy="50" r="13" /></clipPath>
            </defs>
            {lit && (
                <>
                    <circle cx="50" cy="50" r="46" fill="#ffe27a" opacity=".35" className={anim('gt-glow')} />
                    <g className={anim('gt-spin')} opacity=".55">
                        {Array.from({ length: 12 }, (_, i) => (
                            <path key={i} d="M50 0 L52 22 L48 22z" fill="#fff6c2" transform={`rotate(${i * 30} 50 50)`} />
                        ))}
                    </g>
                </>
            )}
            <path d={STAR} fill={`url(#${id}-g)`} stroke={lit ? '#a86a00' : '#5d5544'} strokeWidth="1.6" strokeLinejoin="round" />
            <path d="M38 34 q8 -10 14 -16" stroke="#fff" strokeWidth="2.4" fill="none" opacity=".6" strokeLinecap="round" />
            {avatarUrl ? (
                <>
                    <circle cx="50" cy="50" r="14.5" fill="#fff" />
                    <image href={avatarUrl} x="37" y="37" width="26" height="26" clipPath={`url(#${id}-a)`} preserveAspectRatio="xMidYMid slice" />
                </>
            ) : null}
        </svg>
    );
}
