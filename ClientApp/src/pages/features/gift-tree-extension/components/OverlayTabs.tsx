// Árbol de regalos — pestañas del overlay de OBS (A6), una por tema como en Giveaway y Song Request: Enlace, Editor, Tema,
// Texto, Animaciones y Sonido. Todo se guarda en settings.overlay y lo dibuja GiftTreeStage, el mismo componente de OBS.
// El QR y la marca se prenden con los interruptores de Promoción (showQrOnOverlay / showBrandOnOverlay): el ojo de sus
// bloques en el Editor es ese mismo ajuste.
import { useCallback, useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Play, RotateCcw } from 'lucide-react';
import api from '../../../../services/api';
import OverlayCanvasEditor from '../../../../components/overlay-editor/OverlayCanvasEditor';
import type { EditorElement, Rect } from '../../../../components/overlay-editor/OverlayCanvasEditor';
import { Card, Field, NumberInput, Slider, Select, ColorField, Toggle, ScaledCanvas, CHECKER_BG, inputClass } from '../../../../components/overlay-editor/ui';
import { LinkRow, Warning, useOverlayStatus } from '../../../../components/overlay-editor/OverlayLinks';
import { ShowHideCard } from '../../../../components/music-overlay/DesignTabs';
import { THEME_PRESETS } from '../../../../components/music-overlay/presets';
import GiftTreeStage, { type OverlayT } from '../../../../components/gift-tree/overlay/GiftTreeStage';
import { BLOCKS, FONT_FAMILIES, OVERLAY_CANVAS, demoAlert, demoSnapshot, openingPhases } from '../../../../components/gift-tree/overlay/model';
import type {
    AlertKind, AlertStyle, BlockId, GiftTreeAlert, GiftTreeOverlayAppearance, OpenAlert, OpenStage, OpeningLayout, OpeningStyle, SceneMode, SceneStyle, TextShadow,
} from '../../../../components/gift-tree/overlay/model';
import type { GiftTreeCfg } from '../hooks/useGiftTreeConfig';
import type { TabId } from '../types';
import { playDrop, playGoal, playOpen, playStar } from '../../../../components/gift-tree/overlay/sounds';

interface Props { cfg: GiftTreeCfg }
type PreviewKind = 'blocks' | 'gift' | 'open' | 'star' | 'goal';
const PREVIEWS: PreviewKind[] = ['blocks', 'gift', 'open', 'star', 'goal'];

function useStageT(): { t: OverlayT; language: 'es' | 'en' } {
    const { t: tr, i18n } = useTranslation('gifttree');
    const t: OverlayT = useCallback((key, vars) => key.startsWith('decoration.')
        ? tr(`catalog.decorations.${key.slice(11)}`)
        : tr(`overlay.stage.${key}`, vars), [tr]);
    return { t, language: i18n.language?.startsWith('en') ? 'en' : 'es' };
}

function usePatch(cfg: GiftTreeCfg) {
    return useCallback((patch: Partial<GiftTreeOverlayAppearance>) => cfg.updateSettings({ overlay: { ...cfg.settings.overlay, ...patch } }), [cfg]);
}

/** La foto de ejemplo con el árbol, la escena y los ajustes que el streamer está editando. */
function useDemo(cfg: GiftTreeCfg, language: 'es' | 'en') {
    const ev = cfg.event!;
    const st = cfg.settings;
    return useMemo(() => demoSnapshot(st.overlay, {
        scene: ev.scene, tree: ev.treeVariant, language, publicUrl: cfg.server!.publicUrl, showQr: st.showQrOnOverlay,
        showBrand: st.showBrandOnOverlay, starEnabled: ev.starEnabled, display: cfg.server!.channel,
    }), [st.overlay, st.showQrOnOverlay, st.showBrandOnOverlay, ev.scene, ev.treeVariant, ev.starEnabled, language, cfg.server]);
}

