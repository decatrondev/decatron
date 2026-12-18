import { useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Plus, RotateCcw, X } from 'lucide-react';
import api from '../../../../services/api';
import { Card, Field, NumberInput, Select, Toggle, inputClass } from '../../../../components/overlay-editor/ui';
import type { PlayerQueueCfg } from '../hooks';
import type { CommandAction, HistoryRow } from '../types';
import { Grid2, Notice, PlatformTag } from './ui';
import { useRoleOptions } from './SettingsTabs';

interface Props { cfg: PlayerQueueCfg }

const VIEWER: CommandAction[] = ['join', 'leave', 'list', 'ready'];
const MANAGE: CommandAction[] = ['open', 'close', 'next', 'remove', 'clear', 'mode'];
const MAX_ALIASES = 5;

function clean(raw: string) {
    return raw.trim().replace(/^!+/, '').toLowerCase().replace(/[^\p{L}\p{N}_]/gu, '').slice(0, 25);
}

// ─────────────────────────────── Comandos ───────────────────────────────

function NamesEditor({ action, names, onChange, conflicts }: { action: CommandAction; names: string[]; onChange: (n: string[]) => void; conflicts: Map<string, string> }) {
    const { t } = useTranslation('playerqueue');
    const [text, setText] = useState('');
    const add = () => {
        const v = clean(text);
        if (v && !names.includes(v) && names.length < MAX_ALIASES) onChange([...names, v]);
        setText('');
    };
    return (
        <div className="py-3 space-y-2">
            <div className="flex flex-col sm:flex-row sm:items-start gap-2 sm:gap-4">
                <div className="sm:w-56 3xl:w-72 shrink-0">
                    <p className="font-bold text-ds-text text-sm 3xl:text-base">{t(`commands.actions.${action}`)}</p>
                    <p className="text-xs 3xl:text-sm text-ds-soft">{t(`commands.help.${action}`)}</p>
                </div>
                <div className="flex-1 min-w-0 space-y-2">
                    <div className="flex flex-wrap gap-2">
                        {names.map(n => {
                            const c = conflicts.get(n);
                            return (
                                <span key={n} title={c ? t(`commands.conflict.${c}`) : undefined}
                                    className={`inline-flex items-center gap-1 px-2 py-1 rounded-lg border text-sm 3xl:text-base ${c ? 'border-ds-warn text-ds-warn bg-ds-warn/10' : 'border-ds-border bg-ds-bg text-ds-text'}`}>
                                    !{n}
                                    <button type="button" aria-label={t('commands.removeName', { name: n })} onClick={() => onChange(names.filter(x => x !== n))}><X className="w-3.5 h-3.5" /></button>
                                </span>
                            );
                        })}
                        {names.length === 0 && <span className="text-sm 3xl:text-base font-bold text-ds-warn">{t('commands.off')}</span>}
                    </div>
                    {names.length < MAX_ALIASES && (
                        <div className="flex gap-2 max-w-md">
                            <input className={inputClass} value={text} maxLength={26} placeholder={t('commands.addPlaceholder')}
                                onChange={e => setText(e.target.value)} onKeyDown={e => { if (e.key === 'Enter') { e.preventDefault(); add(); } }} />
                            <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={!clean(text)} onClick={add}><Plus className="w-4 h-4" />{t('commands.add')}</button>
                        </div>
                    )}
                </div>
            </div>
        </div>
    );
}

export function CommandsTab({ cfg }: Props) {
    const { t } = useTranslation('playerqueue');
    const s = cfg.settings!;
    const manageOptions = useRoleOptions(3);
    const conflicts = useMemo(() => new Map(cfg.conflicts.map(c => [c.name, c.with])), [cfg.conflicts]);
    const setNames = (a: CommandAction, names: string[]) => cfg.setSettings({ commands: { ...s.commands, [a]: names } });

    return (
        <div className="space-y-6">
            {cfg.conflicts.length > 0 && (
                <Notice tone="warn">
                    <p className="font-bold">{t('commands.conflictsTitle')}</p>
                    <ul className="list-disc pl-5">
                        {cfg.conflicts.map(c => <li key={c.name + c.with}>!{c.name}: {t(`commands.conflict.${c.with}`)}</li>)}
                    </ul>
                    {cfg.dirty && <p>{t('commands.conflictsAfterSave')}</p>}
                </Notice>
            )}
            <Card title={t('commands.viewerTitle')} description={t('commands.viewerDesc')}>
                <div className="divide-y divide-ds-border">
                    {VIEWER.map(a => <NamesEditor key={a} action={a} names={s.commands[a]} onChange={n => setNames(a, n)} conflicts={conflicts} />)}
                </div>
            </Card>
            <Card title={t('commands.manageTitle')} description={t('commands.manageDesc')}>
                <div className="space-y-4">
                    <Field label={t('commands.manageRole')} hint={t('commands.manageRoleHint')}>
                        <Select value={s.manageRole} onChange={v => cfg.setSettings({ manageRole: v })} options={manageOptions} />
                    </Field>
                    <div className="divide-y divide-ds-border">
                        {MANAGE.map(a => <NamesEditor key={a} action={a} names={s.commands[a]} onChange={n => setNames(a, n)} conflicts={conflicts} />)}
                    </div>
                </div>
            </Card>
            <Card title={t('commands.listTitle')}>
                <Grid2>
                    <Field label={t('commands.listCooldown')} hint={t('commands.listCooldownHint')}>
                        <NumberInput value={s.listCooldownSeconds} min={0} max={300} onChange={v => cfg.setSettings({ listCooldownSeconds: Math.max(0, Math.min(300, v)) })} />
                    </Field>
                    <Field label={t('commands.listMax')}>
                        <NumberInput value={s.listMaxNames} min={1} max={30} onChange={v => cfg.setSettings({ listMaxNames: Math.max(1, Math.min(30, v)) })} />
                    </Field>
                </Grid2>
            </Card>
        </div>
    );
}

