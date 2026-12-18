import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { RefreshCw } from 'lucide-react';
import { Card, Field, NumberInput, Select, Toggle, inputClass } from '../../../../components/overlay-editor/ui';
import type { PlayerQueueCfg } from '../hooks';
import type { RewardCode, RewardResult, RewardSettings, RoleName, TabId } from '../types';
import { Grid2, Notice } from './ui';

interface Props { cfg: PlayerQueueCfg }

export function useRoleOptions(min = 0) {
    const { t } = useTranslation('playerqueue');
    const roles: RoleName[] = ['everyone', 'subscriber', 'vip', 'moderator', 'lead_moderator', 'broadcaster'];
    return roles.slice(min).map(r => ({ value: r, label: t(`roles.${r}`) }));
}

// ─────────────────────────────── Entrada ───────────────────────────────

export function EntryTab({ cfg, onNavigate }: Props & { onNavigate: (t: TabId) => void }) {
    const { t } = useTranslation('playerqueue');
    const s = cfg.settings!;
    const set = cfg.setSettings;
    const limits = cfg.server!.limits;
    const roleOptions = useRoleOptions();

    return (
        <div className="space-y-6">
            <Card title={t('entry.howTitle')} description={t('entry.howDesc')}>
                <div className="space-y-4">
                    <Toggle checked={s.commandEnabled} onChange={v => set({ commandEnabled: v })} label={t('entry.command', { cmd: s.commands.join[0] ? `!${s.commands.join[0]}` : '' })} hint={t('entry.commandHint')} />
                    <Toggle checked={s.pointsEnabled} onChange={v => set({ pointsEnabled: v })} label={t('entry.points')} hint={t('entry.pointsHint')} />
                    {s.pointsEnabled && (
                        <button type="button" className="text-sm 3xl:text-base underline font-bold text-ds-accent-text" onClick={() => onNavigate('points')}>{t('entry.goPoints')}</button>
                    )}
                    {!s.commandEnabled && !s.pointsEnabled && <Notice tone="warn">{t('entry.noWay')}</Notice>}
                    <Field label={t('entry.joinRole')} hint={t('entry.joinRoleHint')}>
                        <Select value={s.joinRole} onChange={v => set({ joinRole: v })} options={roleOptions} />
                    </Field>
                </div>
            </Card>

            <Card title={t('entry.limitsTitle')}>
                <div className="space-y-4">
                    <Field label={t('entry.maxSize')} hint={t('entry.maxSizeHint', { max: limits.maxQueueSize })}>
                        <NumberInput value={s.maxSize} min={1} max={limits.maxQueueSize} onChange={v => set({ maxSize: Math.max(1, Math.min(limits.maxQueueSize, v)) })} />
                    </Field>
                    <Toggle checked={s.followersOnly} onChange={v => set({ followersOnly: v })} label={t('entry.followersOnly')} hint={t('entry.followersOnlyHint')} />
                    {s.followersOnly && cfg.server!.hasKick && (
                        <div className="space-y-3">
                            <Notice tone="warn">
                                <p className="font-bold">{t('entry.kickFollowersTitle')}</p>
                                <p>{t('entry.kickFollowersBody')}</p>
                            </Notice>
                            <Field label={t('entry.kickFollowersMode')}>
                                <Select value={s.kickFollowersMode} onChange={v => set({ kickFollowersMode: v })}
                                    options={[{ value: 'open', label: t('entry.kickOpen') }, { value: 'known', label: t('entry.kickKnown') }]} />
                            </Field>
                        </div>
                    )}
                </div>
            </Card>

            <Card title={t('entry.rolesTitle')} description={t('entry.rolesDesc')}>
                <div className="space-y-4">
                    <Toggle checked={s.roleRequired} onChange={v => set({ roleRequired: v })} label={t('entry.roleRequired')} hint={t('entry.roleRequiredHint')} />
                    <Toggle checked={s.roleStrict} onChange={v => set({ roleStrict: v })} label={t('entry.roleStrict')} hint={t('entry.roleStrictHint')} />
                </div>
            </Card>

            <Card title={t('entry.priorityTitle')} description={t('entry.priorityDesc')}>
                <div className="space-y-4">
                    <Toggle checked={s.pointsGivePriority} onChange={v => set({ pointsGivePriority: v })} label={t('entry.pointsPriority')} hint={t('entry.pointsPriorityHint')} disabled={!s.pointsEnabled} />
                    <Toggle checked={s.subsVipPriority} onChange={v => set({ subsVipPriority: v })} label={t('entry.subsPriority')} hint={t('entry.subsPriorityHint')} />
                </div>
            </Card>
        </div>
    );
}