/** Qué se ve en la vista previa: un aviso o la apertura de ejemplo (la apertura se puede repetir). */
function usePreviewState(kind: PreviewKind, language: 'es' | 'en', style?: OpeningStyle) {
    const [stage, setStage] = useState<OpenStage>('opened');
    const [run, setRun] = useState(0);
    const ph = style ? openingPhases(style) : { shake: 1600, burst: 700 };
    useEffect(() => {
        if (kind !== 'open' || run === 0) return;
        setStage(ph.shake ? 'waiting' : ph.burst ? 'burst' : 'opened');
        const a = window.setTimeout(() => setStage(ph.burst ? 'burst' : 'opened'), ph.shake);
        const b = window.setTimeout(() => setStage('opened'), ph.shake + (ph.burst ? ph.burst + 150 : 0));
        return () => { window.clearTimeout(a); window.clearTimeout(b); };
    }, [kind, run, ph.shake, ph.burst]);
    const alert = kind === 'gift' || kind === 'star' || kind === 'goal' ? demoAlert(kind, language) as GiftTreeAlert : null;
    const opening = kind === 'open' ? demoAlert('open', language) as OpenAlert : null;
    return { alert, opening, stage: kind === 'open' ? stage : 'opened' as OpenStage, replay: () => setRun(n => n + 1) };
}

function PreviewPicker({ kind, onPick, onReplay, only }: { kind: PreviewKind; onPick: (k: PreviewKind) => void; onReplay?: () => void; only?: boolean }) {
    const { t } = useTranslation('gifttree');
    return (
        <div className="flex flex-wrap items-center gap-2">
            {!only && PREVIEWS.map(k => (
                <button key={k} onClick={() => onPick(k)} className={kind === k ? 'ds-btn ds-btn--primary ds-btn--sm' : 'ds-btn ds-btn--secondary ds-btn--sm'}>{t(`overlay.preview.${k}`)}</button>
            ))}
            {kind === 'open' && onReplay && (
                <button onClick={onReplay} className="ds-btn ds-btn--secondary ds-btn--sm inline-flex items-center gap-1.5"><RotateCcw className="w-4 h-4" />{t('overlay.preview.replay')}</button>
            )}
        </div>
    );
}

/** Vista previa del overlay (el mismo componente de OBS con datos de ejemplo) para las pestañas de estilo. */
function Preview({ cfg, initial = 'open', kind: forced }: Props & { initial?: PreviewKind; kind?: PreviewKind }) {
    const { t } = useTranslation('gifttree');
    const { t: st, language } = useStageT();
    const [own, setKind] = useState<PreviewKind>(initial);
    const kind = forced ?? own;
    const snapshot = useDemo(cfg, language);
    const p = usePreviewState(kind, language, cfg.settings.overlay.openingStyle);
    return (
        <Card title={t('overlay.preview.title')} description={t('overlay.preview.description')}>
            <div className="space-y-3">
                {forced ? (kind === 'open' && <PreviewPicker kind={kind} onPick={() => undefined} onReplay={p.replay} only />) : <PreviewPicker kind={kind} onPick={setKind} onReplay={p.replay} />}
                <ScaledCanvas width={OVERLAY_CANVAS.width} height={OVERLAY_CANVAS.height} background={CHECKER_BG}>
                    <GiftTreeStage snapshot={snapshot} t={st} alert={p.alert} opening={p.opening} openStage={p.stage} showAllBlocks={kind === 'blocks'} />
                </ScaledCanvas>
            </div>
        </Card>
    );
}

// ─────────────────────────────── Enlace ───────────────────────────────

