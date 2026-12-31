import { useCallback, useRef, useState } from 'react';
import api from '../../../../services/api';
import { errorCode } from '../types';
import type { Preview } from './templates';

export const TEMPLATE_NAME = 60, TEMPLATE_DESCRIPTION = 300;
/** code: enlace activo. live: está en la galería. review: qué pasó con el último envío. */
export type Review = 'pending' | 'rejected' | 'removed';
export interface MyTemplate { id: number; name: string; description?: string | null; categories: number; channels: number; roles: number; code?: string | null; live: boolean; review?: Review | null; note?: string | null }
export interface GalleryItem { id: number; name: string; description?: string | null; author: string; uses: number; mine: boolean; categories: number; channels: number; roles: number }
/** Lo que añadiría una plantilla guardada, calculado en el servidor. problem: por qué no se puede añadir. */
export interface TemplatePlan extends Preview {
    name: string; description?: string | null; own: boolean; problem?: string | null;
    delicate: { name: string; permissions: string[] }[]; adminRemoved: string[];
}

export const templateLink = (code: string) => `${window.location.origin}/discord/server?template=${code}`;
/** Acepta el enlace entero o solo su código. */
export const linkCode = (text: string) => /[?&]template=([A-Za-z0-9]+)/.exec(text)?.[1] ?? (/^[A-Za-z0-9]{8,32}$/.test(text.trim()) ? text.trim() : null);

export function useMyTemplates() {
    const [items, setItems] = useState<MyTemplate[] | null>(null);
    const [limit, setLimit] = useState(0);
    const [error, setError] = useState<string | null>(null);
    const load = useCallback(async () => {
        try { const { data } = await api.get('/discord/templates'); setItems(data.items); setLimit(data.limit); setError(null); } catch (e) { setError(errorCode(e)); }
    }, []);
    return { items, limit, error, load };
}

export function useTemplatePlan(guildId: string, settle: () => Promise<number | null>) {
    const [plan, setPlan] = useState<TemplatePlan | null>(null);
    const [busy, setBusy] = useState(false);
    const [error, setError] = useState<string | null>(null);
    const last = useRef(0);
    const clear = useCallback(() => { last.current++; setPlan(null); setError(null); setBusy(false); }, []);
    const open = useCallback(async (params: { id: number } | { code: string } | { gallery: number }) => {
        const n = ++last.current;
        setPlan(null); setError(null); setBusy(true);
        try {
            const saved = await settle(); // se calcula sobre el borrador guardado
            const data = saved === null ? null : (await api.get(`/discord/server/${guildId}/templates/preview`, { params })).data;
            if (last.current === n) { if (data) setPlan(data); else setError('not_saved'); }
        } catch (e) { if (last.current === n) setError(errorCode(e)); }
        if (last.current === n) setBusy(false);
    }, [guildId, settle]);
    return { plan, busy, error, open, clear };
}
