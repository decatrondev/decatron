import { useTranslation } from 'react-i18next';
import { Card, ColorField, Field, Select, Slider, inputClass } from '../../../components/overlay-editor/ui';
import { PROMO_FONTS } from '../../../components/promo-overlay/fonts';
import { applySlotValues, hasLowContrast, slotDefault, slotLabel, type SlotValues } from '../../../components/promo-overlay/slots';
import { PromoStage } from '../../../components/promo-overlay/PromoPreview';
import { useMediaResolve } from './mediaResolve';
import type { PromoContent } from '../../../components/promo-overlay/types';
import { designWithVars, freeLockErrors, isPinnedLocked, pieceTitle, templateLabel, type Limits, type MediaImages, type OwnTemplate, type Piece, type PieceOv, type Template, type Zone } from './types';

/** Pestaña «Diseño»: qué plantilla usa cada pieza (entre las de su zona) y a qué tamaño sale, dentro de los límites del dueño. */
export function DesignTab({ pieces, freeLocked, commandsText, templates, ownTemplates = [], media = {}, customVars = {}, zones, limits, overrides, styles, lang, channel, onChange, onStyleChange }: {
    pieces: Piece[]; freeLocked: boolean; commandsText: string; templates: Template[]; ownTemplates?: OwnTemplate[]; media?: MediaImages; customVars?: Record<string, string>;
    zones: Zone[]; limits: Limits; overrides: Record<number, PieceOv>; styles: Record<number, SlotValues>; lang: string; channel: string;
    onChange: (id: number, patch: Partial<PieceOv>) => void; onStyleChange: (templateId: number, values: SlotValues) => void;
}) {
    const { t } = useTranslation('promo');
    const resolve = useMediaResolve(media);
    const styled = templates.filter(x => x.design.slots?.length);
    return (
        <div className="space-y-5">
        <Card title={t('panel.design.title')} description={t('panel.design.description', { min: limits.minScalePercent, max: limits.maxScalePercent })}>
            <div className="grid grid-cols-1 xl:grid-cols-2 gap-5">
                {pieces.map(p => {
                    const ov = overrides[p.id];
                    const options = templates.filter(x => x.zone === p.zone);
                    const tplId = ov?.templateId ?? p.templateId ?? options[0]?.id;
                    const tpl = templates.find(x => x.id === tplId) ?? options[0];
                    const locked = isPinnedLocked(p, freeLocked);
                    const floorScale = locked ? 100 : limits.minScalePercent;
                    const scale = Math.max(floorScale, ov?.scalePercent ?? 100);
                    const zone = zones.find(z => z.key === p.zone);
                    const content: PromoContent = {
                        title: (lang === 'en' && p.titleEn) || p.titleEs, body: (lang === 'en' && p.bodyEn) || p.bodyEs,
                        link: p.linkUrl, imageUrl: p.imageUrl, icon: p.icon, showQr: p.showQr,
                    };
                    const nameOf = (x: Template, i: number) => templateLabel(x, lang, t('panel.design.templateN', { n: i + 1 }));
                    // Plantilla propia (F11b): nunca en piezas de terceros. En la pieza obligatoria del plan gratis tiene que pasar el candado; si no, sale la del bot.
                    const ownOptions = p.origin === 'tercero' ? [] : ownTemplates.filter(x => x.zone === p.zone && (!x.hiddenByAdmin || x.id === ov?.ownTemplateId));
                    const own = ov?.ownTemplateId != null ? ownTemplates.find(x => x.id === ov.ownTemplateId) : undefined;
                    const lockErrors = own && locked && tpl ? freeLockErrors(own.design, tpl.design.canvas, limits) : [];
                    const ownShown = own && own.zone === p.zone && !own.hiddenByAdmin && lockErrors.length === 0 ? own : undefined;
                    const shownDesign = ownShown ? designWithVars(ownShown.design, customVars) : tpl?.design;
                    return (
                        <div key={p.id} className="rounded-lg border border-ds-border bg-ds-raised/40 p-3 space-y-3 min-w-0">
                            <h4 className="font-bold text-ds-text text-sm 3xl:text-base truncate">{pieceTitle(p, lang)}</h4>
                            {shownDesign && zone && <PromoStage design={shownDesign} content={content} zone={zone} pieceScale={scale / 100} resolveImage={resolve}
                                vars={{ channel, commands: commandsText, link: (p.linkUrl || 'https://decatron.net').replace(/^https:\/\//, '') }} />}
                            {(options.length > 1 || ownOptions.length > 0) && (
                                <Field label={t('panel.design.template')}>
                                    <div className="flex gap-2">
                                        {/* Dos grupos: las del bot y las suyas (Mis plantillas). "bot:<id>" / "own:<id>". */}
                                        <div className="flex-1 min-w-0">
                                            <select className={inputClass} value={ov?.ownTemplateId != null ? `own:${ov.ownTemplateId}` : `bot:${tplId ?? ''}`}
                                                onChange={e => { const [kind, id] = e.target.value.split(':'); const n = Number(id);
                                                    onChange(p.id, kind === 'own' ? { ownTemplateId: n } : { ownTemplateId: null, templateId: n === p.templateId ? null : n }); }}>
                                                <optgroup label={t('panel.ownTpl.groupBot')}>
                                                    {options.map((x, i) => <option key={`b${x.id}`} value={`bot:${x.id}`}>{nameOf(x, i)}</option>)}
                                                </optgroup>
                                                {ownOptions.length > 0 && (
                                                    <optgroup label={t('panel.ownTpl.groupOwn')}>
                                                        {ownOptions.map(x => <option key={`o${x.id}`} value={`own:${x.id}`}>{x.name}</option>)}
                                                    </optgroup>
                                                )}
                                            </select>
                                        </div>
                                        <button className="ds-btn ds-btn--secondary ds-btn--sm" disabled={ov?.templateId == null && ov?.ownTemplateId == null} onClick={() => onChange(p.id, { templateId: null, ownTemplateId: null })}>{t('panel.reset')}</button>
                                    </div>
                                </Field>
                            )}
                            {own?.hiddenByAdmin && <p className="text-sm 3xl:text-base text-ds-warn">{t('panel.ownTpl.hiddenInPiece')}</p>}
                            {lockErrors.length > 0 && (
                                <div className="text-sm 3xl:text-base text-ds-warn space-y-1" role="alert">
                                    <p className="font-bold">{t('panel.ownTpl.freeLock.title', { n: limits.freeLockTitlePx })}</p>
                                    <ul className="list-disc pl-5">{lockErrors.map(c => <li key={c}>{t(`panel.ownTpl.freeLock.${c}`, { pct: limits.freeLockCanvasPercent, title: limits.freeLockTitlePx, qr: limits.freeLockQrPx, link: limits.freeLockLinkPx, opacity: 70 })}</li>)}</ul>
                                </div>
                            )}
                            <Field label={t('panel.design.scale')} hint={locked ? t('panel.design.pinned') : undefined}>
                                <div className="flex gap-2 items-center">
                                    <div className="flex-1"><Slider value={scale} min={floorScale} max={limits.maxScalePercent} step={5} suffix="%"
                                        onChange={v => onChange(p.id, { scalePercent: v === 100 ? null : v })} /></div>
                                    <button className="ds-btn ds-btn--secondary ds-btn--sm" disabled={ov?.scalePercent == null} onClick={() => onChange(p.id, { scalePercent: null })}>{t('panel.reset')}</button>
                                </div>
                            </Field>
                        </div>
                    );
                })}
            </div>
        </Card>
        {styled.length > 0 && (
            <Card title={t('panel.style.title')} description={t('panel.style.description')}>
                <div className="grid grid-cols-1 xl:grid-cols-2 gap-5">
                    {styled.map((tpl, i) => {
                        const values = styles[tpl.id] ?? {};
                        const applied = applySlotValues(tpl.design, values);
                        const piece = pieces.find(p => p.zone === tpl.zone && (p.templateId ?? tpl.id) === tpl.id) ?? pieces.find(p => p.zone === tpl.zone);
                        const zone = zones.find(z => z.key === tpl.zone);
                        const content: PromoContent | null = piece ? {
                            title: (lang === 'en' && piece.titleEn) || piece.titleEs, body: (lang === 'en' && piece.bodyEn) || piece.bodyEs,
                            link: piece.linkUrl, imageUrl: piece.imageUrl, icon: piece.icon, showQr: piece.showQr,
                        } : null;
                        const setValue = (id: string, v: string | null) => {
                            const next = { ...values };
                            if (v == null) delete next[id]; else next[id] = v;
                            onStyleChange(tpl.id, next);
                        };
                        return (
                            <div key={tpl.id} className="rounded-lg border border-ds-border bg-ds-raised/40 p-3 space-y-3 min-w-0">
                                <h4 className="font-bold text-ds-text text-sm 3xl:text-base truncate">{templateLabel(tpl, lang, t('panel.design.templateN', { n: i + 1 }))}</h4>
                                {content && zone && <PromoStage design={applied} content={content} zone={zone} pieceScale={1} resolveImage={resolve}
                                    vars={{ channel, commands: commandsText, link: (piece?.linkUrl || 'https://decatron.net').replace(/^https:\/\//, '') }} />}
                                {hasLowContrast(applied) && <p className="text-xs 3xl:text-sm text-ds-warn">{t('panel.style.lowContrast')}</p>}
                                {tpl.design.slots!.map(slot => {
                                    const current = values[slot.id] ?? slotDefault(tpl.design, slot);
                                    return (
                                        <Field key={slot.id} label={slotLabel(slot, lang)}>
                                            <div className="flex gap-2 items-end">
                                                <div className="flex-1 min-w-0">
                                                    {slot.kind === 'color' && <ColorField label="" value={current} onChange={v => setValue(slot.id, v)} />}
                                                    {slot.kind === 'font' && <Select value={current} onChange={v => setValue(slot.id, v)} options={PROMO_FONTS.map(f => ({ value: f.family, label: f.family }))} />}
                                                    {slot.kind === 'text' && <input className={inputClass} value={current} maxLength={slot.maxLength} onChange={e => setValue(slot.id, e.target.value)} />}
                                                </div>
                                                <button className="ds-btn ds-btn--secondary ds-btn--sm" disabled={values[slot.id] == null} onClick={() => setValue(slot.id, null)}>{t('panel.reset')}</button>
                                            </div>
                                        </Field>
                                    );
                                })}
                            </div>
                        );
                    })}
                </div>
            </Card>
        )}
        </div>
    );
}
