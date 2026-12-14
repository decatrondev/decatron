// Árbol de regalos — tarjeta de la imagen para compartir (A8a), dibujada a tamaño real en píxeles.
// La pasa a PNG shareImage.renderPng. Todo con estilos en línea: la imagen no depende del tema de la página.
import { forwardRef, type CSSProperties, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import TreeScene, { treeBounds, type PlacedGift } from '../TreeScene';
import Ornament from '../Ornament';
import GiftBox from '../GiftBox';
import { sceneLayout, sceneUrl, type GiftSize, type Zone } from '../art';
import { SHARE_FORMATS, type ShareFormat } from './shareImage';

export interface ShareTree {
    channelDisplay: string;
    channelAvatar: string | null;
    year: number;
    scene: string;
    tree: string;
    gifts: PlacedGift[];
    star: { enabled: boolean; avatarUrl?: string | null; holder?: string | null };
    decorations: string[];
    sackCount: number;
    giftCount: number;
    goalsReached: number;
    /** Personas distintas que dejaron regalo (imagen resumen). */
    people: number;
    /** El árbol terminó (modo recuerdo): cambia el título chico y la invitación. */
    over: boolean;
    /** Quien tiene la estrella (ya «Anónimo» si lo es); null si no hay estrella o está apagada. */
    starHolder: string | null;
    /** Enlace sin https:// (decatron.net/tree/canal). */
    link: string;
    qr: string;
    /** Marca chica al pie (decatron.net). */
    host: string;
}

export interface ShareMine { id: number; day: number; zone: Zone; ornament: string; size: GiftSize }

interface Props { format: ShareFormat; tree: ShareTree; mine?: ShareMine | null; summary?: boolean }

const FONT = "'Onest', system-ui, -apple-system, 'Segoe UI', sans-serif";
const ACCENT = '#9db8ff';
const GOLD = '#ffd76a';

/** Medidas de cada formato (px). frame = recuadro de la escena. */
const LAYOUT: Record<ShareFormat, {
    pad: number; avatar: number; kicker: number; title: number; frame: { x: number; y: number; w: number; h: number };
    info: { x: number; y: number; w: number; h: number }; stat: number; qr: number; link: number; mark: number; art: number;
}> = {
    story: { pad: 72, avatar: 128, kicker: 30, title: 66, frame: { x: 56, y: 316, w: 968, h: 1150 }, info: { x: 72, y: 1510, w: 936, h: 330 }, stat: 40, qr: 250, link: 28, mark: 26, art: 150 },
    square: { pad: 52, avatar: 92, kicker: 22, title: 46, frame: { x: 44, y: 188, w: 992, h: 610 }, info: { x: 52, y: 826, w: 976, h: 200 }, stat: 30, qr: 196, link: 22, mark: 20, art: 112 },
    wide: { pad: 84, avatar: 120, kicker: 26, title: 60, frame: { x: 800, y: 60, w: 1060, h: 960 }, info: { x: 84, y: 360, w: 660, h: 640 }, stat: 36, qr: 220, link: 24, mark: 22, art: 140 },
};

const ShareCard = forwardRef<HTMLDivElement, Props>(function ShareCard({ format, tree, mine, summary }, ref) {
    const { t } = useTranslation('gifttree');
    const { w, h } = SHARE_FORMATS[format];
    // El resumen lleva 4 recuadros de datos: en historia y cuadrada la escena cede ese alto
    const base = LAYOUT[format];
    const grow = summary && format !== 'wide' ? (format === 'story' ? 150 : 120) : 0;
    const L = grow ? { ...base, frame: { ...base.frame, h: base.frame.h - grow }, info: { ...base.info, y: base.info.y - grow, h: base.info.h + grow } } : base;
    const wide = format === 'wide';

    // El título se achica si su palabra más larga no entra en el ancho (nombres largos, «Canal_De_Prueba's»)
    const title = t('public.title', { name: tree.channelDisplay });
    const longest = Math.max(...title.split(/\s+/).map(x => x.length), 1);
    const titleWidth = (wide ? L.info.w : w - L.pad * 2) - L.avatar * 1.22;
    const titleSize = Math.round(Math.min(L.title, titleWidth / (longest * 0.6)));

    const header = (
        <div style={{ position: 'absolute', left: L.pad, right: wide ? undefined : L.pad, width: wide ? L.info.w : undefined, top: wide ? L.pad : L.pad - 4, display: 'flex', alignItems: 'center', gap: L.avatar * 0.22 }}>
            {tree.channelAvatar
                ? <img src={tree.channelAvatar} alt="" crossOrigin="anonymous" style={{ width: L.avatar, height: L.avatar, borderRadius: '50%', border: `${Math.round(L.avatar * 0.04)}px solid rgba(157,184,255,.55)`, objectFit: 'cover', flexShrink: 0 }} />
                : <div style={{ width: L.avatar, height: L.avatar, borderRadius: '50%', background: 'rgba(255,255,255,.12)', flexShrink: 0 }} />}
            <div style={{ minWidth: 0 }}>
                <div style={{ fontSize: L.kicker, fontWeight: 700, letterSpacing: '0.14em', textTransform: 'uppercase', color: ACCENT }}>{t(tree.over ? 'memory.kicker' : 'public.kicker', { year: tree.year })}</div>
                <div style={{ ...clamp(2), fontSize: titleSize, fontWeight: 800, lineHeight: 1.08, marginTop: L.kicker * 0.25 }}>{title}</div>
            </div>
        </div>
    );

    const mineArt = mine && (
        <div style={{ width: L.art, height: L.art, flexShrink: 0, display: 'flex', alignItems: 'center', justifyContent: 'center', borderRadius: L.art * 0.2, background: 'rgba(255,215,106,.12)', border: `3px solid ${GOLD}` }}>
            <div style={{ width: L.art * 0.74 }}>
                {mine.zone === 'tree'
                    ? <Ornament kind={mine.ornament} size={mine.size} still className="w-full h-auto block" />
                    : <GiftBox wrap={mine.ornament} size={mine.size} still className="w-full h-auto block" />}
            </div>
        </div>
    );

    const tile = (value: string | number, label: string, key: string) => (
        <div key={key} style={{ minWidth: 0, padding: `${L.stat * 0.35}px ${L.stat * 0.45}px`, borderRadius: L.stat * 0.35, background: 'rgba(255,255,255,.07)', border: '2px solid rgba(255,255,255,.1)' }}>
            <div style={{ ...clamp(1), fontSize: typeof value === 'number' ? L.stat * 1.25 : L.stat * 0.85, fontWeight: 800, lineHeight: 1.15 }}>{value}</div>
            <div style={{ ...clamp(1), fontSize: L.stat * 0.6, color: 'rgba(255,255,255,.72)', marginTop: 4 }}>{label}</div>
        </div>
    );

    const lines: ReactNode = summary ? (
        <div style={{ display: 'flex', flexDirection: 'column', gap: L.stat * 0.4 }}>
            <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: L.stat * 0.3 }}>
                {tile(tree.giftCount, t('share.card.statGifts'), 'g')}
                {tile(tree.people, t('share.card.statPeople'), 'p')}
                {tile(tree.goalsReached, t('share.card.statGoals'), 'm')}
                {tree.starHolder ? tile(tree.starHolder, t('share.card.statStar'), 's') : null}
            </div>
            <div style={{ fontSize: L.stat * 0.8, fontWeight: 700, color: GOLD }}>{t('share.card.thanks')}</div>
        </div>
    ) : mine ? (
        <div style={{ display: 'flex', alignItems: 'center', gap: L.stat * 0.6 }}>
            {mineArt}
            <div style={{ minWidth: 0 }}>
                <div style={{ fontSize: L.stat * 1.1, fontWeight: 800, lineHeight: 1.15 }}>{t('share.card.mineTitle', { day: mine.day })}</div>
                <div style={{ ...clamp(2), fontSize: L.stat * 0.8, color: 'rgba(255,255,255,.78)', marginTop: 6 }}>{t('share.card.mineSub', { name: tree.channelDisplay })}</div>
                <div style={{ fontSize: L.stat * 0.72, fontWeight: 700, color: GOLD, marginTop: L.stat * 0.35 }}>{t('share.card.mineCta')}</div>
            </div>
        </div>
    ) : (
        <div style={{ display: 'flex', flexDirection: 'column', gap: L.stat * 0.3 }}>
            <div style={{ fontSize: L.stat * 1.15, fontWeight: 800 }}>{t('share.card.gifts', { count: tree.giftCount })}</div>
            {tree.goalsReached > 0 && <div style={{ fontSize: L.stat * 0.78, color: 'rgba(255,255,255,.82)' }}>{t('share.card.goals', { count: tree.goalsReached })}</div>}
            {tree.starHolder && <div style={{ ...clamp(1), fontSize: L.stat * 0.78, color: 'rgba(255,255,255,.82)' }}>★ {t('share.card.star', { name: tree.starHolder })}</div>}
            <div style={{ fontSize: L.stat * 0.78, fontWeight: 700, color: GOLD, marginTop: L.stat * 0.2 }}>{t(tree.over ? 'share.card.ctaOver' : 'share.card.cta')}</div>
        </div>
    );

    const qr = (
        <div style={{ display: 'flex', flexDirection: 'column', alignItems: 'center', gap: 10, flexShrink: 0 }}>
            <div style={{ background: '#fff', padding: L.qr * 0.06, borderRadius: L.qr * 0.08 }}>
                <img src={tree.qr} alt="" style={{ width: L.qr, height: L.qr, display: 'block' }} />
            </div>
            <div style={{ fontSize: L.link * 0.82, color: 'rgba(255,255,255,.7)' }}>{t('share.card.scan')}</div>
        </div>
    );

    const link = <div style={{ ...clamp(1), fontSize: L.link, fontWeight: 700, color: ACCENT }}>{tree.link}</div>;

    return (
        <div ref={ref} style={{ width: w, height: h, position: 'relative', overflow: 'hidden', background: '#0b1020', color: '#fff', fontFamily: FONT }}>
            {/* Fondo: la misma escena, desenfocada y oscura */}
            <img src={sceneUrl(tree.scene)} alt="" style={{ position: 'absolute', left: -80, top: -80, width: w + 160, height: h + 160, objectFit: 'cover', filter: 'blur(38px) brightness(.42) saturate(1.15)' }} />
            <div style={{ position: 'absolute', inset: 0, background: 'linear-gradient(180deg, rgba(11,16,32,.55) 0%, rgba(11,16,32,.15) 35%, rgba(11,16,32,.15) 65%, rgba(11,16,32,.8) 100%)' }} />

            {header}

            {/* Escena */}
            <div style={{ position: 'absolute', left: L.frame.x, top: L.frame.y, width: L.frame.w, height: L.frame.h, borderRadius: 32, overflow: 'hidden', border: '3px solid rgba(255,255,255,.16)', boxShadow: '0 30px 80px rgba(0,0,0,.55)' }}>
                <SceneCrop tree={tree} w={L.frame.w - 6} h={L.frame.h - 6} highlightId={mine?.id ?? null} />
            </div>

            {/* Datos + QR */}
            {wide ? (
                <div style={{ position: 'absolute', left: L.info.x, top: L.info.y, width: L.info.w, height: L.info.h, display: 'flex', flexDirection: 'column', justifyContent: 'space-between' }}>
                    <div style={{ display: 'flex', flexDirection: 'column', gap: L.stat * 0.6 }}>
                        {lines}
                        {link}
                    </div>
                    <div style={{ display: 'flex', alignItems: 'flex-end', gap: 28 }}>{qr}</div>
                </div>
            ) : (
                <div style={{ position: 'absolute', left: L.info.x, top: L.info.y, width: L.info.w, height: L.info.h, display: 'flex', alignItems: 'center', gap: L.pad * 0.6 }}>
                    <div style={{ minWidth: 0, flex: 1, display: 'flex', flexDirection: 'column', gap: L.stat * 0.45 }}>
                        {lines}
                        {link}
                    </div>
                    {qr}
                </div>
            )}

            {/* Marca chica */}
            <div style={{ position: 'absolute', bottom: Math.round(L.mark * 1.1), left: wide ? L.info.x : 0, right: wide ? undefined : 0, textAlign: wide ? 'left' : 'center', fontSize: L.mark, fontWeight: 700, letterSpacing: '0.06em', color: 'rgba(255,255,255,.5)' }}>
                {tree.host}
            </div>
        </div>
    );
});

