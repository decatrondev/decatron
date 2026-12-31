import { useCallback, useEffect, useRef, useState } from 'react';
import api from '../../../../services/api';
import { errorCode } from '../types';
import type { Design } from './model';

export type SaveState = 'saved' | 'pending' | 'saving' | 'error' | 'conflict';
export interface Draft { base: Design; locked: Set<string>; required: Set<string>; outdated: boolean; updatedBy?: string | null; updatedAt?: string | null }

/** Borrador compartido del servidor: se guarda solo, permite deshacer y no pisa lo que guardó otra persona. */
export function useDraft(guildId: string) {
    const url = `/discord/server/${guildId}/draft`;
    const [loading, setLoading] = useState(true);
    const [draft, setDraft] = useState<Draft | null>(null);
    const [design, setDesign] = useState<Design | null>(null);
    const [past, setPast] = useState<Design[]>([]);
    const [future, setFuture] = useState<Design[]>([]);
    const [state, setState] = useState<SaveState>('saved');
    /** Aplicación en marcha: mientras dura no se edita. */
    const [applying, setApplying] = useState<number | null>(null);
    const [error, setError] = useState<{ code: string; key?: string } | null>(null);
    const work = useRef({ revision: 0, latest: null as Design | null, dirty: false, busy: false, blocked: false, timer: 0 });

    const accept = useCallback((d: any) => {
        const w = work.current;
        window.clearTimeout(w.timer);
        Object.assign(w, { revision: d.revision ?? 0, latest: d.design ?? null, dirty: false, blocked: false });
        setApplying(d.applying ?? null);
        setDraft(d.exists ? { base: d.base, locked: new Set<string>(d.locked), required: new Set<string>(d.required), outdated: d.outdated, updatedBy: d.updatedBy, updatedAt: d.updatedAt } : null);
        setDesign(d.exists ? d.design : null); setPast([]); setFuture([]); setState('saved'); setError(null);
    }, []);

    const load = useRef<() => Promise<boolean>>(async () => false);
    const run = useCallback(async (call: () => Promise<{ data: any }>) => {
        setLoading(true); setError(null);
        try { accept((await call()).data); return true; }
        catch (e) { setError({ code: errorCode(e) }); return false; }
        finally { setLoading(false); }
    }, [accept]);
    const reload = useCallback(() => run(() => api.get(url)), [run, url]);
    load.current = reload;
    const start = useCallback(() => run(() => api.post(url)), [run, url]);
    const discard = useCallback(() => run(async () => { await api.delete(url); return { data: { exists: false } }; }), [run, url]);

    const flush = useCallback(async () => {
        const w = work.current;
        window.clearTimeout(w.timer);
        if (w.busy || w.blocked || !w.dirty || !w.latest) return;
        w.busy = true; w.dirty = false; setState('saving');
        try {
            const r = await api.put(url, { revision: w.revision, design: w.latest });
            w.revision = r.data.revision;
            setError(null); setState(w.dirty ? 'pending' : 'saved');
        } catch (e) {
            const code = errorCode(e);
            w.dirty = true;
            if (code === 'draft_changed' || code === 'no_draft') { w.blocked = true; setState('conflict'); }
            else if (code === 'applying') { w.blocked = true; w.dirty = false; w.busy = false; load.current(); return; } // alguien lo está pasando a Discord
            else { setState('error'); setError({ code, key: (e as any)?.response?.data?.key }); }
            w.busy = false;
            return; // no se reintenta solo: lo hace el siguiente cambio o el botón
        }
        w.busy = false;
        if (w.dirty) w.timer = window.setTimeout(flush, 300);
    }, [url]);

    const put = useCallback((next: Design) => {
        const w = work.current;
        w.latest = next; w.dirty = true;
        setDesign(next);
        if (w.blocked) return;
        setState('pending');
        window.clearTimeout(w.timer);
        w.timer = window.setTimeout(flush, 900);
    }, [flush]);

    const change = useCallback((next: Design) => {
        if (!design || next === design || JSON.stringify(next) === JSON.stringify(design)) return;
        setPast(p => [...p.slice(-49), design]); setFuture([]); put(next);
    }, [design, put]);
    const undo = useCallback(() => {
        if (!design || !past.length) return;
        setFuture(f => [design, ...f]); setPast(past.slice(0, -1)); put(past[past.length - 1]);
    }, [design, past, put]);
    const redo = useCallback(() => {
        if (!design || !future.length) return;
        setPast(p => [...p, design]); setFuture(future.slice(1)); put(future[0]);
    }, [design, future, put]);

    /** Espera a que todo esté guardado. Devuelve la revisión, o null si no se pudo guardar. */
    const settle = useCallback(async () => {
        const w = work.current;
        for (let i = 0; i < 100 && w.busy; i++) await new Promise(r => setTimeout(r, 100));
        await flush();
        return w.dirty || w.busy || w.blocked ? null : w.revision;
    }, [flush]);

    useEffect(() => { reload(); }, [reload]);
    useEffect(() => {
        const warn = (e: BeforeUnloadEvent) => { if (work.current.dirty || work.current.busy) e.preventDefault(); };
        window.addEventListener('beforeunload', warn);
        return () => { window.removeEventListener('beforeunload', warn); flush(); }; // al cambiar de pestaña no se pierde lo último
    }, [flush]);

    return { loading, draft, design, state, error, change, undo, redo, canUndo: past.length > 0, canRedo: future.length > 0, load: reload, start, discard, flush, applying, settle };
}
