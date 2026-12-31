import { useEffect, useMemo, useState } from 'react';
import { CheckSquare, Clock, Megaphone, ShieldOff, Users } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Alert, Badge, Button, Checkbox, Empty, Field, Input, Select, Spinner } from '../../../components/ds';
import { ConfigCard } from '../../../components/dashboard/config';
import api from '../../../services/api';
import BansDialog from './BansDialog';
import Dialog from './Dialog';
import LogDialog from './LogDialog';
import { ActionDialog, MAX_MEMBERS, MemberHistoryDialog, type MemberActionKind, type Person } from './MemberActions';
import { RoleDot } from './RolesTab';
import { errorCode, type MemberPage, type ServerMember, type ServerOverview } from './types';

export default function MembersTab({ data, role, setRole }: { data: ServerOverview; role: string; setRole: (id: string) => void }) {
    const { t, i18n } = useTranslation('discordmanage');
    const [text, setText] = useState('');
    const [q, setQ] = useState('');
    const [sort, setSort] = useState('name');
    const [page, setPage] = useState(1);
    const [list, setList] = useState<MemberPage | null>(null);
    const [error, setError] = useState<string | null>(null);
    const [loading, setLoading] = useState(true);
    const [selected, setSelected] = useState<ServerMember | null>(null);
    const [attempt, setAttempt] = useState(0);
    const [picking, setPicking] = useState(false);
    const [picked, setPicked] = useState<ServerMember[]>([]); // se conserva al cambiar de página o de búsqueda
    const [action, setAction] = useState<{ kind: MemberActionKind; members: Person[] } | null>(null);
    const [bans, setBans] = useState(false);
    const [history, setHistory] = useState(false);
    const [log, setLog] = useState(false);
    const canEdit = data.you.canEdit, full = picked.length >= MAX_MEMBERS;
    const stop = () => { setPicking(false); setPicked([]); };
    const toggle = (m: ServerMember) => setPicked(l => l.some(x => x.id === m.id) ? l.filter(x => x.id !== m.id) : [...l, m]);
    const changed = () => { setAttempt(n => n + 1); stop(); };
    const act = (kind: MemberActionKind, members: ServerMember[]) => { setSelected(null); setAction({ kind, members }); };
    const roles = useMemo(() => new Map(data.roles.map(r => [r.id, r])), [data.roles]);

    useEffect(() => {
        const id = window.setTimeout(() => { setQ(text.trim()); setPage(1); }, 350);
        return () => window.clearTimeout(id);
    }, [text]);

    useEffect(() => {
        let live = true; // una respuesta vieja no pisa a la nueva
        setLoading(true);
        api.get(`/discord/server/${data.guild.id}/members`, { params: { q: q || undefined, role: role || undefined, sort, page } })
            .then(r => { if (live) { setList(r.data); setError(null); } })
            .catch(e => { if (live) { setList(null); setError(errorCode(e)); } })
            .finally(() => { if (live) setLoading(false); });
        return () => { live = false; };
    }, [data.guild.id, q, role, sort, page, attempt]);

    const date = (v?: string | null, time = false) => v ? new Date(v).toLocaleString(i18n.language, time ? { dateStyle: 'medium', timeStyle: 'short' } : { dateStyle: 'medium' }) : '—';
    const rolesOf = (m: ServerMember) => data.roles.filter(r => m.roles.includes(r.id)); // ya vienen del más alto al más bajo
    const tags = (m: ServerMember) => <>
        {m.isOwner && <Badge tone="accent">{t('members.owner')}</Badge>}
        {m.bot && <Badge>{t('members.bot')}</Badge>}
        {m.timeoutUntil && <Badge tone="warn">{t('members.muted')}</Badge>}
    </>;

    return (
        <ConfigCard icon={<Users />} title={t('members.title')} hint={t('members.hint')}>
            <div className="flex flex-wrap gap-2 mb-4">
                {canEdit && !picking && <Button variant="secondary" size="sm" icon={<CheckSquare />} onClick={() => setPicking(true)}>{t('actions.pick')}</Button>}
                <Button variant="secondary" size="sm" icon={<Clock />} onClick={() => setHistory(true)}>{t('actions.history')}</Button>
                <Button variant="secondary" size="sm" icon={<ShieldOff />} onClick={() => setBans(true)}>{t('actions.bans')}</Button>
                {canEdit && <Button variant="secondary" size="sm" icon={<Megaphone />} onClick={() => setLog(true)}>{t('actions.log.title')}</Button>}
            </div>
            <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-4 mb-4">
                <div className="lg:col-span-2"><Field label={t('members.search')}><Input type="search" value={text} maxLength={100} placeholder={t('members.searchPlaceholder')} onChange={e => setText(e.target.value)} /></Field></div>
                <Field label={t('members.role')}>
                    <Select value={roles.has(role) ? role : ''} onChange={e => { setRole(e.target.value); setPage(1); }}>
                        <option value="">{t('members.allRoles')}</option>
                        {data.roles.filter(r => !r.everyone).map(r => <option key={r.id} value={r.id}>{r.name}</option>)}
                    </Select>
                </Field>
                <Field label={t('members.sort')}>
                    <Select value={sort} onChange={e => { setSort(e.target.value); setPage(1); }}>
                        {['name', 'newest', 'oldest'].map(s => <option key={s} value={s}>{t(`members.sort_${s}`)}</option>)}
                    </Select>
                </Field>
            </div>

            {list?.partial && <div className="mb-4"><Alert tone="info">{t('members.partial', { count: list.read })}</Alert></div>}
            {error && <div className="space-y-3"><Alert tone="danger">{t(`errors.${error}`, { defaultValue: t('errors.unexpected') })}</Alert><Button variant="secondary" onClick={() => setAttempt(n => n + 1)}>{t('retry')}</Button></div>}
            {!list && loading && <div className="flex justify-center py-10"><Spinner /></div>}
            {list && list.total === 0 && <Empty icon={<Users />} title={t('members.none')} />}

            {picking && (
                <div data-picking className="sticky top-0 z-10 mb-4 p-3 rounded-lg bg-ds-raised border border-ds-accent space-y-3">
                    <p className="text-sm text-ds-text">{picked.length === 0 ? t('actions.pickHint', { max: MAX_MEMBERS }) : t('actions.picked', { count: picked.length })}{full && ` ${t('actions.pickFull', { max: MAX_MEMBERS })}`}</p>
                    <div className="flex flex-wrap gap-2">
                        {(['role_add', 'role_remove', 'timeout', 'untimeout', 'kick', 'ban'] as const).map(k => <Button key={k} size="sm" variant={k === 'kick' || k === 'ban' ? 'danger' : 'secondary'} disabled={picked.length === 0} onClick={() => act(k, picked)}>{t(`actions.${k}`)}</Button>)}
                        <Button size="sm" variant="ghost" onClick={stop}>{t('design.cancel')}</Button>
                    </div>
                </div>
            )}

            {list && list.total > 0 && (
                <div aria-busy={loading} className={loading ? 'opacity-60' : undefined}>
                    <p className="text-sm text-ds-soft mb-3">{t('members.found', { count: list.total })}</p>
                    <ul className="grid grid-cols-1 xl:grid-cols-2 gap-2">
                        {list.items.map(m => {
                            const mine = rolesOf(m), on = picked.some(x => x.id === m.id);
                            return (
                                <li key={m.id} className="flex items-center gap-2">
                                    {picking && <span title={m.locked ? t(`actions.why.${m.locked}`) : undefined}><Checkbox label={<span className="sr-only">{m.name}</span>} checked={on} disabled={!!m.locked || (full && !on)} onChange={() => toggle(m)} /></span>}
                                    <button type="button" onClick={() => setSelected(m)} className="min-w-0 w-full flex items-center gap-3 px-3 py-2.5 rounded-lg bg-ds-bg border border-ds-border hover:border-ds-accent text-left transition-colors">
                                        <img src={m.avatar} alt="" loading="lazy" className="w-10 h-10 rounded-full shrink-0 bg-ds-raised" />
                                        <span className="min-w-0 flex-1">
                                            <span className="flex flex-wrap items-center gap-x-2 gap-y-1"><span className="font-semibold text-sm text-ds-text truncate max-w-full">{m.name}</span>{tags(m)}</span>
                                            <span className="block text-xs text-ds-soft truncate">@{m.username} · {t('members.joined', { date: date(m.joinedAt) })}</span>
                                        </span>
                                        {mine[0] && <span className="hidden sm:flex items-center gap-1.5 text-xs text-ds-soft max-w-[10rem]"><RoleDot color={mine[0].color} /><span className="truncate">{mine[0].name}</span>{mine.length > 1 && <span>+{mine.length - 1}</span>}</span>}
                                    </button>
                                </li>
                            );
                        })}
                    </ul>
                    {list.pages > 1 && (
                        <div className="flex items-center justify-center gap-4 mt-5">
                            <Button variant="secondary" size="sm" disabled={list.page <= 1 || loading} onClick={() => setPage(list.page - 1)}>{t('members.prev')}</Button>
                            <span className="text-sm text-ds-soft">{t('members.page', { page: list.page, pages: list.pages })}</span>
                            <Button variant="secondary" size="sm" disabled={list.page >= list.pages || loading} onClick={() => setPage(list.page + 1)}>{t('members.next')}</Button>
                        </div>
                    )}
                </div>
            )}

            {selected && (
                        <Dialog title={selected.name} onClose={() => setSelected(null)}>
                            <div className="space-y-4">
                                <div className="flex items-center gap-4"><img src={selected.avatar} alt="" className="w-16 h-16 rounded-full bg-ds-raised" /><div className="min-w-0"><p className="font-semibold text-ds-text break-all">@{selected.username}</p><div className="flex flex-wrap gap-1.5 mt-1">{tags(selected)}</div></div></div>
                                <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-2 text-sm">
                                    <dt>{t('members.nick')}</dt><dd className="text-ds-text break-words">{selected.nick ?? t('members.noNick')}</dd>
                                    <dt>{t('members.joinedLabel')}</dt><dd className="text-ds-text">{date(selected.joinedAt, true)}</dd>
                                    {selected.timeoutUntil && <><dt>{t('members.mutedUntil')}</dt><dd className="text-ds-text">{date(selected.timeoutUntil, true)}</dd></>}
                                    <dt>ID</dt><dd className="text-ds-text font-mono break-all">{selected.id}</dd>
                                </dl>
                                <div>
                                    <p className="text-sm font-semibold text-ds-text mb-2">{t('members.roles')}</p>
                                    {rolesOf(selected).length === 0 ? <p className="text-sm">{t('members.noRoles')}</p>
                                        : <ul className="flex flex-wrap gap-x-4 gap-y-2">{rolesOf(selected).map(r => <li key={r.id} className="flex items-center gap-1.5 text-sm text-ds-text"><RoleDot color={r.color} />{r.name}</li>)}</ul>}
                                </div>
                                {canEdit && <div data-member-actions>
                                    <p className="text-sm font-semibold text-ds-text mb-2">{t('actions.title')}</p>
                                    {selected.locked ? <p className="text-sm text-ds-soft">{t(`actions.why.${selected.locked}`, { defaultValue: t('actions.why.rejected') })}</p>
                                        : <div className="flex flex-wrap gap-2">{(['role_add', 'role_remove', 'nick', selected.timeoutUntil ? 'untimeout' : 'timeout', 'kick', 'ban'] as const).map(k => <Button key={k} size="sm" variant={k === 'kick' || k === 'ban' ? 'danger' : 'secondary'} onClick={() => act(k, [selected])}>{t(`actions.${k}`)}</Button>)}</div>}
                                </div>}
                            </div>
                        </Dialog>
            )}
            {action && <ActionDialog data={data} action={action.kind} members={action.members} onDone={changed} onClose={() => setAction(null)} />}
            {bans && !action && <BansDialog guildId={data.guild.id} canEdit={canEdit} onUnban={b => setAction({ kind: 'unban', members: [{ id: b.id, name: b.name, roles: [] }] })} onClose={() => setBans(false)} />}
            {log && <LogDialog data={data} onClose={() => setLog(false)} />}
            {history && <MemberHistoryDialog guildId={data.guild.id} onDone={changed} onClose={() => setHistory(false)} />}
        </ConfigCard>
    );
}
