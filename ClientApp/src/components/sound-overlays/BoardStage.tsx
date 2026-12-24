// Dibuja el overlay «Tablero en pantalla» al tamaño de su lienzo. Es el mismo componente en OBS y en la vista previa del panel.
import { useEffect, useRef, useState } from 'react';
import type { CSSProperties } from 'react';
import { OVERLAY_KEYFRAMES } from '../music-overlay/MusicOverlayRenderer';
import { useGoogleFonts } from '../music-overlay/utils';
import { PlatformIcon } from '../../pages/features/song-request-extension/components/PlatformIcon';
import type { BoardDesign, BoardState, BoardWay } from './model';
import { canvasCss, panelCss, rectCss, showHideCss, typeCss, useGone, type StageT } from './stage';

interface Props { state: BoardState; design: BoardDesign; t: StageT; forceVisible?: boolean }

const cut: CSSProperties = { overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap', minWidth: 0 };

export default function BoardStage({ state, design: d, t, forceVisible }: Props) {
    useGoogleFonts([d.font], 'so-fonts');
    const pages = Math.max(1, Math.ceil(state.sounds.length / state.perPage));
    const [turn, setTurn] = useState(0);
    useEffect(() => {
        if (pages < 2) return;
        const id = window.setInterval(() => setTurn(n => n + 1), state.rotateS * 1000);
        return () => window.clearInterval(id);
    }, [pages, state.rotateS]);

    const hide = !forceVisible && state.sounds.length === 0;
    const gone = useGone(hide, d.exit);
    const shown = useRef(state);
    if (!hide) shown.current = state;
    if (gone) return <div style={canvasCss(d)} />;
    const s = shown.current;
    const total = Math.max(1, Math.ceil(s.sounds.length / s.perPage));
    const page = turn % total; // si quitan botones no queda en una página que ya no existe
    const list = s.sounds.slice(page * s.perPage, (page + 1) * s.perPage);
    const columns = Math.min(d.columns, s.perPage);
    const rows = Math.ceil(s.perPage / columns);
    const n = (v: number) => v.toLocaleString(s.lang === 'en' ? 'en-US' : 'es');
    const fs = d.fontSize;

    const way = (w: BoardWay) => w.kind === 'command' ? w.command + (d.show.role && w.role && w.role !== 'everyone' ? ` · ${t(`role.${w.role}`)}` : '')
        : w.kind === 'tip' ? t('tipFrom', { amount: `${n(w.tipMin ?? 0)} ${s.currency ?? ''}`.trim() })
            : w.cost != null ? t('points', { n: n(w.cost) }) : w.title;

    return (
        <div style={{ ...canvasCss(d), ...typeCss(d) }}>
            <style>{OVERLAY_KEYFRAMES}</style>
            <div key={hide ? 'out' : 'in'} style={{ position: 'absolute', inset: 0, animation: showHideCss(hide ? d.exit : d.enter, !hide) }}>
                {d.title.enabled && (
                    <div style={{ ...rectCss(d.title), ...panelCss(d), padding: '0 20px', display: 'flex', alignItems: 'center', gap: 12, fontWeight: 900 }}>
                        <span style={{ ...cut, flex: 1 }}>{d.titleText.trim() || t('boardTitle')}</span>
                        {d.show.page && total > 1 && <span style={{ fontSize: Math.round(fs * 0.7), color: d.secondaryColor }}>{page + 1}/{total}</span>}
                    </div>
                )}
                {d.grid.enabled && (
                    // La clave cambia con cada página: vuelve a correr la entrada
                    <div key={page} style={{ ...rectCss(d.grid), display: 'grid', gap: 10, gridTemplateColumns: `repeat(${columns}, minmax(0, 1fr))`, gridTemplateRows: `repeat(${rows}, minmax(0, 1fr))`, animation: showHideCss(d.enter, true) }}>
                        {list.map(b => (
                            <div key={b.id} data-sound={b.id} style={{ ...panelCss(d), boxSizing: 'border-box', padding: '10px 14px', overflow: 'hidden', display: 'flex', flexDirection: 'column', justifyContent: 'center', gap: 4 }}>
                                <div style={{ display: 'flex', alignItems: 'center', gap: 10, minWidth: 0 }}>
                                    {d.show.image && b.imageUrl && <img src={b.imageUrl} alt="" onError={e => { e.currentTarget.style.display = 'none'; }} style={{ width: fs * 1.6, height: fs * 1.6, flexShrink: 0, objectFit: 'cover', borderRadius: Math.min(d.theme.panelRadius, 12) }} />}
                                    <span style={{ ...cut, fontWeight: 900 }}>{b.name}</span>
                                </div>
                                {b.ways.map((w, i) => (
                                    <div key={i} style={{ display: 'flex', alignItems: 'center', gap: 6, fontSize: Math.round(fs * 0.72), lineHeight: 1.25, color: w.kind === 'command' ? d.theme.accent : d.secondaryColor, minWidth: 0 }}>
                                        {w.platform && <span style={{ display: 'inline-flex', flexShrink: 0 }}><PlatformIcon platform={w.platform} className="w-[1em] h-[1em]" /></span>}
                                        <span style={cut}>{way(w)}</span>
                                    </div>
                                ))}
                            </div>
                        ))}
                    </div>
                )}
            </div>
        </div>
    );
}
