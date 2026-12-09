import { AlertCircle, MessageSquare, Trophy } from 'lucide-react';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Switch, Textarea } from '../../../components/ds';
import { ConfigCard, PreviewBox, VariableChips, hintCls, labelCls } from '../../../components/dashboard/config';
import { MAX_MESSAGE, VARS, buildPreview } from './config';
import type { TabProps } from './useWatchtimeConfig';

export default function MessagesTab({ config, extras, set }: TabProps) {
    const { t } = useTranslation('watchtime');
    const lang = extras.language;
    const def = extras.defaultMessages;
    const own = [
        { key: 'topMessage', id: 'top', fallback: def.top, vars: VARS.top },
        { key: 'topEmptyMessage', id: 'topEmpty', fallback: def.topEmpty, vars: VARS.user },
        { key: 'otherMessage', id: 'other', fallback: def.other, vars: VARS.other },
        { key: 'notFoundMessage', id: 'notFound', fallback: def.notFound, vars: VARS.notFound },
    ] as const;

    return (
        <div className="space-y-6">
            <ConfigCard icon={<MessageSquare />} title={t('messages.selfTitle', { command: config.commandName })} hint={t('messages.selfHint')}>
                <dl className="grid grid-cols-1 sm:grid-cols-2 xl:grid-cols-3 gap-x-6 gap-y-2 mb-6">
                    {VARS.main.map(v => (
                        <div key={v} className="flex items-baseline gap-2 text-xs">
                            <dt><code className="px-2 py-0.5 bg-ds-bg border border-ds-border rounded text-ds-accent-text font-mono">{v}</code></dt>
                            <dd className="text-ds-soft">{t(`vars.${v.slice(1, -1)}`)}</dd>
                        </div>
                    ))}
                </dl>
                <div className="grid grid-cols-1 lg:grid-cols-2 gap-6">
                    <Message label={t('messages.main')} value={config.customMessage} onChange={v => set('customMessage', v)}
                        preview={buildPreview(config.customMessage, config, lang)} />
                    <Message label={t('messages.first')} value={config.firstTimeMessage} onChange={v => set('firstTimeMessage', v)} vars={VARS.time}
                        toggle={{ checked: config.useFirstTimeMessage, onChange: v => set('useFirstTimeMessage', v) }} disabled={!config.useFirstTimeMessage}
                        preview={buildPreview(config.firstTimeMessage, config, lang, { total: 5040, position: false })} note={t('messages.firstNote')} />
                    <Message label={t('messages.notEnough')} value={config.notEnoughTimeMessage} onChange={v => set('notEnoughTimeMessage', v)} vars={VARS.time}
                        toggle={{ checked: config.useNotEnoughTimeMessage, onChange: v => set('useNotEnoughTimeMessage', v) }}
                        disabled={!config.useNotEnoughTimeMessage || config.minMinutesToRespond === 0}
                        preview={buildPreview(config.notEnoughTimeMessage, config, lang, { total: 45, stream: 45, position: false })}
                        note={config.minMinutesToRespond === 0 ? t('messages.notEnoughNote') : undefined} />
                    <Message label={t('messages.offline')} value={config.offlineMessage} onChange={v => set('offlineMessage', v)} vars={VARS.user}
                        toggle={{ checked: config.useOfflineMessage, onChange: v => set('useOfflineMessage', v) }}
                        disabled={!config.useOfflineMessage || !config.onlyWhenLive}
                        preview={buildPreview(config.offlineMessage, config, lang, { total: 0, stream: 0, position: false })}
                        note={!config.onlyWhenLive ? t('messages.offlineNote') : undefined} />
                </div>
            </ConfigCard>

            <ConfigCard icon={<Trophy />} title={t('messages.topTitle', { command: config.commandName })} hint={t('messages.topHint')}>
                <div className="grid grid-cols-1 lg:grid-cols-2 gap-6">
                    {own.map(m => (
                        <Message key={m.key} label={t(`messages.${m.id}`)} value={config[m.key]} placeholder={m.fallback} vars={m.vars}
                            onChange={v => set(m.key, v)} preview={buildPreview(config[m.key].trim() || m.fallback, config, lang)}
                            onReset={config[m.key] ? () => set(m.key, '') : undefined} />
                    ))}
                </div>
            </ConfigCard>
        </div>
    );
}

function Message({ label, value, onChange, vars, preview, note, toggle, disabled, placeholder, onReset }: {
    label: string; value: string; onChange: (v: string) => void; preview: string; vars?: readonly string[]; note?: ReactNode;
    toggle?: { checked: boolean; onChange: (v: boolean) => void }; disabled?: boolean; placeholder?: string; onReset?: () => void;
}) {
    const { t } = useTranslation('watchtime');
    return (
        <div className="min-w-0">
            <div className="flex items-center justify-between gap-2 mb-2 min-h-8">
                <span className={labelCls}>{label}</span>
                {toggle && <Switch checked={toggle.checked} onChange={toggle.onChange} label={label} />}
                {onReset && <Button variant="secondary" size="sm" onClick={onReset}>{t('messages.reset')}</Button>}
            </div>
            {vars && <div className="-mb-2"><VariableChips vars={[...vars]} /></div>}
            <Textarea rows={3} maxLength={MAX_MESSAGE} aria-label={label} value={value} placeholder={placeholder} disabled={disabled}
                className="font-mono resize-none" onChange={e => onChange(e.target.value)} />
            {!disabled && preview && <PreviewBox label={t('messages.preview')}>{preview}</PreviewBox>}
            {note && <div className="mt-2 flex items-start gap-1.5"><AlertCircle className="w-3 h-3 text-ds-faint mt-0.5 shrink-0" /><p className={hintCls}>{note}</p></div>}
        </div>
    );
}
