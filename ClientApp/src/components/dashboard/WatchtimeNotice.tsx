import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import api from '../../services/api';
import { usePlanModules } from '../../contexts/PlanModulesContext';
import { Alert } from '../ds';

/**
 * Aviso en el inicio del panel: falta el permiso de Twitch para contar a quienes miran sin escribir.
 * Es el mismo de la pantalla de Watchtime; solo sale con `needs_login`, así que se va solo al aceptar el permiso
 * o al apagar «Contar a quienes no escriben».
 */
export function WatchtimeNotice() {
    const { t } = useTranslation('watchtime');
    const { has } = usePlanModules();
    const enabled = has('cmd_watchtime');
    const [status, setStatus] = useState<{ lurkers: string; isOwner: boolean } | null>(null);

    useEffect(() => {
        if (!enabled) return;
        let alive = true;
        api.get('/watchtime/status')
            .then(res => { if (alive && res.data?.success) setStatus(res.data); })
            .catch(() => { /* sin aviso */ });
        return () => { alive = false; };
    }, [enabled]);

    if (!enabled || status?.lurkers !== 'needs_login') return null;
    return (
        <div className="mb-6">
            <Alert tone="warn" title={t('lurkers.dashboardTitle')}>
                {t(status.isOwner ? 'lurkers.owner' : 'lurkers.other')}
                {status.isOwner && (
                    <div className="mt-3">
                        <a className="ds-btn ds-btn--primary" href={`/api/auth/login?redirect=${encodeURIComponent('/dashboard')}`}>{t('lurkers.login')}</a>
                    </div>
                )}
            </Alert>
        </div>
    );
}
