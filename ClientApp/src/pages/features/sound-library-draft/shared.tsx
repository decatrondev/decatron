import { useCallback, useEffect, useRef, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Flag, Heart, Pause, Play, Plus } from 'lucide-react';
import { fmtCount, fmtDuration, soundById, type LibrarySound } from './data';

export { Notice, PlatformTag, Grid2 } from '../player-queue-extension/components/ui';
import { Notice as NoticeBox } from '../player-queue-extension/components/ui';

/** Panel real: esta parte llega en una fase posterior (lo de abajo es de ejemplo). */
export function PhaseNotice({ phase }: { phase: string }) {
    const { t } = useTranslation('soundlibrary');
    return <NoticeBox tone="info">{t('live.comesIn', { phase })}</NoticeBox>;
}

const cx = (...c: (string | false | undefined | null)[]) => c.filter(Boolean).join(' ');

/** Onda decorativa (barras), sin colores sueltos: usa el acento con transparencia. */
export function Waveform({ seed, bars = 28, className, active }: { seed: number; bars?: number; className?: string; active?: boolean }) {
    const heights = Array.from({ length: bars }, (_, i) => 20 + ((Math.sin(seed * 13.7 + i * 1.9) + 1) / 2) * 80);
    return (
        <div className={cx('flex items-center gap-[2px] h-full w-full', className)} aria-hidden>
            {heights.map((h, i) => (
                <span key={i} className={cx('flex-1 rounded-full', active ? 'bg-ds-accent' : 'bg-ds-accent/40')} style={{ height: `${h}%` }} />
            ))}
        </div>
    );
}

/**
 * Vista previa de sonido. Panel real: reproduce el archivo (sonido o audio del video). Borrador: genera un tono corto con
 * WebAudio (no hay archivos de verdad). Un solo sonido a la vez.
 */
export function usePreview() {
    const ctxRef = useRef<AudioContext | null>(null);
    const audioRef = useRef<HTMLAudioElement | null>(null);
    const [playing, setPlaying] = useState<number | null>(null);
    const timer = useRef<number | null>(null);

    const stop = useCallback(() => {
        if (timer.current) window.clearTimeout(timer.current);
        if (audioRef.current) { audioRef.current.pause(); audioRef.current = null; }
        setPlaying(null);
    }, []);

    const play = useCallback((id: number, seconds = 1) => {
        if (playing === id) { stop(); return; }
        const real = soundById(id);
        if (real?.fileUrl) {
            stop();
            if (real.type !== 'sound' && real.type !== 'video') return; // imágenes y GIF no suenan
            const audio = new Audio(real.fileUrl);
            audio.volume = 0.6;
            audioRef.current = audio;
            audio.onended = () => { if (audioRef.current === audio) { audioRef.current = null; setPlaying(null); } };
            audio.play().catch(() => setPlaying(null));
            setPlaying(id);
            return;
        }
        try {
            const ctx = ctxRef.current ?? new AudioContext();
            ctxRef.current = ctx;
            const dur = Math.min(Math.max(seconds, 0.4), 1.5);
            const osc = ctx.createOscillator();
            const gain = ctx.createGain();
            osc.type = (['sine', 'triangle', 'square', 'sawtooth'] as OscillatorType[])[id % 4];
            osc.frequency.setValueAtTime(220 + (id % 9) * 70, ctx.currentTime);
            osc.frequency.exponentialRampToValueAtTime(140 + (id % 5) * 90, ctx.currentTime + dur);
            gain.gain.setValueAtTime(0.0001, ctx.currentTime);
            gain.gain.exponentialRampToValueAtTime(0.12, ctx.currentTime + 0.03);
            gain.gain.exponentialRampToValueAtTime(0.0001, ctx.currentTime + dur);
            osc.connect(gain).connect(ctx.destination);
            osc.start();
            osc.stop(ctx.currentTime + dur);
        } catch { /* sin audio en este navegador */ }
        setPlaying(id);
        if (timer.current) window.clearTimeout(timer.current);
        timer.current = window.setTimeout(() => setPlaying(null), Math.min(seconds, 1.5) * 1000);
    }, [playing, stop]);

    useEffect(() => () => { if (timer.current) window.clearTimeout(timer.current); audioRef.current?.pause(); }, []);
    return { playing, play, stop };
}

