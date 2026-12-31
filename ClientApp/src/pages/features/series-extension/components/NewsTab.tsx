import { useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ImageUp, Pencil, Pin, Send } from 'lucide-react';
import api from '../../../../services/api';
import { Card, Field, Toggle, inputClass } from '../../../../components/overlay-editor/ui';
import { run, type SeriesEdit } from '../hooks';
import type { SeriesNews } from '../types';
import { ConfirmButton, Notice, area, muted, useDates } from './ui';

const EMPTY = { id: null as number | null, title: '', body: '', pinned: false, imageUrl: null as string | null, file: null as File | null };

/** Noticias de la serie: se publican al momento, sin el botón «Guardar». */
export default function NewsTab({ edit, max, onDone }: { edit: SeriesEdit; max: number; onDone: (code: string | null, ok?: string) => void }) {
    const { t } = useTranslation('series');
    const date = useDates();
    const id = edit.draft!.id;
    const [form, setForm] = useState(EMPTY);
    const [preview, setPreview] = useState<string | null>(null);
    const [busy, setBusy] = useState(false);
    const file = useRef<HTMLInputElement>(null);
    const top = useRef<HTMLDivElement>(null);

    useEffect(() => {
        if (!form.file) { setPreview(null); return; }
        const url = URL.createObjectURL(form.file);
        setPreview(url);
        return () => URL.revokeObjectURL(url);
    }, [form.file]);

    const act = async (work: () => Promise<{ data: { news: SeriesNews[] } }>, ok: string) => {
        setBusy(true);
        const code = await run(async () => { edit.setNews((await work()).data.news); });
        setBusy(false);
        onDone(code, ok);
        return !code;
    };
    const send = async () => {
        const data = new FormData(), before = edit.news.find(n => n.id === form.id);
        data.append('title', form.title);
        data.append('body', form.body);
        data.append('pinned', String(form.pinned));
        if (form.file) data.append('file', form.file);
        else if (before?.imageUrl && !form.imageUrl) data.append('removeImage', 'true');
        const headers = { 'Content-Type': 'multipart/form-data' };
        const ok = await act(() => (form.id == null ? api.post(`/series/${id}/news`, data, { headers }) : api.put(`/series/${id}/news/${form.id}`, data, { headers })), form.id == null ? 'news.published' : 'news.saved');
        if (ok) setForm(EMPTY);
    };
    const open = (n: SeriesNews) => { setForm({ id: n.id, title: n.title, body: n.body, pinned: n.pinned, imageUrl: n.imageUrl, file: null }); top.current?.scrollIntoView({ block: 'start' }); };
    const image = preview ?? form.imageUrl, full = form.id == null && edit.news.length >= max;

    return (
        <div className="space-y-6" ref={top}>
            <Card title={t(form.id == null ? 'news.newTitle' : 'news.editTitle')} description={t('news.desc')}>
                <div className="space-y-4">
                    {full && <Notice tone="warn"><p>{t('errors.news_limit')}</p></Notice>}
                    <Field label={t('news.title')}><input className={inputClass} maxLength={80} value={form.title} aria-label={t('news.title')} placeholder={t('news.titlePlaceholder')} onChange={e => setForm({ ...form, title: e.target.value })} /></Field>
                    <Field label={t('news.body')} hint={t('news.bodyHint')}><textarea className={area} rows={5} maxLength={1500} value={form.body} aria-label={t('news.body')} onChange={e => setForm({ ...form, body: e.target.value })} /></Field>
                    <div className="flex flex-col sm:flex-row gap-4 items-start">
                        {image && <img src={image} alt="" className="w-full sm:w-64 3xl:w-80 aspect-video object-cover rounded-lg border border-ds-border" />}
                        <div className="space-y-2">
                            <input ref={file} type="file" accept="image/png,image/jpeg,image/webp" className="hidden" onChange={e => { const f = e.target.files?.[0]; e.target.value = ''; if (f) setForm({ ...form, file: f }); }} />
                            <div className="flex flex-wrap gap-2">
                                <button type="button" className="ds-btn ds-btn--secondary" disabled={busy} onClick={() => file.current?.click()}><ImageUp className="w-4 h-4" />{t(image ? 'look.changeImage' : 'news.addImage')}</button>
                                {image && <button type="button" className="ds-btn ds-btn--ghost" disabled={busy} onClick={() => setForm({ ...form, file: null, imageUrl: null })}>{t('general.removeImage')}</button>}
                            </div>
                            <p className="text-xs 3xl:text-sm text-ds-soft">{t('news.imageHint')}</p>
                        </div>
                    </div>
                    <Toggle checked={form.pinned} onChange={v => setForm({ ...form, pinned: v })} label={t('news.pin')} hint={t('news.pinHint')} />
                    <div className="flex flex-wrap gap-2">
                        <button type="button" className="ds-btn ds-btn--primary" disabled={busy || full || form.title.trim().length < 3} onClick={send}><Send className="w-4 h-4" />{t(busy ? 'news.sending' : form.id == null ? 'news.publish' : 'news.save')}</button>
                        {form.id != null && <button type="button" className="ds-btn ds-btn--ghost" disabled={busy} onClick={() => setForm(EMPTY)}>{t('news.cancel')}</button>}
                    </div>
                </div>
            </Card>
            <Card title={t('news.listTitle')} description={t('news.usage', { n: edit.news.length, max })}>
                {edit.news.length === 0 ? <p className={muted}>{t('news.none')}</p> : (
                    <ul className="divide-y divide-ds-border">
                        {edit.news.map(n => (
                            <li key={n.id} className="py-4 first:pt-0 last:pb-0 flex flex-col sm:flex-row gap-4" data-testid="news">
                                {n.imageUrl && <img src={n.imageUrl} alt="" className="w-full sm:w-40 3xl:w-52 aspect-video object-cover rounded-lg border border-ds-border shrink-0" />}
                                <div className="flex-1 min-w-0">
                                    <p className="font-bold text-ds-text text-sm 3xl:text-base break-words">{n.title}</p>
                                    <p className="text-xs 3xl:text-sm text-ds-soft flex flex-wrap items-center gap-2">{date(n.createdAt)}{n.pinned && <span className="inline-flex items-center gap-1 font-bold text-ds-accent"><Pin className="w-3 h-3" />{t('news.pinned')}</span>}</p>
                                    {n.body && <p className="mt-2 text-sm 3xl:text-base text-ds-soft whitespace-pre-line break-words line-clamp-3">{n.body}</p>}
                                </div>
                                <div className="flex gap-2 shrink-0 items-start">
                                    <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={busy} onClick={() => open(n)}><Pencil className="w-4 h-4" />{t('news.edit')}</button>
                                    <ConfirmButton disabled={busy} label={t('news.delete')} confirm={t('news.deleteConfirm')} onConfirm={async () => { if (await act(() => api.delete(`/series/${id}/news/${n.id}`), 'news.deleted') && form.id === n.id) setForm(EMPTY); }} />
                                </div>
                            </li>
                        ))}
                    </ul>
                )}
            </Card>
        </div>
    );
}
