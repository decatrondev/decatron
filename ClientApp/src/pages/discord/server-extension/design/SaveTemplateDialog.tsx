import { useCallback, useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Alert, Button, Checkbox, Field, Input, Segmented, Select, Spinner, Textarea } from '../../../../components/ds';
import api from '../../../../services/api';
import { KIND } from '../ChannelsTab';
import Dialog from '../Dialog';
import { RoleDot } from '../RolesTab';
import { errorCode } from '../types';
import { has, LOOSE, type DCategory, type DChannel, type Design } from './model';
import { Failure } from './MyTemplates';
import { TEMPLATE_DESCRIPTION, TEMPLATE_NAME, useMyTemplates } from './useTemplates';

/** Lo que puede entrar: ni lo marcado para borrar, ni roles de integraciones, ni @everyone. */
const roles = (d: Design) => d.roles.slice(0, -1).filter(r => !r.managed && !r.delete);
const channels = (c: DCategory): DChannel[] => c.channels.filter(x => !x.delete && (KIND[x.type] || x.type === 16));
const groups = (d: Design) => d.categories.filter(c => !c.delete && (c.key !== LOOSE || channels(c).length > 0));
const everything = (d: Design) => new Set([...roles(d).map(r => r.key), ...groups(d).flatMap(c => [...(c.key === LOOSE ? [] : [c.key]), ...channels(c).map(x => x.key)])]);

