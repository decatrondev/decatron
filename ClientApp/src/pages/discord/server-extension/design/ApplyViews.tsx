import { useCallback, useEffect, useState } from 'react';
import { Check, Clock, ListChecks, Minus, X } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Alert, Badge, Button, Checkbox, Field, Input, Segmented, Spinner } from '../../../../components/ds';
import { ConfigCard } from '../../../../components/dashboard/config';
import api from '../../../../services/api';
import Dialog from '../Dialog';
import { RoleDot } from '../RolesTab';
import { errorCode } from '../types';
import { LOOSE, type Design } from './model';

// Pasar el borrador a Discord: revisar, seguir el progreso e historial (parte 3).
export interface Step { kind: 'role' | 'category' | 'channel'; op: 'create' | 'update' | 'order' | 'delete'; key: string; name: string; fields: string[]; place?: string | null; status: string; error?: string | null }
interface Conflict { kind: string; key: string; name: string; field: string; mine?: string | null; theirs?: string | null }
interface Review { outdated: boolean; revision: number; steps: Step[]; warnings: { code: string; name?: string | null; count?: number | null }[]; confirm?: string | null; blocked: string[]; conflicts: Conflict[]; gone: { kind: string; name: string }[] }
interface Apply { id: number; userName: string; status: string; createdAt: string; finishedAt?: string | null; steps: Step[]; left: Step[]; before?: Design | null }

const useMessages = () => {
    const { t, i18n } = useTranslation('discordmanage');
    return {
        t,
        error: (code: string) => t(`design.errors.${code}`, { defaultValue: t(`errors.${code}`, { defaultValue: t('design.errors.unexpected') }) }),
        date: (d: string) => new Date(d).toLocaleString(i18n.language, { dateStyle: 'medium', timeStyle: 'short' }),
    };
};

const ICONS: Record<string, [typeof Check, string]> = { ok: [Check, 'text-ds-ok'], failed: [X, 'text-ds-danger'], skipped: [Minus, 'text-ds-warn'], pending: [Clock, 'text-ds-faint'] };

function StepList({ steps, progress }: { steps: Step[]; progress?: boolean }) {
    const { t } = useTranslation('discordmanage');
    const place = (p: string) => p || t('channels.loose');
    const text = (s: Step) => {
        if (s.op === 'order') return t(`design.reordered.${s.kind}`);
        if (s.op === 'delete') return '';
        if (s.op === 'create') return s.place != null ? t('design.createdIn', { place: place(s.place) }) : '';
        return s.fields.map(f => f === 'parent' ? t('design.moved', { place: place(s.place ?? '') }) : t(`design.field.${f}`)).join(', ');
    };
    return (
        <ul className="space-y-1.5">
            {steps.map((s, i) => {
                const [Icon, tone] = ICONS[s.status] ?? ICONS.pending;
                return (
                    <li key={i} data-step={s.status} className="flex flex-wrap items-center gap-x-2 gap-y-1 px-3 py-2 rounded-lg bg-ds-bg border border-ds-border text-sm">
                        {progress && (s.status === 'running' ? <span className="w-4 h-4 rounded-full border-2 border-ds-accent border-t-transparent animate-spin" role="img" aria-label={t('apply.step.running')} />
                            : <Icon className={`w-4 h-4 ${tone}`} aria-label={t(`apply.step.${s.status}`)} />)}
                        <Badge tone={s.op === 'delete' ? 'danger' : s.op === 'create' ? 'ok' : s.op === 'order' || s.fields.includes('parent') ? 'accent' : 'warn'}>{t(`design.op.${s.op === 'order' || s.fields.includes('parent') ? 'move' : s.op}`)}</Badge>
                        <span className="text-ds-soft">{t(`apply.kind.${s.kind}`)}</span>
                        {s.name && <span className="font-semibold text-ds-text break-all">{s.name}</span>}
                        <span className="text-ds-soft">{text(s)}</span>
                        {s.error && <span className="basis-full text-ds-danger">{t(`apply.why.${s.error}`, { defaultValue: t('apply.why.rejected') })}</span>}
                    </li>
                );
            })}
        </ul>
    );
}

/** Igual que en el servidor: no importan mayúsculas ni espacios de más. */
const plain = (s: string) => s.normalize().trim().split(/\s+/).join(' ').toLowerCase();

