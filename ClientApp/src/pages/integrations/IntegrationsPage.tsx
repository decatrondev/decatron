import { useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useSearchParams } from 'react-router-dom';
import { ArrowLeft, ExternalLink, Search } from 'lucide-react';
import catalog from '../../data/integrations/catalog.json';
import statusFile from '../../data/integrations/status.json';
import DocsLanguageSwitch from '../../components/docs/DocsLanguageSwitch';
import RequestsTab from './RequestsTab';

// decatron.net/integraciones — catálogo público de lo que ofrecen las APIs de Twitch y Kick y de qué usa ya el bot.
// Estructura en src/data/integrations/catalog.json; el estado (usada / sin usar) lo genera
// .dev/tools/integrations_status.py leyendo el código; los textos viven en locales/{es,en}/integrations.json
// (se leen como objeto porque los ids llevan puntos).

type Platform = 'twitch' | 'kick';
type Kind = 'endpoint' | 'event';
type Used = 'used' | 'unused';

interface Entry {
    id: string; platform: Platform; kind: Kind; method: string; key: string; goal: string;
    scopes: string[]; url: string; version?: string;
}
interface Texts { name: string; desc: string }

const ENTRIES = catalog.entries as Entry[];
const GOALS = catalog.goals as string[];
const STATUS = statusFile.status as Record<string, string>;

const usedOf = (id: string): Used => (STATUS[id] === 'used' ? 'used' : 'unused');

function Segmented<T extends string>({ value, options, onChange, label }: {
    value: T; options: { id: T; label: string }[]; onChange: (v: T) => void; label: string;
}) {
    return (
        <div role="group" aria-label={label} className="inline-flex rounded-lg border border-pub-border bg-pub-surface p-0.5 text-white">
            {options.map(o => (
                <button key={o.id} type="button" onClick={() => onChange(o.id)} aria-pressed={value === o.id}
                    className={`px-3 py-1.5 text-sm rounded-md transition-colors ${value === o.id
                        ? 'bg-pub-accent text-white'
                        : 'text-[#9ca3af] hover:text-white'}`}>
                    {o.label}
                </button>
            ))}
        </div>
    );
}

