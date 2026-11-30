import { useCallback, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ArrowLeft, Image as ImageIcon, Plus, QrCode, RefreshCw, Save, Shapes, Smile, Type } from 'lucide-react';
import api from '../../../services/api';
import OverlayCanvasEditor, { type EditorElement } from '../../../components/overlay-editor/OverlayCanvasEditor';
import { Card, Field, Select, inputClass } from '../../../components/overlay-editor/ui';
import PromoDesignRenderer from '../../../components/promo-overlay/PromoDesignRenderer';
import { PromoStage, PromoZoom } from '../../../components/promo-overlay/PromoPreview';
import { newElement } from '../../../components/promo-overlay/defaults';
import type { PromoContent, PromoDesign, PromoElementKind } from '../../../components/promo-overlay/types';
import { PROMO_ICONS } from '../../../components/promo/icons';
import ElementPanel from '../../admin/promo/design/ElementPanel';
import { StepFields } from '../../admin/promo/design/AnimationFields';
import { addElement, duplicateElement, moveElement, patchElement, removeElement } from '../../admin/promo/design/designOps';
import { MediaImagePicker } from './MediaImagePicker';
import { useMediaResolve } from './mediaResolve';
import { designWithVars, type Limits, type MediaImages, type OwnTemplate, type Zone } from './types';

const KINDS: { kind: PromoElementKind; icon: React.ReactNode }[] = [
    { kind: 'shape', icon: <Shapes className="w-4 h-4" /> }, { kind: 'image', icon: <ImageIcon className="w-4 h-4" /> }, { kind: 'icon', icon: <Smile className="w-4 h-4" /> },
    { kind: 'text', icon: <Type className="w-4 h-4" /> }, { kind: 'qr', icon: <QrCode className="w-4 h-4" /> },
];
const ICONS = Object.keys(PROMO_ICONS);

/** ¿Pantalla de celular? El editor de lienzo necesita arrastrar y redimensionar con precisión: en celular se avisa y se edita en tablet o computadora. */
function usePhone() {
    const query = '(max-width: 767px)';
    const [phone, setPhone] = useState(() => typeof window !== 'undefined' && window.matchMedia(query).matches);
    useEffect(() => {
        const m = window.matchMedia(query);
        const on = () => setPhone(m.matches);
        m.addEventListener('change', on);
        return () => m.removeEventListener('change', on);
    }, []);
    return phone;
}

/** Texto de los códigos de error del servidor: primero los del panel, luego los del diseño (compartidos con el admin). */
export function ownTplErrorText(t: (k: string, o?: Record<string, unknown>) => string, codes: string[]) {
    return codes.map(c => t(`panel.ownTpl.errors.${c}`, { defaultValue: t(`admin.errors.${c}`, { defaultValue: t('panel.ownTpl.errors.unknown') }) })).join(' ');
}

/**
 * Editor de una plantilla propia del streamer (F11a): el mismo editor de lienzo y el mismo panel por elemento que usa el dueño en /admin/promo, sin los ajustes
 * personalizables y con las imágenes de SU galería. Respeta los topes del dueño (lienzo, elementos) antes de mandar; el servidor los vuelve a revisar.
 */
