import { useEffect, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { ArrowLeft, Save } from 'lucide-react';
import api from '../../services/api';
import TabIcon from '../../components/dashboard/TabIcon';
import { run, useSeriesDetail, useSeriesList } from './series-extension/hooks';
import type { MainTab, SeriesTab } from './series-extension/types';
import GuideTab from './series-extension/components/GuideTab';
import SeriesList from './series-extension/components/SeriesList';
import GeneralTab from './series-extension/components/GeneralTab';
import IdentityCards from './series-extension/components/IdentityCards';
import LookTab from './series-extension/components/LookTab';
import CalendarTab from './series-extension/components/CalendarTab';
import NoticesTab from './series-extension/components/NoticesTab';
import NewsTab from './series-extension/components/NewsTab';
import SponsorsCard from './series-extension/components/SponsorsCard';
import GameLookTab from './series-extension/components/GameLookTab';
import GameTab from './series-extension/components/GameTab';
import EntryTab from './series-extension/components/EntryTab';
import { BlocksTab, PlayersTab, RequestsTab } from './series-extension/components/PeopleTabs';
import { ConfirmButton, Notice, StatusTag } from './series-extension/components/ui';

// Series de Minecraft: panel del streamer. La Guía primero, después la lista de series y los bloqueados; al abrir una serie, sus pestañas.

const MAIN: { id: MainTab; icon: string }[] = [{ id: 'guide', icon: '📚' }, { id: 'series', icon: '🎮' }, { id: 'blocks', icon: '⛔' }];
const DETAIL: { id: SeriesTab; icon: string }[] = [
    { id: 'general', icon: '📋' }, { id: 'look', icon: '🎨' }, { id: 'news', icon: '📢' }, { id: 'calendar', icon: '📅' }, { id: 'notices', icon: '🔔' }, { id: 'inside', icon: '🖥️' }, { id: 'game', icon: '🎮' }, { id: 'entry', icon: '🛡️' }, { id: 'requests', icon: '💬' }, { id: 'players', icon: '👥' },
];

export default function SeriesConfig() {
    const { t } = useTranslation('series');
    const navigate = useNavigate();
    const { server, error, load } = useSeriesList();
    const [tab, setTab] = useState<MainTab>('guide');
    const [openId, setOpenId] = useState<number | null>(null);
    const [detailTab, setDetailTab] = useState<SeriesTab>('general');
    const edit = useSeriesDetail(openId);
    const [message, setMessage] = useState<{ ok: boolean; text: string } | null>(null);

    useEffect(() => {
        if (!edit.dirty) return;
        const warn = (e: BeforeUnloadEvent) => { e.preventDefault(); e.returnValue = ''; };
        window.addEventListener('beforeunload', warn);
        return () => window.removeEventListener('beforeunload', warn);
    }, [edit.dirty]);
    useEffect(() => {
        if (!message) return;
        const id = window.setTimeout(() => setMessage(null), 6000);
        return () => window.clearTimeout(id);
    }, [message]);

    const fail = (code: string) => setMessage({ ok: false, text: t(`errors.${code}`, { defaultValue: t('errors.failed') }) });
    const done = (code: string | null, ok = 'saved') => { if (code) fail(code); else setMessage({ ok: true, text: t(ok) }); };
    const close = () => { setOpenId(null); setTab('series'); load(); };

    if (error) {
        return (
            <div className="p-8"><div className="max-w-xl mx-auto">
                <Notice tone="warn"><p>{t(error === 'forbidden' ? 'forbidden' : error === 'not_available' ? 'notAvailable' : 'loadFailed')}</p></Notice>
            </div></div>
        );
    }
    if (!server) return <div className="flex items-center justify-center min-h-screen"><div className="animate-spin rounded-full h-12 w-12 border-b-2 border-ds-accent" /></div>;

    const s = edit.draft;
    const tabButton = (id: string, icon: string, active: boolean, onClick: () => void, badge = 0) => (
        <button key={id} type="button" onClick={onClick} className={`ds-btn ds-btn--sm whitespace-nowrap ${active ? 'ds-btn--primary' : 'ds-btn--secondary'}`}>
            <TabIcon emoji={icon} />{t(`tabs.${id}`)}
            {badge > 0 && <span className="ml-1.5 px-1.5 py-0.5 rounded-full text-[10px] 3xl:text-xs font-black bg-ds-accent text-ds-on-accent">{badge}</span>}
        </button>
    );
    const move = async (to: 'open' | 'closed' | 'ended') => done(await edit.move(to), `moved.${to}`);
    const remove = async () => {
        const code = await run(() => api.delete(`/series/${openId}`));
        done(code, 'deleted');
        if (!code) close();
    };

    return (
        <div className="min-h-screen bg-ds-bg p-4 sm:p-6 lg:p-8">
            <div className="panel-scale max-w-[1600px] mx-auto">
                <div className="flex flex-col sm:flex-row items-start sm:items-center justify-between gap-4 mb-6">
                    <div className="flex items-center gap-4 min-w-0">
                        {openId == null
                            ? <button type="button" onClick={() => navigate('/features')} className="ds-btn ds-btn--secondary ds-icon-btn" aria-label={t('back')}><ArrowLeft className="w-5 h-5 text-ds-soft" /></button>
                            : edit.dirty
                                ? <ConfirmButton label={<ArrowLeft className="w-5 h-5 text-ds-soft" aria-label={t('backToList')} />} confirm={t('discard')} onConfirm={close} className="ds-btn ds-btn--secondary ds-icon-btn" />
                                : <button type="button" onClick={close} className="ds-btn ds-btn--secondary ds-icon-btn" aria-label={t('backToList')}><ArrowLeft className="w-5 h-5 text-ds-soft" /></button>}
                        <div className="min-w-0">
                            <h1 className="text-2xl sm:text-3xl 3xl:text-4xl font-black text-ds-text break-words">{s ? s.name || t('unnamed') : t('title')}</h1>
                            {s ? <div className="mt-1"><StatusTag status={s.status} /></div> : <p className="text-sm 3xl:text-base text-ds-soft mt-1">{t('subtitle')}</p>}
                        </div>
                    </div>
                    {s && (
                        <div className="flex flex-wrap items-center gap-3">
                            {edit.dirty && <span className="text-xs 3xl:text-sm font-bold text-ds-warn">{t('unsaved')}</span>}
                            <button type="button" className="ds-btn ds-btn--primary" disabled={!edit.dirty || edit.saving} onClick={async () => done(await edit.save())}><Save className="w-4 h-4" />{edit.saving ? t('saving') : t('save')}</button>
                        </div>
                    )}
                </div>

                {message && <div role="status" className={`mb-6 p-4 rounded-lg border text-sm 3xl:text-base ${message.ok ? 'bg-ds-ok/10 border-ds-ok/40 text-ds-ok' : 'bg-ds-danger/10 border-ds-danger/40 text-ds-danger'}`}>{message.text}</div>}

                <div className="space-y-6">
                    <div className="bg-ds-surface rounded-lg border border-ds-border p-4 flex flex-wrap gap-2">
                        {openId == null ? MAIN.map(x => tabButton(x.id, x.icon, tab === x.id, () => setTab(x.id)))
                            : DETAIL.map(x => tabButton(x.id, x.icon, detailTab === x.id, () => setDetailTab(x.id), x.id === 'requests' ? edit.members.filter(m => m.status === 'pending').length : 0))}
                    </div>

                    {openId == null ? (
                        <>
                            {tab === 'guide' && <GuideTab server={server} onStart={() => setTab('series')} />}
                            {tab === 'series' && <SeriesList server={server} onOpen={id => { setDetailTab('general'); setOpenId(id); }} onError={fail} />}
                            {tab === 'blocks' && <BlocksTab server={server} reload={load} onDone={done} />}
                        </>
                    ) : edit.failed ? <Notice tone="danger"><p>{t(`errors.${edit.failed}`, { defaultValue: t('errors.failed') })}</p></Notice> : !s ? <p className="text-sm text-ds-soft">{t('loading')}</p> : (
                        <>
                            <div className="bg-ds-surface rounded-lg border border-ds-border p-4 3xl:p-6 flex flex-col lg:flex-row lg:items-center justify-between gap-4">
                                <p className="text-sm 3xl:text-base text-ds-soft">{t(`statusHelp.${s.status}`)}{edit.dirty && <span className="block text-ds-warn">{t('saveFirst')}</span>}</p>
                                <div className="flex flex-wrap gap-2 shrink-0">
                                    {s.status !== 'open' && <button type="button" className="ds-btn ds-btn--primary ds-btn--sm" disabled={edit.dirty} onClick={() => move('open')}>{t(`actions.open_${s.status}`)}</button>}
                                    {s.status === 'open' && <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={edit.dirty} onClick={() => move('closed')}>{t('actions.close')}</button>}
                                    {(s.status === 'open' || s.status === 'closed') && <ConfirmButton disabled={edit.dirty} label={t('actions.end')} confirm={t('actions.endConfirm')} onConfirm={() => move('ended')} />}
                                    {(s.status === 'draft' || s.status === 'ended') && <ConfirmButton label={t('actions.delete')} confirm={t('actions.deleteConfirm')} onConfirm={remove} />}
                                </div>
                            </div>
                            {detailTab === 'general' && <GeneralTab edit={edit} maxPlayers={server.limits.maxPlayers} onError={fail} />}
                            {detailTab === 'look' && <><IdentityCards edit={edit} onError={fail} /><SponsorsCard edit={edit} max={server.limits.maxSponsors} onError={fail} /><LookTab edit={edit} channel={server.channel} onError={fail} /></>}
                            {detailTab === 'news' && <NewsTab edit={edit} max={server.limits.maxNews} onDone={done} />}
                            {detailTab === 'calendar' && <CalendarTab edit={edit} max={server.limits.maxEvents} onDone={done} />}
                            {detailTab === 'notices' && <NoticesTab edit={edit} channel={server.channel} onDone={done} />}
                            {detailTab === 'inside' && <GameLookTab edit={edit} onDone={done} />}
                            {detailTab === 'game' && <GameTab edit={edit} maxPackMb={server.limits.maxPackMb} />}
                            {detailTab === 'entry' && <EntryTab edit={edit} server={server} />}
                            {detailTab === 'requests' && <RequestsTab edit={edit} onDone={done} />}
                            {detailTab === 'players' && <PlayersTab edit={edit} onDone={done} />}
                        </>
                    )}
                </div>
            </div>
        </div>
    );
}