export function OverlayLinkTab({ cfg, onNavigate }: Props & { onNavigate: (t: TabId) => void }) {
    const { t } = useTranslation('gifttree');
    const { status, loaded } = useOverlayStatus('/gift-tree/overlay-status');
    const [msg, setMsg] = useState<{ ok: boolean; text: string } | null>(null);
    const [busy, setBusy] = useState<string | null>(null);
    const key = status.overlayKey ?? cfg.server!.channel;
    const url = `${window.location.origin}/overlay/gift-tree?channel=${key}`;

    const simulate = async (kind: 'gift' | 'open' | 'star' | 'goal') => {
        setBusy(kind);
        setMsg(null);
        try {
            await api.post('/gift-tree/overlay-simulate', { kind });
            setMsg({ ok: true, text: status.total > 0 ? t('overlay.link.simSent') : t('overlay.link.simSentNoObs') });
        } catch (err: unknown) {
            const code = (err as { response?: { data?: { error?: string } } })?.response?.data?.error ?? '';
            setMsg({ ok: false, text: code === 'too_fast' ? t('overlay.link.simTooFast') : t('overlay.link.simFailed') });
        } finally {
            setBusy(null);
        }
    };

    return (
        <div className="space-y-6">
            <Card title={t('overlay.link.title')} description={t('overlay.link.description')}>
                <LinkRow url={url} connected={status.total > 0} loaded={loaded} copyLabel={t('common.copy')} copiedLabel={t('common.copied')} />
                <ul className="mt-4 list-disc pl-5 space-y-1 text-sm 3xl:text-base text-ds-soft">
                    <li>{t('overlay.link.step1')}</li>
                    <li>{t('overlay.link.step2')}</li>
                    <li>{t('overlay.link.step3')}</li>
                </ul>
                {status.warnings.includes('repeated') && <Warning title={t('overlay.link.warnRepTitle')} text={t('overlay.link.warnRep')} />}
            </Card>

            <Card title={t('overlay.link.testTitle')} description={t('overlay.link.testDescription')}>
                <div className="flex flex-wrap items-center gap-2">
                    {(['gift', 'open', 'star', 'goal'] as const).map(k => (
                        <button key={k} onClick={() => simulate(k)} disabled={busy !== null} className="ds-btn ds-btn--secondary ds-btn--sm inline-flex items-center gap-1.5">
                            <Play className="w-4 h-4" />{t(`overlay.link.sim_${k}`)}
                        </button>
                    ))}
                </div>
                {msg && <p className={`mt-3 text-sm 3xl:text-base ${msg.ok ? 'text-ds-soft' : 'text-ds-danger'}`}>{msg.text}</p>}
                <p className="mt-3 text-xs 3xl:text-sm text-ds-soft">
                    {t('overlay.link.testVoice')}{' '}
                    <button className="underline font-bold text-ds-accent-text" onClick={() => onNavigate('voice')}>{t('tabs.voice')}</button>
                </p>
            </Card>

            <Preview cfg={cfg} />
        </div>
    );
}

// ─────────────────────────────── Editor ───────────────────────────────

export function OverlayEditorTab({ cfg, onNavigate }: Props & { onNavigate?: (t: TabId) => void }) {
    const { t } = useTranslation('gifttree');
    const { t: st, language } = useStageT();
    const a = cfg.settings.overlay;
    const [kind, setKind] = useState<PreviewKind>('blocks');
    const snapshot = useDemo(cfg, language);
    const p = usePreviewState(kind, language, a.openingStyle);

    const isOn = (id: BlockId) => id === 'qr' ? cfg.settings.showQrOnOverlay : id === 'brand' ? cfg.settings.showBrandOnOverlay : a[id].enabled;
    const elements: EditorElement[] = BLOCKS.map(id => ({
        id, label: t(`overlay.blocks.${id}`), enabled: isOn(id), x: a[id].x, y: a[id].y, width: a[id].width, height: a[id].height, toggleable: true,
        zIndex: id === 'scene' ? 5 : id === 'opening' ? 20 : 10,
    }));
    const patchBlock = (id: string, patch: Partial<Rect>) =>
        cfg.updateSettings({ overlay: { ...a, [id]: { ...a[id as BlockId], ...patch } } });
    const toggle = (id: string, enabled: boolean) => {
        if (id === 'qr') cfg.updateSettings({ showQrOnOverlay: enabled });
        else if (id === 'brand') cfg.updateSettings({ showBrandOnOverlay: enabled });
        else cfg.updateSettings({ overlay: { ...a, [id]: { ...a[id as BlockId], enabled } } });
    };

    return (
        <div className="space-y-4">
            <PreviewPicker kind={kind} onPick={setKind} onReplay={p.replay} />
            <OverlayCanvasEditor
                canvas={OVERLAY_CANVAS}
                elements={elements}
                onRectChange={(id, r) => patchBlock(id, r)}
                onToggle={toggle}
                noRaise={['scene']}
                title={t('overlay.editor.title')}
                description={t('overlay.editor.description')}
                selectedExtra={id => id === 'scene' ? (
                    <Field label={t('overlay.scene.mode')}>
                        <Select<SceneMode> value={a.sceneStyle.mode} onChange={v => cfg.updateSettings({ overlay: { ...a, sceneStyle: { ...a.sceneStyle, mode: v } } })}
                            options={SCENE_MODES.map(m => ({ value: m, label: t(`overlay.scene.modes.${m}`) }))} />
                        <button className="mt-2 text-xs 3xl:text-sm underline font-bold text-ds-accent-text" onClick={() => onNavigate?.('obsScene')}>{t('overlay.scene.more')}</button>
                    </Field>
                ) : id === 'qr' || id === 'brand' ? <p className="text-xs 3xl:text-sm text-ds-soft">{t(`overlay.editor.${id}Hint`)}</p> : null}
            >
                <GiftTreeStage snapshot={snapshot} t={st} alert={p.alert} opening={p.opening} openStage={p.stage} showAllBlocks={kind === 'blocks'} />
            </OverlayCanvasEditor>
        </div>
    );
}

