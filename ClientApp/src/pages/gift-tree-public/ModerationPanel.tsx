import { useCallback, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Ban, EyeOff, Flag, ShieldCheck, X } from 'lucide-react';
import api from '../../services/api';
import Ornament from '../../components/gift-tree/Ornament';
import GiftBox from '../../components/gift-tree/GiftBox';
import FormattedMessage from '../../components/gift-tree/FormattedMessage';
import { GiftDrawing, card, money } from './Sections';
import type { ModGift, ModQueue, PublicTree } from './types';
import ModActions, { btn } from './ModActions';

// Árbol de regalos — moderación desde la página pública (A5b). La ven el streamer, los editores de su dashboard y los mods que
// deje el panel. Endpoints en GiftTreeModController (api/gift-tree/mod/{canal}).

type TabKey = 'drawings' | 'reports' | 'hidden' | 'blocked';


/** Carga la cola de moderación. 403 = la persona ya no modera (por ejemplo, le quitaron el mod). */
export function useModQueue(channel: string, enabled: boolean) {
    const [queue, setQueue] = useState<ModQueue | null>(null);
    const [forbidden, setForbidden] = useState(false);
    const load = useCallback(async () => {
        if (!enabled) return;
        try { setQueue((await api.get(`/gift-tree/mod/${encodeURIComponent(channel)}`)).data); setForbidden(false); }
        catch (e: any) { if (e?.response?.status === 403) setForbidden(true); }
    }, [channel, enabled]);
    useEffect(() => { load(); }, [load]);
    return { queue, forbidden, reload: load };
}

/** Cantidad de cosas por revisar (para el botón «Moderación»). */
export const pendingCount = (q: ModQueue | null) => q ? q.drawings.length + q.reports.length : 0;

/** Tarjeta de un regalo para quien modera: cuenta real, monto, mensaje y dibujo. */
export function ModGiftCard({ channel, gift, onDone, extra }: { channel: string; gift: ModGift; onDone: () => void; extra?: React.ReactNode }) {
    const { t, i18n } = useTranslation('gifttree');
    return (
        <article className="rounded-lg border border-pub-border bg-pub-surface p-4 space-y-3">
            <div className="flex items-start gap-3">
                <div className="w-12 h-12 shrink-0">
                    {gift.zone === 'tree' ? <Ornament kind={gift.ornament} size={gift.size} className="w-full h-full" /> : <GiftBox wrap={gift.ornament} size={gift.size} className="w-full h-full" />}
                </div>
                <div className="min-w-0 flex-1">
                    <p className="font-bold text-ds-text break-words">
                        {gift.donor.display}
                        <span className="ml-2 font-normal text-xs text-ds-soft">{t(`mod.platform.${gift.donor.platform}`)} · @{gift.donor.login}</span>
                    </p>
                    <p className="text-xs text-ds-soft">
                        {t('public.dayN', { day: gift.day })} · {money(gift.amount, gift.currency, i18n.language)}
                        {gift.anonymous && <> · {t('mod.anonymousTag')}</>}
                        {gift.hidden && <> · <span className="text-ds-warn">{t('mod.hiddenTag')}</span></>}
                        {gift.reports > 0 && <> · <span className="text-ds-warn">{t('mod.reportsTag', { count: gift.reports })}</span></>}
                    </p>
                </div>
            </div>
            {extra}
            <div className="text-sm text-ds-text">
                {gift.message ? <FormattedMessage text={gift.message} /> : <p className="text-ds-soft">{t('public.noMessage')}</p>}
            </div>
            {gift.hasDrawing && (
                <div className="max-w-sm">
                    <GiftDrawing channel={channel} gift={gift} captions={false} />
                    <p className="mt-1 text-xs text-ds-soft">{t(`mod.drawingStatus.${gift.drawingStatus ?? 'pending'}`)}</p>
                </div>
            )}
            <ModActions channel={channel} gift={gift} onDone={onDone} />
        </article>
    );
}