export default function IntegrationsPage() {
    const { t } = useTranslation(['integrations']);
    const texts = t('entries', { returnObjects: true, ns: 'integrations' }) as unknown as Record<string, Texts>;
    const goalNames = t('goals', { returnObjects: true, ns: 'integrations' }) as unknown as Record<string, string>;

    const [params, setParams] = useSearchParams();
    const tab: 'catalog' | 'requests' = params.get('tab') === 'pedidos' ? 'requests' : 'catalog';
    const prefill = params.get('pedir') ?? undefined;
    const setTab = (k: 'catalog' | 'requests') => setParams(k === 'requests' ? { tab: 'pedidos' } : {}, { replace: true });

    const [q, setQ] = useState('');
    const [platform, setPlatform] = useState<'all' | Platform>('all');
    const [kind, setKind] = useState<'all' | Kind>('all');
    const [status, setStatus] = useState<'all' | Used>('all');
    const [goal, setGoal] = useState('all');

    const counts = useMemo(() => {
        const used = ENTRIES.filter(e => usedOf(e.id) === 'used').length;
        return { total: ENTRIES.length, used, unused: ENTRIES.length - used };
    }, []);

    const filtered = useMemo(() => {
        const needle = q.trim().toLowerCase();
        return ENTRIES.filter(e => {
            if (platform !== 'all' && e.platform !== platform) return false;
            if (kind !== 'all' && e.kind !== kind) return false;
            if (status !== 'all' && usedOf(e.id) !== status) return false;
            if (goal !== 'all' && e.goal !== goal) return false;
            if (!needle) return true;
            const tx = texts?.[e.id];
            return [tx?.name, tx?.desc, e.key, e.method, ...e.scopes].some(s => s?.toLowerCase().includes(needle));
        });
    }, [q, platform, kind, status, goal, texts]);

    const grouped = GOALS
        .map(g => ({ goal: g, list: filtered.filter(e => e.goal === g) }))
        .filter(g => g.list.length > 0);

    const filtersOn = q !== '' || platform !== 'all' || kind !== 'all' || status !== 'all' || goal !== 'all';
    const clear = () => { setQ(''); setPlatform('all'); setKind('all'); setStatus('all'); setGoal('all'); };

    return (
        <div className="panel-scale min-h-screen bg-pub-bg text-white">
            <header className="border-b border-pub-border">
                <div className="mx-auto max-w-5xl 3xl:max-w-7xl 4xl:max-w-[1800px] px-4 sm:px-6 py-4 flex items-center justify-between gap-3">
                    <Link to="/" className="inline-flex items-center gap-2 text-sm text-[#9ca3af] hover:text-white">
                        <ArrowLeft className="w-4 h-4" />{t('integrations:ui.back')}
                    </Link>
                    <DocsLanguageSwitch />
                </div>
            </header>

            <main className="mx-auto max-w-5xl 3xl:max-w-7xl 4xl:max-w-[1800px] px-4 sm:px-6 py-10 sm:py-14">
                <p className="text-pub-accent-hi text-sm font-semibold mb-3">{t('integrations:ui.nav')}</p>
                <h1 className="font-display text-3xl sm:text-4xl font-bold leading-tight max-w-3xl">{t('integrations:ui.title')}</h1>
                <p className="mt-4 text-[#9ca3af] max-w-3xl">{t('integrations:ui.subtitle')}</p>

                <dl className="mt-8 flex flex-wrap gap-x-10 gap-y-3">
                    {([['total', counts.total], ['used', counts.used], ['unused', counts.unused]] as const).map(([k, n]) => (
                        <div key={k}>
                            <dt className="text-xs uppercase tracking-wider text-[#9ca3af]">{t(`integrations:ui.stat.${k}`)}</dt>
                            <dd className={`text-2xl font-bold ${k === 'used' ? 'text-emerald-400' : ''}`}>{n}</dd>
                        </div>
                    ))}
                </dl>

                <div role="tablist" className="mt-10 flex gap-6 border-b border-pub-border">
                    {(['catalog', 'requests'] as const).map(k => (
                        <button key={k} role="tab" type="button" aria-selected={tab === k} onClick={() => setTab(k)}
                            className={`pb-3 text-sm font-semibold border-b-2 -mb-px transition-colors ${tab === k ? 'border-pub-accent text-white' : 'border-transparent text-[#9ca3af] hover:text-white'}`}>
                            {t(`integrations:ui.tabs.${k}`)}
                        </button>
                    ))}
                </div>

                {tab === 'requests' ? <div className="mt-8"><RequestsTab prefillCatalogId={prefill} /></div> : <>
                {/* Filtros */}
                <div className="mt-8 space-y-3">
                    <label className="relative block">
                        <Search className="w-4 h-4 absolute left-3 top-1/2 -translate-y-1/2 text-[#9ca3af] pointer-events-none" />
                        <input value={q} onChange={e => setQ(e.target.value)} placeholder={t('integrations:ui.search')}
                            aria-label={t('integrations:ui.search')}
                            className="w-full rounded-lg bg-pub-surface text-white border border-pub-border pl-9 pr-3 py-2.5 text-sm placeholder:text-[#9ca3af] focus:outline-none focus:border-pub-accent" />
                    </label>
                    <div className="flex flex-wrap items-center gap-3">
                        <Segmented<'all' | Platform> value={platform} onChange={setPlatform} label="platform" options={[
                            { id: 'all', label: t('integrations:ui.platform.all') },
                            { id: 'twitch', label: t('integrations:ui.platform.twitch') },
                            { id: 'kick', label: t('integrations:ui.platform.kick') }]} />
                        <Segmented<'all' | Kind> value={kind} onChange={setKind} label="kind" options={[
                            { id: 'all', label: t('integrations:ui.kind.all') },
                            { id: 'endpoint', label: t('integrations:ui.kind.endpoint') },
                            { id: 'event', label: t('integrations:ui.kind.event') }]} />
                        <Segmented<'all' | Used> value={status} onChange={setStatus} label="status" options={[
                            { id: 'all', label: t('integrations:ui.status.all') },
                            { id: 'used', label: t('integrations:ui.status.used') },
                            { id: 'unused', label: t('integrations:ui.status.unused') }]} />
                        <select value={goal} onChange={e => setGoal(e.target.value)} aria-label={t('integrations:ui.goal')}
                            className="rounded-lg bg-pub-surface text-white border border-pub-border px-3 py-2 text-sm focus:outline-none focus:border-pub-accent">
                            <option value="all">{t('integrations:ui.goalAll')}</option>
                            {GOALS.map(g => <option key={g} value={g}>{goalNames?.[g] ?? g}</option>)}
                        </select>
                    </div>
                </div>

                {/* Lista agrupada por tema */}
                <div className="mt-10 space-y-10">
                    {grouped.length === 0 && (
                        <div className="rounded-xl border border-pub-border bg-pub-surface p-6 text-sm text-[#9ca3af]">
                            {t('integrations:ui.empty')}{' '}
                            {filtersOn && <button type="button" onClick={clear} className="text-pub-accent-hi hover:underline">{t('integrations:ui.clear')}</button>}
                        </div>
                    )}
                    {grouped.map(g => (
                        <section key={g.goal} aria-labelledby={`g-${g.goal}`}>
                            <h2 id={`g-${g.goal}`} className="flex items-baseline gap-2 text-sm font-bold uppercase tracking-wider text-[#9ca3af] mb-3">
                                {goalNames?.[g.goal] ?? g.goal}
                                <span className="font-normal text-[#9ca3af]/60">{g.list.length}</span>
                            </h2>
                            <ul className="divide-y divide-pub-border-soft rounded-xl border border-pub-border bg-pub-surface">
                                {g.list.map(e => {
                                    const tx = texts?.[e.id];
                                    const used = usedOf(e.id) === 'used';
                                    return (
                                        <li key={e.id} className="p-4 sm:p-5 grid gap-3 sm:grid-cols-[1fr_auto] sm:gap-6">
                                            <div className="min-w-0">
                                                <div className="flex flex-wrap items-center gap-x-3 gap-y-1">
                                                    <h3 className="font-semibold">{tx?.name ?? e.key}</h3>
                                                    <span className="text-xs uppercase tracking-wide text-[#9ca3af]">{t(`integrations:ui.platform.${e.platform}`)}</span>
                                                </div>
                                                <p className="mt-1 font-mono text-xs text-pub-accent-hi break-all">
                                                    {e.kind === 'endpoint' ? `${e.method} /${e.key}` : e.key}
                                                    {e.version ? <span className="text-[#9ca3af]"> · v{e.version}</span> : null}
                                                </p>
                                                {tx?.desc && <p className="mt-2 text-sm text-[#9ca3af]">{tx.desc}</p>}
                                                {e.platform === 'twitch' && (
                                                    <p className="mt-3 flex flex-wrap items-center gap-2 text-xs text-[#9ca3af]">
                                                        <span>{t('integrations:ui.scopes')}:</span>
                                                        {e.scopes.length === 0
                                                            ? <span>{t('integrations:ui.noScopes')}</span>
                                                            : e.scopes.map(s => <code key={s} className="rounded bg-pub-raised border border-pub-border-soft px-1.5 py-0.5">{s}</code>)}
                                                    </p>
                                                )}
                                            </div>
                                            <div className="flex sm:flex-col sm:items-end items-center justify-between gap-3">
                                                <span className={`inline-flex items-center gap-1.5 text-xs font-semibold ${used ? 'text-emerald-400' : 'text-[#9ca3af]'}`}>
                                                    <span aria-hidden className={`w-2 h-2 rounded-full ${used ? 'bg-emerald-400' : 'bg-[#9ca3af]/50'}`} />
                                                    {t(`integrations:ui.status.${used ? 'used' : 'unused'}`)}
                                                </span>
                                                {!used && (
                                                    <Link to={`/integraciones?tab=pedidos&pedir=${encodeURIComponent(e.id)}`} className="text-xs font-semibold text-white rounded-md border border-pub-border px-2.5 py-1 hover:border-pub-accent">
                                                        {t('integrations:ui.requestThis')}
                                                    </Link>
                                                )}
                                                <a href={e.url} target="_blank" rel="noreferrer"
                                                    className="inline-flex items-center gap-1 text-xs text-pub-accent-hi hover:underline">
                                                    {t('integrations:ui.official')}<ExternalLink className="w-3 h-3" />
                                                </a>
                                            </div>
                                        </li>
                                    );
                                })}
                            </ul>
                        </section>
                    ))}
                </div>

                <p className="mt-12 pt-6 border-t border-pub-border text-xs text-[#9ca3af] max-w-3xl">{t('integrations:ui.note')}</p>
                </>}
            </main>
        </div>
    );
}
