import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { FastForward, Pause, Play, Trash2 } from 'lucide-react';
import { Card, CopyButton, Field, NumberInput, Toggle, inputClass } from '../../../components/overlay-editor/ui';
import { TAKEDOWNS, soundById, type ActivityItem, type Role } from './data';
import type { Draft } from './store';
import type { LiveDraft, QueueModerators } from './live';
import { Dialog, Grid2, Notice, PlatformTag, Tag } from './shared';
import { LiveRewardRules } from './LivePoints';
import { LiveChatCard } from './LiveButtonLook';
import { LiveQueueCard } from './LiveQueue';
import { LiveRankingCard } from './LiveRanking';
import { LiveRolesCard } from './LiveRoles';
import { LiveTakedowns } from './LiveTakedowns';

// ─────────────────────────── Recompensas (lo de hoy, ahora atado a los botones) ───────────────────────────

export function RewardsTab({ d, onGoBoard }: { d: Draft; onGoBoard: () => void }) {
    const { t } = useTranslation('soundlibrary');
    const [page, setPage] = useState(1);
    const [dragOver, setDragOver] = useState<string | null>(null);
    const [msg, setMsg] = useState<string | null>(null);
    const PER = 9;
    const buttons = d.profiles.flatMap(p => p.buttons.map(b => ({ ...b, profile: p.name })));
    const rows = d.channelRewards.map(r => ({
        ...r,
        button: buttons.find(b => (r.platform === 'twitch' ? b.rewardTwitch : b.rewardKick) === r.title) ?? null,
    }));
    const missing = buttons.filter(b => b.rewardKick && !d.kickRewards.includes(b.rewardKick));
    const pages = Math.max(1, Math.ceil(rows.length / PER));
    const shown = rows.slice((page - 1) * PER, page * PER);
    return (
        <div className="space-y-6">
            <Notice tone="info">{t('rewards.intro')}</Notice>
            {missing.map(b => <Notice key={b.id} tone="warn">{t('rewards.missingOne', { reward: b.rewardKick, name: b.name })}</Notice>)}
            {msg && <Notice tone="ok">{msg}</Notice>}
            <Card title={t('rewards.title')} description={t('rewards.desc')}>
                <div className="grid grid-cols-1 md:grid-cols-2 lg:grid-cols-3 gap-3">
                    {shown.map(r => {
                        const key = `${r.platform}-${r.title}`;
                        return (
                            <div key={key}
                                onDragOver={e => { e.preventDefault(); setDragOver(key); }} onDragLeave={() => setDragOver(null)}
                                onDrop={e => { e.preventDefault(); setDragOver(null); const f = e.dataTransfer.files?.[0]; if (f) setMsg(d.live ? t('live.dropSoon') : t('board.dropped', { file: f.name, name: r.title })); }}
                                className={`rounded-lg border-2 p-3 bg-ds-bg transition-colors ${dragOver === key ? 'border-ds-accent border-dashed' : 'border-ds-border'}`}>
                                <div className="flex items-center gap-2 mb-2">
                                    <span className="w-3 h-3 rounded-full shrink-0" style={{ backgroundColor: r.color }} />
                                    <span className="font-bold text-sm 3xl:text-base text-ds-text truncate flex-1">{r.title}</span>
                                    <PlatformTag platform={r.platform} />
                                </div>
                                <p className="text-xs 3xl:text-sm text-ds-soft mb-2">{t('rewards.cost', { cost: r.cost })}</p>
                                {r.button ? (
                                    <button type="button" onClick={onGoBoard} className="w-full text-left p-2 rounded-md border border-ds-border bg-ds-surface hover:border-ds-accent">
                                        <p className="text-sm font-semibold text-ds-text truncate">🔊 {r.button.name}</p>
                                        <p className="text-xs text-ds-soft">{t('rewards.inProfile', { profile: r.button.profile })}{r.button.enabled ? '' : ` · ${t('rewards.off')}`}</p>
                                    </button>
                                ) : (
                                    <button type="button" onClick={onGoBoard} className="w-full p-3 rounded-md border-2 border-dashed border-ds-border text-xs 3xl:text-sm text-ds-soft hover:border-ds-accent hover:text-ds-accent-text">
                                        {t('rewards.empty')}
                                    </button>
                                )}
                            </div>
                        );
                    })}
                </div>
                {pages > 1 && (
                    <div className="mt-4 flex items-center justify-between">
                        <span className="text-xs 3xl:text-sm text-ds-soft">{t('rewards.pageOf', { page, pages })}</span>
                        <div className="flex gap-1">
                            {Array.from({ length: pages }, (_, i) => i + 1).map(n => (
                                <button key={n} type="button" onClick={() => setPage(n)} className={page === n ? 'ds-btn ds-btn--primary ds-btn--sm w-8' : 'ds-btn ds-btn--secondary ds-btn--sm w-8'}>{n}</button>
                            ))}
                        </div>
                    </div>
                )}
                <p className="mt-4 text-xs 3xl:text-sm text-ds-soft">{t('rewards.formats')}</p>
            </Card>
        </div>
    );
}

