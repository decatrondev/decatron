import { useCallback, useEffect, useState } from 'react';
import api from '../../../services/api';
import { renderBanner } from './banner';
import type { SeriesDetail, OwnPack, SeriesGate, SeriesEvent, SeriesMember, SeriesNews, SeriesServer, SeriesStatus } from './types';

type ApiError = { response?: { status?: number; data?: { error?: string } } };
export const errorCode = (e: unknown): string => (e as ApiError)?.response?.data?.error ?? 'failed';

/** Pide algo al servidor y devuelve el código de error, o null si salió bien. */
export async function run(work: () => Promise<unknown>): Promise<string | null> {
    try { await work(); return null; } catch (e) { return errorCode(e); }
}

/** Series del canal, límites y bloqueos. */
export function useSeriesList() {
    const [server, setServer] = useState<SeriesServer | null>(null);
    const [error, setError] = useState<string | null>(null);

    const load = useCallback(async () => {
        try {
            const { data } = await api.get('/series');
            setServer(data);
            setError(null);
        } catch (e) {
            const status = (e as ApiError)?.response?.status;
            setError(status === 404 || errorCode(e) === 'module_not_included' ? 'not_available' : status === 403 ? 'forbidden' : 'failed');
        }
    }, []);
    useEffect(() => { load(); }, [load]);
    return { server, error, load };
}

/** Una serie abierta en el panel: lo editado, lo guardado y sus personas (se vuelven a pedir cada 20 segundos). */
export function useSeriesDetail(id: number | null) {
    const [draft, setDraft] = useState<SeriesDetail | null>(null);
    const [saved, setSaved] = useState('');
    const [members, setMembers] = useState<SeriesMember[]>([]);
    const [news, setNews] = useState<SeriesNews[]>([]);
    const [events, setEvents] = useState<SeriesEvent[]>([]);
    const [gate, setGate] = useState<SeriesGate | null>(null);
    const [packs, setPacks] = useState<OwnPack[]>([]);
    const [failed, setFailed] = useState<string | null>(null);
    const [saving, setSaving] = useState(false);

    const accept = useCallback((s: SeriesDetail) => { setDraft(s); setSaved(JSON.stringify(s)); }, []);

    useEffect(() => {
        setDraft(null); setMembers([]); setNews([]); setEvents([]); setGate(null); setPacks([]); setFailed(null);
        if (id == null) return;
        let alive = true;
        api.get(`/series/${id}`)
            .then(({ data }) => { if (alive) { accept(data.series); setMembers(data.members ?? []); setNews(data.news ?? []); setEvents(data.events ?? []); setGate(data.gate ?? null); setPacks(data.packs ?? []); } })
            .catch(e => { if (alive) setFailed(errorCode(e)); });
        return () => { alive = false; };
    }, [id, accept]);

    /** Cambios que el servidor ya guardó aparte (estado e imagen): no cuentan como «sin guardar». */
    const setSavedPart = useCallback((patch: Partial<SeriesDetail>) => {
        setDraft(d => (d ? { ...d, ...patch } : d));
        setSaved(s => (s ? JSON.stringify({ ...JSON.parse(s), ...patch }) : s));
    }, []);

    const refreshMembers = useCallback(async () => {
        if (id == null) return;
        try { const { data } = await api.get(`/series/${id}`); setMembers(data.members ?? []); setGate(data.gate ?? null); setPacks(data.packs ?? []); setSavedPart({ livesAt: data.series.livesAt ?? null }); } catch { /* se reintenta en la próxima vuelta */ }
    }, [id, setSavedPart]);
    useEffect(() => {
        if (id == null) return;
        const timer = window.setInterval(() => { if (!document.hidden) refreshMembers(); }, 20000);
        return () => window.clearInterval(timer);
    }, [id, refreshMembers]);

    const set = useCallback((patch: Partial<SeriesDetail>) => setDraft(d => (d ? { ...d, ...patch } : d)), []);

    /** El banner se dibuja aquí y viaja aparte: solo si cambió. */
    const saveBanner = useCallback(async (s: SeriesDetail): Promise<string | null> => {
        const before = saved ? (JSON.parse(saved) as SeriesDetail).bannerDesign : null;
        if (JSON.stringify(s.bannerDesign) === JSON.stringify(before)) return null;
        if (!s.bannerDesign) {
            const code = await run(() => api.delete(`/series/${s.id}/banner`));
            if (!code) setSavedPart({ bannerUrl: null, bannerDesign: null });
            return code;
        }
        const image = await renderBanner(s.bannerDesign);
        if (!image) return 'banner_image';
        const form = new FormData();
        form.append('file', image, 'banner.jpg');
        form.append('design', JSON.stringify(s.bannerDesign));
        return run(async () => {
            const { data } = await api.post(`/series/${s.id}/banner`, form, { headers: { 'Content-Type': 'multipart/form-data' } });
            setSavedPart({ bannerUrl: data.bannerUrl, bannerDesign: data.bannerDesign });
        });
    }, [saved, setSavedPart]);

    /** El diseño de Minecraft también viaja aparte. */
    const saveGameLook = useCallback(async (s: SeriesDetail): Promise<string | null> => {
        if (JSON.stringify(s.gameLook ?? null) === JSON.stringify((saved && (JSON.parse(saved) as SeriesDetail).gameLook) || null)) return null;
        return run(async () => {
            const { data } = s.gameLook ? await api.put(`/series/${s.id}/game-look`, s.gameLook) : await api.delete(`/series/${s.id}/game-look`);
            setSavedPart({ gameLook: data.gameLook ?? null });
        });
    }, [saved, setSavedPart]);

    /** Los avisos, igual: el servidor comprueba el canal de Discord. */
    const saveNotices = useCallback(async (s: SeriesDetail): Promise<string | null> => {
        if (saved && JSON.stringify(s.notices) === JSON.stringify((JSON.parse(saved) as SeriesDetail).notices)) return null;
        return run(async () => { setSavedPart({ notices: (await api.put(`/series/${s.id}/notices`, s.notices)).data.notices }); });
    }, [saved, setSavedPart]);

    const save = useCallback(async (): Promise<string | null> => {
        if (!draft) return 'failed';
        setSaving(true);
        try {
            const failed = await saveBanner(draft) ?? await saveGameLook(draft) ?? await saveNotices(draft);
            if (failed) return failed;
            const { data } = await api.put(`/series/${draft.id}`, draft);
            accept(data.series);
            return null;
        }
        catch (e) { return errorCode(e); }
        finally { setSaving(false); }
    }, [draft, accept, saveBanner, saveGameLook, saveNotices]);

    const move = useCallback(async (status: SeriesStatus): Promise<string | null> => {
        const code = await run(() => api.post(`/series/${id}/status`, { status }));
        if (!code) setSavedPart({ status });
        return code;
    }, [id, setSavedPart]);

    const dirty = draft != null && JSON.stringify(draft) !== saved;
    return { draft, set, setSavedPart, dirty, saving, save, move, members, refreshMembers, news, setNews, events, setEvents, gate, setGate, packs, setPacks, failed };
}

export type SeriesEdit = ReturnType<typeof useSeriesDetail>;
