import { useEffect, useMemo, useRef, useState } from 'react';
import { useParams, useSearchParams } from 'react-router-dom';
import api from '../services/api';
import GiftModal, { pendingKey } from './gift-tree-public/GiftModal';
import { useTranslation } from 'react-i18next';
import { Gift, Share2, ShieldCheck } from 'lucide-react';
import ShareDialog from '../components/gift-tree/share/ShareDialog';
import ModerationPanel, { pendingCount, useModQueue } from './gift-tree-public/ModerationPanel';
import OpeningModal, { wasSeen, type RevealGift } from './gift-tree-public/OpeningModal';
import TreeScene, { type PlacedGift } from '../components/gift-tree/TreeScene';
import type { Zone } from '../components/gift-tree/art';
import { useGiftTreePublic } from './gift-tree-public/useGiftTreePublic';
import { DaysStrip, GiftDetail, GoalBar, MyGifts, PromoStrip, Rankings, SectionTitle, card, useCountdown } from './gift-tree-public/Sections';
import type { ModGift, PublicGift } from './gift-tree-public/types';

/** Regalo público → datos para abrirlo. Quien modera ve la cuenta real de los anónimos (solo si la pide). */
const fromPublic = (g: PublicGift, staff: boolean): RevealGift => ({
    id: g.id, day: g.day, zone: g.zone, ornament: g.ornament, size: g.size, anonymous: g.anonymous,
    publicName: g.anonymous ? null : g.display, realName: staff && g.anonymous ? g.display : null,
    message: g.message, hasDrawing: g.hasDrawing, drawingStatus: g.drawingStatus, drawingVersion: g.drawingVersion,
    amount: g.amount, currency: g.currency,
});
const fromMod = (g: ModGift): RevealGift => ({
    id: g.id, day: g.day, zone: g.zone, ornament: g.ornament, size: g.size, anonymous: g.anonymous,
    publicName: g.anonymous ? null : g.donor.display, realName: g.anonymous ? g.donor.display : null,
    message: g.message, hasDrawing: g.hasDrawing, drawingStatus: g.drawingStatus, drawingVersion: g.drawingVersion,
    amount: g.amount, currency: g.currency,
});

// Árbol de regalos — página pública /tree/:channelName (.dev/plans/arbol-regalos/PLAN.md, A4b).
// El modal para regalar (A4c) está en gift-tree-public/GiftModal.tsx; la vuelta de Mercado Pago (?mp_ref=) se atiende aquí.

