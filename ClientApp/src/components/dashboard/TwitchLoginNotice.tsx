import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import api from '../../services/api';
import { Alert } from '../ds';

/** Aviso en el inicio del panel: Twitch ya no acepta el permiso del canal y solo se arregla volviendo a entrar. Se va solo al hacerlo. */
export function TwitchLoginNotice() {
    const { t } = useTranslation('dashboard');
    const [status, setStatus] = useState<{ needsLogin: boolean; isOwner: boolean } | null>(null);

    useEffect(() => {
        let alive = true;
        api.get('/twitch-login/status')
            .then(res => { if (alive && res.data?.success) setStatus(res.data); })
            .catch(() => { /* sin aviso */ });
        return () => { alive = false; };
    }, []);

    if (!status?.needsLogin) return null;
    return (
        <div className="mb-6">
            <Alert tone="warn" title={t('twitchLogin.title')}>
                {t(status.isOwner ? 'twitchLogin.owner' : 'twitchLogin.other')}
                {status.isOwner && (
                    <div className="mt-3">
                        <a className="ds-btn ds-btn--primary" href={`/api/auth/login?redirect=${encodeURIComponent('/dashboard')}`}>{t('twitchLogin.login')}</a>
                    </div>
                )}
            </Alert>
        </div>
    );
}