/** Casilla de filtro tipo «chip» (seleccionada = borde y texto del acento). */
export function Chip({ active, onClick, children }: { active: boolean; onClick: () => void; children: ReactNode }) {
    return (
        <button
            type="button"
            aria-pressed={active}
            onClick={onClick}
            className={cx(
                'px-2.5 py-1 rounded-md border text-xs 3xl:text-sm font-semibold transition-colors',
                active ? 'border-ds-accent bg-ds-accent/10 text-ds-accent-text' : 'border-ds-border text-ds-soft hover:text-ds-text hover:border-ds-faint',
            )}
        >
            {children}
        </button>
    );
}

/** Pestañas internas de una pestaña (Explorar / Mis subidas / Favoritos…). */
export function SubTabs<T extends string>({ items, value, onChange }: { items: { id: T; label: string; count?: number }[]; value: T; onChange: (v: T) => void }) {
    return (
        <div className="flex flex-wrap gap-1 border-b border-ds-border">
            {items.map(i => (
                <button
                    key={i.id}
                    type="button"
                    onClick={() => onChange(i.id)}
                    className={cx(
                        '-mb-px px-4 py-2 text-sm 3xl:text-base font-bold border-b-2 transition-colors',
                        value === i.id ? 'border-ds-accent text-ds-text' : 'border-transparent text-ds-soft hover:text-ds-text',
                    )}
                >
                    {i.label}{i.count !== undefined && <span className="ml-1.5 text-xs text-ds-soft">{i.count}</span>}
                </button>
            ))}
        </div>
    );
}

/** Etiqueta neutra (sin colores): origen, tipo, estado. */
export function Tag({ children, tone }: { children: ReactNode; tone?: 'ok' | 'warn' | 'danger' | 'accent' }) {
    const cls = tone === 'ok' ? 'border-ds-ok/40 text-ds-ok' : tone === 'warn' ? 'border-ds-warn/40 text-ds-warn'
        : tone === 'danger' ? 'border-ds-danger/40 text-ds-danger' : tone === 'accent' ? 'border-ds-accent/40 text-ds-accent-text' : 'border-ds-border text-ds-soft';
    return <span className={cx('inline-flex items-center gap-1 px-1.5 py-0.5 rounded border text-[10px] 3xl:text-xs font-bold uppercase tracking-wide whitespace-nowrap', cls)}>{children}</span>;
}

