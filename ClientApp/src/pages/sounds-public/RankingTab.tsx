import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import api from '../../services/api';
import { Notice, SectionTitle } from '../song-request-public/shared';

// Pestaña Ranking de /sonidos/:channelName (F6.2): quienes más sonidos piden y, si el streamer lo activa, quienes más apoyaron.

export type RankingPeriod = 'stream' | 'week' | 'month' | 'all';
interface Row { position: number; name: string; platform?: 'twitch' | 'kick' | null; count: number; amount?: number | null }
interface Ranking { period: RankingPeriod; live: boolean; from?: string | null; lists: { platform?: 'twitch' | 'kick' | null; rows: Row[] }[]; tips?: Row[] | null; currency?: string | null }

const REFRESH_MS = 60_000;
const PLATFORM = { twitch: 'Twitch', kick: 'Kick' };
const small = 'text-xs 3xl:text-sm 4xl:text-base';
const body = 'text-sm 3xl:text-base 4xl:text-lg';

export default function RankingTab({ channel, periods, defaultPeriod }: { channel: string; periods: RankingPeriod[]; defaultPeriod: RankingPeriod }) {
    const { t, i18n } = useTranslation('soundlibrary');
    const [picked, setPicked] = useState<RankingPeriod>(defaultPeriod);
    const period = periods.includes(picked) ? picked : defaultPeriod;
    // Con su período: al cambiar no se muestran filas del anterior
    const [data, setData] = useState<{ period: RankingPeriod; value: Ranking | null } | null>(null);

    useEffect(() => {
        let alive = true;
        const load = async (quiet: boolean) => {
            try {
                const r = await api.get(`/public/sounds/${encodeURIComponent(channel)}/ranking`, { params: { period } });
                if (alive) setData({ period, value: r.data });
            } catch {
                if (alive && !quiet) setData({ period, value: null });
            }
        };
        load(false);
        const id = window.setInterval(() => { if (!document.hidden) load(true); }, REFRESH_MS);
        return () => { alive = false; window.clearInterval(id); };
    }, [channel, period]);

    const ready = data?.period === period;
    const r = ready ? data.value : null;
    const from = r?.from ? new Date(r.from) : null;
    const note = !r ? '' : period === 'all' ? t('page.rank.noteAll')
        : period === 'month' ? t('page.rank.noteMonth', { month: from?.toLocaleDateString(i18n.language, { month: 'long', year: 'numeric', timeZone: 'UTC' }) })
        : period === 'week' ? t('page.rank.noteWeek', { date: from?.toLocaleDateString(i18n.language, { day: 'numeric', month: 'long', timeZone: 'UTC' }) })
        : r.live && from ? t('page.rank.noteStream', { date: from.toLocaleString(i18n.language, { dateStyle: 'medium', timeStyle: 'short' }) }) : '';

    const renderRows = (rows: Row[], showPlatform: boolean, empty: string) => rows.length === 0 ? <Notice text={empty} /> : (
        <ol className="rounded-lg border border-pub-border bg-pub-surface divide-y divide-pub-border-soft overflow-hidden">
            {rows.map((x, i) => (
                <li key={i} className={`flex items-center gap-3 sm:gap-4 px-4 sm:px-5 py-3 4xl:px-7 4xl:py-4 ${body}`}>
                    <span className={`w-8 4xl:w-12 shrink-0 font-mono tabular-nums ${x.position <= 3 ? 'text-pub-accent-hi font-bold' : 'text-ds-soft'}`}>{x.position}</span>
                    <span className="min-w-0 flex-1">
                        <span className="block truncate font-semibold">{x.name}</span>
                        {showPlatform && x.platform && <span className={`block ${small} text-ds-soft`}>{PLATFORM[x.platform]}</span>}
                    </span>
                    <span className="shrink-0 text-right tabular-nums text-ds-soft">
                        {x.amount != null
                            ? `${x.amount.toLocaleString(i18n.language, { minimumFractionDigits: 2, maximumFractionDigits: 2 })} ${r?.currency ?? ''}`
                            : t('page.rank.sounds', { count: x.count })}
                    </span>
                </li>
            ))}
        </ol>
    );

    return (
        <section>
            {periods.length > 1 && (
                <div className="flex flex-wrap gap-2 mb-5" role="group" aria-label={t('page.rank.period')}>
                    {periods.map(p => (
                        <button key={p} type="button" aria-pressed={period === p} onClick={() => setPicked(p)}
                            className={`px-3.5 py-1.5 4xl:px-5 4xl:py-2.5 rounded-lg border ${body} transition-colors ${period === p
                                ? 'border-pub-accent text-ds-text bg-pub-raised' : 'border-pub-border text-ds-soft hover:text-ds-text'}`}>
                            {t(`page.rank.p.${p}`)}
                        </button>
                    ))}
                </div>
            )}
            {!ready ? <p className={`font-mono ${body} text-ds-soft animate-pulse`}>{t('page.loading')}</p>
                : !r ? <Notice text={t('page.error')} tone="error" />
                : !r.live ? <Notice text={t('page.rank.offline')} />
                : (
                    <>
                        {note && <p className={`mb-5 ${body} text-ds-soft`}>{note}</p>}
                        <div className={r.lists.length > 1 ? 'grid grid-cols-1 md:grid-cols-2 gap-6 items-start' : ''}>
                            {r.lists.map(l => (
                                <div key={l.platform ?? 'all'}>
                                    <SectionTitle>{l.platform ? PLATFORM[l.platform] : t('page.rank.title')}</SectionTitle>
                                    {renderRows(l.rows, !l.platform, t('page.rank.empty'))}
                                </div>
                            ))}
                        </div>
                        {r.tips && (
                            <div className="mt-8">
                                <SectionTitle>{t('page.rank.tipsTitle')}</SectionTitle>
                                {renderRows(r.tips, false, t('page.rank.tipsEmpty'))}
                                <p className={`mt-3 ${small} text-ds-soft`}>{t('page.rank.tipsNote')}</p>
                            </div>
                        )}
                    </>
                )}
        </section>
    );
}
