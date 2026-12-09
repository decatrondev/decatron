import { Clock, Eye, MessageSquare, Timer, Users } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Field, Input } from '../../../components/ds';
import { ChoiceButton, ConfigCard, ConfigDivider, SliderField, ToggleRow, hintCls } from '../../../components/dashboard/config';
import { PERMISSION_HIERARCHY } from '../../../components/dashboard/PermissionPicker';
import { SAMPLE_SECONDS, TIME_FORMATS, formatDuration } from './config';
import type { TabProps } from './useWatchtimeConfig';

export default function GeneralTab({ config, extras, set }: TabProps) {
    const { t } = useTranslation('watchtime');
    const selectedIndex = PERMISSION_HIERARCHY.indexOf(config.permission);

    return (
        <div className="grid grid-cols-1 lg:grid-cols-2 gap-6">
            <div className="space-y-6">
                <ConfigCard icon={<MessageSquare />} title={t('general.command')}>
                    <Field label={t('general.name')} hint={t('general.nameHint')}>
                        <Input type="text" maxLength={50} value={config.commandName} onChange={e => set('commandName', e.target.value)} placeholder="!watchtime" />
                    </Field>
                </ConfigCard>

                <ConfigCard icon={<Timer />} title={t('general.cooldowns')}>
                    <div className="space-y-5">
                        <SliderField label={t('general.cooldownGlobal')} display={`${config.cooldownGlobal}s`} value={config.cooldownGlobal} min={0} max={60}
                            onChange={v => set('cooldownGlobal', v)} hint={t('general.cooldownGlobalHint')} />
                        <SliderField label={t('general.cooldownUser')} display={`${config.cooldownUser}s`} value={config.cooldownUser} min={0} max={300}
                            onChange={v => set('cooldownUser', v)} hint={t('general.cooldownUserHint')} />
                    </div>
                </ConfigCard>

                <ConfigCard icon={<Users />} title={t('general.permissions')} hint={t('general.permissionsHint')}>
                    <div className="space-y-2">
                        {PERMISSION_HIERARCHY.map((p, i) => {
                            const selected = config.permission === p;
                            const included = i >= selectedIndex;
                            return (
                                <ChoiceButton key={p} selected={selected} onClick={() => set('permission', p)}>
                                    <div className="flex items-center gap-3">
                                        <span className={`text-xs font-bold w-5 h-5 rounded-full flex items-center justify-center border ${selected ? 'bg-ds-accent text-white border-ds-accent' : 'bg-ds-raised border-ds-border text-ds-soft'}`}>{i + 1}</span>
                                        <span className={`text-sm font-bold ${selected ? 'text-ds-accent-text' : 'text-ds-text'}`}>{t(`roles.${p}`)}</span>
                                    </div>
                                    {selected
                                        ? <span className="text-xs text-ds-soft text-right">{t(`rolesDesc.${p}`)}</span>
                                        : <span className={`text-xs ${included ? 'text-ds-ok' : 'text-ds-faint'}`}>{included ? t('general.canUse') : t('general.cannotUse')}</span>}
                                </ChoiceButton>
                            );
                        })}
                    </div>
                </ConfigCard>
            </div>

            <div className="space-y-6">
                <ConfigCard icon={<Eye />} title={t('general.behavior')}>
                    <div className="space-y-5">
                        <ToggleRow title={t('general.lurkers')} description={t('general.lurkersHint')} checked={config.trackLurkers} onChange={v => set('trackLurkers', v)} />
                        <ConfigDivider />
                        <ToggleRow title={t('general.onlyLive')} description={t('general.onlyLiveHint')} checked={config.onlyWhenLive} onChange={v => set('onlyWhenLive', v)} />
                        <ConfigDivider />
                        <ToggleRow title={t('general.position')} description={t('general.positionHint')} checked={config.showPosition} onChange={v => set('showPosition', v)} />
                        <ConfigDivider />
                        <SliderField label={t('general.minMinutes')} value={config.minMinutesToRespond} min={0} max={30}
                            display={config.minMinutesToRespond === 0 ? t('general.noMin') : `${config.minMinutesToRespond} min`}
                            onChange={v => set('minMinutesToRespond', v)} hint={t('general.minMinutesHint')} />
                    </div>
                </ConfigCard>

                <ConfigCard icon={<Clock />} title={t('general.format')} hint={t('general.formatHint')}>
                    <div className="space-y-2">
                        {TIME_FORMATS.map(f => (
                            <ChoiceButton key={f} selected={config.timeFormat === f} onClick={() => set('timeFormat', f)}>
                                <span className={`text-sm font-bold ${config.timeFormat === f ? 'text-ds-accent-text' : 'text-ds-text'}`}>{t(`formats.${f}`)}</span>
                                <span className={`${hintCls} font-mono text-right`}>{formatDuration(SAMPLE_SECONDS, f, extras.language)}</span>
                            </ChoiceButton>
                        ))}
                    </div>
                </ConfigCard>
            </div>
        </div>
    );
}
