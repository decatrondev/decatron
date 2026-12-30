import { useCallback, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { MessageSquare } from 'lucide-react';
import api from '../../services/api';
import { Button, Modal } from '../../components/ds';
import { SettingsGroup, SettingsRow, Linked, PlatformIcon } from './parts';
import KickEventsNotice from './KickEventsNotice';

type Platform = 'twitch' | 'kick' | 'discord';
interface Connection { platform: Platform; connected: boolean; name: string | null; isCurrent: boolean; canDisconnect: boolean; paidTier: string | null }
interface Preview {
    platform: Platform; name: string; avatar: string | null; alreadyConnected: boolean; hasOwnAccount: boolean;
    joining: { platform: Platform; name: string }[];
    coins: number; coinsAdded: number; tier: string; tierAfter: string; cards: number; gameAccounts: number;
}

export const PLATFORM_NAMES: Record<Platform, string> = { twitch: 'Twitch', kick: 'Kick', discord: 'Discord' };
const START: Record<Platform, string> = { twitch: '/auth/link-twitch-start', kick: '/auth/kick/link-start', discord: '/auth/discord/link-start' };

export function ConnectionIcon({ platform }: { platform: Platform }) {
    if (platform === 'kick') return <PlatformIcon color="#53FC18"><span className="font-black">K</span></PlatformIcon>;
    if (platform === 'discord') return <PlatformIcon color="#5865F2"><MessageSquare className="w-5 h-5" /></PlatformIcon>;
    return (
        <PlatformIcon color="#9146FF">
            <svg className="w-5 h-5" viewBox="0 0 24 24" fill="currentColor"><path d="M11.571 4.714h1.715v5.143H11.57zm4.715 0H18v5.143h-1.714zM6 0L1.714 4.286v15.428h5.143V24l4.286-4.286h3.428L22.286 12V0zm14.571 11.143l-3.428 3.428h-3.429l-3 3v-3H6.857V1.714h13.714Z" /></svg>
        </PlatformIcon>
    );
}

const errorOf = (err: unknown) => (err as { response?: { data?: { code?: string; detail?: string } } }).response?.data ?? {};

/** «Mis cuentas»: conectar y desconectar Twitch, Kick y Discord. Nada se une sin que la persona vea antes qué se va a juntar. */
export default function ConnectionsGroup({ brand, addToast }: { brand: string; addToast: (message: string, type: 'success' | 'error') => void }) {
    const { t, i18n } = useTranslation('settings');
    const [items, setItems] = useState<Connection[] | null>(null);
    const [canConnect, setCanConnect] = useState(true);
    const [failed, setFailed] = useState(false);
    const [code] = useState(() => new URLSearchParams(window.location.search).get('connect'));
    const [preview, setPreview] = useState<Preview | null>(null);
    const [leaving, setLeaving] = useState<Connection | null>(null);
    const [error, setError] = useState<string | null>(null);
    const [busy, setBusy] = useState(false);

    const describe = useCallback((e: { code?: string; detail?: string }) => {
        const [platform, name] = (e.detail ?? '').split(':');
        const known = ['expired', 'platform_taken', 'other_has_same', 'last_one', 'not_available', 'cancelled', 'changed', 'account_other_tenant', 'channel_quota_reached'];
        return t(`connections.errors.${e.code && known.includes(e.code) ? e.code : 'failed'}`, { name: name ?? platform, platform: PLATFORM_NAMES[platform as Platform] ?? '' });
    }, [t]);

    const load = useCallback(() => {
        setFailed(false);
        api.get('/me/connections').then((r) => { setItems(r.data.connections); setCanConnect(r.data.canConnect); }).catch(() => setFailed(true));
    }, []);

    useEffect(() => {
        load();
        const connectError = new URLSearchParams(window.location.search).get('connect_error');
        if (code || connectError) window.history.replaceState({}, '', '/settings?tab=account');
        if (connectError) setError(describe({ code: connectError }));
        if (code) api.get(`/me/connections/pending/${code}`).then((r) => setPreview(r.data)).catch((err) => setError(describe(errorOf(err))));
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, []);

    const finish = (token: string, message: string) => {
        // La sesión puede pasar a otro canal de la misma persona: se recarga todo con el token nuevo.
        localStorage.setItem('token', token);
        sessionStorage.setItem('settings_notice', message);
        window.location.href = '/settings?tab=account';
    };
    const run = async (action: () => Promise<void>) => {
        setBusy(true);
        setError(null);
        try { await action(); } catch (err) { setError(describe(errorOf(err))); setPreview(null); setLeaving(null); setBusy(false); }
    };
    const start = (p: Platform) => run(async () => { const r = await api.post(START[p]); window.location.href = r.data.url; });
    const confirm = (p: Preview) => run(async () => {
        const r = await api.post(`/me/connections/pending/${code}`);
        finish(r.data.token, t('connections.done', { platform: PLATFORM_NAMES[p.platform] }));
    });
    const disconnect = (c: Connection) => run(async () => {
        const r = await api.delete(`/me/connections/${c.platform}`);
        finish(r.data.token, t('connections.undone', { platform: PLATFORM_NAMES[c.platform] }));
    });

    useEffect(() => {
        const notice = sessionStorage.getItem('settings_notice');
        if (!notice) return;
        sessionStorage.removeItem('settings_notice');
        addToast(notice, 'success');
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, []);

    const n = (v: number) => v.toLocaleString(i18n.language);
    const plan = (tier: string) => tier.charAt(0).toUpperCase() + tier.slice(1);

    return (
        <SettingsGroup title={t('connections.title')} description={t('connections.description', { brand })}>
            {error && (
                <div role="alert" className="px-5 4xl:px-7 py-3 text-sm 4xl:text-base text-ds-danger flex items-center justify-between gap-3">
                    <span>{error}</span>
                    <Button variant="ghost" size="sm" onClick={() => setError(null)}>{t('connections.close')}</Button>
                </div>
            )}
            {failed && (
                <div className="px-5 4xl:px-7 py-4 text-sm 4xl:text-base text-ds-soft flex items-center justify-between gap-3">
                    <span>{t('connections.loadFailed')}</span>
                    <Button variant="secondary" size="sm" onClick={load}>{t('connections.retry')}</Button>
                </div>
            )}
            {!items && !failed && <div className="px-5 4xl:px-7 py-4 text-sm 4xl:text-base text-ds-soft">{t('connections.loading')}</div>}
            {items?.map((c) => (
                <SettingsRow
                    key={c.platform}
                    icon={<ConnectionIcon platform={c.platform} />}
                    title={PLATFORM_NAMES[c.platform]}
                    description={c.connected
                        ? <><Linked>{c.name}</Linked>{c.isCurrent && <span className="ml-2">{t('connections.current')}</span>}{!c.canDisconnect && <span className="block">{t('connections.onlyOne')}</span>}</>
                        : t(`connections.why.${c.platform}`)}
                >
                    {!c.connected && canConnect && <Button variant="secondary" disabled={busy} onClick={() => start(c.platform)}>{t('connections.connect')}</Button>}
                    {c.connected && c.canDisconnect && <Button variant="ghost" disabled={busy} onClick={() => setLeaving(c)}>{t('connections.disconnect')}</Button>}
                </SettingsRow>
            ))}
            {items?.some((c) => c.platform === 'kick' && c.connected) && <KickEventsNotice />}

            {(preview || leaving) && (
                <div className="fixed inset-0 z-50 flex items-center justify-center p-4 bg-black/60">
                    {preview && (
                        <Modal
                            title={t(preview.alreadyConnected ? 'connections.preview.againTitle' : 'connections.preview.title', { platform: PLATFORM_NAMES[preview.platform], name: preview.name })}
                            onClose={busy ? undefined : () => setPreview(null)}
                            actions={<>
                                <Button variant="ghost" disabled={busy} onClick={() => setPreview(null)}>{t('connections.cancel')}</Button>
                                <Button loading={busy} disabled={busy} onClick={() => confirm(preview)}>{t(preview.alreadyConnected ? 'connections.preview.renew' : 'connections.preview.confirm')}</Button>
                            </>}
                        >
                            {preview.alreadyConnected ? <p>{t('connections.preview.again')}</p> : !preview.hasOwnAccount ? <p>{t('connections.preview.fresh', { brand })}</p> : (
                                <div className="space-y-3">
                                    <p>{t('connections.preview.joins', { brand })}</p>
                                    <dl className="divide-y divide-ds-border border-y border-ds-border">
                                        <Line label={t('connections.preview.accounts')} value={preview.joining.map((j) => `${PLATFORM_NAMES[j.platform]} (${j.name})`).join(', ')} />
                                        <Line label="DecaCoins" value={preview.coinsAdded ? `${n(preview.coins)} + ${n(preview.coinsAdded)} = ${n(preview.coins + preview.coinsAdded)}` : n(preview.coins)} />
                                        <Line label={t('connections.preview.plan')} value={plan(preview.tierAfter)} />
                                        {preview.cards > 0 && <Line label={t('connections.preview.cards')} value={`+${n(preview.cards)}`} />}
                                        {preview.gameAccounts > 0 && <Line label={t('connections.preview.games')} value={`+${n(preview.gameAccounts)}`} />}
                                    </dl>
                                    <p>{t('connections.preview.config')}</p>
                                </div>
                            )}
                        </Modal>
                    )}
                    {leaving && (
                        <Modal
                            title={t('connections.leave.title', { platform: PLATFORM_NAMES[leaving.platform], name: leaving.name })}
                            onClose={busy ? undefined : () => setLeaving(null)}
                            actions={<>
                                <Button variant="ghost" disabled={busy} onClick={() => setLeaving(null)}>{t('connections.cancel')}</Button>
                                <Button variant="danger" loading={busy} disabled={busy} onClick={() => disconnect(leaving)}>{t('connections.disconnect')}</Button>
                            </>}
                        >
                            <div className="space-y-3">
                                <p>{t(`connections.leave.${leaving.platform === 'discord' ? 'discord' : 'channel'}`, { platform: PLATFORM_NAMES[leaving.platform] })}</p>
                                <p>{t('connections.leave.stays')}</p>
                                {leaving.paidTier && <p className="text-ds-warn">{t('connections.leave.plan', { plan: plan(leaving.paidTier) })}</p>}
                            </div>
                        </Modal>
                    )}
                </div>
            )}
        </SettingsGroup>
    );
}

function Line({ label, value }: { label: string; value: string }) {
    return <div className="flex justify-between gap-4 py-2"><dt>{label}</dt><dd className="font-bold text-ds-text text-right">{value}</dd></div>;
}
