import { useTranslation } from 'react-i18next';
import { Card, Field, NumberInput, Select } from '../../../../components/overlay-editor/ui';
import type { SeriesEdit } from '../hooks';
import type { EntryMode, SeriesEntry, SeriesServer } from '../types';
import { Notice, area } from './ui';

const MODES: EntryMode[] = ['everyone', 'followers', 'subscribers', 'vip', 'mods', 'list'];

export default function EntryTab({ edit, server }: { edit: SeriesEdit; server: SeriesServer }) {
    const { t } = useTranslation('series');
    const e = edit.draft!.entry;
    const set = (patch: Partial<SeriesEntry>) => edit.set({ entry: { ...e, ...patch } });
    const byRole = e.mode !== 'everyone' && e.mode !== 'list';
    const missing = byRole && server.hasTwitch && (!server.twitchLevels.tokenValid || server.twitchLevels.missing.includes(e.mode));

    return (
        <div className="space-y-6">
            <Card title={t('entry.whoTitle')} description={t('entry.whoDesc')}>
                <div className="space-y-4">
                    <Field label={t('entry.mode')} hint={t(`entry.modeHint_${e.mode}`)}>
                        <Select value={e.mode} onChange={v => set({ mode: v })} options={MODES.map(m => ({ value: m, label: t(`entry.mode_${m}`) }))} />
                    </Field>
                    {e.mode === 'subscribers' && (
                        <Field label={t('entry.minSubTier')} hint={server.hasKick ? t('entry.minSubTierKick') : undefined}>
                            <Select value={String(e.minSubTier)} onChange={v => set({ minSubTier: Number(v) })} options={['1', '2', '3'].map(n => ({ value: n, label: t('entry.tier', { n }) }))} />
                        </Field>
                    )}
                    {e.mode === 'followers' && (
                        <Field label={t('entry.minFollowDays')} hint={t('entry.minFollowDaysHint')}>
                            <NumberInput value={e.minFollowDays} min={0} max={3650} onChange={v => set({ minFollowDays: Math.max(0, Math.min(3650, Math.round(v))) })} />
                        </Field>
                    )}
                    {missing && <Notice tone="warn"><p className="font-bold">{t('entry.missingTitle')}</p><p>{t('entry.missingBody')}</p></Notice>}
                    {byRole && <Notice tone="info"><p>{t('entry.roleHidden')}</p>{server.hasKick && <p>{t('entry.kick')}</p>}</Notice>}
                </div>
            </Card>
            {e.mode !== 'list' && (
                <Card title={t('entry.approvalTitle')}>
                    <Field label={t('entry.approval')} hint={t(`entry.approvalHint_${e.approval}`)}>
                        <Select value={e.approval} onChange={v => set({ approval: v })} options={[{ value: 'manual', label: t('entry.manual') }, { value: 'auto', label: t('entry.auto') }]} />
                    </Field>
                </Card>
            )}
            <Card title={t('entry.namesTitle')} description={t('entry.namesDesc')}>
                <Field label={t('entry.names')} hint={t('entry.namesHint')}>
                    <textarea className={area} rows={3} value={e.allowNames} spellCheck={false} placeholder="ana, beto" onChange={ev => set({ allowNames: ev.target.value })} />
                </Field>
                {server.hasTwitch && server.hasKick && e.allowNames.trim() && <div className="mt-4"><Notice tone="info"><p>{t('entry.namesBoth')}</p></Notice></div>}
                {e.mode === 'list' && !e.allowNames.trim() && <div className="mt-4"><Notice tone="warn"><p>{t('entry.listEmpty')}</p></Notice></div>}
            </Card>
        </div>
    );
}
