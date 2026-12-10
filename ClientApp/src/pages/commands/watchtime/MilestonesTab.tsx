import { List, MessageSquare, PartyPopper, Plus, RotateCcw, Trash2 } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Alert, Button, Field, IconButton, Input, Textarea } from '../../../components/ds';
import { ConfigCard, PreviewBox, ToggleRow, VariableChips, hintCls } from '../../../components/dashboard/config';
import { DEFAULT_MILESTONES, MAX_MESSAGE, MAX_MILESTONES, MAX_MILESTONE_HOURS, VARS, buildMilestonePreview, milestonesError, type Milestone } from './config';
import type { TabProps } from './useWatchtimeConfig';

/** Avisos de hitos en el chat: cuándo, a quién y con qué texto. */
export default function MilestonesTab({ config, extras, set }: TabProps) {
    const { t } = useTranslation('watchtime');
    const lang = extras.language;
    const list = config.milestones;
    const general = config.milestoneMessage.trim() || extras.defaultMessages.milestone;
    const error = milestonesError(config);
    const update = (i: number, patch: Partial<Milestone>) => set('milestones', list.map((m, n) => n === i ? { ...m, ...patch } : m));
    const last = list.reduce((max, m) => Math.max(max, m.hours), 0);
    const add = () => set('milestones', [...list, { hours: Math.min(MAX_MILESTONE_HOURS, last === 0 ? 10 : last < 1000 ? last * 2 : last + 1000), message: '' }]);
    const int = (v: string, max: number) => Math.min(max, Math.max(0, parseInt(v, 10) || 0));

    return (
        <div className="space-y-6">
            <ConfigCard icon={<PartyPopper />} title={t('milestones.title')} hint={t('milestones.hint')}>
                <div className="space-y-4">
                    <ToggleRow title={t('milestones.enable')} description={t('milestones.enableHint')} checked={config.milestonesEnabled} onChange={v => set('milestonesEnabled', v)} />
                    <ToggleRow title={t('milestones.lurkers')} description={t('milestones.lurkersHint')} checked={config.milestoneLurkers} onChange={v => set('milestoneLurkers', v)} />
                </div>
            </ConfigCard>

            <ConfigCard icon={<MessageSquare />} title={t('milestones.messageTitle')} hint={t('milestones.messageHint')}>
                <div className="-mb-2"><VariableChips vars={VARS.milestone} /></div>
                <Textarea rows={3} maxLength={MAX_MESSAGE} aria-label={t('milestones.messageTitle')} value={config.milestoneMessage} placeholder={extras.defaultMessages.milestone}
                    className="font-mono resize-none" onChange={e => set('milestoneMessage', e.target.value)} />
                <PreviewBox label={t('messages.preview')}>{buildMilestonePreview(general, list[0]?.hours || config.milestoneEveryHours || 100, config, lang)}</PreviewBox>
            </ConfigCard>

            <ConfigCard icon={<List />} title={t('milestones.listTitle')} hint={t('milestones.listHint')}>
                {error && <div className="mb-4"><Alert tone="danger">{t(`milestones.error.${error}`, { max: MAX_MILESTONE_HOURS })}</Alert></div>}
                <ul className="space-y-3">
                    {list.map((m, i) => (
                        <li key={i}>
                            <div className="grid grid-cols-[6.5rem_1fr_auto] gap-2 items-center">
                                <Input type="number" min={1} max={MAX_MILESTONE_HOURS} inputMode="numeric" aria-label={t('milestones.hours')} value={m.hours || ''}
                                    onChange={e => update(i, { hours: int(e.target.value, MAX_MILESTONE_HOURS) })} />
                                <Input value={m.message} maxLength={MAX_MESSAGE} aria-label={t('milestones.own')} placeholder={t('milestones.own')} onChange={e => update(i, { message: e.target.value })} />
                                <IconButton label={t('milestones.remove', { n: m.hours })} icon={<Trash2 className="w-4 h-4" />} onClick={() => set('milestones', list.filter((_, n) => n !== i))} />
                            </div>
                            {m.message.trim() && m.hours > 0 && <PreviewBox label={t('messages.preview')}>{buildMilestonePreview(m.message, m.hours, config, lang)}</PreviewBox>}
                        </li>
                    ))}
                </ul>
                {list.length === 0 && <p className="text-sm text-ds-soft">{t('milestones.emptyList')}</p>}
                <div className="flex flex-wrap gap-2 mt-4">
                    <Button variant="secondary" size="sm" icon={<Plus />} disabled={list.length >= MAX_MILESTONES} onClick={add}>{t('milestones.add')}</Button>
                    <Button variant="ghost" size="sm" icon={<RotateCcw />} onClick={() => set('milestones', DEFAULT_MILESTONES.map(hours => ({ hours, message: '' })))}>{t('milestones.restore')}</Button>
                </div>
                <div className="mt-6 pt-4 border-t border-ds-border max-w-xs">
                    <Field label={t('milestones.every')}>
                        <Input type="number" min={0} max={MAX_MILESTONE_HOURS} inputMode="numeric" value={config.milestoneEveryHours} onChange={e => set('milestoneEveryHours', int(e.target.value, MAX_MILESTONE_HOURS))} />
                    </Field>
                </div>
                <p className={`${hintCls} mt-2`}>{config.milestoneEveryHours > 0
                    ? t('milestones.everyHint', { next: [1, 2, 3].map(n => ((Math.floor(last / config.milestoneEveryHours) + n) * config.milestoneEveryHours).toLocaleString(lang)).join(', ') })
                    : t('milestones.everyOff')}</p>
            </ConfigCard>
        </div>
    );
}
