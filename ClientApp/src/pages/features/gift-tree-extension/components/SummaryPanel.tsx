import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { FileArchive, Loader2 } from 'lucide-react';
import api from '../../../../services/api';
import { downloadBlob } from '../../../../components/gift-tree/share/shareImage';
import type { GiftTreeCfg } from '../hooks/useGiftTreeConfig';

/** Panel lateral: estado del evento, próximo desbloqueo con cuenta regresiva y números del árbol. */
export default function SummaryPanel({ cfg }: { cfg: GiftTreeCfg }) {
    const { t, i18n } = useTranslation('gifttree');
    const s = cfg.server!;
    const ev = cfg.event!;
    const [now, setNow] = useState(() => Date.now());
    useEffect(() => { const id = window.setInterval(() => setNow(Date.now()), 1000); return () => window.clearInterval(id); }, []);

    const next = s.summary.nextUnlockAt ? new Date(s.summary.nextUnlockAt).getTime() : null;
    const left = next ? Math.max(0, next - now) : 0;
    const hh = Math.floor(left / 3_600_000), mm = Math.floor((left % 3_600_000) / 60_000), ss = Math.floor((left % 60_000) / 1000);
    const countdown = hh >= 24
        ? t('summary.inDays', { count: Math.floor(hh / 24) })
        : `${String(hh).padStart(2, '0')}:${String(mm).padStart(2, '0')}:${String(ss).padStart(2, '0')}`;
    const local = next ? new Intl.DateTimeFormat(i18n.language, { dateStyle: 'medium', timeStyle: 'short', timeZone: ev.timeZone }).format(new Date(next)) : '';
    const statusCls = ev.status === 'active' ? 'bg-ds-ok/15 text-ds-ok' : ev.status === 'closed' ? 'bg-ds-danger/15 text-ds-danger' : 'bg-ds-warn/15 text-ds-warn';

    const row = (label: string, value: React.ReactNode) => (
        <div className="flex items-center justify-between gap-3 py-2 border-b border-ds-border last:border-0">
            <span className="text-sm 3xl:text-base text-ds-soft">{label}</span>
            <span className="text-sm 3xl:text-base font-bold text-ds-text text-right">{value}</span>
        </div>
    );

    return (
        <div className="xl:sticky xl:top-6 space-y-4">
            <div className="bg-ds-surface rounded-lg border border-ds-border p-5 3xl:p-6">
                <div className="flex items-center justify-between gap-3 mb-4">
                    <h3 className="text-base 3xl:text-lg font-bold text-ds-text">{t('summary.title', { year: ev.year })}</h3>
                    <span className={`px-2.5 py-1 rounded-full text-xs 3xl:text-sm font-bold ${statusCls}`}>{t(`status.${ev.status}`)}</span>
                </div>
                {s.summary.nextUnlockDay ? (
                    <div className="rounded-lg bg-ds-bg border border-ds-border p-4 mb-4 text-center">
                        <p className="text-xs 3xl:text-sm font-bold uppercase text-ds-soft">{t('summary.nextUnlock', { day: s.summary.nextUnlockDay })}</p>
                        <p className="text-3xl 3xl:text-4xl font-black text-ds-text tabular-nums mt-1">{countdown}</p>
                        <p className="text-xs 3xl:text-sm text-ds-soft mt-1">{local} · {ev.timeZone}</p>
                    </div>
                ) : (
                    <p className="rounded-lg bg-ds-bg border border-ds-border p-4 mb-4 text-center text-sm 3xl:text-base text-ds-soft">{t('summary.allUnlocked')}</p>
                )}
                {row(t('summary.gifts'), s.summary.paidGifts)}
                {row(t('summary.total'), `US$ ${s.summary.totalUsd.toFixed(2)}`)}
                {row(t('summary.sack'), s.summary.sack)}
                {row(t('summary.goals'), `${s.summary.goalsReached} / ${cfg.goals.length}`)}
                {row(t('summary.reports'), s.summary.openReports)}
            </div>
            <div className="bg-ds-surface rounded-lg border border-ds-border p-5 3xl:p-6">
                <h3 className="text-base 3xl:text-lg font-bold text-ds-text mb-2">{t('summary.paymentsTitle')}</h3>
                {row('PayPal', s.payments.paypal ? t('guide.connected') : t('guide.notConnected'))}
                {s.payments.mercadoPagoAvailable && row('Mercado Pago', s.payments.mercadoPago ? t('guide.connected') : t('guide.notConnected'))}
            </div>
            <ExportCard cfg={cfg} />
        </div>
    );
}

