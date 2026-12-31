import { useEffect, useState } from 'react';
import { Check, Clock, Minus, Undo2, X } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Alert, Badge, Button, Checkbox, Empty, Field, Input, Select, Spinner, Textarea } from '../../../components/ds';
import api from '../../../services/api';
import Dialog from './Dialog';
import { errorCode, type ServerMember, type ServerOverview } from './types';

// Acciones sobre miembros: el formulario, el resultado persona por persona y el historial (parte 7).
export type MemberActionKind = 'role_add' | 'role_remove' | 'nick' | 'timeout' | 'untimeout' | 'kick' | 'ban' | 'unban';
export type Person = Pick<ServerMember, 'id' | 'name' | 'nick' | 'roles'>;
export const MAX_MEMBERS = 50; // el mismo tope que el servidor
const NEEDS: Record<MemberActionKind, string> = { role_add: 'MANAGE_ROLES', role_remove: 'MANAGE_ROLES', nick: 'MANAGE_NICKNAMES', timeout: 'MODERATE_MEMBERS', untimeout: 'MODERATE_MEMBERS', kick: 'KICK_MEMBERS', ban: 'BAN_MEMBERS', unban: 'BAN_MEMBERS' };
const TIMES = [5, 10, 60, 1440, 10080, 40320];
const UNITS = { minutes: 1, hours: 60, days: 1440 };

interface Target { id: string; name: string; status: string; error?: string | null }
interface Action {
    id: number; action: MemberActionKind; userName: string; reason?: string | null; status: string; undoOf?: number | null; undone: boolean; canUndo: boolean; role?: string | null; nick?: string | null; until?: string | null; deleteDays: number; logFailed: boolean;
    createdAt: string; total: number; done: number; left: number; targets: Target[];
}

const useMessages = () => {
    const { t, i18n } = useTranslation('discordmanage');
    return {
        t,
        error: (code: string) => t(`actions.errors.${code}`, { defaultValue: t(`errors.${code}`, { defaultValue: t('actions.errors.unexpected') }) }),
        date: (d: string) => new Date(d).toLocaleString(i18n.language, { dateStyle: 'medium', timeStyle: 'short' }),
    };
};