/** Guardar como plantilla lo que se elija del borrador o del servidor. draft: null si no hay borrador. */
export default function SaveTemplateDialog({ guildId, draft, settle, onClose }: { guildId: string; draft: Design | null; settle: () => Promise<number | null>; onClose: () => void }) {
    const { t } = useTranslation('discordmanage');
    const { items, limit, error: listError, load } = useMyTemplates();
    const [source, setSource] = useState(draft ? 'draft' : 'server');
    const [server, setServer] = useState<Design | null>(null);
    const [picked, setPicked] = useState<Set<string>>(() => draft ? everything(draft) : new Set());
    const [name, setName] = useState('');
    const [description, setDescription] = useState('');
    const [replace, setReplace] = useState('');
    const [busy, setBusy] = useState(false);
    const [error, setError] = useState<string | null>(null);
    const [done, setDone] = useState(false);

    const read = useCallback(async () => {
        setServer(null); setError(null);
        try { const { data } = await api.get(`/discord/server/${guildId}/templates/source`); setServer(data.design); setPicked(everything(data.design)); } catch (e) { setError(errorCode(e)); }
    }, [guildId]);
    useEffect(() => { load(); }, [load]);
    useEffect(() => { if (source === 'server') read(); }, [source, read]);

    const d = source === 'draft' ? draft : server;
    const missing = useMemo(() => {
        if (!d) return [];
        const used = new Set(groups(d).filter(c => c.key === LOOSE || picked.has(c.key)).flatMap(c => [...c.overwrites, ...channels(c).filter(x => picked.has(x.key)).flatMap(x => x.overwrites)]).map(o => o.target));
        return d.roles.slice(0, -1).filter(r => used.has(r.key) && !picked.has(r.key)).map(r => r.name);
    }, [d, picked]);
    const toggle = (keys: string[], on: boolean) => setPicked(p => { const next = new Set(p); keys.forEach(k => on ? next.add(k) : next.delete(k)); return next; });
    const full = !!items && items.length >= limit;

    const save = async () => {
        setBusy(true); setError(null);
        try {
            const revision = source === 'draft' ? await settle() : undefined;
            if (revision === null) setError('not_saved');
            else { await api.post(`/discord/server/${guildId}/templates`, { name, description, revision, keys: [...picked], replace: replace ? Number(replace) : undefined }); setDone(true); }
        } catch (e) { setError(errorCode(e)); }
        setBusy(false);
    };

    if (done) return <Dialog title={t('templates.save.title')} onClose={onClose} actions={<Button onClick={onClose}>{t('actions.close')}</Button>}><Alert tone="ok">{t('templates.save.done')}</Alert></Dialog>;
    return (
        <Dialog wide title={t('templates.save.title')} onClose={() => { if (!busy) onClose(); }} actions={<>
            <Button variant="secondary" disabled={busy} onClick={onClose}>{t('design.cancel')}</Button>
            <Button loading={busy} disabled={busy || !d || !items || !name.trim() || picked.size === 0 || (full && !replace)} onClick={save}>{t('templates.save.button')}</Button>
        </>}>
            <div className="space-y-5">
                <p className="text-ds-soft">{t('templates.save.intro')}</p>
                {draft && <div className="overflow-x-auto"><Segmented value={source} onChange={x => { setSource(x); setError(null); if (x === 'draft') setPicked(everything(draft)); }} items={['draft', 'server'].map(x => ({ id: x, label: t(`templates.save.${x}`) }))} /></div>}
                {full && <Alert tone="warn">{t('templates.save.full', { max: limit })}</Alert>}
                {items && items.length > 0 && <Field label={t('templates.save.as')} hint={replace ? t('templates.save.replaceHint') : undefined}>
                    <Select value={replace} onChange={e => { const x = items.find(i => String(i.id) === e.target.value); setReplace(e.target.value); if (x) { setName(x.name); setDescription(x.description ?? ''); } }}>
                        <option value="">{t('templates.save.new')}</option>
                        {items.map(x => <option key={x.id} value={x.id}>{t('templates.save.replace', { name: x.name })}</option>)}
                    </Select>
                </Field>}
                <Field label={t('design.name')}><Input value={name} maxLength={TEMPLATE_NAME} data-name onChange={e => setName(e.target.value)} /></Field>
                <Field label={t('templates.save.description')} hint={`${description.length} / ${TEMPLATE_DESCRIPTION}`}><Textarea rows={2} value={description} maxLength={TEMPLATE_DESCRIPTION} onChange={e => setDescription(e.target.value)} /></Field>

                {!d && !error && <div className="flex justify-center py-6"><Spinner /></div>}
                {!d && error && <Button variant="secondary" onClick={read}>{t('retry')}</Button>}
                {d && <>
                    <div className="flex flex-wrap items-center gap-2 pt-4 border-t border-ds-border">
                        <h4 className="font-semibold text-ds-text mr-auto">{t('templates.save.what')}</h4>
                        <Button size="sm" variant="ghost" onClick={() => setPicked(everything(d))}>{t('templates.save.all')}</Button>
                        <Button size="sm" variant="ghost" onClick={() => setPicked(new Set())}>{t('templates.save.none')}</Button>
                    </div>
                    <div className="grid grid-cols-1 sm:grid-cols-2 gap-5 items-start text-sm" data-pick>
                        <div className="space-y-4 min-w-0">
                            <h5 className="font-semibold text-ds-text">{t('design.kind.channel')}</h5>
                            {groups(d).map(c => {
                                const own = channels(c), loose = c.key === LOOSE;
                                return <div key={c.key} className="space-y-2">
                                    {loose ? <p className="font-semibold text-ds-soft">{t('channels.loose')}</p>
                                        : <Checkbox checked={picked.has(c.key)} onChange={e => toggle([c.key, ...own.map(x => x.key)], e.target.checked)} label={<span className="font-semibold break-all">{c.name}</span>} />}
                                    <ul className="space-y-2 pl-5">{own.map(x => {
                                        const [Icon, kind] = KIND[x.type] ?? KIND[15];
                                        return <li key={x.key}><Checkbox checked={picked.has(x.key)} onChange={e => toggle(e.target.checked && !loose ? [x.key, c.key] : [x.key], e.target.checked)}
                                            label={<span className="flex items-center gap-2 min-w-0"><Icon className="w-4 h-4 shrink-0 text-ds-soft" aria-label={t(`channels.kind.${kind}`)} /><span className="break-all">{x.name}</span></span>} /></li>;
                                    })}</ul>
                                </div>;
                            })}
                        </div>
                        <div className="space-y-2 min-w-0">
                            <h5 className="font-semibold text-ds-text mb-4">{t('design.kind.role')}</h5>
                            {roles(d).length === 0 && <p className="text-ds-soft">{t('templates.save.noRoles')}</p>}
                            <ul className="space-y-2">{roles(d).map(r => <li key={r.key}><Checkbox checked={picked.has(r.key)} onChange={e => toggle([r.key], e.target.checked)}
                                label={<span className="flex items-center gap-2 min-w-0"><RoleDot color={r.color} /><span className="break-all">{r.name}</span></span>} /></li>)}</ul>
                        </div>
                    </div>
                    {missing.length > 0 && <Alert tone="info">{t('templates.save.missing', { roles: missing.join(', ') })}</Alert>}
                    {!has(d.roles[d.roles.length - 1].permissions, 'VIEW_CHANNEL') && <Alert tone="warn">{t('templates.save.hidden')}</Alert>}
                </>}
                <p className="text-sm text-ds-soft">{t('templates.save.never')}</p>
                {(error || listError) && <Failure code={(error ?? listError)!} />}
            </div>
        </Dialog>
    );
}
