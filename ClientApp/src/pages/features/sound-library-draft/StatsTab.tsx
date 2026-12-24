import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Download } from 'lucide-react';
import { Card, Field, Toggle, inputClass } from '../../../components/overlay-editor/ui';
import { MONTHLY, TOP_USERS } from './data';
import type { Draft } from './store';
import type { LiveDraft } from './live';
import { LiveStats } from './LiveStats';
import { Bar, Grid2, Notice, PlatformTag, SubTabs, Tag } from './shared';

type Sub = 'summary' | 'users' | 'sounds' | 'income' | 'authored';
type Period = 'stream' | 'week' | 'month' | 'all';

/** Panel real: LiveStats. Lo de abajo es la muestra del borrador. */
export default function StatsTab({ d }: { d: Draft }) {
    return d.live ? <LiveStats d={d as LiveDraft} /> : <SampleStats d={d} />;
}

function SampleStats({ d }: { d: Draft }) {
    const { t } = useTranslation('soundlibrary');
    const [sub, setSub] = useState<Sub>('summary');
    const [period, setPeriod] = useState<Period>('month');
    const [counts, setCounts] = useState<'count' | 'tips'>('count');
    const [joined, setJoined] = useState(true);
    const [hidden, setHidden] = useState('decatron_bot, tu_canal');
    const [onPage, setOnPage] = useState(true);

    const hiddenSet = new Set(hidden.split(',').map(x => x.trim().toLowerCase()).filter(Boolean));
    const users = TOP_USERS.filter(u => !hiddenSet.has(u.user.toLowerCase())).sort((a, b) => (counts === 'count' ? b.count - a.count : b.tips - a.tips));
    const maxUser = Math.max(...users.map(u => (counts === 'count' ? u.count : u.tips)), 1);
    const board = d.profiles.flatMap(p => p.buttons);
    const topSounds = board.map((b, i) => ({ name: b.name, plays: Math.max(5, 180 - i * 13 - (b.id % 7) * 4) })).sort((a, b) => b.plays - a.plays).slice(0, 10);
    const maxSound = topSounds[0]?.plays ?? 1;
    const maxMonth = Math.max(...MONTHLY.map(m => m.plays));
    const authored = d.sounds.filter(s => s.origin === 'mine' && s.visibility === 'public');
    const months = t('stats.months', { returnObjects: true }) as string[];

    const periodBar = (
        <div className="flex flex-wrap gap-1">
            {(['stream', 'week', 'month', 'all'] as Period[]).map(p => <button key={p} type="button" onClick={() => setPeriod(p)} className={period === p ? 'ds-btn ds-btn--primary ds-btn--sm' : 'ds-btn ds-btn--secondary ds-btn--sm'}>{t(`stats.period.${p}`)}</button>)}
        </div>
    );

    return (
        <div className="space-y-6">
            <SubTabs<Sub> value={sub} onChange={setSub} items={[
                { id: 'summary', label: t('stats.summary') }, { id: 'users', label: t('stats.users') }, { id: 'sounds', label: t('stats.sounds') },
                { id: 'income', label: t('stats.income') }, { id: 'authored', label: t('stats.authored') },
            ]} />

            {sub === 'summary' && (
                <>
                    {periodBar}
                    <div className="grid grid-cols-2 xl:grid-cols-4 gap-4">
                        {[
                            { k: 'played', v: '1.340' }, { k: 'people', v: '286' }, { k: 'tips', v: '131 USD' }, { k: 'top', v: 'Fallé' },
                        ].map(x => (
                            <div key={x.k} className="rounded-lg border border-ds-border bg-ds-surface p-4">
                                <p className="text-xs 3xl:text-sm uppercase font-bold text-ds-soft">{t(`stats.kpi.${x.k}`)}</p>
                                <p className="mt-1 text-2xl 3xl:text-3xl font-black text-ds-text">{x.v}</p>
                            </div>
                        ))}
                    </div>
                    <Card title={t('stats.byMonth')}>
                        <div className="flex items-end gap-2 h-48">
                            {MONTHLY.map(m => (
                                <div key={m.month} className="flex-1 flex flex-col items-center gap-1 h-full justify-end">
                                    <span className="text-[10px] 3xl:text-xs text-ds-soft">{m.plays}</span>
                                    <div className="w-full rounded-t bg-ds-accent" style={{ height: `${(m.plays / maxMonth) * 85}%` }} />
                                    <span className="text-[10px] 3xl:text-xs text-ds-soft">{months[m.month - 1]}</span>
                                </div>
                            ))}
                        </div>
                    </Card>
                    <Grid2>
                        <Card title={t('stats.byPlatform')}>
                            <div className="space-y-3 text-sm 3xl:text-base">
                                <div><div className="flex justify-between mb-1"><span className="text-ds-text">Twitch</span><span className="text-ds-soft">72 %</span></div><Bar value={72} max={100} /></div>
                                <div><div className="flex justify-between mb-1"><span className="text-ds-text">Kick</span><span className="text-ds-soft">28 %</span></div><Bar value={28} max={100} /></div>
                            </div>
                        </Card>
                        <Card title={t('stats.byWay')}>
                            <div className="space-y-3 text-sm 3xl:text-base">
                                {[['reward', 54], ['command', 21], ['tip', 15], ['extension', 10]].map(([k, v]) => (
                                    <div key={k}><div className="flex justify-between mb-1"><span className="text-ds-text">{t(`act.via.${k}`)}</span><span className="text-ds-soft">{v} %</span></div><Bar value={v as number} max={100} /></div>
                                ))}
                            </div>
                        </Card>
                    </Grid2>
                </>
            )}

            {sub === 'users' && (
                <div className="grid grid-cols-1 2xl:grid-cols-5 gap-6 items-start">
                    <div className="2xl:col-span-3">
                        <Card title={t('stats.rankTitle')} actions={periodBar}>
                            <ol className="space-y-3">
                                {users.map((u, i) => (
                                    <li key={u.user} className="flex items-center gap-3 text-sm 3xl:text-base">
                                        <span className="w-7 font-black text-ds-soft">#{i + 1}</span>
                                        {!joined && <PlatformTag platform={u.platform} />}
                                        <span className="w-32 3xl:w-40 truncate font-semibold text-ds-text">{u.user}</span>
                                        <div className="flex-1"><Bar value={counts === 'count' ? u.count : u.tips} max={maxUser} /></div>
                                        <span className="w-20 text-right text-ds-soft">{counts === 'count' ? t('stats.nSounds', { count: u.count }) : `${u.tips} USD`}</span>
                                    </li>
                                ))}
                            </ol>
                        </Card>
                    </div>
                    <div className="2xl:col-span-2">
                        <Card title={t('stats.rankCfg')} description={t('stats.rankCfgDesc')}>
                            <div className="space-y-4">
                                <Field label={t('stats.rankCounts')}>
                                    <select className={inputClass} value={counts} onChange={e => setCounts(e.target.value as 'count' | 'tips')}>
                                        <option value="count">{t('stats.rankByCount')}</option>
                                        <option value="tips">{t('stats.rankByTips')}</option>
                                    </select>
                                </Field>
                                <Toggle checked={joined} onChange={setJoined} label={t('stats.rankJoined')} hint={t('stats.rankJoinedHint')} />
                                <Field label={t('stats.rankHidden')} hint={t('stats.rankHiddenHint')}><input className={inputClass} value={hidden} onChange={e => setHidden(e.target.value)} /></Field>
                                <Toggle checked={onPage} onChange={setOnPage} label={t('stats.rankOnPage')} hint={t('stats.rankOnPageHint')} />
                            </div>
                        </Card>
                    </div>
                </div>
            )}

            {sub === 'sounds' && (
                <Card title={t('stats.topSounds')} actions={periodBar}>
                    <ol className="space-y-3">
                        {topSounds.map((s, i) => (
                            <li key={`${s.name}-${i}`} className="flex items-center gap-3 text-sm 3xl:text-base">
                                <span className="w-7 font-black text-ds-soft">#{i + 1}</span>
                                <span className="w-36 3xl:w-44 truncate font-semibold text-ds-text">{s.name}</span>
                                <div className="flex-1"><Bar value={s.plays} max={maxSound} /></div>
                                <span className="w-20 text-right text-ds-soft">{t('stats.nTimes', { count: s.plays })}</span>
                            </li>
                        ))}
                    </ol>
                </Card>
            )}

            {sub === 'income' && (
                <>
                    <div className="grid grid-cols-1 md:grid-cols-3 gap-4">
                        {[
                            { k: 'paypal', v: '86,00 USD' }, { k: 'mp', v: '45,00 USD' }, { k: 'bits', v: '—' },
                        ].map(x => (
                            <div key={x.k} className="rounded-lg border border-ds-border bg-ds-surface p-4">
                                <div className="flex items-center justify-between"><p className="text-xs 3xl:text-sm uppercase font-bold text-ds-soft">{t(`stats.src.${x.k}`)}</p>{x.k === 'bits' && <Tag>{t('common.soon')}</Tag>}</div>
                                <p className="mt-1 text-2xl 3xl:text-3xl font-black text-ds-text">{x.v}</p>
                                <p className="text-xs 3xl:text-sm text-ds-soft">{t('stats.last30')}</p>
                            </div>
                        ))}
                    </div>
                    <Card title={t('stats.yearTable')} actions={<button type="button" className="ds-btn ds-btn--secondary ds-btn--sm"><Download className="w-4 h-4" />{t('stats.csv')}</button>}>
                        <div className="overflow-x-auto">
                            <table className="w-full text-sm 3xl:text-base">
                                <thead><tr className="text-xs 3xl:text-sm uppercase text-ds-soft border-b border-ds-border"><th className="text-left py-2 pr-3">{t('stats.month')}</th><th className="text-right py-2 pr-3">{t('stats.played')}</th><th className="text-right py-2">{t('stats.tipsCol')}</th></tr></thead>
                                <tbody>
                                    {MONTHLY.map(m => (
                                        <tr key={m.month} className="border-b border-ds-border/60"><td className="py-1.5 pr-3 text-ds-text">{months[m.month - 1]}</td><td className="py-1.5 pr-3 text-right text-ds-text">{m.plays}</td><td className="py-1.5 text-right text-ds-text">{m.tips} USD</td></tr>
                                    ))}
                                </tbody>
                            </table>
                        </div>
                    </Card>
                    <Notice tone="info">{t('stats.incomeNote')}</Notice>
                </>
            )}

            {sub === 'authored' && (
                <Card title={t('stats.authoredTitle')} description={t('stats.authoredDesc')}>
                    {authored.length === 0 ? <p className="text-sm text-ds-soft">{t('stats.authoredNone')}</p> : (
                        <ul className="space-y-3">
                            {authored.map(s => (
                                <li key={s.id} className="flex flex-wrap items-center gap-3 text-sm 3xl:text-base">
                                    <span className="font-semibold text-ds-text flex-1 min-w-[140px]">{s.name}</span>
                                    <span className="text-ds-soft">{t('stats.authoredUses', { count: s.plays })}</span>
                                    <span className="text-ds-soft">{t('stats.authoredChannels', { count: Math.max(1, Math.round(s.plays / 30)) })}</span>
                                    <span className="text-ds-soft">{t('stats.authoredFavs', { count: Math.round(s.plays / 9) })}</span>
                                </li>
                            ))}
                        </ul>
                    )}
                    <p className="mt-4 text-xs 3xl:text-sm text-ds-soft">{t('stats.authoredNote')}</p>
                </Card>
            )}
        </div>
    );
}
