// Dibuja el overlay «Último sonido» al tamaño de su lienzo. Es el mismo componente en OBS y en la vista previa del panel.
import { useEffect, useRef, useState } from 'react';
import { OVERLAY_KEYFRAMES } from '../music-overlay/MusicOverlayRenderer';
import { useGoogleFonts } from '../music-overlay/utils';
import { PlatformIcon } from '../../pages/features/song-request-extension/components/PlatformIcon';
import type { LastDesign, LastState } from './model';
import { canvasCss, panelCss, rectCss, showHideCss, typeCss, useGone, type StageT } from './stage';

interface Props { state: LastState; /** Cuándo llegó state (Date.now()): el reloj de OBS puede no coincidir con el del servidor. */ receivedAt: number; design: LastDesign; t: StageT; forceVisible?: boolean }

export default function LastStage({ state, receivedAt, design: d, t, forceVisible }: Props) {
    useGoogleFonts([d.font], 'so-fonts');
    const sound = state.sound;
    const left = !sound ? 0 : state.hideAfterS > 0 ? state.hideAfterS * 1000 - sound.ageMs - (Date.now() - receivedAt) : Infinity;
    const [, tick] = useState(0);
    useEffect(() => {
        if (!Number.isFinite(left) || left <= 0) return;
        const id = window.setTimeout(() => tick(n => n + 1), left + 20);
        return () => window.clearTimeout(id);
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [sound?.startedAt, state.hideAfterS, receivedAt]);

    const hide = !forceVisible && left <= 0;
    const gone = useGone(hide, d.exit);
    const shown = useRef(sound);
    if (!hide) shown.current = sound;
    const s = shown.current;
    if (gone || !s) return <div style={canvasCss(d)} />;

    const line = { display: 'flex', alignItems: 'center', gap: 8, whiteSpace: 'nowrap' } as const;
    const cut = { overflow: 'hidden', textOverflow: 'ellipsis', minWidth: 0 } as const;
    return (
        <div style={{ ...canvasCss(d), ...typeCss(d) }}>
            <style>{OVERLAY_KEYFRAMES}</style>
            {/* La clave cambia con cada sonido: vuelve a correr la entrada */}
            <div key={hide ? 'out' : s.startedAt} style={{ position: 'absolute', inset: 0, animation: showHideCss(hide ? d.exit : d.enter, !hide) }}>
                {d.card.enabled && <div style={{ ...rectCss(d.card), ...panelCss(d) }} />}
                {d.title.enabled && (
                    <div style={{ ...rectCss(d.title), ...line, fontSize: Math.round(d.fontSize * 0.6), fontWeight: 800, color: d.theme.accent }}><span style={cut}>{d.titleText.trim() || t('lastTitle')}</span></div>
                )}
                {d.sound.enabled && <div style={{ ...rectCss(d.sound), ...line, fontSize: Math.round(d.fontSize * 1.25), fontWeight: 900 }}><span style={cut}>{s.name}</span></div>}
                {d.viewer.enabled && s.viewer && (
                    <div style={{ ...rectCss(d.viewer), ...line, fontSize: Math.round(d.fontSize * 0.85), color: d.secondaryColor }}>
                        {d.showPlatform && s.platform && <span style={{ display: 'inline-flex', fontSize: '0.85em' }}><PlatformIcon platform={s.platform} className="w-[1em] h-[1em]" /></span>}
                        <span style={cut}>{s.viewer}</span>
                    </div>
                )}
            </div>
        </div>
    );
}
