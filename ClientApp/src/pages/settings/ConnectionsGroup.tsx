import { useNavigate } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { SettingsGroup, SettingsRow, Linked, linkButton } from './parts';
import KickEventsNotice from './KickEventsNotice';

/** Resumen de las cuentas en Ajustes. Conectar y desconectar se hace en su propia vista (/me/account). */
export default function ConnectionsGroup({ brand, twitch, kick, discord }: { brand: string; twitch: boolean; kick: boolean; discord: boolean }) {
    const { t } = useTranslation('settings');
    const navigate = useNavigate();
    const row = (title: string, on: boolean) => <SettingsRow title={title} description={on ? <Linked>{t('connections.connected')}</Linked> : t('connections.notConnected')} />;
    return (
        <SettingsGroup title={t('connections.title')} description={t('connections.description', { brand })}
            action={<button onClick={() => navigate('/me/account')} className={linkButton}>{t('connections.manage')}</button>}>
            {row('Twitch', twitch)}
            {row('Kick', kick)}
            {row('Discord', discord)}
            {kick && <KickEventsNotice />}
        </SettingsGroup>
    );
}