/** Lo que se va a hacer, antes de hacerlo. Si Discord cambió mientras se diseñaba, primero se traen esos cambios. */
export function ReviewDialog({ guildId, settle, onApplied, onRebased, onClose }: { guildId: string; settle: () => Promise<number | null>; onApplied: (id: number) => void; onRebased: () => Promise<unknown>; onClose: () => void }) {
    const { t, error: message } = useMessages();
    const url = `/discord/server/${guildId}`;
    const [data, setData] = useState<Review | null>(null);
    const [error, setError] = useState('');
    const [busy, setBusy] = useState(false);
    const [sure, setSure] = useState(false);
    const [typed, setTyped] = useState('');
    const [theirs, setTheirs] = useState<string[]>([]);
    const [merged, setMerged] = useState(false);

    const load = useCallback(async () => {
        setError(''); setData(null); setSure(false); setTyped(''); setTheirs([]);
        const revision = await settle();
        if (revision == null) { setError('not_saved'); return; }
        try { setData((await api.post(`${url}/draft/review`, { revision })).data); } catch (e) { setError(errorCode(e)); }
    }, [settle, url]);
    useEffect(() => { load(); }, [load]);

    const run = async (work: (revision: number) => Promise<void>) => {
        setBusy(true); setError('');
        try { const r = await settle(); if (r == null) setError('not_saved'); else await work(r); } catch (e) { setError(errorCode(e)); }
        setBusy(false);
    };
    const rebase = () => run(async revision => { await api.post(`${url}/draft/rebase`, { revision, discord: theirs }); await onRebased(); await load(); setMerged(true); });
    const apply = () => run(async revision => { onApplied((await api.post(`${url}/apply`, { revision, confirm: typed })).data.id); });

    const warned = !!data && !data.outdated && data.warnings.length > 0;
    const ready = !!data && !data.outdated && data.steps.length > 0 && data.blocked.length === 0 && (data.confirm != null ? plain(typed) === plain(data.confirm) : !warned || sure); // escribir el nombre ya es confirmar
    const deletes = data?.steps?.filter(s => s.op === 'delete') ?? [], others = data?.steps?.filter(s => s.op !== 'delete') ?? [];
    return (
        <Dialog wide title={t(data?.outdated ? 'apply.changedTitle' : 'apply.reviewTitle')} onClose={() => { if (!busy) onClose(); }} actions={<>
            <Button variant="secondary" disabled={busy} onClick={onClose}>{t('design.cancel')}</Button>
            {error && <Button variant="secondary" disabled={busy} onClick={load}>{t('retry')}</Button>}
            {data?.outdated ? <Button loading={busy} disabled={busy} onClick={rebase}>{t('apply.merge')}</Button> : <Button loading={busy} disabled={busy || !ready} onClick={apply}>{t('apply.now')}</Button>}
        </>}>
            <div className="space-y-4">
                {error && <Alert tone="danger">{message(error)}</Alert>}
                {!data && !error && <div className="flex justify-center py-10"><Spinner /></div>}
                {data?.outdated && <>
                    <p className="text-ds-soft">{t(data.conflicts.length ? 'apply.changedConflicts' : 'apply.changed')}</p>
                    {data.conflicts.map(c => {
                        const id = `${c.key}:${c.field}`;
                        return (
                            <div key={id} data-conflict={id} className="p-3 rounded-lg bg-ds-bg border border-ds-border space-y-2">
                                <p className="font-semibold text-ds-text">{c.name} · {t(`design.field.${c.field}`)}</p>
                                {(c.mine != null || c.theirs != null) && <p className="text-sm text-ds-soft break-words">{t('apply.mineValue', { value: c.mine ?? '—' })}<br />{t('apply.theirsValue', { value: c.theirs ?? '—' })}</p>}
                                <Segmented value={theirs.includes(id) ? 'discord' : 'mine'} onChange={v => setTheirs(v === 'discord' ? [...theirs, id] : theirs.filter(x => x !== id))}
                                    items={[{ id: 'mine', label: t('apply.keepMine') }, { id: 'discord', label: t('apply.keepDiscord') }]} />
                            </div>
                        );
                    })}
                    {data.gone.length > 0 && <Alert tone="warn" title={t('apply.goneTitle')}>{data.gone.map(g => g.name).join(', ')}</Alert>}
                </>}
                {data && !data.outdated && <>
                    {merged && <Alert tone="ok">{t('apply.merged')}</Alert>}
                    {data.steps.length === 0 ? <p>{t('apply.nothing')}</p> : <>
                        <p className="text-ds-soft">{t('apply.intro', { count: data.steps.length })}{deletes.length === 0 && ` ${t('apply.noDeletes')}`}</p>
                        {data.blocked.length > 0 && <Alert tone="danger" title={t('apply.blocked')}>{data.blocked.map(p => t(`permissions.${p}`)).join(', ')}</Alert>}
                        {warned && <Alert tone="warn" title={t('apply.warnTitle')}><ul className="list-disc pl-5 space-y-1">{data.warnings.map((w, i) => <li key={i}>{t(`apply.warn.${w.code}`, { name: w.name, count: w.count ?? undefined })}</li>)}</ul></Alert>}
                        <StepList steps={others} />
                        {deletes.length > 0 && <div data-deletes className="space-y-3">
                            <Alert tone="danger" title={t('apply.deleteTitle', { count: deletes.length })}><ul className="list-disc pl-5 space-y-1">
                                {deletes.some(s => s.kind === 'channel') && <li>{t('apply.deleteChannels')}</li>}
                                {deletes.some(s => s.kind === 'category') && <li>{t('apply.deleteCategories')}</li>}
                                {deletes.some(s => s.kind === 'role') && <li>{t('apply.deleteRoles')}</li>}
                                {others.length > 0 && <li>{t('apply.deleteLast')}</li>}
                            </ul></Alert>
                            <StepList steps={deletes} />
                            {data.blocked.length === 0 && data.confirm != null && <Field label={t('apply.typeName', { name: data.confirm })}><Input value={typed} autoComplete="off" onChange={e => setTyped(e.target.value)} /></Field>}
                        </div>}
                        {warned && data.confirm == null && data.blocked.length === 0 && <Checkbox label={t('apply.sure')} checked={sure} onChange={e => setSure(e.target.checked)} />}
                    </>}
                </>}
            </div>
        </Dialog>
    );
}

