import { useCallback, useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ArrowDown, ArrowUp, ImageUp, Plus, Trash2 } from 'lucide-react';
import api from '../../../../services/api';
import OverlayCanvasEditor, { type EditorElement, type Rect } from '../../../../components/overlay-editor/OverlayCanvasEditor';
import { Card, Field, NumberInput, ScaledCanvas, Select, Slider, Toggle, labelClass } from '../../../../components/overlay-editor/ui';
import { BANNER, BANNER_FONTS, MAX_LAYERS, SAFE, TEMPLATES, drawBanner, imageLayer, template, textLayer } from '../banner';
import { run, type SeriesEdit } from '../hooks';
import type { BannerDesign, BannerLayer } from '../types';
import { ConfirmButton, Grid2, Notice, area, muted } from './ui';

/** El banner dibujado con la misma función que hace la imagen que se guarda. */
function BannerCanvas({ design, onMissing }: { design: BannerDesign; onMissing?: (missing: boolean) => void }) {
    const ref = useRef<HTMLCanvasElement>(null);
    useEffect(() => {
        let alive = true;
        drawBanner(ref.current!, design, () => alive).then(r => { if (alive) onMissing?.(r.missing); });
        return () => { alive = false; };
    }, [design, onMissing]);
    return <canvas ref={ref} width={BANNER.width} height={BANNER.height} style={{ display: 'block', width: BANNER.width, height: BANNER.height }} />;
}

function Color({ label, value, onChange }: { label: string; value: string; onChange: (v: string) => void }) {
    return (
        <label className="block">
            <span className={labelClass}>{label}</span>
            <input type="color" className="w-full h-10 3xl:h-12 p-1 border border-ds-border rounded-lg bg-ds-surface cursor-pointer" value={value} onChange={e => onChange(e.target.value)} />
        </label>
    );
}