// ─────────────────────────────── Escena ───────────────────────────────

const SCENE_MODES: SceneMode[] = ['full', 'tree', 'snow'];

export function OverlaySceneTab({ cfg }: Props) {
    const { t } = useTranslation('gifttree');
    const a = cfg.settings.overlay;
    const patch = usePatch(cfg);
    const sc = a.sceneStyle;
    const set = (p: Partial<SceneStyle>) => patch({ sceneStyle: { ...sc, ...p } });
    return (
        <div className="space-y-6">
            <Preview cfg={cfg} initial="gift" />
            <Card title={t('overlay.scene.mode')} description={t('overlay.scene.modeHint')}>
                <div className="grid grid-cols-1 md:grid-cols-3 gap-3">
                    {SCENE_MODES.map(m => (
                        <button key={m} onClick={() => set({ mode: m })}
                            className={`text-left p-4 rounded-lg border transition-all ${sc.mode === m ? 'border-ds-accent bg-ds-accent/10' : 'border-ds-border hover:border-ds-accent'}`}>
                            <p className="text-sm 3xl:text-base font-bold text-ds-text">{t(`overlay.scene.modes.${m}`)}</p>
                            <p className="text-xs 3xl:text-sm text-ds-soft mt-1">{t(`overlay.scene.modeHints.${m}`)}</p>
                        </button>
                    ))}
                </div>
            </Card>
            <Card title={t('overlay.scene.showTitle')} description={t('overlay.scene.showHint')}>
                <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
                    <Toggle checked={sc.showUnder} onChange={v => set({ showUnder: v })} label={t('overlay.scene.showUnder')} />
                    <Toggle checked={sc.showRoom} onChange={v => set({ showRoom: v })} label={t('overlay.scene.showRoom')} hint={t('overlay.scene.showRoomHint')} />
                    <Toggle checked={sc.showSack} onChange={v => set({ showSack: v })} label={t('overlay.scene.showSack')} hint={t('overlay.scene.showSackHint')} />
                    <Toggle checked={sc.showDecorations} onChange={v => set({ showDecorations: v })} label={t('overlay.scene.showDecorations')} hint={t('overlay.scene.showDecorationsHint')} />
                </div>
            </Card>
            {sc.mode === 'snow' && (
                <Card title={t('overlay.scene.snowTitle')} description={t('overlay.scene.snowHint')}>
                    <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
                        <Toggle checked={sc.snowGround} onChange={v => set({ snowGround: v })} label={t('overlay.scene.snowGround')} />
                        <ColorField label={t('overlay.scene.groundColor')} value={sc.groundColor} onChange={v => set({ groundColor: v })} />
                        <Toggle checked={sc.snowfall} onChange={v => set({ snowfall: v })} label={t('overlay.scene.snowfall')} />
                        <ColorField label={t('overlay.scene.snowColor')} value={sc.snowColor} onChange={v => set({ snowColor: v })} />
                        <Field label={t('overlay.scene.snowDensity')}><Slider value={sc.snowDensity} min={10} max={200} step={5} onChange={v => set({ snowDensity: v })} /></Field>
                        <div />
                        <Toggle checked={sc.lights} onChange={v => set({ lights: v })} label={t('overlay.scene.lights')} />
                        <div />
                        <Toggle checked={sc.glow} onChange={v => set({ glow: v })} label={t('overlay.scene.glow')} hint={t('overlay.scene.glowHint')} />
                        <ColorField label={t('overlay.scene.glowColor')} value={sc.glowColor} onChange={v => set({ glowColor: v })} />
                    </div>
                </Card>
            )}
        </div>
    );
}

// ─────────────────────────────── Avisos ───────────────────────────────

const ALERT_KINDS: AlertKind[] = ['gift', 'star', 'goal'];

