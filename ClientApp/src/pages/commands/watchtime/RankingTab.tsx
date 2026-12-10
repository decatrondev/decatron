import { useEffect, useState } from 'react';
import { Check, Copy, ExternalLink, Globe, Pencil, Trophy } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Alert, Button, Empty, IconButton, Input, Spinner } from '../../../components/ds';
import { ConfigCard, ToggleRow } from '../../../components/dashboard/config';
import api from '../../../services/api';
import { formatDuration } from './config';
import type { TabProps } from './useWatchtimeConfig';
import AdjustModal from './AdjustModal';
import AdjustHistory from './AdjustHistory';

interface Row { userId: string; position: number; username: string; seconds: number; rank?: string | null; lastSeenAt: string }

export default function RankingTab({ config, extras, set, publicOn }: TabProps & { publicOn: boolean }) {
    const { t, i18n } = useTranslation('watchtime');
    const [search, setSearch] = useState('');
    const [query, setQuery] = useState({ search: '', page: 1 });
    const [data, setData] = useState<{ items: Row[]; total: number; pageSize: number; canEdit?: boolean } | null>(null);
    const [failed, setFailed] = useState(false);
    const [editing, setEditing] = useState<Row | null>(null);
    const [version, setVersion] = useState(0); // sube con cada corrección: recarga la lista y el historial

    // El buscador espera a que se deje de escribir
    useEffect(() => {
        const id = window.setTimeout(() => setQuery(q => q.search === search.trim() ? q : { search: search.trim(), page: 1 }), 350);
        return () => window.clearTimeout(id);
    }, [search]);

    useEffect(() => {
        let alive = true;
        api.get('/watchtime/ranking', { params: { search: query.search || undefined, page: query.page } })
            .then(res => { if (alive) { setData(res.data); setFailed(false); } })
            .catch(() => { if (alive) setFailed(true); });
        return () => { alive = false; };
    }, [query, version]);

    const pages = data ? Math.max(1, Math.ceil(data.total / data.pageSize)) : 1;

    const [copied, setCopied] = useState(false);
    const url = `${window.location.origin}/watchtime/${extras.channel}`;
    const copy = async () => {
        try { await navigator.clipboard.writeText(url); setCopied(true); window.setTimeout(() => setCopied(false), 1500); } catch { /* sin permiso del portapapeles */ }
    };

    return (<>
        <div className="space-y-6">
        <ConfigCard icon={<Globe />} title={t('publicCard.title')}>
            <ToggleRow title={t('publicCard.toggle')} description={t('publicCard.hint')} checked={config.publicRanking} onChange={v => set('publicRanking', v)} />
            {config.publicRanking && extras.channel && (publicOn ? (
                <div className="flex flex-wrap items-center gap-2 mt-4">
                    <code className="px-3 py-2 bg-ds-bg border border-ds-border rounded-lg text-sm font-mono text-ds-accent-text break-all">{url}</code>
                    <Button variant="secondary" size="sm" onClick={copy}>{copied ? <Check className="w-4 h-4" /> : <Copy className="w-4 h-4" />}{t(copied ? 'publicCard.copied' : 'publicCard.copy')}</Button>
                    <a href={url} target="_blank" rel="noreferrer" className="ds-btn ds-btn--secondary ds-btn--sm"><ExternalLink className="w-4 h-4" />{t('publicCard.open')}</a>
                </div>
            ) : <p className="text-sm text-ds-soft mt-4">{t('publicCard.saveFirst')}</p>)}
        </ConfigCard>
        <ConfigCard icon={<Trophy />} title={t('ranking.title')} hint={t('ranking.hint')}>
            <div className="flex flex-wrap items-center justify-between gap-3 mb-4">
                <div className="w-full sm:w-80">
                    <Input value={search} maxLength={50} placeholder={t('ranking.search')} aria-label={t('ranking.search')} onChange={e => setSearch(e.target.value)} />
                </div>
                {data && <span className="text-sm text-ds-soft">{t('ranking.total', { n: data.total.toLocaleString(i18n.language) })}</span>}
            </div>

            {failed ? <Alert tone="danger">{t('ranking.failed')}</Alert>
                : !data ? <div className="flex justify-center py-10"><Spinner /></div>
                : data.items.length === 0 ? <Empty icon={<Trophy />} title={query.search ? t('ranking.noResults') : t('ranking.empty')} />
                : <>
                    <table className="w-full text-sm">
                        <thead>
                            <tr className="text-left text-xs uppercase tracking-wide text-ds-soft border-b border-ds-border">
                                <th className="py-2 pr-3 w-14">#</th>
                                <th className="py-2 pr-3">{t('ranking.user')}</th>
                                <th className="py-2 sm:pr-3 text-right">{t('ranking.time')}</th>
                                <th className="py-2 text-right hidden sm:table-cell">{t('ranking.lastSeen')}</th>
                                {data.canEdit && <th className="py-2 w-12"><span className="sr-only">{t('adjust.open')}</span></th>}
                            </tr>
                        </thead>
                        <tbody>
                            {data.items.map(r => (
                                <tr key={r.userId ?? r.username} className="border-b border-ds-border/60">
                                    <td className="py-2 pr-3 text-ds-soft tabular-nums">{r.position}</td>
                                    <td className="py-2 pr-3 text-ds-text font-semibold break-all">{r.username}{r.rank && <span className="block text-xs font-normal text-ds-soft break-words">{r.rank}</span>}</td>
                                    <td className="py-2 sm:pr-3 text-right text-ds-text tabular-nums">{formatDuration(r.seconds, 'hours_minutes', i18n.language)}</td>
                                    <td className="py-2 text-right text-ds-soft whitespace-nowrap hidden sm:table-cell">{new Date(r.lastSeenAt).toLocaleDateString(i18n.language)}</td>
                                    {data.canEdit && <td className="py-1 text-right"><IconButton size="sm" label={t('adjust.title', { name: r.username })} icon={<Pencil className="w-4 h-4" />} onClick={() => setEditing(r)} /></td>}
                                </tr>
                            ))}
                        </tbody>
                    </table>
                    {pages > 1 && (
                        <div className="flex items-center justify-between gap-3 mt-4">
                            <Button variant="secondary" size="sm" disabled={query.page <= 1} onClick={() => setQuery(q => ({ ...q, page: q.page - 1 }))}>{t('ranking.previous')}</Button>
                            <span className="text-xs text-ds-soft">{t('ranking.page', { page: query.page, pages })}</span>
                            <Button variant="secondary" size="sm" disabled={query.page >= pages} onClick={() => setQuery(q => ({ ...q, page: q.page + 1 }))}>{t('ranking.next')}</Button>
                        </div>
                    )}
                </>}
        </ConfigCard>
        {data?.canEdit && <AdjustHistory version={version} />}
        </div>
        {editing && <AdjustModal person={editing} onClose={() => setEditing(null)} onDone={() => { setEditing(null); setVersion(v => v + 1); }} />}
    </>);
}
