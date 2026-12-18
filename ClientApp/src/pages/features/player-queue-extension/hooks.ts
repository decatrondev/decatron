import { useCallback, useEffect, useRef, useState } from 'react';
import * as signalR from '@microsoft/signalr';
import api from '../../../services/api';
import type { Conflict, LiveState, QueueMode, QueueServer, QueueSettings, RewardResult } from './types';

/**
 * Carga y guarda la Cola de jugadores. La cola en vivo se actualiza sola: el servidor avisa por /hubs/playerqueue
 * (aviso sin datos) y aquí se vuelve a pedir /player-queue/live con la sesión, que es la que trae el Riot ID.
 */
export function usePlayerQueue() {
    const [loading, setLoading] = useState(true);
    const [error, setError] = useState<string | null>(null);
    const [server, setServer] = useState<QueueServer | null>(null);
    const [settings, setSettingsState] = useState<QueueSettings | null>(null);
    const [saved, setSaved] = useState<string>('');
    const [modes, setModes] = useState<QueueMode[]>([]);
    const [live, setLive] = useState<LiveState | null>(null);
    const [conflicts, setConflicts] = useState<Conflict[]>([]);
    const [saving, setSaving] = useState(false);
    const [connected, setConnected] = useState(false);
    const [rewardCreated, setRewardCreated] = useState({ twitch: false, kick: false });

    const load = useCallback(async () => {
        setLoading(true);
        try {
            const { data: d } = await api.get('/player-queue');
            setServer({
                ownerId: d.ownerId, channel: d.channel, hasTwitch: d.hasTwitch, hasKick: d.hasKick, lang: d.lang, limits: d.limits,
                reward: d.reward, messageKeys: d.messageKeys, defaultMessages: d.defaultMessages, roleOrder: d.roleOrder, lolRoles: d.lolRoles,
            });
            setRewardCreated({ twitch: !!d.reward?.twitchCreated, kick: !!d.reward?.kickCreated });
            setSettingsState(d.settings);
            setSaved(JSON.stringify(d.settings));
            setModes(d.modes ?? []);
            setLive(d.live);
            setConflicts(d.conflicts ?? []);
            setError(null);
        } catch (e: any) {
            const status = e?.response?.status;
            setError(status === 403 ? (e?.response?.data?.error === 'module_not_included' ? 'not_available' : 'forbidden') : 'failed');
        } finally {
            setLoading(false);
        }
    }, []);

    useEffect(() => { load(); }, [load]);

    const refreshLive = useCallback(async () => {
        try {
            const { data } = await api.get('/player-queue/live');
            if (data?.live) setLive(data.live);
        } catch { /* el próximo aviso lo vuelve a intentar */ }
    }, []);

    const refreshModes = useCallback(async () => {
        try {
            const { data } = await api.get('/player-queue');
            setModes(data.modes ?? []);
            setLive(data.live);
        } catch { /* sin cambios */ }
    }, []);

    // Tiempo real: un aviso por cambio; se agrupan los avisos seguidos en una sola petición.
    const ownerId = server?.ownerId ?? null;
    const timer = useRef<number | null>(null);
    useEffect(() => {
        if (ownerId == null) return;
        const connection = new signalR.HubConnectionBuilder()
            .withUrl('/hubs/playerqueue')
            .withAutomaticReconnect([0, 2000, 5000, 10000, 20000, 30000])
            .configureLogging(signalR.LogLevel.None)
            .build();
        let stopped = false;
        const watch = async () => {
            await connection.invoke('Watch', ownerId);
            if (!stopped) setConnected(true);
        };
        connection.on('PlayerQueueChanged', () => {
            if (timer.current) window.clearTimeout(timer.current);
            timer.current = window.setTimeout(() => { timer.current = null; refreshLive(); }, 150);
        });
        connection.onreconnecting(() => setConnected(false));
        connection.onreconnected(() => { watch().then(refreshLive).catch(() => setConnected(false)); });
        connection.onclose(() => setConnected(false));
        connection.start().then(watch).catch(() => setConnected(false));
        return () => { stopped = true; if (timer.current) window.clearTimeout(timer.current); connection.stop(); };
    }, [ownerId, refreshLive]);

    const setSettings = useCallback((patch: Partial<QueueSettings>) => {
        setSettingsState(prev => (prev ? { ...prev, ...patch } : prev));
    }, []);

    const dirty = settings != null && JSON.stringify(settings) !== saved;

    const save = useCallback(async (): Promise<{ ok: boolean; reward?: RewardResult; error?: string }> => {
        if (!settings) return { ok: false };
        setSaving(true);
        try {
            const { data } = await api.put('/player-queue/settings', settings);
            setSettingsState(data.settings);
            setSaved(JSON.stringify(data.settings));
            setConflicts(data.conflicts ?? []);
            if (data.reward) markReward(data.reward);
            return { ok: true, reward: data.reward ?? undefined };
        } catch (e: any) {
            return { ok: false, error: e?.response?.data?.error };
        } finally {
            setSaving(false);
        }
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [settings]);

    const markReward = (r: RewardResult) => setRewardCreated(prev => ({
        twitch: r.twitch === 'ok' ? true : r.twitch === 'removed' || r.twitch === 'off' ? false : prev.twitch,
        kick: r.kick === 'ok' ? true : r.kick === 'removed' || r.kick === 'off' ? false : prev.kick,
    }));

    const syncReward = useCallback(async (): Promise<RewardResult | null> => {
        try {
            const { data } = await api.post('/player-queue/reward/sync');
            markReward(data.reward);
            return data.reward;
        } catch { return null; }
    }, []);

    /** Acción en vivo; devuelve el código de error del servidor, o null si salió bien. */
    const action = useCallback(async (path: string, body?: unknown): Promise<string | null> => {
        try {
            await api.post(`/player-queue/${path}`, body ?? {});
            await refreshLive();
            return null;
        } catch (e: any) {
            return e?.response?.data?.error ?? 'failed';
        }
    }, [refreshLive]);

    return {
        loading, error, server, settings, setSettings, dirty, saving, save, modes, setModes, refreshModes, live, refreshLive,
        conflicts, connected, rewardCreated, syncReward, action, reload: load,
    };
}

export type PlayerQueueCfg = ReturnType<typeof usePlayerQueue>;
