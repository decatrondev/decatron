// Dibuja el overlay de la Cola de jugadores al tamaño del lienzo del diseño. Es el mismo componente en OBS y en la vista previa
// del panel. Las animaciones salen de comparar la cola nueva con la anterior: quién entró, quién pasó al final y si cambió el modo.
import { useEffect, useLayoutEffect, useRef, useState } from 'react';
import type { CSSProperties, ReactNode } from 'react';
import { OVERLAY_KEYFRAMES, textCss } from '../../music-overlay/MusicOverlayRenderer';
import { text } from '../../music-overlay/defaults';
import { useGoogleFonts } from '../../music-overlay/utils';
import { PlatformIcon } from '../../../pages/features/song-request-extension/components/PlatformIcon';
import { fill, parseUtc } from './model';
import type { BlockId, QueueBlock, QueueOverlayDesign, QueuePerson, QueueSnapshot, ShowHideAnimation } from './model';

/** Traducción de los textos de siempre (namespace playerqueue, overlay.stage.*), en el idioma del canal. */
export type StageT = (key: string, vars?: Record<string, unknown>) => string;

interface Props {
    snapshot: QueueSnapshot;
    design: QueueOverlayDesign;
    t: StageT;
    /** Milisegundos que el reloj del servidor va adelantado respecto al del navegador (para la cuenta regresiva). */
    clockOffset?: number;
    /** Variante del enlace: solo la gente de esa plataforma. */
    platform?: 'twitch' | 'kick' | null;
    /** Vista previa del editor: siempre visible aunque la cola esté cerrada y con «ocultar». */
    forceVisible?: boolean;
}

const PQ_KEYFRAMES = `
@keyframes pqJoin { from { opacity: 0; transform: translateX(-24px); } to { opacity: 1; transform: none; } }
@keyframes pqToEnd { 0% { opacity: 0.2; transform: translateY(-16px); } 60% { opacity: 1; } 100% { opacity: 1; transform: none; } }
@keyframes pqCalled { 0%, 100% { box-shadow: 0 0 0 0 var(--pq-accent); } 50% { box-shadow: 0 0 0 3px var(--pq-accent); } }
@keyframes pqMode { 0% { filter: brightness(1); } 30% { filter: brightness(1.8); } 100% { filter: brightness(1); } }
`;

function showHideCss(a: ShowHideAnimation, entering: boolean): string | undefined {
    if (a.type === 'none') return undefined;
    const dir = a.type === 'slide' || a.type === 'bounce' ? `-${a.direction}` : '';
    return `mo-${entering ? 'in' : 'out'}-${a.type}${dir} ${a.durationMs}ms ${a.easing} both`;
}