// ─────────────────────────── Formas de pedir (ajustes generales) ───────────────────────────

export function RequestsTab({ live = false, d }: { live?: boolean; d?: LiveDraft }) {
    const { t } = useTranslation('soundlibrary');
    const [cmdOn, setCmdOn] = useState(true);
    const [cmdName, setCmdName] = useState('sonido');
    const [aliases, setAliases] = useState('s, sonidos');
    const [role, setRole] = useState<Role>('subs');
    const [userCd, setUserCd] = useState(120);
    const [soundCd, setSoundCd] = useState(30);
    const [listCmd, setListCmd] = useState('sonidos');
    const [modRole, setModRole] = useState('mods');
    const [tipsOn, setTipsOn] = useState(true);
    const [tipMin, setTipMin] = useState(1);
    const [tipText, setTipText] = useState(true);
    const [pageOn, setPageOn] = useState(true);
    const [pageRank, setPageRank] = useState(true);
    const [chatMsg, setChatMsg] = useState('🔊 {usuario} pidió «{sonido}»');
    return (
        <div className="space-y-6">
            {d && (
                <LiveRewardRules d={d} />
            )}
            {d ? <LiveCommandCard d={d} /> : (
            <Card title={t('req.cmdTitle')} description={t('req.cmdDesc')}>
                <div className="space-y-4">
                    <Toggle checked={cmdOn} onChange={setCmdOn} label={t('req.cmdOn')} />
                    <Grid2>
                        <Field label={t('req.cmdName')} hint={t('req.cmdNameHint', { name: cmdName })}><input className={inputClass} value={cmdName} onChange={e => setCmdName(e.target.value)} /></Field>
                        <Field label={t('req.aliases')} hint={t('req.aliasesHint')}><input className={inputClass} value={aliases} onChange={e => setAliases(e.target.value)} /></Field>
                        <Field label={t('req.who')} hint={t('req.whoHint')}>
                            <select className={inputClass} value={role} onChange={e => setRole(e.target.value as Role)}>
                                {(['everyone', 'followers', 'subs', 'vip', 'mods'] as Role[]).map(r => <option key={r} value={r}>{t(`role.${r}`)}</option>)}
                            </select>
                        </Field>
                        <Field label={t('req.listCmd')} hint={t('req.listCmdHint', { name: listCmd })}><input className={inputClass} value={listCmd} onChange={e => setListCmd(e.target.value)} /></Field>
                        <Field label={t('req.userCd')}><NumberInput value={userCd} min={0} max={3600} onChange={setUserCd} /></Field>
                        <Field label={t('req.soundCd')}><NumberInput value={soundCd} min={0} max={3600} onChange={setSoundCd} /></Field>
                    </Grid2>
                    <p className="text-xs 3xl:text-sm text-ds-soft">{t('req.cmdNote')}</p>
                </div>
            </Card>
            )}
            <Card title={t('req.modsTitle')} description={t('req.modsDesc')}>
                <Grid2>
                    <Field label={t('req.modRole')}>
                        <select className={inputClass} value={d ? d.queue.moderators : modRole}
                            onChange={e => (d ? d.setQueueModerators(e.target.value as QueueModerators) : setModRole(e.target.value))}>
                            <option value="mods">{t('req.modRoleMods')}</option>
                            <option value="lead">{t('req.modRoleLead')}</option>
                            <option value="owner">{t('req.modRoleOwner')}</option>
                        </select>
                    </Field>
                    <div className="text-sm 3xl:text-base text-ds-soft space-y-1">
                        <p><b className="text-ds-text">!{d ? d.command.name : cmdName} saltar</b> — {t('req.modSkip')}</p>
                        <p><b className="text-ds-text">!{d ? d.command.name : cmdName} pausar</b> · <b className="text-ds-text">!{d ? d.command.name : cmdName} seguir</b> — {t('req.modPause')}</p>
                        <p><b className="text-ds-text">!{d ? d.command.name : cmdName} vaciar</b> — {t('req.modClear')}</p>
                    </div>
                </Grid2>
                {d && <p className="mt-3 text-xs 3xl:text-sm text-ds-soft">{t('req.modNoteLive')}</p>}
            </Card>
            {d ? <LiveTipsCard d={d} /> : (
            <Card title={t('req.tipsTitle')} description={t('req.tipsDesc')}>
                <div className="space-y-4">
                    <Toggle checked={tipsOn} onChange={setTipsOn} label={t('req.tipsOn')} hint={t('req.tipsOnHint')} />
                    <Grid2>
                        <Field label={t('req.tipMin')} hint={t('req.tipMinHint')}><NumberInput value={tipMin} min={1} max={1000} onChange={setTipMin} /></Field>
                        <Toggle checked={tipText} onChange={setTipText} label={t('req.tipText')} hint={t('req.tipTextHint')} />
                    </Grid2>
                    <Notice tone="info">{t('req.tipsNote')}</Notice>
                </div>
            </Card>
            )}
            {d && <LiveChatCard d={d} />}
            {d && <LivePageCard d={d} />}
            {d && <LiveRankingCard d={d} />}
            {d && <LiveRolesCard />}
            {live && <Notice tone="info">{t('live.exampleBelow')}</Notice>}

            {!d && (
            <Card title={t('req.chatTitle')} description={t('req.chatDesc')}>
                <Field label={t('req.chatMsg')} hint={t('board.vars')}><input className={inputClass} value={chatMsg} onChange={e => setChatMsg(e.target.value)} /></Field>
            </Card>
            )}

            <Card title={t('req.otherTitle')} description={t('req.otherDesc')}>
                <ul className="space-y-2 text-sm 3xl:text-base text-ds-soft">
                    <li><b className="text-ds-text">{t('req.wheel')}</b> — {t('req.wheelBody')}</li>
                    <li><b className="text-ds-text">{t('req.api')}</b> — {t('req.apiBody')} <code className="text-xs">GET /sounds</code> · <code className="text-xs">POST /sounds/play</code></li>
                </ul>
            </Card>

            {d ? <LiveExtensionCard d={d} /> : <Card title={t('req.extTitle')} description={t('req.extDesc')}>
                <div className="space-y-3">
                    <div className="flex items-center justify-between gap-3 p-3 rounded-lg border border-ds-border bg-ds-bg">
                        <div>
                            <p className="text-sm 3xl:text-base font-semibold text-ds-text">{t('req.extStatus')}</p>
                            <p className="text-xs 3xl:text-sm text-ds-soft">{t('req.extStatusHint')}</p>
                        </div>
                        <Tag tone="warn">{t('req.extNotInstalled')}</Tag>
                    </div>
                    <p className="text-xs 3xl:text-sm text-ds-soft">{t('req.extBits')}</p>
                </div>
            </Card>}

            {!d && <Card title={t('req.pageTitle')} description={t('req.pageDesc')}>
                <div className="space-y-4">
                    <Toggle checked={pageOn} onChange={setPageOn} label={t('req.pageOn')} />
                    <div className="flex flex-wrap items-center gap-2">
                        <code className="px-3 py-2 rounded-lg bg-ds-bg border border-ds-border text-sm text-ds-text">https://decatron.net/sonidos/tu_canal</code>
                        <CopyButton text="https://decatron.net/sonidos/tu_canal" label={t('common.copy')} doneLabel={t('common.copied')} />
                    </div>
                    <Toggle checked={pageRank} onChange={setPageRank} label={t('req.pageRank')} hint={t('req.pageRankHint')} />
                    <p className="text-xs 3xl:text-sm text-ds-soft">{t('req.pageNote')}</p>
                </div>
            </Card>}
        </div>
    );
}