/** Pide los datos de la acción, la empieza y enseña el resultado en la misma ventana. */
export function ActionDialog({ data, action, members, onDone, onClose }: { data: ServerOverview; action: MemberActionKind; members: Person[]; onDone: () => void; onClose: () => void }) {
    const { t, error: message } = useMessages();
    const { i18n } = useTranslation();
    const [role, setRole] = useState('');
    const [nick, setNick] = useState(members[0]?.nick ?? '');
    const [time, setTime] = useState('10');
    const [amount, setAmount] = useState('30');
    const [unit, setUnit] = useState<keyof typeof UNITS>('minutes');
    const [reason, setReason] = useState('');
    const [notify, setNotify] = useState(false);
    const [days, setDays] = useState('0');
    const [typed, setTyped] = useState('');
    const [error, setError] = useState('');
    const [busy, setBusy] = useState(false);
    const [id, setId] = useState<number | null>(null);

    const give = action === 'role_add', out = action === 'kick' || action === 'ban', count = out && members.length > 1; // con varias personas se escribe cuántas son
    // Al dar, los que a alguien le faltan; al quitar, los que alguien tiene.
    const roles = data.roles.filter(r => !r.everyone && !r.managed && !r.aboveBot && !r.aboveYou && !(give && r.admin) && members.some(m => m.roles.includes(r.id) !== give));
    const minutes = time === 'custom' ? Math.round(Number(amount) * UNITS[unit]) : Number(time);
    const badTime = action === 'timeout' && !(minutes >= 1 && minutes <= 40320);
    const noPermission = !data.bot.isAdmin && data.bot.permissions.some(p => p.name === NEEDS[action] && !p.ok);
    const ready = !noPermission && !badTime && (!count || typed.trim() === String(members.length)) && (!action.startsWith('role') || roles.some(r => r.id === role)) && (action !== 'nick' || nick.trim() !== (members[0]?.nick ?? ''));

    const start = async () => {
        setBusy(true); setError('');
        try {
            const r = await api.post(`/discord/server/${data.guild.id}/members/actions`, {
                action, members: members.map(m => m.id), roleId: role || undefined, nick: action === 'nick' ? nick : undefined, minutes: action === 'timeout' ? minutes : undefined,
                reason: reason.trim() || undefined, notify, deleteDays: action === 'ban' ? Number(days) : undefined, confirm: count ? Number(typed) : undefined, lang: i18n.language.slice(0, 2),
            });
            setId(r.data.id);
        } catch (e) { setError(errorCode(e)); }
        setBusy(false);
    };

    return (
        <Dialog title={t(`actions.${action}`)} onClose={() => { if (!busy) onClose(); }} actions={id != null ? <Button onClick={onClose}>{t('actions.close')}</Button> : <>
            <Button variant="secondary" disabled={busy} onClick={onClose}>{t('design.cancel')}</Button>
            <Button variant={out ? 'danger' : 'primary'} loading={busy} disabled={busy || !ready} onClick={start}>{t(`actions.do.${action}`)}</Button>
        </>}>
            {id != null ? <ActionView guildId={data.guild.id} id={id} started onDone={onDone} /> : (
                <div className="space-y-4">
                    {error && <Alert tone="danger">{message(error)}</Alert>}
                    {noPermission && <Alert tone="danger">{t('actions.noPermission', { permission: t(`permissions.${NEEDS[action]}`) })}</Alert>}
                    <div>
                        <p className="text-sm font-semibold text-ds-text mb-2">{t('actions.people', { count: members.length })}</p>
                        <ul data-people className="flex flex-wrap gap-1.5 max-h-32 overflow-y-auto text-sm">{members.map(m => <li key={m.id} className="px-2 py-1 rounded bg-ds-bg border border-ds-border text-ds-text break-all">{m.name}</li>)}</ul>
                    </div>
                    {out && <Alert tone="warn">{t(`actions.warn.${action}`)}</Alert>}
                    {action.startsWith('role') && (roles.length === 0 ? <Alert tone="info">{t(give ? 'actions.noRolesToGive' : 'actions.noRolesToRemove')}</Alert> : (
                        <Field label={t('members.role')} hint={give ? t('actions.roleHint') : undefined}>
                            <Select value={role} onChange={e => setRole(e.target.value)}><option value="">{t('actions.chooseRole')}</option>{roles.map(r => <option key={r.id} value={r.id}>{r.name}</option>)}</Select>
                        </Field>))}
                    {action === 'nick' && <Field label={t('members.nick')} hint={t('actions.nickHint')}><Input value={nick} maxLength={32} placeholder={t('members.noNick')} onChange={e => setNick(e.target.value)} /></Field>}
                    {action === 'timeout' && <>
                        <p className="text-sm text-ds-soft">{t('actions.timeoutHint')}</p>
                        <Field label={t('actions.time')}><Select value={time} onChange={e => setTime(e.target.value)}>{TIMES.map(m => <option key={m} value={m}>{t(`actions.times.${m}`)}</option>)}<option value="custom">{t('actions.times.custom')}</option></Select></Field>
                        {time === 'custom' && <div className="grid grid-cols-2 gap-3 items-end">
                            <Field label={t('actions.amount')}><Input type="number" min={1} value={amount} error={badTime} onChange={e => setAmount(e.target.value)} /></Field>
                            <Field label={t('actions.unit')}><Select value={unit} onChange={e => setUnit(e.target.value as keyof typeof UNITS)}>{Object.keys(UNITS).map(u => <option key={u} value={u}>{t(`actions.units.${u}`)}</option>)}</Select></Field>
                        </div>}
                        {badTime && <p className="text-sm text-ds-danger">{t('actions.errors.minutes')}</p>}
                    </>}
                    {action === 'ban' && <Field label={t('actions.deleteMessages')} hint={days === '0' ? undefined : t('actions.deleteHint')}><Select value={days} onChange={e => setDays(e.target.value)}>{['0', '1', '7'].map(d => <option key={d} value={d}>{t(`actions.deleteDays.${d}`)}</option>)}</Select></Field>}
                    <Field label={t('actions.reason')} hint={t('actions.reasonHint')}><Textarea rows={2} value={reason} maxLength={300} onChange={e => setReason(e.target.value)} /></Field>
                    {(out || action === 'timeout') && <Checkbox label={t('actions.notify')} checked={notify} onChange={e => setNotify(e.target.checked)} />}
                    {count && <Field label={t('actions.typeCount', { count: members.length })}><Input data-confirm inputMode="numeric" autoComplete="off" value={typed} maxLength={3} onChange={e => setTyped(e.target.value)} /></Field>}
                </div>
            )}
        </Dialog>
    );
}

