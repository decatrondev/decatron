import { useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Eye, Gift, X } from 'lucide-react';
import api from '../../services/api';
import Ornament from '../../components/gift-tree/Ornament';
import GiftBox from '../../components/gift-tree/GiftBox';
import FormattedMessage from '../../components/gift-tree/FormattedMessage';
import '../../components/gift-tree/giftTree.css';
import type { GiftSize, Zone } from '../../components/gift-tree/art';
import { GiftDrawing, money } from './Sections';

// Árbol de regalos — apertura con ventana y fondo difuminado (A5c).
// «open»: quien puede abrir (streamer o editor) lo abre de verdad (POST .../open) y puede seguir con el siguiente.
// «reveal»: el público ve la misma animación la primera vez que mira un regalo ya abierto (se recuerda en el navegador).

/** Lo que hace falta para mostrar un regalo al abrirlo (sale de PublicGift o de ModGift). */
export interface RevealGift {
    id: number;
    day: number;
    zone: Zone;
    ornament: string;
    size: GiftSize;
    anonymous: boolean;
    /** Nombre que se puede mostrar en directo (null si es anónimo para el público). */
    publicName: string | null;
    /** Cuenta real (solo para quien modera); se muestra solo si se pide, para no revelarla en directo. */
    realName: string | null;
    message: string | null;
    hasDrawing: boolean;
    drawingStatus: 'pending' | 'approved' | 'rejected' | null;
    drawingVersion: number;
    amount: number | null;
    currency: string | null;
}

const seenKey = (channel: string) => `gifttree-seen:${channel.toLowerCase()}`;

/** Regalos abiertos que este navegador ya vio con la animación. */
export function wasSeen(channel: string, id: number) {
    try { return (JSON.parse(localStorage.getItem(seenKey(channel)) || '[]') as number[]).includes(id); } catch { return false; }
}
export function markSeen(channel: string, id: number) {
    try {
        const list = (JSON.parse(localStorage.getItem(seenKey(channel)) || '[]') as number[]).filter(x => x !== id);
        list.push(id);
        localStorage.setItem(seenKey(channel), JSON.stringify(list.slice(-500)));
    } catch { /* sin almacenamiento: se vuelve a ver la animación, nada más */ }
}

const reducedMotion = () => typeof window !== 'undefined' && window.matchMedia?.('(prefers-reduced-motion: reduce)').matches;

type Stage = 'waiting' | 'opening' | 'opened';

