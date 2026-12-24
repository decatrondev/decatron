import { useEffect, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Download } from 'lucide-react';
import api from '../../../services/api';
import { Card, inputClass } from '../../../components/overlay-editor/ui';
import type { LiveDraft } from './live';
import { LiveRankingCard } from './LiveRanking';
import { Bar, Grid2, Notice, PlatformTag, SubTabs } from './shared';

// F9 — Estadísticas reales del módulo (SoundStats.cs). Los montos solo llegan a quien tiene control total del canal.

type Sub = 'summary' | 'users' | 'sounds' | 'income' | 'authored';
type Period = 'stream' | 'week' | 'month' | 'all';
interface Count { key: string; count: number }
interface Money { currency: string; amount: number }
interface Summary { live: boolean; played: number; people: number; tips: Money[] | null; platforms: Count[]; ways: Count[]; sounds: Count[]; months: Count[] }
interface Row { position: number; name: string; platform: string | null; count: number; amount: number | null }
interface People { live: boolean; lists: { platform: string | null; rows: Row[] }[]; tips: Row[] | null; currency: string | null; skippedOwn: number; skippedBots: number }
interface Income { year: number; years: number[]; last30: { provider: string; amounts: Money[]; count: number }[]; bits30: number; months: { month: string; played: number; tips: Money[]; bits: number }[] }
interface Authored { id: number; name: string; uses: number; channels: number; favorites: number }

