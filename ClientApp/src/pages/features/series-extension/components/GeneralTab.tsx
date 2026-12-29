import { useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Blocks, ImageUp } from 'lucide-react';
import api from '../../../../services/api';
import { Card, Field, NumberInput, Select, inputClass } from '../../../../components/overlay-editor/ui';
import { run, type SeriesEdit } from '../hooks';
import { DateField, Grid2, area } from './ui';

export default function GeneralTab({ edit, maxPlayers, onError }: { edit: SeriesEdit; maxPlayers: number; onError: (code: string) => void }) {
    const { t } = useTranslation('series');
    const s = edit.draft!;
    const file = useRef<HTMLInputElement>(null);
    const [busy, setBusy] = useState(false);

    const image = async (work: () => Promise<{ data?: { imageUrl?: string } }>) => {
        setBusy(true);
        const code = await run(async () => { const { data } = await work(); edit.setSavedPart({ imageUrl: data?.imageUrl ?? null }); });
        setBusy(false);
        if (code) onError(code);
    };
    const upload = (f: File) => {
        const form = new FormData();
        form.append('file', f);
        return image(() => api.post(`/series/${s.id}/image`, form, { headers: { 'Content-Type': 'multipart/form-data' } }));
    };

    return (
        <div className="space-y-6">
            <Card title={t('general.title')}>
                <div className="space-y-4">
                    <Field label={t('general.name')}><input className={inputClass} value={s.name} maxLength={60} onChange={e => edit.set({ name: e.target.value })} /></Field>
                    <Field label={t('general.description')} hint={t('general.descriptionHint')}>
                        <textarea className={area} rows={4} maxLength={600} value={s.description} onChange={e => edit.set({ description: e.target.value })} />
                    </Field>
                    <Grid2>
                        <Field label={t('general.maxPlayers')} hint={t('general.maxPlayersHint', { max: maxPlayers })}>
                            <NumberInput value={s.maxPlayers} min={1} max={maxPlayers} onChange={v => edit.set({ maxPlayers: Math.max(1, Math.min(maxPlayers, Math.round(v))) })} />
                        </Field>
                        <Field label={t('general.visibility')} hint={t(`general.visibilityHint_${s.visibility}`)}>
                            <Select value={s.visibility} onChange={v => edit.set({ visibility: v })} options={[{ value: 'link', label: t('general.link') }, { value: 'public', label: t('general.public') }]} />
                        </Field>
                        <DateField label={t('general.startsAt')} hint={t('general.datesHint')} value={s.startsAt} onChange={v => edit.set({ startsAt: v })} />
                        <DateField label={t('general.endsAt')} hint={t('general.endsHint')} value={s.endsAt} onChange={v => edit.set({ endsAt: v })} />
                    </Grid2>
                </div>
            </Card>
            <Card title={t('general.imageTitle')} description={t('general.imageDesc')}>
                <div className="flex flex-col sm:flex-row gap-4 items-start">
                    <div className="w-full sm:w-72 3xl:w-96 aspect-video rounded-lg border border-ds-border bg-ds-bg overflow-hidden flex items-center justify-center shrink-0">
                        {s.imageUrl ? <img src={s.imageUrl} alt="" className="w-full h-full object-cover" /> : <Blocks className="w-10 h-10 text-ds-faint" />}
                    </div>
                    <div className="flex flex-wrap gap-2">
                        <input ref={file} type="file" accept="image/png,image/jpeg,image/webp" className="hidden" onChange={e => { const f = e.target.files?.[0]; e.target.value = ''; if (f) upload(f); }} />
                        <button type="button" className="ds-btn ds-btn--secondary" disabled={busy} onClick={() => file.current?.click()}><ImageUp className="w-4 h-4" />{busy ? t('general.uploading') : t('general.upload')}</button>
                        {s.imageUrl && <button type="button" className="ds-btn ds-btn--ghost" disabled={busy} onClick={() => image(() => api.delete(`/series/${s.id}/image`))}>{t('general.removeImage')}</button>}
                    </div>
                </div>
            </Card>
            <Card title={t('general.rulesTitle')} description={t('general.rulesDesc')}>
                <div className="space-y-4">
                    <Field label={t('general.rules')}><textarea className={area} rows={7} maxLength={3000} value={s.rules} placeholder={t('general.rulesPlaceholder')} onChange={e => edit.set({ rules: e.target.value })} /></Field>
                    <Field label={t('general.question')} hint={t('general.questionHint')}><input className={inputClass} maxLength={200} value={s.question} placeholder={t('general.questionPlaceholder')} onChange={e => edit.set({ question: e.target.value })} /></Field>
                </div>
            </Card>
        </div>
    );
}
