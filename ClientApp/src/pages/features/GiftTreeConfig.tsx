import TabIcon from '../../components/dashboard/TabIcon';
import { useEffect, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { ArrowLeft, CalendarPlus, Save } from 'lucide-react';
import { useGiftTreeConfig } from './gift-tree-extension/hooks/useGiftTreeConfig';
import SummaryPanel from './gift-tree-extension/components/SummaryPanel';
import {
    GuideTab, EventTab, SceneTab, AmountsTab, GoalsTab, OpeningTab, VoiceTab, RemindersTab, ModerationTab, PromotionTab,
} from './gift-tree-extension/components/Tabs';
import {
    OverlayLinkTab, OverlayEditorTab, OverlaySceneTab, OverlayAlertsTab, OverlayOpeningTab, OverlayThemeTab, OverlayTextTab, OverlayAnimationsTab, OverlaySoundTab,
} from './gift-tree-extension/components/OverlayTabs';
import type { TabId } from './gift-tree-extension/types';

// Árbol de regalos — panel del streamer (.dev/plans/arbol-regalos, A3). Mismo patrón que Song Request:
// pestañas a la izquierda (2/3) con la Guía primero, resumen en vivo a la derecha (1/3).

const TABS: { id: TabId; icon: string }[] = [
    { id: 'guide', icon: '📚' },
    { id: 'event', icon: '📅' },
    { id: 'scene', icon: '🎄' },
    { id: 'amounts', icon: '🎁' },
    { id: 'goals', icon: '🏠' },
    { id: 'opening', icon: '📦' },
    { id: 'voice', icon: '🔊' },
    { id: 'reminders', icon: '💬' },
    { id: 'moderation', icon: '🛡️' },
    { id: 'promotion', icon: '📣' },
];

/** Overlay de OBS (A6): una pestaña por tema, como Giveaway y Song Request. */
const OBS_TABS: { id: TabId; icon: string }[] = [
    { id: 'obsLink', icon: '🔗' },
    { id: 'obsEditor', icon: '🖼️' },
    { id: 'obsScene', icon: '🎄' },
    { id: 'obsAlerts', icon: '🔔' },
    { id: 'obsOpening', icon: '🎁' },
    { id: 'obsTheme', icon: '🎨' },
    { id: 'obsText', icon: '🔤' },
    { id: 'obsAnim', icon: '✨' },
    { id: 'obsSound', icon: '🔊' },
];
const ALL_TABS = [...TABS, ...OBS_TABS];

export default function GiftTreeConfig() {
    const { t } = useTranslation('gifttree');
    const navigate = useNavigate();
    const cfg = useGiftTreeConfig();
    const [tab, setTab] = useState<TabId>(() => {
        const saved = sessionStorage.getItem('gift-tree-tab') as TabId | null;
        const fromUrl = new URLSearchParams(window.location.search).get('tab') as TabId | null;
        if (fromUrl && ALL_TABS.some(x => x.id === fromUrl)) return fromUrl;
        return saved && ALL_TABS.some(x => x.id === saved) ? saved : 'guide';
    });
    const [message, setMessage] = useState<{ ok: boolean; text: string } | null>(null);

    useEffect(() => { try { sessionStorage.setItem('gift-tree-tab', tab); } catch { /* sin storage */ } }, [tab]);

    useEffect(() => {
        if (!cfg.dirty) return;
        const warn = (e: BeforeUnloadEvent) => { e.preventDefault(); e.returnValue = ''; };
        window.addEventListener('beforeunload', warn);
        return () => window.removeEventListener('beforeunload', warn);
    }, [cfg.dirty]);

    useEffect(() => {
        if (!message) return;
        const id = window.setTimeout(() => setMessage(null), 5000);
        return () => window.clearTimeout(id);
    }, [message]);

    const errorText = (e?: string) => {
        const key = `errors.${e ?? 'failed'}`;
        const text = t(key);
        return text === key ? t('errors.failed') : text;
    };

    const save = async (status?: 'draft' | 'active' | 'closed') => {
        const { ok, error } = await cfg.save(status);
        setMessage({ ok, text: ok ? t('saved') : errorText(error) });
    };

    if (cfg.loading) {
        return (
            <div className="flex items-center justify-center min-h-screen">
                <div className="animate-spin rounded-full h-12 w-12 border-b-2 border-ds-accent" />
            </div>
        );
    }

    if (cfg.error || !cfg.server || !cfg.event) {
        return (
            <div className="p-8">
                <div className="max-w-xl mx-auto p-6 rounded-lg border border-ds-warn/40 bg-ds-warn/10 text-ds-warn">
                    {cfg.error === 'forbidden' ? t('forbidden') : cfg.error === 'not_available' ? t('notAvailable') : t('loadFailed')}
                </div>
            </div>
        );
    }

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
                    <div className="flex items-center gap-3">
                        {cfg.dirty && <span className="text-xs 3xl:text-sm font-bold text-ds-warn">{t('unsaved')}</span>}
                        <button
                            onClick={() => save()}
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

                {cfg.server.nextYear && (
                    <div className="mb-6 p-4 3xl:p-5 rounded-lg border border-ds-accent/40 bg-ds-accent/10 flex flex-col md:flex-row md:items-center gap-4">
                        <div className="flex-1 min-w-0">
                            <p className="font-bold text-ds-text 3xl:text-lg">{t('newYear.title', { year: cfg.event.year, next: cfg.server.nextYear })}</p>
                            <p className="text-sm 3xl:text-base text-ds-soft mt-1">{t('newYear.body', { year: cfg.event.year })}</p>
                            {cfg.dirty && <p className="text-xs 3xl:text-sm font-bold text-ds-warn mt-1">{t('newYear.saveFirst')}</p>}
                        </div>
                        <button type="button" disabled={cfg.saving || cfg.dirty}
                            onClick={async () => { const r = await cfg.startNextYear(); setMessage({ ok: r.ok, text: r.ok ? t('newYear.done', { next: cfg.server!.nextYear }) : errorText(r.error) }); }}
                            className="shrink-0 inline-flex items-center justify-center gap-2 px-5 py-3 rounded-lg bg-ds-accent hover:bg-ds-accent-hover text-ds-on-accent font-bold disabled:opacity-60">
                            <CalendarPlus className="w-5 h-5" />{t('newYear.button', { next: cfg.server.nextYear })}
                        </button>
                    </div>
                )}
                {cfg.server.copiedFrom && (
                    <div className="mb-6 p-4 rounded-lg border border-ds-border bg-ds-surface text-sm 3xl:text-base text-ds-text">
                        {t('newYear.copied', { year: cfg.server.copiedFrom })}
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
                                        {item.id === 'moderation' && cfg.server!.summary.openReports > 0 && (
                                            <span className="ml-1.5 px-1.5 py-0.5 rounded-full text-[10px] 3xl:text-xs font-black bg-ds-warn text-ds-on-accent">{cfg.server!.summary.openReports}</span>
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

                        <div>
                            {tab === 'guide' && <GuideTab cfg={cfg} onNavigate={setTab} onActivate={() => save('active')} />}
                            {tab === 'event' && <EventTab cfg={cfg} />}
                            {tab === 'scene' && <SceneTab cfg={cfg} />}
                            {tab === 'amounts' && <AmountsTab cfg={cfg} />}
                            {tab === 'goals' && <GoalsTab cfg={cfg} />}
                            {tab === 'opening' && <OpeningTab cfg={cfg} />}
                            {tab === 'voice' && <VoiceTab cfg={cfg} />}
                            {tab === 'reminders' && <RemindersTab cfg={cfg} />}
                            {tab === 'moderation' && <ModerationTab cfg={cfg} />}
                            {tab === 'promotion' && <PromotionTab cfg={cfg} onNavigate={setTab} />}
                            {tab === 'obsLink' && <OverlayLinkTab cfg={cfg} onNavigate={setTab} />}
                            {tab === 'obsEditor' && <OverlayEditorTab cfg={cfg} onNavigate={setTab} />}
                            {tab === 'obsScene' && <OverlaySceneTab cfg={cfg} />}
                            {tab === 'obsAlerts' && <OverlayAlertsTab cfg={cfg} />}
                            {tab === 'obsOpening' && <OverlayOpeningTab cfg={cfg} />}
                            {tab === 'obsTheme' && <OverlayThemeTab cfg={cfg} />}
                            {tab === 'obsText' && <OverlayTextTab cfg={cfg} />}
                            {tab === 'obsAnim' && <OverlayAnimationsTab cfg={cfg} onNavigate={setTab} />}
                            {tab === 'obsSound' && <OverlaySoundTab cfg={cfg} />}
                        </div>
                    </div>

                    <div className="xl:col-span-1 min-w-0">
                        <SummaryPanel cfg={cfg} />
                    </div>
                </div>
            </div>
        </div>
    );
}
