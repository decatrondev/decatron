import { useEffect, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Flag, Gift, Lock, Pencil, Share2, X } from 'lucide-react';
import api from '../../services/api';
import Ornament from '../../components/gift-tree/Ornament';
import GiftBox from '../../components/gift-tree/GiftBox';
import Decoration from '../../components/gift-tree/Decoration';
import FormattedMessage from '../../components/gift-tree/FormattedMessage';
import type { PublicGift, PublicTree, RankingRow } from './types';
import ModActions from './ModActions';
import EditGift from './EditGift';

export function SectionTitle({ children }: { children: ReactNode }) {
    return (
        <h2 className="flex items-center gap-2 mb-3 font-mono text-xs 3xl:text-sm 4xl:text-base uppercase tracking-widest text-ds-soft font-bold">
            <span className="text-pub-accent-hi">#</span>{children}
        </h2>
    );
}

export const card = 'rounded-lg border border-pub-border bg-pub-surface p-4 sm:p-5 4xl:p-8';

export const money = (v: number, cur: string, lang: string) => {
    try { return new Intl.NumberFormat(lang, { style: 'currency', currency: cur, maximumFractionDigits: cur === 'CLP' || cur === 'COP' ? 0 : 2 }).format(v); }
    catch { return `${v} ${cur}`; }
};
export const usd = (v: number, lang: string) => money(v, 'USD', lang);

/** Cuenta regresiva hh:mm:ss (o «Xd hh:mm») hasta una fecha. */
export function useCountdown(target: string | null) {
    const [now, setNow] = useState(Date.now());
    useEffect(() => { const id = window.setInterval(() => setNow(Date.now()), 1000); return () => window.clearInterval(id); }, []);
    if (!target) return null;
    const ms = new Date(target).getTime() - now;
    if (ms <= 0) return null;
    const s = Math.floor(ms / 1000), d = Math.floor(s / 86400), h = Math.floor((s % 86400) / 3600), m = Math.floor((s % 3600) / 60), sec = s % 60;
    const p = (n: number) => String(n).padStart(2, '0');
    return d > 0 ? `${d}d ${p(h)}:${p(m)}` : `${p(h)}:${p(m)}:${p(sec)}`;
}

// ─────────────────────────────── Días ───────────────────────────────

export function DaysStrip({ data, selected, onSelect }: { data: PublicTree; selected: number | null; onSelect: (d: number | null) => void }) {
    const { t } = useTranslation('gifttree');
    return (
        <div className="grid grid-cols-6 sm:grid-cols-9 lg:[grid-template-columns:repeat(var(--gt-days),minmax(0,1fr))] gap-1.5 sm:gap-2" style={{ ['--gt-days' as string]: data.days.length }}>
            {data.days.map(d => {
                const isToday = d.day === data.event.currentDay;
                const on = selected === d.day;
                return (
                    <button key={d.day} type="button" onClick={() => onSelect(on ? null : d.day)} aria-pressed={on}
                        title={d.unlocked ? t('public.dayOpen', { day: d.day }) : t('public.dayLocked', { day: d.day })}
                        className={`relative rounded-lg border px-1 py-2 text-center transition-colors ${on ? 'border-pub-accent bg-pub-accent/15' : isToday ? 'border-pub-accent/60 bg-pub-raised' : 'border-pub-border bg-pub-surface hover:border-pub-accent/50'}`}>
                        <span className={`block text-base sm:text-lg 3xl:text-xl font-black ${d.unlocked ? 'text-ds-text' : 'text-ds-soft'}`}>{d.day}</span>
                        <span className="flex items-center justify-center gap-1 text-[11px] 3xl:text-xs text-ds-soft">
                            {d.unlocked ? <Gift className="w-3 h-3" /> : <Lock className="w-3 h-3" />}{d.count}
                        </span>
                    </button>
                );
            })}
        </div>
    );
}

// ─────────────────────────────── Metas ───────────────────────────────