// ─────────────────────────────── Mensajes ───────────────────────────────

const GROUPS: { id: string; keys: string[] }[] = [
    { id: 'join', keys: ['joined', 'updated', 'position', 'in_group', 'closed', 'full', 'wait', 'followers_only', 'role_required', 'points_only', 'need_riot_id', 'need_game_account', 'need_riot_id_role', 'need_game_account_role', 'invalid_riot_id', 'need_role', 'invalid_role', 'no_mode', 'points_refunded'] },
    { id: 'turn', keys: ['called', 'called_direct', 'called_group', 'called_group_direct', 'ready_ok', 'not_called', 'missed', 'expired', 'left', 'not_in_queue'] },
    { id: 'list', keys: ['list', 'list_more', 'list_empty'] },
    { id: 'manage', keys: ['opened', 'already_open', 'closed_now', 'already_closed', 'next_done', 'next_none', 'removed', 'remove_usage', 'remove_not_found', 'cleared', 'mode_set', 'mode_usage', 'mode_not_found', 'no_permission'] },
];

const varsOf = (text: string) => [...new Set([...(text.matchAll(/\{([a-z_]+)\}/g))].map(m => m[1]))];

export function MessagesTab({ cfg }: Props) {
    const { t } = useTranslation('playerqueue');
    const s = cfg.settings!;
    const defaults = cfg.server!.defaultMessages;
    const [group, setGroup] = useState(GROUPS[0].id);

    const setMsg = (key: string, value: string | null) => {
        const next = { ...s.messages };
        if (value === null) delete next[key]; else next[key] = value;
        cfg.setSettings({ messages: next });
    };

    return (
        <div className="space-y-6">
            <Card title={t('messages.title')} description={t('messages.desc')}>
                <div className="space-y-4">
                    <Toggle checked={s.announceAllPlatforms} onChange={v => cfg.setSettings({ announceAllPlatforms: v })} label={t('messages.allPlatforms')} hint={t('messages.allPlatformsHint')} />
                    <Toggle checked={s.panelAnnounces} onChange={v => cfg.setSettings({ panelAnnounces: v })} label={t('messages.panelAnnounces')} hint={t('messages.panelAnnouncesHint')} />
                </div>
            </Card>
            <div className="flex flex-wrap gap-2">
                {GROUPS.map(g => (
                    <button key={g.id} type="button" onClick={() => setGroup(g.id)}
                        className={group === g.id ? 'ds-btn ds-btn--primary ds-btn--sm' : 'ds-btn ds-btn--secondary ds-btn--sm'}>{t(`messages.groups.${g.id}`)}</button>
                ))}
            </div>
            <Card>
                <div className="divide-y divide-ds-border">
                    {GROUPS.find(g => g.id === group)!.keys.map(key => {
                        const custom = Object.prototype.hasOwnProperty.call(s.messages, key);
                        const value = custom ? s.messages[key] : defaults[key] ?? '';
                        const off = value.trim() === '';
                        const vars = varsOf(defaults[key] ?? '');
                        return (
                            <div key={key} className="py-4 space-y-2">
                                <div className="flex flex-wrap items-center justify-between gap-2">
                                    <div>
                                        <p className="font-bold text-ds-text text-sm 3xl:text-base">{t(`messages.keys.${key}`)}</p>
                                        {vars.length > 0 && <p className="text-xs 3xl:text-sm text-ds-soft">{t('messages.vars')}: {vars.map(v => `{${v}}`).join(' ')}</p>}
                                    </div>
                                    <div className="flex items-center gap-3">
                                        <Toggle checked={!off} onChange={v => setMsg(key, v ? (defaults[key]?.trim() ? null : t('messages.sample')) : '')} label={off ? t('messages.off') : t('messages.on')} />
                                        {custom && (
                                            <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => setMsg(key, null)}><RotateCcw className="w-4 h-4" />{t('messages.reset')}</button>
                                        )}
                                    </div>
                                </div>
                                {!off && (
                                    <textarea className={inputClass} rows={2} maxLength={400} value={value} onChange={e => setMsg(key, e.target.value)} />
                                )}
                                {custom && !off && <p className="text-xs 3xl:text-sm text-ds-soft">{t('messages.custom')}</p>}
                            </div>
                        );
                    })}
                </div>
            </Card>
        </div>
    );
}