export default function OpeningModal({ channel, gift, mode, remaining, onClose, onOpened, onNext }: {
    channel: string;
    gift: RevealGift;
    mode: 'open' | 'reveal';
    /** Cuántos quedan por abrir después de este (modo «open»). */
    remaining?: number;
    onClose: () => void;
    /** Se abrió de verdad (para recargar el árbol y la cola). */
    onOpened?: () => void;
    onNext?: () => void;
}) {
    const { t, i18n } = useTranslation('gifttree');
    const [stage, setStage] = useState<Stage>(mode === 'reveal' ? 'opening' : 'waiting');
    const [error, setError] = useState<string | null>(null);
    const [showReal, setShowReal] = useState(false);
    const [showPendingDrawing, setShowPendingDrawing] = useState(false);

    // Chispas del estallido: posiciones fijas por regalo (no cambian al volver a dibujar)
    const sparks = useMemo(() => Array.from({ length: 14 }, (_, i) => {
        const a = (i / 14) * Math.PI * 2 + (gift.id % 7) * 0.2;
        const r = 120 + ((i * 37 + gift.id) % 60);
        return { dx: `${Math.round(Math.cos(a) * r)}px`, dy: `${Math.round(Math.sin(a) * r)}px`, color: ['#f5c542', '#ffffff', '#e2463f', '#3ba55d'][i % 4], delay: `${(i % 4) * 40}ms` };
    }), [gift.id]);

    useEffect(() => {
        const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') onClose(); };
        window.addEventListener('keydown', onKey);
        return () => window.removeEventListener('keydown', onKey);
    }, [onClose]);

    // Del estallido al contenido
    useEffect(() => {
        if (stage !== 'opening') return;
        const id = window.setTimeout(() => setStage('opened'), reducedMotion() ? 0 : 850);
        return () => window.clearTimeout(id);
    }, [stage]);

    useEffect(() => { if (stage === 'opened') markSeen(channel, gift.id); }, [stage, channel, gift.id]);

    const open = async () => {
        setError(null);
        setStage('opening');
        try {
            await api.post(`/gift-tree/mod/${encodeURIComponent(channel)}/gifts/${gift.id}/open`);
            onOpened?.();
        } catch (e: any) {
            const code = e?.response?.data?.error;
            setStage('waiting');
            setError(code === 'not_openable' ? t('opening.errors.notOpenable') : code === 'forbidden' ? t('opening.errors.forbidden') : t('public.errorGeneric'));
        }
    };

    const name = gift.publicName ?? t('public.anonymous');
    const art = (cls: string) => gift.zone === 'tree'
        ? <Ornament kind={gift.ornament} size={gift.size} still className={cls} />
        : <GiftBox wrap={gift.ornament} size={gift.size} still className={cls} />;

    return (
        <div className="fixed inset-0 z-[110] flex items-center justify-center p-4 bg-black/70 backdrop-blur-md" onClick={onClose} role="dialog" aria-modal="true" aria-label={t('opening.modalTitle', { day: gift.day })}>
            <div className="relative w-full max-w-lg 3xl:max-w-xl 3xl:[zoom:1.15] 4xl:[zoom:1.5] max-h-[90vh] 3xl:max-h-[78vh] 4xl:max-h-[60vh] overflow-y-auto rounded-xl border border-pub-border bg-pub-surface p-6 sm:p-8 text-center" onClick={e => e.stopPropagation()}>
                <button type="button" onClick={onClose} aria-label={t('public.close')} className="absolute top-3 right-3 p-1 rounded text-ds-soft hover:text-ds-text"><X className="w-5 h-5" /></button>
                <p className="font-mono text-xs uppercase tracking-widest text-pub-accent-hi/80">{t('public.dayN', { day: gift.day })} · {t(`public.size.${gift.size}`)}</p>

                {stage !== 'opened' && (
                    <div className="relative mx-auto my-6 w-40 h-40 sm:w-48 sm:h-48">
                        {stage === 'waiting' && <div className="w-full h-full gt-shake">{art('w-full h-full')}</div>}
                        {stage === 'opening' && (
                            <>
                                <div className="w-full h-full gt-burst">{art('w-full h-full')}</div>
                                {sparks.map((s, i) => (
                                    <span key={i} className="gt-spark absolute left-1/2 top-1/2 -ml-1.5 -mt-1.5 w-3 h-3 rounded-full"
                                        style={{ background: s.color, animationDelay: s.delay, ['--gt-dx' as string]: s.dx, ['--gt-dy' as string]: s.dy }} />
                                ))}
                            </>
                        )}
                    </div>
                )}

                {stage === 'waiting' && (
                    <>
                        <p className="text-lg font-black text-ds-text">{t('opening.waitingTitle', { name })}</p>
                        <button type="button" onClick={open} className="mt-5 inline-flex items-center gap-2 px-6 py-3 rounded-lg bg-pub-accent hover:bg-pub-accent-hover text-white font-bold text-lg">
                            <Gift className="w-5 h-5" />{t('opening.openButton')}
                        </button>
                        {error && <p className="mt-3 text-sm text-ds-danger">{error}</p>}
                    </>
                )}

                {stage === 'opened' && (
                    <div className="gt-reveal text-left">
                        <div className="flex items-center gap-4 mt-3">
                            <div className="w-16 h-16 shrink-0">{art('w-full h-full')}</div>
                            <div className="min-w-0">
                                <p className="text-2xl font-black text-ds-text break-words">{t('public.from', { name })}</p>
                                {gift.amount != null && gift.currency && <p className="text-sm text-ds-soft">{money(gift.amount, gift.currency, i18n.language)}</p>}
                                {gift.anonymous && gift.realName && (
                                    showReal
                                        ? <p className="text-xs text-ds-soft">{t('opening.realName', { name: gift.realName })}</p>
                                        : <button type="button" onClick={() => setShowReal(true)} className="inline-flex items-center gap-1 text-xs text-ds-soft underline"><Eye className="w-3 h-3" />{t('opening.showRealName')}</button>
                                )}
                            </div>
                        </div>
                        <div className="mt-5 text-base 3xl:text-lg text-ds-text">
                            {gift.message ? <FormattedMessage text={gift.message} /> : <p className="text-ds-soft">{t('public.noMessage')}</p>}
                        </div>
                        {gift.hasDrawing && (gift.drawingStatus === 'approved' || showPendingDrawing) && <GiftDrawing channel={channel} gift={gift} captions={false} />}
                        {gift.hasDrawing && gift.drawingStatus === 'pending' && !showPendingDrawing && mode === 'open' && (
                            <button type="button" onClick={() => setShowPendingDrawing(true)} className="mt-4 w-full rounded-lg border border-dashed border-pub-border p-4 text-sm text-ds-soft hover:text-ds-text">
                                {t('opening.showPendingDrawing')}
                            </button>
                        )}
                        <div className="mt-6 flex flex-wrap gap-2 justify-end">
                            {mode === 'open' && onNext && (remaining ?? 0) > 0 && (
                                <button type="button" onClick={onNext} className="px-4 py-2.5 rounded-lg bg-pub-accent hover:bg-pub-accent-hover text-white font-bold">{t('opening.next', { count: remaining })}</button>
                            )}
                            <button type="button" onClick={onClose} className="px-4 py-2.5 rounded-lg border border-pub-border text-ds-text font-semibold">{t('public.close')}</button>
                        </div>
                    </div>
                )}
            </div>
        </div>
    );
}
