import { useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ImageUp, Play } from 'lucide-react';
import api from '../../../../services/api';
import { Card, Field, inputClass, labelClass } from '../../../../components/overlay-editor/ui';
import { accentColors } from '../accent';
import { run, type SeriesEdit } from '../hooks';
import { LINK_KINDS, type LinkKind } from '../types';
import { Grid2, muted } from './ui';

const SUGGESTED = '#22c55e';
/** Logo, color, fondo del Inicio y redes: la identidad de la serie en el launcher. Las imágenes se guardan al subirlas. */
export default function IdentityCards({ edit, onError }: { edit: SeriesEdit; onError: (code: string) => void }) {
    const { t } = useTranslation('series');
    const s = edit.draft!;
    const file = useRef<HTMLInputElement>(null);
    const target = useRef<'logo' | 'background'>('logo');
    const [busy, setBusy] = useState<'logo' | 'background' | null>(null);

    const send = async (kind: 'logo' | 'background', work: () => Promise<{ data?: { imageUrl?: string } }>) => {
        setBusy(kind);
        const code = await run(async () => {
            const { data } = await work();
            edit.setSavedPart(kind === 'logo' ? { logoUrl: data?.imageUrl ?? null } : { backgroundUrl: data?.imageUrl ?? null });
        });
        setBusy(null);
        if (code) onError(code);
    };
    const upload = (f: File) => {
        const kind = target.current, form = new FormData();
        form.append('file', f);
        return send(kind, () => api.post(`/series/${s.id}/${kind}`, form, { headers: { 'Content-Type': 'multipart/form-data' } }));
    };
    const buttons = (kind: 'logo' | 'background', url: string | null) => (
        <div className="flex flex-wrap gap-2">
            <button type="button" className="ds-btn ds-btn--secondary" disabled={busy !== null} onClick={() => { target.current = kind; file.current?.click(); }}>
                <ImageUp className="w-4 h-4" />{busy === kind ? t('general.uploading') : t(`identity.${kind}Upload`)}
            </button>
            {url && <button type="button" className="ds-btn ds-btn--ghost" disabled={busy !== null} onClick={() => send(kind, () => api.delete(`/series/${s.id}/${kind}`))}>{t(`identity.${kind}Remove`)}</button>}
        </div>
    );
    const setLink = (kind: LinkKind, url: string) => {
        const next = LINK_KINDS.map(k => ({ kind: k, url: k === kind ? url : s.links.find(l => l.kind === k)?.url ?? '' }));
        edit.set({ links: next.filter(l => l.url !== '') });
    };
    const home = s.backgroundUrl ?? s.imageUrl;

    return (
        <>
            <input ref={file} type="file" accept="image/png,image/jpeg,image/webp" className="hidden" onChange={e => { const f = e.target.files?.[0]; e.target.value = ''; if (f) upload(f); }} />
            <div className="grid grid-cols-1 xl:grid-cols-2 gap-6">
                <Card title={t('identity.logoTitle')} description={t('identity.logoDesc')}>
                    <div className="flex flex-col sm:flex-row gap-4 items-start">
                        <div className="w-28 h-28 3xl:w-36 3xl:h-36 rounded-lg border border-ds-border bg-ds-bg overflow-hidden flex items-center justify-center shrink-0">
                            {s.logoUrl ? <img src={s.logoUrl} alt="" className="w-full h-full object-contain" /> : <span className="text-3xl font-black text-ds-faint">{(s.name.trim()[0] ?? '?').toUpperCase()}</span>}
                        </div>
                        {buttons('logo', s.logoUrl)}
                    </div>
                </Card>
                <Card title={t('identity.accentTitle')} description={t('identity.accentDesc')}>
                    <div className="space-y-4">
                        <div className="flex flex-wrap items-end gap-3">
                            <label className="block w-40">
                                <span className={labelClass}>{t('look.color')}</span>
                                <input type="color" className="w-full h-10 3xl:h-12 p-1 border border-ds-border rounded-lg bg-ds-surface cursor-pointer" value={s.accent || SUGGESTED} onChange={e => edit.set({ accent: e.target.value })} />
                            </label>
                            {s.accent && <button type="button" className="ds-btn ds-btn--ghost" onClick={() => edit.set({ accent: '' })}>{t('identity.accentRemove')}</button>}
                        </div>
                        {s.accent ? (
                            <div className="grid grid-cols-1 sm:grid-cols-2 gap-3" data-testid="accent-preview">
                                {(['dark', 'light'] as const).map(theme => {
                                    const c = accentColors(s.accent, theme), dark = theme === 'dark';
                                    return (
                                        <div key={theme} className="rounded-lg border border-ds-border p-4 space-y-3" style={{ background: dark ? '#17191c' : '#ffffff' }}>
                                            <p className="text-xs 3xl:text-sm" style={{ color: dark ? '#a3a6ab' : '#565a60' }}>{t(`identity.theme_${theme}`)}</p>
                                            <span className="inline-flex items-center gap-2 rounded-lg px-4 py-2 font-bold text-sm 3xl:text-base" style={{ background: c.accent, color: c.on }}><Play className="w-4 h-4" />{t('identity.play')}</span>
                                            <p className="text-sm 3xl:text-base font-bold break-words" style={{ color: c.text }}>{s.name}</p>
                                        </div>
                                    );
                                })}
                            </div>
                        ) : <p className={muted}>{t('identity.accentNone')}</p>}
                    </div>
                </Card>
            </div>
            <Card title={t('identity.backgroundTitle')} description={t('identity.backgroundDesc')}>
                <div className="flex flex-col sm:flex-row gap-4 items-start">
                    <div className="w-full sm:w-72 3xl:w-96 aspect-video rounded-lg border border-ds-border bg-ds-bg overflow-hidden flex items-center justify-center shrink-0">
                        {home ? <img src={home} alt="" className="w-full h-full object-cover" /> : <ImageUp className="w-10 h-10 text-ds-faint" />}
                    </div>
                    <div className="space-y-3 min-w-0">
                        {!s.backgroundUrl && <p className={muted}>{t(s.imageUrl ? 'identity.backgroundCover' : 'identity.backgroundNone')}</p>}
                        {buttons('background', s.backgroundUrl)}
                    </div>
                </div>
            </Card>
            <Card title={t('identity.linksTitle')} description={t('identity.linksDesc')}>
                <Grid2>
                    {LINK_KINDS.map(k => (
                        <Field key={k} label={t(`identity.link_${k}`)}>
                            <input className={inputClass} value={s.links.find(l => l.kind === k)?.url ?? ''} maxLength={200} placeholder={k === 'discord' ? 'discord.gg/…' : k === 'web' ? t('identity.webSample') : `@${t('messages.sampleChannel')}`} spellCheck={false} autoCapitalize="none" autoComplete="off" onChange={e => setLink(k, e.target.value)} />
                        </Field>
                    ))}
                </Grid2>
            </Card>
        </>
    );
}
