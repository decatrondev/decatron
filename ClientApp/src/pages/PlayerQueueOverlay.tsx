import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import * as signalR from '@microsoft/signalr';
import QueueStage, { type StageT } from '../components/player-queue/overlay/QueueStage';
import { mergeDesign, parseUtc, type QueueSnapshot } from '../components/player-queue/overlay/model';
import { DecatronPromoCard } from './features/song-request-extension/components/SongRequestPromo';
import type { PromoCatalog } from './features/game-overlays/types';

/**
 * Overlay de OBS de la Cola de jugadores (F6). Patrón multiplataforma: pregunta la clave de la cuenta al conectar y en cada
 * reconexión y se une a un solo grupo overlay_{clave}. ?source=twitch|kick muestra solo la gente de esa plataforma.
 * El servidor manda «PlayerQueueState» con cada cambio de la cola o del diseño. Nunca llega el Riot ID.
 */
export default function PlayerQueueOverlay() {
    const [searchParams] = useSearchParams();
    const channel = searchParams.get('channel') || '';
    const sourceParam = searchParams.get('source');
    const source = sourceParam === 'twitch' || sourceParam === 'kick' ? sourceParam : null;

    const [snapshot, setSnapshot] = useState<QueueSnapshot | null>(null);
    const [clockOffset, setClockOffset] = useState(0);
    const [viewport, setViewport] = useState({ w: window.innerWidth, h: window.innerHeight });
    const connectionRef = useRef<signalR.HubConnection | null>(null);
    const keyRef = useRef(channel);

    const lang = snapshot?.lang ?? 'es';
    const { t: tr } = useTranslation('playerqueue', { lng: lang });
    const t: StageT = useCallback((key, vars) => tr(`overlay.stage.${key}`, vars as Record<string, unknown>) as string, [tr]);

    const design = useMemo(() => mergeDesign(snapshot?.design ?? null), [snapshot?.design]);

    useEffect(() => {
        document.body.style.background = 'transparent';
        document.documentElement.style.background = 'transparent';
        const onResize = () => setViewport({ w: window.innerWidth, h: window.innerHeight });
        window.addEventListener('resize', onResize);
        return () => window.removeEventListener('resize', onResize);
    }, []);

    const accept = useCallback((snap: QueueSnapshot) => {
        if (!snap?.found) return;
        if (snap.serverNow) setClockOffset(parseUtc(snap.serverNow) - Date.now());
        setSnapshot(snap);
    }, []);

    useEffect(() => {
        if (!channel) return;
        let disposed = false;
        let retry: ReturnType<typeof setTimeout> | null = null;

        const scheduleRetry = () => {
            if (disposed || retry) return;
            retry = setTimeout(() => { retry = null; connect(); }, 5000);
        };

        const resolve = async () => {
            const res = await fetch(`/api/player-queue/overlay/${encodeURIComponent(channel)}`);
            const data = await res.json();
            if (data?.overlayKey) keyRef.current = data.overlayKey;
            if (data?.found && data.snapshot) accept(data.snapshot);
        };

        const join = async (connection: signalR.HubConnection) => {
            await resolve();
            await connection.invoke('JoinChannel', keyRef.current);
            await connection.invoke('RegisterOverlay', keyRef.current, 'player_queue');
            await connection.invoke('SetOverlayVariant', source ?? 'all');
        };

        const connect = async () => {
            if (disposed) return;
            connectionRef.current?.stop().catch(() => undefined);
            connectionRef.current = null;
            try {
                const connection = new signalR.HubConnectionBuilder()
                    .withUrl(`${window.location.origin}/hubs/overlay`, { withCredentials: false })
                    .withAutomaticReconnect()
                    .configureLogging(signalR.LogLevel.Warning)
                    .build();
                connection.on('PlayerQueueState', (snap: QueueSnapshot) => accept(snap));
                connection.onreconnected(async () => {
                    try { await join(connection); } catch (err) { console.error('[PLAYER-QUEUE] Error al volver a unirse:', err); }
                });
                connection.onclose(() => scheduleRetry());
                connectionRef.current = connection;
                await connection.start();
                await join(connection);
            } catch (err) {
                console.error('[PLAYER-QUEUE] Error de conexión:', err);
                scheduleRetry();
            }
        };

        // El estado se pide también antes de conectar: si el hub tarda o falla, la cola se ve igual
        resolve().catch(() => undefined).finally(() => connect());
        return () => {
            disposed = true;
            if (retry) clearTimeout(retry);
            connectionRef.current?.stop();
        };
    }, [channel, source, accept]);

    if (!snapshot) return <div style={{ width: '100vw', height: '100vh' }} />;

    const { width, height } = design.canvas;
    const scale = Math.min(viewport.w / width, viewport.h / height);
    const closedHidden = (!snapshot.isOpen || !snapshot.enabled) && design.closed === 'hide';
    const promos = snapshot.showPromo ? (snapshot.promos as PromoCatalog | null) : null;

    return (
        <div style={{ width: '100vw', height: '100vh', overflow: 'hidden', background: 'transparent' }}>
            <div style={{ width, height, transform: `scale(${scale})`, transformOrigin: 'top left', position: 'relative' }}>
                <QueueStage snapshot={snapshot} design={design} t={t} clockOffset={clockOffset} platform={source} />
                {promos && (
                    <DecatronPromoCard rect={{ x: 0, y: 0, width, height }} radius={design.theme.panelRadius} catalog={promos} lang={lang} active={!closedHidden} zIndex={40} />
                )}
            </div>
        </div>
    );
}