// ─────────────────────────────── Puntos de canal ───────────────────────────────

export function RewardResultView({ result, hasTwitch, hasKick }: { result: RewardResult; hasTwitch: boolean; hasKick: boolean }) {
    const { t } = useTranslation('playerqueue');
    const rows = (['twitch', 'kick'] as const).filter(p => (p === 'twitch' ? hasTwitch : hasKick) || result[p] && result[p] !== 'not_linked');
    const tone = (c?: RewardCode) => c === 'ok' || c === 'removed' || c === 'off' ? 'text-ds-ok' : c === 'not_linked' ? 'text-ds-soft' : 'text-ds-danger';
    return (
        <ul className="space-y-1 text-sm 3xl:text-base">
            {rows.map(p => (
                <li key={p}><b className="text-ds-text">{p === 'kick' ? 'Kick' : 'Twitch'}:</b>{' '}
                    <span className={tone(result[p])}>{t(`reward.codes.${result[p] ?? 'error'}`, { platform: p === 'kick' ? 'Kick' : 'Twitch' })}</span></li>
            ))}
        </ul>
    );
}

export function PointsTab({ cfg, lastSync, onSynced }: Props & { lastSync: RewardResult | null; onSynced: (r: RewardResult | null) => void }) {
    const { t } = useTranslation('playerqueue');
    const s = cfg.settings!;
    const r = s.reward;
    const srv = cfg.server!;
    const setR = (patch: Partial<RewardSettings>) => cfg.setSettings({ reward: { ...r, ...patch } });
    const [syncing, setSyncing] = useState(false);

    const sync = async () => {
        setSyncing(true);
        onSynced(await cfg.syncReward());
        setSyncing(false);
    };

    return (
        <div className="space-y-6">
            <Card title={t('reward.title')} description={t('reward.desc')}>
                <div className="space-y-4">
                    <Toggle checked={s.pointsEnabled} onChange={v => cfg.setSettings({ pointsEnabled: v })} label={t('entry.points')} hint={t('reward.enabledHint')} />
                    <div className="flex flex-wrap items-center gap-3">
                        <button type="button" className="ds-btn ds-btn--primary" disabled={syncing || cfg.dirty} onClick={sync}>
                            <RefreshCw className={`w-4 h-4 ${syncing ? 'animate-spin' : ''}`} />
                            {s.pointsEnabled ? t('reward.sync') : t('reward.syncRemove')}
                        </button>
                        {cfg.dirty && <span className="text-xs 3xl:text-sm font-bold text-ds-warn">{t('reward.saveFirst')}</span>}
                    </div>
                    <p className="text-xs 3xl:text-sm text-ds-soft">{t('reward.syncHint')}</p>
                    <ul className="text-sm 3xl:text-base text-ds-soft space-y-1">
                        {srv.hasTwitch && <li>Twitch: <b className={cfg.rewardCreated.twitch ? 'text-ds-ok' : 'text-ds-soft'}>{cfg.rewardCreated.twitch ? t('reward.created') : t('reward.notCreated')}</b></li>}
                        {srv.hasKick && <li>Kick: <b className={cfg.rewardCreated.kick ? 'text-ds-ok' : 'text-ds-soft'}>{cfg.rewardCreated.kick ? t('reward.created') : t('reward.notCreated')}</b></li>}
                    </ul>
                    {lastSync && <RewardResultView result={lastSync} hasTwitch={srv.hasTwitch} hasKick={srv.hasKick} />}
                </div>
            </Card>

            <Card title={t('reward.lookTitle')}>
                <div className="space-y-4">
                    <Grid2>
                        <Field label={t('reward.name')} hint={t('reward.nameHint')}>
                            <input className={inputClass} value={r.title} maxLength={45} placeholder={srv.reward.defaultTitle} onChange={e => setR({ title: e.target.value })} />
                        </Field>
                        <Field label={t('reward.cost')}>
                            <NumberInput value={r.cost} min={1} max={10000000} onChange={v => setR({ cost: Math.max(1, v) })} />
                        </Field>
                    </Grid2>
                    <Field label={t('reward.prompt')} hint={t('reward.promptHint')}>
                        <textarea className={inputClass} rows={2} value={r.prompt} maxLength={200} placeholder={srv.reward.defaultPrompt} onChange={e => setR({ prompt: e.target.value })} />
                    </Field>
                    <Toggle checked={r.requireInput} onChange={v => setR({ requireInput: v })} label={t('reward.requireInput')} hint={t('reward.requireInputHint')} />
                    <Field label={t('reward.color')}>
                        <div className="flex items-center gap-3">
                            <input type="color" aria-label={t('reward.color')} value={/^#[0-9a-fA-F]{6}$/.test(r.color) ? r.color : '#3B82F6'} onChange={e => setR({ color: e.target.value.toUpperCase() })}
                                className="h-10 w-14 rounded-lg border border-ds-border bg-ds-bg cursor-pointer" />
                            <input className={inputClass + ' max-w-[10rem]'} value={r.color} maxLength={7}
                                onChange={e => setR({ color: e.target.value })} onBlur={() => { if (!/^#[0-9a-fA-F]{6}$/.test(r.color)) setR({ color: '#3B82F6' }); }} />
                        </div>
                    </Field>
                    <Toggle checked={r.pauseWhenClosed} onChange={v => setR({ pauseWhenClosed: v })} label={t('reward.pauseWhenClosed')} hint={t('reward.pauseWhenClosedHint')} />
                </div>
            </Card>

            <Card title={t('reward.platformsTitle')}>
                <div className="space-y-4">
                    <Toggle checked={r.onTwitch} onChange={v => setR({ onTwitch: v })} label={t('reward.onTwitch')} disabled={!srv.hasTwitch} hint={srv.hasTwitch ? t('reward.onTwitchHint') : t('reward.notLinked')} />
                    <Toggle checked={r.onKick} onChange={v => setR({ onKick: v })} label={t('reward.onKick')} disabled={!srv.hasKick} hint={srv.hasKick ? undefined : t('reward.notLinked')} />
                </div>
            </Card>

            <Card title={t('reward.twitchLimitsTitle')} description={t('reward.twitchLimitsDesc')}>
                <Grid2>
                    <Field label={t('reward.cooldown')} hint={t('reward.zeroNoLimit')}>
                        <NumberInput value={r.globalCooldownSeconds} min={0} max={604800} onChange={v => setR({ globalCooldownSeconds: Math.max(0, v) })} />
                    </Field>
                    <Field label={t('reward.maxPerStream')} hint={t('reward.zeroNoLimit')}>
                        <NumberInput value={r.maxPerStream} min={0} max={100000} onChange={v => setR({ maxPerStream: Math.max(0, v) })} />
                    </Field>
                    <Field label={t('reward.maxPerUser')} hint={t('reward.zeroNoLimit')}>
                        <NumberInput value={r.maxPerUserPerStream} min={0} max={100000} onChange={v => setR({ maxPerUserPerStream: Math.max(0, v) })} />
                    </Field>
                </Grid2>
            </Card>

            <Notice tone="info">
                <p className="font-bold">{t('reward.howTitle')}</p>
                <p>{t('reward.how1')}</p>
                <p>{t('reward.how2')}</p>
                <p>{t('reward.how3')}</p>
            </Notice>
            {srv.hasKick && (
                <Notice tone="warn">
                    <p className="font-bold">{t('reward.kickTitle')}</p>
                    <p>{t('reward.kickBody')}</p>
                </Notice>
            )}
        </div>
    );
}

// ─────────────────────────────── Rotación ───────────────────────────────

export function RotationTab({ cfg }: Props) {
    const { t } = useTranslation('playerqueue');
    const s = cfg.settings!;
    const set = cfg.setSettings;

    return (
        <div className="space-y-6">
            <Card title={t('rotation.turnTitle')} description={t('rotation.turnDesc')}>
                <div className="space-y-4">
                    <Toggle checked={s.gamesPerTurnEnabled} onChange={v => set({ gamesPerTurnEnabled: v })} label={t('rotation.gamesPerTurn')} hint={t('rotation.gamesPerTurnHint')} />
                    {s.gamesPerTurnEnabled && (
                        <Field label={t('rotation.gamesPerTurnValue')}>
                            <NumberInput value={s.gamesPerTurn} min={1} max={20} onChange={v => set({ gamesPerTurn: Math.max(1, Math.min(20, v)) })} />
                        </Field>
                    )}
                    <Toggle checked={s.waitAfterPlayEnabled} onChange={v => set({ waitAfterPlayEnabled: v })} label={t('rotation.waitAfter')} hint={t('rotation.waitAfterHint')} />
                    {s.waitAfterPlayEnabled && (
                        <Field label={t('rotation.waitMatches')}>
                            <NumberInput value={s.waitMatches} min={1} max={20} onChange={v => set({ waitMatches: Math.max(1, Math.min(20, v)) })} />
                        </Field>
                    )}
                </div>
            </Card>

            <Card title={t('rotation.readyTitle')} description={t('rotation.readyDesc', { cmd: s.commands.ready[0] ? `!${s.commands.ready[0]}` : '' })}>
                <div className="space-y-4">
                    <Toggle checked={s.readyCheckEnabled} onChange={v => set({ readyCheckEnabled: v })} label={t('rotation.readyCheck')} hint={t('rotation.readyCheckHint')} />
                    {s.readyCheckEnabled && (
                        <Grid2>
                            <Field label={t('rotation.readyTimeout')}>
                                <NumberInput value={s.readyTimeoutMinutes} min={1} max={30} onChange={v => set({ readyTimeoutMinutes: Math.max(1, Math.min(30, v)) })} />
                            </Field>
                            <Field label={t('rotation.maxMissed')} hint={t('rotation.maxMissedHint')}>
                                <NumberInput value={s.maxMissedCalls} min={0} max={10} onChange={v => set({ maxMissedCalls: Math.max(0, Math.min(10, v)) })} />
                            </Field>
                        </Grid2>
                    )}
                </div>
            </Card>

            <Card title={t('rotation.lolTitle')} description={t('rotation.lolDesc')}>
                <div className="space-y-4">
                    <Toggle checked={s.autoAdvanceLol} onChange={v => set({ autoAdvanceLol: v })} label={t('rotation.autoLol')} hint={t('rotation.autoLolHint')} />
                    <Notice tone="info">
                        <p>{t('rotation.lolHow1')}</p>
                        <p>{t('rotation.lolHow2')}</p>
                        <p>{t('rotation.lolHow3')}</p>
                        <p>{t('rotation.lolHow4')}</p>
                        <p><a href="/overlays/games" className="underline font-bold">{t('rotation.lolLink')}</a></p>
                    </Notice>
                </div>
            </Card>

            <Card title={t('rotation.streamEndTitle')} description={t('rotation.streamEndDesc')}>
                <div className="space-y-4">
                    <Toggle checked={s.clearOnStreamEnd} onChange={v => set({ clearOnStreamEnd: v })} label={t('rotation.clearOnEnd')} hint={t('rotation.clearOnEndHint')} />
                    <Toggle checked={s.closeOnStreamEnd} onChange={v => set({ closeOnStreamEnd: v })} label={t('rotation.closeOnEnd')} hint={t('rotation.closeOnEndHint')} />
                </div>
            </Card>
        </div>
    );
}
