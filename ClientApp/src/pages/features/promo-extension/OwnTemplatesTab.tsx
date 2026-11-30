import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Copy, Pencil, Plus, Trash2 } from 'lucide-react';
import api from '../../../services/api';
import { Card } from '../../../components/overlay-editor/ui';
import { PromoZoom } from '../../../components/promo-overlay/PromoPreview';
import { applySlotValues, type SlotValues } from '../../../components/promo-overlay/slots';
import { PROMO_DESIGN_VERSION, type PromoContent, type PromoDesign } from '../../../components/promo-overlay/types';
import { fadeAnimation, newShape, newText, gradient, border } from '../../../components/promo-overlay/defaults';
import { OwnTemplateEditor, ownTplErrorText } from './OwnTemplateEditor';
import { useMediaResolve } from './mediaResolve';
import { designWithVars, mediaRefs, pieceTitle, templateLabel, type Limits, type MediaImages, type OwnCard, type OwnTemplate, type Piece, type PieceOv, type Template, type Zone } from './types';

/** Un diseño para empezar de cero: fondo, título y texto, al tamaño típico de la zona (esquina o banner) y dentro de los topes del dueño. */
function blankDesign(zone: string, limits: Limits, names: { bg: string; title: string; body: string }): PromoDesign {
    const wide = zone === 'banner';
    const width = Math.min(wide ? 1500 : 560, limits.ownTplMaxWidth);
    const height = Math.min(wide ? 140 : 210, limits.ownTplMaxHeight);
    return {
        version: PROMO_DESIGN_VERSION, canvas: { width, height }, animation: fadeAnimation(),
        elements: [
            newShape({ name: names.bg, x: 0, y: 0, width, height, fill: gradient('#111827', '#1e293b'), border: border('rgba(120,160,255,0.35)'), radius: 18 }),
            newText({ name: names.title, x: 24, y: wide ? 20 : 24, width: width - 48, height: wide ? 48 : 56, template: '{{title}}', fontSize: wide ? 34 : 30, fontWeight: 800 }),
            newText({ name: names.body, x: 24, y: wide ? 72 : 88, width: width - 48, height: wide ? 48 : 96, template: '{{body}}', fontSize: 20, fontWeight: 500, color: '#cbd5e1', maxLines: wide ? 1 : 3 }),
        ],
    };
}

/** Copia de una plantilla del dueño: con los colores, textos y tipografías que el streamer ya eligió para ella, y sin ajustes personalizables. */
function copyOf(tpl: Template, values: SlotValues | undefined): PromoDesign {
    const baked = applySlotValues(tpl.design, values ?? {});
    const { slots: _slots, ...rest } = baked;
    return JSON.parse(JSON.stringify(rest)) as PromoDesign;
}

/**
 * Pestaña «Mis plantillas» (F11a, PLAN.md §14.8): las plantillas propias del streamer, con vista previa y dónde se usan. Se crean desde cero o duplicando
 * una del bot, se editan con el mismo editor del dueño y se usan en sus promos (Qué se muestra → Mis promos). Cada una se guarda al instante.
 */