export default function GiftTreePublicPage() {
    const { channelName = '' } = useParams<{ channelName: string }>();
    const { t } = useTranslation('gifttree');
    const { data, status, reload } = useGiftTreePublic(channelName);
    const [day, setDay] = useState<number | null>(null);
    const [open, setOpen] = useState<PublicGift | null>(null);
    const [picked, setPicked] = useState<{ zone: Zone; slot: number } | null>(null);
    const [sharing, setSharing] = useState<{ mineId: number | null; summary?: boolean } | null>(null);
    const [giving, setGiving] = useState(false);
    const [result, setResult] = useState<{ tone: 'ok' | 'warn' | 'danger'; text: string } | null>(null);
    const [searchParams, setSearchParams] = useSearchParams();
    const [moderating, setModerating] = useState(() => searchParams.get('mod') === '1');
    const [opening, setOpening] = useState<{ gift: RevealGift; mode: 'open' | 'reveal' } | null>(null);
    const canModerate = !!data?.access?.canModerate;
    const mod = useModQueue(channelName.toLowerCase(), canModerate);
    // La cola se refresca junto con el árbol (cada 30 s y después de cada acción)
    // eslint-disable-next-line react-hooks/exhaustive-deps
    useEffect(() => { if (canModerate) mod.reload(); }, [data]);

    // Vuelta desde Mercado Pago: ?mp_ref=...&payment_id=...
    useEffect(() => {
        const ref = searchParams.get('mp_ref');
        if (!ref) return;
        const paymentId = searchParams.get('payment_id') || searchParams.get('collection_id');
        const next = new URLSearchParams(searchParams);
        ['mp_ref', 'payment_id', 'collection_id', 'collection_status', 'status', 'external_reference', 'payment_type', 'merchant_order_id', 'preference_id', 'site_id', 'processing_mode', 'merchant_account_id']
            .forEach(k => next.delete(k));
        setSearchParams(next, { replace: true });
        (async () => {
            try {
                const q = paymentId && /^\d+$/.test(paymentId) ? `?payment_id=${paymentId}` : '';
                const r = (await api.get(`/tips/mercadopago/payment/${encodeURIComponent(ref)}${q}`)).data;
                if (r.status === 'approved') {
                    setResult({ tone: 'ok', text: t('modal.done') });
                    try { localStorage.removeItem(`gifttree-draft:${channelName.toLowerCase()}`); localStorage.removeItem(pendingKey(channelName)); } catch { /* nada */ }
                } else if (r.status === 'rejected' || r.status === 'cancelled') setResult({ tone: 'danger', text: t('modal.mpRejected') });
                else setResult({ tone: 'warn', text: t('modal.mpPending') });
            } catch { setResult({ tone: 'warn', text: t('modal.mpPending') }); }
            reload();
        })();
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, []);

    // Enlace directo a un regalo (?gift=id, p. ej. desde el correo «abrieron tu regalo»): se muestra una vez cargado el árbol.
    const deepGift = useRef(searchParams.get('gift'));
    useEffect(() => {
        const id = Number(deepGift.current);
        if (!data || !id) return;
        deepGift.current = null;
        const next = new URLSearchParams(searchParams);
        next.delete('gift');
        setSearchParams(next, { replace: true });
        const g = data.mine?.find(x => x.id === id) ?? data.gifts.find(x => x.id === id);
        if (!g) return;
        if (g.view === 'opened' && !wasSeen(data.channel, g.id)) setOpening({ gift: fromPublic(g, data.access.canModerate), mode: 'reveal' });
        else setOpen(g);
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [data]);

    const nextUnlock = useMemo(() => data?.days.find(d => !d.unlocked)?.unlockAt ?? null, [data]);
    const countdown = useCountdown(nextUnlock);

    const placed: PlacedGift[] = useMemo(() => {
        if (!data) return [];
        return data.gifts.filter(g => g.slot != null || g.zone === 'room').map((g, i) => ({
            id: g.id, zone: g.zone, slot: g.slot ?? i, kind: g.ornament, size: g.size,
            title: g.anonymous && !g.display ? t('public.anonymous') : (g.display ?? undefined),
            dimmed: day != null && g.day !== day,
        }));
    }, [data, day, t]);

    if (status === 'loading') return <Shell><div className="h-[60vh] flex items-center justify-center text-ds-soft">{t('public.loading')}</div></Shell>;
    if (status !== 'ok' || !data) return <Shell><div className={card}><p className="text-ds-soft">{status === 'notfound' ? t('public.notFound') : t('public.loadError')}</p></div></Shell>;

    const ev = data.event;
    const closed = ev.status === 'closed';
    // Modo recuerdo (A8b): cerrado o ya se abrió el último día. Solo se mira; la imagen resumen queda a mano.
    const over = data.summary?.over ?? closed;
    const freeTree = ev.treeSlots - data.occupied.tree.length;
    const freeUnder = ev.underSlots - data.occupied.under.length;
    const loginUrl = `/login?redirect=${encodeURIComponent(`/tree/${data.channel}`)}`;
    const noPayments = !data.payments.paypal && !data.payments.mercadoPago;

    const share = () => setSharing({ mineId: null, summary: over });

    const toOpen = mod.queue?.toOpen ?? [];

    /** Clic en un regalo: abrirlo (streamer o editor, día desbloqueado), verlo abrirse (la primera vez) o el detalle. */
    const showGift = (g: PublicGift) => {
        if (data.access.canOpen && g.view === 'unlocked') {
            const q = toOpen.find(x => x.id === g.id);
            setOpening({ gift: q ? fromMod(q) : fromPublic(g, true), mode: 'open' });
        } else if (g.view === 'opened' && !wasSeen(data.channel, g.id)) {
            setOpening({ gift: fromPublic(g, data.access.canModerate), mode: 'reveal' });
        } else setOpen(g);
    };

    const clickGift = (pg: PlacedGift) => {
        const g = data.gifts.find(x => x.id === pg.id);
        if (g) showGift(g);
    };

    const openNext = (exceptId?: number) => {
        const next = toOpen.find(x => x.id !== exceptId);
        setOpening(next ? { gift: fromMod(next), mode: 'open' } : null);
    };

    const minLabel = ev.minAmount != null ? `${ev.minAmount.toLocaleString(undefined, { maximumFractionDigits: 2 })} ${ev.currency}` : `${ev.minAmountUsd} USD`;

    return (
        <Shell>
            {/* Encabezado */}
            <header className="flex flex-wrap items-center gap-4 4xl:gap-6">
                {data.channelAvatar
                    ? <img src={data.channelAvatar} alt="" className="w-14 h-14 3xl:w-16 3xl:h-16 4xl:w-20 4xl:h-20 rounded-full border-2 border-pub-accent/40 shrink-0" />
                    : <div className="w-14 h-14 3xl:w-16 3xl:h-16 4xl:w-20 4xl:h-20 rounded-full bg-pub-raised border-2 border-pub-border shrink-0" />}
                <div className="min-w-0 flex-1">
                    <p className="font-mono text-xs 3xl:text-sm 4xl:text-base uppercase tracking-widest text-pub-accent-hi/80">{t(over ? 'memory.kicker' : 'public.kicker', { year: ev.year })}</p>
                    <h1 className="text-2xl sm:text-3xl 3xl:text-4xl 4xl:text-5xl font-black text-ds-text break-words">{t('public.title', { name: data.channelDisplay })}</h1>
                </div>
                <div className="flex items-center gap-2">
                    {data.access.canModerate && (
                        <button type="button" onClick={() => setModerating(true)} className="relative inline-flex items-center gap-1.5 px-3 py-2 rounded-lg border border-pub-border bg-pub-surface text-sm font-semibold text-ds-text hover:border-pub-accent/60">
                            <ShieldCheck className="w-4 h-4" /><span className="hidden sm:inline">{t('mod.button')}</span>
                            {pendingCount(mod.queue) > 0 && <span className="min-w-[1.25rem] h-5 px-1 rounded-full bg-ds-warn text-black text-xs font-bold inline-flex items-center justify-center" aria-label={t('mod.pendingAria', { count: pendingCount(mod.queue) })}>{pendingCount(mod.queue)}</span>}
                        </button>
                    )}
                    <button type="button" onClick={share} aria-label={t('public.share')} className="inline-flex items-center gap-1.5 px-3 py-2 rounded-lg border border-pub-border bg-pub-surface text-sm font-semibold text-ds-text hover:border-pub-accent/60">
                        <Share2 className="w-4 h-4" /><span className="hidden sm:inline">{t('public.share')}</span>
                    </button>
                </div>
            </header>

            {/* Avisos */}
            {(ev.status === 'draft' || data.testMode) && (
                <div className="rounded-lg border border-ds-warn/40 bg-ds-warn/10 px-4 py-3 text-sm text-ds-warn">
                    {ev.status === 'draft' && <p>{t('public.draftNotice')}</p>}
                    {data.testMode && <p>{t('public.testNotice')}</p>}
                    {data.testMode && data.isOwner && !data.payments.mercadoPago && <p className="mt-1">{t('public.testNoMp')} <a href="/features/tips" className="underline">{t('public.testNoMpLink')}</a></p>}
                </div>
            )}

            {result && (
                <div className={`rounded-lg border px-4 py-3 text-sm flex items-start justify-between gap-3 ${result.tone === 'ok' ? 'border-ds-ok/40 bg-ds-ok/10 text-ds-ok' : result.tone === 'warn' ? 'border-ds-warn/40 bg-ds-warn/10 text-ds-warn' : 'border-ds-danger/40 bg-ds-danger-solid/10 text-ds-danger'}`} role="status">
                    <p>{result.text}</p>
                    <button type="button" onClick={() => setResult(null)} className="text-xs underline shrink-0">{t('public.close')}</button>
                </div>
            )}

            {/* Árbol + panel lateral */}
            <div className="grid grid-cols-1 lg:grid-cols-[minmax(0,1fr)_20rem] 3xl:grid-cols-[minmax(0,1fr)_24rem] gap-4 4xl:gap-6">
                <div className="rounded-lg border border-pub-border overflow-hidden bg-pub-surface lg:self-start">
                    <TreeScene scene={ev.scene} tree={ev.treeVariant} gifts={placed}
                        star={{ enabled: ev.starEnabled, avatarUrl: data.star?.avatar ?? null, holder: data.star ? (data.star.display ?? t('public.anonymous')) : null }}
                        decorations={data.goals.list.filter(g => g.reached).map(g => g.decorationKey)}
                        sackCount={data.sack.count}
                        showSlots={!over}
                        selectedSlot={picked}
                        onSlotClick={(zone, slot) => { setPicked({ zone, slot }); if (data.me?.canGift && !noPayments) setGiving(true); }}
                        onGiftClick={clickGift}
                        labels={{ star: t('scene.demoStar'), sack: t('scene.sack'), freeSlot: n => t('public.freeSlot', { n: n + 1 }) }} />
                </div>

                <aside className="space-y-4">
                    <div className={card}>
                        <SectionTitle>{over ? t('memory.title') : t('public.giveTitle')}</SectionTitle>
                        {over ? (
                            <>
                                <p className="text-sm 3xl:text-base text-ds-soft">{t('memory.body')}</p>
                                <ul className="mt-3 space-y-1 text-sm 3xl:text-base text-ds-text">
                                    <li>{t('share.card.gifts', { count: data.goals.paidGifts })}</li>
                                    <li>{t('memory.people', { count: data.summary?.people ?? 0 })}</li>
                                    {data.goals.list.some(g => g.reached) && <li>{t('share.card.goals', { count: data.goals.list.filter(g => g.reached).length })}</li>}
                                </ul>
                                <button type="button" onClick={() => setSharing({ mineId: null, summary: true })} className="mt-4 w-full inline-flex items-center justify-center gap-2 px-4 py-2.5 rounded-lg bg-pub-accent hover:bg-pub-accent-hover text-white font-bold">
                                    <Share2 className="w-4 h-4" />{t('memory.summaryButton')}
                                </button>
                            </>
                        ) : (
                            <>
                                <p className="text-sm 3xl:text-base text-ds-soft">{t('public.giveBody', { min: minLabel })}</p>
                                <ul className="mt-3 space-y-1 text-sm text-ds-soft">
                                    <li>{t('public.freeTree', { count: Math.max(0, freeTree) })}</li>
                                    <li>{t('public.freeUnder', { count: Math.max(0, freeUnder) })}</li>
                                    <li>{t('public.roomAlways')}</li>
                                </ul>
                                {picked && <p className="mt-3 text-sm text-pub-accent-hi">{t('public.pickedSlot', { zone: t(`public.zone.${picked.zone}`), n: picked.slot + 1 })}</p>}
                                <div className="mt-4">
                                    {!data.me ? (
                                        <a href={loginUrl} className="block w-full text-center px-4 py-2.5 rounded-lg bg-pub-accent hover:bg-pub-accent-hover text-white font-bold">{t('public.loginToGive')}</a>
                                    ) : data.me.blocked ? (
                                        <p className="text-sm text-ds-warn">{t('public.blocked')}</p>
                                    ) : !data.me.canGift ? (
                                        <p className="text-sm text-ds-warn">{t('public.needTwitchKick')}</p>
                                    ) : ev.status === 'draft' ? (
                                        <p className="text-sm text-ds-warn">{t('public.draftNoGift')}</p>
                                    ) : noPayments ? (
                                        <p className="text-sm text-ds-soft">{t('public.noPayments')}</p>
                                    ) : (
                                        <button type="button" onClick={() => setGiving(true)} className="w-full inline-flex items-center justify-center gap-2 px-4 py-2.5 rounded-lg bg-pub-accent hover:bg-pub-accent-hover text-white font-bold">
                                            <Gift className="w-4 h-4" />{t('public.giveButton')}
                                        </button>
                                    )}
                                </div>
                            </>
                        )}
                    </div>

                    {data.access.canOpen && toOpen.length > 0 && (
                        <div className={card}>
                            <SectionTitle>{t('opening.toOpenTitle', { count: toOpen.length })}</SectionTitle>
                            <p className="text-sm text-ds-soft">{t(data.access.openMode === 'auto' ? 'opening.toOpenAuto' : 'opening.toOpenHint')}</p>
                            <ul className="mt-3 space-y-1.5">
                                {toOpen.slice(0, 5).map(g => (
                                    <li key={g.id}>
                                        <button type="button" onClick={() => setOpening({ gift: fromMod(g), mode: 'open' })}
                                            className="w-full flex items-center justify-between gap-2 px-3 py-2 rounded-lg border border-pub-border bg-pub-raised text-left text-sm hover:border-pub-accent/60">
                                            <span className="truncate text-ds-text">{g.anonymous ? t('public.anonymous') : g.donor.display}</span>
                                            <span className="shrink-0 text-xs text-ds-soft">{t('public.dayN', { day: g.day })}</span>
                                        </button>
                                    </li>
                                ))}
                            </ul>
                            {toOpen.length > 5 && <p className="mt-2 text-xs text-ds-soft">{t('opening.andMore', { count: toOpen.length - 5 })}</p>}
                            <button type="button" onClick={() => openNext()} className="mt-4 w-full inline-flex items-center justify-center gap-2 px-4 py-2.5 rounded-lg bg-pub-accent hover:bg-pub-accent-hover text-white font-bold">
                                <Gift className="w-4 h-4" />{t('opening.openNext')}
                            </button>
                        </div>
                    )}

                    <div className={card}>
                        <SectionTitle>{t('public.statsTitle')}</SectionTitle>
                        <dl className="grid grid-cols-2 gap-3">
                            <div><dt className="text-xs text-ds-soft">{t('public.statGifts')}</dt><dd className="text-2xl font-black text-ds-text">{data.goals.paidGifts}</dd></div>
                            <div><dt className="text-xs text-ds-soft">{t('public.statSack')}</dt><dd className="text-2xl font-black text-ds-text">{data.sack.count}</dd></div>
                        </dl>
                        {data.star && <p className="mt-3 text-sm text-ds-soft">{t('public.starHolder', { name: data.star.display ?? t('public.anonymous') })}</p>}
                        {countdown && <p className="mt-2 text-sm text-ds-soft">{t('public.nextUnlock', { time: countdown })}</p>}
                    </div>
                </aside>
            </div>

            <GoalBar data={data} over={over} />

            <section>
                <div className="flex items-center justify-between gap-2">
                    <SectionTitle>{t('public.daysTitle')}</SectionTitle>
                    {day != null && <button type="button" onClick={() => setDay(null)} className="mb-3 text-xs text-pub-accent-hi underline">{t('public.allDays')}</button>}
                </div>
                <DaysStrip data={data} selected={day} onSelect={setDay} />
                <p className="mt-2 text-xs text-ds-soft">{t('public.daysHint')}</p>
            </section>

            <MyGifts data={data} onOpen={showGift} />
            <Rankings data={data} />
            <PromoStrip />

            {giving && !over && <GiftModal data={data} initial={picked} onClose={() => { setGiving(false); reload(); }}
                onPaid={({ stoleStar }) => { setGiving(false); setPicked(null); setResult({ tone: 'ok', text: stoleStar ? t('modal.doneStar') : t('modal.done') }); reload(); }} />}
            {open && <GiftDetail gift={data.mine?.find(x => x.id === open.id) ?? data.gifts.find(x => x.id === open.id) ?? open} data={data} onClose={() => setOpen(null)} onChanged={reload} onShare={id => { setOpen(null); setSharing({ mineId: id }); }} />}
            {opening && <OpeningModal key={opening.gift.id} channel={data.channel} gift={opening.gift} mode={opening.mode}
                remaining={toOpen.filter(x => x.id !== opening.gift.id).length}
                onClose={() => setOpening(null)} onOpened={reload} onNext={() => openNext(opening.gift.id)} />}
            {sharing && <ShareDialog data={data} initialMineId={sharing.mineId} initialSummary={sharing.summary} onClose={() => setSharing(null)} />}
            {moderating && data.access.canModerate && <ModerationPanel data={data} onClose={() => setModerating(false)} onChanged={reload} />}
        </Shell>
    );
}

function Shell({ children }: { children: React.ReactNode }) {
    return (
        <div className="dark min-h-screen bg-pub-bg text-ds-text relative overflow-x-hidden">
            <div className="pointer-events-none fixed inset-0 opacity-[0.04]"
                style={{ backgroundImage: 'linear-gradient(#3161d8 1px, transparent 1px), linear-gradient(90deg, #3161d8 1px, transparent 1px)', backgroundSize: '40px 40px' }} />
            <div className="relative max-w-6xl 3xl:max-w-[96rem] 4xl:max-w-[120rem] mx-auto px-4 sm:px-6 py-8 sm:py-12 4xl:py-20 space-y-6 4xl:space-y-8">
                {children}
            </div>
        </div>
    );
}
