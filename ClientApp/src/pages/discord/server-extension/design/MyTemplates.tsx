import { useState } from 'react';
import { Globe, Link2, Pencil, Trash2 } from 'lucide-react';
import { Link } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { Alert, Badge, Button, Empty, Field, Input, Spinner, Textarea } from '../../../../components/ds';
import api from '../../../../services/api';
import { errorCode } from '../types';
import { TEMPLATE_DESCRIPTION, TEMPLATE_NAME, templateLink, type MyTemplate, type useMyTemplates } from './useTemplates';

type Panel = 'link' | 'public' | 'edit' | 'delete' | null;

/** Las plantillas guardadas: elegir una para verla y compartirla, cambiarle el nombre o borrarla. */
export default function MyTemplates({ mine, picked, onPick }: { mine: ReturnType<typeof useMyTemplates>; picked: number | null; onPick: (id: number | null) => void }) {
    const { t } = useTranslation('discordmanage');
    const [panel, setPanel] = useState<Panel>(null);
    const { items, limit, error, load } = mine;
    if (!items) return error ? <div className="space-y-3"><Failure code={error} /><Button variant="secondary" onClick={load}>{t('retry')}</Button></div> : <div className="flex justify-center py-6"><Spinner /></div>;
    const item = items.find(x => x.id === picked);
    return (
        <div className="space-y-4">
            <p className="text-sm text-ds-soft" data-template-count>{t('templates.mine.count', { n: items.length, max: limit })} <Link to="/supporters" target="_blank" className="text-ds-accent underline">{t('ai.plans')}</Link></p>
            {items.length === 0 && <Empty icon={<Link2 />} title={t('templates.mine.empty')}>{t('templates.mine.emptyText')}</Empty>}
            <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
                {items.map(x => (
                    <button key={x.id} type="button" data-mine={x.id} aria-pressed={picked === x.id} onClick={() => { setPanel(null); onPick(x.id); }}
                        className={`flex flex-col justify-start min-w-0 p-3 rounded-lg border bg-ds-bg text-left ${picked === x.id ? 'border-ds-accent' : 'border-ds-border hover:border-ds-accent'}`}>
                        <span className="block font-semibold text-ds-text break-words max-w-full">{x.name}</span>
                        {x.description && <span className="block mt-1 text-sm text-ds-soft break-words max-w-full">{x.description}</span>}
                        <span className="flex flex-wrap items-center gap-2 mt-2 text-xs text-ds-soft">{t('templates.mine.size', { categories: x.categories, channels: x.channels, roles: x.roles })}{(x.code || !x.live) && <Badge tone={x.code ? 'accent' : undefined}>{t(x.code ? 'templates.mine.linked' : 'templates.mine.private')}</Badge>}{x.live && <Badge tone="ok">{t('templates.public.live')}</Badge>}{x.review && <Badge tone={x.review === 'pending' ? 'warn' : 'danger'}>{t(`templates.public.${x.review}`)}</Badge>}</span>
                    </button>
                ))}
            </div>
            {item && <div className="space-y-4" data-manage>
                <div className="flex flex-wrap gap-2">
                    <Button size="sm" variant="secondary" icon={<Link2 />} aria-expanded={panel === 'link'} onClick={() => setPanel(panel === 'link' ? null : 'link')}>{t('templates.mine.share')}</Button>
                    <Button size="sm" variant="secondary" icon={<Globe />} aria-expanded={panel === 'public'} onClick={() => setPanel(panel === 'public' ? null : 'public')}>{t('templates.public.button')}</Button>
                    <Button size="sm" variant="secondary" icon={<Pencil />} aria-expanded={panel === 'edit'} onClick={() => setPanel(panel === 'edit' ? null : 'edit')}>{t('templates.mine.edit')}</Button>
                    <Button size="sm" variant="ghost" icon={<Trash2 />} aria-expanded={panel === 'delete'} onClick={() => setPanel(panel === 'delete' ? null : 'delete')}>{t('templates.mine.delete')}</Button>
                </div>
                {panel && <Manage key={`${item.id}-${panel}`} item={item} panel={panel} onChanged={load} onClose={() => setPanel(null)} onDeleted={() => { setPanel(null); onPick(null); }} />}
            </div>}
        </div>
    );
}

export function Failure({ code }: { code: string }) {
    const { t } = useTranslation('discordmanage');
    return <Alert tone="danger">{t(`templates.errors.${code}`, { defaultValue: t(`design.errors.${code}`, { defaultValue: t(`errors.${code}`, { defaultValue: t('templates.errors.unexpected') }) }) })}</Alert>;
}