// ─────────────────────────── Actividad en vivo ───────────────────────────

export function ActivityTab({ d }: { d: Draft }) {
    const { t } = useTranslation('soundlibrary');
    const [localItems, setItems] = useState<ActivityItem[]>(d.activity);
    const items = d.live ? d.activity : localItems;
    const [filter, setFilter] = useState<'all' | 'twitch' | 'kick'>('all');
    const skipCurrent = () => setItems(prev => {
        const list = prev.map(x => (x.status === 'playing' ? { ...x, status: 'skipped' as const } : x));
        const nextIdx = list.findIndex(x => x.status === 'queued');
        if (nextIdx >= 0) list[nextIdx] = { ...list[nextIdx], status: 'playing' };
        return list;
    });
    const clear = () => setItems(prev => prev.map(x => (x.status === 'queued' ? { ...x, status: 'skipped' as const } : x)));
    const shown = items.filter(x => filter === 'all' || x.platform === filter);
    const queued = items.filter(x => x.status === 'queued').length;
    const statusTone = (s: ActivityItem['status']) => (s === 'played' ? 'ok' : s === 'skipped' || s === 'failed' ? 'danger' : s === 'playing' ? 'accent' : 'warn') as 'ok' | 'danger' | 'accent' | 'warn';
    return (
        <div className="space-y-6">
            {d.live ? <LiveQueueCard d={d as LiveDraft} /> : <Card title={t('act.queueTitle')} description={t('act.queueDesc')}>
                <div className="flex flex-wrap items-center gap-2">
                    {d.queuePaused
                        ? <button type="button" className="ds-btn ds-btn--primary ds-btn--sm" onClick={() => d.setQueuePaused(false)}><Play className="w-4 h-4" />{t('act.resume')}</button>
                        : <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => d.setQueuePaused(true)}><Pause className="w-4 h-4" />{t('act.pause')}</button>}
                    <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={skipCurrent}><FastForward className="w-4 h-4" />{t('act.skip')}</button>
                    <button type="button" className="ds-btn ds-btn--danger ds-btn--sm" disabled={queued === 0} onClick={clear}><Trash2 className="w-4 h-4" />{t('act.clear', { count: queued })}</button>
                    <span className={`ml-auto text-sm 3xl:text-base font-bold ${d.queuePaused ? 'text-ds-warn' : 'text-ds-ok'}`}>{d.queuePaused ? t('act.paused') : t('act.running')}</span>
                </div>
                {d.queuePaused && <div className="mt-3"><Notice tone="warn">{t('act.pausedNote')}</Notice></div>}
            </Card>}

            <Card title={t('act.feedTitle')} description={t('act.feedDesc')} actions={
                <div className="flex gap-1">
                    {(['all', 'twitch', 'kick'] as const).map(f => <button key={f} type="button" onClick={() => setFilter(f)} className={filter === f ? 'ds-btn ds-btn--primary ds-btn--sm' : 'ds-btn ds-btn--secondary ds-btn--sm'}>{t(`act.f.${f}`)}</button>)}
                </div>
            }>
                <p className="mb-3 text-xs 3xl:text-sm text-ds-soft">{t('act.historyNote')}</p>
                {shown.length === 0 && <Notice tone="info">{t('live.noActivity')}</Notice>}
                <ul className="divide-y divide-ds-border">
                    {shown.map(x => (
                        <li key={x.id} className="py-2.5 flex flex-wrap items-center gap-3 text-sm 3xl:text-base">
                            <span className="w-20 whitespace-nowrap text-xs 3xl:text-sm text-ds-soft">{x.minutesAgo === 0 ? t('act.now') : t('act.ago', { count: x.minutesAgo })}</span>
                            <PlatformTag platform={x.platform} />
                            <span className="font-semibold text-ds-text">{x.user}</span>
                            <span className="text-ds-soft">→</span>
                            <span className="font-semibold text-ds-text">{x.button}</span>
                            <span className="text-xs 3xl:text-sm text-ds-soft">{t(`act.via.${x.via}`)}{x.amount ? ` · ${x.amount}` : ''}</span>
                            <span className="ml-auto flex items-center gap-2">
                                {x.reason && <span className="text-xs 3xl:text-sm text-ds-danger">{t(`act.reason.${x.reason}`)}</span>}
                                {x.reasonCode && <span className="text-xs 3xl:text-sm text-ds-danger">{t(`act.why.${x.reasonCode}`, { count: x.waitLeft ?? 0, defaultValue: x.reasonCode })}</span>}
                                {x.status === 'queued' && x.waitLeft !== undefined && <span className="text-xs 3xl:text-sm text-ds-warn">{x.waitLeft > 0 ? t('act.turnIn', { count: x.waitLeft }) : t('act.turnSoon')}</span>}
                                {x.points && x.points !== 'none' && !(x.points === 'failed' && x.pointsError === 'already') && <span className="text-xs 3xl:text-sm text-ds-soft">{t(`act.points.${x.points}`)}</span>}
                                {x.reasonText && <span className="text-xs 3xl:text-sm text-ds-danger">{x.reasonText}</span>}
                                <Tag tone={statusTone(x.status)}>{t(`act.status.${x.status}`)}</Tag>
                            </span>
                        </li>
                    ))}
                </ul>
            </Card>
        </div>
    );
}

