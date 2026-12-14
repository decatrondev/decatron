// Overlay de OBS del Árbol de regalos (A6) dibujado sobre un lienzo de 1920×1080. Es EL MISMO componente en OBS y en las vistas
// previas del panel: no decide nada, dibuja la foto del árbol, el aviso actual y la apertura actual que le pasa quien lo usa.
import { useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react';
import type { CSSProperties, ReactNode } from 'react';
import QRCode from 'qrcode';
import TreeScene, { decorFits, treeBounds, type PlacedGift } from '../TreeScene';
import Ornament from '../Ornament';
import GiftBox from '../GiftBox';
import TreeStar from '../TreeStar';
import Decoration from '../Decoration';
import FormattedMessage from '../FormattedMessage';
import { sceneLayout } from '../art';
import { BrandMark } from '../../../brand/BrandMark';
import { OVERLAY_KEYFRAMES, textCss } from '../../music-overlay/MusicOverlayRenderer';
import { text } from '../../music-overlay/defaults';
import { useGoogleFonts } from '../../music-overlay/utils';
import { OVERLAY_CANVAS, fillTitle } from './model';
import type { BlockId, GiftTreeAlert, GiftTreeSnapshot, OpenAlert, OpenStage, OverlayBlock, ShowHideAnimation } from './model';
import '../giftTree.css';

/** Textos fijos del overlay en el idioma del streamer (los títulos propios del panel mandan si los hay). */
export type OverlayT = (key: string, vars?: Record<string, string | number>) => string;

interface Props {
    snapshot: GiftTreeSnapshot;
    t: OverlayT;
    alert?: GiftTreeAlert | null;
    alertLeaving?: boolean;
    opening?: OpenAlert | null;
    openStage?: OpenStage;
    openingLeaving?: boolean;
    /** Regalos recién llegados: entran cayendo en la escena. */
    freshIds?: Set<number>;
    /** Editor: muestra los bloques aunque no haya aviso ni apertura en curso, para poder ubicarlos. */
    showAllBlocks?: boolean;
    /** Sin animaciones infinitas (miniaturas). */
    still?: boolean;
}

/** Animación CSS de entrada o salida (las mismas que Song Request; sus keyframes vienen de OVERLAY_KEYFRAMES). */
export function showHideCss(a: ShowHideAnimation, entering: boolean): string | undefined {
    if (a.type === 'none') return undefined;
    const dir = a.type === 'slide' || a.type === 'bounce' ? `-${a.direction}` : '';
    return `mo-${entering ? 'in' : 'out'}-${a.type}${dir} ${a.durationMs}ms ${a.easing} both`;
}

export default function GiftTreeStage({ snapshot, t, alert, alertLeaving, opening, openStage = 'opened', openingLeaving, freshIds, showAllBlocks, still }: Props) {
    const a = snapshot.overlay;
    useGoogleFonts([a.font], 'gt-fonts');
    const th = a.theme;

    const panel = (extra?: CSSProperties): CSSProperties => ({
        background: th.panelBackground,
        border: `${th.panelBorderWidth}px solid ${th.panelBorderColor}`,
        borderRadius: th.panelRadius,
        backdropFilter: th.panelBlur ? `blur(${th.panelBlur}px)` : undefined,
        boxShadow: th.panelShadow ? '0 10px 30px rgba(0,0,0,0.35)' : undefined,
        boxSizing: 'border-box', width: '100%', height: '100%', overflow: 'hidden',
        ...textCss(text({ fontFamily: a.font, color: a.textColor, shadow: a.textShadow, fontSize: 28, fontWeight: '600' })),
        ...extra,
    });

    const enabled = (id: BlockId) => id === 'qr' ? snapshot.showQr : id === 'brand' ? snapshot.showBrand : a[id].enabled;
    const place = (b: OverlayBlock, anim?: string): CSSProperties => ({
        position: 'absolute', left: b.x, top: b.y, width: b.width, height: b.height, boxSizing: 'border-box', animation: anim,
        ['--mo-w' as string]: `${b.width}px`, ['--mo-h' as string]: `${b.height}px`,
    });

    const blocks: { id: BlockId; node: ReactNode; anim?: string }[] = [];
    if (enabled('scene')) blocks.push({ id: 'scene', node: <SceneBlock snapshot={snapshot} freshIds={freshIds} still={still} block={a.scene} t={t} /> });
    if (enabled('goal')) blocks.push({ id: 'goal', node: <GoalBlock snapshot={snapshot} t={t} style={panel({ padding: '14px 22px' })} /> });
    if (enabled('qr')) blocks.push({ id: 'qr', node: <QrBlock url={snapshot.publicUrl} caption={a.qrCaption || t('qrCaption')} style={panel({ padding: 14 })} /> });
    if (enabled('brand')) blocks.push({ id: 'brand', node: <BrandBlock block={a.brand} /> });

    if (enabled('alert') && (alert || showAllBlocks)) {
        blocks.push({
            id: 'alert', anim: alert ? showHideCss(alertLeaving ? a.exit : a.enter, !alertLeaving) : undefined,
            node: alert ? <AlertBlock alert={alert} snapshot={snapshot} t={t} block={a.alert} style={panel({ padding: '18px 26px' })} />
                : <Placeholder text={t('placeholderAlert')} style={panel()} />,
        });
    }
    if (enabled('opening') && (opening || showAllBlocks)) {
        blocks.push({
            id: 'opening', anim: opening ? showHideCss(openingLeaving ? a.exit : a.enter, !openingLeaving) : undefined,
            node: opening ? <OpeningBlock gift={opening} stage={openStage} snapshot={snapshot} t={t} style={panel({ padding: 28 })} />
                : <Placeholder text={t('placeholderOpening')} style={panel()} />,
        });
    }

    const confetti = a.confetti && !still && ((opening && openStage === 'opened' && !openingLeaving) || (alert && alert.kind !== 'gift' && !alertLeaving)
        || (alert?.kind === 'gift' && alert.size === 'giant' && !alertLeaving));
    const confettiKey = opening?.id ?? alert?.id ?? 'x';

    return (
        <div style={{ position: 'relative', width: OVERLAY_CANVAS.width, height: OVERLAY_CANVAS.height, overflow: 'hidden' }}>
            <style>{OVERLAY_KEYFRAMES}{`
                @keyframes gtoFall { 0% { transform: translateY(-40px) rotate(0deg); opacity: 1 } 100% { transform: translateY(1100px) rotate(720deg); opacity: 0.9 } }
                @keyframes gtoBar { from { width: 0 } }
                @keyframes gtoSnow { from { transform: translate3d(0, 0, 0) } to { transform: translate3d(var(--gt-drift), var(--gt-h), 0) } }
            `}</style>
            {blocks.map(({ id, node, anim }) => <div key={id} style={place(a[id], anim)}>{node}</div>)}
            {confetti && <Confetti key={confettiKey} accent={th.accent} />}
        </div>
    );
}

function Placeholder({ text: label, style }: { text: string; style: CSSProperties }) {
    return <div style={{ ...style, display: 'flex', alignItems: 'center', justifyContent: 'center', opacity: 0.55, fontSize: 24, textAlign: 'center', padding: 16 }}>{label}</div>;
}

/** La escena según el modo: el salón completo, solo el árbol (recortado para llenar el bloque) o la escena de nieve para OBS. */
function SceneBlock({ snapshot, freshIds, still, block, t }: { snapshot: GiftTreeSnapshot; freshIds?: Set<number>; still?: boolean; block: OverlayBlock; t: OverlayT }) {
    const sc = snapshot.overlay.sceneStyle;
    const gifts: PlacedGift[] = snapshot.gifts
        .filter(g => g.zone && g.slot != null && (g.zone !== 'under' || sc.showUnder) && (g.zone !== 'room' || sc.showRoom))
        .map(g => ({ id: g.id, zone: g.zone, slot: g.slot!, kind: g.ornament, size: g.size, fresh: freshIds?.has(g.id) }));
    const star = snapshot.starEnabled ? { enabled: true, avatarUrl: snapshot.star?.anonymous ? null : snapshot.star?.avatar, holder: snapshot.star ? (snapshot.star.display ?? t('anonymous')) : null } : undefined;
    const decorations = sc.showDecorations ? snapshot.goals.reached : [];
    const sackCount = sc.showSack ? snapshot.sackCount : 0;
    const common = { tree: snapshot.tree, gifts, star, sackCount, still };

    if (sc.mode === 'snow') {
        const aspect = block.width / Math.max(1, block.height);
        return (
            <div style={{ width: '100%', height: '100%', position: 'relative' }}>
                <TreeScene {...common} scene="snow" decorations={decorations} hideBackground
                    sceneOverride={{ x: 0.5, floor: 0.9, height: 0.8, aspect }}
                    backdrop={<SnowBackdrop sc={sc} still={still} lightsTaken={decorations.includes('lights')} />}>
                    {sc.snowfall && !still && <Snowfall count={sc.snowDensity} color={sc.snowColor} height={block.height} />}
                </TreeScene>
            </div>
        );
    }

    const aspect = sceneLayout(snapshot.scene).aspect;
    if (sc.mode === 'tree') {
        const roomCount = sc.showRoom ? gifts.filter(g => g.zone === 'room').length : 0;
        const r = treeBounds(snapshot.scene, snapshot.tree, { under: sc.showUnder, sack: sackCount > 0, room: roomCount });
        const rw = r.x1 - r.x0, rh = r.y1 - r.y0;
        // Ancho de la escena entera para que lo que ocupa el árbol llene el bloque
        const W = Math.min(block.width / rw, (block.height * aspect) / rh);
        const H = W / aspect;
        return (
            <div style={{ width: '100%', height: '100%', position: 'relative', overflow: 'hidden' }}>
                <div style={{ position: 'absolute', width: W, left: (block.width - rw * W) / 2 - r.x0 * W, top: block.height - r.y1 * H }}>
                    <TreeScene {...common} scene={snapshot.scene} decorations={decorations.filter(d => decorFits(snapshot.scene, d, r))} hideBackground />
                </div>
            </div>
        );
    }

    const w = Math.min(block.width, block.height * aspect);
    return (
        <div style={{ width: '100%', height: '100%', display: 'flex', alignItems: 'flex-end', justifyContent: 'center' }}>
            <div style={{ width: w }}>
                <TreeScene {...common} scene={snapshot.scene} decorations={decorations} className="rounded-2xl" />
            </div>
        </div>
    );
}

/** Fondo de la escena de nieve: brillo detrás del árbol, luces arriba y suelo nevado. Fondo transparente. */
function SnowBackdrop({ sc, still, lightsTaken }: { sc: GiftTreeSnapshot['overlay']['sceneStyle']; still?: boolean; lightsTaken: boolean }) {
    return (
        <>
            {sc.glow && <div className="absolute" style={{ left: '10%', right: '10%', top: '8%', bottom: '4%', background: `radial-gradient(ellipse at 50% 60%, ${sc.glowColor} 0%, transparent 68%)`, zIndex: 1 }} />}
            {sc.lights && !lightsTaken && (
                <div className="absolute" style={{ left: 0, right: 0, top: '2%', zIndex: 12 }}>
                    <Decoration kind="lights" still={still} className="w-full h-auto block" />
                </div>
            )}
            {sc.snowGround && (
                <svg className="absolute" viewBox="0 0 100 20" preserveAspectRatio="none" style={{ left: 0, bottom: 0, width: '100%', height: '17%', zIndex: 14 }}>
                    <path d="M0 20 L0 9 Q14 4 30 6 Q50 2 70 6 Q86 4 100 9 L100 20 Z" fill={sc.groundColor} />
                    <path d="M0 9 Q14 4 30 6 Q50 2 70 6 Q86 4 100 9" fill="none" stroke="#ffffff" strokeOpacity="0.7" strokeWidth="0.6" />
                    <path d="M0 14 Q30 10 55 13 Q80 16 100 13 L100 20 L0 20 Z" fill="#000" fillOpacity="0.06" />
                </svg>
            )}
        </>
    );
}

/** Nieve que cae dentro del bloque (la cantidad la elige el streamer). */
function Snowfall({ count, color, height }: { count: number; color: string; height: number }) {
    const flakes = useMemo(() => Array.from({ length: count }, (_, i) => ({
        left: ((i * 61.8) % 100), size: 3 + ((i * 7) % 6), dur: 6 + ((i * 13) % 70) / 10, delay: -((i * 37) % 120) / 10, drift: ((i * 29) % 40) - 20, op: 0.55 + ((i * 11) % 45) / 100,
    })), [count]);
    return (
        <div className="absolute inset-0 pointer-events-none overflow-hidden" style={{ zIndex: 85, ['--gt-h' as string]: `${height + 30}px` }}>
            {flakes.map((f, i) => (
                <span key={i} style={{ position: 'absolute', top: -12, left: `${f.left}%`, width: f.size, height: f.size, borderRadius: '50%', background: color, opacity: f.op,
                    ['--gt-drift' as string]: `${f.drift}px`, animation: `gtoSnow ${f.dur}s linear ${f.delay}s infinite` }} />
            ))}
        </div>
    );
}

function Avatar({ url, size, accent }: { url: string | null; size: number; accent: string }) {
    if (!url) return null;
    return <img src={url} alt="" style={{ width: size, height: size, borderRadius: '50%', objectFit: 'cover', border: `3px solid ${accent}`, flexShrink: 0 }} />;
}

/** Arte de un regalo: adorno en el árbol, caja en las demás zonas. */
function GiftArt({ ornament, size, className, still }: { ornament: string; size: OpenAlert['size']; className?: string; still?: boolean }) {
    return ornament.startsWith('wrap-')
        ? <GiftBox wrap={ornament} size={size} still={still} className={className} />
        : <Ornament kind={ornament} size={size} still={still} className={className} />;
}

const shrink = (text: ReactNode, size: number) => typeof text === 'string' && text.length > 34 ? Math.round(size * 0.8) : size;

function AlertBlock({ alert, snapshot, t, block, style }: { alert: GiftTreeAlert; snapshot: GiftTreeSnapshot; t: OverlayT; block: OverlayBlock; style: CSSProperties }) {
    const a = snapshot.overlay;
    const st = a[`${alert.kind === 'open' ? 'gift' : alert.kind}Alert`];
    const accent = a.theme.accent;
    const donor = 'donor' in alert ? (alert.donor ?? t('anonymous')) : '';
    let icon: ReactNode = null, title = '', line1: ReactNode = null, line2: ReactNode = null, avatar: string | null = null;
    if (alert.kind === 'gift') {
        icon = <div className="gt-drop" style={{ width: '100%' }}><GiftArt ornament={alert.ornament} size={alert.size} className="w-full h-auto block" /></div>;
        title = st.title ? fillTitle(st.title, { username: donor, amount: alert.amount, day: alert.day }) : t('alertTitle');
        line1 = st.showName ? donor : null;
        line2 = [st.showAmount ? alert.amount : null, st.showDay ? t('forDay', { day: alert.day }) : null].filter(Boolean).join(' · ') || null;
        avatar = st.showAvatar ? alert.avatar : null;
    } else if (alert.kind === 'star') {
        icon = <TreeStar avatarUrl={st.showAvatar ? alert.avatar : null} lit className="w-full h-auto block" />;
        title = st.title ? fillTitle(st.title, { username: donor, amount: alert.amount }) : t('starTitle');
        line1 = st.showName ? t('starLine', { name: donor }) : null;
        line2 = st.showAmount ? alert.amount : null;
    } else if (alert.kind === 'goal') {
        const deco = alert.label || t(`decoration.${alert.decoration}`);
        icon = <Decoration kind={alert.decoration} className="w-full h-auto block" />;
        title = st.title ? fillTitle(st.title, { threshold: alert.threshold, decoration: deco }) : t('goalTitle');
        line1 = st.showName ? deco : null;
        line2 = st.showAmount ? t('goalLine', { count: alert.threshold }) : null;
    }
    const column = st.layout === 'column';
    // El icono nunca se come el bloque: en columna deja lugar al texto debajo
    const textH = st.titleSize * 1.2 + (line1 || avatar ? st.nameSize * 1.25 + 6 : 0) + (line2 ? st.nameSize * 0.8 + 6 : 0);
    const iconPx = column
        ? Math.max(0, Math.min(st.iconSize, block.height - 36 - textH - 10))
        : Math.min(st.iconSize, block.height - 36, block.width * 0.4);
    return (
        <div style={{ ...style, display: 'flex', flexDirection: column ? 'column' : 'row', alignItems: 'center', justifyContent: 'center', gap: column ? 10 : 24, textAlign: column ? 'center' : 'left' }}>
            {iconPx >= 24 && icon && (
                <div style={{ width: iconPx, height: iconPx, flexShrink: 0, display: 'flex', alignItems: 'center', justifyContent: 'center' }}>{icon}</div>
            )}
            <div style={{ minWidth: 0, flex: column ? undefined : 1 }}>
                <div style={{ color: accent, fontSize: st.titleSize, fontWeight: 800, textTransform: 'uppercase', letterSpacing: 1, lineHeight: 1.15 }}>{title}</div>
                {(line1 || avatar) && (
                    <div style={{ display: 'flex', alignItems: 'center', justifyContent: column ? 'center' : 'flex-start', gap: 14, marginTop: 6 }}>
                        <Avatar url={avatar} size={Math.round(st.nameSize * 1.3)} accent={accent} />
                        {line1 && <div style={{ fontWeight: 800, lineHeight: 1.12, overflow: 'hidden', display: '-webkit-box', WebkitLineClamp: 2, WebkitBoxOrient: 'vertical', fontSize: shrink(line1, st.nameSize) } as CSSProperties}>{line1}</div>}
                    </div>
                )}
                {line2 && <div style={{ color: a.secondaryColor, fontSize: Math.round(st.nameSize * 0.65), marginTop: 6 }}>{line2}</div>}
            </div>
        </div>
    );
}

function OpeningBlock({ gift, stage, snapshot, t, style }: { gift: OpenAlert; stage: OpenStage; snapshot: GiftTreeSnapshot; t: OverlayT; style: CSSProperties }) {
    const a = snapshot.overlay;
    const op = a.openingStyle;
    const accent = a.theme.accent;
    const donor = gift.donor ?? t('anonymous');
    const vars = { username: donor, amount: gift.amount, day: gift.day };
    const title = op.title ? fillTitle(op.title, vars) : t('openingTitle');
    const sparks = useMemo(() => Array.from({ length: 16 }, (_, i) => {
        const ang = (i / 16) * Math.PI * 2;
        const r = 180 + (i % 3) * 60;
        return { dx: Math.cos(ang) * r, dy: Math.sin(ang) * r, color: [accent, '#ffffff', '#e0414f', '#f0c75a'][i % 4] };
    }), [accent]);

    if (stage !== 'opened') {
        const burstAnim = { animationDuration: `${op.burstMs}ms` };
        return (
            <div style={{ ...style, display: 'flex', flexDirection: 'column', alignItems: 'center', justifyContent: 'center', gap: 18 }}>
                <div style={{ color: accent, fontSize: Math.round(op.titleSize * 1.25), fontWeight: 800, textTransform: 'uppercase', letterSpacing: 1, textAlign: 'center' }}>{title}</div>
                <div style={{ position: 'relative', width: `${op.boxSize}%`, aspectRatio: '1' }}>
                    <div className={stage === 'waiting' ? 'gt-shake' : 'gt-burst'} style={{ width: '100%', height: '100%', ...(stage === 'burst' ? burstAnim : {}) }}>
                        <GiftArt ornament={gift.ornament} size={gift.size} still className="w-full h-full" />
                    </div>
                    {stage === 'burst' && sparks.map((s, i) => (
                        <span key={i} className="gt-spark" style={{ position: 'absolute', left: '50%', top: '50%', width: 14, height: 14, marginLeft: -7, marginTop: -7, borderRadius: '50%', background: s.color,
                            animationDuration: `${Math.round(op.burstMs * 1.3)}ms`, ['--gt-dx' as string]: `${s.dx}px`, ['--gt-dy' as string]: `${s.dy}px` }} />
                    ))}
                </div>
                <div style={{ fontSize: Math.round(op.nameSize * 0.8), fontWeight: 700, textAlign: 'center' }}>
                    {op.waitingText ? fillTitle(op.waitingText, vars) : op.showName ? t('openingFrom', { name: donor }) : null}
                </div>
            </div>
        );
    }

    const avatar = op.showAvatar ? gift.avatar : null;
    const details = [op.showAmount ? gift.amount : null, op.showDay ? t('forDay', { day: gift.day }) : null].filter(Boolean).join(' · ');
    // Qué contenido se muestra según la disposición (si falta uno, se muestra el otro para no dejar el bloque vacío)
    const wantsMsg = op.layout !== 'drawing' || !gift.drawingUrl;
    const wantsDrawing = op.layout !== 'message' || !gift.message;
    const msg = wantsMsg ? gift.message : null;
    const drawing = wantsDrawing ? gift.drawingUrl : null;
    const msgSize = op.messageSize || ((gift.message?.length ?? 0) > 220 ? 30 : 38);
    const top = op.layout === 'top';
    return (
        <div className="gt-reveal" style={{ ...style, display: 'flex', flexDirection: 'column', gap: 22 }}>
            <div style={{ display: 'flex', alignItems: 'center', gap: 20 }}>
                {op.iconSize > 0 && <div style={{ width: op.iconSize, flexShrink: 0 }}><GiftArt ornament={gift.ornament} size={gift.size} className="w-full h-auto block" /></div>}
                <Avatar url={avatar} size={Math.round(op.nameSize * 1.7)} accent={accent} />
                <div style={{ minWidth: 0 }}>
                    <div style={{ color: accent, fontSize: op.titleSize, fontWeight: 800, textTransform: 'uppercase', letterSpacing: 1 }}>{title}</div>
                    {op.showName && <div style={{ fontSize: shrink(donor, op.nameSize), fontWeight: 800, lineHeight: 1.1, whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis' }}>{donor}</div>}
                    {details && <div style={{ color: a.secondaryColor, fontSize: op.titleSize }}>{details}</div>}
                </div>
            </div>
            <div style={{ flex: 1, minHeight: 0, display: 'flex', flexDirection: top ? 'column' : 'row', alignItems: top ? 'stretch' : 'center', gap: 26, borderTop: `1px solid ${a.theme.panelBorderColor}`, paddingTop: 22 }}>
                {drawing && (
                    <div style={{ flex: msg ? `0 0 ${op.drawingSize}%` : 1, order: top ? 0 : 1, display: 'flex', alignItems: 'center', justifyContent: 'center', minHeight: 0, minWidth: 0 }}>
                        <img src={drawing} alt="" style={{ maxWidth: '100%', maxHeight: '100%', borderRadius: 14, background: '#fff', objectFit: 'contain' }} />
                    </div>
                )}
                {msg && (
                    <div style={{ flex: 1, minWidth: 0, minHeight: 0, maxHeight: '100%', fontSize: msgSize, fontWeight: 500, lineHeight: 1.35, overflow: 'hidden', order: top ? 1 : 0 }}>
                        <FormattedMessage text={msg} />
                    </div>
                )}
                {!msg && !drawing && <div style={{ color: a.secondaryColor, fontSize: 28, alignSelf: 'center' }}>{t('noMessage')}</div>}
            </div>
        </div>
    );
}

function GoalBlock({ snapshot, t, style }: { snapshot: GiftTreeSnapshot; t: OverlayT; style: CSSProperties }) {
    const a = snapshot.overlay;
    const next = snapshot.goals.next;
    const pct = next ? Math.min(100, Math.round((snapshot.goals.paidGifts / next.threshold) * 100)) : 100;
    return (
        <div style={{ ...style, display: 'flex', flexDirection: 'column', justifyContent: 'center', gap: 8 }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', gap: 12, fontSize: 22 }}>
                <span style={{ whiteSpace: 'nowrap', overflow: 'hidden', textOverflow: 'ellipsis' }}>
                    {next ? t('goalNext', { name: next.label || t(`decoration.${next.decorationKey}`) }) : t('goalsDone')}
                </span>
                <span style={{ color: a.secondaryColor, whiteSpace: 'nowrap' }}>{next ? `${snapshot.goals.paidGifts} / ${next.threshold}` : snapshot.goals.paidGifts}</span>
            </div>
            <div style={{ height: 12, borderRadius: 999, background: 'rgba(255,255,255,0.15)', overflow: 'hidden' }}>
                <div style={{ width: `${pct}%`, height: '100%', background: a.theme.accent, borderRadius: 999, animation: 'gtoBar 1s ease-out' }} />
            </div>
        </div>
    );
}

function QrBlock({ url, caption, style }: { url: string; caption: string; style: CSSProperties }) {
    const [src, setSrc] = useState<string | null>(null);
    useEffect(() => {
        let alive = true;
        QRCode.toDataURL(url, { margin: 1, width: 400, errorCorrectionLevel: 'M' }).then(d => { if (alive) setSrc(d); }).catch(() => undefined);
        return () => { alive = false; };
    }, [url]);
    return (
        <div style={{ ...style, display: 'flex', flexDirection: 'column', alignItems: 'center', justifyContent: 'center', gap: 8 }}>
            <div style={{ flex: 1, minHeight: 0, width: '100%', display: 'flex', alignItems: 'center', justifyContent: 'center' }}>
                {src && <img src={src} alt="" style={{ maxWidth: '100%', maxHeight: '100%', aspectRatio: '1', background: '#fff', borderRadius: 10, padding: 6, boxSizing: 'border-box' }} />}
            </div>
            {caption && <div style={{ fontSize: 20, fontWeight: 700, textAlign: 'center', lineHeight: 1.15 }}>{caption}</div>}
        </div>
    );
}

/** La marca de /admin/brand ajustada al bloque (se dibuja a su tamaño y se escala para caber). */
function BrandBlock({ block }: { block: OverlayBlock }) {
    const inner = useRef<HTMLDivElement>(null);
    const [scale, setScale] = useState(1);
    useLayoutEffect(() => {
        const el = inner.current;
        if (!el) return;
        const fit = () => {
            const w = el.scrollWidth || 1, h = el.scrollHeight || 1;
            setScale(Math.min(block.width / w, block.height / h));
        };
        fit();
        const ro = new ResizeObserver(fit);
        ro.observe(el);
        return () => ro.disconnect();
    }, [block.width, block.height]);
    const fallback = <img src="/brand/decatron-lockup-light.png" alt="Decatron" style={{ width: 160, height: 81, display: 'block' }} />;
    return (
        <div style={{ width: '100%', height: '100%', display: 'flex', alignItems: 'center', justifyContent: 'center', overflow: 'visible' }}>
            <div ref={inner} style={{ transform: `scale(${scale})`, transformOrigin: 'center', display: 'inline-block' }}>
                <BrandMark slot="gift-tree-overlay" theme="dark" fallback={fallback} />
            </div>
        </div>
    );
}

function Confetti({ accent }: { accent: string }) {
    const pieces = useMemo(() => {
        const colors = [accent, '#ffffff', '#e0414f', '#2f9a57', '#f0c75a'];
        return Array.from({ length: 70 }, (_, i) => ({
        left: (i * 137) % 1920, delay: ((i * 53) % 1800) / 1000, dur: 2.8 + ((i * 29) % 20) / 10, size: 12 + ((i * 7) % 12),
        color: colors[i % colors.length], round: i % 3 === 0,
        }));
    }, [accent]);
    return (
        <div style={{ position: 'absolute', inset: 0, pointerEvents: 'none', overflow: 'hidden' }}>
            {pieces.map((p, i) => (
                <span key={i} style={{ position: 'absolute', top: 0, left: p.left, width: p.size, height: p.size * 0.6, background: p.color, borderRadius: p.round ? '50%' : 2, animation: `gtoFall ${p.dur}s ${p.delay}s ease-in forwards`, opacity: 0 }} />
            ))}
        </div>
    );
}
