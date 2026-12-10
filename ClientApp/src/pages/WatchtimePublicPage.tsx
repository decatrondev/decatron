import { useEffect, useState } from 'react';
import { useParams, useSearchParams } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import api from '../services/api';
import { Chip, Notice } from './song-request-public/shared';
import { formatDuration } from './commands/watchtime/config';

// Ranking público de watchtime: /watchtime/:channelName (.dev/plans/watchtime/PLAN.md, F6).
// Mismo marco que /sr/:channelName. Solo muestra datos si el streamer lo activó en su panel.

const VIEWS = ['total', 'month', 'stream'] as const;
type View = typeof VIEWS[number];

interface Board {
    enabled: boolean;
    channel: { login: string; displayName: string; avatarUrl?: string | null };
    live: boolean;
    from: string | null;
    people: number;
    total: number;
    pageSize: number;
    items: { position: number; username: string; seconds: number; rank?: string | null }[];
}

const REFRESH_MS = 60_000; // el conteo avanza una vez por minuto

export default function WatchtimePublicPage() {
    const { channelName = '' } = useParams<{ channelName: string }>();
    const channel = channelName.toLowerCase();
    const { t, i18n } = useTranslation('watchtime');
    const [params, setParams] = useSearchParams();
    const [status, setStatus] = useState<'loading' | 'ok' | 'disabled' | 'notfound' | 'error'>('loading');
    const [board, setBoard] = useState<Board | null>(null);
    // La vista a la que pertenece lo que hay en pantalla: al cambiar de pestaña no se muestran filas de la otra
    const [shown, setShown] = useState<View | null>(null);
    const [search, setSearch] = useState('');
    const [query, setQuery] = useState({ search: '', page: 1 });

    const requested = params.get('tab');
    const view: View = (VIEWS as readonly string[]).includes(requested ?? '') ? (requested as View) : 'total';
    const setView = (next: View) => {
        setQuery(q => ({ ...q, page: 1 }));
        setParams(prev => {
            const p = new URLSearchParams(prev);
            if (next === 'total') p.delete('tab'); else p.set('tab', next);
            return p;
        }, { replace: true });
    };

    // El buscador espera a que se deje de escribir
    useEffect(() => {
        const id = window.setTimeout(() => setQuery(q => q.search === search.trim() ? q : { search: search.trim(), page: 1 }), 350);
        return () => window.clearTimeout(id);
    }, [search]);

    useEffect(() => {
        let alive = true;
        const load = async (quiet: boolean) => {
            try {
                const res = await api.get(`/public/watchtime/${encodeURIComponent(channel)}`, { params: { view, search: query.search || undefined, page: query.page } });
                if (!alive) return;
                setBoard(res.data);
                setShown(view);
                setStatus(res.data.enabled ? 'ok' : 'disabled');
            } catch (e) {
                // Una actualización automática que falla no borra lo que ya se ve
                if (alive && !quiet) setStatus((e as { response?: { status?: number } })?.response?.status === 404 ? 'notfound' : 'error');
            }
        };
        load(false);
        const id = window.setInterval(() => { if (!document.hidden) load(true); }, REFRESH_MS);
        return () => { alive = false; window.clearInterval(id); };
    }, [channel, view, query]);

    const name = board?.channel.displayName ?? channelName;
    useEffect(() => { if (board) document.title = t('public.pageTitle', { name: board.channel.displayName }); }, [board, t]);

    // Habla de personas concretas: se comparte por enlace, no se busca en Google
    useEffect(() => {
        const el = document.createElement('meta');
        el.name = 'robots'; el.content = 'noindex';
        document.head.appendChild(el);
        return () => el.remove();
    }, []);

    const pages = board?.enabled ? Math.max(1, Math.ceil(board.total / board.pageSize)) : 1;
    const ready = status === 'ok' && board?.enabled && shown === view;
    const from = board?.from ? new Date(board.from) : null;
    const note = !ready ? '' : view === 'total' ? t('public.noteTotal')
        : view === 'month' ? t('public.noteMonth', { month: from?.toLocaleDateString(i18n.language, { month: 'long', year: 'numeric', timeZone: 'UTC' }) })
        : from ? t(board!.live ? 'public.noteLive' : 'public.noteLast', { date: from.toLocaleString(i18n.language, { dateStyle: 'long', timeStyle: 'short' }) }) : '';
    const pageBtn = 'px-4 py-2 4xl:px-6 4xl:py-3 rounded-lg border border-pub-border bg-pub-surface text-sm 3xl:text-base 4xl:text-lg hover:border-pub-accent/50 disabled:opacity-40 disabled:hover:border-pub-border transition-colors';

    return (
        <div className="dark min-h-screen bg-pub-bg text-ds-text relative overflow-x-hidden">
            <div
                className="pointer-events-none fixed inset-0 opacity-[0.04]"
                style={{ backgroundImage: 'linear-gradient(#3161d8 1px, transparent 1px), linear-gradient(90deg, #3161d8 1px, transparent 1px)', backgroundSize: '40px 40px' }}
            />
            <div className="wt-page relative max-w-3xl 3xl:max-w-5xl 4xl:max-w-6xl mx-auto px-4 sm:px-6 py-10 sm:py-16 4xl:py-24">
                <header className="flex items-center gap-4 4xl:gap-6 mb-8 4xl:mb-12">
                    {board?.channel.avatarUrl
                        ? <img src={board.channel.avatarUrl} alt="" className="w-14 h-14 3xl:w-16 3xl:h-16 4xl:w-20 4xl:h-20 rounded-full border-2 border-pub-accent/40 shrink-0" />
                        : <div className="w-14 h-14 3xl:w-16 3xl:h-16 4xl:w-20 4xl:h-20 rounded-full bg-pub-raised border-2 border-pub-border shrink-0" />}
                    <div className="min-w-0 flex-1">
                        <p className="font-mono text-xs 3xl:text-sm 4xl:text-base uppercase tracking-widest text-pub-accent-hi/80">{t('public.label')}</p>
                        <h1 className="text-2xl sm:text-3xl 3xl:text-4xl 4xl:text-5xl font-black text-ds-text truncate">{name}</h1>
                    </div>
                    {status === 'ok' && board?.live && <span className="font-mono text-xs 3xl:text-sm 4xl:text-base shrink-0"><Chip tone="green">{t('public.live')}</Chip></span>}
                </header>

                {status === 'loading' && <p className="font-mono text-sm 3xl:text-base text-ds-soft animate-pulse">{t('public.loading')}</p>}
                {status === 'notfound' && <Notice text={t('public.notFound', { channel: channelName })} tone="error" />}
                {status === 'error' && <Notice text={t('public.error')} tone="error" />}
                {status === 'disabled' && <Notice text={t('public.disabled')} />}

                {status === 'ok' && (
                    <>
                        <nav role="tablist" className="flex mb-6 4xl:mb-10 border-b border-pub-border overflow-x-auto [scrollbar-width:none] [&::-webkit-scrollbar]:hidden">
                            {VIEWS.map(id => (
                                <button
                                    key={id}
                                    role="tab"
                                    aria-selected={view === id}
                                    onClick={() => setView(id)}
                                    className={`shrink-0 px-2.5 sm:px-4 py-2.5 4xl:px-6 4xl:py-3.5 font-mono text-[11px] sm:text-xs 3xl:text-sm 4xl:text-base uppercase tracking-wider sm:tracking-widest border-b-2 -mb-px transition-colors ${view === id
                                        ? 'border-pub-accent text-pub-accent-hi'
                                        : 'border-transparent text-ds-soft hover:text-ds-text'}`}
                                >
                                    {t(`public.tabs.${id}`)}
                                </button>
                            ))}
                        </nav>

                        <div className="flex flex-wrap items-center gap-x-4 gap-y-3 mb-4">
                            <input
                                value={search}
                                maxLength={50}
                                onChange={e => setSearch(e.target.value)}
                                placeholder={t('ranking.search')}
                                aria-label={t('ranking.search')}
                                className="w-full sm:w-72 4xl:w-96 rounded-lg border border-pub-border bg-pub-surface px-4 py-2.5 4xl:py-3.5 text-sm 3xl:text-base 4xl:text-lg text-ds-text placeholder:text-ds-soft focus:outline-none focus:border-pub-accent"
                            />
                            {ready && <span className="font-mono text-xs 3xl:text-sm 4xl:text-base text-ds-soft sm:ml-auto">{t(board!.people === 1 ? 'public.person' : 'ranking.total', { n: board!.people.toLocaleString(i18n.language) })}</span>}
                        </div>

                        {note && <p className="mb-4 text-sm 3xl:text-base 4xl:text-lg text-ds-soft">{note}</p>}

                        {!ready ? <p className="font-mono text-sm 3xl:text-base text-ds-soft animate-pulse">{t('public.loading')}</p>
                            : board!.items.length === 0 ? <Notice text={query.search ? t('ranking.noResults') : t(`public.empty.${view}`)} />
                            : (
                                <ol className="rounded-lg border border-pub-border bg-pub-surface divide-y divide-pub-border-soft overflow-hidden">
                                    {board!.items.map(r => (
                                        <li key={r.username} className="flex items-center gap-3 sm:gap-4 px-4 sm:px-5 py-3 4xl:px-7 4xl:py-4 text-sm 3xl:text-base 4xl:text-xl">
                                            <span className={`w-10 4xl:w-14 shrink-0 font-mono tabular-nums ${r.position <= 3 ? 'text-pub-accent-hi font-bold' : 'text-ds-soft'}`}>{r.position}</span>
                                            <span className="min-w-0 flex-1">
                                                <span className="block truncate font-semibold">{r.username}</span>
                                                {r.rank && <span className="block truncate text-xs 3xl:text-sm 4xl:text-base text-ds-soft">{r.rank}</span>}
                                            </span>
                                            <span className="shrink-0 text-right tabular-nums text-ds-soft">{formatDuration(r.seconds, 'hours_minutes', i18n.language)}</span>
                                        </li>
                                    ))}
                                </ol>
                            )}

                        {ready && pages > 1 && (
                            <div className="flex items-center justify-between gap-3 mt-5">
                                <button type="button" className={pageBtn} disabled={query.page <= 1} onClick={() => setQuery(q => ({ ...q, page: q.page - 1 }))}>{t('ranking.previous')}</button>
                                <span className="font-mono text-xs 3xl:text-sm 4xl:text-base text-ds-soft text-center">{t('ranking.page', { page: query.page, pages })}</span>
                                <button type="button" className={pageBtn} disabled={query.page >= pages} onClick={() => setQuery(q => ({ ...q, page: q.page + 1 }))}>{t('ranking.next')}</button>
                            </div>
                        )}
                    </>
                )}

                <footer className="mt-16 pt-6 border-t border-pub-border font-mono text-xs 3xl:text-sm text-ds-soft flex items-center justify-between flex-wrap gap-2">
                    <span>{t('public.footer')}</span>
                    <span className="text-pub-accent-hi/60">{window.location.host}</span>
                </footer>
            </div>
            {/* 4K sin escalado del sistema: igual que /sr */}
            <style>{'@media (min-width: 3200px) { .wt-page { zoom: 1.6; } }'}</style>
        </div>
    );
}