// ─────────────────────────── Retiros y reportes ───────────────────────────

export function TakedownsTab({ live = false, onSeen }: { live?: boolean; onSeen?: () => void }) {
    // F5.2: en el panel real, los pedidos de verdad y la apelación; el borrador sigue con los datos de ejemplo
    return live ? <LiveTakedowns onSeen={onSeen} /> : <DraftTakedowns />;
}

function DraftTakedowns() {
    const { t } = useTranslation('soundlibrary');
    const [appealing, setAppealing] = useState<number | null>(null);
    const [text, setText] = useState('');
    const [sent, setSent] = useState<Set<number>>(new Set());
    return (
        <div className="space-y-6">
            <Card title={t('td.countTitle')}>
                <div className="flex flex-wrap items-center gap-6">
                    <div><p className="text-3xl font-black text-ds-text">0 / 3</p><p className="text-xs 3xl:text-sm text-ds-soft">{t('td.countLabel')}</p></div>
                    <p className="flex-1 min-w-[200px] text-sm 3xl:text-base text-ds-soft">{t('td.countDesc')}</p>
                </div>
            </Card>

            <Card title={t('td.listTitle')} description={t('td.listDesc')}>
                <div className="space-y-3">
                    {TAKEDOWNS.map(x => {
                        const s = soundById(x.soundId);
                        const appealed = sent.has(x.id) || x.status === 'appealed';
                        return (
                            <div key={x.id} className="p-4 rounded-lg border border-ds-border bg-ds-bg space-y-2">
                                <div className="flex flex-wrap items-center gap-2">
                                    <span className="font-bold text-ds-text">{s?.name}</span>
                                    <Tag>{t(`td.reason.${x.reason}`)}</Tag>
                                    <span className="text-xs 3xl:text-sm text-ds-soft">{x.date}</span>
                                    <span className="ml-auto">
                                        {x.status === 'hidden' && !appealed && <Tag tone="warn">{t('td.status.hidden', { days: x.daysLeft })}</Tag>}
                                        {appealed && <Tag tone="accent">{t('td.status.appealed')}</Tag>}
                                        {x.status === 'confirmed' && <Tag tone="danger">{t('td.status.confirmed')}</Tag>}
                                        {x.status === 'rejected' && <Tag tone="ok">{t('td.status.rejected')}</Tag>}
                                    </span>
                                </div>
                                {x.status === 'hidden' && <p className="text-sm 3xl:text-base text-ds-soft">{t('td.hiddenBody', { days: x.daysLeft })}</p>}
                                {x.status === 'rejected' && <p className="text-sm 3xl:text-base text-ds-soft">{t('td.rejectedBody')}</p>}
                                {x.status === 'hidden' && !appealed && <button type="button" className="ds-btn ds-btn--primary ds-btn--sm" onClick={() => setAppealing(x.id)}>{t('td.appeal')}</button>}
                            </div>
                        );
                    })}
                </div>
            </Card>

            <Card title={t('td.howTitle')}>
                <ol className="list-decimal pl-5 space-y-1.5 text-sm 3xl:text-base text-ds-soft">
                    <li>{t('td.how1')}</li><li>{t('td.how2')}</li><li>{t('td.how3')}</li><li>{t('td.how4')}</li><li>{t('td.how5')}</li>
                </ol>
                <p className="mt-3 text-sm 3xl:text-base text-ds-soft">{t('td.notify')}</p>
            </Card>

            {appealing !== null && (
                <Dialog title={t('td.appealTitle')} onClose={() => setAppealing(null)} footer={
                    <>
                        <button type="button" className="ds-btn ds-btn--secondary" onClick={() => setAppealing(null)}>{t('common.cancel')}</button>
                        <button type="button" className="ds-btn ds-btn--primary" disabled={text.trim().length < 20} onClick={() => { setSent(prev => new Set(prev).add(appealing)); setAppealing(null); setText(''); }}>{t('td.appealSend')}</button>
                    </>
                }>
                    <p className="text-sm 3xl:text-base text-ds-soft">{t('td.appealDesc')}</p>
                    <Field label={t('td.appealText')} hint={t('td.appealHint')}>
                        <textarea className={`${inputClass} min-h-[120px]`} value={text} onChange={e => setText(e.target.value)} />
                    </Field>
                </Dialog>
            )}
        </div>
    );
}

