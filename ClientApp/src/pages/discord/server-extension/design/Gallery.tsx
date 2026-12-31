import { useCallback, useEffect, useRef, useState } from 'react';
import { Flag, Globe } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Alert, Badge, Button, Empty, Field, Input, Select, Spinner, Textarea } from '../../../../components/ds';
import api from '../../../../services/api';
import { errorCode } from '../types';
import { Failure } from './MyTemplates';
import type { GalleryItem } from './useTemplates';

const REASONS = ['offensive', 'misleading', 'copied', 'other'];
const DETAIL = 500;

/** Plantillas públicas ya revisadas: buscar, elegir una para verla y reportarla. */
export default function Gallery({ picked, onPick }: { picked: number | null; onPick: (id: number | null) => void }) {
    const { t } = useTranslation('discordmanage');
    const [text, setText] = useState('');
    const [query, setQuery] = useState('');
    const [sort, setSort] = useState('uses');
    const [items, setItems] = useState<GalleryItem[] | null>(null);
    const [more, setMore] = useState(false);
    const [page, setPage] = useState(1);
    const [busy, setBusy] = useState(false);
    const [error, setError] = useState<string | null>(null);
    const last = useRef(0);

    const load = useCallback(async (n: number) => {
        const call = ++last.current;
        setBusy(true); setError(null);
        try {
            const { data } = await api.get('/discord/templates/gallery', { params: { q: query || undefined, sort, page: n } });
            if (last.current !== call) return;
            setItems(old => n === 1 ? data.items : [...(old ?? []), ...data.items.filter((x: GalleryItem) => !old?.some(o => o.id === x.id))]);
            setMore(data.more); setPage(n);
        } catch (e) { if (last.current === call) setError(errorCode(e)); }
        if (last.current === call) setBusy(false);
    }, [query, sort]);
    useEffect(() => { const id = window.setTimeout(() => setQuery(text.trim()), 350); return () => window.clearTimeout(id); }, [text]);
    useEffect(() => { load(1); }, [load]);

    const item = items?.find(x => x.id === picked);
    return (
        <div className="space-y-4">
            <div className="grid grid-cols-1 sm:grid-cols-[1fr_14rem] gap-3">
                <Field label={t('templates.gallery.search')}><Input type="search" value={text} maxLength={60} onChange={e => { setText(e.target.value); onPick(null); }} /></Field>
                <Field label={t('templates.gallery.sort')}><Select value={sort} onChange={e => { setSort(e.target.value); onPick(null); }}>{['uses', 'recent'].map(x => <option key={x} value={x}>{t(`templates.gallery.${x}`)}</option>)}</Select></Field>
            </div>
            {error && <div className="space-y-3"><Failure code={error} /><Button variant="secondary" onClick={() => load(items ? page + 1 : 1)}>{t('retry')}</Button></div>}
            {!items && !error && <div className="flex justify-center py-6"><Spinner /></div>}
            {items?.length === 0 && <Empty icon={<Globe />} title={t(query ? 'templates.gallery.nothing' : 'templates.gallery.empty')}>{t(query ? 'templates.gallery.nothingText' : 'templates.gallery.emptyText')}</Empty>}
            <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
                {items?.map(x => (
                    <button key={x.id} type="button" data-gallery={x.id} aria-pressed={picked === x.id} onClick={() => onPick(x.id)}
                        className={`flex flex-col justify-start min-w-0 p-3 rounded-lg border bg-ds-bg text-left ${picked === x.id ? 'border-ds-accent' : 'border-ds-border hover:border-ds-accent'}`}>
                        <span className="block font-semibold text-ds-text break-words max-w-full">{x.name}</span>
                        <span className="flex flex-wrap items-center gap-2 mt-0.5 text-xs text-ds-soft"><span className="break-all">{t('templates.gallery.by', { name: x.author })}</span>{x.mine && <Badge tone="accent">{t('templates.gallery.mine')}</Badge>}</span>
                        {x.description && <span className="block mt-1 text-sm text-ds-soft break-words max-w-full">{x.description}</span>}
                        <span className="block mt-2 text-xs text-ds-soft">{t('templates.mine.size', { categories: x.categories, channels: x.channels, roles: x.roles })}</span>
                        <span className="block mt-1 text-xs text-ds-soft">{t('templates.gallery.used', { count: x.uses })}</span>
                    </button>
                ))}
            </div>
            {more && !error && <Button size="sm" variant="secondary" loading={busy} disabled={busy} onClick={() => load(page + 1)}>{t('templates.gallery.more')}</Button>}
            {item && !item.mine && <Report key={item.id} id={item.id} />}
        </div>
    );
}

function Report({ id }: { id: number }) {
    const { t } = useTranslation('discordmanage');
    const [open, setOpen] = useState(false);
    const [reason, setReason] = useState('');
    const [detail, setDetail] = useState('');
    const [busy, setBusy] = useState(false);
    const [done, setDone] = useState(false);
    const [error, setError] = useState<string | null>(null);
    const send = async () => {
        setBusy(true); setError(null);
        try { await api.post(`/discord/templates/gallery/${id}/report`, { reason, detail }); setDone(true); } catch (e) { setError(errorCode(e)); }
        setBusy(false);
    };
    if (done) return <Alert tone="ok">{t('templates.report.done')}</Alert>;
    return (
        <div className="space-y-4" data-report>
            <Button size="sm" variant="ghost" icon={<Flag />} aria-expanded={open} onClick={() => setOpen(!open)}>{t('templates.report.button')}</Button>
            {open && <div className="space-y-4 p-4 rounded-lg border border-ds-border">
                {error && <Failure code={error} />}
                <Field label={t('templates.report.why')}><Select value={reason} onChange={e => setReason(e.target.value)}><option value="">{t('design.chooseRole')}</option>{REASONS.map(x => <option key={x} value={x}>{t(`templates.report.${x}`)}</option>)}</Select></Field>
                <Field label={t(reason === 'other' ? 'templates.report.detailNeeded' : 'templates.report.detail')} hint={`${detail.length} / ${DETAIL}`}><Textarea rows={2} maxLength={DETAIL} value={detail} onChange={e => setDetail(e.target.value)} /></Field>
                <Button size="sm" loading={busy} disabled={busy || !reason || (reason === 'other' && !detail.trim())} onClick={send}>{t('templates.report.send')}</Button>
            </div>}
        </div>
    );
}
