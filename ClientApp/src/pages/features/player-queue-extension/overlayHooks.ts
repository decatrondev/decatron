// Cola de jugadores — diseños del overlay de OBS (F6). Cada diseño se guarda aparte de los ajustes de la cola (tiene su propio
// botón Guardar); uno solo está activo en OBS. El tope de diseños depende del plan (PlayerQueueTierLimits.MaxDesigns).
import { useCallback, useEffect, useMemo, useState } from 'react';
import api from '../../../services/api';
import { defaultDesign, mergeDesign, type QueueLayout, type QueueOverlayDesign } from '../../../components/player-queue/overlay/model';

export interface SavedDesign { id: number; name: string; isActive: boolean; data: Partial<QueueOverlayDesign> | null; updatedAt: string }

const errorCode = (err: unknown) => (err as { response?: { data?: { error?: string } } })?.response?.data?.error ?? 'failed';

export function useQueueDesigns() {
    const [loading, setLoading] = useState(true);
    const [loadError, setLoadError] = useState(false);
    const [items, setItems] = useState<SavedDesign[]>([]);
    const [max, setMax] = useState(3);
    const [canHidePromo, setCanHidePromo] = useState(false);
    const [showPromo, setShowPromo] = useState(true);
    /** El diseño que se edita (null = todavía no hay ninguno guardado: se edita uno nuevo). */
    const [editingId, setEditingId] = useState<number | null>(null);
    const [draft, setDraftState] = useState<QueueOverlayDesign>(() => defaultDesign('list'));
    const [draftName, setDraftName] = useState('');
    const [baseline, setBaseline] = useState('');
    const [saving, setSaving] = useState(false);

    const startEditing = useCallback((d: SavedDesign | null, fallbackName = '') => {
        const data = d ? mergeDesign(d.data) : defaultDesign('list');
        setEditingId(d?.id ?? null);
        setDraftState(data);
        setDraftName(d?.name ?? fallbackName);
        setBaseline(JSON.stringify({ data, name: d?.name ?? fallbackName }));
    }, []);

    const load = useCallback(async () => {
        try {
            const { data } = await api.get('/player-queue/designs');
            const list: SavedDesign[] = data.items ?? [];
            setItems(list);
            setMax(data.max ?? 3);
            setCanHidePromo(!!data.canHidePromo);
            setShowPromo(data.showPromo !== false);
            setLoadError(false);
            return list;
        } catch {
            setLoadError(true);
            return null;
        } finally {
            setLoading(false);
        }
    }, []);

    useEffect(() => {
        load().then(list => {
            if (!list) return;
            startEditing(list.find(d => d.isActive) ?? list[0] ?? null);
        });
    }, [load, startEditing]);

    const dirty = useMemo(() => JSON.stringify({ data: draft, name: draftName }) !== baseline, [draft, draftName, baseline]);

    const setDraft = useCallback((patch: Partial<QueueOverlayDesign>) => setDraftState(d => ({ ...d, ...patch })), []);

    /** Cambia de diseño base (lista, barra o tarjeta): lienzo y bloques nuevos, conserva colores, textos y animaciones. */
    const switchLayout = useCallback((layout: QueueLayout) => setDraftState(d => {
        const base = defaultDesign(layout);
        return { ...d, layout, canvas: base.canvas, header: base.header, playing: base.playing, next: base.next, call: base.call, nextCount: base.nextCount, fontSize: base.fontSize };
    }), []);

    /** Guarda el diseño que se edita (si no existía, lo crea; el primero queda activo). */
    const save = useCallback(async (fallbackName = ''): Promise<{ ok: boolean; error?: string }> => {
        const name = draftName.trim() || fallbackName.trim();
        if (!name) return { ok: false, error: 'name_required' };
        setSaving(true);
        try {
            const res = editingId == null
                ? await api.post('/player-queue/designs', { name, data: draft })
                : await api.put(`/player-queue/designs/${editingId}`, { name, data: draft });
            const saved: SavedDesign = res.data.item;
            await load();
            startEditing(saved);
            return { ok: true };
        } catch (err) {
            return { ok: false, error: errorCode(err) };
        } finally {
            setSaving(false);
        }
    }, [draft, draftName, editingId, load, startEditing]);

    /** Un diseño nuevo (sin guardar todavía) a partir de uno de los tres de siempre o de una copia del actual. */
    const createNew = useCallback((name: string, from: QueueLayout | 'copy') => {
        const data = from === 'copy' ? structuredClone(draft) : defaultDesign(from);
        setEditingId(null);
        setDraftState(data);
        setDraftName(name);
        setBaseline('');
    }, [draft]);

    const pick = useCallback((id: number) => {
        const d = items.find(x => x.id === id);
        if (d) startEditing(d);
    }, [items, startEditing]);

    const activate = useCallback(async (id: number) => {
        try {
            await api.post(`/player-queue/designs/${id}/activate`);
            await load();
            return { ok: true };
        } catch (err) { return { ok: false, error: errorCode(err) }; }
    }, [load]);

    const remove = useCallback(async (id: number) => {
        try {
            await api.delete(`/player-queue/designs/${id}`);
            const list = await load();
            if (list && id === editingId) startEditing(list.find(d => d.isActive) ?? list[0] ?? null);
            return { ok: true };
        } catch (err) { return { ok: false, error: errorCode(err) }; }
    }, [load, editingId, startEditing]);

    const setPromo = useCallback(async (show: boolean) => {
        try {
            await api.put('/player-queue/overlay-promo', { show });
            setShowPromo(show);
            return { ok: true };
        } catch (err) { return { ok: false, error: errorCode(err) }; }
    }, []);

    const discard = useCallback(() => {
        const d = items.find(x => x.id === editingId) ?? null;
        startEditing(d);
    }, [items, editingId, startEditing]);

    return {
        loading, loadError, items, max, canHidePromo, showPromo, editingId, draft, setDraft, switchLayout, draftName, setDraftName,
        dirty, saving, save, createNew, pick, activate, remove, setPromo, discard,
    };
}

export type QueueDesigns = ReturnType<typeof useQueueDesigns>;
