import { useCallback, useEffect, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { RotateCcw, Save } from 'lucide-react';
import api from '../../../services/api';
import OverlayCanvasEditor from '../../../components/overlay-editor/OverlayCanvasEditor';
import { LinkRow, useOverlayStatus, type OverlayStatus } from '../../../components/overlay-editor/OverlayLinks';
import { Card } from '../../../components/overlay-editor/ui';
import type { OverlayBlock, OverlaySkin } from '../../../components/sound-overlays/model';
import type { StageT } from '../../../components/sound-overlays/stage';
import { OverlaySkinCards } from './OverlaySkinCards';
import { Notice, SubTabs } from './shared';

type Section = 'link' | 'content' | 'editor' | 'style';

/** Lo que cada overlay recibe para dibujar su contenido y su vista previa. */
export interface OverlayCtx<F> {
    form: F;
    set: (p: Partial<F>) => void;
    status: OverlayStatus;
    both: boolean;
    lang: 'es' | 'en';
    stageT: StageT;
}

interface Props<D extends OverlaySkin, F extends { design: D }> {
    kind: 'rank' | 'last' | 'board';
    /** Ruta de OBS, por ejemplo /overlay/sounds-ranking */
    path: string;
    blocks: string[];
    /** Elementos que no suben al frente al elegirlos (un fondo). */
    noRaise?: string[];
    /** Arma el formulario con lo guardado, completando los valores base. */
    parse: (settings: F) => F;
    defaults: () => D;
    content: (c: OverlayCtx<F>) => ReactNode;
    preview: (c: OverlayCtx<F>) => ReactNode;
    /** Encima de la vista previa. */
    previewNotice?: (c: OverlayCtx<F>) => ReactNode;
    linkNotice?: (c: OverlayCtx<F>) => ReactNode;
}

/** F8 — Panel de un overlay de OBS de la biblioteca: enlaces, qué muestra, editor visual y estilo, con su propio Guardar. */
export function LiveOverlayPanel<D extends OverlaySkin, F extends { design: D }>({ kind, path, blocks, noRaise, parse, defaults, content, preview, previewNotice, linkNotice }: Props<D, F>) {
    const { t } = useTranslation('soundlibrary');
    const { status, loaded } = useOverlayStatus(`/sound-library/overlays/${kind}/status`);
    const [form, setForm] = useState<F | null>(null);
    const [saved, setSaved] = useState('');
    const [channel, setChannel] = useState('');
    const [lang, setLang] = useState<'es' | 'en'>('es');
    const [section, setSection] = useState<Section>('link');
    const [saving, setSaving] = useState(false);
    const [failed, setFailed] = useState(false);
    const [msg, setMsg] = useState<{ ok: boolean; text: string } | null>(null);
    const { t: tl } = useTranslation('soundlibrary', { lng: lang });
    const stageT: StageT = useCallback((k, vars) => tl(`overlays.stage.${k}`, vars as Record<string, unknown>) as string, [tl]);

    const load = async () => {
        setFailed(false);
        try {
            const { data } = await api.get(`/sound-library/overlays/${kind}`);
            const f = parse(data.settings);
            setForm(f); setSaved(JSON.stringify(f)); setChannel(data.channel ?? ''); setLang(data.lang === 'en' ? 'en' : 'es');
        } catch { setFailed(true); }
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
    useEffect(() => { load(); }, [kind]);

    const dirty = !!form && JSON.stringify(form) !== saved;
    useEffect(() => {
        if (!dirty) return;
        const warn = (e: BeforeUnloadEvent) => { e.preventDefault(); };
        window.addEventListener('beforeunload', warn);
        return () => window.removeEventListener('beforeunload', warn);
    }, [dirty]);

    const set = useCallback((p: Partial<F>) => setForm(f => f && { ...f, ...p }), []);
    const setDesign = useCallback((p: Partial<D>) => setForm(f => f && { ...f, design: { ...f.design, ...p } }), []);
    const patchBlock = useCallback((id: string, p: Partial<OverlayBlock>) =>
        setForm(f => f && { ...f, design: { ...f.design, [id]: { ...(f.design as unknown as Record<string, OverlayBlock>)[id], ...p } } }), []);

    if (!form) return failed
        ? <Notice tone="danger">{t('overlays.loadFailed')} <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm ml-2" onClick={load}>{t('live.retry')}</button></Notice>
        : <p className="p-6 text-center text-ds-soft">{t('live.loading')}</p>;

    const save = async () => {
        setSaving(true); setMsg(null);
        const sent = JSON.stringify(form);
        try {
            await api.put(`/sound-library/overlays/${kind}`, form);
            setSaved(sent);
            setMsg({ ok: true, text: t('overlays.saved') });
        } catch { setMsg({ ok: false, text: t('overlays.saveFailed') }); }
        setSaving(false);
    };
    const d = form.design;
    const at = (x: D, id: string) => (x as unknown as Record<string, OverlayBlock>)[id];
    const both = !!status.hasTwitch && !!status.hasKick;
    const ctx: OverlayCtx<F> = { form, set, status, both, lang, stageT };
    const base = `${window.location.origin}${path}?channel=${channel}`;
    const link = { copyLabel: t('common.copy'), copiedLabel: t('common.copied'), loaded };

    return (
        <div className="space-y-6">
            <div className="bg-ds-surface rounded-lg border border-ds-border p-4 flex flex-wrap items-center justify-between gap-3">
                <SubTabs<Section> items={(['link', 'content', 'editor', 'style'] as Section[]).map(id => ({ id, label: t(`overlays.sections.${id}`) }))} value={section} onChange={setSection} />
                <div className="flex flex-wrap items-center gap-3">
                    {dirty && <span className="text-sm 3xl:text-base font-semibold text-ds-warn">{t('live.unsaved')}</span>}
                    <button type="button" onClick={save} disabled={!dirty || saving} className="ds-btn ds-btn--primary ds-btn--sm"><Save className="w-4 h-4" />{saving ? t('live.saving') : t('overlays.save')}</button>
                </div>
            </div>
            {msg && !(msg.ok && dirty) && <Notice tone={msg.ok ? 'ok' : 'danger'}>{msg.text}</Notice>}
            {loaded && linkNotice?.(ctx)}

            {section === 'link' && (
                <Card title={t('overlays.linkTitle')} description={t('overlays.linkDesc')}>
                    <div className="space-y-4">
                        <LinkRow url={base} name={both ? t('obs.link.all') : undefined} recommended={both} connected={both ? status.all > 0 : status.total > 0} {...link} />
                        {both && <LinkRow url={`${base}&source=twitch`} name={t('obs.link.twitch')} connected={status.twitch > 0} {...link} />}
                        {both && <LinkRow url={`${base}&source=kick`} name={t('obs.link.kick')} connected={status.kick > 0} {...link} />}
                    </div>
                    <ol className="list-decimal pl-5 mt-4 space-y-1 text-sm 3xl:text-base text-ds-soft">
                        <li>{t('overlays.step1')}</li>
                        <li>{t('overlays.step2', { width: d.canvas.width, height: d.canvas.height })}</li>
                        <li>{t('overlays.step3')}</li>
                    </ol>
                </Card>
            )}
            {section === 'content' && content(ctx)}

            {/* El lienzo del editor es la vista previa en todas las secciones */}
            <OverlayCanvasEditor
                canvas={d.canvas}
                elements={blocks.map(id => ({ id, label: t(`overlays.${kind}.blocks.${id}`), ...at(d, id) }))}
                noRaise={noRaise}
                initialSelected={blocks.find(id => !noRaise?.includes(id))}
                onRectChange={patchBlock}
                onToggle={(id, enabled) => patchBlock(id, { enabled })}
                onCanvasChange={section === 'editor' ? canvas => setDesign({ canvas } as Partial<D>) : undefined}
                title={t('overlays.preview')}
                description={t('overlays.previewDesc')}
                notice={previewNotice?.(ctx)}
                layersActions={
                    <button type="button" className="ds-btn ds-btn--ghost ds-btn--sm !h-auto !whitespace-normal text-left" onClick={() => {
                        const b = defaults();
                        setDesign({ canvas: b.canvas, ...Object.fromEntries(blocks.map(id => [id, at(b, id)])) } as Partial<D>);
                    }}>
                        <RotateCcw className="w-4 h-4" />{t('overlays.resetPositions')}
                    </button>
                }
            >
                {preview(ctx)}
            </OverlayCanvasEditor>

            {section === 'style' && <OverlaySkinCards skin={d} onChange={p => setDesign(p as Partial<D>)} />}
        </div>
    );
}
