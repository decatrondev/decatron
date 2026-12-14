import { useCallback, useEffect, useState } from 'react';
import api from '../../../../services/api';
import { DEFAULT_TTS } from '../../event-alerts-extension/constants/defaults';
import { DEFAULT_OVERLAY, mergeOverlay } from '../../../../components/gift-tree/overlay/model';
import type { GiftTreeChatSettings, GiftTreeEvent, GiftTreeGoal, GiftTreeServer, GiftTreeSettings } from '../types';

export const DEFAULT_CHAT: GiftTreeChatSettings = {
    twitch: true,
    kick: true,
    cooldownSeconds: 3,
    reminderGraceMinutes: 15,
    reminderOnlyWithGifts: false,
    startEnabled: false,
    startDelayMinutes: 10,
    startMessage: '',
    giftEnabled: true,
    giftMinUsd: 0,
    giftMessage: '',
    starEnabled: true,
    starMessage: '',
    openingMessage: '',
    openingSummaryFrom: 5,
    openingSummaryMessage: '',
    goalMessage: '',
};

const DEFAULT_SETTINGS: GiftTreeSettings = {
    openMode: 'manual',
    allowAnonymous: true,
    allowDrawings: true,
    allowEmailNotify: true,
    useWordFilter: true,
    moderatorRoles: ['moderator', 'lead_moderator'],
    remindersEnabled: false,
    reminderHours: [3, 1],
    reminderMessage: '',
    announceOpenings: true,
    announceGoals: true,
    showQrOnOverlay: true,
    showBrandOnOverlay: false,
    voice: null,
    overlay: DEFAULT_OVERLAY,
    chat: DEFAULT_CHAT,
};

function browserTimeZone(): string {
    try { return Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC'; } catch { return 'UTC'; }
}

/** Carga y guarda el evento del año, sus ajustes y las metas del salón. */
export function useGiftTreeConfig() {
    const [loading, setLoading] = useState(true);
    const [saving, setSaving] = useState(false);
    const [error, setError] = useState<string | null>(null);
    const [server, setServer] = useState<GiftTreeServer | null>(null);
    const [event, setEvent] = useState<GiftTreeEvent | null>(null);
    const [settings, setSettings] = useState<GiftTreeSettings>(DEFAULT_SETTINGS);
    const [goals, setGoals] = useState<GiftTreeGoal[]>([]);
    const [dirty, setDirty] = useState(false);

    const apply = useCallback((d: any) => {
        setServer({
            available: !!d.available, channel: d.channel, isOwner: !!d.isOwner, publicUrl: d.publicUrl,
            years: d.years ?? [], nextYear: d.nextYear ?? null, copiedFrom: d.copiedFrom ?? null,
            payments: d.payments, summary: d.summary, catalog: d.catalog, limits: d.limits,
        });
        setEvent(d.event);
        setSettings({
            ...DEFAULT_SETTINGS, ...(d.settings ?? {}),
            voice: { ...DEFAULT_TTS, template: '', ...(d.settings?.voice ?? {}) },
            overlay: mergeOverlay(d.settings?.overlay),
            chat: { ...DEFAULT_CHAT, ...(d.settings?.chat ?? {}) },
        });
        setGoals(d.goals ?? []);
        setDirty(false);
    }, []);

    const load = useCallback(async () => {
        setLoading(true);
        try {
            const res = await api.get('/gift-tree/config', { params: { tz: browserTimeZone() } });
            if (!res.data.available) { setError('not_available'); return; }
            apply(res.data);
            setError(null);
        } catch (e: any) {
            setError(e?.response?.status === 403 ? 'forbidden' : 'load_failed');
        } finally {
            setLoading(false);
        }
    }, [apply]);

    useEffect(() => { load(); }, [load]);

    const updateEvent = useCallback((patch: Partial<GiftTreeEvent>) => {
        setEvent(prev => prev ? { ...prev, ...patch } : prev);
        setDirty(true);
    }, []);

    const updateSettings = useCallback((patch: Partial<GiftTreeSettings>) => {
        setSettings(prev => ({ ...prev, ...patch }));
        setDirty(true);
    }, []);

    const updateGoals = useCallback((next: GiftTreeGoal[]) => {
        setGoals(next);
        setDirty(true);
    }, []);

    /** error: la clave que manda el backend (payment_required, invalid_sizes...) o 'failed'. */
    const save = useCallback(async (statusOverride?: GiftTreeEvent['status']): Promise<{ ok: boolean; error?: string }> => {
        if (!event) return { ok: false, error: 'failed' };
        setSaving(true);
        try {
            const res = await api.put('/gift-tree/config', {
                status: statusOverride ?? event.status,
                timeZone: event.timeZone,
                unlockMinute: event.unlockMinute,
                minAmountUsd: event.minAmountUsd,
                sizeMediumUsd: event.sizeMediumUsd,
                sizeLargeUsd: event.sizeLargeUsd,
                sizeGiantUsd: event.sizeGiantUsd,
                starEnabled: event.starEnabled,
                treeVariant: event.treeVariant,
                scene: event.scene,
                settings,
                goals,
            });
            apply(res.data);
            return { ok: true };
        } catch (e: any) {
            return { ok: false, error: e?.response?.data?.error ?? 'failed' };
        } finally {
            setSaving(false);
        }
    }, [event, settings, goals, apply]);

    /** A8d: empieza el árbol del año siguiente copiando la configuración del vigente. */
    const startNextYear = useCallback(async (): Promise<{ ok: boolean; error?: string }> => {
        setSaving(true);
        try {
            const res = await api.post('/gift-tree/next-year');
            apply(res.data);
            return { ok: true };
        } catch (e: any) {
            return { ok: false, error: e?.response?.data?.error ?? 'failed' };
        } finally {
            setSaving(false);
        }
    }, [apply]);

    return { loading, saving, error, server, event, settings, goals, dirty, updateEvent, updateSettings, updateGoals, save, startNextYear, reload: load };
}

export type GiftTreeCfg = ReturnType<typeof useGiftTreeConfig>;