export function GoalBar({ data, over }: { data: PublicTree; over?: boolean }) {
    const { t } = useTranslation('gifttree');
    const { paidGifts, list } = data.goals;
    // En modo recuerdo ya no hay «faltan N»: solo las metas que se cumplieron
    const next = over ? null : data.goals.next;
    const reached = list.filter(g => g.reached);
    if (!next && reached.length === 0) return null;
    const prev = reached.length ? reached[reached.length - 1].threshold : 0;
    const pct = next ? Math.min(100, Math.round(((paidGifts - prev) / Math.max(1, next.threshold - prev)) * 100)) : 100;
    const name = (g: { decorationKey: string; label: string | null }) => g.label || t(`catalog.decorations.${g.decorationKey}`);
    return (
        <div className={card}>
            <div className="flex items-center gap-4">
                {next && <div className="w-14 h-14 3xl:w-16 3xl:h-16 shrink-0 flex items-center justify-center"><Decoration kind={next.decorationKey} className="max-w-full max-h-full" /></div>}
                <div className="min-w-0 flex-1">
                    <p className="text-sm 3xl:text-base font-bold text-ds-text">
                        {next ? t('public.goalNext', { name: name(next), count: next.remaining }) : over ? t('memory.goals', { count: reached.length }) : t('public.goalsDone')}
                    </p>
                    {!over && <div className="mt-2 h-2 rounded-full bg-pub-raised overflow-hidden"><div className="h-full bg-pub-accent transition-all" style={{ width: `${pct}%` }} /></div>}
                    {reached.length > 0 && <p className="mt-2 text-xs 3xl:text-sm text-ds-soft">{t('public.goalsReached', { list: reached.map(name).join(', ') })}</p>}
                </div>
            </div>
        </div>
    );
}

// ─────────────────────────────── Rankings ───────────────────────────────

function Stocking({ position }: { position: number }) {
    const colors = ['#d3263a', '#2a9d55', '#3a78d8', '#e2b23a', '#8a55d6'];
    return (
        <svg viewBox="0 0 24 30" className="w-6 h-7 3xl:w-7 3xl:h-8 shrink-0" aria-hidden>
            <path d="M6 4 h10 v12 q0 6 -6 7 h-5 q-4 0 -4 -4 q0 -3 4 -3 h1z" fill={colors[(position - 1) % colors.length]} />
            <rect x="5" y="2" width="12" height="5" rx="2" fill="#fbf7f2" />
        </svg>
    );
}

export function Rankings({ data }: { data: PublicTree }) {
    const { t, i18n } = useTranslation('gifttree');
    const row = (r: RankingRow, byUsd: boolean) => (
        <li key={`${r.position}-${r.display}-${r.gifts}`} className={`flex items-center gap-3 py-2 ${r.mine ? 'text-pub-accent-hi' : ''}`}>
            <span className="w-6 text-right font-mono text-sm text-ds-soft">{r.position}</span>
            {byUsd ? null : <Stocking position={r.position} />}
            {r.avatar ? <img src={r.avatar} alt="" className="w-7 h-7 rounded-full shrink-0" /> : <span className="w-7 h-7 rounded-full bg-pub-raised shrink-0" />}
            <span className="min-w-0 flex-1 truncate font-semibold text-ds-text">{r.anonymous ? t('public.anonymous') : r.display}{r.mine ? ` · ${t('public.you')}` : ''}</span>
            <span className="text-sm text-ds-soft shrink-0">{byUsd ? usd(r.totalUsd, i18n.language) : t('public.giftsCount', { count: r.gifts })}</span>
        </li>
    );
    const empty = <p className="text-sm text-ds-soft">{t('public.rankingEmpty')}</p>;
    return (
        <div className="grid grid-cols-1 md:grid-cols-2 gap-4 4xl:gap-6">
            <div className={card}>
                <SectionTitle>{t('public.topGivers')}</SectionTitle>
                {data.rankings.byGifts.length ? <ol className="divide-y divide-pub-border-soft">{data.rankings.byGifts.map(r => row(r, false))}</ol> : empty}
            </div>
            <div className={card}>
                <SectionTitle>{t('public.topTippers')}</SectionTitle>
                <p className="-mt-2 mb-2 text-xs text-ds-soft">{t('public.topTippersNote')}</p>
                {data.rankings.byUsd.length ? <ol className="divide-y divide-pub-border-soft">{data.rankings.byUsd.map(r => row(r, true))}</ol> : empty}
            </div>
        </div>
    );
}

