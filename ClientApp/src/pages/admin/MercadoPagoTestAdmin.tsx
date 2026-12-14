import { useCallback, useEffect, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { FlaskConical } from 'lucide-react';
import { Alert, Badge, Button, Input, Spinner } from '../../components/ds';
import { ConfigCard, ConfigHeader } from '../../components/dashboard/config';
import api from '../../services/api';

// Modo prueba de Mercado Pago por canal (.dev/plans/arbol-regalos). No es global: cada streamer cobra en su propia cuenta.

interface Row {
    channelOwnerId: number; login: string | null; display: string | null; createdAt: string;
    connection: { status: string; testMode: boolean; siteId: string; nickname: string | null; notTestUser: boolean } | null;
    testGifts: number;
}

export default function MercadoPagoTestAdmin() {
    const { t, i18n } = useTranslation('mptest');
    const navigate = useNavigate();
    const [rows, setRows] = useState<Row[] | null>(null);
    const [error, setError] = useState(false);
    const [login, setLogin] = useState('');
    const [busy, setBusy] = useState(false);
    const [note, setNote] = useState<{ ok: boolean; text: string } | null>(null);
    const [confirm, setConfirm] = useState<number | null>(null);

    const load = useCallback(async () => {
        try { setRows((await api.get('/admin/mercadopago/test-channels')).data); setError(false); }
        catch { setError(true); }
    }, []);
    useEffect(() => { load(); }, [load]);

    const add = async () => {
        if (!login.trim()) return;
        setBusy(true);
        try {
            await api.post('/admin/mercadopago/test-channels', { login: login.trim() });
            setNote({ ok: true, text: t('added') }); setLogin(''); await load();
        } catch (e: any) {
            const code = e?.response?.data?.error;
            setNote({ ok: false, text: code === 'live_connected' ? t('liveConnected') : code === 'channel_not_found' ? t('notFound') : t('failed') });
        } finally { setBusy(false); }
    };

    const remove = async (id: number) => {
        setBusy(true);
        try {
            const r = (await api.delete(`/admin/mercadopago/test-channels/${id}`)).data;
            setNote({ ok: true, text: t('removed', { gifts: r.gifts, payments: r.payments }) }); setConfirm(null); await load();
        } catch { setNote({ ok: false, text: t('failed') }); }
        finally { setBusy(false); }
    };

    if (error) return <div className="panel-scale"><Alert tone="danger">{t('loadFailed')}</Alert></div>;
    if (!rows) return <div className="flex items-center justify-center h-64"><Spinner /></div>;

    return (
        <div className="panel-scale space-y-6">
            <ConfigHeader onBack={() => navigate('/admin')} icon={<FlaskConical />} title={t('title')} subtitle={t('subtitle')} />
            <Alert tone="warn">{t('how')}</Alert>
            {note && <Alert tone={note.ok ? 'ok' : 'danger'}>{note.text}</Alert>}

            <ConfigCard icon={<FlaskConical />} title={t('addTitle')} hint={t('addHint')}>
                <div className="flex flex-wrap items-end gap-2">
                    <div className="w-full sm:w-72">
                        <Input aria-label={t('login')} placeholder={t('loginPlaceholder')} value={login}
                            onChange={e => setLogin(e.target.value)} onKeyDown={e => { if (e.key === 'Enter') add(); }} />
                    </div>
                    <Button onClick={add} disabled={busy || !login.trim()}>{t('add')}</Button>
                </div>
            </ConfigCard>

            <ConfigCard icon={<FlaskConical />} title={t('listTitle')}>
                {rows.length === 0 ? <p className="text-sm text-ds-soft">{t('empty')}</p> : (
                    <ul className="space-y-3">
                        {rows.map(r => (
                            <li key={r.channelOwnerId} className="p-4 rounded-lg bg-ds-bg border border-ds-border">
                                <div className="flex flex-wrap items-center justify-between gap-3">
                                    <div className="flex items-center gap-2 min-w-0">
                                        <span className="font-black text-ds-text truncate">{r.display ?? r.login ?? r.channelOwnerId}</span>
                                        {r.connection
                                            ? <Badge tone={r.connection.testMode ? 'ok' : 'danger'}>{r.connection.testMode ? t('connectedTest') : t('connectedLive')}</Badge>
                                            : <Badge>{t('notConnected')}</Badge>}
                                    </div>
                                    <span className="text-xs text-ds-soft">{t('since')}: {new Date(r.createdAt.endsWith('Z') ? r.createdAt : `${r.createdAt}Z`).toLocaleString(i18n.language)}</span>
                                </div>
                                {r.connection?.notTestUser && <div className="mt-3"><Alert tone="danger">{t('notTestUser', { nickname: r.connection.nickname ?? '?' })}</Alert></div>}
                                <div className="mt-3 flex flex-wrap items-center gap-x-6 gap-y-3">
                                    <span className="text-sm text-ds-soft">{t('testGifts')}: <b className="text-ds-text">{r.testGifts}</b></span>
                                    {r.connection?.nickname && <span className="text-sm text-ds-soft">{t('account')}: <b className="text-ds-text">{r.connection.nickname}</b> ({r.connection.siteId})</span>}
                                    <div className="ml-auto flex items-center gap-2">
                                        {confirm === r.channelOwnerId ? (
                                            <>
                                                <span className="text-sm text-ds-warn">{t('confirm')}</span>
                                                <Button variant="danger" size="sm" disabled={busy} onClick={() => remove(r.channelOwnerId)}>{t('confirmYes')}</Button>
                                                <Button variant="secondary" size="sm" onClick={() => setConfirm(null)}>{t('cancel')}</Button>
                                            </>
                                        ) : <Button variant="secondary" size="sm" onClick={() => setConfirm(r.channelOwnerId)}>{t('remove')}</Button>}
                                    </div>
                                </div>
                            </li>
                        ))}
                    </ul>
                )}
            </ConfigCard>
        </div>
    );
}
