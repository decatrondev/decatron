import { useCallback, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { CheckCircle, Coins, Link2, MessageSquare, SlidersHorizontal } from 'lucide-react';
import api from '../../services/api';
import { Button, Modal } from '../../components/ds';
import KickEventsNotice from '../settings/KickEventsNotice';
import { useTenantName } from '../../hooks/useTenantName';

type Platform = 'twitch' | 'kick' | 'discord';
interface Connection { platform: Platform; connected: boolean; name: string | null; avatar: string | null; isCurrent: boolean; canDisconnect: boolean; paidTier: string | null }
interface Preview {
    platform: Platform; name: string; avatar: string | null; alreadyConnected: boolean; hasOwnAccount: boolean;
    joining: { platform: Platform; name: string }[];
    coins: number; coinsAdded: number; tier: string; tierAfter: string; cards: number; gameAccounts: number;
}

const PLATFORM_NAMES: Record<Platform, string> = { twitch: 'Twitch', kick: 'Kick', discord: 'Discord' };
const START: Record<Platform, string> = { twitch: '/auth/link-twitch-start', kick: '/auth/kick/link-start', discord: '/auth/discord/link-start' };

const COLORS: Record<Platform, string> = { twitch: '#9146FF', kick: '#53FC18', discord: '#5865F2' };

function PlatformMark({ platform, className }: { platform: Platform; className: string }) {
    if (platform === 'kick') return <span className={`${className} inline-flex items-center justify-center font-black text-[1.25em] leading-none`}>K</span>;
    if (platform === 'discord') return <MessageSquare className={className} />;
    return <svg className={className} viewBox="0 0 24 24" fill="currentColor" aria-hidden><path d="M11.571 4.714h1.715v5.143H11.57zm4.715 0H18v5.143h-1.714zM6 0L1.714 4.286v15.428h5.143V24l4.286-4.286h3.428L22.286 12V0zm14.571 11.143l-3.428 3.428h-3.429l-3 3v-3H6.857V1.714h13.714Z" /></svg>;
}

const errorOf = (err: unknown) => (err as { response?: { data?: { code?: string; detail?: string } } }).response?.data ?? {};

interface Identity { isOwner: boolean; owner: { login: string; displayName: string | null; profileImageUrl: string | null }; platforms: { twitch: { login: string } | null; kick: { username: string | null } | null; discord: boolean } }

/** Cuentas de la persona cuyo canal se está administrando: solo para verlas. */
const readOnly = ({ owner, platforms: p }: Identity): Connection[] => {
    const one = (platform: Platform, connected: boolean, name?: string | null, avatar?: string | null): Connection => ({ platform, connected, name: name ?? null, avatar: avatar ?? null, isCurrent: false, canDisconnect: false, paidTier: null });
    return [one('twitch', !!p.twitch, p.twitch?.login, owner.profileImageUrl), one('kick', !!p.kick, p.kick?.username), one('discord', p.discord)];
};

/** «Mis cuentas» (/me/account): las tres plataformas de la persona. Nada se une sin que vea antes qué se va a juntar.
 *  Con el canal de otra persona elegido en el selector muestra las de esa persona, sin botones: unir cuentas solo puede hacerlo su dueño. */
export default function MeAccount() {
    const brand = useTenantName() ?? 'Decatron';
    const { t, i18n } = useTranslation('settings');
    const [items, setItems] = useState<Connection[] | null>(null);
    const [canConnect, setCanConnect] = useState(true);
    const [failed, setFailed] = useState(false);
    const [other, setOther] = useState<string | null>(null);
    const [denied, setDenied] = useState(false);
    const [code] = useState(() => new URLSearchParams(window.location.search).get('connect'));
    const [preview, setPreview] = useState<Preview | null>(null);
    const [leaving, setLeaving] = useState<Connection | null>(null);
    const [error, setError] = useState<string | null>(null);
    const [busy, setBusy] = useState(false);
    const [notice, setNotice] = useState<string | null>(null);
    const [coins, setCoins] = useState<number | null>(null);

    const describe = useCallback((e: { code?: string; detail?: string }) => {
        const [platform, name] = (e.detail ?? '').split(':');
        const known = ['expired', 'platform_taken', 'other_has_same', 'last_one', 'not_available', 'cancelled', 'changed', 'account_other_tenant', 'channel_quota_reached'];
        return t(`connections.errors.${e.code && known.includes(e.code) ? e.code : 'failed'}`, { name: name ?? platform, platform: PLATFORM_NAMES[platform as Platform] ?? '' });
    }, [t]);

    const load = useCallback(() => {
        setFailed(false);
        api.get<Identity>('/settings/channel-identity').then(async ({ data }) => {
            if (!data.isOwner) { setOther(data.owner.displayName || data.owner.login); setItems(readOnly(data)); return; }
            const r = await api.get('/me/connections');
            setItems(r.data.connections);
            setCanConnect(r.data.canConnect);
        }).catch((err) => { if (err?.response?.status === 403) setDenied(true); else setFailed(true); });
    }, []);

    useEffect(() => {
        load();
        api.get('/coins/balance').then((r) => setCoins(typeof r.data?.balance === 'number' ? r.data.balance : null)).catch(() => setCoins(null));
        const connectError = new URLSearchParams(window.location.search).get('connect_error');
        if (code || connectError) window.history.replaceState({}, '', '/me/account');
        if (connectError) setError(describe({ code: connectError }));
        if (code) api.get(`/me/connections/pending/${code}`).then((r) => setPreview(r.data)).catch((err) => setError(describe(errorOf(err))));
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, []);

    const finish = (token: string, message: string) => {
        // La sesión puede pasar a otro canal de la misma persona: se recarga todo con el token nuevo.
        localStorage.setItem('token', token);
        sessionStorage.setItem('connections_notice', message);
        window.location.href = '/me/account';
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
        const saved = sessionStorage.getItem('connections_notice');
        if (!saved) return;
        sessionStorage.removeItem('connections_notice');
        setNotice(saved);
    }, []);

    const n = (v: number) => v.toLocaleString(i18n.language);
    const plan = (tier: string) => tier.charAt(0).toUpperCase() + tier.slice(1);

    const linked = items?.filter((c) => c.connected).length ?? 0;

    return (
        <div className="font-onest max-w-[1400px] 4xl:max-w-[1900px] 5xl:max-w-[2500px] mx-auto space-y-6 4xl:space-y-8">
            <header className="flex flex-col sm:flex-row sm:items-end justify-between gap-4">
                <div>
                    <h1 className="text-3xl 4xl:text-4xl font-black text-ds-text">{other ? t('connections.viewing.title', { name: other }) : t('connections.title')}</h1>
                    <p className="text-ds-soft mt-2 4xl:text-lg max-w-3xl">{other ? t('connections.viewing.description', { name: other }) : t('connections.description', { brand })}</p>
                </div>
                {items && <p className="text-sm 4xl:text-base font-bold text-ds-text whitespace-nowrap">{t('connections.count', { count: linked, total: items.length })}</p>}
            </header>

            {notice && <div role="status" className="rounded-lg border border-ds-ok/30 bg-ds-ok/10 px-5 py-3 text-ds-ok font-semibold flex items-center gap-2"><CheckCircle className="w-4 h-4 flex-shrink-0" />{notice}</div>}
            {error && (
                <div role="alert" className="rounded-lg border border-ds-danger/30 bg-ds-danger/10 px-5 py-3 text-ds-danger flex items-center justify-between gap-3">
                    <span>{error}</span>
                    <Button variant="ghost" size="sm" onClick={() => setError(null)}>{t('connections.close')}</Button>
                </div>
            )}
            {failed && (
                <div className="rounded-lg border border-ds-border bg-ds-surface px-5 py-4 text-ds-soft flex items-center justify-between gap-3">
                    <span>{t('connections.loadFailed')}</span>
                    <Button variant="secondary" size="sm" onClick={load}>{t('connections.retry')}</Button>
                </div>
            )}
            {denied && <div className="rounded-lg border border-ds-border bg-ds-surface px-5 py-4 text-ds-soft">{t('connections.viewing.denied')}</div>}
            {!items && !failed && !denied && <p className="text-ds-soft">{t('connections.loading')}</p>}

            {items && (
                <div className="grid grid-cols-1 lg:grid-cols-3 gap-4 4xl:gap-6">
                    {items.map((c) => (
                        <section key={c.platform} aria-label={PLATFORM_NAMES[c.platform]} className={`rounded-lg bg-ds-surface p-6 4xl:p-8 flex flex-col border ${c.connected ? 'border-ds-border' : 'border-dashed border-ds-border'}`}>
                            <div className="flex items-center justify-between gap-3 text-sm 4xl:text-base">
                                <span className="inline-flex items-center gap-2 font-bold text-ds-text"><span style={{ color: COLORS[c.platform] }}><PlatformMark platform={c.platform} className="w-5 h-5" /></span>{PLATFORM_NAMES[c.platform]}</span>
                                {c.connected
                                    ? <span className="text-ds-ok inline-flex items-center gap-1 font-semibold"><CheckCircle className="w-4 h-4" />{t('connections.connected')}</span>
                                    : <span className="text-ds-soft">{t('connections.notConnected')}</span>}
                            </div>
                            <div className="flex flex-col items-center text-center py-8 4xl:py-10 flex-1">
                                <Avatar connection={c} />
                                {c.connected ? <>
                                    <p className="mt-4 text-xl 4xl:text-2xl font-black text-ds-text break-all">{c.name ?? PLATFORM_NAMES[c.platform]}</p>
                                    {!other && <p className="mt-1 text-sm 4xl:text-base text-ds-soft min-h-[1.5em]">{c.isCurrent ? t('connections.current') : !c.canDisconnect ? '' : t('connections.canSignIn')}</p>}
                                    {!other && !c.canDisconnect && <p className="mt-2 text-sm 4xl:text-base text-ds-soft">{t('connections.onlyOne')}</p>}
                                </> : other ? <p className="mt-4 4xl:text-lg text-ds-soft">{t('connections.viewing.missing', { name: other, platform: PLATFORM_NAMES[c.platform] })}</p> : <>
                                    <p className="mt-4 4xl:text-lg text-ds-text">{t(`connections.why.${c.platform}`)}</p>
                                    <p className="mt-2 text-sm 4xl:text-base text-ds-soft">{t('connections.already', { platform: PLATFORM_NAMES[c.platform] })}</p>
                                </>}
                            </div>
                            {!other && !c.connected && canConnect && <Button block size="lg" disabled={busy} icon={<Link2 className="w-4 h-4" />} onClick={() => start(c.platform)}>{t('connections.connectTo', { platform: PLATFORM_NAMES[c.platform] })}</Button>}
                            {c.connected && c.canDisconnect && <Button block variant="secondary" disabled={busy} onClick={() => setLeaving(c)}>{t('connections.disconnect')}</Button>}
                        </section>
                    ))}
                </div>
            )}
            {!other && items?.some((c) => c.platform === 'kick' && c.connected) && <KickEventsNotice />}

            {items && !other && (
                <div className="grid grid-cols-1 lg:grid-cols-2 gap-4 4xl:gap-6">
                    <Info icon={<Coins className="w-5 h-5" />} title={t('connections.shared.title')} lines={t('connections.shared.items', { returnObjects: true }) as string[]}
                        extra={coins !== null ? t('connections.shared.coins', { coins: n(coins) }) : undefined} />
                    <Info icon={<SlidersHorizontal className="w-5 h-5" />} title={t('connections.own.title')} lines={t('connections.own.items', { returnObjects: true }) as string[]} />
                </div>
            )}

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
        </div>
    );
}

function Line({ label, value }: { label: string; value: string }) {
    return <div className="flex justify-between gap-4 py-2"><dt>{label}</dt><dd className="font-bold text-ds-text text-right">{value}</dd></div>;
}

function Avatar({ connection: c }: { connection: Connection }) {
    const [broken, setBroken] = useState(false);
    const box = 'w-24 h-24 4xl:w-32 4xl:h-32 rounded-full flex items-center justify-center overflow-hidden bg-ds-bg border';
    if (c.connected && c.avatar && !broken) return <div className={`${box} border-ds-border`}><img src={c.avatar} alt="" className="w-full h-full object-cover" onError={() => setBroken(true)} /></div>;
    return <div className={`${box} ${c.connected ? 'border-ds-border' : 'border-dashed border-ds-border text-ds-soft'}`} style={c.connected ? { color: COLORS[c.platform] } : undefined}><PlatformMark platform={c.platform} className="w-9 h-9 4xl:w-12 4xl:h-12" /></div>;
}

function Info({ icon, title, lines, extra }: { icon: React.ReactNode; title: string; lines: string[]; extra?: string }) {
    return (
        <section className="rounded-lg border border-ds-border bg-ds-surface p-6 4xl:p-8">
            <h2 className="flex items-center gap-2 text-lg 4xl:text-xl font-extrabold text-ds-text"><span className="text-ds-accent-text">{icon}</span>{title}</h2>
            {extra && <p className="mt-3 font-bold text-ds-text 4xl:text-lg">{extra}</p>}
            <ul className="mt-3 space-y-1.5 text-ds-soft 4xl:text-lg list-disc pl-5">{lines.map((l) => <li key={l}>{l}</li>)}</ul>
        </section>
    );
}