// ─────────────────────────────── Mis regalos ───────────────────────────────

export function MyGifts({ data, onOpen }: { data: PublicTree; onOpen: (g: PublicGift) => void }) {
    const { t, i18n } = useTranslation('gifttree');
    if (!data.mine || data.mine.length === 0) return null;
    return (
        <div className={card}>
            <SectionTitle>{t('public.myGifts')}</SectionTitle>
            <ul className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-3 gap-3">
                {data.mine.map(g => (
                    <li key={g.id}>
                        <button type="button" onClick={() => onOpen(g)} className="w-full flex items-center gap-3 p-3 rounded-lg border border-pub-border bg-pub-raised text-left hover:border-pub-accent/60">
                            <div className="w-10 h-10 shrink-0">{g.zone === 'tree' ? <Ornament kind={g.ornament} still className="w-full h-full" /> : <GiftBox wrap={g.ornament} still className="w-full h-full" />}</div>
                            <div className="min-w-0">
                                <p className="font-bold text-ds-text">{t('public.dayN', { day: g.day })} · {t(`public.zone.${g.zone ?? g.zoneRequested ?? 'tree'}`)}</p>
                                <p className="text-xs text-ds-soft">
                                    {g.status === 'pending_payment' ? t('public.pendingPayment') : t(`public.view.${g.view}`)}
                                    {g.amount != null && g.currency ? ` · ${money(g.amount, g.currency, i18n.language)}` : ''}
                                </p>
                            </div>
                        </button>
                    </li>
                ))}
            </ul>
        </div>
    );
}

// ─────────────────────────────── Promoción ───────────────────────────────

export function PromoStrip() {
    const { t } = useTranslation('gifttree');
    return (
        <div className="grid grid-cols-1 md:grid-cols-2 gap-4 4xl:gap-6">
            <a href="/features/gift-tree" className={`${card} block hover:border-pub-accent/60`}>
                <p className="font-black text-ds-text text-lg 3xl:text-xl">{t('public.promoCreateTitle')}</p>
                <p className="mt-1 text-sm 3xl:text-base text-ds-soft">{t('public.promoCreateBody')}</p>
            </a>
            <a href="/supporters" className={`${card} block hover:border-pub-accent/60`}>
                <p className="font-black text-ds-text text-lg 3xl:text-xl">{t('public.promoSupportTitle')}</p>
                <p className="mt-1 text-sm 3xl:text-base text-ds-soft">{t('public.promoSupportBody')}</p>
            </a>
        </div>
    );
}

// ─────────────────────────────── Detalle de un regalo ───────────────────────────────

/** Dibujo del regalo: se pide con la sesión (el autor y el streamer lo ven antes de que se apruebe). */
export function GiftDrawing({ channel, gift, captions = true }: { channel: string; gift: Pick<PublicGift, 'id' | 'drawingVersion' | 'drawingStatus'>; captions?: boolean }) {
    const { t } = useTranslation('gifttree');
    const [url, setUrl] = useState<string | null>(null);
    const [failed, setFailed] = useState(false);
    useEffect(() => {
        let alive = true;
        let made: string | null = null;
        api.get(`/gift-tree/public/${channel}/gifts/${gift.id}/drawing`, { params: { v: gift.drawingVersion }, responseType: 'blob' })
            .then(r => { made = URL.createObjectURL(r.data); if (alive) setUrl(made); else URL.revokeObjectURL(made); })
            .catch(() => { if (alive) setFailed(true); });
        return () => { alive = false; if (made) URL.revokeObjectURL(made); };
    }, [channel, gift.id, gift.drawingVersion]);
    if (failed) return null;
    return (
        <figure className="mt-4">
            <div className="rounded-lg overflow-hidden border border-pub-border bg-white" style={{ aspectRatio: '3 / 2' }}>
                {url && <img src={url} alt={t('drawing.label')} className="w-full h-full object-contain" />}
            </div>
            {captions && gift.drawingStatus === 'pending' && <figcaption className="mt-1 text-xs text-ds-soft">{t('drawing.pending')}</figcaption>}
            {captions && gift.drawingStatus === 'rejected' && <figcaption className="mt-1 text-xs text-ds-danger">{t('drawing.rejected')}</figcaption>}
        </figure>
    );
}

