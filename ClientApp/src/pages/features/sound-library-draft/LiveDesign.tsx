import { createContext, useContext, useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { MonitorPlay, RotateCcw } from 'lucide-react';
import api from '../../../services/api';
import { CHECKER_BG, Card, ScaledCanvas } from '../../../components/overlay-editor/ui';
import { ALERT_KEYFRAMES, alertAnimation } from '../sound-alerts-extension/animations';
import { AnimationTab, BackgroundTab, BasicTab, ObsLinks, TextsTab } from '../sound-alerts-extension/components/ConfigTabs';
import EditorTab from '../sound-alerts-extension/components/EditorTab';
import EffectLayer from '../sound-alerts-extension/components/EffectLayer';
import SoundAlertRenderer from '../sound-alerts-extension/components/SoundAlertRenderer';
import { CANVAS_HEIGHT, CANVAS_WIDTH } from '../sound-alerts-extension/constants/defaults';
import { useSoundAlertsConfig, type SoundAlertsConfigState } from '../sound-alerts-extension/hooks/useSoundAlertsConfig';
import { newLine } from '../sound-alerts-extension/model';
import type { AlertContent, AlertDesign } from '../sound-alerts-extension/types';
import { soundById, type BoardButton, type TabId } from './data';
import { previewEffect } from './LiveEffect';
import { Notice } from './shared';

// El diseño general de la alerta en el panel de la biblioteca. Es la MISMA configuración que edita Sound Alerts (/soundalerts/config),
// con los mismos componentes: lo que se guarda en una vista se ve en la otra y en OBS. Cada plataforma tiene su diseño.

export type DesignPlatform = 'twitch' | 'kick';

export interface LiveDesign {
    cfg: SoundAlertsConfigState;
    platform: DesignPlatform;
    setPlatform: (p: DesignPlatform) => void;
    both: boolean;
    /** Botón elegido en la vista previa lateral. */
    previewId: number | null;
    setPreviewId: (id: number) => void;
    /** Hay cambios del tablero sin guardar: «Probar» manda lo guardado. */
    boardDirty: boolean;
}

/** null = borrador con datos de ejemplo. */
export const LiveDesignContext = createContext<LiveDesign | null>(null);

export function useLiveDesign(active: boolean, session: DesignPlatform, boardDirty: boolean): LiveDesign {
    const { t } = useTranslation('soundlibrary');
    const [chosen, setChosen] = useState<DesignPlatform | null>(null);
    const [previewId, setPreviewId] = useState<number | null>(null);
    const platform = chosen ?? session;
    const cfg = useSoundAlertsConfig({ enabled: active, platform });
    const [both, setBoth] = useState(false);
    useEffect(() => {
        if (active) api.get('/soundalerts/status').then(r => setBoth(!!r.data?.hasTwitch && !!r.data?.hasKick)).catch(() => { /* sin selector */ });
    }, [active]);
    const setPlatform = (p: DesignPlatform) => {
        if (p === platform || (cfg.dirty && !window.confirm(t('design.switchConfirm')))) return;
        setChosen(p);
    };
    return { cfg, platform, setPlatform, both, previewId, setPreviewId, boardDirty };
}

export const publicPath = (p: string) => {
    const path = p.replace(/\\/g, '/'), i = path.indexOf('ClientApp/public');
    const cut = i >= 0 ? path.slice(i + 'ClientApp/public'.length) : path;
    return /^(https?:)?\/\//.test(cut) || cut.startsWith('/') ? cut : `/${cut}`;
};

/** Lo que mandaría el servidor al pedir ese botón (misma regla que SoundBoardTrigger.Visual). */
export function contentForButton(b: BoardButton | undefined, redeemer: string, sample: string): AlertContent {
    const decatron = { style: b?.visualStyle ?? 'mascot' as const, color: b?.visualColor };
    if (!b) return { redeemer, reward: sample, fileType: 'sound', showImage: true, soundVisual: decatron };
    const s = soundById(b.media[0]?.soundId ?? 0);
    const base = { redeemer, reward: b.name, fileUrl: s?.fileUrl ?? undefined };
    if (s && s.type !== 'sound') return { ...base, fileType: s.type === 'video' ? 'video' : 'image', showImage: false };
    if (b.visual === 'none') return { ...base, fileType: 'sound', showImage: false };
    const image = b.visual !== 'own' ? '' : b.ownImage === 'url' ? (b.imageUrl ?? '').trim() : b.imagePath ? publicPath(b.imagePath) : '';
    return image ? { ...base, fileType: 'sound', showImage: true, imageUrl: image } : { ...base, fileType: 'sound', showImage: true, soundVisual: decatron };
}

/** El diseño general con lo propio del botón encima (misma regla que SoundButtonLook.cs). */
export function designForButton(design: AlertDesign, b: BoardButton | undefined, redeemer: string): AlertDesign {
    if (!b?.custom) return design;
    const values: Record<string, string> = { usuario: redeemer, user: redeemer, sonido: b.name, sound: b.name, monto: '', amount: '', plataforma: 'Twitch', platform: 'Twitch' };
    const text = b.animationText.trim() && b.animationText.replace(/\{(usuario|user|sonido|sound|monto|amount|plataforma|platform)\}/gi, (_, k: string) => values[k.toLowerCase()]);
    const base = design.textLines.find(l => l.enabled) ?? design.textLines[0] ?? newLine(design, '');
    return {
        ...design,
        textLines: text ? [{ ...base, text, enabled: true }] : design.textLines,
        animation: b.animation === 'animation' ? { type: b.animationType ?? 'fade', speed: b.animationSpeed ?? 'normal' } : design.animation,
    };
}

/** Vista previa con el diseño real y «Probar en OBS» de verdad. */
export function LiveAlertPreview({ design, button }: { design: LiveDesign; button?: BoardButton }) {
    const { t } = useTranslation('soundlibrary');
    const [replay, setReplay] = useState(0);
    const [busy, setBusy] = useState(false);
    const [msg, setMsg] = useState<{ tone: 'ok' | 'warn'; text: string } | null>(null);
    const { cfg, platform } = design;
    useEffect(() => { setMsg(null); }, [button?.id, platform]);
    const alert = designForButton(cfg.settings.design, button, t('design.sampleUser'));
    const unsaved = !button || button.id < 0;
    const effect = previewEffect(button);
    const effectLayer = effect && <EffectLayer key={`fx-${replay}`} effect={effect} animation={alert.animation} preview />;

    const test = async () => {
        if (!button) return;
        setBusy(true); setMsg(null);
        try {
            const { data } = await api.post(`/sound-library/board/buttons/${button.id}/test`, null, { params: { platform } });
            setMsg(data.connected ? { tone: 'ok', text: t('design.testSent', { name: button.name }) } : { tone: 'warn', text: t('design.testNoObs') });
        } catch (e) {
            const code = (e as { response?: { data?: { error?: string } } })?.response?.data?.error ?? '';
            setMsg({ tone: 'warn', text: t(`design.testErr.${code}`, { defaultValue: t('design.testErr.unknown') }) });
        } finally { setBusy(false); }
    };

    if (cfg.error) return <Notice tone="warn">{t('design.loadFailed')}</Notice>;
    if (cfg.loading) return <p className="p-4 text-center text-sm text-ds-soft">{t('live.loading')}</p>;
    return (
        <div className="space-y-3">
            <style>{ALERT_KEYFRAMES}</style>
            <div className="rounded-lg overflow-hidden border border-ds-border" style={{ background: CHECKER_BG }} data-testid="alert-preview">
                <ScaledCanvas width={CANVAS_WIDTH} height={CANVAS_HEIGHT}>
                    {effect?.layer === 'behind' && effectLayer}
                    <div key={`${replay}-${alert.animation.type}-${alert.animation.speed}`} style={{ position: 'absolute', inset: 0, animation: alertAnimation(alert.animation.type, alert.animation.speed, true) }}>
                        <SoundAlertRenderer design={alert} content={contentForButton(button, t('design.sampleUser'), t('design.sampleSound'))} scale={1} previewMedia />
                    </div>
                    {effect?.layer === 'front' && effectLayer}
                </ScaledCanvas>
            </div>
            <div className="flex flex-wrap gap-2">
                <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => setReplay(r => r + 1)}><RotateCcw className="w-4 h-4" />{t('design.replay')}</button>
                <button type="button" className="ds-btn ds-btn--primary ds-btn--sm" disabled={busy || unsaved} onClick={test}><MonitorPlay className="w-4 h-4" />{t('preview.test')}</button>
            </div>
            {msg && <p role="status" className={`text-xs 3xl:text-sm ${msg.tone === 'ok' ? 'text-ds-ok' : 'text-ds-warn'}`}>{msg.text}</p>}
            <p className="text-xs 3xl:text-sm text-ds-soft">{unsaved ? t('design.saveFirst') : cfg.dirty || design.boardDirty ? t('design.testUnsaved') : t('design.testHint')}</p>
        </div>
    );
}

