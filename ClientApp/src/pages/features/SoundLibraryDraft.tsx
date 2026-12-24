import TabIcon from '../../components/dashboard/TabIcon';
import { useEffect, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { ArrowLeft, Save } from 'lucide-react';
import { Toggle } from '../../components/overlay-editor/ui';
import type { TabId } from './sound-library-draft/data';
import { useDraft, type Draft } from './sound-library-draft/store';
import { useLiveBoard } from './sound-library-draft/live';
import { Notice } from './sound-library-draft/shared';
import { Welcome } from './sound-library-draft/Welcome';
import api from '../../services/api';
import LibraryTab from './sound-library-draft/LibraryTab';
import BoardTab from './sound-library-draft/BoardTab';
import StatsTab from './sound-library-draft/StatsTab';
import { ActivityTab, RequestsTab, RewardsTab, TakedownsTab } from './sound-library-draft/PanelTabs';
import { GuideTab, SidePanel } from './sound-library-draft/GuideAndSide';
import { LiveDesignContext, LiveDesignTab, isDesignTab, useLiveDesign } from './sound-library-draft/LiveDesign';
import { ObsLinkTab, ObsSameTab, ObsWidgetsTab } from './sound-library-draft/ObsTabs';

// Biblioteca de sonidos (.dev/plans/biblioteca-sonidos/PLAN.md). Se abre desde SoundAlertsGate. Si la cuenta tiene la biblioteca prendida
// (sound_board_channels.enabled) es el panel real (live.ts); si no, el borrador con datos de ejemplo, donde nada se guarda.
// En los dos casos el Sound Alerts de hoy no se toca.

const TABS: { id: TabId; icon: string }[] = [
    { id: 'guide', icon: '📚' },
    { id: 'library', icon: '📁' },
    { id: 'board', icon: '🎮' },
    { id: 'rewards', icon: '🎁' },
    { id: 'requests', icon: '⌨️' },
    { id: 'activity', icon: '🔊' },
    { id: 'stats', icon: '📊' },
    { id: 'takedowns', icon: '⚖️' },
];
const OBS_TABS: { id: TabId; icon: string }[] = [
    { id: 'obsLink', icon: '🔌' },
    { id: 'obsBasic', icon: '⚙️' },
    { id: 'obsTexts', icon: '🔤' },
    { id: 'obsBackground', icon: '🎨' },
    { id: 'obsAnimation', icon: '✨' },
    { id: 'obsEditor', icon: '🖥️' },
    { id: 'obsWidgets', icon: '🧩' },
];
const ALL = [...TABS, ...OBS_TABS];

export default function SoundLibraryDraft() {
    const { t } = useTranslation('soundlibrary');
    const navigate = useNavigate();
    const draft = useDraft();
    const [liveOn, setLiveOn] = useState<boolean | null>(null);
    const [noticesUnseen, setNoticesUnseen] = useState(0); // F5.4: avisos de la biblioteca sin leer
    useEffect(() => {
        api.get('/sound-library/status').then(r => { setLiveOn(!!r.data?.enabled); setNoticesUnseen(r.data?.noticesUnseen ?? 0); }).catch(() => setLiveOn(false));
    }, []);
    const board = useLiveBoard(liveOn === true);
    const isLive = liveOn === true;
    const d: Draft = isLive ? board.d : draft;
    const design = useLiveDesign(isLive && board.ready, board.d.sessionPlatform, board.dirty);
    const designDirty = isLive && design.cfg.dirty;
    const dirty = board.dirty || designDirty; // el tablero y el diseño se guardan con el mismo botón
    const saving = board.saving || design.cfg.saving;
    const [enabled, setEnabled] = useState(true);
    const [saved, setSaved] = useState(false);
    const [saveError, setSaveError] = useState<string | null>(null);
    const onSave = async () => {
        if (!isLive) { setSaved(true); return; }
        setSaveError(null);
        setSaved(false);
        const err = (board.dirty ? await board.save() : null) ?? (designDirty && (await design.cfg.save()) ? 'design_failed' : null);
        if (err) setSaveError(err); else setSaved(true);
    };
    useEffect(() => {
        if (!isLive || !dirty) return;
        const warn = (e: BeforeUnloadEvent) => { e.preventDefault(); };
        window.addEventListener('beforeunload', warn);
        return () => window.removeEventListener('beforeunload', warn);
    }, [isLive, dirty]);
    const [tab, setTab] = useState<TabId>(() => {
        const fromUrl = new URLSearchParams(window.location.search).get('tab') as TabId | null;
        if (fromUrl && ALL.some(x => x.id === fromUrl)) return fromUrl;
        const s = sessionStorage.getItem('sound-library-draft-tab') as TabId | null;
        return s && ALL.some(x => x.id === s) ? s : 'guide';
    });

    useEffect(() => { try { sessionStorage.setItem('sound-library-draft-tab', tab); } catch { /* sin storage */ } }, [tab]);
    useEffect(() => { if (!saved) return; const id = window.setTimeout(() => setSaved(false), 4000); return () => window.clearTimeout(id); }, [saved]);

    // Biblioteca y Tablero necesitan todo el ancho: ahí el panel lateral se esconde.
    const wide = tab === 'library' || tab === 'board';
    const go = (x: TabId) => { setTab(x); window.scrollTo({ top: 0, behavior: 'smooth' }); };
    const tabBtn = (item: { id: TabId; icon: string }) => (
        <button key={item.id} onClick={() => go(item.id)}
            className={tab === item.id ? 'ds-btn ds-btn--primary ds-btn--sm whitespace-nowrap' : 'ds-btn ds-btn--secondary ds-btn--sm whitespace-nowrap'}>
            <TabIcon emoji={item.icon} />{t(`tabs.${item.id}`)}
            {isLive && item.id === 'takedowns' && noticesUnseen > 0 && <span className="ml-1.5 px-1.5 py-0.5 rounded-full text-[10px] 3xl:text-xs font-black bg-ds-warn text-ds-on-accent">{noticesUnseen}</span>}
            {!isLive && item.id === 'takedowns' && <span className="ml-1.5 px-1.5 py-0.5 rounded-full text-[10px] 3xl:text-xs font-black bg-ds-warn text-ds-on-accent">1</span>}
            {!isLive && item.id === 'rewards' && <span className="ml-1.5 px-1.5 py-0.5 rounded-full text-[10px] 3xl:text-xs font-black bg-ds-warn text-ds-on-accent">!</span>}
        </button>
    );

    return (
        <div className="min-h-screen bg-ds-bg p-4 sm:p-6 lg:p-8">
            <div className="panel-scale max-w-[1920px] mx-auto">
                {isLive ? <div className="mb-6 empty:hidden"><Welcome go={go} /></div> : (
                    <div className="mb-6 p-3 rounded-lg border border-ds-accent/40 bg-ds-accent/10 text-sm 3xl:text-base text-ds-accent-text font-semibold">{t('draftBanner')}</div>
                )}

                <div className="flex flex-col sm:flex-row items-start sm:items-center justify-between gap-4 mb-6">
                    <div className="flex items-center gap-4">
                        <button onClick={() => navigate('/overlays')} className="ds-btn ds-btn--secondary ds-icon-btn" aria-label={t('common.back')}>
                            <ArrowLeft className="w-5 h-5 text-ds-soft" />
                        </button>
                        <div>
                            <h1 className="text-3xl 3xl:text-4xl font-black text-ds-text">{t('title')}</h1>
                            <p className="text-sm 3xl:text-base text-ds-soft mt-1">{t('subtitle')}</p>
                        </div>
                    </div>
                    <div className="flex flex-wrap items-center gap-4">
                        {!isLive && <Toggle checked={enabled} onChange={setEnabled} label={enabled ? t('enabledOn') : t('enabledOff')} />}
                        {isLive && dirty && <span className="text-sm 3xl:text-base font-semibold text-ds-warn">{t('live.unsaved')}</span>}
                        <button onClick={onSave} disabled={isLive && (!dirty || saving)} className="px-6 py-3 rounded-lg transition-all flex items-center gap-2 font-bold bg-ds-accent hover:bg-ds-accent-hover text-ds-on-accent disabled:opacity-50">
                            <Save className="w-5 h-5" />{saving ? t('live.saving') : t('common.save')}
                        </button>
                    </div>
                </div>

                {isLive && noticesUnseen > 0 && tab !== 'takedowns' && (
                    <div className="mb-6"><Notice tone="warn">
                        <span className="flex flex-wrap items-center gap-3">
                            <span>{t('notices.banner', { count: noticesUnseen })}</span>
                            <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => go('takedowns')}>{t('notices.open')}</button>
                        </span>
                    </Notice></div>
                )}
                {isLive && !design.cfg.loading && !design.cfg.error && !design.cfg.settings.globalEnabled && (
                    <div className="mb-6"><Notice tone="warn">{t('design.off')} <button type="button" className="underline font-bold" onClick={() => go('obsBasic')}>{t('design.goBasic')}</button></Notice></div>
                )}
                {saved && <div className="mb-6 p-4 rounded-lg border bg-ds-ok/10 border-ds-ok/40 text-ds-ok">{isLive ? t('live.saved') : t('draftSaved')}</div>}
                {saveError && <div className="mb-6"><Notice tone="warn">{t(`live.err.${saveError}`, { defaultValue: t('live.err.unknown') })}</Notice></div>}
                {isLive && board.error && !saveError && <div className="mb-6"><Notice tone="warn">{t(`live.err.${board.error}`, { defaultValue: t('live.err.unknown') })}</Notice></div>}
                {(liveOn === null || (isLive && (!board.ready || d.profiles.length === 0))) ? (
                    <div className="p-10 text-center text-ds-soft">
                        {isLive && board.error && !board.loading
                            ? <button type="button" className="ds-btn ds-btn--secondary" onClick={() => board.reload()}>{t('live.retry')}</button>
                            : t('live.loading')}
                    </div>
                ) : (

                <LiveDesignContext.Provider value={isLive ? design : null}>
                <div className="grid grid-cols-1 xl:grid-cols-3 gap-6">
                    <div className={`${wide ? 'xl:col-span-3' : 'xl:col-span-2'} space-y-6 min-w-0`}>
                        <div className="bg-ds-surface rounded-lg border border-ds-border p-4">
                            <div className="flex flex-wrap gap-2">{TABS.map(tabBtn)}</div>
                            <div className="mt-3 pt-3 border-t border-ds-border flex flex-wrap items-center gap-2">
                                <span className="text-xs 3xl:text-sm font-bold uppercase tracking-wide text-ds-soft mr-1">{t('obsGroup')}</span>
                                {OBS_TABS.map(tabBtn)}
                            </div>
                        </div>

                        <div>
                            {tab === 'guide' && <GuideTab d={d} onNavigate={go} />}
                            {tab === 'library' && <LibraryTab d={d} onNavigateTakedowns={() => go('takedowns')} />}
                            {tab === 'board' && <BoardTab d={d} onGoLibrary={() => go('library')} onGoDesign={() => go('obsBasic')} />}
                            {tab === 'rewards' && <RewardsTab d={d} onGoBoard={() => go('board')} />}
                            {tab === 'requests' && <RequestsTab live={isLive} d={isLive ? board.d : undefined} />}
                            {tab === 'activity' && <ActivityTab d={d} />}
                            {tab === 'stats' && <StatsTab d={d} />}
                            {tab === 'takedowns' && <TakedownsTab live={isLive} onSeen={() => setNoticesUnseen(0)} />}
                            {isLive && isDesignTab(tab) && <LiveDesignTab tab={tab} onNavigate={go} buttons={(d.profiles.find(p => p.id === d.activeProfile) ?? d.profiles[0])?.buttons ?? []} />}
                            {!isLive && tab === 'obsLink' && <ObsLinkTab />}
                            {!isLive && (['obsBasic', 'obsTexts', 'obsBackground', 'obsAnimation', 'obsEditor'] as TabId[]).includes(tab) && <ObsSameTab tab={tab} />}
                            {tab === 'obsWidgets' && <ObsWidgetsTab d={d} />}
                        </div>
                    </div>
                    {!wide && (
                        <div className="xl:col-span-1 min-w-0">
                            <SidePanel d={d} onNavigate={go} />
                        </div>
                    )}
                </div>
                </LiveDesignContext.Provider>
                )}
            </div>
        </div>
    );
}
