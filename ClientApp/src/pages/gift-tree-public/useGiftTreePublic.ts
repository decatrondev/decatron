import { useCallback, useEffect, useRef, useState } from 'react';
import api from '../../services/api';
import type { PublicTree } from './types';

export type LoadStatus = 'loading' | 'ok' | 'notfound' | 'error';

/** Carga el árbol público y lo refresca cada 30 s (y al volver a la pestaña). */
export function useGiftTreePublic(channel: string) {
    const [data, setData] = useState<PublicTree | null>(null);
    const [status, setStatus] = useState<LoadStatus>('loading');
    const alive = useRef(true);

    const load = useCallback(async () => {
        try {
            const res = await api.get(`/gift-tree/public/${encodeURIComponent(channel.toLowerCase())}`);
            if (!alive.current) return;
            setData(res.data);
            setStatus('ok');
        } catch (err: any) {
            if (!alive.current) return;
            setStatus(s => (s === 'ok' ? s : err?.response?.status === 404 ? 'notfound' : 'error'));
        }
    }, [channel]);

    useEffect(() => {
        alive.current = true;
        load();
        const id = window.setInterval(load, 30_000);
        const onVis = () => { if (document.visibilityState === 'visible') load(); };
        document.addEventListener('visibilitychange', onVis);
        return () => { alive.current = false; window.clearInterval(id); document.removeEventListener('visibilitychange', onVis); };
    }, [load]);

    return { data, status, reload: load };
}