/** Se puede cerrar la página: los pasos siguen en el servidor. */
export function ApplyProgress({ guildId, id, onContinue }: { guildId: string; id: number; onContinue: () => void }) {
    const { t } = useMessages();
    const [data, setData] = useState<Apply | null>(null);
    const [offline, setOffline] = useState(false);
    useEffect(() => {
        let timer = 0, alive = true;
        const tick = async () => {
            let running = true;
            try { const r = await api.get(`/discord/server/${guildId}/apply/${id}`); if (!alive) return; setData(r.data); setOffline(false); running = r.data.status === 'running'; }
            catch { if (alive) setOffline(true); }
            if (alive && running) timer = window.setTimeout(tick, 1500);
        };
        tick();
        return () => { alive = false; window.clearTimeout(timer); };
    }, [guildId, id]);

    if (!data) return <div className="flex justify-center py-16"><Spinner /></div>;
    const total = data.steps.length, finished = data.steps.filter(s => s.status !== 'pending' && s.status !== 'running').length;
    const running = data.status === 'running';
    return (
        <div className="space-y-5">
            {offline && <Alert tone="warn">{t('apply.offline')}</Alert>}
            {!running && <Result data={data} />}
            <ConfigCard icon={<ListChecks />} title={t(running ? 'apply.running' : 'apply.steps')}>
                <div className="space-y-4">
                    {running && <>
                        <p className="text-sm text-ds-soft">{t('apply.runningHint', { name: data.userName })}</p>
                        <div role="progressbar" aria-valuemin={0} aria-valuemax={total} aria-valuenow={finished} aria-label={t('apply.running')} className="h-2 rounded-full bg-ds-raised overflow-hidden"><div className="h-full bg-ds-accent transition-all" style={{ width: `${total ? finished / total * 100 : 0}%` }} /></div>
                        <p className="text-sm text-ds-text">{t('apply.count', { done: finished, total })}</p>
                    </>}
                    {!running && <Button onClick={onContinue}>{t(data.status === 'done' ? 'apply.continueDone' : 'apply.continue')}</Button>}
                    <StepList steps={data.steps} progress />
                </div>
            </ConfigCard>
        </div>
    );
}