/** Descarga de mensajes (A8c): ZIP con la planilla y los dibujos aprobados. Solo el dueño del canal. */
function ExportCard({ cfg }: { cfg: GiftTreeCfg }) {
    const { t, i18n } = useTranslation('gifttree');
    const s = cfg.server!;
    const ev = cfg.event!;
    const [state, setState] = useState<'idle' | 'loading' | 'error'>('idle');
    const [year, setYear] = useState(ev.year);
    useEffect(() => setYear(ev.year), [ev.year]);
    // Sin regalos en el vigente igual se puede bajar un año anterior
    const empty = year === ev.year && s.summary.paidGifts === 0;
    const download = async () => {
        setState('loading');
        const en = i18n.language.startsWith('en');
        try {
            const res = await api.get('/gift-tree/export', { params: { year, lang: en ? 'en' : 'es' }, responseType: 'blob' });
            const login = (s.channel ?? 'canal').toLowerCase().replace(/[^a-z0-9_]/g, '') || 'canal';
            downloadBlob(res.data, `${en ? 'gift-tree' : 'arbol'}-${login}-${year}.zip`);
            setState('idle');
        } catch { setState('error'); }
    };
    return (
        <div className="bg-ds-surface rounded-lg border border-ds-border p-5 3xl:p-6">
            <h3 className="text-base 3xl:text-lg font-bold text-ds-text">{t('export.title')}</h3>
            <p className="text-sm 3xl:text-base text-ds-soft mt-1">{t('export.description')}</p>
            {s.isOwner ? (
                <>
                    {s.years.length > 1 && (
                        <label className="mt-4 block">
                            <span className="text-xs 3xl:text-sm font-bold text-ds-soft">{t('export.year')}</span>
                            <select value={year} onChange={e => setYear(Number(e.target.value))}
                                className="mt-1 w-full px-3 py-2 rounded-lg bg-ds-bg border border-ds-border text-ds-text text-sm 3xl:text-base">
                                {s.years.map(y => <option key={y} value={y}>{y}</option>)}
                            </select>
                        </label>
                    )}
                    <button type="button" onClick={download} disabled={state === 'loading' || empty}
                        className="mt-4 w-full inline-flex items-center justify-center gap-2 px-4 py-2.5 rounded-lg bg-ds-accent hover:bg-ds-accent-hover text-ds-on-accent text-sm 3xl:text-base font-bold disabled:opacity-60">
                        {state === 'loading' ? <Loader2 className="w-4 h-4 animate-spin" /> : <FileArchive className="w-4 h-4" />}
                        {state === 'loading' ? t('export.preparing') : t('export.button')}
                    </button>
                    {empty && <p className="mt-2 text-xs 3xl:text-sm text-ds-soft">{t('export.empty')}</p>}
                    {state === 'error' && <p className="mt-2 text-xs 3xl:text-sm text-ds-danger">{t('export.error')}</p>}
                    <p className="mt-2 text-xs 3xl:text-sm text-ds-soft">{t('export.privacy')}</p>
                </>
            ) : (
                <p className="mt-3 text-xs 3xl:text-sm text-ds-soft">{t('export.ownerOnly')}</p>
            )}
        </div>
    );
}
