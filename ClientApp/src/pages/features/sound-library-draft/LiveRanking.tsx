import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Card, Field, Toggle, inputClass } from '../../../components/overlay-editor/ui';
import type { LiveDraft, RankingPeriod, RankingSettings } from './live';
import { Grid2, Notice } from './shared';

const PERIODS: RankingPeriod[] = ['stream', 'week', 'month', 'all'];

/** F6.2 — Ajustes del ranking de la página pública. Se guardan al momento; los nombres ocultos, con su botón. */
export function LiveRankingCard({ d }: { d: LiveDraft }) {
    const { t } = useTranslation('soundlibrary');
    const r = d.ranking;
    const saved = r.hidden.join(', ');
    const [hidden, setHidden] = useState(saved);
    const [msg, setMsg] = useState<{ ok: boolean; text: string } | null>(null);
    useEffect(() => { setHidden(saved); }, [saved]);
    const save = async (patch: Partial<RankingSettings>, done?: string) => {
        const code = await d.saveRanking({ ...r, ...patch });
        setMsg(code ? { ok: false, text: t(`rankLive.err.${code}`, { defaultValue: t('live.err.unknown') }) } : done ? { ok: true, text: done } : null);
    };
    const togglePeriod = (p: RankingPeriod) => {
        const periods = PERIODS.filter(x => (x === p ? !r.periods.includes(p) : r.periods.includes(x)));
        if (periods.length > 0) save({ periods, defaultPeriod: periods.includes(r.defaultPeriod) ? r.defaultPeriod : periods[0] });
    };
    return (
        <Card title={t('rankLive.title')} description={t('rankLive.desc')}>
            <div className="space-y-4">
                {msg && <Notice tone={msg.ok ? 'ok' : 'danger'}>{msg.text}</Notice>}
                {!d.page.enabled && <Notice tone="warn">{t('rankLive.pageOff')}</Notice>}
                <Toggle checked={r.enabled} onChange={v => save({ enabled: v })} label={t('rankLive.on')} />
                {r.enabled && (
                    <>
                        <Field label={t('rankLive.periods')} hint={t('rankLive.periodsHint')}>
                            <div className="flex flex-wrap gap-2">
                                {PERIODS.map(p => (
                                    <button key={p} type="button" aria-pressed={r.periods.includes(p)} onClick={() => togglePeriod(p)}
                                        className={r.periods.includes(p) ? 'ds-btn ds-btn--primary ds-btn--sm' : 'ds-btn ds-btn--secondary ds-btn--sm'}>{t(`page.rank.p.${p}`)}</button>
                                ))}
                            </div>
                        </Field>
                        <Grid2>
                            <Field label={t('rankLive.first')}>
                                <select className={inputClass} value={r.defaultPeriod} onChange={e => save({ defaultPeriod: e.target.value as RankingPeriod })}>
                                    {r.periods.map(p => <option key={p} value={p}>{t(`page.rank.p.${p}`)}</option>)}
                                </select>
                            </Field>
                            <Field label={t('rankLive.size')}>
                                <select className={inputClass} value={r.size} onChange={e => save({ size: Number(e.target.value) })}>
                                    {[5, 10, 25, 50].map(n => <option key={n} value={n}>{n}</option>)}
                                </select>
                            </Field>
                        </Grid2>
                        <Toggle checked={r.split} onChange={v => save({ split: v })} label={t('rankLive.split')} hint={t('rankLive.splitHint')} />
                        <Toggle checked={r.countOwn} onChange={v => save({ countOwn: v })} label={t('rankLive.countOwn')} hint={t('rankLive.countOwnHint')} />
                        <Toggle checked={r.countBots} onChange={v => save({ countBots: v })} label={t('rankLive.countBots')} hint={t('rankLive.countBotsHint')} />
                        <Field label={t('rankLive.hidden')} hint={t('rankLive.hiddenHint')}>
                            <div className="flex flex-wrap gap-2">
                                <input className={`${inputClass} flex-1 min-w-[180px]`} value={hidden} onChange={e => setHidden(e.target.value)} placeholder={t('rankLive.hiddenPh')} />
                                <button type="button" className="ds-btn ds-btn--primary ds-btn--sm" disabled={hidden.trim() === saved}
                                    onClick={() => save({ hidden: hidden.split(/[\s,]+/).filter(Boolean) }, t('rankLive.hiddenSaved'))}>{t('common.save')}</button>
                            </div>
                        </Field>
                        <Toggle checked={r.tips} onChange={v => save({ tips: v })} label={t('rankLive.tips')} hint={t('rankLive.tipsHint')} />
                        {r.tips && <Toggle checked={r.tipAmounts} onChange={v => save({ tipAmounts: v })} label={t('rankLive.tipAmounts')} hint={t('rankLive.tipAmountsHint')} />}
                    </>
                )}
                <p className="text-xs 3xl:text-sm text-ds-soft">{t('rankLive.note')}</p>
            </div>
        </Card>
    );
}
