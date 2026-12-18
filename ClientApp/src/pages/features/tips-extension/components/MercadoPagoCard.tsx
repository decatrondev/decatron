/**
 * Mercado Pago (MP1): el dueño del canal conecta su propia cuenta para recibir pagos a su nombre.
 * Se muestra solo si el backend dice que está disponible para esta cuenta (lanzamiento por etapas).
 */
import { useCallback, useEffect, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { Check, ExternalLink, Unlink, AlertTriangle, Wallet, KeyRound, ChevronDown } from 'lucide-react';

interface MpStatus {
    available: boolean;
    isOwner?: boolean;
    connected?: boolean;
    status?: 'connected' | 'revoked' | 'refresh_failed' | null;
    siteId?: string | null;
    siteSupported?: boolean;
    currency?: string | null;
    nickname?: string | null;
    liveMode?: boolean;
    testMode?: boolean;
    testChannel?: boolean;
    notTestUser?: boolean;
    authMode?: 'oauth' | 'own' | null;
}

/** Panel de aplicaciones de Mercado Pago Developers (redirige al país de la cuenta). */
const MP_APPS_URL = 'https://www.mercadopago.com/developers/panel/app';

const cardClass = 'rounded-lg border border-ds-border bg-ds-surface p-6';

/** El bot autentica con el token de la sesión en la cabecera (no con cookies). */
const authHeaders = (): HeadersInit => ({ Authorization: `Bearer ${localStorage.getItem('token') ?? ''}` });

export default function MercadoPagoCard() {
    const { t } = useTranslation('features');
    const [searchParams, setSearchParams] = useSearchParams();
    const [st, setSt] = useState<MpStatus | null>(null);
    const [busy, setBusy] = useState(false);
    const [confirming, setConfirming] = useState(false);
    const [notice, setNotice] = useState<{ ok: boolean; text: string } | null>(null);
    const [ownOpen, setOwnOpen] = useState(false);
    const [ownId, setOwnId] = useState('');
    const [ownSecret, setOwnSecret] = useState('');

    const load = useCallback(async () => {
        try {
            const r = await fetch('/api/tips/mercadopago/status', { headers: authHeaders() });
            setSt(r.ok ? await r.json() : { available: false });
        } catch {
            setSt({ available: false });
        }
    }, []);

    useEffect(() => { load(); }, [load]);

    // Vuelta desde Mercado Pago: ?mp=success | ?mp=error&reason=...
    useEffect(() => {
        const mp = searchParams.get('mp');
        if (!mp) return;
        const reason = searchParams.get('reason') || 'unknown';
        setNotice(mp === 'success'
            ? { ok: true, text: t('tipsConfig.mp.connectedOk') }
            : { ok: false, text: t(`tipsConfig.mp.errors.${reason}`, { defaultValue: t('tipsConfig.mp.errors.unknown') }) });
        const next = new URLSearchParams(searchParams);
        next.delete('mp'); next.delete('reason');
        setSearchParams(next, { replace: true });
        load();
    }, [searchParams, setSearchParams, t, load]);

    if (!st || !st.available) return null;

    const connect = async () => {
        setBusy(true);
        try {
            const r = await fetch('/api/tips/mercadopago/connect', { headers: authHeaders() });
            const data = await r.json().catch(() => ({}));
            if (r.ok && data.authUrl) { window.location.href = data.authUrl; return; }
            setNotice({ ok: false, text: t(`tipsConfig.mp.errors.${data.error || 'unknown'}`, { defaultValue: t('tipsConfig.mp.errors.unknown') }) });
        } catch {
            setNotice({ ok: false, text: t('tipsConfig.mp.errors.unknown') });
        }
        setBusy(false);
    };

    const connectOwn = async () => {
        setBusy(true);
        try {
            const r = await fetch('/api/tips/mercadopago/connect-own', {
                method: 'POST',
                headers: { ...authHeaders(), 'Content-Type': 'application/json' },
                body: JSON.stringify({ clientId: ownId.trim(), clientSecret: ownSecret.trim() }),
            });
            const data = await r.json().catch(() => ({}));
            if (r.ok) {
                setNotice({ ok: true, text: t('tipsConfig.mp.connectedOk') });
                setOwnOpen(false); setOwnId(''); setOwnSecret('');
            } else {
                setNotice({ ok: false, text: t(`tipsConfig.mp.errors.${data.error || 'unknown'}`, { defaultValue: t('tipsConfig.mp.errors.unknown') }) });
            }
        } catch {
            setNotice({ ok: false, text: t('tipsConfig.mp.errors.unknown') });
        }
        setBusy(false);
        load();
    };

    const disconnect = async () => {
        if (!confirming) { setConfirming(true); setTimeout(() => setConfirming(false), 4000); return; }
        setBusy(true);
        try {
            const r = await fetch('/api/tips/mercadopago/disconnect', { method: 'POST', headers: authHeaders() });
            if (r.ok) setNotice({ ok: true, text: t('tipsConfig.mp.disconnectedOk') });
        } catch { /* se recarga abajo */ }
        setConfirming(false);
        setBusy(false);
        load();
    };

    const usable = st.connected && st.status === 'connected';
    const country = st.siteId ? t(`tipsConfig.mp.sites.${st.siteId}`, { defaultValue: st.siteId }) : '';
    const own = st.authMode === 'own';
    // Siempre a mano para el dueño (también para pasar de «Conectar» a credenciales propias), salvo que ya cobre con ellas.
    const canUseOwn = st.isOwner && !(own && usable);

    return (
        <div className={cardClass}>
            <div className="flex flex-col gap-4 sm:flex-row sm:items-center sm:justify-between">
                <div className="flex items-center gap-4 min-w-0">
                    <div className={`w-14 h-14 shrink-0 rounded-lg flex items-center justify-center ${usable ? 'bg-ds-ok/10' : 'bg-ds-bg'}`}>
                        <Wallet className={`w-7 h-7 ${usable ? 'text-ds-ok' : 'text-ds-soft'}`} />
                    </div>
                    <div className="min-w-0">
                        <h2 className="text-lg font-bold text-ds-text">{t('tipsConfig.mp.title')}</h2>
                        {usable ? (
                            <div className="flex flex-wrap items-center gap-x-2 gap-y-1 mt-1 text-sm">
                                <Check className="w-4 h-4 text-ds-ok" />
                                <span className="text-ds-ok font-semibold">{t('tipsConfig.connected')}</span>
                                {st.nickname && <span className="text-ds-soft">· {st.nickname}</span>}
                                {country && <span className="text-ds-soft">· {country}{st.currency ? ` (${st.currency})` : ''}</span>}
                                {own && <span className="text-ds-soft">· {t('tipsConfig.mp.own.connectedWith')}</span>}
                                {(!st.liveMode || st.testMode) && <span className="rounded border border-ds-warn/40 bg-ds-warn/10 px-2 py-0.5 text-xs text-ds-warn">{t('tipsConfig.mp.testMode')}</span>}
                            </div>
                        ) : (
                            <p className="text-sm text-ds-soft">{t('tipsConfig.mp.connectDesc')}</p>
                        )}
                        {st.testChannel && <p className="mt-2 text-sm text-ds-warn">{t('tipsConfig.mp.testChannel')}</p>}
                        {st.testChannel && !st.connected && <p className="mt-1 text-sm text-ds-soft">{t('tipsConfig.mp.testChannelSteps')}</p>}
                        {st.connected && st.notTestUser && <p className="mt-2 text-sm text-ds-danger font-semibold">{t('tipsConfig.mp.notTestUser')}</p>}
                    </div>
                </div>

                {st.isOwner && (st.connected ? (
                    <button
                        onClick={disconnect}
                        disabled={busy}
                        className="min-h-[44px] px-4 py-2 bg-ds-danger/10 text-ds-danger rounded-lg font-bold flex items-center justify-center gap-2 disabled:opacity-50"
                    >
                        <Unlink className="w-4 h-4" />
                        {confirming ? t('tipsConfig.mp.confirmDisconnect') : t('tipsConfig.disconnect')}
                    </button>
                ) : (
                    <button
                        onClick={connect}
                        disabled={busy}
                        className="min-h-[44px] px-6 py-3 bg-[#009ee3] hover:bg-[#008acb] text-white rounded-lg font-bold flex items-center justify-center gap-2 disabled:opacity-50"
                    >
                        {busy ? <div className="w-5 h-5 border-2 border-white border-t-transparent rounded-full animate-spin" /> : <ExternalLink className="w-5 h-5" />}
                        {busy ? t('tipsConfig.connecting') : t('tipsConfig.mp.connect')}
                    </button>
                ))}
            </div>

            {!st.isOwner && (
                <p className="mt-4 text-sm text-ds-soft">{t('tipsConfig.mp.ownerOnly')}</p>
            )}

            {usable && st.siteSupported === false && (
                <Warn text={t('tipsConfig.mp.siteUnsupported', { country })} />
            )}
            {st.connected && st.status === 'revoked' && (
                <Warn text={t('tipsConfig.mp.revoked')} />
            )}
            {st.connected && st.status === 'refresh_failed' && (
                <Warn text={t(own ? 'tipsConfig.mp.own.refreshFailed' : 'tipsConfig.mp.refreshFailed')} />
            )}

            {canUseOwn && (
                <div className="mt-4 rounded-lg border border-ds-border bg-ds-bg p-4">
                    <p className="text-sm text-ds-soft">{t('tipsConfig.mp.own.hint')}</p>
                    <button
                        type="button"
                        onClick={() => setOwnOpen(o => !o)}
                        aria-expanded={ownOpen}
                        className="mt-3 min-h-[44px] w-full sm:w-auto px-4 py-2 rounded-lg border-2 border-[#009ee3] text-ds-text font-bold flex items-center justify-center gap-2 hover:bg-[#009ee3]/10"
                    >
                        <KeyRound className="w-4 h-4 shrink-0" />
                        <span className="min-w-0 text-left">{t('tipsConfig.mp.own.toggle')}</span>
                        <ChevronDown className={`w-4 h-4 shrink-0 transition-transform ${ownOpen ? 'rotate-180' : ''}`} />
                    </button>

                    {ownOpen && (
                        <div className="mt-4 space-y-4">
                            <div className="rounded-lg border border-ds-border bg-ds-surface p-4 text-sm text-ds-text">
                                <p className="font-semibold">{t('tipsConfig.mp.own.howTitle')}</p>
                                <ol className="mt-2 list-decimal space-y-1 pl-5 text-ds-soft">
                                    <li>
                                        {t('tipsConfig.mp.own.step1')}{' '}
                                        <a href={MP_APPS_URL} target="_blank" rel="noopener noreferrer" className="inline-flex items-center gap-1 text-ds-accent-text underline">
                                            {t('tipsConfig.mp.own.openPanel')} <ExternalLink className="w-3 h-3" />
                                        </a>
                                    </li>
                                    <li>{t('tipsConfig.mp.own.step2')}</li>
                                    <li>{t('tipsConfig.mp.own.step3')}</li>
                                </ol>
                                <p className="mt-3 font-semibold text-ds-warn">{t('tipsConfig.mp.own.important')}</p>
                                <p className="mt-2 text-xs text-ds-soft">{t('tipsConfig.mp.own.noCreds')}</p>
                            </div>
                            <label className="block text-sm">
                                <span className="font-semibold text-ds-text">{t('tipsConfig.mp.own.clientId')}</span>
                                <input
                                    value={ownId}
                                    onChange={e => setOwnId(e.target.value)}
                                    inputMode="numeric"
                                    autoComplete="off"
                                    spellCheck={false}
                                    maxLength={30}
                                    className="mt-1 w-full min-h-[44px] rounded-lg border border-ds-border bg-ds-surface px-3 py-2 text-ds-text"
                                />
                            </label>
                            <label className="block text-sm">
                                <span className="font-semibold text-ds-text">{t('tipsConfig.mp.own.clientSecret')}</span>
                                <input
                                    type="password"
                                    value={ownSecret}
                                    onChange={e => setOwnSecret(e.target.value)}
                                    autoComplete="new-password"
                                    spellCheck={false}
                                    maxLength={100}
                                    className="mt-1 w-full min-h-[44px] rounded-lg border border-ds-border bg-ds-surface px-3 py-2 text-ds-text"
                                />
                                <span className="mt-1 block text-xs text-ds-soft">{t('tipsConfig.mp.own.secretNote')}</span>
                            </label>
                            <button
                                type="button"
                                onClick={connectOwn}
                                disabled={busy || !ownId.trim() || !ownSecret.trim()}
                                className="min-h-[44px] w-full sm:w-auto px-6 py-3 bg-[#009ee3] hover:bg-[#008acb] text-white rounded-lg font-bold flex items-center justify-center gap-2 disabled:opacity-50"
                            >
                                {busy ? <div className="w-5 h-5 border-2 border-white border-t-transparent rounded-full animate-spin" /> : <KeyRound className="w-5 h-5" />}
                                {busy ? t('tipsConfig.connecting') : t('tipsConfig.mp.own.save')}
                            </button>
                        </div>
                    )}
                </div>
            )}

            {usable && (
                <div className="mt-4 p-4 bg-ds-ok/10 border border-ds-ok/40 rounded-lg text-sm text-ds-ok">
                    {t('tipsConfig.mp.moneyGoesTo')}
                </div>
            )}

            {notice && (
                <div className={`mt-4 p-3 rounded-lg text-sm border ${notice.ok ? 'bg-ds-ok/10 border-ds-ok/40 text-ds-ok' : 'bg-ds-danger/10 border-ds-danger/40 text-ds-danger'}`}>
                    {notice.text}
                </div>
            )}
        </div>
    );
}

function Warn({ text }: { text: string }) {
    return (
        <div className="mt-4 p-4 rounded-lg border border-ds-warn/40 bg-ds-warn/10 text-sm text-ds-warn flex items-start gap-3">
            <AlertTriangle className="w-5 h-5 shrink-0 mt-0.5" />
            <span>{text}</span>
        </div>
    );
}
