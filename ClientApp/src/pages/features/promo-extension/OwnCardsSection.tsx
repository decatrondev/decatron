import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Pencil, Plus, Trash2 } from 'lucide-react';
import api from '../../../services/api';
import { Card, Field, Select, Slider, Toggle, inputClass } from '../../../components/overlay-editor/ui';
import { PromoZoom } from '../../../components/promo-overlay/PromoPreview';
import { PROMO_ICONS } from '../../../components/promo/icons';
import type { PromoContent } from '../../../components/promo-overlay/types';
import { ShowNowButton } from './ShowNowButton';
import { useMediaResolve } from './mediaResolve';
import { applyCustomVars, designWithVars, hasPieceImage, ownTemplateFor, templateLabel, type Limits, type MediaImages, type OwnCard, type OwnTemplate, type Template, type Zone } from './types';

const blank = (zone: string, limits: Limits): OwnCard => ({
    id: 0, title: '', body: '', icon: null, linkUrl: null, showQr: false, zone, templateId: null, ownTemplateId: null,
    durationSeconds: Math.min(Math.max(8, limits.minDurationSeconds), limits.maxDurationSeconds), intervalMinutes: Math.max(10, limits.ownMinIntervalMinutes), isEnabled: true, hiddenByAdmin: false, imageUrl: null,
});

/**
 * Tarjetas propias del streamer (solo texto): salen únicamente en su canal, después de una pieza del bot. Se guardan al instante, cada
 * una por su cuenta (no con el botón Guardar de las demás pestañas).
 */