export default function LookTab({ edit, channel, onError }: { edit: SeriesEdit; channel: string; onError: (code: string) => void }) {
    const { t } = useTranslation('series');
    const s = edit.draft!;
    const design = s.bannerDesign;
    const [selected, setSelected] = useState('');
    const [busy, setBusy] = useState(false);
    const [missing, setMissing] = useState(false);
    const [small, setSmall] = useState(false);
    const file = useRef<HTMLInputElement>(null);
    const target = useRef<'background' | 'layer'>('layer');

    // Se parte siempre del diseño más reciente: arrastrar cambia muchas veces por segundo
    const latest = useRef(design);
    latest.current = design;
    const { set } = edit;
    const change = useCallback((fn: (d: BannerDesign) => BannerDesign) => {
        if (!latest.current) return;
        latest.current = fn(latest.current);
        set({ bannerDesign: latest.current });
    }, [set]);
    const patch = useCallback((id: string, p: Partial<BannerLayer>) => change(d => ({ ...d, layers: d.layers.map(l => (l.id === id ? { ...l, ...p } : l)) })), [change]);
    const back = (p: Partial<BannerDesign['background']>) => change(d => ({ ...d, background: { ...d.background, ...p } }));
    const onRect = useCallback((id: string, r: Partial<Rect>) => patch(id, r), [patch]);
    const add = (l: BannerLayer) => { change(d => ({ ...d, layers: [...d.layers, l] })); setSelected(l.id); };
    const shift = (id: string, by: number) => change(d => {
        const layers = [...d.layers], i = layers.findIndex(l => l.id === id), j = i + by;
        if (i < 0 || j < 0 || j >= layers.length) return d;
        [layers[i], layers[j]] = [layers[j], layers[i]];
        return { ...d, layers };
    });

    const pick = (to: 'background' | 'layer') => { target.current = to; file.current?.click(); };
    const upload = async (f: File) => {
        const form = new FormData();
        form.append('file', f);
        setBusy(true);
        const code = await run(async () => {
            const { data } = await api.post(`/series/${s.id}/banner/images`, form, { headers: { 'Content-Type': 'multipart/form-data' } });
            if (target.current === 'background') {
                back({ kind: 'image', image: data.imageUrl, focusX: 50, focusY: 50 });
                setSmall(data.width < BANNER.width || data.height < BANNER.height);
            } else add(imageLayer(data.imageUrl, data.width, data.height));
        });
        setBusy(false);
        if (code) onError(code);
    };

    const templates = (
        <div className="flex flex-wrap gap-2">
            {TEMPLATES.map(id => {
                const use = () => { const d = template(id, s.name, channel, latest.current); latest.current = d; setSelected(d.layers.at(-1)?.id ?? ''); set({ bannerDesign: d }); };
                return design
                    ? <ConfirmButton key={id} label={t(`look.template_${id}`)} confirm={t('look.templateConfirm')} onConfirm={use} />
                    : <button key={id} type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={use}>{t(`look.template_${id}`)}</button>;
            })}
        </div>
    );

    if (!design) {
        return (
            <Card title={t('look.title')} description={t('look.desc')}>
                <div className="space-y-4">
                    <Notice tone="info"><p>{t('look.none')}</p></Notice>
                    <p className={labelClass}>{t('look.start')}</p>
                    {templates}
                </div>
            </Card>
        );
    }

    const b = design.background, full = design.layers.length >= MAX_LAYERS;
    const name = (l: BannerLayer) => (l.kind === 'image' ? t('look.image') : l.text.trim().split('\n')[0].slice(0, 40) || t('look.text'));
    const elements: EditorElement[] = design.layers.map((l, i) => ({ id: l.id, label: name(l), enabled: l.enabled, x: l.x, y: l.y, width: l.width, height: l.height, zIndex: 10 + i }));
    const outside = design.layers.some(l => l.enabled && (l.y < SAFE.top || l.y + l.height > SAFE.bottom || l.x < 0 || l.x + l.width > BANNER.width));

    const extra = (id: string) => {
        const l = design.layers.find(x => x.id === id);
        if (!l) return null;
        return (
            <div className="space-y-4">
                {l.kind === 'text' && (
                    <>
                        <Field label={t('look.text')}><textarea className={area} rows={2} maxLength={120} value={l.text} onChange={e => patch(id, { text: e.target.value })} /></Field>
                        <Grid2>
                            <Field label={t('look.font')}><Select value={l.font} onChange={v => patch(id, { font: v })} options={[...new Set([l.font, ...BANNER_FONTS])].map(f => ({ value: f, label: f }))} /></Field>
                            <Field label={t('look.size')} hint={t('look.sizeHint')}><NumberInput value={l.size} min={12} max={400} onChange={v => patch(id, { size: Math.round(v) })} /></Field>
                            <Field label={t('look.align')}><Select value={l.align} onChange={v => patch(id, { align: v })} options={(['left', 'center', 'right'] as const).map(v => ({ value: v, label: t(`look.align_${v}`) }))} /></Field>
                            <Color label={t('look.color')} value={l.color} onChange={v => patch(id, { color: v })} />
                        </Grid2>
                        <Toggle checked={l.bold} onChange={v => patch(id, { bold: v })} label={t('look.bold')} hint={t('look.boldHint')} />
                    </>
                )}
                <Toggle checked={l.shadow} onChange={v => patch(id, { shadow: v })} label={t('look.shadow')} />
                <div className="flex flex-wrap gap-2">
                    <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => shift(id, 1)}><ArrowUp className="w-4 h-4" />{t('look.forward')}</button>
                    <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => shift(id, -1)}><ArrowDown className="w-4 h-4" />{t('look.backward')}</button>
                    <button type="button" className="ds-btn ds-btn--ghost ds-btn--sm" onClick={() => change(d => ({ ...d, layers: d.layers.filter(x => x.id !== id) }))}><Trash2 className="w-4 h-4" />{t('look.removeLayer')}</button>
                </div>
            </div>
        );
    };

    return (
        <div className="space-y-6">
            <input ref={file} type="file" accept="image/png,image/jpeg,image/webp" className="hidden" onChange={e => { const f = e.target.files?.[0]; e.target.value = ''; if (f) upload(f); }} />
            <Card title={t('look.title')} description={t('look.desc')} actions={<ConfirmButton label={t('look.remove')} confirm={t('look.removeConfirm')} onConfirm={() => { latest.current = null; set({ bannerDesign: null }); }} />}>
                <p className={labelClass}>{t('look.templates')}</p>
                {templates}
            </Card>

            {missing && <Notice tone="danger"><p>{t('look.missing')}</p></Notice>}

            <Card title={t('look.background')} description={t('look.backgroundDesc')}>
                <div className="space-y-4">
                    <Grid2>
                        <Field label={t('look.kind')}><Select value={b.kind} onChange={v => back({ kind: v })} options={(['color', 'gradient', 'image'] as const).map(v => ({ value: v, label: t(`look.kind_${v}`) }))} /></Field>
                        {b.kind === 'image'
                            ? <div className="flex items-end"><button type="button" className="ds-btn ds-btn--secondary" disabled={busy} onClick={() => pick('background')}><ImageUp className="w-4 h-4" />{busy ? t('general.uploading') : t(b.image ? 'look.changeImage' : 'general.upload')}</button></div>
                            : <Color label={t('look.color')} value={b.color} onChange={v => back({ color: v })} />}
                        {b.kind === 'gradient' && <Color label={t('look.color2')} value={b.color2} onChange={v => back({ color2: v })} />}
                        {b.kind === 'image' && b.image && (
                            <>
                                <Field label={t('look.focusX')}><Slider value={b.focusX} min={0} max={100} suffix="%" onChange={v => back({ focusX: v })} /></Field>
                                <Field label={t('look.focusY')} hint={t('look.focusHint')}><Slider value={b.focusY} min={0} max={100} suffix="%" onChange={v => back({ focusY: v })} /></Field>
                            </>
                        )}
                        <Field label={t('look.shade')} hint={t('look.shadeHint')}><Slider value={b.shade} min={0} max={90} suffix="%" onChange={v => back({ shade: v })} /></Field>
                    </Grid2>
                    {b.kind === 'image' && small && <Notice tone="warn"><p>{t('look.small')}</p></Notice>}
                </div>
            </Card>

            {/* Arrastrar con precisión pide una pantalla más ancha: en el teléfono se avisa y se ve el resultado. */}
            <div className="md:hidden"><Notice tone="info"><p>{t('look.phone')}</p></Notice></div>
            <div className="hidden md:block overflow-x-clip">
                <OverlayCanvasEditor
                    canvas={BANNER} elements={elements} selectedId={selected} onRectChange={onRect} onToggle={(id, enabled) => patch(id, { enabled })}
                    title={t('look.editor')} description={t('look.editorDesc')} selectedExtra={extra}
                    notice={outside ? <Notice tone="warn"><p>{t('look.outside')}</p></Notice> : undefined}
                    layersActions={(
                        <div className="flex flex-wrap gap-2 justify-end">
                            <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={full} onClick={() => add(textLayer(t('look.newText')))}><Plus className="w-4 h-4" />{t('look.text')}</button>
                            <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={full || busy} onClick={() => pick('layer')}><ImageUp className="w-4 h-4" />{busy ? t('general.uploading') : t('look.image')}</button>
                        </div>
                    )}
                >
                    <BannerCanvas design={design} onMissing={setMissing} />
                    {[SAFE.top, SAFE.bottom].map(y => <div key={y} className="absolute left-0 right-0 pointer-events-none" style={{ top: y, borderTop: '3px dashed rgba(255,255,255,.55)' }} />)}
                </OverlayCanvasEditor>
            </div>

            <Card title={t('look.preview')} description={t('look.previewDesc')}>
                <div className="grid grid-cols-1 xl:grid-cols-2 gap-6">
                    <div>
                        <p className={`mb-2 ${muted}`}>{t('look.previewLarge')}</p>
                        <div className="rounded-lg overflow-hidden"><ScaledCanvas {...BANNER}><BannerCanvas design={design} /></ScaledCanvas></div>
                    </div>
                    <div>
                        <p className={`mb-2 ${muted}`}>{t('look.previewSmall')}</p>
                        <div className="rounded-lg overflow-hidden"><ScaledCanvas width={BANNER.width} height={SAFE.bottom - SAFE.top}><div style={{ marginTop: -SAFE.top }}><BannerCanvas design={design} /></div></ScaledCanvas></div>
                    </div>
                </div>
            </Card>
        </div>
    );
}