export function OverlayAlertsTab({ cfg }: Props) {
    const { t } = useTranslation('gifttree');
    const a = cfg.settings.overlay;
    const patch = usePatch(cfg);
    const [kind, setKind] = useState<AlertKind>('gift');
    const key = `${kind}Alert` as const;
    const st = a[key];
    const set = (p: Partial<AlertStyle>) => patch({ [key]: { ...st, ...p } } as Partial<GiftTreeOverlayAppearance>);
    return (
        <div className="space-y-6">
            <div className="flex flex-wrap items-center gap-2">
                {ALERT_KINDS.map(k => (
                    <button key={k} onClick={() => setKind(k)} className={kind === k ? 'ds-btn ds-btn--primary ds-btn--sm' : 'ds-btn ds-btn--secondary ds-btn--sm'}>{t(`overlay.preview.${k}`)}</button>
                ))}
            </div>
            <Preview cfg={cfg} kind={kind} />
            <Card title={t(`overlay.alerts.title_${kind}`)} description={t(`overlay.alerts.hint_${kind}`)}>
                <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
                    <Toggle checked={st.enabled} onChange={v => set({ enabled: v })} label={t('overlay.alerts.enabled')} hint={t('overlay.alerts.enabledHint')} />
                    {kind === 'gift' ? (
                        <Field label={t('overlay.alerts.minUsd')} hint={t('overlay.alerts.minUsdHint')}>
                            <NumberInput value={st.minUsd} onChange={v => set({ minUsd: v })} min={0} max={10000} step={0.5} />
                        </Field>
                    ) : <div />}
                    <Field label={t('overlay.alerts.titleField')} hint={t(`overlay.alerts.vars_${kind}`)}>
                        <input className={inputClass} maxLength={80} value={st.title} placeholder={t(`overlay.stage.${kind === 'gift' ? 'alertTitle' : `${kind}Title`}`)} onChange={e => set({ title: e.target.value })} />
                    </Field>
                    <Field label={t('overlay.alerts.layout')} hint={t('overlay.alerts.layoutHint')}>
                        <Select<AlertStyle['layout']> value={st.layout} onChange={v => set({ layout: v })}
                            options={(['row', 'column'] as const).map(x => ({ value: x, label: t(`overlay.alerts.layouts.${x}`) }))} />
                    </Field>
                </div>
            </Card>
            <Card title={t('overlay.alerts.dataTitle')}>
                <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
                    <Toggle checked={st.showName} onChange={v => set({ showName: v })} label={t(kind === 'goal' ? 'overlay.alerts.showDecoration' : 'overlay.alerts.showName')} />
                    <Toggle checked={st.showAmount} onChange={v => set({ showAmount: v })} label={t(kind === 'goal' ? 'overlay.alerts.showCount' : 'overlay.alerts.showAmount')} />
                    {kind === 'gift' && <Toggle checked={st.showDay} onChange={v => set({ showDay: v })} label={t('overlay.alerts.showDay')} />}
                    {kind !== 'goal' && <Toggle checked={st.showAvatar} onChange={v => set({ showAvatar: v })} label={t('overlay.alerts.showAvatar')} hint={t('overlay.alerts.showAvatarHint')} />}
                </div>
            </Card>
            <Card title={t('overlay.alerts.sizesTitle')}>
                <div className="grid grid-cols-1 md:grid-cols-3 gap-4">
                    <Field label={t('overlay.alerts.iconSize')} hint={t('overlay.alerts.iconSizeHint')}><Slider value={st.iconSize} min={0} max={400} step={5} onChange={v => set({ iconSize: v })} suffix="px" /></Field>
                    <Field label={t('overlay.alerts.titleSize')}><Slider value={st.titleSize} min={12} max={80} onChange={v => set({ titleSize: v })} suffix="px" /></Field>
                    <Field label={t('overlay.alerts.nameSize')}><Slider value={st.nameSize} min={16} max={120} onChange={v => set({ nameSize: v })} suffix="px" /></Field>
                </div>
            </Card>
        </div>
    );
}

// ─────────────────────────────── Apertura ───────────────────────────────

const OPENING_LAYOUTS: OpeningLayout[] = ['side', 'top', 'message', 'drawing'];