const DESIGN_TABS: TabId[] = ['obsLink', 'obsBasic', 'obsTexts', 'obsBackground', 'obsAnimation', 'obsEditor'];
export const isDesignTab = (tab: TabId) => DESIGN_TABS.includes(tab);

/** Enlace, General, Textos, Fondo, Animación y Editor: los de Sound Alerts, dentro del panel nuevo. */
export function LiveDesignTab({ tab, buttons, onNavigate }: { tab: TabId; buttons: BoardButton[]; onNavigate: (t: TabId) => void }) {
    const { t } = useTranslation('soundlibrary');
    const design = useContext(LiveDesignContext);
    const button = buttons.find(b => b.id === design?.previewId) ?? buttons[0];
    const content = useMemo(() => contentForButton(button, t('design.sampleUser'), t('design.sampleSound')), [button, t]);
    if (!design) return null;
    const { cfg, platform, setPlatform, both } = design;

    if (tab === 'obsLink') return (
        <Card title={t('obs.linkTitle')} description={t('obs.linkDesc')}>
            <ObsLinks />
            <p className="mt-4 text-xs 3xl:text-sm text-ds-soft">{t('design.sameLinks')}</p>
        </Card>
    );
    return (
        <div className="space-y-6">
            {both && (
                <Card title={t('obs.platformTitle')} description={t('design.platformDesc')}>
                    <div className="flex gap-2">
                        {(['twitch', 'kick'] as const).map(p => (
                            <button key={p} type="button" aria-pressed={platform === p} onClick={() => setPlatform(p)}
                                className={platform === p ? 'ds-btn ds-btn--primary ds-btn--sm' : 'ds-btn ds-btn--secondary ds-btn--sm'}>{p === 'twitch' ? 'Twitch' : 'Kick'}</button>
                        ))}
                    </div>
                </Card>
            )}
            {cfg.error ? (
                <Notice tone="danger">{t('design.loadFailed')} <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm ml-2" onClick={() => cfg.reload()}>{t('live.retry')}</button></Notice>
            ) : cfg.loading ? <p className="p-6 text-center text-ds-soft">{t('live.loading')}</p> : (
                <>
                    {tab === 'obsBasic' && <BasicTab cfg={cfg} />}
                    {tab === 'obsTexts' && <TextsTab cfg={cfg} />}
                    {tab === 'obsBackground' && <BackgroundTab cfg={cfg} onNavigate={() => onNavigate('obsEditor')} />}
                    {tab === 'obsAnimation' && <AnimationTab cfg={cfg} />}
                    {tab === 'obsEditor' && <EditorTab cfg={cfg} content={content} />}
                    <p className="text-xs 3xl:text-sm text-ds-soft">{t('design.shared')}</p>
                </>
            )}
        </div>
    );
}
