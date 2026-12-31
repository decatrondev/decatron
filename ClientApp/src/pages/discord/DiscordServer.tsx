import { useCallback, useEffect, useRef, useState } from 'react';
import { useNavigate, useSearchParams } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { RefreshCw, Server } from 'lucide-react';
import { Alert, Badge, Button, Empty, Select, Spinner, Tabs } from '../../components/ds';
import { ConfigHeader } from '../../components/dashboard/config';
import api from '../../services/api';
import DesignTab from './server-extension/design/DesignTab';
import GuideTab from './server-extension/GuideTab';
import ChannelsTab from './server-extension/ChannelsTab';
import RolesTab from './server-extension/RolesTab';
import MembersTab from './server-extension/MembersTab';
import AccessTab from './server-extension/AccessTab';
import { errorCode, type ServerItem, type ServerOverview } from './server-extension/types';

// Administración del servidor de Discord, partes 1 (ver) y 2 (diseñador con borrador) (.dev/plans/DISCORD_SERVIDORES_PLAN.md). Textos: locales/{es,en}/discordmanage.json.
const TABS = ['guide', 'channels', 'roles', 'members', 'design', 'access'];

export default function DiscordServer() {
    const { t, ready } = useTranslation('discordmanage');
    const navigate = useNavigate();
    const [params, setParams] = useSearchParams();
    const [servers, setServers] = useState<ServerItem[] | null>(null);
    const [hasDiscord, setHasDiscord] = useState(true);
    const [listError, setListError] = useState<string | null>(null);
    const [data, setData] = useState<ServerOverview | null>(null);
    const [error, setError] = useState<string | null>(null);
    const [loading, setLoading] = useState(false);
    const [tab, setTab] = useState('guide');
    const [role, setRole] = useState('');
    const current = useRef('');
    const [seeShared, setSeeShared] = useState(false);

    const wanted = params.get('guild'), shared = params.get('template'); // template: enlace de una plantilla recibida
    const dropShared = useCallback(() => setParams(p => { p.delete('template'); return p; }, { replace: true }), [setParams]);
    const onShared = useCallback((added: boolean) => { setSeeShared(false); if (added) dropShared(); }, [dropShared]);
    const server = servers?.find(s => s.guildId === wanted) ?? servers?.find(s => !s.error) ?? servers?.[0] ?? null;
    const guildId = server?.guildId ?? '';

    const loadList = useCallback(async () => {
        setListError(null);
        try {
            const r = await api.get('/discord/server');
            setServers(r.data.servers); setHasDiscord(r.data.hasDiscord);
        } catch (e) { setListError(errorCode(e)); }
    }, []);
    useEffect(() => { loadList(); }, [loadList]);

    const load = useCallback(async (id: string) => {
        current.current = id;
        setLoading(true); setError(null);
        try {
            const r = await api.get(`/discord/server/${id}`);
            if (current.current === id) setData(r.data);
        } catch (e) { if (current.current === id) { setData(null); setError(errorCode(e)); } }
        finally { if (current.current === id) setLoading(false); }
    }, []);
    useEffect(() => {
        setData(null); setRole(''); setError(null); setSeeShared(false);
        if (guildId && !server?.error) load(guildId);
        else { current.current = ''; setLoading(false); }
    }, [guildId, server?.error, load]);

    const problem = server?.error ?? error;
    const retry = () => { if (server?.error || !server) loadList(); else load(guildId); };

    if (!ready) return <div className="flex justify-center py-16"><Spinner /></div>; // sin esto se ven un instante los nombres internos de los textos

    return (
        <div className="panel-scale space-y-6">
            <ConfigHeader onBack={() => navigate('/discord')} icon={<Server />} title={t('title')} subtitle={t('subtitle')}
                actions={data ? <Button variant="secondary" icon={<RefreshCw />} loading={loading} disabled={loading} onClick={() => load(guildId)}>{t('refresh')}</Button> : undefined} />

            {listError && <div className="space-y-3"><Alert tone="danger">{t(`errors.${listError}`, { defaultValue: t('errors.unexpected') })}</Alert><Button variant="secondary" onClick={retry}>{t('retry')}</Button></div>}
            {!servers && !listError && <div className="flex justify-center py-16"><Spinner /></div>}

            {servers && !hasDiscord && (
                <Alert tone="warn" title={t('noDiscord.title')}>
                    <p className="mb-3">{t('noDiscord.text')}</p>
                    <Button size="sm" onClick={() => navigate('/me/account')}>{t('noDiscord.button')}</Button>
                </Alert>
            )}
            {servers && hasDiscord && servers.length === 0 && (
                <Empty icon={<Server />} title={t('empty.title')} action={<Button onClick={() => navigate('/discord')}>{t('empty.button')}</Button>}>{t('empty.text')}</Empty>
            )}

            {servers && hasDiscord && server && (
                <>
                    <div className="flex flex-wrap items-center gap-4 bg-ds-surface rounded-lg p-4 border border-ds-border">
                        {(data?.guild.icon ?? server.icon) ? <img src={(data?.guild.icon ?? server.icon)!} alt="" className="w-12 h-12 rounded-full" /> : <span className="w-12 h-12 rounded-full bg-ds-raised flex items-center justify-center font-black text-ds-accent-text">{server.name.charAt(0)}</span>}
                        <div className="min-w-0 flex-1">
                            <p className="font-black text-ds-text truncate">{data?.guild.name ?? server.name}</p>
                            <div className="flex flex-wrap items-center gap-2 mt-1 text-sm text-ds-soft">
                                {data && <span>{t('membersCount', { count: data.guild.members })}</span>}
                                {data?.you.isOwner && <Badge tone="accent">{t('youOwner')}</Badge>}
                                {data?.guild.community && <Badge>{t('community')}</Badge>}
                            </div>
                        </div>
                        {servers.length > 1 && (
                            <div className="w-full sm:w-64"><Select aria-label={t('choose')} value={guildId} onChange={e => setParams(p => { p.set('guild', e.target.value); return p; }, { replace: true })}>{servers.map(s => <option key={s.guildId} value={s.guildId}>{s.name}</option>)}</Select></div>
                        )}
                    </div>

                    {problem && <div className="space-y-3"><Alert tone={['bot_missing', 'discord_error', 'unexpected'].includes(problem) ? 'danger' : 'warn'}>{t(`errors.${problem}`, { defaultValue: t('errors.unexpected') })}</Alert><Button variant="secondary" onClick={retry}>{t('retry')}</Button></div>}
                    {!data && loading && <div className="flex justify-center py-16"><Spinner /></div>}

                    {data && (
                        <>
                            {!data.you.canEdit && <Alert tone="info">{t('secondary', { channel: data.links.find(l => l.isPrimary)?.name ?? '—' })}</Alert>}
                            {shared && <Alert tone="info" title={t('templates.shared.title')}>
                                <p className="mb-3">{t(data.you.canEdit ? 'templates.shared.text' : 'templates.shared.other', { server: data.guild.name })}</p>
                                <div className="flex flex-wrap gap-2">{data.you.canEdit && <Button size="sm" onClick={() => { setTab('design'); setSeeShared(true); }}>{t('templates.shared.see')}</Button>}<Button size="sm" variant="ghost" onClick={dropShared}>{t('templates.shared.no')}</Button></div>
                            </Alert>}
                            <div className="overflow-x-auto"><Tabs items={TABS.map(id => ({ id, label: t(`tabs.${id}`) }))} value={tab} onChange={id => setTab(id)} /></div>
                            {tab === 'guide' && <GuideTab />}
                            {tab === 'channels' && <ChannelsTab data={data} />}
                            {tab === 'roles' && <RolesTab data={data} onMembers={id => { setRole(id); setTab('members'); }} />}
                            {tab === 'members' && <MembersTab data={data} role={role} setRole={setRole} />}
                            {tab === 'design' && <DesignTab data={data} onApplied={() => load(guildId)} shared={seeShared ? shared : null} onShared={onShared} />}
                            {tab === 'access' && <AccessTab data={data} onChanged={() => load(guildId)} />}
                        </>
                    )}
                </>
            )}
        </div>
    );
}