const ICONS: Record<string, [typeof Check, string]> = { ok: [Check, 'text-ds-ok'], same: [Check, 'text-ds-faint'], failed: [X, 'text-ds-danger'], skipped: [Minus, 'text-ds-warn'], pending: [Clock, 'text-ds-faint'] };

/** Una acción: mientras se hace, se pregunta cada poco; al terminar, el resultado de cada persona. started: se acaba de pedir, así que al terminar hay que refrescar la lista aunque ya esté hecha. */
function ActionView({ guildId, id, started, onDone, onUndo }: { guildId: string; id: number; started: boolean; onDone: () => void; onUndo?: (id: number) => void }) {
    const { t, error: message, date } = useMessages();
    const url = `/discord/server/${guildId}/members/actions/${id}`;
    const [data, setData] = useState<Action | null>(null);
    const [offline, setOffline] = useState(false);
    const [error, setError] = useState('');
    const [busy, setBusy] = useState(false);

    useEffect(() => {
        let live = true, timer = 0, ran = started;
        const ask = async () => {
            let wait = 1500;
            try {
                const item: Action = (await api.get(url)).data.item;
                if (!live) return;
                setData(item); setOffline(false);
                if (item.status !== 'running') { if (ran) onDone(); return; }
                ran = true;
            } catch { if (!live) return; ran = true; setOffline(true); wait = 4000; }
            timer = window.setTimeout(ask, wait);
        };
        setData(null); ask();
        return () => { live = false; window.clearTimeout(timer); };
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [url]);

    const undo = async () => {
        setBusy(true); setError('');
        try { onUndo!((await api.post(`${url}/undo`)).data.id); } catch (e) { setError(errorCode(e)); }
        setBusy(false);
    };

    if (!data) return offline ? <Alert tone="warn">{t('apply.offline')}</Alert> : <div className="flex justify-center py-10"><Spinner /></div>;
    const running = data.status === 'running', finished = data.total - data.left;
    return (
        <div className="space-y-4">
            {error && <Alert tone="danger">{message(error)}</Alert>}
            {offline && <Alert tone="warn">{t('apply.offline')}</Alert>}
            {running ? <>
                <p className="text-sm text-ds-soft">{t('actions.runningHint')}</p>
                <div role="progressbar" aria-valuemin={0} aria-valuemax={data.total} aria-valuenow={finished} aria-label={t('actions.status.running')} className="h-2 rounded-full bg-ds-raised overflow-hidden"><div className="h-full bg-ds-accent transition-all" style={{ width: `${finished / data.total * 100}%` }} /></div>
            </> : <Alert tone={data.status === 'done' ? 'ok' : 'warn'}>{t(`actions.result.${data.status}`)}</Alert>}
            <Summary a={data} />
            <p className="text-sm text-ds-soft">{t('actions.by', { name: data.userName, date: date(data.createdAt) })}{data.reason && <><br /><span className="break-words">{t('actions.because', { reason: data.reason })}</span></>}</p>
            <ul className="space-y-1.5">
                {data.targets.map(p => {
                    const [Icon, tone] = ICONS[p.status] ?? ICONS.pending;
                    return (
                        <li key={p.id} data-target={p.status} className="flex flex-wrap items-center gap-x-2 gap-y-1 px-3 py-2 rounded-lg bg-ds-bg border border-ds-border text-sm">
                            <Icon className={`w-4 h-4 shrink-0 ${tone}`} aria-hidden /><span className="flex-1 min-w-0 font-semibold text-ds-text break-words">{p.name}</span>
                            <span className="shrink-0 text-ds-soft">{t(`actions.person.${p.status}`)}</span>
                            {p.error && <span className="basis-full text-ds-soft">{t(`actions.why.${p.error}`, { defaultValue: t('actions.why.rejected') })}</span>}
                        </li>
                    );
                })}
            </ul>
            {data.logFailed && <Alert tone="warn">{t('actions.log.failed')}</Alert>}
            {data.undone && <p className="text-sm text-ds-soft">{t('actions.undone')}</p>}
            {onUndo && data.canUndo && <Button variant="secondary" icon={<Undo2 />} loading={busy} disabled={busy} onClick={undo}>{t('actions.undo')}</Button>}
        </div>
    );
}

/** Qué se hizo, en una línea. */
function Summary({ a }: { a: Action }) {
    const { t, date } = useMessages();
    const key = a.action === 'nick' && a.nick == null ? 'nick_clear' : a.action === 'ban' && a.deleteDays > 0 ? `ban_${a.deleteDays}` : a.action;
    return <p className="font-semibold text-ds-text break-words">{a.undoOf != null && `${t('actions.undoing')}: `}{t(`actions.summary.${key}`, { role: a.role, nick: a.nick, date: a.action === 'timeout' && a.until ? date(a.until) : '' })}</p>;
}

export function MemberHistoryDialog({ guildId, onDone, onClose }: { guildId: string; onDone: () => void; onClose: () => void }) {
    const { t, error: message, date } = useMessages();
    const url = `/discord/server/${guildId}/members/actions`;
    const [items, setItems] = useState<Action[] | null>(null);
    const [more, setMore] = useState(false);
    const [one, setOne] = useState<number | null>(null);
    const [undoing, setUndoing] = useState<number | null>(null);
    const [error, setError] = useState('');
    const [busy, setBusy] = useState(false);

    const load = async (before?: number) => {
        setBusy(true); setError('');
        try { const r = await api.get(url, { params: { before } }); setItems(l => before && l ? [...l, ...r.data.items] : r.data.items); setMore(r.data.more); } catch (e) { setError(errorCode(e)); }
        setBusy(false);
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
    useEffect(() => { if (one == null) load(); }, [one, url]);

    return (
        <Dialog wide title={t('actions.history')} onClose={onClose} actions={one != null ? <Button variant="secondary" onClick={() => setOne(null)}>{t('apply.back')}</Button> : undefined}>
            {one != null ? <ActionView guildId={guildId} id={one} started={one === undoing} onDone={onDone} onUndo={x => { setUndoing(x); setOne(x); }} /> : (
                <div className="space-y-4">
                    {error && <><Alert tone="danger">{message(error)}</Alert><Button variant="secondary" onClick={() => load()}>{t('retry')}</Button></>}
                    {!items && !error && <div className="flex justify-center py-10"><Spinner /></div>}
                    {items?.length === 0 && <Empty icon={<Clock />} title={t('actions.noHistory')} />}
                    {!!items?.length && <ul className="space-y-1.5">{items.map(a => (
                        <li key={a.id}><button type="button" onClick={() => setOne(a.id)} className="w-full px-3 py-2.5 rounded-lg bg-ds-bg border border-ds-border hover:border-ds-accent text-left text-sm space-y-1">
                            <span className="flex flex-wrap items-center gap-x-3 gap-y-1"><Summary a={a} />{(a.undone || a.status !== 'done') && <span className="ml-auto"><Badge tone={a.undone ? undefined : a.status === 'running' ? 'accent' : 'warn'}>{t(a.undone ? 'actions.undoneTag' : `actions.status.${a.status}`)}</Badge></span>}</span>
                            <span className="block text-ds-soft break-words">{a.targets.map(p => p.name).join(', ')}{a.total > a.targets.length && ` ${t('actions.andMore', { count: a.total - a.targets.length })}`}</span>
                            <span className="block text-xs text-ds-soft">{t('actions.by', { name: a.userName, date: date(a.createdAt) })}</span>
                        </button></li>))}</ul>}
                    {more && <Button variant="secondary" loading={busy} disabled={busy} onClick={() => load(items![items!.length - 1].id)}>{t('actions.more')}</Button>}
                </div>
            )}
        </Dialog>
    );
}