export function OwnTemplateEditor({ initial, usedIn = 0, zones, limits, lang, customVars, media, onMedia, onBack, onSaved }: {
    initial: OwnTemplate; usedIn?: number; zones: Zone[]; limits: Limits; lang: string; customVars: Record<string, string>; media: MediaImages;
    onMedia: (ref: string, image: { url: string; name: string }) => void; onBack: () => void; onSaved: (t: OwnTemplate) => void;
}) {
    const { t } = useTranslation(['promo', 'overlays']);
    const phone = usePhone();
    const [draft, setDraft] = useState<OwnTemplate>(initial);
    const [selected, setSelected] = useState<string>(initial.design.elements[0]?.id ?? '');
    const [tab, setTab] = useState<'general' | 'design' | 'animation' | 'preview'>(initial.id ? 'design' : 'general');
    const [saving, setSaving] = useState(false);
    const [error, setError] = useState<string | null>(null);
    const [run, setRun] = useState(0);
    const resolveImage = useMediaResolve(media);
    const design = draft.design;
    const full = design.elements.length >= limits.ownTplMaxElements;

    const setDesign = useCallback((fn: (d: PromoDesign) => PromoDesign) => setDraft(p => ({ ...p, design: fn(p.design) })), []);
    // El lienzo nunca pasa de los topes del dueño (el servidor rechazaría la plantilla).
    const clampCanvas = (c: { width: number; height: number }) => ({
        width: Math.round(Math.min(Math.max(c.width, 100), limits.ownTplMaxWidth)), height: Math.round(Math.min(Math.max(c.height, 40), limits.ownTplMaxHeight)),
    });

    const save = async () => {
        setSaving(true); setError(null);
        try {
            const r = await api.put(`/promo-panel/own-template/${draft.id}`, { name: draft.name, zone: draft.zone, design: draft.design, sourceTemplateId: draft.sourceTemplateId });
            onSaved(r.data.template as OwnTemplate);
        } catch (e) {
            const codes = (e as { response?: { data?: { errors?: string[] } } })?.response?.data?.errors ?? ['unknown'];
            setError(ownTplErrorText(t, codes));
        }
        setSaving(false);
    };

    const content: PromoContent = { title: t('admin.preview.sampleTitle'), body: t('admin.preview.sampleBody'), link: 'https://decatron.net', imageUrl: null, icon: 'megaphone', showQr: true };
    const vars = { channel: t('admin.preview.sampleChannel'), commands: t('admin.preview.sampleCommands'), link: t('admin.preview.sampleLink') };
    const shown = designWithVars(design, customVars);
    const editorElements: EditorElement[] = design.elements.map(e => ({ id: e.id, label: e.name, enabled: e.enabled, x: e.x, y: e.y, width: e.width, height: e.height }));
    const zone = zones.find(z => z.key === draft.zone);
    const tabs = [['general', t('panel.ownTpl.tabs.general')], ['design', t('panel.ownTpl.tabs.design')], ['animation', t('panel.ownTpl.tabs.animation')], ['preview', t('panel.ownTpl.tabs.preview')]] as const;

    return (
        <div className="space-y-4">
            <div className="flex flex-wrap items-center justify-between gap-3">
                <button type="button" className="ds-btn ds-btn--ghost" onClick={onBack}><ArrowLeft className="w-4 h-4" />{t('panel.ownTpl.back')}</button>
                <button type="button" className="ds-btn ds-btn--primary" disabled={saving} onClick={save}><Save className="w-4 h-4" />{t('panel.ownTpl.save')}</button>
            </div>
            {usedIn > 0 && <p className="text-sm 3xl:text-base text-ds-soft">{t('panel.ownTpl.liveNote', { n: usedIn })}</p>}
            {error && <p className="p-3 rounded-lg border border-ds-danger/40 bg-ds-danger/10 text-ds-danger text-sm 3xl:text-base" role="alert">{error}</p>}

            <div className="flex flex-wrap gap-2">
                {tabs.map(([id, label]) => (
                    <button key={id} type="button" onClick={() => setTab(id)} className={tab === id ? 'ds-btn ds-btn--primary ds-btn--sm' : 'ds-btn ds-btn--secondary ds-btn--sm'}>{label}</button>
                ))}
            </div>

            {tab === 'general' && (
                <Card title={t(draft.id ? 'panel.ownTpl.editTitle' : 'panel.ownTpl.newTitle')} description={t('panel.ownTpl.generalHint', { w: limits.ownTplMaxWidth, h: limits.ownTplMaxHeight, n: limits.ownTplMaxElements })}>
                    <div className="grid grid-cols-1 md:grid-cols-2 gap-4 max-w-3xl">
                        <Field label={t('panel.ownTpl.name')}><input className={inputClass} maxLength={60} value={draft.name} onChange={e => setDraft(p => ({ ...p, name: e.target.value.replace(/[<>]/g, '') }))} /></Field>
                        <Field label={t('panel.ownTpl.zone')} hint={t('panel.ownTpl.zoneHint')}>
                            <Select value={draft.zone} onChange={v => setDraft(p => ({ ...p, zone: v }))} options={zones.map(z => ({ value: z.key, label: (lang === 'en' ? z.nameEn : z.nameEs) || z.key }))} />
                        </Field>
                    </div>
                </Card>
            )}

            {tab === 'design' && phone && (
                <Card title={t('panel.ownTpl.phoneTitle')} description={t('panel.ownTpl.phoneBody')}>
                    <PromoZoom design={shown} content={content} vars={vars} resolveImage={resolveImage} />
                </Card>
            )}
            {tab === 'design' && !phone && (
                <div className="overflow-x-clip">
                    <OverlayCanvasEditor
                        canvas={design.canvas}
                        elements={editorElements}
                        selectedId={selected}
                        onRectChange={(id, rect) => setDesign(d => patchElement(d, id, rect as Record<string, unknown>))}
                        onToggle={(id, enabled) => setDesign(d => patchElement(d, id, { enabled }))}
                        onCanvasChange={canvas => setDesign(d => ({ ...d, canvas: clampCanvas(canvas) }))}
                        title={t('panel.ownTpl.canvasTitle')}
                        description={t('panel.ownTpl.canvasHint', { w: limits.ownTplMaxWidth, h: limits.ownTplMaxHeight, n: limits.ownTplMaxElements, count: design.elements.length })}
                        layersActions={
                            <div className="flex flex-wrap gap-1">
                                {KINDS.map(k => (
                                    <button key={k.kind} type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={full} title={full ? t('panel.ownTpl.full', { n: limits.ownTplMaxElements }) : `${t('admin.design.add.title')}: ${t(`admin.design.add.${k.kind}`)}`}
                                        onClick={() => { const el = newElement(k.kind); setDesign(d => addElement(d, el)); setSelected(el.id); }}>
                                        <Plus className="w-3 h-3" />{k.icon}<span className="hidden sm:inline">{t(`admin.design.add.${k.kind}`)}</span>
                                    </button>
                                ))}
                            </div>
                        }
                        selectedExtra={id => {
                    // La capa elegida la decide el editor de lienzo (clic en la lista o en el lienzo): el panel sigue a esa, no a la primera.
                    const sel = design.elements.find(e => e.id === id);
                    const selIndex = design.elements.findIndex(e => e.id === id);
                    return sel ? (
                            <ElementPanel
                                key={sel.id}
                                el={sel}
                                icons={ICONS}
                                onChange={patch => setDesign(d => patchElement(d, sel.id, patch))}
                                onDuplicate={() => { if (full) return; setDesign(d => { const r = duplicateElement(d, sel.id); if (r.newId) setSelected(r.newId); return r.design; }); }}
                                onDelete={() => setDesign(d => { const next = removeElement(d, sel.id); setSelected(next.elements[Math.max(0, selIndex - 1)]?.id ?? ''); return next; })}
                                onMove={dir => setDesign(d => moveElement(d, sel.id, dir))}
                                canUp={selIndex < design.elements.length - 1}
                                canDown={selIndex > 0}
                                imageName={ref => (ref.startsWith('media:') ? media[ref]?.name ?? t('panel.ownTpl.gallery.missing') : null)}
                                pickImage={(_current, onPick, onClose) => (
                                    <MediaImagePicker onClose={onClose} onPick={(ref, image) => { onMedia(ref, image); onPick(ref); }} />
                                )}
                            />
                        ) : <p className="text-sm text-ds-soft">{t('admin.design.noElements')}</p>;
                }}
                    >
                        <PromoDesignRenderer design={shown} content={content} vars={vars} resolveImage={resolveImage} editing />
                    </OverlayCanvasEditor>
                </div>
            )}

            {tab === 'animation' && (
                <Card title={t('admin.design.wholeAnimation')} description={t('admin.design.wholeAnimationHint')}>
                    <div className="grid grid-cols-1 xl:grid-cols-2 gap-6">
                        <StepFields label={t('overlays:eventAlertsView.design.anim.enter')} value={design.animation.enter} onChange={s => setDesign(d => ({ ...d, animation: { ...d.animation, enter: s } }))} />
                        <StepFields label={t('overlays:eventAlertsView.design.anim.exit')} value={design.animation.exit} onChange={s => setDesign(d => ({ ...d, animation: { ...d.animation, exit: s } }))} />
                    </div>
                </Card>
            )}

            {tab === 'preview' && (
                <Card title={t('panel.ownTpl.previewTitle')} description={t('panel.ownTpl.previewHint')}
                    actions={<button type="button" className="ds-btn ds-btn--ghost ds-btn--sm" aria-label={t('admin.preview.replay')} title={t('admin.preview.replay')} onClick={() => setRun(r => r + 1)}><RefreshCw className="w-4 h-4" /></button>}>
                    <div className="space-y-3">
                        <PromoZoom key={`z${run}`} design={shown} content={content} vars={vars} resolveImage={resolveImage} phase="enter" />
                        {zone && <PromoStage key={`s${run}`} design={shown} content={content} vars={vars} resolveImage={resolveImage} zone={zone} phase="enter" />}
                    </div>
                </Card>
            )}
        </div>
    );
}