export function OverlayOpeningTab({ cfg }: Props) {
    const { t } = useTranslation('gifttree');
    const a = cfg.settings.overlay;
    const patch = usePatch(cfg);
    const op = a.openingStyle;
    const set = (p: Partial<OpeningStyle>) => patch({ openingStyle: { ...op, ...p } });
    return (
        <div className="space-y-6">
            <Preview cfg={cfg} kind="open" />
            <Card title={t('overlay.opening.phasesTitle')} description={t('overlay.opening.phasesHint')}>
                <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
                    <Toggle checked={op.shakeEnabled} onChange={v => set({ shakeEnabled: v })} label={t('overlay.opening.shake')} />
                    <Field label={t('overlay.opening.shakeMs')}><Slider value={op.shakeMs} min={300} max={8000} step={100} onChange={v => set({ shakeMs: v })} suffix=" ms" /></Field>
                    <Toggle checked={op.burstEnabled} onChange={v => set({ burstEnabled: v })} label={t('overlay.opening.burst')} />
                    <Field label={t('overlay.opening.burstMs')}><Slider value={op.burstMs} min={200} max={3000} step={50} onChange={v => set({ burstMs: v })} suffix=" ms" /></Field>
                    <Field label={t('overlay.opening.boxSize')} hint={t('overlay.opening.boxSizeHint')}><Slider value={op.boxSize} min={15} max={80} onChange={v => set({ boxSize: v })} suffix="%" /></Field>
                    <Field label={t('overlay.opening.waitingText')} hint={t('overlay.opening.vars')}>
                        <input className={inputClass} maxLength={80} value={op.waitingText} placeholder={t('overlay.stage.openingFrom', { name: '{username}' })} onChange={e => set({ waitingText: e.target.value })} />
                    </Field>
                </div>
            </Card>
            <Card title={t('overlay.opening.layoutTitle')} description={t('overlay.opening.layoutHint')}>
                <div className="grid grid-cols-2 md:grid-cols-4 gap-3 mb-4">
                    {OPENING_LAYOUTS.map(l => (
                        <button key={l} onClick={() => set({ layout: l })}
                            className={`text-left p-3 rounded-lg border transition-all ${op.layout === l ? 'border-ds-accent bg-ds-accent/10' : 'border-ds-border hover:border-ds-accent'}`}>
                            <p className="text-sm 3xl:text-base font-bold text-ds-text">{t(`overlay.opening.layouts.${l}`)}</p>
                        </button>
                    ))}
                </div>
                <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
                    <Field label={t('overlay.opening.title')} hint={t('overlay.opening.vars')}>
                        <input className={inputClass} maxLength={80} value={op.title} placeholder={t('overlay.stage.openingTitle')} onChange={e => set({ title: e.target.value })} />
                    </Field>
                    <div className="pt-5">
                        <Toggle checked={op.messageSize === 0} onChange={v => set({ messageSize: v ? 0 : 36 })} label={t('overlay.opening.messageAuto')} hint={t('overlay.opening.messageAutoHint')} />
                    </div>
                    {op.messageSize > 0 && <Field label={t('overlay.opening.messageSize')}><Slider value={op.messageSize} min={16} max={96} onChange={v => set({ messageSize: v })} suffix="px" /></Field>}
                    <Field label={t('overlay.opening.drawingSize')} hint={t('overlay.opening.drawingSizeHint')}><Slider value={op.drawingSize} min={20} max={80} onChange={v => set({ drawingSize: v })} suffix="%" /></Field>
                    <Field label={t('overlay.opening.iconSize')} hint={t('overlay.alerts.iconSizeHint')}><Slider value={op.iconSize} min={0} max={300} step={5} onChange={v => set({ iconSize: v })} suffix="px" /></Field>
                    <Field label={t('overlay.alerts.titleSize')}><Slider value={op.titleSize} min={12} max={80} onChange={v => set({ titleSize: v })} suffix="px" /></Field>
                    <Field label={t('overlay.alerts.nameSize')}><Slider value={op.nameSize} min={16} max={120} onChange={v => set({ nameSize: v })} suffix="px" /></Field>
                </div>
            </Card>
            <Card title={t('overlay.alerts.dataTitle')}>
                <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
                    <Toggle checked={op.showName} onChange={v => set({ showName: v })} label={t('overlay.alerts.showName')} />
                    <Toggle checked={op.showAmount} onChange={v => set({ showAmount: v })} label={t('overlay.alerts.showAmount')} />
                    <Toggle checked={op.showDay} onChange={v => set({ showDay: v })} label={t('overlay.alerts.showDay')} />
                    <Toggle checked={op.showAvatar} onChange={v => set({ showAvatar: v })} label={t('overlay.alerts.showAvatar')} hint={t('overlay.alerts.showAvatarHint')} />
                </div>
            </Card>
        </div>
    );
}

// ─────────────────────────────── Tema ───────────────────────────────

