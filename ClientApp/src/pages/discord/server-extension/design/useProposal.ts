import { useCallback, useRef, useState } from 'react';
import api from '../../../../services/api';
import { errorCode } from '../types';
import type { Design } from './model';
import type { Preview } from './templates';

export interface AiInfo {
    available: boolean; maxRequest: number;
    limits: { categories: number; channels: number; roles: number };
    /** null: la IA va con una llave propia y no gasta créditos. balance null: sin límite. */
    credits: { low: number; high: number; balance: number | null } | null;
}
// El servidor omite los campos null: aquí se completan para que la ventana solo distinga entre un número y null.
export type Proposal = Preview & { charged: number | null };

/** La propuesta de la IA vive fuera de la ventana: si se cierra sin querer, lo ya pagado sigue ahí al volver a abrirla. */
export function useProposal(guildId: string, settle: () => Promise<number | null>) {
    const url = `/discord/server/${guildId}/draft/ai`;
    const [text, setText] = useState('');
    const [info, setInfo] = useState<AiInfo | null>(null);
    const [plan, setPlan] = useState<Proposal | null>(null);
    const [busy, setBusy] = useState(false);
    const [error, setError] = useState<string | null>(null);
    const working = useRef(false);

    const load = useCallback(async () => {
        try { const { data } = await api.get(url); setInfo({ ...data, credits: data.credits ? { ...data.credits, balance: data.credits.balance ?? null } : null }); setError(null); } catch (e) { setError(errorCode(e)); }
    }, [url]);
    const ask = useCallback(async () => {
        if (working.current) return;
        working.current = true; setBusy(true); setError(null);
        try {
            if (await settle() === null) { setError('ai_unsaved'); return; } // la IA parte del borrador guardado
            const { data } = await api.post(url, { text });
            setPlan({ categories: data.categories, roles: data.roles, reused: data.reused, charged: data.charged ?? null });
            setInfo(i => i?.credits ? { ...i, credits: { ...i.credits, balance: data.balance ?? null } } : i);
        } catch (e) { setError(errorCode(e)); }
        finally { working.current = false; setBusy(false); }
    }, [url, text, settle]);
    return { text, setText, info, plan, busy, error, load, ask, clear: useCallback(() => setPlan(null), []) };
}

/** Quita de la propuesta los permisos de roles que ya no están en el borrador: pudo cambiar con la propuesta abierta. */
export function current(d: Design, p: Proposal): Proposal {
    const known = new Set([...d.roles, ...p.roles].map(r => r.key));
    return { ...p, reused: p.reused.filter(r => known.has(r.key)), categories: p.categories.map(c => ({ ...c, overwrites: c.overwrites.filter(o => known.has(o.target)) })) };
}
