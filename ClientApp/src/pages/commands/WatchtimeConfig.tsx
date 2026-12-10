import { useEffect, useMemo, useState } from 'react';
import { Ban, Clock, Save } from 'lucide-react';
import { useNavigate } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { Alert, Button, Spinner, Switch, Tabs } from '../../components/ds';
import { ConfigHeader } from '../../components/dashboard/config';
import { parseJwtClaims } from '../../utils/jwt';
import { useWatchtimeConfig } from './watchtime/useWatchtimeConfig';
import GuideTab from './watchtime/GuideTab';
import GeneralTab from './watchtime/GeneralTab';
import MessagesTab from './watchtime/MessagesTab';
import MilestonesTab from './watchtime/MilestonesTab';
import RanksTab from './watchtime/RanksTab';
import RankingTab from './watchtime/RankingTab';

// Comando !watchtime (.dev/plans/watchtime/PLAN.md). Los textos viven en locales/{es,en}/watchtime.json.

type TabId = 'guide' | 'general' | 'messages' | 'milestones' | 'ranks' | 'ranking';
const TAB_IDS: TabId[] = ['guide', 'general', 'messages', 'milestones', 'ranks', 'ranking'];

export default function WatchtimeConfig() {
    const { t } = useTranslation('watchtime');
    const navigate = useNavigate();

    // Kick no expone quién está conectado sin escribir (se revisó toda su API pública): es «No disponible» y no
    // «Próximamente», porque depende de que Kick agregue algo que hoy no existe.
    const isKickSession = useMemo(() => {
        const claims = parseJwtClaims(localStorage.getItem('token'));
        return (claims.AuthProvider || 'twitch') === 'kick';
    }, []);

    const cfg = useWatchtimeConfig(isKickSession);
    const [tab, setTab] = useState<TabId>(() => {
        try { const saved = sessionStorage.getItem('watchtime-tab') as TabId; return TAB_IDS.includes(saved) ? saved : 'guide'; } catch { return 'guide'; }
    });
    const [message, setMessage] = useState<{ ok: boolean; text: string } | null>(null);

    useEffect(() => { try { sessionStorage.setItem('watchtime-tab', tab); } catch { /* sin storage */ } }, [tab]);

    useEffect(() => {
        if (!cfg.dirty) return;
        const warn = (e: BeforeUnloadEvent) => { e.preventDefault(); e.returnValue = ''; };
        window.addEventListener('beforeunload', warn);
        return () => window.removeEventListener('beforeunload', warn);
    }, [cfg.dirty]);

    useEffect(() => {
        if (!message?.ok) return;
        const id = window.setTimeout(() => setMessage(null), 4000);
        return () => window.clearTimeout(id);
    }, [message]);

    if (isKickSession) {
        return (
            <div className="flex flex-col items-center justify-center py-16">
                <div className="bg-ds-surface border border-ds-border rounded-lg p-8 max-w-md text-center">
                    <Ban className="w-16 h-16 text-ds-faint mx-auto mb-4" />
                    <h2 className="text-2xl font-black text-ds-text mb-2">{t('kick.title')}</h2>
                    <p className="text-ds-soft">{t('kick.text')}</p>
                </div>
            </div>
        );
    }

    if (cfg.loading) return <div className="flex items-center justify-center h-64"><Spinner /></div>;

    const { config, extras } = cfg;
    if (!config || !extras) return <div className="panel-scale"><Alert tone="danger">{t('loadFailed')}</Alert></div>;

    const save = async () => {
        const err = await cfg.save();
        setMessage({ ok: !err, text: err === 'empty' ? t('emptyField') : err === 'milestones' ? t('milestones.saveError') : err === 'ranks' ? t('ranks.saveError') : err ? t('saveFailed') : t('saved') });
    };
    const back = () => {
        if (cfg.dirty && !window.confirm(t('leaveConfirm'))) return;
        navigate('/commands');
    };
    const tabProps = { config, extras, set: cfg.set };

    return (
        <div className="panel-scale space-y-6">
            <ConfigHeader
                onBack={back}
                icon={<Clock />}
                title="Watchtime"
                subtitle={<>{t('subtitle')} <span className="font-mono text-ds-accent-text">{config.commandName}</span></>}
                actions={<>
                    {cfg.dirty && <span className="text-xs font-bold text-ds-warn">{t('unsaved')}</span>}
                    <div className="flex items-center gap-3 px-4 py-2 bg-ds-surface rounded-lg border border-ds-border">
                        <span className="text-sm font-semibold text-ds-soft">{config.enabled ? t('active') : t('inactive')}</span>
                        <Switch checked={config.enabled} onChange={v => cfg.set('enabled', v)} label={t('active')} />
                    </div>
                    <Button icon={<Save />} onClick={save} loading={cfg.saving} disabled={cfg.saving || !cfg.dirty}>{cfg.saving ? t('saving') : t('save')}</Button>
                </>}
            />

            {message && <Alert tone={message.ok ? 'ok' : 'danger'}>{message.text}</Alert>}

            {cfg.status?.lurkers === 'needs_login' && (
                <Alert tone="warn" title={t('lurkers.title')}>
                    {cfg.status.isOwner
                        ? <>{t('lurkers.owner')} <a className="underline font-bold" href={`/api/auth/login?redirect=${encodeURIComponent('/commands/watchtime')}`}>{t('lurkers.login')}</a></>
                        : t('lurkers.other')}
                </Alert>
            )}

            <Tabs items={TAB_IDS.map(id => ({ id, label: t(`tabs.${id}`) }))} value={tab} onChange={id => setTab(id as TabId)} />

            {tab === 'guide' && <GuideTab commandName={config.commandName} />}
            {tab === 'general' && <GeneralTab {...tabProps} />}
            {tab === 'messages' && <MessagesTab {...tabProps} />}
            {tab === 'milestones' && <MilestonesTab {...tabProps} />}
            {tab === 'ranks' && <RanksTab {...tabProps} />}
            {tab === 'ranking' && <RankingTab {...tabProps} publicOn={cfg.publicOn} />}
        </div>
    );
}
