import { useCallback, useEffect, useRef, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import * as signalR from '@microsoft/signalr';
import GiftTreeStage, { type OverlayT } from '../components/gift-tree/overlay/GiftTreeStage';
import { OVERLAY_CANVAS, mergeOverlay, openingPhases } from '../components/gift-tree/overlay/model';
import type { GiftTreeAlert, GiftTreeSnapshot, OpenAlert, OpenStage } from '../components/gift-tree/overlay/model';
import { playDrop, playGoal, playOpen, playStar } from '../components/gift-tree/overlay/sounds';

/**
 * Overlay de OBS del Árbol de regalos (A6). El servidor manda la foto del árbol (GiftTreeState) y los avisos (GiftTreeAlert):
 * regalo nuevo, robo de estrella, meta alcanzada y apertura con su voz. Los avisos salen de a uno, en el orden en que llegan.
 * Patrón multiplataforma: pregunta la clave al conectar y en cada reconexión, un solo grupo overlay_{clave}.
 */
const wait = (ms: number) => new Promise<void>(r => window.setTimeout(r, ms));

/** Reproduce un audio y espera a que termine (o falle, o pase el tope). */
function playAudio(url: string, volume: number): Promise<void> {
    return new Promise(resolve => {
        const audio = new Audio(url);
        audio.volume = Math.max(0, Math.min(1, volume / 100));
        let done = false;
        const finish = () => { if (!done) { done = true; window.clearTimeout(guard); resolve(); } };
        const guard = window.setTimeout(finish, 90_000);
        audio.onended = finish;
        audio.onerror = finish;
        audio.play().catch(finish);
    });
}

export default function GiftTreeOverlay() {
    const [searchParams] = useSearchParams();
    const channel = searchParams.get('channel') || '';

    const [snapshot, setSnapshot] = useState<GiftTreeSnapshot | null>(null);
    const [alert, setAlert] = useState<GiftTreeAlert | null>(null);
    const [alertLeaving, setAlertLeaving] = useState(false);
    const [opening, setOpening] = useState<OpenAlert | null>(null);
    const [openStage, setOpenStage] = useState<OpenStage>('waiting');
    const [openingLeaving, setOpeningLeaving] = useState(false);
    const [freshIds, setFreshIds] = useState<Set<number>>(new Set());
    const [scale, setScale] = useState(() => Math.min(window.innerWidth / OVERLAY_CANVAS.width, window.innerHeight / OVERLAY_CANVAS.height));

    const connectionRef = useRef<signalR.HubConnection | null>(null);
    const keyRef = useRef(channel);
    const snapRef = useRef<GiftTreeSnapshot | null>(null);
    const queueRef = useRef<GiftTreeAlert[]>([]);
    const seenRef = useRef<Set<string>>(new Set());
    const busyRef = useRef(false);

    const language = snapshot?.language ?? 'es';
    const { t: tr } = useTranslation('gifttree', { lng: language });
    const t: OverlayT = useCallback((key, vars) => key.startsWith('decoration.')
        ? tr(`catalog.decorations.${key.slice(11)}`)
        : tr(`overlay.stage.${key}`, vars), [tr]);

    useEffect(() => {
        const onResize = () => setScale(Math.min(window.innerWidth / OVERLAY_CANVAS.width, window.innerHeight / OVERLAY_CANVAS.height));
        window.addEventListener('resize', onResize);
        return () => window.removeEventListener('resize', onResize);
    }, []);

    const accept = useCallback((raw: GiftTreeSnapshot) => {
        const snap = { ...raw, overlay: mergeOverlay(raw.overlay) };
        snapRef.current = snap;
        setSnapshot(snap);
    }, []);

    // Muestra los avisos de a uno. Cada paso lee los ajustes vigentes (un cambio del panel vale desde el aviso siguiente).
    const runQueue = useCallback(async () => {
        if (busyRef.current) return;
        busyRef.current = true;
        try {
            while (queueRef.current.length > 0) {
                const item = queueRef.current.shift()!;
                const ov = snapRef.current?.overlay ?? mergeOverlay(null);
                if (item.kind === 'open') {
                    if (!ov.opening.enabled) {
                        // Sin bloque de apertura igual se avisa que terminó el turno de voz, para no frenar a las demás voces del canal
                        if (item.audioTurnId) connectionRef.current?.invoke('AudioTurnEnded', keyRef.current, item.audioTurnId).catch(() => undefined);
                        continue;
                    }
                    const ph = openingPhases(ov.openingStyle);
                    setOpeningLeaving(false);
                    setOpenStage(ph.shake ? 'waiting' : ph.burst ? 'burst' : 'opened');
                    setOpening(item);
                    if (ph.shake) await wait(ph.shake);
                    if (ov.openSound) playOpen(ov.volume);
                    if (ph.burst) {
                        setOpenStage('burst');
                        await wait(ph.burst + 150);
                    }
                    setOpenStage('opened');
                    if (item.ttsTemplateUrl) await playAudio(item.ttsTemplateUrl, item.ttsTemplateVolume);
                    if (item.ttsMessageUrl) await playAudio(item.ttsMessageUrl, item.ttsMessageVolume);
                    if (item.audioTurnId) connectionRef.current?.invoke('AudioTurnEnded', keyRef.current, item.audioTurnId).catch(() => undefined);
                    await wait(ov.openingSeconds * 1000);
                    setOpeningLeaving(true);
                    await wait(ov.exit.type === 'none' ? 0 : ov.exit.durationMs);
                    setOpening(null);
                    setOpeningLeaving(false);
                } else {
                    // Bloque apagado o ese tipo de aviso apagado: no se muestra ni suena
                    if (!ov.alert.enabled || !ov[`${item.kind}Alert`].enabled) continue;
                    setAlertLeaving(false);
                    setAlert(item);
                    if (item.kind === 'gift') {
                        if (ov.dropSound) playDrop(ov.volume, item.size);
                        if (item.giftId) {
                            const id = item.giftId;
                            setFreshIds(s => new Set(s).add(id));
                            window.setTimeout(() => setFreshIds(s => { const n = new Set(s); n.delete(id); return n; }), 3000);
                        }
                    } else if (item.kind === 'star' && ov.starSound) playStar(ov.volume);
                    else if (item.kind === 'goal' && ov.goalSound) playGoal(ov.volume);
                    await wait(ov.alertSeconds * 1000);
                    setAlertLeaving(true);
                    await wait(ov.exit.type === 'none' ? 0 : ov.exit.durationMs);
                    setAlert(null);
                    setAlertLeaving(false);
                }
            }
        } finally {
            busyRef.current = false;
        }
    }, []);

    const enqueue = useCallback((item: GiftTreeAlert) => {
        if (!item?.id || seenRef.current.has(item.id)) return;
        seenRef.current.add(item.id);
        if (seenRef.current.size > 500) seenRef.current = new Set([...seenRef.current].slice(-200));
        queueRef.current.push(item);
        void runQueue();
    }, [runQueue]);

    useEffect(() => {
        if (!channel) return;
        let disposed = false;
        let retry: ReturnType<typeof setTimeout> | null = null;

        const scheduleRetry = () => {
            if (disposed || retry) return;
            retry = setTimeout(() => { retry = null; connect(); }, 5000);
        };

        const resolve = async () => {
            const res = await fetch(`/api/gift-tree/overlay/${encodeURIComponent(channel)}`);
            const data = await res.json();
            if (data?.overlayKey) keyRef.current = data.overlayKey;
            if (data?.found && data.snapshot) accept(data.snapshot);
        };

        const join = async (connection: signalR.HubConnection) => {
            await resolve();
            await connection.invoke('JoinChannel', keyRef.current);
            await connection.invoke('RegisterOverlay', keyRef.current, 'gift_tree');
            await connection.invoke('SetOverlayVariant', 'all');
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
                connection.on('GiftTreeState', (snap: GiftTreeSnapshot) => accept(snap));
                connection.on('GiftTreeAlert', (item: GiftTreeAlert) => enqueue(item));
                connection.onreconnected(async () => {
                    try { await join(connection); } catch (err) { console.error('[GIFT-TREE] Error al volver a unirse:', err); }
                });
                connection.onclose(() => scheduleRetry());
                connectionRef.current = connection;
                await connection.start();
                await join(connection);
            } catch (err) {
                console.error('[GIFT-TREE] Error de conexión:', err);
                scheduleRetry();
            }
        };

        // La foto se pide también antes de conectar: si el hub tarda o falla, el árbol se ve igual
        resolve().catch(() => undefined).finally(() => connect());
        return () => {
            disposed = true;
            if (retry) clearTimeout(retry);
            connectionRef.current?.stop();
        };
    }, [channel, accept, enqueue]);

    if (!snapshot) return <div style={{ width: '100vw', height: '100vh' }} />;

    return (
        <div style={{ width: '100vw', height: '100vh', overflow: 'hidden', background: 'transparent' }}>
            <div style={{ width: OVERLAY_CANVAS.width, height: OVERLAY_CANVAS.height, transform: `scale(${scale})`, transformOrigin: 'top left' }}>
                <GiftTreeStage snapshot={snapshot} t={t} alert={alert} alertLeaving={alertLeaving} opening={opening} openStage={openStage}
                    openingLeaving={openingLeaving} freshIds={freshIds} />
            </div>
        </div>
    );
}
