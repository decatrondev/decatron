// Dibuja el overlay «Ranking» al tamaño de su lienzo. Es el mismo componente en OBS y en la vista previa del panel.
import { useEffect, useLayoutEffect, useRef, useState } from 'react';
import type { CSSProperties, ReactNode } from 'react';
import { OVERLAY_KEYFRAMES, textCss } from '../music-overlay/MusicOverlayRenderer';
import { text } from '../music-overlay/defaults';
import { useGoogleFonts } from '../music-overlay/utils';
import { PlatformIcon } from '../../pages/features/song-request-extension/components/PlatformIcon';
import type { OverlayBlock, RankDesign, RankList, RankRow, RankState, ShowHideAnimation } from './model';

/** Textos del overlay (namespace soundlibrary, overlays.stage.*), en el idioma del canal. */
export type StageT = (key: string) => string;

const KEYFRAMES = '@keyframes soRow { 0% { background: var(--so-accent); } 100% { background: transparent; } }';

function showHideCss(a: ShowHideAnimation, entering: boolean): string | undefined {
    if (a.type === 'none') return undefined;
    const dir = a.type === 'slide' || a.type === 'bounce' ? `-${a.direction}` : '';
    return `mo-${entering ? 'in' : 'out'}-${a.type}${dir} ${a.durationMs}ms ${a.easing} both`;
}

const idOf = (r: RankRow) => `${r.platform}:${r.name}`;