/** Tarjeta real del comando del chat (F4.2): se guarda con su botón y muestra los nombres que chocan con un comando existente. */
function LiveCommandCard({ d }: { d: LiveDraft }) {
    const { t } = useTranslation('soundlibrary');
    const [c, setC] = useState(d.command);
    const [aliases, setAliases] = useState(d.command.aliases.join(', '));
    const [busy, setBusy] = useState(false);
    const [msg, setMsg] = useState<{ ok: boolean; text: string } | null>(null);
    const conflicts = d.commandConflicts.filter(x => x.buttonId == null);
    const save = async () => {
        setBusy(true); setMsg(null);
        const err = await d.saveCommand({ ...c, aliases: aliases.split(',').map(a => a.trim()).filter(Boolean) });
        setBusy(false);
        setMsg(err ? { ok: false, text: t(`req.err.${err}`, { defaultValue: t('live.err.unknown') }) } : { ok: true, text: t('live.saved') });
    };
    return (
        <Card title={t('req.cmdTitle')} description={t('req.cmdDesc')}>
            <div className="space-y-4">
                <Toggle checked={c.enabled} onChange={v => setC({ ...c, enabled: v })} label={t('req.cmdOn')} />
                <Grid2>
                    <Field label={t('req.cmdName')} hint={t('req.cmdNameHint', { name: c.name })}><input className={inputClass} value={c.name} onChange={e => setC({ ...c, name: e.target.value.replace(/\s/g, '').toLowerCase() })} /></Field>
                    <Field label={t('req.aliases')} hint={t('req.aliasesHint')}><input className={inputClass} value={aliases} onChange={e => setAliases(e.target.value)} /></Field>
                    <Field label={t('req.who')} hint={t('req.whoHint')}>
                        <select className={inputClass} value={c.role} onChange={e => setC({ ...c, role: e.target.value as Role })}>
                            {(['everyone', 'followers', 'subs', 'vip', 'mods'] as Role[]).map(r => <option key={r} value={r}>{t(`role.${r}`)}</option>)}
                        </select>
                    </Field>
                    <Field label={t('req.listCmd')} hint={t('req.listCmdHintLive', { name: c.listCommand })}><input className={inputClass} value={c.listCommand} onChange={e => setC({ ...c, listCommand: e.target.value.replace(/\s/g, '').toLowerCase() })} /></Field>
                    <Field label={t('req.userCd')}><NumberInput value={c.userCooldownS} min={0} max={3600} onChange={v => setC({ ...c, userCooldownS: v })} /></Field>
                    <Field label={t('req.soundCd')}><NumberInput value={c.soundCooldownS} min={0} max={3600} onChange={v => setC({ ...c, soundCooldownS: v })} /></Field>
                </Grid2>
                <p className="text-xs 3xl:text-sm text-ds-soft">{t('req.cmdNoteLive')}</p>
                {conflicts.length > 0 && (
                    <Notice tone="warn">{t('req.conflicts', { list: conflicts.map(x => `!${x.command} (${t(`req.with.${x.with}`)})`).join(', ') })}</Notice>
                )}
                {msg && <Notice tone={msg.ok ? 'info' : 'warn'}>{msg.text}</Notice>}
                <button type="button" className="ds-btn ds-btn--primary ds-btn--sm" disabled={busy} onClick={save}>{busy ? t('live.saving') : t('req.saveCommand')}</button>
            </div>
        </Card>
    );
}