/** Tarjeta de sonido de la biblioteca (cuadrícula). */
export function SoundCard({ sound, playing, onPlay, fav, onFav, onAdd, takedownHref, onFlag }: {
    sound: LibrarySound; playing: boolean; onPlay: () => void; fav: boolean; onFav: () => void; onAdd: () => void;
    /** F5.1 — enlace al formulario público de retiro (solo en el panel real y para sonidos que no son tuyos). */
    takedownHref?: string;
    /** F5.3 — la bandera abre «Reportar o pedir retiro» (reporte de contenido ofensivo + enlace al formulario de retiro). */
    onFlag?: () => void;
}) {
    const { t } = useTranslation('soundlibrary');
    return (
        <div className="group rounded-lg border border-ds-border bg-ds-surface overflow-hidden hover:border-ds-faint transition-colors flex flex-col">
            <button type="button" onClick={onPlay} className="relative h-24 3xl:h-28 bg-ds-bg px-3 pt-7 pb-3 text-left" aria-label={t('card.play', { name: sound.name })}>
                <div className="absolute top-2 left-2 right-2 flex items-center justify-between gap-2">
                    <span className="flex gap-1"><Tag tone={sound.origin === 'decatron' ? 'accent' : undefined}>{t(`origin.${sound.origin}`)}</Tag>{sound.type !== 'sound' && <Tag>{t(`type.${sound.type}`)}</Tag>}</span>
                    <span className="flex items-center gap-2 text-[11px] 3xl:text-xs text-ds-soft">
                        <span className="inline-flex items-center gap-0.5"><Play className="w-3 h-3" />{fmtCount(sound.plays)}</span>
                        <span>{fmtDuration(sound.duration)}</span>
                    </span>
                </div>
                <Waveform seed={sound.id} active={playing} />
                <span className={cx(
                    'absolute inset-0 m-auto w-10 h-10 rounded-full flex items-center justify-center transition-opacity',
                    playing ? 'opacity-100 bg-ds-accent text-ds-on-accent' : 'opacity-0 group-hover:opacity-100 bg-ds-accent text-ds-on-accent',
                )}>
                    {playing ? <Pause className="w-5 h-5" /> : <Play className="w-5 h-5 ml-0.5" />}
                </span>
            </button>
            <div className="p-3 flex items-start gap-2 flex-1">
                <div className="min-w-0 flex-1">
                    <p className="font-bold text-sm 3xl:text-base text-ds-text truncate" title={sound.name}>{sound.name}</p>
                    <p className="text-xs 3xl:text-sm text-ds-soft truncate">{t('card.by', { author: sound.author })} · {t(`cat.${sound.category}`)}</p>
                    {sound.adult && <span className="mt-1 inline-block"><Tag tone="warn">+18</Tag></span>}
                </div>
                <button type="button" onClick={onFav} aria-pressed={fav} aria-label={t('card.fav')} className={cx('p-1.5 rounded-md border transition-colors', fav ? 'border-ds-accent text-ds-accent-text' : 'border-ds-border text-ds-soft hover:text-ds-text')}>
                    <Heart className={cx('w-4 h-4', fav && 'fill-current')} />
                </button>
                <button type="button" onClick={onAdd} aria-label={t('card.add')} className="p-1.5 rounded-md border border-ds-border text-ds-soft hover:text-ds-text hover:border-ds-accent">
                    <Plus className="w-4 h-4" />
                </button>
                {onFlag ? (
                    <button type="button" onClick={onFlag} title={t('report.flag')} aria-label={t('report.flag')}
                        className="p-1.5 rounded-md border border-ds-border text-ds-soft hover:text-ds-text hover:border-ds-faint">
                        <Flag className="w-4 h-4" />
                    </button>
                ) : takedownHref && (
                    <a href={takedownHref} target="_blank" rel="noopener" title={t('card.takedown')} aria-label={t('card.takedown')}
                        className="p-1.5 rounded-md border border-ds-border text-ds-soft hover:text-ds-text hover:border-ds-faint">
                        <Flag className="w-4 h-4" />
                    </a>
                )}
            </div>
        </div>
    );
}

/** Ventana simple encima de todo (para «Crear», «Agregar a perfiles», «Apelar»). */
export function Dialog({ title, onClose, children, footer, wide }: { title: string; onClose: () => void; children: ReactNode; footer?: ReactNode; wide?: boolean }) {
    useEffect(() => {
        const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') onClose(); };
        window.addEventListener('keydown', onKey);
        return () => window.removeEventListener('keydown', onKey);
    }, [onClose]);
    return (
        <div className="fixed inset-0 z-50 flex items-center justify-center p-4 bg-black/60" onClick={onClose}>
            <div role="dialog" aria-modal="true" aria-label={title} onClick={e => e.stopPropagation()}
                className={cx('w-full max-h-[90vh] overflow-y-auto rounded-xl border border-ds-border bg-ds-surface p-5 3xl:p-6 shadow-2xl', wide ? 'max-w-3xl 3xl:max-w-4xl' : 'max-w-lg 3xl:max-w-xl')}>
                <div className="flex items-start justify-between gap-3 mb-4">
                    <h3 className="text-lg 3xl:text-xl font-black text-ds-text">{title}</h3>
                    <button type="button" onClick={onClose} className="ds-btn ds-btn--ghost ds-btn--sm">✕</button>
                </div>
                <div className="space-y-4">{children}</div>
                {footer && <div className="mt-6 flex flex-wrap justify-end gap-2">{footer}</div>}
            </div>
        </div>
    );
}

/** Barra horizontal simple para estadísticas. */
export function Bar({ value, max }: { value: number; max: number }) {
    return (
        <div className="h-2 rounded-full bg-ds-bg overflow-hidden">
            <div className="h-full rounded-full bg-ds-accent" style={{ width: `${max ? Math.round((value / max) * 100) : 0}%` }} />
        </div>
    );
}
