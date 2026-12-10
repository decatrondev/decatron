import { Award, List, Plus, RotateCcw, Trash2 } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Alert, Button, IconButton, Input } from '../../../components/ds';
import { ConfigCard, PreviewBox, ToggleRow, hintCls } from '../../../components/dashboard/config';
import { MAX_MILESTONE_HOURS, MAX_RANKS, MAX_RANK_NAME, buildPreview, ranksError, type Rank } from './config';
import type { TabProps } from './useWatchtimeConfig';

/** Rangos por horas: nombres del canal según el tiempo histórico de cada persona. */
export default function RanksTab({ config, extras, set }: TabProps) {
    const { t } = useTranslation('watchtime');
    const list = config.ranks;
    const error = ranksError(config);
    const update = (i: number, patch: Partial<Rank>) => set('ranks', list.map((r, n) => n === i ? { ...r, ...patch } : r));
    const last = list.reduce((max, r) => Math.max(max, r.hours), -1);
    const add = () => set('ranks', [...list, { hours: Math.min(MAX_MILESTONE_HOURS, last < 0 ? 0 : last === 0 ? 10 : last < 1000 ? last * 2 : last + 1000), name: '' }]);
    const used = [config.customMessage, config.firstTimeMessage, config.notEnoughTimeMessage, config.otherMessage, config.milestoneMessage, ...config.milestones.map(m => m.message)]
        .some(m => m.includes('{rango}') || m.includes('{rank}'));

    return (
        <div className="space-y-6">
            <ConfigCard icon={<Award />} title={t('ranks.title')} hint={t('ranks.hint')}>
                <ToggleRow title={t('ranks.enable')} description={t('ranks.enableHint')} checked={config.ranksEnabled} onChange={v => set('ranksEnabled', v)} />
                {config.ranksEnabled && !used && (
                    <div className="mt-4 space-y-3">
                        <Alert tone="info">{t('ranks.notUsed')}</Alert>
                        <Button variant="secondary" size="sm" onClick={() => set('customMessage', `${config.customMessage.trimEnd()} · {rango}`)}>{t('ranks.addToMessage')}</Button>
                    </div>
                )}
                {config.ranksEnabled && used && <PreviewBox label={t('messages.preview')}>{buildPreview(config.customMessage, config, extras.language)}</PreviewBox>}
            </ConfigCard>

            <ConfigCard icon={<List />} title={t('ranks.listTitle')} hint={t('ranks.listHint')}>
                {error && <div className="mb-4"><Alert tone="danger">{t(`ranks.error.${error}`)}</Alert></div>}
                <div className="max-w-2xl 3xl:max-w-3xl">
                    {list.length > 0 && (
                        <div className="grid grid-cols-[6.5rem_1fr_auto] gap-2 mb-1" aria-hidden>
                            <span className={hintCls}>{t('ranks.from')}</span><span className={hintCls}>{t('ranks.name')}</span>
                        </div>
                    )}
                    <ul className="space-y-3">
                        {list.map((r, i) => (
                            <li key={i} className="grid grid-cols-[6.5rem_1fr_auto] gap-2 items-center">
                                <Input type="number" min={0} max={MAX_MILESTONE_HOURS} inputMode="numeric" aria-label={t('ranks.from')} value={r.hours}
                                    onChange={e => update(i, { hours: Math.min(MAX_MILESTONE_HOURS, Math.max(0, parseInt(e.target.value, 10) || 0)) })} />
                                <Input value={r.name} maxLength={MAX_RANK_NAME} aria-label={t('ranks.name')} placeholder={t('ranks.name')} onChange={e => update(i, { name: e.target.value })} />
                                <IconButton label={t('ranks.remove', { name: r.name })} icon={<Trash2 className="w-4 h-4" />} onClick={() => set('ranks', list.filter((_, n) => n !== i))} />
                            </li>
                        ))}
                    </ul>
                </div>
                {list.length === 0 && <p className="text-sm text-ds-soft">{t('ranks.emptyList')}</p>}
                <div className="flex flex-wrap gap-2 mt-4">
                    <Button variant="secondary" size="sm" icon={<Plus />} disabled={list.length >= MAX_RANKS} onClick={add}>{t('ranks.add')}</Button>
                    <Button variant="ghost" size="sm" icon={<RotateCcw />} onClick={() => set('ranks', extras.defaultRanks)}>{t('ranks.restore')}</Button>
                </div>
            </ConfigCard>
        </div>
    );
}