/** F6.1 — Página pública real: encenderla, mostrar los +18 y su enlace (el mismo que da el comando de la lista). */
function LivePageCard({ d }: { d: LiveDraft }) {
    const { t } = useTranslation('soundlibrary');
    const { page } = d;
    return (
        <Card title={t('req.pageTitle')} description={t('req.pageDesc')}>
            <div className="space-y-4">
                <Toggle checked={page.enabled} onChange={v => d.setPage({ enabled: v })} label={t('req.pageOn')} hint={t('req.pageOnHint', { name: d.command.listCommand })} />
                {page.enabled && (
                    <>
                        {page.url && (
                            <div className="flex flex-wrap items-center gap-3">
                                <a href={page.url} target="_blank" rel="noopener noreferrer" className="text-sm 3xl:text-base font-bold text-ds-text underline break-all">{page.url}</a>
                                <CopyButton text={page.url} label={t('common.copy')} doneLabel={t('common.copied')} />
                            </div>
                        )}
                        <Toggle checked={page.showAdult} onChange={v => d.setPage({ showAdult: v })} label={t('req.pageAdult')} hint={t('req.pageAdultHint')} />
                    </>
                )}
                <p className="text-xs 3xl:text-sm text-ds-soft">{t('req.pageNoteLive')}</p>
            </div>
        </Card>
    );
}

