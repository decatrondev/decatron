import { useCallback, useEffect, useRef, useState, type ReactNode } from 'react';
import { useSearchParams } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import * as signalR from '@microsoft/signalr';
import type { StageT } from './stage';

/** Además de los avisos del servidor: por si se perdió uno, o cambió la semana o el mes. */
const POLL_MS = 60_000;

interface BaseState { found: boolean; overlayKey?: string; lang: 'es' | 'en' }

interface Props<S extends BaseState> {
    kind: 'rank' | 'last' | 'board';
    /** Espera tras cada aviso, para juntar varios seguidos. */
    waitMs: number;
    canvas: (s: S) => { width: number; height: number };
    children: (s: S, t: StageT, receivedAt: number) => ReactNode;
}

/**
 * Página de OBS de un overlay de la biblioteca de sonidos (F8). Patrón multiplataforma: pregunta la clave de la cuenta al conectar y
 * en cada reconexión y se une a un solo grupo. ?source=twitch|kick muestra solo esa plataforma. El servidor avisa cada cambio
 * (ajustes, sonidos, inicio y fin del directo): nunca hay que refrescar la fuente.
 */
export function SoundOverlayPage<S extends BaseState>({ kind, waitMs, canvas, children }: Props<S>) {
    const [params] = useSearchParams();
    const channel = params.get('channel') || '';
    const raw = params.get('source');
    const source = raw === 'twitch' || raw === 'kick' ? raw : null;
    const [got, setGot] = useState<{ state: S; at: number } | null>(null);
    const [viewport, setViewport] = useState({ w: window.innerWidth, h: window.innerHeight });
    const keyRef = useRef(channel);
    const { t: tr, ready } = useTranslation('soundlibrary', { lng: got?.state.lang ?? 'es' });
    const t: StageT = useCallback((key, vars) => tr(`overlays.stage.${key}`, vars as Record<string, unknown>) as string, [tr]);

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
        let asked = 0;
        let applied = 0;
        let connection: signalR.HubConnection | null = null;

        const load = async () => {
            const n = ++asked;
            const res = await fetch(`/api/public/sound-overlays/${encodeURIComponent(channel)}/${kind}${source ? `?source=${source}` : ''}`);
            if (!res.ok) return; // se queda con lo último
            const data = await res.json();
            if (disposed || n < applied) return; // ya se dibujó una respuesta más nueva
            applied = n;
            if (data.overlayKey) keyRef.current = data.overlayKey;
            setGot(data.found ? { state: data, at: Date.now() } : null);
        };
        const later = () => {
            if (refresh || disposed) return;
            refresh = window.setTimeout(() => { refresh = undefined; load().catch(() => undefined); }, waitMs);
        };
        const join = async (c: signalR.HubConnection) => {
            await load();
            await c.invoke('JoinChannel', keyRef.current);
            await c.invoke('RegisterOverlay', keyRef.current, `sounds_${kind}`);
            await c.invoke('SetOverlayVariant', source ?? 'all');
            later(); // lo que haya cambiado entre la carga y la unión al grupo
        };
        const scheduleRetry = () => {
            if (disposed || retry) return;
            retry = window.setTimeout(() => { retry = undefined; connect(); }, 5000);
        };
        const connect = async () => {
            if (disposed) return;
            const c = new signalR.HubConnectionBuilder()
                .withUrl(`${window.location.origin}/hubs/overlay`, { withCredentials: false })
                .withAutomaticReconnect().configureLogging(signalR.LogLevel.Error).build();
            connection = c;
            c.on('SoundOverlaysChanged', later);
            c.onreconnected(() => { join(c).catch(() => c.stop()); }); // al cerrarse se reintenta con una conexión nueva
            c.onclose(() => { if (connection === c) scheduleRetry(); });
            try {
                await c.start();
                await join(c);
            } catch (err) {
                console.error('[SOUND-OVERLAY] Error de conexión:', err);
                connection = null;
                c.stop().catch(() => undefined);
                scheduleRetry();
            }
        };

        // Se pide también antes de conectar: si el hub tarda o falla, el overlay se ve igual
        load().catch(() => undefined).finally(() => connect());
        const poll = window.setInterval(() => load().catch(() => undefined), POLL_MS);
        return () => {
            disposed = true;
            window.clearTimeout(retry);
            window.clearTimeout(refresh);
            window.clearInterval(poll);
            connection?.stop();
        };
    }, [channel, source, kind, waitMs]);

    // Sin los textos cargados se verían los nombres internos de las claves en OBS
    if (!got || !ready) return null;
    const { width, height } = canvas(got.state);
    return (
        <div style={{ width: '100vw', height: '100vh', overflow: 'hidden', background: 'transparent' }}>
            <div style={{ width, height, transform: `scale(${Math.min(viewport.w / width, viewport.h / height)})`, transformOrigin: 'top left' }}>
                {children(got.state, t, got.at)}
            </div>
        </div>
    );
}
