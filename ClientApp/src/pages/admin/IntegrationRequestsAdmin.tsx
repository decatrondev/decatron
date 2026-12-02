import { useCallback, useEffect, useState } from 'react';
import { Loader2 } from 'lucide-react';
import api from '../../services/api';

// Admin: moderar los pedidos de /integraciones (estado, respuesta pública, ocultar y fusionar duplicados).

type Status = 'received' | 'planned' | 'done' | 'declined';
interface Item {
    id: number; title: string; body: string; platform: string; catalogId: string | null; status: Status; adminNote: string;
    hidden: boolean; mergedInto: number | null; createdAt: string; userId: number; authorName: string; votes: number;
}
const LABEL: Record<Status, string> = { received: 'Recibido', planned: 'Planificado', done: 'Hecho', declined: 'Descartado' };

function Row({ it, onChange }: { it: Item; onChange: () => void }) {
    const [note, setNote] = useState(it.adminNote);
    const [mergeInto, setMergeInto] = useState('');
    const [busy, setBusy] = useState(false);
    const [err, setErr] = useState<string | null>(null);

    const run = async (fn: () => Promise<unknown>) => {
        setBusy(true); setErr(null);
        try { await fn(); onChange(); } catch { setErr('No se pudo guardar.'); } finally { setBusy(false); }
    };
    const patch = (body: object) => run(() => api.patch(`/admin/integration-requests/${it.id}`, body));
    const field = 'rounded-md border border-ds-border bg-ds-input px-2 py-1 text-sm';

    return (
        <li className={`p-4 text-sm ${it.hidden ? 'opacity-60' : ''}`}>
            <div className="flex flex-wrap items-baseline gap-x-3 gap-y-1">
                <span className="font-semibold">#{it.id} {it.title}</span>
                <span className="text-xs text-ds-soft">{it.votes} apoyos · {it.platform} · {it.authorName} · {new Date(it.createdAt).toLocaleDateString()}</span>
                {it.hidden && <span className="text-xs text-amber-500">{it.mergedInto ? `fusionado en #${it.mergedInto}` : 'oculto'}</span>}
            </div>
            {it.catalogId && <p className="text-xs text-ds-soft mt-0.5">Sobre: <code>{it.catalogId}</code></p>}
            {it.body && <p className="mt-1 whitespace-pre-line break-words text-ds-soft">{it.body}</p>}
            <div className="mt-3 flex flex-wrap items-center gap-2">
                <select value={it.status} disabled={busy} onChange={e => patch({ status: e.target.value })} className={field}>
                    {(Object.keys(LABEL) as Status[]).map(s => <option key={s} value={s}>{LABEL[s]}</option>)}
                </select>
                <button type="button" disabled={busy} onClick={() => patch({ hidden: !it.hidden })} className={`${field} hover:border-ds-accent`}>{it.hidden ? 'Mostrar' : 'Ocultar'}</button>
                {!it.mergedInto && (
                    <span className="inline-flex items-center gap-1">
                        <input value={mergeInto} onChange={e => setMergeInto(e.target.value.replace(/\D/g, ''))} placeholder="# destino" className={`${field} w-24`} />
                        <button type="button" disabled={busy || !mergeInto} onClick={() => run(() => api.post(`/admin/integration-requests/${it.id}/merge`, { intoId: Number(mergeInto) }))}
                            className={`${field} hover:border-ds-accent disabled:opacity-50`}>Fusionar</button>
                    </span>
                )}
                {busy && <Loader2 className="w-4 h-4 animate-spin" />}
            </div>
            <div className="mt-2 flex flex-wrap gap-2">
                <textarea value={note} onChange={e => setNote(e.target.value)} maxLength={500} rows={2} placeholder="Respuesta pública (opcional, máx. 500)" className={`${field} flex-1 min-w-[16rem]`} />
                <button type="button" disabled={busy || note === it.adminNote} onClick={() => patch({ adminNote: note })} className={`${field} self-start hover:border-ds-accent disabled:opacity-50`}>Guardar respuesta</button>
            </div>
            {err && <p className="mt-1 text-xs text-ds-danger">{err}</p>}
        </li>
    );
}

export default function IntegrationRequestsAdmin() {
    const [items, setItems] = useState<Item[] | null>(null);
    const [error, setError] = useState(false);
    const [filter, setFilter] = useState<'open' | 'all'>('open');

    const load = useCallback(() => {
        api.get('/admin/integration-requests').then(r => { setItems(r.data.items); setError(false); }).catch(() => setError(true));
    }, []);
    useEffect(load, [load]);

    if (error) return <p className="text-ds-danger text-sm">No se pudieron cargar los pedidos.</p>;
    if (!items) return <Loader2 className="w-5 h-5 animate-spin" />;
    const shown = items.filter(i => filter === 'all' || (!i.hidden && (i.status === 'received' || i.status === 'planned')));

    return (
        <div>
            <div className="flex flex-wrap items-center gap-3 text-sm">
                <span>{items.length} pedidos</span>
                <select value={filter} onChange={e => setFilter(e.target.value as 'open' | 'all')} className="rounded-md border border-ds-border bg-ds-input px-2 py-1">
                    <option value="open">Abiertos (recibido y planificado)</option>
                    <option value="all">Todos, incluidos ocultos y cerrados</option>
                </select>
            </div>
            <ul className="mt-4 divide-y divide-ds-border rounded-xl border border-ds-border">
                {shown.length === 0 && <li className="p-4 text-sm text-ds-soft">Sin pedidos.</li>}
                {shown.map(i => <Row key={i.id} it={i} onChange={load} />)}
            </ul>
        </div>
    );
}
