import { useCallback, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router-dom';
import { Check, Loader2, Plus, Trash2 } from 'lucide-react';
import api from '../../services/api';
import { loginUrlFor } from '../../utils/loginReturn';
import catalog from '../../data/integrations/catalog.json';

// Pestaña «Pedidos» de /integraciones: lista pública de pedidos de integración con apoyo (votos). Ver no exige sesión;
// pedir y apoyar sí (Twitch o Kick). Los límites reales (3 pedidos/día, sin enlaces, etc.) los aplica el backend
// (IntegrationRequestsController); aquí solo se traducen sus códigos de error.

type Status = 'received' | 'planned' | 'done' | 'declined';
interface Person { name: string; avatar: string }
interface Req {
    id: number; title: string; body: string; platform: 'twitch' | 'kick' | 'other'; catalogId: string | null;
    status: Status; adminNote: string; createdAt: string; votes: number;
    author: Person; supporters: Person[]; hasVoted: boolean; mine: boolean;
}
interface Entry { id: string; platform: string }
interface Texts { name: string }

const ENTRIES = catalog.entries as Entry[];

const STATUS_STYLE: Record<Status, string> = {
    received: 'text-[#9ca3af] border-pub-border',
    planned: 'text-amber-400 border-amber-400/40',
    done: 'text-emerald-400 border-emerald-400/40',
    declined: 'text-red-400 border-red-400/40',
};

const loggedIn = () => { try { return !!localStorage.getItem('token'); } catch { return false; } };

function Avatar({ p, size = 20 }: { p: Person; size?: number }) {
    return p.avatar
        ? <img src={p.avatar} alt="" title={p.name} width={size} height={size} loading="lazy" className="rounded-full bg-pub-raised object-cover" style={{ width: size, height: size }} />
        : <span title={p.name} style={{ width: size, height: size }} className="inline-flex items-center justify-center rounded-full bg-pub-raised text-[10px] text-[#9ca3af]">{p.name.slice(0, 1).toUpperCase()}</span>;
}

export default function RequestsTab({ prefillCatalogId }: { prefillCatalogId?: string }) {
    const { t } = useTranslation(['integrations']);
    const texts = t('entries', { returnObjects: true, ns: 'integrations' }) as unknown as Record<string, Texts>;

    const [items, setItems] = useState<Req[]>([]);
    const [total, setTotal] = useState(0);
    const [page, setPage] = useState(1);
    const [sort, setSort] = useState<'votes' | 'new'>('votes');
    const [status, setStatus] = useState<'all' | Status>('all');
    const [state, setState] = useState<'loading' | 'ok' | 'error'>('loading');
    const [busy, setBusy] = useState<number | null>(null);
    const [flash, setFlash] = useState<string | null>(null);
    const [open, setOpen] = useState(!!prefillCatalogId);
    const [dailyLimit, setDailyLimit] = useState(3);

    const load = useCallback(async (p: number, replace: boolean) => {
        setState(s => (replace && p === 1 && s !== 'ok' ? 'loading' : s));
        try {
            const r = await api.get('/integrations/requests', { params: { sort, page: p, ...(status !== 'all' ? { status } : {}) } });
            setItems(prev => (p === 1 ? r.data.items : [...prev, ...r.data.items]));
            setTotal(r.data.total); setPage(p); setState('ok');
            if (r.data.limits?.requestsPerDay) setDailyLimit(r.data.limits.requestsPerDay);
        } catch { setState('error'); }
    }, [sort, status]);

    useEffect(() => { load(1, true); }, [load]);

    const errText = (e: unknown) => {
        const code = (e as { response?: { data?: { code?: string } } })?.response?.data?.code;
        const known = ['title_short', 'title_long', 'body_long', 'platform_invalid', 'catalog_invalid', 'links_not_allowed', 'daily_limit', 'duplicate_title', 'closed', 'has_support', 'author_vote'];
        return t(`integrations:req.errors.${code && known.includes(code) ? code : 'generic'}`);
    };
    const needLogin = (e: unknown) => (e as { response?: { status?: number } })?.response?.status === 401;
    const goLogin = () => { window.location.href = loginUrlFor(window.location.pathname + window.location.search); };

    const act = async (r: Req, fn: () => Promise<unknown>) => {
        if (!loggedIn()) { goLogin(); return; }
        setBusy(r.id); setFlash(null);
        try { await fn(); await load(1, false); }
        catch (e) { if (needLogin(e)) goLogin(); else setFlash(errText(e)); }
        finally { setBusy(null); }
    };

    return (
        <div>
            <div className="flex flex-wrap items-start justify-between gap-4">
                <div className="max-w-3xl">
                    <h2 className="text-xl font-bold text-white">{t('integrations:req.title')}</h2>
                    <p className="mt-2 text-sm text-[#9ca3af]">{t('integrations:req.intro')}</p>
                </div>
                {!open && (
                    <button type="button" onClick={() => (loggedIn() ? setOpen(true) : goLogin())}
                        className="inline-flex items-center gap-2 rounded-lg bg-pub-accent hover:bg-pub-accent-hover px-4 py-2 text-sm font-semibold text-white">
                        <Plus className="w-4 h-4" />{loggedIn() ? t('integrations:req.new') : t('integrations:req.loginToAct')}
                    </button>
                )}
            </div>

            {flash && <p role="alert" className="mt-4 rounded-lg border border-red-400/40 px-4 py-2 text-sm text-red-400">{flash}</p>}

            {open && <NewRequest prefill={prefillCatalogId} texts={texts} dailyLimit={dailyLimit}
                onCancel={() => setOpen(false)}
                onDone={async () => { setOpen(false); setFlash(null); setSort('new'); setStatus('all'); await load(1, false); }}
                errText={errText} needLogin={needLogin} goLogin={goLogin} />}

            <div className="mt-8 flex flex-wrap items-center gap-3">
                <div role="group" className="inline-flex rounded-lg border border-pub-border bg-pub-surface p-0.5 text-white">
                    {(['votes', 'new'] as const).map(k => (
                        <button key={k} type="button" aria-pressed={sort === k} onClick={() => setSort(k)}
                            className={`px-3 py-1.5 text-sm rounded-md ${sort === k ? 'bg-pub-accent text-white' : 'text-[#9ca3af] hover:text-white'}`}>{t(`integrations:req.sort.${k}`)}</button>
                    ))}
                </div>
                <div role="group" className="inline-flex flex-wrap rounded-lg border border-pub-border bg-pub-surface p-0.5 text-white">
                    {(['all', 'received', 'planned', 'done', 'declined'] as const).map(k => (
                        <button key={k} type="button" aria-pressed={status === k} onClick={() => setStatus(k)}
                            className={`px-3 py-1.5 text-sm rounded-md ${status === k ? 'bg-pub-accent text-white' : 'text-[#9ca3af] hover:text-white'}`}>{t(`integrations:req.status.${k}`)}</button>
                    ))}
                </div>
            </div>

            <div className="mt-6">
                {state === 'loading' && <p className="text-sm text-[#9ca3af] flex items-center gap-2"><Loader2 className="w-4 h-4 animate-spin" />{t('integrations:req.loading')}</p>}
                {state === 'error' && <p className="text-sm text-red-400">{t('integrations:req.loadError')}</p>}
                {state === 'ok' && items.length === 0 && (
                    <div className="rounded-xl border border-pub-border bg-pub-surface p-6 text-sm text-[#9ca3af]">{t('integrations:req.empty')}</div>
                )}
                {state === 'ok' && items.length > 0 && (
                    <ul className="space-y-3">
                        {items.map(r => (
                            <li key={r.id} className="rounded-xl border border-pub-border bg-pub-surface p-4 sm:p-5 grid grid-cols-[auto_1fr] gap-4">
                                <div className="flex flex-col items-center gap-1">
                                    <button type="button" disabled={busy === r.id || r.mine || r.status === 'done' || r.status === 'declined'}
                                        aria-pressed={r.hasVoted} aria-label={t(r.hasVoted ? 'integrations:req.unvote' : 'integrations:req.vote')}
                                        title={t(r.hasVoted ? 'integrations:req.unvote' : 'integrations:req.vote')}
                                        onClick={() => act(r, () => (r.hasVoted ? api.delete(`/integrations/requests/${r.id}/vote`) : api.post(`/integrations/requests/${r.id}/vote`)))}
                                        className={`w-12 rounded-lg border px-2 py-2 text-center transition-colors disabled:opacity-60 ${r.hasVoted ? 'border-pub-accent bg-pub-accent/15 text-pub-accent-hi' : 'border-pub-border text-white hover:border-pub-accent'}`}>
                                        {busy === r.id ? <Loader2 className="w-4 h-4 mx-auto animate-spin" /> : r.hasVoted || r.mine ? <Check className="w-4 h-4 mx-auto" /> : <Plus className="w-4 h-4 mx-auto" />}
                                        <span className="block text-sm font-bold">{r.votes}</span>
                                    </button>
                                </div>
                                <div className="min-w-0">
                                    <div className="flex flex-wrap items-center gap-x-3 gap-y-1">
                                        <h3 className="font-semibold text-white break-words">{r.title}</h3>
                                        <span className={`text-xs rounded-full border px-2 py-0.5 ${STATUS_STYLE[r.status]}`}>{t(`integrations:req.status.${r.status}`)}</span>
                                        <span className="text-xs uppercase tracking-wide text-[#9ca3af]">{t(`integrations:ui.platform.${r.platform === 'other' ? 'all' : r.platform}`)}</span>
                                    </div>
                                    {r.catalogId && (
                                        <p className="mt-1 text-xs text-[#9ca3af]">{t('integrations:req.aboutEntry')}: <span className="font-mono text-pub-accent-hi">{texts?.[r.catalogId]?.name ?? r.catalogId}</span></p>
                                    )}
                                    {r.body && <p className="mt-2 text-sm text-[#9ca3af] whitespace-pre-line break-words">{r.body}</p>}
                                    {r.adminNote && (
                                        <p className="mt-3 rounded-lg border-l-2 border-pub-accent bg-pub-raised px-3 py-2 text-sm text-white">
                                            <span className="block text-xs uppercase tracking-wide text-pub-accent-hi mb-0.5">{t('integrations:req.reply')}</span>{r.adminNote}
                                        </p>
                                    )}
                                    <div className="mt-3 flex flex-wrap items-center gap-x-4 gap-y-2 text-xs text-[#9ca3af]">
                                        <span className="inline-flex items-center gap-1.5"><Avatar p={r.author} />{t('integrations:req.by', { name: r.author.name })}</span>
                                        <span className="inline-flex items-center gap-2">
                                            <span className="inline-flex -space-x-1.5">{r.supporters.map((s, i) => <span key={i} className="rounded-full ring-2 ring-[#12151c]"><Avatar p={s} size={20} /></span>)}</span>
                                            {t('integrations:req.votes', { count: r.votes })}
                                        </span>
                                        {r.mine && r.status === 'received' && r.votes <= 1 && (
                                            <button type="button" onClick={() => act(r, () => api.delete(`/integrations/requests/${r.id}`))}
                                                className="inline-flex items-center gap-1 text-red-400 hover:underline"><Trash2 className="w-3 h-3" />{t('integrations:req.delete')}</button>
                                        )}
                                    </div>
                                </div>
                            </li>
                        ))}
                    </ul>
                )}
                {state === 'ok' && items.length < total && (
                    <button type="button" onClick={() => load(page + 1, false)}
                        className="mt-4 rounded-lg border border-pub-border px-4 py-2 text-sm text-white hover:border-pub-accent">{t('integrations:req.more')}</button>
                )}
            </div>
            {!loggedIn() && state === 'ok' && (
                <p className="mt-6 text-xs text-[#9ca3af]"><Link to={loginUrlFor('/integraciones?tab=pedidos')} className="text-pub-accent-hi hover:underline">{t('integrations:req.login')}</Link> · {t('integrations:req.loginToAct')}</p>
            )}
        </div>
    );
}

function NewRequest({ prefill, texts, dailyLimit, onCancel, onDone, errText, needLogin, goLogin }: {
    prefill?: string; texts: Record<string, Texts>; dailyLimit: number; onCancel: () => void; onDone: () => Promise<void>;
    errText: (e: unknown) => string; needLogin: (e: unknown) => boolean; goLogin: () => void;
}) {
    const { t } = useTranslation(['integrations']);
    const pre = prefill ? ENTRIES.find(e => e.id === prefill) : undefined;
    const [platform, setPlatform] = useState<string>(pre?.platform ?? 'twitch');
    const [catalogId, setCatalogId] = useState(pre?.id ?? '');
    const [title, setTitle] = useState('');
    const [body, setBody] = useState('');
    const [sending, setSending] = useState(false);
    const [error, setError] = useState<string | null>(null);

    const options = ENTRIES.filter(e => platform === 'other' || e.platform === platform);
    const field = 'w-full rounded-lg bg-pub-surface text-white border border-pub-border px-3 py-2 text-sm placeholder:text-[#9ca3af] focus:outline-none focus:border-pub-accent';

    const submit = async (ev: React.FormEvent) => {
        ev.preventDefault();
        setSending(true); setError(null);
        try {
            await api.post('/integrations/requests', { title, body, platform, catalogId: catalogId || null });
            await onDone();
        } catch (e) { if (needLogin(e)) goLogin(); else setError(errText(e)); }
        finally { setSending(false); }
    };

    return (
        <form onSubmit={submit} className="mt-6 rounded-xl border border-pub-border bg-pub-raised p-4 sm:p-6 space-y-4">
            <div className="grid gap-4 sm:grid-cols-2">
                <label className="block text-sm text-white">{t('integrations:req.form.platform')}
                    <select value={platform} onChange={e => { setPlatform(e.target.value); setCatalogId(''); }} className={`${field} mt-1`}>
                        <option value="twitch">{t('integrations:ui.platform.twitch')}</option>
                        <option value="kick">{t('integrations:ui.platform.kick')}</option>
                        <option value="other">{t('integrations:req.form.platformOther')}</option>
                    </select>
                </label>
                <label className="block text-sm text-white">{t('integrations:req.form.about')}
                    <select value={catalogId} onChange={e => setCatalogId(e.target.value)} className={`${field} mt-1`}>
                        <option value="">{t('integrations:req.form.aboutNone')}</option>
                        {options.map(e => <option key={e.id} value={e.id}>{texts?.[e.id]?.name ?? e.id}</option>)}
                    </select>
                </label>
            </div>
            <label className="block text-sm text-white">{t('integrations:req.form.title')}
                <input value={title} onChange={e => setTitle(e.target.value)} maxLength={120} required className={`${field} mt-1`} />
                <span className="text-xs text-[#9ca3af]">{t('integrations:req.form.titleHint')}</span>
            </label>
            <label className="block text-sm text-white">{t('integrations:req.form.body')}
                <textarea value={body} onChange={e => setBody(e.target.value)} maxLength={1000} rows={4} className={`${field} mt-1`} />
                <span className="text-xs text-[#9ca3af]">{t('integrations:req.form.bodyHint')} · {t('integrations:req.form.limit', { n: dailyLimit })}</span>
            </label>
            {error && <p role="alert" className="text-sm text-red-400">{error}</p>}
            <div className="flex flex-wrap gap-3">
                <button type="submit" disabled={sending}
                    className="inline-flex items-center gap-2 rounded-lg bg-pub-accent hover:bg-pub-accent-hover px-4 py-2 text-sm font-semibold text-white disabled:opacity-60">
                    {sending && <Loader2 className="w-4 h-4 animate-spin" />}{t(sending ? 'integrations:req.sending' : 'integrations:req.send')}
                </button>
                <button type="button" onClick={onCancel} className="rounded-lg border border-pub-border px-4 py-2 text-sm text-white hover:border-pub-accent">{t('integrations:req.cancel')}</button>
            </div>
        </form>
    );
}