/** F7 — Extensión de Twitch: interruptor general y cuántos botones del perfil activo se pueden pedir gratis en ella. */
function LiveExtensionCard({ d }: { d: LiveDraft }) {
    const { t } = useTranslation('soundlibrary');
    const buttons = (d.profiles.find(p => p.id === d.activeProfile)?.buttons ?? []).filter(b => b.enabled);
    const free = buttons.filter(b => b.extensionFree).length;
    const bits = buttons.filter(b => b.bits !== null).length;
    return (
        <Card title={t('req.extTitle')} description={t('req.extDesc')}>
            <div className="space-y-4">
                <Notice tone="info">{t('req.extPreparing')}</Notice>
                <Toggle checked={d.extensionOn} onChange={d.setExtensionOn} label={t('req.extOn')} hint={t('req.extOnHint')} />
                {d.extensionOn && <p className="text-sm 3xl:text-base text-ds-text">{free === 0 ? t('req.extNoFree') : t('req.extFree', { count: free })}{bits > 0 && ` ${t('req.extWithBits', { count: bits })}`}</p>}
                <p className="text-xs 3xl:text-sm text-ds-soft">{t('req.extBitsLive')}</p>
                <p className="text-xs 3xl:text-sm text-ds-soft">{t('req.extNoteLive')}</p>
            </div>
        </Card>
    );
}