export function OwnCardsSection({ cards, max, templates, ownTemplates, media, zones, limits, lang, channel, onChanged, customVars, commandsText }: {
    cards: OwnCard[]; max: number; templates: Template[]; ownTemplates: OwnTemplate[]; media: MediaImages; zones: Zone[]; limits: Limits; lang: string; channel: string; onChanged: () => Promise<void>;
    customVars: Record<string, string>; commandsText: string;
}) {
    const { t } = useTranslation('promo');
    const resolve = useMediaResolve(media);
    const [draft, setDraft] = useState<OwnCard | null>(null);
    const [busy, setBusy] = useState(false);
    const [error, setError] = useState<string | null>(null);
    const set = (patch: Partial<OwnCard>) => setDraft(d => (d ? { ...d, ...patch } : d));

    const errorText = (e: unknown) => {
        const code = (e as { response?: { data?: { errors?: string[] } } })?.response?.data?.errors?.[0];
        return code ? t(`panel.cards.errors.${code}`, { defaultValue: t('panel.cards.errors.unknown') }) : t('panel.cards.errors.unknown');
    };
    const imageErrorText = (e: unknown) => {
        const code = (e as { response?: { data?: { errors?: string[] } } })?.response?.data?.errors?.[0];
        return code ? t(`panel.cards.image.errors.${code}`, { defaultValue: t('panel.cards.errors.unknown') }) : t('panel.cards.errors.unknown');
    };
    const save = async (c: OwnCard) => {
        setBusy(true); setError(null);
        try {
            await api.put(`/promo-panel/card/${c.id}`, { title: c.title, body: c.body, icon: c.icon, linkUrl: c.linkUrl, showQr: c.showQr, zone: c.zone, templateId: c.templateId, ownTemplateId: c.ownTemplateId, durationSeconds: c.durationSeconds, intervalMinutes: c.intervalMinutes, isEnabled: c.isEnabled });
            await onChanged(); setDraft(null);
        } catch (e) { setError(errorText(e)); }
        setBusy(false);
    };
    const upload = async (c: OwnCard, file: File) => {
        setBusy(true); setError(null);
        try {
            const body = new FormData(); body.append('file', file);
            const r = await api.post(`/promo-panel/card/${c.id}/image`, body);
            await onChanged(); setDraft(d => (d && d.id === c.id ? { ...d, imageUrl: r.data.imageUrl } : d));
        } catch (e) { setError(imageErrorText(e)); }
        setBusy(false);
    };
    const removeImage = async (c: OwnCard) => {
        setBusy(true); setError(null);
        try { await api.delete(`/promo-panel/card/${c.id}/image`); await onChanged(); setDraft(d => (d && d.id === c.id ? { ...d, imageUrl: null } : d)); } catch (e) { setError(errorText(e)); }
        setBusy(false);
    };
    const remove = async (c: OwnCard) => {
        if (!window.confirm(t('panel.cards.confirmDelete'))) return;
        setBusy(true); setError(null);
        try { await api.delete(`/promo-panel/card/${c.id}`); await onChanged(); } catch (e) { setError(errorText(e)); }
        setBusy(false);
    };

    // Como en OBS: las variables propias ya reemplazadas (una que no existe sale vacía) y {{commands}} con el texto real del canal.
    const contentOf = (c: OwnCard): PromoContent => ({ title: applyCustomVars(c.title, customVars), body: applyCustomVars(c.body, customVars), link: c.linkUrl, imageUrl: c.imageUrl, icon: c.icon, showQr: c.showQr });
    const botTplFor = (c: OwnCard) => templates.find(x => x.id === c.templateId && x.zone === c.zone) ?? templates.find(x => x.zone === c.zone);
    // Su plantilla propia manda si sirve (de la zona y no oculta por el dueño); si no, la del bot. Sus textos fijos llevan las variables propias, como en OBS.
    const tplFor = (c: OwnCard) => { const o = ownTemplateFor(c, ownTemplates); return o ? { ...o, design: designWithVars(o.design, customVars) } : botTplFor(c); };
    const chosenHidden = (c: OwnCard) => c.ownTemplateId != null && !!ownTemplates.find(x => x.id === c.ownTemplateId && x.hiddenByAdmin);
    const ownForZone = (zone: string) => ownTemplates.filter(x => x.zone === zone && (!x.hiddenByAdmin || x.id === draft?.ownTemplateId));
    const varsOf = (c: OwnCard) => ({ channel, commands: commandsText, link: (c.linkUrl || 'https://decatron.net').replace(/^https:\/\//, '') });
    const zoneName = (key: string) => { const z = zones.find(x => x.key === key); return z ? (lang === 'en' ? z.nameEn : z.nameEs) || key : key; };

    return (
        <Card title={t('panel.cards.title')} description={t('panel.cards.description', { count: cards.length, max })}
            actions={!draft && cards.length < max && zones.length > 0 ? <button className="ds-btn ds-btn--primary ds-btn--sm" onClick={() => { setError(null); setDraft(blank(zones[0].key, limits)); }}><Plus className="w-4 h-4" />{t('panel.cards.add')}</button> : undefined}>
            <div className="space-y-4">
                {error && <p className="text-sm 3xl:text-base text-ds-danger" role="alert">{error}</p>}
                {cards.length === 0 && !draft && <p className="text-ds-soft">{t('panel.cards.empty')}</p>}
                {cards.length >= max && <p className="text-sm text-ds-soft">{t('panel.cards.quota', { max })}</p>}

                {draft && (
                    <div className="rounded-lg border border-ds-border bg-ds-raised/40 p-3 space-y-3">
                        <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
                            <Field label={t('panel.cards.fields.title')}><input className={inputClass} maxLength={80} value={draft.title} onChange={e => set({ title: e.target.value })} /></Field>
                            <Field label={t('panel.cards.fields.icon')}>
                                <Select value={draft.icon ?? ''} onChange={v => set({ icon: v || null })} options={[{ value: '', label: t('panel.cards.fields.noIcon') }, ...Object.keys(PROMO_ICONS).map(k => ({ value: k, label: k }))]} />
                            </Field>
                        </div>
                        <Field label={t('panel.cards.fields.body')} hint={t('panel.cards.fields.bodyHint', { channel: '{{channel}}', commands: '{{commands}}', link: '{{link}}', interpolation: { escapeValue: false } }) + (Object.keys(customVars).length ? ' ' + t('panel.cards.fields.customHint', { names: Object.keys(customVars).map(n => `{{${n}}}`).join(', '), interpolation: { escapeValue: false } }) : '')}><textarea className={inputClass} rows={3} maxLength={200} value={draft.body} onChange={e => set({ body: e.target.value })} /></Field>
                        <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
                            <Field label={t('panel.cards.fields.link')} hint={t('panel.cards.fields.linkHint')}><input className={inputClass} maxLength={500} placeholder="https://" value={draft.linkUrl ?? ''} onChange={e => set({ linkUrl: e.target.value || null })} /></Field>
                            <Toggle checked={draft.showQr} onChange={v => set({ showQr: v })} label={t('panel.cards.fields.qr')} />
                        </div>
                        <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
                            <Field label={t('panel.cards.fields.zone')}>
                                <Select value={draft.zone} onChange={v => set({ zone: v, templateId: null, ownTemplateId: null })} options={zones.map(z => ({ value: z.key, label: zoneName(z.key) }))} />
                            </Field>
                            {(templates.filter(x => x.zone === draft.zone).length > 1 || ownForZone(draft.zone).length > 0) && (
                                <Field label={t('panel.cards.fields.template')} hint={chosenHidden(draft) ? t('panel.ownTpl.hiddenInCard') : undefined}>
                                    {/* Dos grupos: las del bot y las suyas (Mis plantillas). "bot:<id>" / "own:<id>". */}
                                    <select className={inputClass}
                                        value={draft.ownTemplateId != null ? `own:${draft.ownTemplateId}` : `bot:${draft.templateId ?? templates.find(x => x.zone === draft.zone)?.id ?? ''}`}
                                        onChange={e => { const [kind, id] = e.target.value.split(':'); set(kind === 'own' ? { ownTemplateId: Number(id) } : { ownTemplateId: null, templateId: Number(id) }); }}>
                                        <optgroup label={t('panel.ownTpl.groupBot')}>
                                            {templates.filter(x => x.zone === draft.zone).map((x, i) => <option key={`b${x.id}`} value={`bot:${x.id}`}>{templateLabel(x, lang, t('panel.design.templateN', { n: i + 1 }))}</option>)}
                                        </optgroup>
                                        {ownForZone(draft.zone).length > 0 && (
                                            <optgroup label={t('panel.ownTpl.groupOwn')}>
                                                {ownForZone(draft.zone).map(x => <option key={`o${x.id}`} value={`own:${x.id}`}>{x.name}</option>)}
                                            </optgroup>
                                        )}
                                    </select>
                                </Field>
                            )}
                            <Field label={t('panel.cards.fields.duration')}><Slider value={draft.durationSeconds} min={limits.minDurationSeconds} max={limits.maxDurationSeconds} suffix=" s" onChange={v => set({ durationSeconds: v })} /></Field>
                            <Field label={t('panel.cards.fields.interval')} hint={t('panel.cards.fields.intervalHint', { min: limits.ownMinIntervalMinutes })}>
                                <Slider value={draft.intervalMinutes} min={limits.ownMinIntervalMinutes} max={120} suffix=" min" onChange={v => set({ intervalMinutes: v })} />
                            </Field>
                        </div>
                        <Field label={t('panel.cards.image.label')} hint={draft.id > 0 ? t('panel.cards.image.hint') : t('panel.cards.image.saveFirst')}>
                            {draft.id > 0 && (
                                <div className="flex flex-wrap items-center gap-3">
                                    {draft.imageUrl && <img src={draft.imageUrl} alt="" className="h-16 w-16 rounded-md object-cover border border-ds-border" />}
                                    <label className={`ds-btn ds-btn--secondary ds-btn--sm ${busy ? 'opacity-60 pointer-events-none' : 'cursor-pointer'}`}>
                                        {draft.imageUrl ? t('panel.cards.image.change') : t('panel.cards.image.upload')}
                                        <input type="file" accept="image/png,image/jpeg,image/webp" className="sr-only" disabled={busy}
                                            onChange={e => { const f = e.target.files?.[0]; e.target.value = ''; if (f) upload(draft, f); }} />
                                    </label>
                                    {draft.imageUrl && <button className="ds-btn ds-btn--secondary ds-btn--sm" disabled={busy} onClick={() => removeImage(draft)}>{t('panel.cards.image.remove')}</button>}
                                </div>
                            )}
                        </Field>
                        {draft.imageUrl && !hasPieceImage(tplFor(draft)) && <p className="text-sm 3xl:text-base text-ds-warn">{t('panel.cards.image.noSlot')}</p>}
                        <Toggle checked={draft.isEnabled} onChange={v => set({ isEnabled: v })} label={t('panel.cards.fields.enabled')} />
                        {tplFor(draft) && <PromoZoom design={tplFor(draft)!.design} content={contentOf(draft)} resolveImage={resolve} vars={varsOf(draft)} />}
                        <div className="flex gap-2">
                            <button className="ds-btn ds-btn--primary ds-btn--sm" disabled={busy} onClick={() => save(draft)}>{t('panel.cards.save')}</button>
                            <button className="ds-btn ds-btn--secondary ds-btn--sm" disabled={busy} onClick={() => { setDraft(null); setError(null); }}>{t('panel.cards.cancel')}</button>
                        </div>
                    </div>
                )}

                <div className="grid grid-cols-1 xl:grid-cols-2 gap-5">
                    {cards.map(c => (
                        <div key={c.id} className={`rounded-lg border border-ds-border bg-ds-raised/40 p-3 space-y-3 min-w-0 ${!c.isEnabled || c.hiddenByAdmin ? 'opacity-60' : ''}`}>
                            <Toggle checked={c.isEnabled} onChange={on => save({ ...c, isEnabled: on })} label={c.title || c.body} hint={c.hiddenByAdmin ? t('panel.cards.hidden') : c.isEnabled ? t('panel.pieces.on') : t('panel.pieces.off')} />
                            {tplFor(c) && <PromoZoom design={tplFor(c)!.design} content={contentOf(c)} resolveImage={resolve} vars={varsOf(c)} />}
                            <div className="flex flex-wrap gap-x-4 gap-y-1 text-xs 3xl:text-sm text-ds-soft">
                                <span>{t('panel.pieces.zone')}: {zoneName(c.zone)}</span>
                                <span>{t('panel.pieces.seconds', { n: c.durationSeconds })}</span>
                                <span>{t('panel.cards.every', { n: c.intervalMinutes })}</span>
                                {ownTemplateFor(c, ownTemplates) && <span>{t('panel.ownTpl.cardUses', { name: ownTemplateFor(c, ownTemplates)!.name })}</span>}
                                {chosenHidden(c) && <span className="text-ds-warn font-bold">{t('panel.ownTpl.hiddenInCard')}</span>}
                            </div>
                            {!c.hiddenByAdmin && <ShowNowButton pieceId={-c.id} />}
                            <div className="flex gap-2">
                                <button className="ds-btn ds-btn--secondary ds-btn--sm" disabled={busy} onClick={() => { setError(null); setDraft(c); }}><Pencil className="w-4 h-4" />{t('panel.cards.edit')}</button>
                                <button className="ds-btn ds-btn--secondary ds-btn--sm" disabled={busy} onClick={() => remove(c)}><Trash2 className="w-4 h-4" />{t('panel.cards.delete')}</button>
                            </div>
                        </div>
                    ))}
                </div>
            </div>
        </Card>
    );
}
