// Piezas que comparten los overlays de OBS de la biblioteca de sonidos.
import { useEffect, useState } from 'react';
import type { CSSProperties } from 'react';
import { textCss } from '../music-overlay/MusicOverlayRenderer';
import { text } from '../music-overlay/defaults';
import type { OverlayBlock, OverlaySkin, ShowHideAnimation } from './model';

/** Textos del overlay (namespace soundlibrary, overlays.stage.*), en el idioma del canal. */
export type StageT = (key: string, vars?: Record<string, unknown>) => string;

export function showHideCss(a: ShowHideAnimation, entering: boolean): string | undefined {
    if (a.type === 'none') return undefined;
    const dir = a.type === 'slide' || a.type === 'bounce' ? `-${a.direction}` : '';
    return `mo-${entering ? 'in' : 'out'}-${a.type}${dir} ${a.durationMs}ms ${a.easing} both`;
}

/** true cuando terminó la animación de salida y ya no hay que dibujar nada. */
export function useGone(hide: boolean, exit: ShowHideAnimation) {
    const [gone, setGone] = useState(hide);
    useEffect(() => {
        if (!hide) { setGone(false); return; }
        const id = window.setTimeout(() => setGone(true), exit.type === 'none' ? 0 : exit.durationMs);
        return () => window.clearTimeout(id);
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [hide]);
    return hide && gone;
}

export const canvasCss = (d: OverlaySkin): CSSProperties => ({
    position: 'relative', width: d.canvas.width, height: d.canvas.height, ['--mo-w' as string]: `${d.canvas.width}px`, ['--mo-h' as string]: `${d.canvas.height}px`,
});

export const rectCss = (b: OverlayBlock): CSSProperties => ({ position: 'absolute', left: b.x, top: b.y, width: b.width, height: b.height, boxSizing: 'border-box', overflow: 'hidden' });

export const panelCss = ({ theme: th }: OverlaySkin): CSSProperties => ({
    background: th.panelBackground, border: `${th.panelBorderWidth}px solid ${th.panelBorderColor}`, borderRadius: th.panelRadius,
    backdropFilter: th.panelBlur ? `blur(${th.panelBlur}px)` : undefined, boxShadow: th.panelShadow ? '0 10px 30px rgba(0,0,0,0.35)' : undefined,
});

export const typeCss = (d: OverlaySkin): CSSProperties => textCss(text({ fontFamily: d.font, color: d.textColor, shadow: d.textShadow, fontSize: d.fontSize, fontWeight: '600' }));