/** Quién entró o subió de puesto desde la lista anterior. Con otro período la lista es otra: no se resalta a nadie. */
function useMoved(lists: RankList[], period: string) {
    const prev = useRef<{ period: string; pos: Map<string, number> } | null>(null);
    const [moved, setMoved] = useState<Set<string>>(new Set());
    const key = period + JSON.stringify(lists.map(l => l.rows.map(r => [idOf(r), r.position])));
    useEffect(() => {
        const pos = new Map(lists.flatMap(l => l.rows.map(r => [idOf(r), r.position] as const)));
        const before = prev.current;
        prev.current = { period, pos };
        if (!before || before.period !== period) return;
        setMoved(new Set([...pos].filter(([id, p]) => p < (before.pos.get(id) ?? Infinity)).map(([id]) => id)));
        const id = window.setTimeout(() => setMoved(new Set()), 1500);
        return () => window.clearTimeout(id);
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [key]);
    return moved;
}

/** Solo se ven las filas que entran enteras en el alto del bloque. */
function FitRows({ children }: { children: ReactNode[] }) {
    const ref = useRef<HTMLDivElement>(null);
    const [fit, setFit] = useState(children.length);
    useLayoutEffect(() => {
        const el = ref.current;
        if (!el) return;
        const kids = Array.from(el.children) as HTMLElement[];
        const cut = kids.findIndex(k => k.offsetTop + k.offsetHeight > el.clientHeight + 1);
        const n = cut < 0 ? kids.length : cut;
        if (n !== fit) setFit(n);
    });
    return (
        <div ref={ref} style={{ flex: '1 1 0', minHeight: 0, overflow: 'hidden', position: 'relative', display: 'flex', flexDirection: 'column', gap: 4 }}>
            {children.map((c, i) => <div key={i} style={{ flexShrink: 0, visibility: i < fit ? 'visible' : 'hidden' }}>{c}</div>)}
        </div>
    );
}

interface Props { state: RankState; design: RankDesign; t: StageT; /** Vista previa: siempre visible. */ forceVisible?: boolean }

export default function RankStage({ state, design: d, t, forceVisible }: Props) {
    useGoogleFonts([d.font], 'so-fonts');
    const th = d.theme;
    const fs = d.fontSize;
    const moved = useMoved(state.lists, state.period);
    const isEmpty = state.lists.every(l => l.rows.length === 0);
    const hide = !forceVisible && (!state.live || (isEmpty && d.empty === 'hide'));

    // Al esconderse se anima la salida con lo último que se veía; después no se dibuja nada
    const [gone, setGone] = useState(hide);
    const shown = useRef(state);
    if (!hide) shown.current = state;
    useEffect(() => {
        if (!hide) { setGone(false); return; }
        const id = window.setTimeout(() => setGone(true), d.exit.type === 'none' ? 0 : d.exit.durationMs);
        return () => window.clearTimeout(id);
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [hide]);
    const box: CSSProperties = { position: 'relative', width: d.canvas.width, height: d.canvas.height, ['--mo-w' as string]: `${d.canvas.width}px`, ['--mo-h' as string]: `${d.canvas.height}px` };
    if (hide && gone) return <div style={box} />;
    const s = shown.current;

    const panel = (key: string, b: OverlayBlock, extra: CSSProperties, children: ReactNode) => (
        <div key={key} style={{
            position: 'absolute', left: b.x, top: b.y, width: b.width, height: b.height, boxSizing: 'border-box', overflow: 'hidden',
            background: th.panelBackground, border: `${th.panelBorderWidth}px solid ${th.panelBorderColor}`, borderRadius: th.panelRadius,
            backdropFilter: th.panelBlur ? `blur(${th.panelBlur}px)` : undefined, boxShadow: th.panelShadow ? '0 10px 30px rgba(0,0,0,0.35)' : undefined,
            padding: '12px 18px', display: 'flex',
            ...textCss(text({ fontFamily: d.font, color: d.textColor, shadow: d.textShadow, fontSize: fs, fontWeight: '600' })), ...extra,
        }}>{children}</div>
    );
    const row = (r: RankRow, icon: boolean) => (
        <div key={idOf(r)} style={{
            display: 'flex', alignItems: 'center', gap: 8, padding: '3px 6px', borderRadius: Math.max(4, th.panelRadius / 2), minWidth: 0,
            animation: d.animateChanges && moved.has(idOf(r)) ? 'soRow 1.4s ease-out' : undefined, ['--so-accent' as string]: th.accent,
        }}>
            <span style={{ minWidth: '1.2em', fontWeight: 900, color: r.position <= 3 ? th.accent : d.secondaryColor }}>{r.position}</span>
            {icon && d.show.platform && r.platform && <span style={{ display: 'inline-flex', fontSize: '0.8em' }}><PlatformIcon platform={r.platform} className="w-[1em] h-[1em]" /></span>}
            <span style={{ flex: 1, minWidth: 0, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{r.name}</span>
            {d.show.count && <span style={{ color: d.secondaryColor, fontWeight: 800 }}>{r.count}</span>}
        </div>
    );
    const none = <div style={{ color: d.secondaryColor, fontSize: Math.round(fs * 0.75) }}>{d.titles.empty.trim() || t('rankEmpty')}</div>;

    return (
        <div style={box}>
            <style>{OVERLAY_KEYFRAMES + KEYFRAMES}</style>
            <div key={hide ? 'out' : 'in'} style={{ position: 'absolute', inset: 0, animation: showHideCss(hide ? d.exit : d.enter, !hide) }}>
                {d.title.enabled && panel('title', d.title, { flexDirection: 'column', justifyContent: 'center' }, (
                    <>
                        <div style={{ fontWeight: 900, whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis' }}>{d.titles.title.trim() || t('rankTitle')}</div>
                        {d.show.period && <div style={{ fontSize: Math.round(fs * 0.62), color: d.secondaryColor, fontWeight: 700 }}>{t(`period.${s.period}`)}</div>}
                    </>
                ))}
                {d.list.enabled && panel('list', d.list, { gap: 18 }, s.lists.map((l, i) => (
                    <div key={l.platform ?? i} style={{ flex: 1, minWidth: 0, display: 'flex', flexDirection: 'column', gap: 6 }}>
                        {l.platform && <div style={{ fontSize: Math.round(fs * 0.7), fontWeight: 800, color: d.secondaryColor }}>{l.platform === 'kick' ? 'Kick' : 'Twitch'}</div>}
                        {l.rows.length > 0 ? <FitRows>{l.rows.map(r => row(r, !l.platform))}</FitRows> : none}
                    </div>
                )))}
            </div>
        </div>
    );
}
