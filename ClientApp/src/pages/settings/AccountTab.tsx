import { useTranslation } from 'react-i18next';
import { useTenantName } from '../../hooks/useTenantName';
import { LanguageSelector } from '../../components/LanguageSelector';
import { SettingsGroup, SettingsRow, ReadOnlyNotice, Linked, TierBadge } from './parts';
import type { SettingsCtx } from './types';
import TitleGameSyncGroup from './TitleGameSyncGroup';
import ConnectionsGroup from './ConnectionsGroup';

/** Pestaña «Mi cuenta»: plataformas vinculadas, plan e idioma. */
export default function AccountTab({ s }: { s: SettingsCtx }) {
    const { t } = useTranslation(['settings', 'common']);
    const tenantName = useTenantName();
    const { userInfo, accountTier, identity, viewerIsOwner, twitchLinked, discordLinked, kickLinked } = s;
    return (
        <div className="space-y-6 4xl:space-y-8">
            {viewerIsOwner ? <ConnectionsGroup brand={tenantName ?? 'Decatron'} twitch={twitchLinked} kick={kickLinked} discord={discordLinked} /> : (
                <SettingsGroup title={t('settings:sections.platforms.title')} description={t('settings:sections.platforms.description', { brand: tenantName ?? 'Decatron' })}>
                    <ReadOnlyNotice text={t('settings:header.readOnly', { login: identity?.owner.login ?? userInfo.login })} />
                    <SettingsRow title="Twitch" description={twitchLinked ? <Linked>Vinculado{identity?.platforms.twitch?.login ? ` (${identity.platforms.twitch.login})` : ''}</Linked> : 'No vinculado'} />
                    <SettingsRow title="Kick" description={kickLinked ? <Linked>Vinculado{identity?.platforms.kick?.username ? ` (${identity.platforms.kick.username})` : ''}</Linked> : 'No vinculado'} />
                    <SettingsRow title="Discord" description={discordLinked ? <Linked>Vinculado</Linked> : 'No vinculado'} />
                </SettingsGroup>
            )}

            {viewerIsOwner && twitchLinked && kickLinked && <TitleGameSyncGroup />}

            <SettingsGroup title={t('settings:sections.plan.title')} description={t('settings:sections.plan.description')}>
                <div className="px-5 4xl:px-7 py-4 4xl:py-5">
                    {accountTier ? (
                        <TierBadge tier={accountTier} />
                    ) : (
                        <div className="inline-block px-4 py-2 bg-ds-bg text-ds-soft font-bold rounded-lg text-sm animate-pulse">Cargando...</div>
                    )}
                </div>
            </SettingsGroup>

            <SettingsGroup title={t('settings:language.title')} description={t('settings:language.description')}>
                <div className="px-5 4xl:px-7 py-4 4xl:py-5 space-y-4">
                    <LanguageSelector variant="radio" showLabel={false} />
                    <p className="text-sm 4xl:text-base text-ds-soft">{t('settings:language.note')}</p>
                </div>
            </SettingsGroup>
        </div>
    );
}
