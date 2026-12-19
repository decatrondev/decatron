import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { FastForward, Pause, Play, Trash2 } from 'lucide-react';
import { Card } from '../../../components/overlay-editor/ui';
import type { LiveDraft, QueueAction } from './live';
import { Dialog, Notice, Tag } from './shared';

// F4.3 — Cola real: la informan los overlays de Sound Alerts conectados (la cola vive en OBS). Saltar corta lo que suena,
// pausar deja terminar lo que suena y guarda lo nuevo hasta el tope, vaciar descarta lo que espera (no devuelve puntos).

/** Fechas del servidor: las que vienen sin zona son UTC. */
const parseAt = (s: string) => new Date(/[zZ]|[+-]\d\d:\d\d$/.test(s) ? s : `${s}Z`);

export function LiveQueueCard({ d, compact = false }: { d: LiveDraft; compact?: boolean }) {
    const { t } = useTranslation('soundlibrary');
    const [busy, setBusy] = useState<QueueAction | null>(null);
    const [msg, setMsg] = useState<string | null>(null);
    const [confirmClear, setConfirmClear] = useState(false);
    const q = d.queue;
    const playing = q.overlays.find(o => o.playing) ?? null;
    const waiting = q.overlays.reduce((m, o) => Math.max(m, o.waiting), 0);
    const dropped = q.overlays.reduce((m, o) => Math.max(m, o.dropped), 0);

    const run = async (a: QueueAction) => {
        setBusy(a); setMsg(null);
        const err = await d.queueAction(a);
        setBusy(null);
        if (err) setMsg(t(`queue.err.${err}`, { defaultValue: t('live.err.unknown') }));
    };

    const buttons = (
        <div className="flex flex-wrap items-center gap-2">
            {q.paused
                ? <button type="button" className="ds-btn ds-btn--primary ds-btn--sm" disabled={busy !== null} onClick={() => run('resume')}><Play className="w-4 h-4" />{t('act.resume')}</button>
                : <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={busy !== null} onClick={() => run('pause')}><Pause className="w-4 h-4" />{t('act.pause')}</button>}
            <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={busy !== null || !playing} onClick={() => run('skip')}><FastForward className="w-4 h-4" />{t('act.skip')}</button>
            {!compact && <button type="button" className="ds-btn ds-btn--danger ds-btn--sm" disabled={busy !== null || waiting === 0} onClick={() => setConfirmClear(true)}><Trash2 className="w-4 h-4" />{t('act.clear', { count: waiting })}</button>}
            {!compact && <span className={`ml-auto text-sm 3xl:text-base font-bold ${q.paused ? 'text-ds-warn' : 'text-ds-ok'}`}>{q.paused ? t('act.paused') : t('act.running')}</span>}
        </div>
    );

    const body = (
        <div className="space-y-3">
            {compact && (
                <div className="flex items-center justify-between">
                    <span className={`text-lg 3xl:text-xl font-black ${q.paused ? 'text-ds-warn' : 'text-ds-ok'}`}>{q.paused ? t('act.paused') : t('act.running')}</span>
                    <span className="text-xs 3xl:text-sm text-ds-soft">{t('side.inQueue', { count: waiting })}</span>
                </div>
            )}
            {!q.loaded ? <p className="text-sm 3xl:text-base text-ds-soft">{t('live.loading')}</p> : q.overlays.length === 0 ? (
                <Notice tone="warn">{t('queue.noOverlay')}</Notice>
            ) : (
                <div className="space-y-1 text-sm 3xl:text-base text-ds-soft">
                    <p>{playing ? <>{t('side.nowPlaying')} <b className="text-ds-text">{playing.current ?? t('queue.unknown')}</b></> : t('queue.nothing')}</p>
                    {!compact && <p>{t('queue.waiting', { count: waiting })}</p>}
                    {dropped > 0 && <p className="text-ds-warn">{t('queue.dropped', { count: dropped })}</p>}
                    {!compact && q.overlays.length > 1 && <p className="text-xs 3xl:text-sm">{t('queue.several', { count: q.overlays.length })}</p>}
                </div>
            )}
            {buttons}
            {q.paused && !compact && <Notice tone="warn">{t('queue.pausedNote')}</Notice>}
            {msg && <Notice tone="warn">{msg}</Notice>}
            {!compact && q.events.length > 0 && (
                <div>
                    <p className="mb-1 text-xs 3xl:text-sm font-bold text-ds-text">{t('queue.eventsTitle')}</p>
                    <ul className="divide-y divide-ds-border">
                        {q.events.map((e, i) => {
                            const min = Math.max(0, Math.floor((Date.now() - parseAt(e.at).getTime()) / 60000));
                            return (
                                <li key={i} className="py-2 flex flex-wrap items-center gap-2 text-sm 3xl:text-base">
                                    <span className="w-20 whitespace-nowrap text-xs 3xl:text-sm text-ds-soft">{min === 0 ? t('act.now') : t('act.ago', { count: min })}</span>
                                    <span className="font-semibold text-ds-text">{e.actor ?? t('queue.someone')}</span>
                                    <span className="text-ds-soft">{t(`queue.action.${e.action}`, { count: e.affected })}</span>
                                    <span className="ml-auto"><Tag>{t(`queue.via.${e.via}`)}</Tag></span>
                                </li>
                            );
                        })}
                    </ul>
                </div>
            )}
            {confirmClear && (
                <Dialog title={t('queue.clearTitle')} onClose={() => setConfirmClear(false)} footer={
                    <>
                        <button type="button" className="ds-btn ds-btn--secondary" onClick={() => setConfirmClear(false)}>{t('common.cancel')}</button>
                        <button type="button" className="ds-btn ds-btn--danger" onClick={() => { setConfirmClear(false); run('clear'); }}>{t('act.clear', { count: waiting })}</button>
                    </>
                }>
                    <p className="text-sm 3xl:text-base text-ds-soft">{t('queue.clearBody', { count: waiting })}</p>
                </Dialog>
            )}
        </div>
    );

    return <Card title={compact ? t('side.queueTitle') : t('act.queueTitle')} description={compact ? undefined : t('act.queueDesc')}>{body}</Card>;
}