export function OverlayThemeTab({ cfg }: Props) {
    const { t: to } = useTranslation('overlays');
    const { t: tg } = useTranslation('gifttree');
    const a = cfg.settings.overlay;
    const patch = usePatch(cfg);
    const setTheme = (p: Partial<GiftTreeOverlayAppearance['theme']>) => patch({ theme: { ...a.theme, ...p } });
    return (
        <div className="space-y-6">
            <Preview cfg={cfg} />
            <Card title={to('musicOverlay.theme.presetsTitle')} description={to('musicOverlay.theme.presetsDescription')}>
                <div className="grid grid-cols-2 sm:grid-cols-3 lg:grid-cols-4 gap-3">
                    {THEME_PRESETS.map(p => (
                        <button key={p.id}
                            onClick={() => patch({ theme: { ...a.theme, ...p.theme }, font: p.font, textColor: p.primary, secondaryColor: p.secondary, textShadow: p.shadow })}
                            className="text-left p-3 rounded-lg border border-ds-border hover:border-ds-accent transition-all">
                            <div className="flex h-8 rounded-lg overflow-hidden mb-2 border border-ds-border/10">
                                {p.swatch.map((c, i) => <span key={i} className="flex-1" style={{ background: c === '#00000000' ? 'repeating-conic-gradient(#e5e7eb 0% 25%, #fff 0% 50%) 50% / 10px 10px' : c }} />)}
                            </div>
                            <p className="text-sm 3xl:text-base font-bold text-ds-text" style={{ fontFamily: `'${p.font}', system-ui` }}>{to(`musicOverlay.theme.presets.${p.id}`)}</p>
                        </button>
                    ))}
                </div>
            </Card>
            <Card title={to('musicOverlay.theme.panelTitle')}>
                <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
                    <ColorField label={to('musicOverlay.theme.panelBackground')} value={a.theme.panelBackground} onChange={v => setTheme({ panelBackground: v })} />
                    <ColorField label={to('musicOverlay.theme.panelBorder')} value={a.theme.panelBorderColor} onChange={v => setTheme({ panelBorderColor: v })} />
                    <Field label={to('musicOverlay.theme.borderWidth')}><Slider value={a.theme.panelBorderWidth} min={0} max={8} onChange={v => setTheme({ panelBorderWidth: v })} suffix="px" /></Field>
                    <Field label={to('musicOverlay.theme.radius')}><Slider value={a.theme.panelRadius} min={0} max={80} onChange={v => setTheme({ panelRadius: v })} suffix="px" /></Field>
                    <Field label={to('musicOverlay.theme.blur')} hint={to('musicOverlay.theme.blurHint')}><Slider value={a.theme.panelBlur} min={0} max={30} onChange={v => setTheme({ panelBlur: v })} suffix="px" /></Field>
                    <ColorField label={to('musicOverlay.theme.accent')} value={a.theme.accent} onChange={v => setTheme({ accent: v })} hint={tg('overlay.theme.accentHint')} />
                    <div className="pt-5"><Toggle checked={a.theme.panelShadow} onChange={v => setTheme({ panelShadow: v })} label={to('musicOverlay.theme.shadow')} /></div>
                </div>
            </Card>
        </div>
    );
}

// ─────────────────────────────── Texto ───────────────────────────────

export function OverlayTextTab({ cfg }: Props) {
    const { t: to } = useTranslation('overlays');
    const { t: tg } = useTranslation('gifttree');
    const a = cfg.settings.overlay;
    const patch = usePatch(cfg);
    return (
        <div className="space-y-6">
            <Preview cfg={cfg} />
            <Card title={tg('overlay.text.typo')} description={tg('overlay.text.typoHint')}>
                <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
                    <Field label={to('musicOverlay.typography.font')}>
                        <Select value={a.font} onChange={v => patch({ font: v })} options={FONT_FAMILIES.map(f => ({ value: f, label: f }))} />
                    </Field>
                    <Field label={to('musicOverlay.typography.shadow')}>
                        <Select<TextShadow> value={a.textShadow} onChange={v => patch({ textShadow: v })}
                            options={(['none', 'soft', 'strong', 'glow'] as TextShadow[]).map(x => ({ value: x, label: to(`musicOverlay.typography.shadows.${x}`) }))} />
                    </Field>
                    <ColorField label={tg('overlay.text.textColor')} value={a.textColor} onChange={v => patch({ textColor: v })} />
                    <ColorField label={tg('overlay.text.text2Color')} value={a.secondaryColor} onChange={v => patch({ secondaryColor: v })} hint={tg('overlay.text.text2Hint')} />
                </div>
            </Card>
            <Card title={tg('overlay.text.titles')} description={tg('overlay.text.titlesHint')}>
                <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
                    <Field label={tg('overlay.text.qrCaption')}>
                        <input className={inputClass} maxLength={80} value={a.qrCaption} placeholder={tg('overlay.stage.qrCaption')} onChange={e => patch({ qrCaption: e.target.value })} />
                    </Field>
                </div>
            </Card>
        </div>
    );
}