/** F4.4 — Propinas reales: qué botones se pueden elegir en la página de Tips, en qué moneda y el enlace a la página. */
function LiveTipsCard({ d }: { d: LiveDraft }) {
    const { t } = useTranslation('soundlibrary');
    const profile = d.profiles.find(p => p.id === d.activeProfile);
    const withTip = (profile?.buttons ?? []).filter(b => b.tipMin !== null);
    const tips = d.tips;
    const url = tips ? `${window.location.origin}/tip/${encodeURIComponent(tips.channel)}` : '';
    return (
        <Card title={t('req.tipsTitle')} description={t('req.tipsDesc')}>
            <div className="space-y-4">
                {!tips ? (
                    <Notice tone="warn">{t('req.tipsNoConfig')} <a className="underline font-bold" href="/features/tips">{t('req.tipsGoConfig')}</a></Notice>
                ) : (
                    <>
                        {!tips.enabled && <Notice tone="warn">{t('req.tipsDisabled')} <a className="underline font-bold" href="/features/tips">{t('req.tipsGoConfig')}</a></Notice>}
                        <div className="flex flex-wrap items-center gap-3">
                            <p className="text-sm 3xl:text-base text-ds-soft min-w-0 break-all">{t('req.tipsPage')} <b className="text-ds-text">{url}</b></p>
                            <CopyButton text={url} label={t('common.copy')} doneLabel={t('common.copied')} />
                        </div>
                        <p className="text-sm 3xl:text-base text-ds-soft">{t('req.tipsCurrency', { currency: tips.currency })}</p>
                    </>
                )}
                {withTip.length === 0 ? (
                    <p className="text-sm 3xl:text-base text-ds-soft">{t('req.tipsNone')}</p>
                ) : (
                    <div>
                        <p className="text-sm 3xl:text-base font-semibold text-ds-text mb-2">{t('req.tipsList', { count: withTip.length })}</p>
                        <ul className="grid grid-cols-1 sm:grid-cols-2 2xl:grid-cols-3 gap-2">
                            {withTip.map(b => (
                                <li key={b.id} className="flex items-center justify-between gap-3 p-2 rounded-lg border border-ds-border bg-ds-bg">
                                    <span className={`text-sm 3xl:text-base truncate ${b.enabled ? 'text-ds-text' : 'text-ds-soft line-through'}`}>{b.name}</span>
                                    <Tag>{b.tipMin} {tips?.currency ?? 'USD'}</Tag>
                                </li>
                            ))}
                        </ul>
                    </div>
                )}
                <ul className="text-xs 3xl:text-sm text-ds-soft list-disc pl-5 space-y-1">
                    <li>{t('req.tipsRuleMin')}</li>
                    <li>{t('req.tipsRuleAlert')}</li>
                    <li>{t('req.tipsRuleRole')}</li>
                </ul>
            </div>
        </Card>
    );
}