function Manage({ item, panel, onChanged, onClose, onDeleted }: { item: MyTemplate; panel: Panel; onChanged: () => Promise<void>; onClose: () => void; onDeleted: () => void }) {
    const { t } = useTranslation('discordmanage');
    const [name, setName] = useState(item.name);
    const [description, setDescription] = useState(item.description ?? '');
    const [busy, setBusy] = useState(false);
    const [copied, setCopied] = useState(false);
    const [error, setError] = useState<string | null>(null);
    const url = `/discord/templates/${item.id}`;
    const run = async (call: () => Promise<unknown>, then?: () => void) => {
        setBusy(true); setError(null); setCopied(false);
        try { await call(); await onChanged(); then?.(); } catch (e) { setError(errorCode(e)); }
        setBusy(false);
    };
    const copy = async () => { try { await navigator.clipboard.writeText(templateLink(item.code!)); setCopied(true); } catch { /* sin permiso: el enlace se puede seleccionar a mano */ } };
    return (
        <div className="space-y-4 p-4 rounded-lg border border-ds-border">
            {error && <Failure code={error} />}
            {panel === 'link' && (item.code ? <>
                <Field label={t('templates.link.label')} hint={copied ? t('templates.link.copied') : t('templates.link.on')}><Input readOnly value={templateLink(item.code)} data-link onFocus={e => e.target.select()} /></Field>
                <div className="flex flex-wrap gap-2">
                    <Button size="sm" onClick={copy}>{t('templates.link.copy')}</Button>
                    <Button size="sm" variant="secondary" disabled={busy} onClick={() => run(() => api.post(`${url}/link`))}>{t('templates.link.change')}</Button>
                    <Button size="sm" variant="ghost" disabled={busy} onClick={() => run(() => api.delete(`${url}/link`))}>{t('templates.link.off')}</Button>
                </div>
                <p className="text-sm text-ds-soft">{t('templates.link.changeHint')}</p>
            </> : <>
                <p className="text-sm text-ds-soft">{t('templates.link.intro')}</p>
                <Button size="sm" icon={<Link2 />} loading={busy} disabled={busy} onClick={() => run(() => api.post(`${url}/link`))}>{t('templates.link.create')}</Button>
            </>)}
            {panel === 'public' && <>
                {item.review && <Alert tone={item.review === 'pending' ? 'info' : 'warn'}>{t(`templates.public.${item.review}Text`)}{item.live && ` ${t('templates.public.stillLive')}`}{item.note && <span className="block mt-1 break-words" data-note>{t('templates.public.note', { note: item.note })}</span>}</Alert>}
                {!item.review && item.live && <p className="text-sm text-ds-text">{t('templates.public.liveText')}</p>}
                {item.review !== 'pending' && !item.live && <p className="text-sm text-ds-soft">{t('templates.public.intro')}</p>}
                <div className="flex flex-wrap gap-2">
                    {item.review !== 'pending' && (!item.live || !!item.review) && <Button size="sm" icon={<Globe />} loading={busy} disabled={busy} onClick={() => run(() => api.post(`${url}/public`))}>{t(item.review ? 'templates.public.again' : 'templates.public.send')}</Button>}
                    {(item.live || item.review === 'pending') && <Button size="sm" variant="secondary" disabled={busy} onClick={() => run(() => api.delete(`${url}/public`))}>{t(item.live ? 'templates.public.withdraw' : 'templates.public.cancel')}</Button>}
                </div>
            </>}
            {panel === 'edit' && <>
                <Field label={t('design.name')}><Input value={name} maxLength={TEMPLATE_NAME} onChange={e => setName(e.target.value)} /></Field>
                <Field label={t('templates.save.description')} hint={`${description.length} / ${TEMPLATE_DESCRIPTION}`}><Textarea rows={2} value={description} maxLength={TEMPLATE_DESCRIPTION} onChange={e => setDescription(e.target.value)} /></Field>
                <p className="text-sm text-ds-soft">{t('templates.mine.editHint')}{(item.live || item.review === 'pending') && ` ${t('templates.public.editHint')}`}</p>
                <Button size="sm" loading={busy} disabled={busy || !name.trim()} onClick={() => run(() => api.put(url, { name, description }), onClose)}>{t('templates.save.button')}</Button>
            </>}
            {panel === 'delete' && <>
                <p className="text-sm text-ds-text">{t('templates.mine.deleteText')}</p>
                <Button size="sm" variant="danger" loading={busy} disabled={busy} onClick={() => run(() => api.delete(url), onDeleted)}>{t('templates.mine.deleteYes')}</Button>
            </>}
        </div>
    );
}
