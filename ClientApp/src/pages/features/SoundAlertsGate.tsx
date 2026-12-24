import { useEffect, useState } from 'react';
import { Navigate, useLocation, useNavigate } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { usePermissions } from '../../hooks/usePermissions';
import api from '../../services/api';
import SoundAlerts from './SoundAlerts';
import SoundLibraryDraft from './SoundLibraryDraft';

const PATH = '/overlays/sound-alerts';

/**
 * Una sola dirección para las alertas de sonido: con la biblioteca encendida en la cuenta (sound_board_channels.enabled) es el panel
 * nuevo; sin ella, el de siempre. Si no se puede saber, el de siempre. Al abrir la biblioteca a todos, la vista vieja se retira aquí.
 */
export default function SoundAlertsGate({ draft = false }: { /** La dirección anterior del panel nuevo: lleva a la única, o muestra el ejemplo. */ draft?: boolean }) {
    const { t } = useTranslation('soundlibrary');
    const navigate = useNavigate();
    const { search } = useLocation();
    const { hasMinimumLevel, loading } = usePermissions();
    const [library, setLibrary] = useState<boolean | null>(null);
    useEffect(() => {
        let alive = true;
        api.get('/sound-library/status').then(r => { if (alive) setLibrary(!!r.data?.enabled); }).catch(() => { if (alive) setLibrary(false); });
        return () => { alive = false; };
    }, []);
    const denied = !loading && !hasMinimumLevel('moderation');
    useEffect(() => { if (denied) navigate('/dashboard'); }, [denied, navigate]);

    if (library === null || loading || denied) return <div className="min-h-screen bg-ds-bg p-10 text-center text-ds-soft">{t('live.loading')}</div>;
    if (draft) return library ? <Navigate to={PATH + search} replace /> : <SoundLibraryDraft />;
    return library ? <SoundLibraryDraft /> : <SoundAlerts />;
}