function Result({ data }: { data: Apply }) {
    const { t } = useTranslation('discordmanage');
    const failed = data.steps.some(s => s.status === 'failed' || s.status === 'skipped');
    return <>
        <Alert tone={data.status === 'done' ? 'ok' : 'warn'} title={t(`apply.result.${data.status}`)}>{t(`apply.resultText.${data.status}`)}</Alert>
        {data.status === 'partial' && !failed && data.left.length > 0 && <div className="space-y-2"><p className="text-sm text-ds-soft">{t('apply.left')}</p><StepList steps={data.left} /></div>}
    </>;
}

export function HistoryDialog({ guildId, onClose }: { guildId: string; onClose: () => void }) {
    const { t, error: message, date } = useMessages();
    const url = `/discord/server/${guildId}/apply`;
    const [items, setItems] = useState<{ id: number; userName: string; status: string; createdAt: string; total: number; done: number }[] | null>(null);
    const [one, setOne] = useState<Apply | null>(null);
    const [view, setView] = useState('steps');
    const [error, setError] = useState('');
    useEffect(() => { api.get(url).then(r => setItems(r.data.items), e => setError(errorCode(e))); }, [url]);
    const open = async (id: number) => { setError(''); setView('steps'); try { setOne((await api.get(`${url}/${id}?before=true`)).data); } catch (e) { setError(errorCode(e)); } };
    const tone = (s: string) => s === 'done' ? 'ok' : s === 'running' ? 'accent' : 'warn';
    return (
        <Dialog wide title={one ? date(one.createdAt) : t('apply.history')} onClose={onClose} actions={one ? <Button variant="secondary" onClick={() => setOne(null)}>{t('apply.back')}</Button> : undefined}>
            <div className="space-y-4">
                {error && <Alert tone="danger">{message(error)}</Alert>}
                {!items && !error && <div className="flex justify-center py-10"><Spinner /></div>}
                {!one && items?.length === 0 && <p>{t('apply.noHistory')}</p>}
                {!one && !!items?.length && <ul className="space-y-1.5">{items.map(a => (
                    <li key={a.id}><button type="button" onClick={() => open(a.id)} className="w-full flex flex-wrap items-center gap-x-3 gap-y-1 px-3 py-2.5 rounded-lg bg-ds-bg border border-ds-border hover:border-ds-accent text-left text-sm">
                        <span className="font-semibold text-ds-text">{date(a.createdAt)}</span><span className="text-ds-soft">{a.userName}</span>
                        <span className="ml-auto flex items-center gap-2 text-ds-soft">{t('apply.count', { done: a.done, total: a.total })}<Badge tone={tone(a.status)}>{t(`apply.status.${a.status}`)}</Badge></span>
                    </button></li>))}</ul>}
                {one && <>
                    <p className="flex flex-wrap items-center gap-2 text-ds-soft">{t('apply.by', { name: one.userName })}<Badge tone={tone(one.status)}>{t(`apply.status.${one.status}`)}</Badge></p>
                    <Segmented value={view} onChange={setView} items={[{ id: 'steps', label: t('apply.steps') }, { id: 'before', label: t('apply.before') }]} />
                    {view === 'steps' ? <StepList steps={one.steps} progress /> : one.before && <Before design={one.before} />}
                </>}
            </div>
        </Dialog>
    );
}

/** La copia de cómo estaba el servidor, solo para consultarla. */
function Before({ design }: { design: Design }) {
    const { t } = useTranslation('discordmanage');
    return (
        <div className="space-y-4">
            <p className="text-sm text-ds-soft">{t('apply.beforeHint')}</p>
            <div className="grid grid-cols-1 sm:grid-cols-2 gap-4 items-start text-sm">
                <div><h4 className="font-semibold text-ds-text mb-2">{t('design.kind.channel')}</h4>{design.categories.filter(c => c.key !== LOOSE || c.channels.length > 0).map(c => (
                    <div key={c.key} className="mb-3"><p className="font-semibold text-ds-text">{c.key === LOOSE ? t('channels.loose') : c.name}</p><ul className="pl-3 text-ds-soft">{c.channels.map(x => <li key={x.key} className="break-all">{x.name}</li>)}</ul></div>))}</div>
                <div><h4 className="font-semibold text-ds-text mb-2">{t('design.kind.role')}</h4><ul className="space-y-1 text-ds-soft">{design.roles.map(r => <li key={r.key} className="flex items-center gap-2"><RoleDot color={r.color} /><span className="break-all">{r.name}</span></li>)}</ul></div>
            </div>
        </div>
    );
}