export default ShareCard;

function clamp(lines: number): CSSProperties {
    return { display: '-webkit-box', WebkitLineClamp: lines, WebkitBoxOrient: 'vertical', overflow: 'hidden', wordBreak: 'break-word' };
}

/**
 * La escena recortada alrededor del árbol (con sus regalos de abajo, el saco y la pila del salón) para llenar el recuadro
 * sin dejar huecos: el árbol entra entero si se puede y el fondo de la escena siempre cubre todo.
 */
function SceneCrop({ tree, w, h, highlightId }: { tree: ShareTree; w: number; h: number; highlightId: number | null }) {
    const aspect = sceneLayout(tree.scene).aspect;
    const room = tree.gifts.filter(g => g.zone === 'room').length;
    const cover = Math.max(w, h * aspect);
    const fitOf = (b: { x0: number; y0: number; x1: number; y1: number }) => Math.min(w / (b.x1 - b.x0), (h * aspect) / (b.y1 - b.y0)) * 0.96;
    // Primero todo (árbol, regalos de abajo, saco y pila del salón); si así hay que cortar el árbol, sin la pila del salón
    let r = treeBounds(tree.scene, tree.tree, { under: true, sack: tree.sackCount > 0, room });
    if (fitOf(r) < cover && room > 0) r = treeBounds(tree.scene, tree.tree, { under: true, sack: tree.sackCount > 0, room: 0 });
    const W = Math.max(fitOf(r), cover);
    const H = W / aspect;
    const cx = (r.x0 + r.x1) / 2, cy = (r.y0 + r.y1) / 2;
    const left = Math.min(0, Math.max(w - W, w / 2 - cx * W));
    const top = Math.min(0, Math.max(h - H, h / 2 - cy * H));
    return (
        <div style={{ position: 'relative', width: w, height: h, overflow: 'hidden' }}>
            <div style={{ position: 'absolute', left, top, width: W }}>
                <TreeScene scene={tree.scene} tree={tree.tree} gifts={tree.gifts} star={tree.star} decorations={tree.decorations}
                    sackCount={tree.sackCount} still highlightId={highlightId} />
            </div>
        </div>
    );
}
