import TabIcon from '../../components/dashboard/TabIcon';
import { useEffect, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { ArrowLeft, Save } from 'lucide-react';
import { Toggle } from '../../components/overlay-editor/ui';
import { usePlayerQueue } from './player-queue-extension/hooks';
import LiveTab from './player-queue-extension/components/LiveTab';
import ModesTab from './player-queue-extension/components/ModesTab';
import { EntryTab, PointsTab, RewardResultView, RotationTab } from './player-queue-extension/components/SettingsTabs';
import { CommandsTab, HistoryTab, MessagesTab } from './player-queue-extension/components/TextTabs';
import { GuideTab, SidePanel } from './player-queue-extension/components/GuideAndSide';
import { DesignBar, OverlayAnimTab, OverlayContentTab, OverlayEditorTab, OverlayLinkTab, OverlayStyleTab } from './player-queue-extension/components/OverlayTabs';
import { useQueueDesigns } from './player-queue-extension/overlayHooks';
import type { RewardResult, TabId } from './player-queue-extension/types';

// Cola de jugadores — panel del streamer (.dev/plans/cola-jugadores, F5). Mismo patrón que Song Request:
// pestañas a la izquierda (2/3) con la Guía primero, resumen en vivo a la derecha (1/3). Segunda fila: el overlay de OBS (F6).

const TABS: { id: TabId; icon: string }[] = [
    { id: 'guide', icon: '📚' },
    { id: 'live', icon: '🎮' },
    { id: 'modes', icon: '🧩' },
    { id: 'entry', icon: '🚪' },
    { id: 'points', icon: '🪙' },
    { id: 'rotation', icon: '🔄' },
    { id: 'commands', icon: '⌨️' },
    { id: 'messages', icon: '💬' },
    { id: 'history', icon: '📜' },
];

/** Overlay de OBS (F6): una pestaña por tema, como en el Árbol de regalos. */
const OBS_TABS: { id: TabId; icon: string }[] = [
    { id: 'obsLink', icon: '🔗' },
    { id: 'obsEditor', icon: '🖼️' },
    { id: 'obsContent', icon: '📋' },
    { id: 'obsStyle', icon: '🎨' },
    { id: 'obsAnim', icon: '✨' },
];
const ALL_TABS = [...TABS, ...OBS_TABS];

export default function PlayerQueueConfig() {
    const { t } = useTranslation('playerqueue');
    const navigate = useNavigate();
    const cfg = usePlayerQueue();
    const designs = useQueueDesigns();
    const [tab, setTab] = useState<TabId>(() => {
        const fromUrl = new URLSearchParams(window.location.search).get('tab') as TabId | null;
        if (fromUrl && ALL_TABS.some(x => x.id === fromUrl)) return fromUrl;
        const saved = sessionStorage.getItem('player-queue-tab') as TabId | null;
        return saved && ALL_TABS.some(x => x.id === saved) ? saved : 'guide';
    });
    const [message, setMessage] = useState<{ ok: boolean; text: string } | null>(null);
    const [rewardResult, setRewardResult] = useState<RewardResult | null>(null);

    useEffect(() => { try { sessionStorage.setItem('player-queue-tab', tab); } catch { /* sin storage */ } }, [tab]);

    useEffect(() => {
        if (!cfg.dirty && !designs.dirty) return;
        const warn = (e: BeforeUnloadEvent) => { e.preventDefault(); e.returnValue = ''; };
        window.addEventListener('beforeunload', warn);
        return () => window.removeEventListener('beforeunload', warn);
    }, [cfg.dirty, designs.dirty]);

    useEffect(() => {
        if (!message) return;
        const id = window.setTimeout(() => setMessage(null), 5000);
        return () => window.clearTimeout(id);
    }, [message]);

    const save = async () => {
        const r = await cfg.save();
        if (r.reward) setRewardResult(r.reward);
        setMessage({ ok: r.ok, text: r.ok ? t('saved') : t(`errors.${r.error ?? 'failed'}`, { defaultValue: t('errors.failed') }) });
    };

    if (cfg.loading) {
        return (
            <div className="flex items-center justify-center min-h-screen">
                <div className="animate-spin rounded-full h-12 w-12 border-b-2 border-ds-accent" />
            </div>
        );
    }

    if (cfg.error || !cfg.server || !cfg.settings || !cfg.live) {
        return (
            <div className="p-8">
                <div className="max-w-xl mx-auto p-6 rounded-lg border border-ds-warn/40 bg-ds-warn/10 text-ds-warn">
                    {cfg.error === 'forbidden' ? t('forbidden') : cfg.error === 'not_available' ? t('notAvailable') : t('loadFailed')}
                </div>
            </div>
        );
    }

    const onResult = (ok: boolean, text: string) => setMessage({ ok, text });

    return (
        <div className="min-h-screen bg-ds-bg p-4 sm:p-6 lg:p-8">
            <div className="panel-scale max-w-[1920px] mx-auto">
                <div className="flex flex-col sm:flex-row items-start sm:items-center justify-between gap-4 mb-6">
                    <div className="flex items-center gap-4">
                        <button onClick={() => navigate('/features')} className="ds-btn ds-btn--secondary ds-icon-btn" aria-label={t('back')}>
                            <ArrowLeft className="w-5 h-5 text-ds-soft" />
                        </button>
                        <div>
                            <h1 className="text-3xl 3xl:text-4xl font-black text-ds-text">{t('title')}</h1>
                            <p className="text-sm 3xl:text-base text-ds-soft mt-1">{t('subtitle')}</p>
                        </div>
                    </div>
                    <div className="flex flex-wrap items-center gap-4">
                        <Toggle checked={cfg.settings.enabled} onChange={v => cfg.setSettings({ enabled: v })} label={cfg.settings.enabled ? t('enabledOn') : t('enabledOff')} />
                        {cfg.dirty && <span className="text-xs 3xl:text-sm font-bold text-ds-warn">{t('unsaved')}</span>}
                        <button
                            onClick={save}
                            disabled={cfg.saving || !cfg.dirty}
                            className={`px-6 py-3 rounded-lg transition-all flex items-center gap-2 font-bold ${cfg.saving || !cfg.dirty
                                ? 'bg-ds-faint cursor-not-allowed text-ds-text'
                                : 'bg-ds-accent hover:bg-ds-accent-hover text-ds-on-accent'}`}
                        >
                            <Save className="w-5 h-5" />
                            {cfg.saving ? t('saving') : t('save')}
                        </button>
                    </div>
                </div>

                {message && (
                    <div className={`mb-6 p-4 rounded-lg border ${message.ok ? 'bg-ds-ok/10 border-ds-ok/40 text-ds-ok' : 'bg-ds-danger/10 border-ds-danger/40 text-ds-danger'}`}>
                        {message.text}
                    </div>
                )}
                {rewardResult && tab !== 'points' && (
                    <div className="mb-6 p-4 rounded-lg border border-ds-border bg-ds-surface">
                        <p className="font-bold text-ds-text text-sm 3xl:text-base mb-1">{t('reward.resultTitle')}</p>
                        <RewardResultView result={rewardResult} hasTwitch={cfg.server.hasTwitch} hasKick={cfg.server.hasKick} />
                    </div>
                )}

                <div className="grid grid-cols-1 xl:grid-cols-3 gap-6">
                    <div className="xl:col-span-2 space-y-6 min-w-0">
                        <div className="bg-ds-surface rounded-lg border border-ds-border p-4">
                            <div className="flex flex-wrap gap-2">
                                {TABS.map(item => (
                                    <button
                                        key={item.id}
                                        onClick={() => setTab(item.id)}
                                        className={tab === item.id ? 'ds-btn ds-btn--primary ds-btn--sm whitespace-nowrap' : 'ds-btn ds-btn--secondary ds-btn--sm whitespace-nowrap'}
                                    >
                                        <TabIcon emoji={item.icon} />{t(`tabs.${item.id}`)}
                                        {item.id === 'live' && cfg.live!.waiting.length > 0 && (
                                            <span className="ml-1.5 px-1.5 py-0.5 rounded-full text-[10px] 3xl:text-xs font-black bg-ds-accent text-ds-on-accent">{cfg.live!.waiting.length}</span>
                                        )}
                                        {item.id === 'commands' && cfg.conflicts.length > 0 && (
                                            <span className="ml-1.5 px-1.5 py-0.5 rounded-full text-[10px] 3xl:text-xs font-black bg-ds-warn text-ds-on-accent">!</span>
                                        )}
                                    </button>
                                ))}
                            </div>
                            <div className="mt-3 pt-3 border-t border-ds-border flex flex-wrap items-center gap-2">
                                <span className="text-xs 3xl:text-sm font-bold uppercase tracking-wide text-ds-soft mr-1">{t('overlay.tabsGroup')}</span>
                                {OBS_TABS.map(item => (
                                    <button
                                        key={item.id}
                                        onClick={() => setTab(item.id)}
                                        className={tab === item.id ? 'ds-btn ds-btn--primary ds-btn--sm whitespace-nowrap' : 'ds-btn ds-btn--secondary ds-btn--sm whitespace-nowrap'}
                                    >
                                        <TabIcon emoji={item.icon} />{t(`tabs.${item.id}`)}
                                    </button>
                                ))}
                            </div>
                        </div>

                        {tab.startsWith('obs') && <DesignBar designs={designs} onNavigate={setTab} />}

                        <div>
                            {tab === 'guide' && <GuideTab cfg={cfg} onNavigate={setTab} />}
                            {tab === 'live' && <LiveTab cfg={cfg} onNavigate={setTab} onResult={onResult} />}
                            {tab === 'modes' && <ModesTab cfg={cfg} onResult={onResult} />}
                            {tab === 'entry' && <EntryTab cfg={cfg} onNavigate={setTab} />}
                            {tab === 'points' && <PointsTab cfg={cfg} lastSync={rewardResult} onSynced={setRewardResult} />}
                            {tab === 'rotation' && <RotationTab cfg={cfg} />}
                            {tab === 'commands' && <CommandsTab cfg={cfg} />}
                            {tab === 'messages' && <MessagesTab cfg={cfg} />}
                            {tab === 'history' && <HistoryTab cfg={cfg} />}
                            {tab.startsWith('obs') && designs.loading && <p className="text-sm 3xl:text-base text-ds-soft">{t('common.loading')}</p>}
                            {!designs.loading && (
                                <>
                                    {tab === 'obsLink' && <OverlayLinkTab cfg={cfg} designs={designs} />}
                                    {tab === 'obsEditor' && <OverlayEditorTab cfg={cfg} designs={designs} />}
                                    {tab === 'obsContent' && <OverlayContentTab cfg={cfg} designs={designs} />}
                                    {tab === 'obsStyle' && <OverlayStyleTab cfg={cfg} designs={designs} />}
                                    {tab === 'obsAnim' && <OverlayAnimTab cfg={cfg} designs={designs} />}
                                </>
                            )}
                        </div>
                    </div>

                    <div className="xl:col-span-1 min-w-0">
                        <SidePanel cfg={cfg} onNavigate={setTab} />
                    </div>
                </div>
            </div>
        </div>
    );
}
