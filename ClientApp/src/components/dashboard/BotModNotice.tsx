import { useEffect, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import api from '../../services/api';
import { Alert, Button } from '../ds';
import ModalShell from './ModalShell';

interface Status { state: 'mod' | 'not_mod' | 'unknown' | 'unavailable'; canManage: boolean; isOwner: boolean; channelId: number; bot: string }
type Result = 'ok' | 'needs_login' | 'banned' | 'vip' | 'failed';

const SNOOZE_MS = 24 * 60 * 60 * 1000;
const LOGIN_URL = `/api/auth/login?redirect=${encodeURIComponent('/dashboard')}`;

const snoozeKey = (channelId: number) => `botModSnooze:${channelId}`;
const isSnoozed = (channelId: number) => {
    try {
        const at = Number(localStorage.getItem(snoozeKey(channelId)));
        return at > 0 && Date.now() - at < SNOOZE_MS;
    } catch { return false; }
};
const snooze = (channelId: number) => {
    try { localStorage.setItem(snoozeKey(channelId), String(Date.now())); } catch { /* sin almacenamiento: vuelve a salir */ }
};

/**
 * El bot no es moderador del canal: ventana con el botón para dárselo y, si se cierra, un aviso fijo en el inicio. Solo sale cuando
 * Twitch lo confirma y quien mira puede arreglarlo. Si no se puede comprobar, o no puede arreglarlo, queda `fallback` (el aviso de
 * siempre, con el comando /mod).
 */
export function BotModNotice({ fallback }: { fallback: ReactNode }) {
    const { t } = useTranslation('dashboard');
    const [status, setStatus] = useState<Status | null>(null);
    const [failed, setFailed] = useState(false);
    const [open, setOpen] = useState(false);
    const [saving, setSaving] = useState(false);
    const [result, setResult] = useState<Result | null>(null);

    useEffect(() => {
        let alive = true;
        api.get('/bot-mod')
            .then(res => {
                if (!alive) return;
                if (!res.data?.success) { setFailed(true); return; }
                setStatus(res.data);
                if (res.data.state === 'not_mod' && res.data.canManage && !isSnoozed(res.data.channelId)) setOpen(true);
            })
            .catch(() => { if (alive) setFailed(true); });
        return () => { alive = false; };
    }, []);

    if (failed) return <>{fallback}</>;
    if (!status) return null;

    const give = async () => {
        setSaving(true);
        try {
            const res = await api.post('/bot-mod');
            setResult((res.data?.result as Result) ?? 'failed');
        } catch {
            setResult('failed');
        } finally {
            setSaving(false);
        }
    };
    const close = () => {
        setOpen(false);
        if (result === 'ok') setStatus({ ...status, state: 'mod' });
        else snooze(status.channelId);
        setResult(null);
    };

    const pending = status.state === 'not_mod';
    if (!pending) return status.state === 'unknown' ? <>{fallback}</> : null;
    if (!status.canManage) return <>{fallback}</>;

    const bot = status.bot;
    const body = result === null ? t('botMod.body', { bot })
        : result === 'needs_login' ? t(status.isOwner ? 'botMod.needsLogin' : 'botMod.needsLoginOther')
            : t(`botMod.${result}`, { bot });
    const canRetry = result === null || result === 'failed' || result === 'banned' || result === 'vip';

    return (
        <>
            <div className="mb-6">
                <Alert tone="warn" title={t('botMod.alertTitle')}>
                    {t('botMod.body', { bot })}
                    <div className="mt-3"><Button onClick={() => { setResult(null); setOpen(true); }}>{t('botMod.give')}</Button></div>
                </Alert>
            </div>
            {open && (
                <ModalShell
                    title={t(result === 'ok' ? 'botMod.doneTitle' : 'botMod.title')}
                    onClose={saving ? undefined : close}
                    actions={result === 'ok' ? <Button onClick={close}>{t('botMod.close')}</Button> : <>
                        <Button variant="secondary" disabled={saving} onClick={close}>{t(canRetry ? 'botMod.later' : 'botMod.close')}</Button>
                        {canRetry && <Button loading={saving} disabled={saving} onClick={give}>{t(result === null ? 'botMod.give' : 'botMod.retry')}</Button>}
                        {result === 'needs_login' && status.isOwner && <a className="ds-btn ds-btn--primary" href={LOGIN_URL}>{t('botMod.login')}</a>}
                    </>}
                >
                    {result === null || result === 'ok' ? <p>{body}</p> : <div className="mt-3"><Alert tone={result === 'needs_login' ? 'warn' : 'danger'}>{body}</Alert></div>}
                </ModalShell>
            )}
        </>
    );
}
