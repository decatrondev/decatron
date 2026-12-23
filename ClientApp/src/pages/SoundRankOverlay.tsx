import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import * as signalR from '@microsoft/signalr';
import RankStage, { type StageT } from '../components/sound-overlays/RankStage';
import { mergeRankDesign, type RankState } from '../components/sound-overlays/model';

/** Espera tras un aviso: junta varios sonidos seguidos y supera la caché de 1 s del servidor. */
const REFRESH_MS = 1500;
/** Además del aviso: para notar que empezó o terminó el directo, o que cambió la semana o el mes. */
const POLL_MS = 60_000;

/**
 * Overlay de OBS «Ranking» de la biblioteca de sonidos (F8.1). Patrón multiplataforma: pregunta la clave de la cuenta al conectar
 * y en cada reconexión y se une a un solo grupo. ?source=twitch|kick muestra solo esa plataforma.
 */
export default function SoundRankOverlay() {
    const [params] = useSearchParams();
    const channel = params.get('channel') || '';
    const raw = params.get('source');
    const source = raw === 'twitch' || raw === 'kick' ? raw : null;
    const [state, setState] = useState<RankState | null>(null);
    const [viewport, setViewport] = useState({ w: window.innerWidth, h: window.innerHeight });
    const keyRef = useRef(channel);
    const { t: tr, ready } = useTranslation('soundlibrary', { lng: state?.lang ?? 'es' });
    const t: StageT = useCallback(key => tr(`overlays.stage.${key}`), [tr]);
    const design = useMemo(() => mergeRankDesign(state?.design), [state?.design]);

    useEffect(() => {
        document.body.style.background = 'transparent';
        document.documentElement.style.background = 'transparent';
        const onResize = () => setViewport({ w: window.innerWidth, h: window.innerHeight });
        window.addEventListener('resize', onResize);
        return () => window.removeEventListener('resize', onResize);
    }, []);

    useEffect(() => {
        if (!channel) return;
        let disposed = false;
        let retry: number | undefined;
        let refresh: number | undefined;
        let connection: signalR.HubConnection | null = null;

        const load = async () => {
            const res = await fetch(`/api/public/sound-overlays/${encodeURIComponent(channel)}/rank${source ? `?source=${source}` : ''}`);
            if (!res.ok) return; // se queda con lo último
            const data = await res.json();
            if (disposed) return;
            if (data.overlayKey) keyRef.current = data.overlayKey;
            setState(data.found ? data : null);
        };
        const later = () => {
            if (refresh || disposed) return;
            refresh = window.setTimeout(() => { refresh = undefined; load().catch(() => undefined); }, REFRESH_MS);
        };
        const join = async (c: signalR.HubConnection) => {
            await load();
            await c.invoke('JoinChannel', keyRef.current);
            await c.invoke('RegisterOverlay', keyRef.current, 'sounds_rank');
            await c.invoke('SetOverlayVariant', source ?? 'all');
        };
        const scheduleRetry = () => {
            if (disposed || retry) return;
            retry = window.setTimeout(() => { retry = undefined; connect(); }, 5000);
        };
        const connect = async () => {
            if (disposed) return;
            const c = new signalR.HubConnectionBuilder()
                .withUrl(`${window.location.origin}/hubs/overlay`, { withCredentials: false })
                .withAutomaticReconnect().configureLogging(signalR.LogLevel.Warning).build();
            connection = c;
            c.on('SoundOverlaysChanged', later);
            c.onreconnected(() => { join(c).catch(err => console.error('[SOUND-RANK] Error al volver a unirse:', err)); });
            c.onclose(() => { if (connection === c) scheduleRetry(); });
            try {
                await c.start();
                await join(c);
            } catch (err) {
                console.error('[SOUND-RANK] Error de conexión:', err);
                connection = null; // se reintenta con una conexión nueva
                c.stop().catch(() => undefined);
                scheduleRetry();
            }
        };

        // La lista se pide también antes de conectar: si el hub tarda o falla, el ranking se ve igual
        load().catch(() => undefined).finally(() => connect());
        const poll = window.setInterval(() => load().catch(() => undefined), POLL_MS);
        return () => {
            disposed = true;
            window.clearTimeout(retry);
            window.clearTimeout(refresh);
            window.clearInterval(poll);
            connection?.stop();
        };
    }, [channel, source]);

    // Sin los textos cargados se verían los nombres internos de las claves en OBS
    if (!state || !ready) return null;
    const { width, height } = design.canvas;
    return (
        <div style={{ width: '100vw', height: '100vh', overflow: 'hidden', background: 'transparent' }}>
            <div style={{ width, height, transform: `scale(${Math.min(viewport.w / width, viewport.h / height)})`, transformOrigin: 'top left' }}>
                <RankStage state={state} design={design} t={t} />
            </div>
        </div>
    );
}
