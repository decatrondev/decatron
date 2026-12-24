import { useEffect, useState } from 'react';
import { Navigate, useLocation, useNavigate } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { usePermissions } from '../../hooks/usePermissions';
import api from '../../services/api';
import SoundAlerts from './SoundAlerts';
import SoundLibraryDraft from './SoundLibraryDraft';
import { WELCOME_KEY } from './sound-library-draft/Welcome';

const PATH = '/overlays/sound-alerts';

/**
 * Una sola dirección para las alertas de sonido: con la biblioteca encendida en la cuenta (sound_board_channels.enabled) es el panel
 * nuevo; sin ella, el de siempre. Si no se puede saber, el de siempre. Con la biblioteca abierta a todos (SoundOpening.cs), la cuenta
 * pasa sola al abrir esta página.
 */
export default function SoundAlertsGate({ draft = false }: { /** La dirección anterior del panel nuevo: lleva a la única, o muestra el ejemplo. */ draft?: boolean }) {
    const { t } = useTranslation('soundlibrary');
    const navigate = useNavigate();
    const { search } = useLocation();
    const { hasMinimumLevel, loading } = usePermissions();
    const [library, setLibrary] = useState<boolean | null>(null);
    useEffect(() => {
        let alive = true;
        (async () => {
            const st = (await api.get('/sound-library/status')).data;
            if (st?.enabled || !st?.canOpen || draft) return !!st?.enabled;
            // Abierta a todos y esta cuenta todavía no pasó: se arma el tablero con lo que ya tiene. Si falla, el panel de siempre.
            const r = (await api.post('/sound-library/open')).data;
            if (r?.justOpened) { try { localStorage.setItem(WELCOME_KEY, String(r.buttons ?? 0)); } catch { /* sin storage */ } }
            return !!r?.enabled;
        })().then(v => { if (alive) setLibrary(v); }).catch(() => { if (alive) setLibrary(false); });
        return () => { alive = false; };
    }, [draft]);
    const denied = !loading && !hasMinimumLevel('moderation');
    useEffect(() => { if (denied) navigate('/dashboard'); }, [denied, navigate]);

    if (library === null || loading || denied) return <div className="min-h-screen bg-ds-bg p-10 text-center text-ds-soft">{t('live.loading')}</div>;
    if (draft) return library ? <Navigate to={PATH + search} replace /> : <SoundLibraryDraft />;
    return library ? <SoundLibraryDraft /> : <SoundAlerts />;
}