const tz = () => { try { return Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC'; } catch { return 'UTC'; } };

/** Pide datos y los vuelve a pedir si cambia la clave. Si falla, deja reintentar. */
function useStats<T>(path: string, params: Record<string, unknown>, pick: (data: never) => T, extra = '') {
    const [state, setState] = useState<{ data: T | null; failed: boolean }>({ data: null, failed: false });
    const [n, setN] = useState(0);
    const key = path + JSON.stringify(params) + extra;
    useEffect(() => {
        let alive = true;
        setState(s => ({ ...s, failed: false }));
        api.get(`/sound-library/${path}`, { params: { ...params, tz: tz() } })
            .then(r => { if (alive) setState({ data: pick(r.data as never), failed: false }); })
            .catch(() => { if (alive) setState({ data: null, failed: true }); });
        return () => { alive = false; };
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [key, n]);
    return { ...state, retry: () => setN(x => x + 1) };
}

function Loaded<T>({ s, children }: { s: { data: T | null; failed: boolean; retry: () => void }; children: (data: T) => ReactNode }) {
    const { t } = useTranslation('soundlibrary');
    if (s.data) return <>{children(s.data)}</>;
    return s.failed
        ? <Notice tone="danger">{t('stats.failed')} <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm ml-2" onClick={s.retry}>{t('live.retry')}</button></Notice>
        : <p className="p-6 text-center text-ds-soft">{t('live.loading')}</p>;
}

function useFormat() {
    const { t, i18n } = useTranslation('soundlibrary');
    const lang = i18n.language?.startsWith('en') ? 'en-US' : 'es-PE';
    const months = t('stats.months', { returnObjects: true }) as string[];
    const num = (n: number) => n.toLocaleString(lang);
    const money = (list: Money[] | null) => !list?.length ? '—' : list.map(m => `${m.amount.toLocaleString(lang, { minimumFractionDigits: 2, maximumFractionDigits: 2 })} ${m.currency}`).join(' + ');
    return { num, money, month: (key: string) => months[Number(key.slice(5)) - 1] ?? key };
}

const Kpi = ({ label, value, hint }: { label: string; value: string; hint?: string }) => (
    <div className="rounded-lg border border-ds-border bg-ds-surface p-4 min-w-0">
        <p className="text-xs 3xl:text-sm uppercase font-bold text-ds-soft">{label}</p>
        <p className="mt-1 text-2xl 3xl:text-3xl font-black text-ds-text break-words">{value}</p>
        {hint && <p className="text-xs 3xl:text-sm text-ds-soft">{hint}</p>}
    </div>
);

export function LiveStats({ d }: { d: LiveDraft }) {
    const { t } = useTranslation('soundlibrary');
    const [sub, setSub] = useState<Sub>('summary');
    const [period, setPeriod] = useState<Period>('month');
    const summary = useStats('stats', { period }, (r: { stats: Summary; money: boolean }) => r);
    const [money, setMoney] = useState(false);
    useEffect(() => { if (summary.data) setMoney(summary.data.money); }, [summary.data]);

    const periodBar = (
        <div className="flex flex-wrap gap-1">
            {(['stream', 'week', 'month', 'all'] as Period[]).map(p => (
                <button key={p} type="button" aria-pressed={period === p} onClick={() => setPeriod(p)} className={period === p ? 'ds-btn ds-btn--primary ds-btn--sm' : 'ds-btn ds-btn--secondary ds-btn--sm'}>{t(`stats.period.${p}`)}</button>
            ))}
        </div>
    );
    return (
        <div className="space-y-6">
            <SubTabs<Sub> value={sub} onChange={setSub} items={(['summary', 'users', 'sounds', ...(money ? ['income'] : []), 'authored'] as Sub[]).map(id => ({ id, label: t(`stats.${id}`) }))} />
            {(sub === 'summary' || sub === 'users' || sub === 'sounds') && periodBar}
            {period === 'stream' && summary.data?.stats.live === false && sub !== 'income' && sub !== 'authored' && <Notice tone="info">{t('stats.notLive')}</Notice>}
            {sub === 'summary' && <Loaded s={summary}>{r => <SummaryView s={r.stats} />}</Loaded>}
            {sub === 'sounds' && <Loaded s={summary}>{r => <SoundsView rows={r.stats.sounds} />}</Loaded>}
            {sub === 'users' && <UsersView d={d} period={period} />}
            {sub === 'income' && money && <IncomeView />}
            {sub === 'authored' && <AuthoredView />}
        </div>
    );
}

function Shares({ rows, name }: { rows: Count[]; name: (key: string) => string }) {
    const { t } = useTranslation('soundlibrary');
    const { num } = useFormat();
    const total = rows.reduce((a, r) => a + r.count, 0);
    if (!total) return <p className="text-sm 3xl:text-base text-ds-soft">{t('stats.none')}</p>;
    return (
        <div className="space-y-3 text-sm 3xl:text-base">
            {rows.map(r => (
                <div key={r.key}>
                    <div className="flex justify-between gap-3 mb-1"><span className="text-ds-text first-letter:uppercase">{name(r.key)}</span><span className="text-ds-soft">{num(r.count)} · {Math.round((r.count / total) * 100)} %</span></div>
                    <Bar value={r.count} max={total} />
                </div>
            ))}
        </div>
    );
}

function SummaryView({ s }: { s: Summary }) {
    const { t } = useTranslation('soundlibrary');
    const { num, money, month } = useFormat();
    const max = Math.max(...s.months.map(m => m.count), 1);
    return (
        <>
            <div className={`grid grid-cols-2 gap-4 ${s.tips ? 'xl:grid-cols-4' : 'xl:grid-cols-3'}`}>
                <Kpi label={t('stats.kpi.played')} value={num(s.played)} />
                <Kpi label={t('stats.kpi.people')} value={num(s.people)} hint={t('stats.peopleHint')} />
                {s.tips && <Kpi label={t('stats.kpi.tips')} value={money(s.tips)} />}
                <Kpi label={t('stats.kpi.top')} value={s.sounds[0]?.key ?? '—'} />
            </div>
            <Card title={t('stats.byMonth')} description={t('stats.byMonthDesc')}>
                <div className="flex items-end gap-1 sm:gap-2 h-48">
                    {s.months.map(m => (
                        <div key={m.key} data-month={m.key} className="flex-1 min-w-0 flex flex-col items-center gap-1 h-full justify-end">
                            <span className="text-[10px] 3xl:text-xs text-ds-soft">{m.count > 0 ? num(m.count) : ''}</span>
                            <div className="w-full rounded-t bg-ds-accent" style={{ height: `${(m.count / max) * 80}%` }} />
                            <span className="text-[10px] 3xl:text-xs text-ds-soft">{month(m.key)}</span>
                        </div>
                    ))}
                </div>
            </Card>
            <Grid2>
                <Card title={t('stats.byPlatform')}><Shares rows={s.platforms} name={k => k === 'twitch' ? 'Twitch' : k === 'kick' ? 'Kick' : t('stats.web')} /></Card>
                <Card title={t('stats.byWay')}><Shares rows={s.ways} name={k => t(`act.via.${k}`, { defaultValue: k })} /></Card>
            </Grid2>
            <p className="text-xs 3xl:text-sm text-ds-soft">{t('stats.summaryNote')}</p>
        </>
    );
}

function SoundsView({ rows }: { rows: Count[] }) {
    const { t } = useTranslation('soundlibrary');
    return (
        <Card title={t('stats.topSounds')}>
            {rows.length === 0 ? <p className="text-sm 3xl:text-base text-ds-soft">{t('stats.none')}</p> : (
                <ol className="space-y-3">
                    {rows.map((s, i) => (
                        <li key={i} className="flex items-center gap-3 text-sm 3xl:text-base">
                            <span className="w-8 shrink-0 font-black text-ds-soft">#{i + 1}</span>
                            <span className="flex-1 min-w-0 sm:flex-none sm:w-44 3xl:w-56 truncate font-semibold text-ds-text">{s.key}</span>
                            <div className="hidden sm:block flex-1 min-w-0"><Bar value={s.count} max={rows[0].count} /></div>
                            <span className="w-20 shrink-0 text-right text-ds-soft">{t('stats.nTimes', { count: s.count })}</span>
                        </li>
                    ))}
                </ol>
            )}
        </Card>
    );
}

function PeopleList({ rows, value, score }: { rows: Row[]; value: (r: Row) => string; score: (r: Row) => number }) {
    const { t } = useTranslation('soundlibrary');
    if (!rows.length) return <p className="text-sm 3xl:text-base text-ds-soft">{t('stats.none')}</p>;
    return (
        <ol className="space-y-3">
            {rows.map((u, i) => (
                <li key={i} className="flex items-center gap-3 text-sm 3xl:text-base">
                    <span className="w-8 shrink-0 font-black text-ds-soft">#{u.position}</span>
                    {u.platform && <PlatformTag platform={u.platform as 'twitch' | 'kick'} />}
                    <span className="flex-1 min-w-0 sm:flex-none sm:w-40 3xl:w-52 truncate font-semibold text-ds-text">{u.name}</span>
                    <div className="hidden sm:block flex-1 min-w-0"><Bar value={score(u)} max={score(rows[0])} /></div>
                    <span className="shrink-0 text-right text-ds-soft">{value(u)}</span>
                </li>
            ))}
        </ol>
    );
}

function UsersView({ d, period }: { d: LiveDraft; period: Period }) {
    const { t } = useTranslation('soundlibrary');
    const { money } = useFormat();
    const r = d.ranking;
    // Al cambiar los ajustes del ranking se vuelve a pedir, ya guardados
    const s = useStats('stats/people', { period }, (x: People) => x, JSON.stringify([r.hidden, r.countOwn, r.countBots, r.split]));
    return (
        <div className="grid grid-cols-1 2xl:grid-cols-5 gap-6 items-start">
            <div className="2xl:col-span-3 space-y-6 min-w-0">
                <Loaded s={s}>{p => (
                    <>
                        {!r.countOwn && p.skippedOwn > 0 && <Notice tone="info">{t('overlays.rank.skippedOwn', { count: p.skippedOwn })}</Notice>}
                        {!r.countBots && p.skippedBots > 0 && <Notice tone="info">{t('overlays.rank.skippedBots', { count: p.skippedBots })}</Notice>}
                        {p.lists.map((l, i) => (
                            <Card key={l.platform ?? i} title={l.platform ? `${t('stats.rankTitle')} · ${l.platform === 'kick' ? 'Kick' : 'Twitch'}` : t('stats.rankTitle')}>
                                <PeopleList rows={l.rows} score={u => u.count} value={u => t('stats.nSounds', { count: u.count })} />
                            </Card>
                        ))}
                        {p.tips && (
                            <Card title={t('stats.supporters')} description={t('stats.supportersDesc')}>
                                <PeopleList rows={p.tips} score={u => u.amount ?? 0} value={u => money([{ currency: p.currency ?? '', amount: u.amount ?? 0 }])} />
                            </Card>
                        )}
                    </>
                )}</Loaded>
            </div>
            <div className="2xl:col-span-2 min-w-0"><LiveRankingCard d={d} /></div>
        </div>
    );
}

function IncomeView() {
    const { t } = useTranslation('soundlibrary');
    const { num, money, month } = useFormat();
    const [year, setYear] = useState<number | null>(null);
    const s = useStats('stats/income', year ? { year } : {}, (r: { income: Income }) => r.income);
    const csv = (i: Income) => {
        const currencies = [...new Set(i.months.flatMap(m => m.tips.map(x => x.currency)))].sort();
        const head = [t('stats.month'), t('stats.played'), ...currencies.map(c => `${t('stats.tipsCol')} ${c}`), 'Bits'];
        const lines = i.months.map(m => [m.month, m.played, ...currencies.map(c => (m.tips.find(x => x.currency === c)?.amount ?? 0).toFixed(2)), m.bits]);
        // BOM: para que Excel lea bien los acentos
        const url = URL.createObjectURL(new Blob(['\ufeff' + [head, ...lines].map(l => l.join(',')).join('\r\n')], { type: 'text/csv;charset=utf-8' }));
        const a = document.createElement('a');
        a.href = url; a.download = `decatron-${t('stats.csvName')}-${i.year}.csv`; a.click();
        window.setTimeout(() => URL.revokeObjectURL(url), 1000);
    };
    return (
        <Loaded s={s}>{i => (
            <>
                <div className="grid grid-cols-1 md:grid-cols-3 gap-4">
                    {['paypal', 'mercadopago', ...i.last30.map(x => x.provider).filter(p => p !== 'paypal' && p !== 'mercadopago')].map(p => (
                        <Kpi key={p} label={t(`stats.src.${p}`, { defaultValue: p })} value={money(i.last30.find(x => x.provider === p)?.amounts ?? null)} hint={t('stats.last30')} />
                    ))}
                    <Kpi label={t('stats.src.bits')} value={i.bits30 ? num(i.bits30) : '—'} hint={t('stats.last30')} />
                </div>
                <Card title={t('stats.yearTable')} actions={
                    <div className="flex flex-wrap items-center gap-2">
                        {i.years.length > 1 && <select className={`${inputClass} !w-auto`} aria-label={t('stats.year')} value={i.year} onChange={e => setYear(Number(e.target.value))}>{i.years.map(y => <option key={y} value={y}>{y}</option>)}</select>}
                        <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => csv(i)}><Download className="w-4 h-4" />{t('stats.csv')}</button>
                    </div>
                }>
                    <div className="overflow-x-auto">
                        <table className="w-full text-sm 3xl:text-base">
                            <thead><tr className="text-xs 3xl:text-sm uppercase text-ds-soft border-b border-ds-border">
                                <th className="text-left py-2 pr-3">{t('stats.month')}</th><th className="text-right py-2 pr-3">{t('stats.played')}</th><th className="text-right py-2 pr-3">{t('stats.tipsCol')}</th><th className="text-right py-2">Bits</th>
                            </tr></thead>
                            <tbody>
                                {i.months.map(m => (
                                    <tr key={m.month} className="border-b border-ds-border/60 text-ds-text">
                                        <td className="py-1.5 pr-3">{month(m.month)}</td><td className="py-1.5 pr-3 text-right">{num(m.played)}</td><td className="py-1.5 pr-3 text-right">{money(m.tips)}</td><td className="py-1.5 text-right">{m.bits ? num(m.bits) : '—'}</td>
                                    </tr>
                                ))}
                            </tbody>
                        </table>
                    </div>
                </Card>
                <Notice tone="info">{t('stats.incomeNote')} {t('stats.incomeNoteLive')}</Notice>
            </>
        )}</Loaded>
    );
}

function AuthoredView() {
    const { t } = useTranslation('soundlibrary');
    const s = useStats('stats/authored', {}, (r: { sounds: Authored[] }) => r.sounds);
    return (
        <Card title={t('stats.authoredTitle')} description={t('stats.authoredDesc')}>
            <Loaded s={s}>{rows => rows.length === 0 ? <p className="text-sm 3xl:text-base text-ds-soft">{t('stats.authoredNone')}</p> : (
                <ul className="space-y-3">
                    {rows.map(x => (
                        <li key={x.id} className="flex flex-wrap items-center gap-3 text-sm 3xl:text-base">
                            <span className="font-semibold text-ds-text flex-1 min-w-[140px]">{x.name}</span>
                            <span className="text-ds-soft">{t('stats.authoredUses', { count: x.uses })}</span>
                            <span className="text-ds-soft">{t('stats.authoredChannels', { count: x.channels })}</span>
                            <span className="text-ds-soft">{t('stats.authoredFavs', { count: x.favorites })}</span>
                        </li>
                    ))}
                </ul>
            )}</Loaded>
            <p className="mt-4 text-xs 3xl:text-sm text-ds-soft">{t('stats.authoredNote')}</p>
        </Card>
    );
}