// ─────────────────────────────── Animaciones ───────────────────────────────

export function OverlayAnimationsTab({ cfg, onNavigate }: Props & { onNavigate: (t: TabId) => void }) {
    const { t: to } = useTranslation('overlays');
    const { t: tg } = useTranslation('gifttree');
    const a = cfg.settings.overlay;
    const patch = usePatch(cfg);
    return (
        <div className="space-y-6">
            <Preview cfg={cfg} />
            <ShowHideCard title={to('musicOverlay.animations.enterTitle')} description={tg('overlay.anim.enterHint')} value={a.enter} onChange={v => patch({ enter: v })} />
            <ShowHideCard title={to('musicOverlay.animations.exitTitle')} description={tg('overlay.anim.exitHint')} value={a.exit} onChange={v => patch({ exit: v })} />
            <Card title={tg('overlay.anim.times')} description={tg('overlay.anim.timesHint')}>
                <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
                    <Field label={tg('overlay.anim.alertSeconds')} hint={tg('overlay.anim.alertSecondsHint')}>
                        <NumberInput value={a.alertSeconds} onChange={v => patch({ alertSeconds: v })} min={2} max={60} />
                    </Field>
                    <Field label={tg('overlay.anim.openingSeconds')} hint={tg('overlay.anim.openingSecondsHint')}>
                        <NumberInput value={a.openingSeconds} onChange={v => patch({ openingSeconds: v })} min={3} max={120} />
                    </Field>
                </div>
            </Card>
            <Card title={tg('overlay.anim.voicesTitle')} description={tg('overlay.anim.voicesHint')}>
                <div className="grid grid-cols-1 md:grid-cols-2 gap-4 items-end">
                    <Field label={tg('overlay.anim.maxVoices')}>
                        <NumberInput value={a.maxVoicesInRow} onChange={v => patch({ maxVoicesInRow: v })} min={0} max={50} />
                    </Field>
                    <p className="text-sm 3xl:text-base text-ds-soft">
                        <button className="underline font-bold text-ds-accent-text" onClick={() => onNavigate('voice')}>{tg('tabs.voice')}</button>
                    </p>
                </div>
            </Card>
        </div>
    );
}

// ─────────────────────────────── Sonido ───────────────────────────────

export function OverlaySoundTab({ cfg }: Props) {
    const { t } = useTranslation('gifttree');
    const a = cfg.settings.overlay;
    const patch = usePatch(cfg);
    return (
        <div className="space-y-6">
            <Card title={t('overlay.sound.title')} description={t('overlay.sound.description')}>
                <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
                    <Field label={t('overlay.sound.volume')}><Slider value={a.volume} onChange={v => patch({ volume: v })} min={0} max={100} suffix="%" /></Field>
                    <div />
                    <Toggle checked={a.dropSound} onChange={v => patch({ dropSound: v })} label={t('overlay.sound.drop')} hint={t('overlay.sound.dropHint')} />
                    <Toggle checked={a.openSound} onChange={v => patch({ openSound: v })} label={t('overlay.sound.open')} />
                    <Toggle checked={a.starSound} onChange={v => patch({ starSound: v })} label={t('overlay.sound.star')} />
                    <Toggle checked={a.goalSound} onChange={v => patch({ goalSound: v })} label={t('overlay.sound.goal')} />
                </div>
                <div className="mt-5 pt-4 border-t border-ds-border flex flex-wrap items-center gap-2">
                    <span className="text-xs 3xl:text-sm font-bold uppercase tracking-wide text-ds-soft mr-1">{t('overlay.sound.listen')}</span>
                    <button className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => playDrop(a.volume, 'giant')}>{t('overlay.sound.drop')}</button>
                    <button className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => playOpen(a.volume)}>{t('overlay.sound.open')}</button>
                    <button className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => playStar(a.volume)}>{t('overlay.sound.star')}</button>
                    <button className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => playGoal(a.volume)}>{t('overlay.sound.goal')}</button>
                </div>
            </Card>
            <Card title={t('overlay.sound.effects')}>
                <Toggle checked={a.confetti} onChange={v => patch({ confetti: v })} label={t('overlay.sound.confetti')} hint={t('overlay.sound.confettiHint')} />
            </Card>
        </div>
    );
}
