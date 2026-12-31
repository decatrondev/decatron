import { useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ArrowDown, ArrowUp, ImageUp, Plus, Trash2 } from 'lucide-react';
import api from '../../../../services/api';
import { Card, Field, inputClass } from '../../../../components/overlay-editor/ui';
import { run, type SeriesEdit } from '../hooks';
import type { SeriesSponsor } from '../types';
import { Notice, muted } from './ui';

/** Patrocinadores de la serie, en el orden en que salen al final de la ficha. Se guardan con el botón «Guardar». */
export default function SponsorsCard({ edit, max, onError }: { edit: SeriesEdit; max: number; onError: (code: string) => void }) {
    const { t } = useTranslation('series');
    const s = edit.draft!;
    const file = useRef<HTMLInputElement>(null);
    const target = useRef(0);
    const [busy, setBusy] = useState<number | null>(null);
    const latest = useRef(s.sponsors);
    latest.current = s.sponsors;

    const change = (next: SeriesSponsor[]) => edit.set({ sponsors: next });
    const patch = (i: number, p: Partial<SeriesSponsor>) => change(latest.current.map((x, j) => (j === i ? { ...x, ...p } : x)));
    const shift = (i: number, by: number) => {
        const next = [...latest.current], j = i + by;
        if (j < 0 || j >= next.length) return;
        [next[i], next[j]] = [next[j], next[i]];
        change(next);
    };
    const upload = async (f: File) => {
        const i = target.current, form = new FormData();
        form.append('file', f);
        setBusy(i);
        const code = await run(async () => {
            const { data } = await api.post(`/series/${s.id}/sponsors/images`, form, { headers: { 'Content-Type': 'multipart/form-data' } });
            patch(i, { logo: data.imageUrl });
        });
        setBusy(null);
        if (code) onError(code);
    };
    const full = s.sponsors.length >= max;

    return (
        <Card title={t('sponsors.title')} description={t('sponsors.desc')}>
            <input ref={file} type="file" accept="image/png,image/jpeg,image/webp" className="hidden" onChange={e => { const f = e.target.files?.[0]; e.target.value = ''; if (f) upload(f); }} />
            <div className="space-y-4">
                {s.sponsors.length === 0 && <p className={muted}>{t('sponsors.none')}</p>}
                <ul className="divide-y divide-ds-border">
                    {s.sponsors.map((x, i) => (
                        // La posición es su identidad: no tienen otra
                        <li key={i} className="py-4 first:pt-0 flex flex-col lg:flex-row lg:items-end gap-4" data-testid="sponsor">
                            <button type="button" disabled={busy !== null} onClick={() => { target.current = i; file.current?.click(); }} aria-label={t('sponsors.logoOf', { name: x.name || i + 1 })} title={t('sponsors.logo')}
                                className="w-20 h-20 3xl:w-24 3xl:h-24 rounded-lg border border-ds-border bg-ds-bg overflow-hidden flex items-center justify-center shrink-0 hover:border-ds-accent">
                                {busy === i ? <span className="text-xs text-ds-soft">…</span> : x.logo ? <img src={x.logo} alt="" className="w-full h-full object-contain" /> : <ImageUp className="w-6 h-6 text-ds-faint" />}
                            </button>
                            <div className="flex-1 min-w-0 grid grid-cols-1 sm:grid-cols-2 gap-4">
                                <Field label={t('sponsors.name')}><input className={inputClass} maxLength={60} value={x.name} aria-label={t('sponsors.name')} onChange={e => patch(i, { name: e.target.value })} /></Field>
                                <Field label={t('sponsors.url')}><input className={inputClass} maxLength={200} value={x.url} aria-label={t('sponsors.url')} placeholder={t('identity.webSample')} spellCheck={false} autoCapitalize="none" autoComplete="off" onChange={e => patch(i, { url: e.target.value })} /></Field>
                            </div>
                            <div className="flex gap-2 shrink-0">
                                <button type="button" className="ds-btn ds-btn--secondary ds-icon-btn" disabled={i === 0} aria-label={t('sponsors.up')} title={t('sponsors.up')} onClick={() => shift(i, -1)}><ArrowUp className="w-4 h-4" /></button>
                                <button type="button" className="ds-btn ds-btn--secondary ds-icon-btn" disabled={i === s.sponsors.length - 1} aria-label={t('sponsors.down')} title={t('sponsors.down')} onClick={() => shift(i, 1)}><ArrowDown className="w-4 h-4" /></button>
                                <button type="button" className="ds-btn ds-btn--ghost ds-icon-btn" disabled={busy !== null} aria-label={t('sponsors.remove')} title={t('sponsors.remove')} onClick={() => change(s.sponsors.filter((_, j) => j !== i))}><Trash2 className="w-4 h-4" /></button>
                            </div>
                        </li>
                    ))}
                </ul>
                <div className="flex flex-wrap items-center gap-3">
                    <button type="button" className="ds-btn ds-btn--secondary" disabled={full} onClick={() => change([...s.sponsors, { name: '', url: '', logo: null }])}><Plus className="w-4 h-4" />{t('sponsors.add')}</button>
                    <span className={muted}>{t('sponsors.usage', { n: s.sponsors.length, max })}</span>
                </div>
                {full && <Notice tone="info"><p>{t('sponsors.full')}</p></Notice>}
            </div>
        </Card>
    );
}