export function OwnTemplatesTab({ own, max, templates, styles, zones, limits, lang, customVars, media, cards, pieces = [], pieceOv = {}, onChange, onMedia }: {
    own: OwnTemplate[]; max: number; templates: Template[]; styles: Record<number, SlotValues>; zones: Zone[]; limits: Limits; lang: string;
    customVars: Record<string, string>; media: MediaImages; cards: OwnCard[]; pieces?: Piece[]; pieceOv?: Record<number, PieceOv>;
    onChange: (list: OwnTemplate[]) => void; onMedia: (ref: string, image: { url: string; name: string }) => void;
}) {
    const { t } = useTranslation('promo');
    const [editing, setEditing] = useState<OwnTemplate | null>(null);
    const [picking, setPicking] = useState(false);
    const [busy, setBusy] = useState(false);
    const [error, setError] = useState<string | null>(null);
    const resolveImage = useMediaResolve(media);
    const full = own.length >= max;
    const zoneName = (key: string) => { const z = zones.find(x => x.key === key); return z ? (lang === 'en' ? z.nameEn : z.nameEs) || key : key; };
    // Dónde se usa: sus promos y las piezas del bot donde la eligió (F11b).
    const usedIn = (tpl: OwnTemplate) => [...cards.filter(c => c.ownTemplateId === tpl.id).map(c => c.title || c.body), ...pieces.filter(p => pieceOv[p.id]?.ownTemplateId === tpl.id).map(p => pieceTitle(p, lang))];
    const content: PromoContent = { title: t('admin.preview.sampleTitle'), body: t('admin.preview.sampleBody'), link: 'https://decatron.net', imageUrl: null, icon: 'megaphone', showQr: true };
    const vars = { channel: t('admin.preview.sampleChannel'), commands: t('admin.preview.sampleCommands'), link: t('admin.preview.sampleLink') };

    const start = (draft: OwnTemplate) => { setError(null); setPicking(false); setEditing(draft); };
    const fresh = (): OwnTemplate => ({ id: 0, name: '', zone: zones[0]?.key ?? 'corner', design: blankDesign(zones[0]?.key ?? 'corner', limits, { bg: t('panel.ownTpl.layer.bg'), title: t('panel.ownTpl.layer.title'), body: t('panel.ownTpl.layer.body') }), sourceTemplateId: null, hiddenByAdmin: false, updatedAt: '' });
    const fromBot = (tpl: Template, i: number): OwnTemplate => ({
        id: 0, name: t('panel.ownTpl.copyName', { name: templateLabel(tpl, lang, t('panel.design.templateN', { n: i + 1 })) }).slice(0, 60),
        zone: tpl.zone, design: copyOf(tpl, styles[tpl.id]), sourceTemplateId: tpl.id, hiddenByAdmin: false, updatedAt: '',
    });
    const fromOwn = (tpl: OwnTemplate): OwnTemplate => ({ ...tpl, id: 0, name: t('panel.ownTpl.copyName', { name: tpl.name }).slice(0, 60), hiddenByAdmin: false, design: JSON.parse(JSON.stringify(tpl.design)) });

    const remove = async (tpl: OwnTemplate) => {
        const n = usedIn(tpl).length;
        if (!window.confirm(n ? t('panel.ownTpl.confirmDeleteUsed', { n }) : t('panel.ownTpl.confirmDelete'))) return;
        setBusy(true); setError(null);
        try { await api.delete(`/promo-panel/own-template/${tpl.id}`); onChange(own.filter(x => x.id !== tpl.id)); }
        catch (e) { setError(ownTplErrorText(t, (e as { response?: { data?: { errors?: string[] } } })?.response?.data?.errors ?? ['unknown'])); }
        setBusy(false);
    };

    if (editing) {
        return (
            <OwnTemplateEditor initial={editing} usedIn={editing.id ? usedIn(editing).length : 0} zones={zones} limits={limits} lang={lang} customVars={customVars} media={media} onMedia={onMedia}
                onBack={() => setEditing(null)}
                onSaved={saved => { onChange(own.some(x => x.id === saved.id) ? own.map(x => (x.id === saved.id ? saved : x)) : [...own, saved]); setEditing(null); }} />
        );
    }

    return (
        <div className="space-y-5">
            <Card title={t('panel.ownTpl.title')} description={t('panel.ownTpl.description', { count: own.length, max })}
                actions={!full ? (
                    <div className="flex flex-wrap gap-2">
                        <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => { setError(null); setPicking(p => !p); }}><Copy className="w-4 h-4" />{t('panel.ownTpl.duplicateBot')}</button>
                        <button type="button" className="ds-btn ds-btn--primary ds-btn--sm" onClick={() => start(fresh())}><Plus className="w-4 h-4" />{t('panel.ownTpl.new')}</button>
                    </div>
                ) : undefined}>
                <div className="space-y-4">
                    {error && <p className="text-sm 3xl:text-base text-ds-danger" role="alert">{error}</p>}
                    {full && <p className="text-sm 3xl:text-base text-ds-soft">{t('panel.ownTpl.quota', { max })}</p>}
                    <p className="text-sm 3xl:text-base text-ds-soft">{t('panel.ownTpl.howToUse')}</p>
                    {own.length === 0 && !picking && <p className="text-ds-soft">{t('panel.ownTpl.empty')}</p>}

                    {picking && (
                        <div className="rounded-lg border border-ds-border bg-ds-raised/40 p-3 space-y-3">
                            <h4 className="font-bold text-ds-text text-sm 3xl:text-base">{t('panel.ownTpl.pickTitle')}</h4>
                            <p className="text-sm 3xl:text-base text-ds-soft">{t('panel.ownTpl.pickHint')}</p>
                            <div className="grid grid-cols-1 xl:grid-cols-2 3xl:grid-cols-3 gap-4">
                                {templates.map((tpl, i) => (
                                    <div key={tpl.id} className="rounded-lg border border-ds-border p-3 space-y-2 min-w-0">
                                        <div className="flex items-center justify-between gap-2">
                                            <span className="font-bold text-ds-text text-sm 3xl:text-base truncate">{templateLabel(tpl, lang, t('panel.design.templateN', { n: i + 1 }))}</span>
                                            <span className="text-xs 3xl:text-sm text-ds-soft shrink-0">{zoneName(tpl.zone)}</span>
                                        </div>
                                        <PromoZoom design={applySlotValues(tpl.design, styles[tpl.id] ?? {})} content={content} vars={vars} resolveImage={resolveImage} />
                                        <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => start(fromBot(tpl, i))}><Copy className="w-4 h-4" />{t('panel.ownTpl.duplicate')}</button>
                                    </div>
                                ))}
                            </div>
                        </div>
                    )}

                    <div className="grid grid-cols-1 xl:grid-cols-2 3xl:grid-cols-3 gap-5">
                        {own.map(tpl => {
                            const used = usedIn(tpl);
                            const missing = mediaRefs(tpl.design).filter(r => !media[r]).length;
                            return (
                                <div key={tpl.id} className={`rounded-lg border border-ds-border bg-ds-raised/40 p-3 space-y-3 min-w-0 ${tpl.hiddenByAdmin ? 'opacity-60' : ''}`}>
                                    <div className="flex items-center justify-between gap-2">
                                        <h4 className="font-bold text-ds-text text-sm 3xl:text-base truncate">{tpl.name}</h4>
                                        <span className="text-xs 3xl:text-sm text-ds-soft shrink-0">{zoneName(tpl.zone)}</span>
                                    </div>
                                    <PromoZoom design={designWithVars(tpl.design, customVars)} content={content} vars={vars} resolveImage={resolveImage} />
                                    <div className="text-xs 3xl:text-sm text-ds-soft space-y-1">
                                        <p>{used.length ? t('panel.ownTpl.usedIn', { n: used.length, names: used.join(', ') }) : t('panel.ownTpl.unused')}</p>
                                        {tpl.hiddenByAdmin && <p className="text-ds-warn font-bold">{t('panel.ownTpl.hidden')}</p>}
                                        {missing > 0 && <p className="text-ds-warn font-bold">{t('panel.ownTpl.missingImages', { n: missing })}</p>}
                                    </div>
                                    <div className="flex flex-wrap gap-2">
                                        <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={busy} onClick={() => start(tpl)}><Pencil className="w-4 h-4" />{t('panel.ownTpl.edit')}</button>
                                        {!full && <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={busy} onClick={() => start(fromOwn(tpl))}><Copy className="w-4 h-4" />{t('panel.ownTpl.duplicate')}</button>}
                                        <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={busy} onClick={() => remove(tpl)}><Trash2 className="w-4 h-4" />{t('panel.ownTpl.delete')}</button>
                                    </div>
                                </div>
                            );
                        })}
                    </div>
                </div>
            </Card>
        </div>
    );
}