export default function ModerationPanel({ data, onClose, onChanged }: { data: PublicTree; onClose: () => void; onChanged: () => void }) {
    const { t, i18n } = useTranslation('gifttree');
    const { queue, forbidden, reload } = useModQueue(data.channel, true);
    const [tab, setTab] = useState<TabKey>('drawings');
    const [busy, setBusy] = useState(false);
    const done = () => { reload(); onChanged(); };
    const base = `/gift-tree/mod/${encodeURIComponent(data.channel)}`;

    useEffect(() => {
        const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') onClose(); };
        window.addEventListener('keydown', onKey);
        return () => window.removeEventListener('keydown', onKey);
    }, [onClose]);

    const simple = async (fn: () => Promise<unknown>) => {
        setBusy(true);
        try { await fn(); done(); } catch { /* la lista se recarga igual */ reload(); } finally { setBusy(false); }
    };

    const tabs: { key: TabKey; count: number; icon: React.ReactNode }[] = queue ? [
        { key: 'drawings', count: queue.drawings.length, icon: <ShieldCheck className="w-4 h-4" /> },
        { key: 'reports', count: queue.reports.length, icon: <Flag className="w-4 h-4" /> },
        { key: 'hidden', count: queue.hidden.length, icon: <EyeOff className="w-4 h-4" /> },
        { key: 'blocked', count: queue.blocked.length, icon: <Ban className="w-4 h-4" /> },
    ] : [];

    const empty = (text: string) => <p className="text-sm text-ds-soft py-6 text-center">{text}</p>;

    return (
        <div className="fixed inset-0 z-[100] flex items-stretch sm:items-center justify-center sm:p-4 bg-black/60 backdrop-blur-sm" onClick={onClose} role="dialog" aria-modal="true" aria-label={t('mod.title')}>
            <div className={`${card} relative w-full sm:max-w-3xl sm:max-h-[90vh] 3xl:[zoom:1.2] 3xl:max-h-[75vh] 4xl:[zoom:1.6] 4xl:max-h-[56vh] overflow-y-auto rounded-none sm:rounded-lg`} onClick={e => e.stopPropagation()}>
                <button type="button" onClick={onClose} aria-label={t('public.close')} className="absolute top-3 right-3 p-1 rounded text-ds-soft hover:text-ds-text"><X className="w-5 h-5" /></button>
                <h2 className="text-xl 3xl:text-2xl font-black text-ds-text pr-8">{t('mod.title')}</h2>
                <p className="mt-1 text-sm text-ds-soft">{queue?.access.canOpen ? t('mod.introOwner') : t('mod.introMod')}</p>

                {forbidden && <p className="mt-4 text-sm text-ds-warn">{t('mod.forbidden')}</p>}
                {!queue && !forbidden && <p className="mt-4 text-sm text-ds-soft">{t('public.loading')}</p>}

                {queue && (
                    <>
                        <div className="mt-4 flex flex-wrap gap-2" role="tablist">
                            {tabs.map(x => (
                                <button key={x.key} type="button" role="tab" aria-selected={tab === x.key} onClick={() => setTab(x.key)}
                                    className={`inline-flex items-center gap-1.5 px-3 py-2 rounded-lg border text-sm font-semibold ${tab === x.key ? 'border-pub-accent bg-pub-accent/15 text-ds-text' : 'border-pub-border text-ds-soft hover:text-ds-text'}`}>
                                    {x.icon}{t(`mod.tabs.${x.key}`)}<span className="ml-1 text-xs">{x.count}</span>
                                </button>
                            ))}
                        </div>

                        <div className="mt-4 space-y-3">
                            {tab === 'drawings' && (queue.drawings.length === 0 ? empty(t('mod.emptyDrawings'))
                                : queue.drawings.map(g => <ModGiftCard key={g.id} channel={data.channel} gift={g} onDone={done} />))}

                            {tab === 'reports' && (queue.reports.length === 0 ? empty(t('mod.emptyReports'))
                                : queue.reports.map(r => (
                                    <ModGiftCard key={r.id} channel={data.channel} gift={r.gift} onDone={done} extra={
                                        <div className="rounded-lg border border-ds-warn/40 bg-ds-warn/10 p-3 text-sm">
                                            <p className="text-ds-warn font-semibold">{t('mod.reportReason')}</p>
                                            <p className="text-ds-text break-words">{r.reason}</p>
                                            <button type="button" disabled={busy} onClick={() => simple(() => api.post(`${base}/reports/${r.id}/dismiss`))}
                                                className="mt-2 text-xs underline text-ds-soft hover:text-ds-text">{t('mod.dismissReport')}</button>
                                        </div>
                                    } />
                                )))}

                            {tab === 'hidden' && (queue.hidden.length === 0 ? empty(t('mod.emptyHidden'))
                                : queue.hidden.map(g => <ModGiftCard key={g.id} channel={data.channel} gift={g} onDone={done} />))}

                            {tab === 'blocked' && (queue.blocked.length === 0 ? empty(t('mod.emptyBlocked'))
                                : queue.blocked.map(b => (
                                    <div key={b.id} className="rounded-lg border border-pub-border bg-pub-surface p-4 flex flex-wrap items-center gap-3">
                                        <div className="min-w-0 flex-1">
                                            <p className="font-bold text-ds-text break-words">{b.donorDisplay || t('public.anonymous')}
                                                <span className="ml-2 font-normal text-xs text-ds-soft">{t(`mod.platform.${b.donorPlatform}`, { defaultValue: b.donorPlatform })}</span></p>
                                            <p className="text-xs text-ds-soft">{t('mod.blockedSince', { date: new Date(b.createdAt).toLocaleDateString(i18n.language) })}{b.reason ? ` · ${b.reason}` : ''}</p>
                                        </div>
                                        <button type="button" disabled={busy} className={btn} onClick={() => simple(() => api.delete(`${base}/blocks/${b.id}`))}>{t('mod.unblock')}</button>
                                    </div>
                                )))}
                        </div>
                    </>
                )}
            </div>
        </div>
    );
}
