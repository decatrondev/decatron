import { useCallback, useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { RotateCcw, Save } from 'lucide-react';
import api from '../../../services/api';
import OverlayCanvasEditor from '../../../components/overlay-editor/OverlayCanvasEditor';
import type { Rect } from '../../../components/overlay-editor/OverlayCanvasEditor';
import { LinkRow, useOverlayStatus } from '../../../components/overlay-editor/OverlayLinks';
import { Card, Field, NumberInput, Select, Toggle, inputClass } from '../../../components/overlay-editor/ui';
import RankStage from '../../../components/sound-overlays/RankStage';
import { RANK_BLOCKS, RANK_PERIODS, RANK_SIZE, defaultRankDesign, demoRank, mergeRankDesign } from '../../../components/sound-overlays/model';
import type { RankBlockId, RankDesign, RankPeriod } from '../../../components/sound-overlays/model';
import { OverlaySkinCards } from './OverlaySkinCards';
import { Grid2, Notice, SubTabs } from './shared';

interface Form { period: RankPeriod; size: number; split: boolean; design: RankDesign }
type Section = 'link' | 'content' | 'editor' | 'style';

/** F8.1 — Overlay de OBS «Ranking»: enlaces, qué muestra, editor visual y estilo, con su propio Guardar. */
export function LiveRankOverlay() {
    const { t } = useTranslation('soundlibrary');
    const { status, loaded } = useOverlayStatus('/sound-library/overlays/rank/status');
    const [form, setForm] = useState<Form | null>(null);
    const [saved, setSaved] = useState('');
    const [channel, setChannel] = useState('');
    const [lang, setLang] = useState<'es' | 'en'>('es');
    const [section, setSection] = useState<Section>('link');
    const [demoEmpty, setDemoEmpty] = useState(false);
    const [saving, setSaving] = useState(false);
    const [failed, setFailed] = useState(false);
    const [msg, setMsg] = useState<{ ok: boolean; text: string } | null>(null);
    const { t: tl } = useTranslation('soundlibrary', { lng: lang });
    const stageT = useCallback((k: string) => tl(`overlays.stage.${k}`), [tl]);

    const load = useCallback(async () => {
        setFailed(false);
        try {
            const { data } = await api.get('/sound-library/overlays/rank');
            const f: Form = { period: data.settings.period, size: data.settings.size, split: data.settings.split, design: mergeRankDesign(data.settings.design) };
            setForm(f); setSaved(JSON.stringify(f)); setChannel(data.channel ?? ''); setLang(data.lang === 'en' ? 'en' : 'es');
        } catch { setFailed(true); }
    }, []);
    useEffect(() => { load(); }, [load]);

    const dirty = !!form && JSON.stringify(form) !== saved;
    useEffect(() => {
        if (!dirty) return;
        const warn = (e: BeforeUnloadEvent) => { e.preventDefault(); };
        window.addEventListener('beforeunload', warn);
        return () => window.removeEventListener('beforeunload', warn);
    }, [dirty]);

    const setDesign = useCallback((p: Partial<RankDesign>) => setForm(f => f && { ...f, design: { ...f.design, ...p } }), []);
    const patchBlock = useCallback((id: string, p: Partial<Rect> & { enabled?: boolean }) =>
        setForm(f => f && { ...f, design: { ...f.design, [id]: { ...f.design[id as RankBlockId], ...p } } }), []);

    const both = !!status.hasTwitch && !!status.hasKick;
    const demo = useMemo(() => form && demoRank({ period: form.period, size: form.size, split: form.split && both }, lang, demoEmpty), [form, both, lang, demoEmpty]);

    if (!form || !demo) return failed
        ? <Notice tone="danger">{t('overlays.loadFailed')} <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm ml-2" onClick={load}>{t('live.retry')}</button></Notice>
        : <p className="p-6 text-center text-ds-soft">{t('live.loading')}</p>;
    const d = form.design;

    const save = async () => {
        setSaving(true); setMsg(null);
        const sent = JSON.stringify(form);
        try {
            await api.put('/sound-library/overlays/rank', form);
            setSaved(sent);
            setMsg({ ok: true, text: t('overlays.saved') });
        } catch { setMsg({ ok: false, text: t('overlays.saveFailed') }); }
        setSaving(false);
    };
    const base = `${window.location.origin}/overlay/sounds-ranking?channel=${channel}`;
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

            {section === 'content' && (
                <Card title={t('overlays.rank.title')} description={t('overlays.rank.desc')}>
                    <div className="space-y-4">
                        <Grid2>
                            <Field label={t('overlays.rank.period')} hint={form.period === 'stream' ? t('overlays.rank.streamHint') : undefined}>
                                <Select<RankPeriod> value={form.period} onChange={v => setForm({ ...form, period: v })} options={RANK_PERIODS.map(p => ({ value: p, label: t(`page.rank.p.${p}`) }))} />
                            </Field>
                            <Field label={t('overlays.rank.size')} hint={t('overlays.rank.sizeHint')}><NumberInput value={form.size} {...RANK_SIZE} onChange={v => setForm({ ...form, size: Math.round(v) })} /></Field>
                            <Field label={t('overlays.rank.titleText')}><input className={inputClass} maxLength={80} value={d.titles.title} placeholder={stageT('rankTitle')} onChange={e => setDesign({ titles: { ...d.titles, title: e.target.value } })} /></Field>
                            <Field label={t('overlays.rank.emptyText')}><input className={inputClass} maxLength={80} value={d.titles.empty} placeholder={stageT('rankEmpty')} onChange={e => setDesign({ titles: { ...d.titles, empty: e.target.value } })} /></Field>
                        </Grid2>
                        {both && <Toggle checked={form.split} onChange={v => setForm({ ...form, split: v })} label={t('overlays.rank.split')} hint={t('overlays.rank.splitHint')} />}
                        <Toggle checked={d.empty === 'hide'} onChange={v => setDesign({ empty: v ? 'hide' : 'show' })} label={t('overlays.rank.hideEmpty')} />
                        {(['period', 'platform', 'count'] as const).map(k => <Toggle key={k} checked={d.show[k]} onChange={v => setDesign({ show: { ...d.show, [k]: v } })} label={t(`overlays.rank.show.${k}`)} />)}
                        <Toggle checked={d.animateChanges} onChange={v => setDesign({ animateChanges: v })} label={t('overlays.rank.animate')} hint={t('overlays.rank.animateHint')} />
                        <p className="text-xs 3xl:text-sm text-ds-soft">{t('overlays.rank.note')}</p>
                    </div>
                </Card>
            )}

            {/* El lienzo del editor es la vista previa en todas las secciones */}
            <OverlayCanvasEditor
                canvas={d.canvas}
                elements={RANK_BLOCKS.map(id => ({ id, label: t(`overlays.rank.blocks.${id}`), ...d[id] }))}
                onRectChange={patchBlock}
                onToggle={(id, enabled) => patchBlock(id, { enabled })}
                onCanvasChange={section === 'editor' ? canvas => setDesign({ canvas }) : undefined}
                title={t('overlays.preview')}
                description={t('overlays.previewDesc')}
                notice={<Toggle checked={demoEmpty} onChange={setDemoEmpty} label={t('overlays.rank.demoEmpty')} />}
                layersActions={
                    <button type="button" className="ds-btn ds-btn--ghost ds-btn--sm" onClick={() => { const b = defaultRankDesign(); setDesign({ canvas: b.canvas, title: b.title, list: b.list }); }}>
                        <RotateCcw className="w-4 h-4" />{t('overlays.resetPositions')}
                    </button>
                }
            >
                <RankStage state={demo} design={d} t={stageT} forceVisible />
            </OverlayCanvasEditor>

            {section === 'style' && <OverlaySkinCards skin={d} onChange={setDesign} />}
        </div>
    );
}