export function GiftDetail({ gift, data, onClose, onChanged, onShare }: { gift: PublicGift; data: PublicTree; onClose: () => void; onChanged: () => void; onShare?: (giftId: number) => void }) {
    const { t, i18n } = useTranslation('gifttree');
    const [reporting, setReporting] = useState(false);
    const [reason, setReason] = useState('');
    const [note, setNote] = useState<{ ok: boolean; text: string } | null>(null);
    const [busy, setBusy] = useState(false);
    const [editing, setEditing] = useState(false);
    const unlockAt = data.days.find(d => d.day === gift.day)?.unlockAt ?? null;
    const countdown = useCountdown(gift.view === 'locked' ? unlockAt : null);

    useEffect(() => {
        const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') onClose(); };
        window.addEventListener('keydown', onKey);
        return () => window.removeEventListener('keydown', onKey);
    }, [onClose]);

    const report = async () => {
        setBusy(true);
        try {
            await api.post(`/gift-tree/public/${data.channel}/gifts/${gift.id}/report`, { reason });
            setNote({ ok: true, text: t('public.reportSent') }); setReporting(false);
        } catch (e: any) {
            const code = e?.response?.data?.error;
            setNote({ ok: false, text: code === 'already_reported' ? t('public.reportAlready') : code === 'reason_required' ? t('public.reportReason') : t('public.errorGeneric') });
        } finally { setBusy(false); }
    };

    const cancel = async () => {
        setBusy(true);
        try { await api.delete(`/gift-tree/public/${data.channel}/gifts/${gift.id}`); onChanged(); onClose(); }
        catch { setNote({ ok: false, text: t('public.errorGeneric') }); }
        finally { setBusy(false); }
    };

    const who = gift.anonymous && !gift.display ? t('public.anonymous') : gift.display ?? t('public.anonymous');
    return (
        <div className="fixed inset-0 z-[100] flex items-center justify-center p-4 bg-black/60 backdrop-blur-sm" onClick={onClose} role="dialog" aria-modal="true" aria-label={t('public.giftTitle')}>
            <div className={`${card} relative w-full max-w-md 3xl:max-w-lg max-h-[90vh] overflow-y-auto`} onClick={e => e.stopPropagation()}>
                <button type="button" onClick={onClose} aria-label={t('public.close')} className="absolute top-3 right-3 p-1 rounded text-ds-soft hover:text-ds-text"><X className="w-5 h-5" /></button>
                <div className="flex items-center gap-4">
                    <div className="w-16 h-16 3xl:w-20 3xl:h-20 shrink-0">
                        {gift.zone === 'tree' ? <Ornament kind={gift.ornament} size={gift.size} className="w-full h-full" /> : <GiftBox wrap={gift.ornament} size={gift.size} className="w-full h-full" />}
                    </div>
                    <div className="min-w-0">
                        <p className="font-mono text-xs uppercase tracking-widest text-pub-accent-hi/80">{t('public.dayN', { day: gift.day })} · {t(`public.size.${gift.size}`)}</p>
                        <p className="text-xl 3xl:text-2xl font-black text-ds-text truncate">{t('public.from', { name: who })}</p>
                        {gift.mine && <p className="text-xs text-ds-soft">{t('public.yours')}{gift.amount != null && gift.currency ? ` · ${money(gift.amount, gift.currency, i18n.language)}` : ''}</p>}
                    </div>
                </div>

                <div className="mt-4 text-sm 3xl:text-base text-ds-text">
                    {gift.message ? <FormattedMessage text={gift.message} />
                        : gift.view === 'locked' ? <p className="text-ds-soft">{countdown ? t('public.lockedCountdown', { day: gift.day, time: countdown }) : t('public.lockedDay', { day: gift.day })}</p>
                            : gift.view === 'hidden' ? <p className="text-ds-soft">{t('public.hiddenMessage')}</p>
                                : gift.view === 'unlocked' ? <p className="text-ds-soft">{t(data.access.openMode === 'auto' ? 'public.waitingOpenAuto' : 'public.waitingOpen')}</p>
                                    : <p className="text-ds-soft">{t('public.noMessage')}</p>}
                </div>
                {gift.mine && gift.view === 'locked' && gift.message && <p className="mt-2 text-xs text-ds-soft">{t('public.onlyYouSee')}</p>}
                {gift.mine && gift.canEdit && !editing && <p className="mt-1 text-xs text-ds-soft">{t('edit.hint', { day: gift.day })}</p>}
                {gift.hidden && (gift.mine || data.access.canModerate) && <p className="mt-2 text-xs text-ds-warn">{t(gift.mine ? 'public.hiddenYours' : 'mod.hiddenNotice')}</p>}
                {gift.hasDrawing && <GiftDrawing channel={data.channel} gift={gift} />}

                {note && <p className={`mt-3 text-sm ${note.ok ? 'text-ds-ok' : 'text-ds-danger'}`}>{note.text}</p>}

                {data.access.canModerate && (gift.view === 'locked' || gift.view === 'unlocked' || gift.view === 'opened' || gift.view === 'hidden') && (
                    <div className="mt-5 pt-4 border-t border-pub-border">
                        <p className="mb-2 font-mono text-xs uppercase tracking-widest text-ds-soft">{t('mod.title')}</p>
                        {gift.anonymous && <p className="mb-2 text-xs text-ds-soft">{t('mod.anonymousRealName')}</p>}
                        <ModActions channel={data.channel} gift={gift} onDone={() => { onChanged(); onClose(); }} />
                    </div>
                )}

                {editing && <EditGift gift={gift} data={data} onCancel={() => setEditing(false)}
                    onDone={text => { setEditing(false); setNote({ ok: true, text }); onChanged(); }} />}

                <div className={`mt-5 flex flex-wrap gap-2 ${editing ? 'hidden' : ''}`}>
                    {gift.mine && gift.canEdit && (
                        <button type="button" onClick={() => { setEditing(true); setNote(null); }} className="inline-flex items-center gap-1.5 px-3 py-2 rounded-lg bg-pub-accent hover:bg-pub-accent-hover text-white text-sm font-bold"><Pencil className="w-4 h-4" />{t('edit.button')}</button>
                    )}
                    {gift.mine && onShare && !gift.hidden && (gift.view === 'locked' || gift.view === 'unlocked' || gift.view === 'opened') && (
                        <button type="button" onClick={() => onShare(gift.id)} className="inline-flex items-center gap-1.5 px-3 py-2 rounded-lg border border-pub-border text-sm font-semibold text-ds-text hover:border-pub-accent/60"><Share2 className="w-4 h-4" />{t('share.shareMine')}</button>
                    )}
                    {gift.canCancel && <button type="button" disabled={busy} onClick={cancel} className="px-3 py-2 rounded-lg border border-pub-border text-sm font-semibold text-ds-text hover:border-ds-danger/60">{t('public.cancelPending')}</button>}
                    {!gift.mine && data.me?.canGift && !data.access.canModerate && !reporting && (
                        <button type="button" onClick={() => setReporting(true)} className="inline-flex items-center gap-1.5 px-3 py-2 rounded-lg border border-pub-border text-sm text-ds-soft hover:text-ds-text"><Flag className="w-4 h-4" />{t('public.report')}</button>
                    )}
                </div>
                {reporting && (
                    <div className="mt-3 space-y-2">
                        <textarea value={reason} onChange={e => setReason(e.target.value)} maxLength={300} rows={3} placeholder={t('public.reportPlaceholder')}
                            className="w-full rounded-lg border border-pub-border bg-pub-raised p-2 text-sm text-ds-text" />
                        <div className="flex gap-2">
                            <button type="button" disabled={busy || !reason.trim()} onClick={report} className="px-3 py-2 rounded-lg bg-pub-accent text-white text-sm font-bold disabled:opacity-50">{t('public.reportSend')}</button>
                            <button type="button" onClick={() => setReporting(false)} className="px-3 py-2 rounded-lg border border-pub-border text-sm text-ds-soft">{t('public.cancel')}</button>
                        </div>
                    </div>
                )}
            </div>
        </div>
    );
}