/** Recuerda quién estaba y en qué orden para saber a quién animar. Las marcas duran lo que dura la animación. */
function useChanges(snapshot: QueueSnapshot, waiting: QueuePerson[], durationMs: number) {
    const prev = useRef<{ ids: number[]; mode: string | null } | null>(null);
    const [joined, setJoined] = useState<Set<number>>(new Set());
    const [toEnd, setToEnd] = useState<Set<number>>(new Set());
    const [modeFlash, setModeFlash] = useState(0);
    const ids = waiting.map(p => p.id);
    const key = ids.join(',') + '|' + (snapshot.mode?.name ?? '');

    useEffect(() => {
        const before = prev.current;
        prev.current = { ids, mode: snapshot.mode?.name ?? null };
        if (!before) return;
        const known = new Set(before.ids);
        const fresh = ids.filter(id => !known.has(id));
        // Pasó al final: ya estaba, no era el último y ahora sí lo es
        const last = ids[ids.length - 1];
        const moved = last != null && known.has(last) && before.ids[before.ids.length - 1] !== last && ids.length > 1 ? [last] : [];
        if (fresh.length) setJoined(new Set(fresh));
        if (moved.length) setToEnd(new Set(moved));
        if (before.mode !== null && before.mode !== (snapshot.mode?.name ?? null)) setModeFlash(n => n + 1);
        const t = window.setTimeout(() => { setJoined(new Set()); setToEnd(new Set()); }, durationMs + 100);
        return () => window.clearTimeout(t);
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [key]);

    return { joined, toEnd, modeFlash };
}

/** Segundos que le quedan a quien le toca (se actualiza cada segundo solo si hay alguien llamado). */
function useNow(active: boolean, clockOffset: number) {
    const [now, setNow] = useState(() => Date.now() + clockOffset);
    useEffect(() => {
        if (!active) return;
        setNow(Date.now() + clockOffset);
        const id = window.setInterval(() => setNow(Date.now() + clockOffset), 1000);
        return () => window.clearInterval(id);
    }, [active, clockOffset]);
    return now;
}

/**
 * Lista que muestra solo a quienes entran enteros en su bloque (en la barra, una sola fila; en lista y tarjeta, lo que da el alto).
 * Los que no entran no se dibujan cortados: se suman al «… y N más», que va fuera de la lista y siempre se ve.
 */
function FitList({ items, row, gap, hiddenBefore, more }: { items: ReactNode[]; row: boolean; gap: number; hiddenBefore: number; more: (n: number) => ReactNode }) {
    const ref = useRef<HTMLDivElement>(null);
    const [fit, setFit] = useState(items.length);
    useLayoutEffect(() => {
        const el = ref.current;
        if (!el) return;
        const limit = el.clientHeight + 1;
        let n = 0;
        for (const kid of Array.from(el.children) as HTMLElement[]) {
            if (kid.offsetTop + kid.offsetHeight > limit) break;
            n++;
        }
        if (n !== fit) setFit(n);
    });
    const hidden = hiddenBefore + Math.max(0, items.length - fit);
    return (
        <div style={{ flex: '1 1 0', minHeight: 0, minWidth: 0, display: 'flex', flexDirection: row ? 'row' : 'column', alignItems: row ? 'flex-start' : undefined, gap: row ? 10 : 2 }}>
            <div ref={ref} style={{
                flex: row ? '0 1 auto' : '0 1 auto', minWidth: 0, minHeight: 0, maxHeight: '100%', overflow: 'hidden', position: 'relative',
                display: 'flex', flexDirection: row ? 'row' : 'column', flexWrap: row ? 'wrap' : 'nowrap', alignItems: row ? 'center' : undefined, alignContent: 'flex-start', gap,
            }}>
                {items.map((node, i) => <div key={i} style={{ visibility: i < fit ? 'visible' : 'hidden', minWidth: 0, display: 'flex' }}>{node}</div>)}
            </div>
            {hidden > 0 && more(hidden)}
        </div>
    );
}

export default function QueueStage({ snapshot, design: d, t, clockOffset = 0, platform, forceVisible }: Props) {
    useGoogleFonts([d.font], 'pq-fonts');
    const th = d.theme;
    const bar = d.layout === 'bar';
    const compact = d.layout === 'card';
    const fs = d.fontSize;

    const onlyMine = (list: QueuePerson[]) => platform ? list.filter(p => p.platform === platform) : list;
    // Primero a quien le toca (tiene que confirmar): si no entran todos, es el que no puede quedar oculto
    const group = onlyMine(snapshot.group).slice().sort((a, b) => Number(b.status === 'called') - Number(a.status === 'called'));
    const waiting = onlyMine(snapshot.waiting);
    const waitingTotal = platform ? waiting.length : snapshot.waitingCount;
    const { joined, toEnd, modeFlash } = useChanges(snapshot, waiting, d.anim.durationMs);
    const anyCalled = group.some(p => p.status === 'called' && p.callDeadline);
    const now = useNow(anyCalled && d.show.countdown, clockOffset);

    const closed = !snapshot.isOpen || !snapshot.enabled;
    // Con «ocultar», al cerrar se anima la salida y después no se dibuja nada
    const [gone, setGone] = useState(closed && d.closed === 'hide');
    const [leaving, setLeaving] = useState(false);
    const hide = closed && d.closed === 'hide' && !forceVisible;
    useEffect(() => {
        if (hide) {
            if (gone) return;
            setLeaving(true);
            const id = window.setTimeout(() => { setGone(true); setLeaving(false); }, d.exit.type === 'none' ? 0 : d.exit.durationMs);
            return () => window.clearTimeout(id);
        }
        setGone(false);
        setLeaving(false);
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [hide]);
    if (gone && hide) return <div style={{ width: d.canvas.width, height: d.canvas.height }} />;

    const vars = {
        command: snapshot.joinCommand ?? '', count: waitingTotal, mode: snapshot.mode?.name ?? '', slots: snapshot.freeSlots, channel: snapshot.display,
    };
    const custom = (key: keyof QueueOverlayDesign['titles'], fallback: string) => d.titles[key].trim() ? fill(d.titles[key], vars) : fallback;

    const panel = (id: BlockId, b: QueueBlock, children: ReactNode, extra?: CSSProperties) => (
        <div key={id === 'header' ? `header-${modeFlash}` : id} style={{
            position: 'absolute', left: b.x, top: b.y, width: b.width, height: b.height, boxSizing: 'border-box', overflow: 'hidden',
            background: th.panelBackground, border: `${th.panelBorderWidth}px solid ${th.panelBorderColor}`, borderRadius: th.panelRadius,
            backdropFilter: th.panelBlur ? `blur(${th.panelBlur}px)` : undefined,
            boxShadow: th.panelShadow ? '0 10px 30px rgba(0,0,0,0.35)' : undefined,
            padding: compact ? '8px 14px' : bar ? '10px 16px' : '14px 18px',
            display: 'flex', flexDirection: 'column', justifyContent: bar ? 'center' : 'flex-start', gap: compact ? 4 : 8,
            ...textCss(text({ fontFamily: d.font, color: d.textColor, shadow: d.textShadow, fontSize: fs, fontWeight: '600' })),
            ...extra,
        }}>{children}</div>
    );

    const small: CSSProperties = { fontSize: Math.round(fs * 0.62), color: d.secondaryColor, fontWeight: 700, textTransform: 'uppercase', letterSpacing: 1, whiteSpace: 'nowrap' };
    const chip: CSSProperties = { fontSize: Math.round(fs * 0.58), fontWeight: 800, padding: '2px 8px', borderRadius: 999, border: `1px solid ${th.panelBorderColor}`, color: d.secondaryColor, whiteSpace: 'nowrap' };

    const person = (p: QueuePerson, index: number | null, inGroup: boolean) => {
        const called = inGroup && p.status === 'called';
        const left = called && p.callDeadline ? Math.max(0, Math.ceil((parseUtc(p.callDeadline) - now) / 1000)) : null;
        const anim = joined.has(p.id) && d.anim.join ? `pqJoin ${d.anim.durationMs}ms ease-out both`
            : toEnd.has(p.id) && d.anim.toEnd ? `pqToEnd ${d.anim.durationMs}ms ease-out both`
                : called && d.anim.called ? 'pqCalled 1.4s ease-in-out infinite' : undefined;
        return (
            <div key={p.id} style={{
                display: 'flex', alignItems: 'center', gap: 8, minWidth: 0, flex: bar ? '0 0 auto' : '1 1 auto',
                padding: compact ? '2px 6px' : '4px 10px', borderRadius: Math.max(6, th.panelRadius / 2),
                background: called ? `color-mix(in srgb, ${th.accent} 22%, transparent)` : 'transparent',
                animation: anim, ['--pq-accent' as string]: th.accent,
                fontSize: compact ? Math.round(fs * 0.85) : fs,
            }}>
                {index != null && d.show.position && <span style={{ color: d.secondaryColor, fontWeight: 800, minWidth: '1.3em', fontSize: '0.8em' }}>{index}</span>}
                {d.show.platform && <span style={{ display: 'inline-flex', fontSize: '0.8em' }}><PlatformIcon platform={p.platform} className="w-[1em] h-[1em]" /></span>}
                <span style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap', minWidth: 0, maxWidth: bar ? Math.round(fs * 7) : undefined }}>{p.name}</span>
                {d.show.priority && p.prioritized && <span title={t('priority')}>⭐</span>}
                {d.show.role && p.role && <span style={{ ...chip, fontSize: '0.55em' }}>{p.role}</span>}
                {left != null && d.show.countdown && (
                    <span style={{ marginLeft: 'auto', fontSize: '0.7em', fontWeight: 800, color: th.accent, whiteSpace: 'nowrap' }}>
                        {t('countdown', { time: `${Math.floor(left / 60)}:${String(left % 60).padStart(2, '0')}` })}
                    </span>
                )}
            </div>
        );
    };

    const moreLine = (n: number) => (
        <div style={{ color: d.secondaryColor, fontSize: Math.round(fs * 0.7), padding: compact ? '0 6px' : bar ? '6px 4px' : '2px 10px', whiteSpace: 'nowrap', flexShrink: 0 }}>
            {d.titles.more.trim() ? fill(d.titles.more, { ...vars, count: n }) : t('more', { count: n })}
        </div>
    );
    const fitList = (people: ReactNode[], hiddenBefore = 0) => (
        <FitList items={people} row={bar} gap={bar ? 10 : compact ? 2 : 4} hiddenBefore={hiddenBefore} more={moreLine} />
    );

    const blocks: ReactNode[] = [];

    if (d.header.enabled) {
        const status = closed ? custom('closed', t('closed')) : t('open');
        blocks.push(panel('header', d.header, (
            <>
                <div style={{ fontSize: compact ? Math.round(fs * 0.95) : Math.round(fs * 1.1), fontWeight: 900, whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis' }}>
                    {custom('header', t('title'))}
                </div>
                <div style={{ display: 'flex', flexWrap: 'wrap', gap: 6, alignItems: 'center' }}>
                    {d.show.status && <span style={{ ...chip, color: closed ? d.secondaryColor : th.accent, borderColor: closed ? th.panelBorderColor : th.accent }}>{status}</span>}
                    {d.show.mode && snapshot.mode && <span style={chip}>{snapshot.mode.name}</span>}
                    {d.show.slots && snapshot.mode && !closed && (
                        <span style={chip}>{snapshot.freeSlots > 0 ? t('slots', { count: snapshot.freeSlots }) : t('full')}</span>
                    )}
                </div>
            </>
        ), modeFlash && d.anim.modeChange ? { animation: `pqMode ${Math.max(400, d.anim.durationMs)}ms ease-out` } : undefined));
    }

    if (d.playing.enabled) {
        blocks.push(panel('playing', d.playing, (
            <>
                <div style={small}>{custom('playing', t('playing'))}</div>
                {group.length > 0
                    ? fitList(group.map(p => person(p, null, true)))
                    : d.showEmpty && <div style={{ color: d.secondaryColor, fontSize: Math.round(fs * 0.75) }}>{t('emptyPlaying')}</div>}
            </>
        )));
    }

    if (d.next.enabled) {
        const shown = waiting.slice(0, d.nextCount);
        const rest = waitingTotal - shown.length;
        blocks.push(panel('next', d.next, (
            <>
                <div style={small}>
                    {custom('next', t('next'))}{d.show.waitingCount && waitingTotal > 0 ? ` · ${waitingTotal}` : ''}
                </div>
                {shown.length > 0 ? fitList(shown.map((p, i) => person(p, i + 1, false)), rest) : d.showEmpty && <div style={{ color: d.secondaryColor, fontSize: Math.round(fs * 0.75) }}>{custom('empty', t('empty'))}</div>}
            </>
        )));
    }

    if (d.call.enabled) {
        const line = closed
            ? custom('closed', t('closed'))
            : d.titles.call.trim() ? fill(d.titles.call, vars) : snapshot.joinCommand ? t('call', { command: snapshot.joinCommand }) : '';
        if (line) {
            blocks.push(panel('call', d.call, (
                <div style={{ fontSize: Math.round(fs * 0.8), fontWeight: 800, textAlign: 'center', color: closed ? d.secondaryColor : d.textColor }}>{line}</div>
            ), { justifyContent: 'center', alignItems: 'center' }));
        }
    }

    const entering = !hide && !leaving;
    const anim = leaving ? showHideCss(d.exit, false) : entering && closed === false ? showHideCss(d.enter, true) : undefined;
    return (
        <div style={{ position: 'relative', width: d.canvas.width, height: d.canvas.height, ['--mo-w' as string]: `${d.canvas.width}px`, ['--mo-h' as string]: `${d.canvas.height}px` }}>
            <style>{OVERLAY_KEYFRAMES + PQ_KEYFRAMES}</style>
            <div key={closed ? 'c' : 'o'} style={{ position: 'absolute', inset: 0, animation: anim }}>
                {blocks}
            </div>
        </div>
    );
}