// ─────────────────────────────── Historial ───────────────────────────────

export function HistoryTab({ cfg }: Props) {
    const { t, i18n } = useTranslation('playerqueue');
    const limits = cfg.server!.limits;
    const [days, setDays] = useState('7');
    const [page, setPage] = useState(1);
    const [data, setData] = useState<{ total: number; pageSize: number; rows: HistoryRow[] } | null>(null);
    const [loading, setLoading] = useState(false);

    useEffect(() => {
        let cancel = false;
        setLoading(true);
        api.get('/player-queue/history', { params: { days: Number(days), page } })
            .then(r => { if (!cancel) setData(r.data); })
            .catch(() => { if (!cancel) setData({ total: 0, pageSize: 50, rows: [] }); })
            .finally(() => { if (!cancel) setLoading(false); });
        return () => { cancel = true; };
    }, [days, page]);

    const pages = data ? Math.max(1, Math.ceil(data.total / data.pageSize)) : 1;
    const fmt = (iso: string) => new Date(iso).toLocaleString(i18n.language, { dateStyle: 'short', timeStyle: 'short' });
    const options = [
        { value: '1', label: t('history.day1') }, { value: '7', label: t('history.day7') }, { value: '30', label: t('history.day30') },
        { value: '0', label: limits.historyDays ? t('history.all', { days: limits.historyDays }) : t('history.allUnlimited') },
    ];

    return (
        <div className="space-y-6">
            <Card title={t('history.title')} description={limits.historyDays ? t('history.desc', { days: limits.historyDays }) : t('history.descUnlimited')}>
                <div className="space-y-4">
                    <div className="max-w-xs">
                        <Field label={t('history.period')}>
                            <Select value={days} onChange={v => { setDays(v); setPage(1); }} options={options} />
                        </Field>
                    </div>
                    {loading && !data ? <p className="text-sm text-ds-soft">{t('common.loading')}</p> : data && data.rows.length === 0 ? (
                        <p className="text-sm 3xl:text-base text-ds-soft">{t('history.empty')}</p>
                    ) : data && (
                        <>
                            <p className="text-sm 3xl:text-base text-ds-soft">{t('history.total', { count: data.total })}</p>
                            <div className="overflow-x-auto">
                                <table className="w-full text-sm 3xl:text-base">
                                    <thead>
                                        <tr className="text-left text-xs 3xl:text-sm uppercase text-ds-soft border-b border-ds-border">
                                            <th className="py-2 pr-3">{t('history.when')}</th>
                                            <th className="py-2 pr-3">{t('history.who')}</th>
                                            <th className="py-2 pr-3">{t('history.mode')}</th>
                                            <th className="py-2">{t('history.match')}</th>
                                        </tr>
                                    </thead>
                                    <tbody>
                                        {data.rows.map(r => (
                                            <tr key={r.id} className="border-b border-ds-border last:border-0">
                                                <td className="py-2 pr-3 whitespace-nowrap text-ds-soft">{fmt(r.playedAt)}</td>
                                                <td className="py-2 pr-3"><span className="inline-flex items-center gap-2"><span className="font-bold text-ds-text">{r.displayName}</span><PlatformTag platform={r.platform} /></span></td>
                                                <td className="py-2 pr-3 text-ds-text">{r.modeName}</td>
                                                <td className="py-2 text-ds-soft">#{r.matchNumber}</td>
                                            </tr>
                                        ))}
                                    </tbody>
                                </table>
                            </div>
                            {pages > 1 && (
                                <div className="flex items-center gap-2">
                                    <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={page <= 1} onClick={() => setPage(p => p - 1)}>{t('history.prev')}</button>
                                    <span className="text-sm 3xl:text-base text-ds-soft">{t('history.page', { page, pages })}</span>
                                    <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={page >= pages} onClick={() => setPage(p => p + 1)}>{t('history.next')}</button>
                                </div>
                            )}
                        </>
                    )}
                </div>
            </Card>
        </div>
    );
}
