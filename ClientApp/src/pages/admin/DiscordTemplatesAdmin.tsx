import { useCallback, useEffect, useRef, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { Check, LayoutTemplate, X } from 'lucide-react';
import { Alert, Badge, Button, Empty, Field, Input, Segmented, Spinner } from '../../components/ds';
import { ConfigCard, ConfigHeader } from '../../components/dashboard/config';
import api from '../../services/api';
import type { DCategory, DChannel, Design, DRole } from '../discord/server-extension/design/model';
import ProposalPreview from '../discord/server-extension/design/ProposalPreview';
import { errorCode } from '../discord/server-extension/types';

// Revisión de la galería de plantillas de Discord (.dev/plans/DISCORD_SERVIDORES_PLAN.md, parte 8B). Textos: discordmanage.json → review.
interface Item {
    id: number; name: string; description?: string | null; author?: string | null; createdAt: string; update: boolean; categories: DCategory[]; loose: DChannel[]; roles: DRole[];
    delicate: { name: string; permissions: string[] }[]; adminRemoved: string[]; reports: { reason: string; detail?: string | null; by?: string | null; createdAt: string }[];
}
type View = 'pending' | 'reported' | 'live';
const EMPTY: Design = { community: true, categories: [], roles: [{ key: 'everyone', name: '@everyone', hoist: false, mentionable: false, permissions: '0', managed: false }] };

export default function DiscordTemplatesAdmin() {
    const { t, ready } = useTranslation('discordmanage');
    const navigate = useNavigate();
    const [view, setView] = useState<View>('pending');
    const [items, setItems] = useState<Item[] | null>(null);
    const [counts, setCounts] = useState({ pending: 0, reported: 0 });
    const [error, setError] = useState<string | null>(null);
    const [ok, setOk] = useState<string | null>(null);
    const last = useRef(0);
    const load = useCallback(async () => {
        const n = ++last.current;
        try { const { data } = await api.get('/admin/discord-templates', { params: { view } }); if (last.current === n) { setItems(data.items); setCounts(data.counts); } } catch (e) { if (last.current === n) setError(errorCode(e)); }
    }, [view]);
    useEffect(() => { setItems(null); load(); }, [load]);
    const act = async (id: number, what: string, note?: string) => {
        setError(null); setOk(null);
        try { await api.post(`/admin/discord-templates/${id}/${what}`, note === undefined ? {} : { note }); setOk(what); } catch (e) { setError(errorCode(e)); }
        await load();
    };

    if (!ready) return <div className="flex justify-center py-16"><Spinner /></div>;
    return (
        <div className="panel-scale space-y-6">
            <ConfigHeader onBack={() => navigate('/admin')} icon={<LayoutTemplate />} title={t('review.title')} subtitle={t('review.subtitle')} />
            <div className="overflow-x-auto"><div className="w-max"><Segmented value={view} onChange={x => { setView(x as View); setError(null); setOk(null); }} items={[{ id: 'pending', label: t('review.pending', { n: counts.pending }) }, { id: 'reported', label: t('review.reported', { n: counts.reported }) }, { id: 'live', label: t('review.live') }]} /></div></div>
            {error && <div className="space-y-3"><Alert tone="danger">{t(`review.errors.${error}`, { defaultValue: t('review.errors.unexpected') })}</Alert>{!items && <Button variant="secondary" onClick={() => { setError(null); load(); }}>{t('retry')}</Button>}</div>}
            {ok && <Alert tone="ok">{t(`review.done.${ok}`)}</Alert>}
            {!items && !error && <div className="flex justify-center py-16"><Spinner /></div>}
            {items?.length === 0 && <Empty icon={<LayoutTemplate />} title={t(`review.empty.${view}`)} />}
            <div className="grid grid-cols-1 xl:grid-cols-2 gap-6 items-start">{items?.map(x => <Card key={x.id} item={x} view={view} act={act} />)}</div>
        </div>
    );
}

function Card({ item, view, act }: { item: Item; view: View; act: (id: number, what: string, note?: string) => Promise<void> }) {
    const { t, i18n } = useTranslation('discordmanage');
    const [note, setNote] = useState('');
    const [busy, setBusy] = useState(false);
    const date = (d: string) => new Date(d).toLocaleString(i18n.language, { dateStyle: 'medium', timeStyle: 'short' });
    const go = async (what: string, withNote = false) => { setBusy(true); await act(item.id, what, withNote ? note.trim() : undefined); setBusy(false); };
    const no = view === 'pending' ? 'reject' : 'remove';
    return (
        <div data-review={item.id}><ConfigCard icon={<LayoutTemplate />} title={item.name} hint={t('review.by', { name: item.author ?? '—', date: date(item.createdAt) })}>
            <div className="space-y-4">
                {item.update && <Badge tone="accent">{t('review.update')}</Badge>}
                {item.description && <p className="text-sm text-ds-text break-words">{item.description}</p>}
                {item.reports.length > 0 && <Alert tone="danger" title={t('review.reports', { count: item.reports.length })}><ul className="list-disc pl-5 space-y-1">{item.reports.map((r, i) => <li key={i} className="break-words">{t(`templates.report.${r.reason}`)}{r.detail && `: ${r.detail}`} <span className="text-xs">({r.by ?? '—'}, {date(r.createdAt)})</span></li>)}</ul></Alert>}
                {item.delicate.length > 0 && <Alert tone="warn" title={t('templates.delicate')}><ul className="list-disc pl-5 space-y-1">{item.delicate.map(x => <li key={x.name} className="break-words"><span className="font-semibold">{x.name}:</span> {x.permissions.map(p => t(`permissions.${p}`)).join(', ')}</li>)}</ul></Alert>}
                {item.adminRemoved.length > 0 && <Alert tone="info">{t('review.adminRemoved', { roles: item.adminRemoved.join(', ') })}</Alert>}
                <ProposalPreview topics design={EMPTY} plan={{ categories: item.categories, loose: item.loose, roles: item.roles, reused: [] }} />
                <div className="space-y-3 pt-4 border-t border-ds-border">
                    <Field label={t('review.note')} hint={t('review.noteHint')}><Input value={note} maxLength={300} onChange={e => setNote(e.target.value)} /></Field>
                    <div className="flex flex-wrap gap-2">
                        {view === 'pending' && <Button size="sm" icon={<Check />} disabled={busy} onClick={() => go('approve')}>{t('review.approve')}</Button>}
                        {view === 'reported' && <Button size="sm" variant="secondary" icon={<Check />} disabled={busy} onClick={() => go('dismiss')}>{t('review.dismiss')}</Button>}
                        <Button size="sm" variant="danger" icon={<X />} disabled={busy || !note.trim()} onClick={() => go(no, true)}>{t(`review.${no}`)}</Button>
                    </div>
                </div>
            </div>
        </ConfigCard></div>
    );
}
