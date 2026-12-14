// Árbol de regalos — compartir (A8a): vista previa de la imagen, formato, «El árbol» o «Mi regalo»,
// Descargar, Compartir imagen (menú del teléfono) y Copiar enlace. Lo usan la página pública y el panel (Promoción).
import { useEffect, useMemo, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import { useTranslation } from 'react-i18next';
import { Check, Download, Link2, Loader2, Share2, X } from 'lucide-react';
import type { PublicTree } from '../../../pages/gift-tree-public/types';
import type { PlacedGift } from '../TreeScene';
import ShareCard, { type ShareMine, type ShareTree } from './ShareCard';
import { SHARE_FORMATS, canShareFiles, downloadBlob, fileName, qrDataUrl, renderPng, shareBlob, type ShareFormat } from './shareImage';

interface Props {
    data: PublicTree;
    onClose: () => void;
    /** Abrir directo en «Mi regalo» con ese regalo. */
    initialMineId?: number | null;
    /** Abrir directo en la imagen resumen (modo recuerdo). */
    initialSummary?: boolean;
}

type Kind = 'tree' | 'summary' | 'mine';

const FORMATS: ShareFormat[] = ['story', 'square', 'wide'];
/** Regalos propios que se pueden mostrar: pagados y no ocultos. */
const SHOWABLE = new Set(['locked', 'unlocked', 'opened']);

export default function ShareDialog({ data, onClose, initialMineId, initialSummary }: Props) {
    const { t } = useTranslation('gifttree');
    const url = `${window.location.origin}/tree/${data.channel}`;
    const host = window.location.host;
    const mineList = useMemo(() => (data.mine ?? []).filter(g => SHOWABLE.has(g.view) && !g.hidden), [data.mine]);
    const [format, setFormat] = useState<ShareFormat>(() => (window.matchMedia?.('(max-width: 767px)').matches ? 'story' : 'square'));
    const over = !!data.summary?.over || data.event.status === 'closed';
    const [mineId, setMineId] = useState<number | null>(() => (initialMineId && mineList.some(g => g.id === initialMineId) ? initialMineId : mineList[0]?.id ?? null));
    const [kind, setKind] = useState<Kind>(() => (initialMineId && mineList.some(g => g.id === initialMineId) ? 'mine' : initialSummary && over ? 'summary' : 'tree'));
    const kinds: Kind[] = ['tree', ...(over ? ['summary' as const] : []), ...(mineList.length ? ['mine' as const] : [])];
    const [qr, setQr] = useState<string | null>(null);
    const [png, setPng] = useState<{ blob: Blob; src: string; key: string } | null>(null);
    const [busy, setBusy] = useState(false);
    const [error, setError] = useState(false);
    const [copied, setCopied] = useState(false);
    const [attempt, setAttempt] = useState(0);
    const cardRef = useRef<HTMLDivElement>(null);
    const shareFiles = useMemo(canShareFiles, []);

    useEffect(() => { qrDataUrl(url).then(setQr).catch(() => setQr('')); }, [url]);
    useEffect(() => {
        const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') onClose(); };
        window.addEventListener('keydown', onKey);
        return () => window.removeEventListener('keydown', onKey);
    }, [onClose]);

    const tree: ShareTree | null = useMemo(() => {
        if (qr == null) return null;
        const ev = data.event;
        const gifts: PlacedGift[] = data.gifts.filter(g => g.slot != null || g.zone === 'room').map((g, i) => ({
            id: g.id, zone: g.zone, slot: g.slot ?? i, kind: g.ornament, size: g.size,
        }));
        // Nunca el nombre real de un anónimo, aunque la genere el streamer o un mod (ellos sí lo ven en la página)
        const shared = data.star?.shared ?? (data.star ? { anonymous: true, display: null, avatar: null } : null);
        const starHolder = ev.starEnabled && shared ? (shared.anonymous ? t('public.anonymous') : (shared.display ?? t('public.anonymous'))) : null;
        return {
            channelDisplay: data.channelDisplay, channelAvatar: data.channelAvatar, year: ev.year,
            scene: ev.scene, tree: ev.treeVariant, gifts,
            star: { enabled: ev.starEnabled, avatarUrl: shared && !shared.anonymous ? shared.avatar : null, holder: starHolder },
            decorations: data.goals.list.filter(g => g.reached).map(g => g.decorationKey),
            sackCount: data.sack.count, giftCount: data.goals.paidGifts,
            goalsReached: data.goals.list.filter(g => g.reached).length,
            people: data.summary?.people ?? 0, over,
            starHolder, link: url.replace(/^https?:\/\//, ''), qr, host,
        };
    }, [data, qr, url, host, t, over]);

    const mineGift = kind === 'mine' ? mineList.find(g => g.id === mineId) ?? null : null;
    const mine: ShareMine | null = mineGift ? { id: mineGift.id, day: mineGift.day, zone: mineGift.zone, ornament: mineGift.ornament, size: mineGift.size } : null;
    // En «Mi regalo» los demás regalos quedan atenuados para que el propio resalte
    const cardTree = useMemo(() => (tree && mine ? { ...tree, gifts: tree.gifts.map(g => ({ ...g, dimmed: g.id !== mine.id })) } : tree), [tree, mine?.id]); // eslint-disable-line react-hooks/exhaustive-deps
    const key = `${format}:${kind}:${mine?.id ?? ''}:${attempt}`;

    // Genera la imagen cada vez que cambia el formato o la variante (la tarjeta ya está dibujada fuera de la pantalla)
    useEffect(() => {
        if (!tree) return;
        let alive = true;
        setBusy(true); setError(false);
        const id = window.setTimeout(async () => {
            try {
                if (!cardRef.current) throw new Error('no card');
                const blob = await renderPng(cardRef.current, SHARE_FORMATS[format]);
                if (!alive) return;
                setPng({ blob, src: URL.createObjectURL(blob), key });
            } catch {
                if (alive) setError(true);
            } finally {
                if (alive) setBusy(false);
            }
        }, 60);
        return () => { alive = false; window.clearTimeout(id); };
    }, [tree, key, format]);

    useEffect(() => () => { if (png) URL.revokeObjectURL(png.src); }, [png]);

    const ready = png?.key === key && !busy;
    const name = fileName([mine ? t('share.fileMine') : kind === 'summary' ? t('share.fileSummary') : t('share.fileTree'), data.channel, data.event.year, t(`share.formatFile.${format}`)]);
    const shareText = mine ? t('share.textMine', { name: data.channelDisplay, url }) : t('share.text', { name: data.channelDisplay, url });

    const copyLink = async () => {
        try { await navigator.clipboard.writeText(url); setCopied(true); window.setTimeout(() => setCopied(false), 2000); } catch { /* sin portapapeles */ }
    };

    const btn = 'inline-flex items-center justify-center gap-2 px-4 py-2.5 rounded-lg text-sm 3xl:text-base font-bold disabled:opacity-50 disabled:cursor-not-allowed';
    const chip = (on: boolean) => `px-3 py-2 rounded-lg border text-sm 3xl:text-base font-semibold text-left transition-colors ${on ? 'border-ds-accent bg-ds-accent/15 text-ds-text' : 'border-ds-border bg-ds-raised text-ds-soft hover:text-ds-text'}`;
    const { w, h } = SHARE_FORMATS[format];

    return (
        <div className="fixed inset-0 z-[120] flex items-center justify-center p-3 sm:p-4 bg-black/70 backdrop-blur-md" onClick={onClose} role="dialog" aria-modal="true" aria-label={t('share.title')}>
            <div className="relative w-full max-w-4xl 3xl:[zoom:1.25] 4xl:[zoom:1.75] max-h-[94vh] 3xl:max-h-[75vh] 4xl:max-h-[53vh] overflow-y-auto rounded-xl border border-ds-border bg-ds-surface text-ds-text p-4 sm:p-6 4xl:p-8" onClick={e => e.stopPropagation()}>
                <button type="button" onClick={onClose} aria-label={t('public.close')} className="absolute top-3 right-3 p-1 rounded text-ds-soft hover:text-ds-text"><X className="w-5 h-5" /></button>
                <h2 className="text-lg 3xl:text-xl 4xl:text-2xl font-black pr-8">{t('share.title')}</h2>
                <p className="mt-1 text-sm 3xl:text-base text-ds-soft">{t('share.description')}</p>

                <div className="mt-4 grid grid-cols-1 md:grid-cols-[minmax(0,1fr)_16rem] 3xl:grid-cols-[minmax(0,1fr)_19rem] gap-4 4xl:gap-6">
                    {/* Vista previa */}
                    <div className="rounded-lg border border-ds-border bg-black/40 flex items-center justify-center p-3 min-h-[16rem]">
                        <div className="relative" style={{ aspectRatio: `${w} / ${h}`, height: format === 'wide' ? 'auto' : 'min(60vh, 40rem)', width: format === 'wide' ? '100%' : 'auto', maxWidth: '100%' }}>
                            {png && <img src={png.src} alt={t('share.previewAlt')} className={`absolute inset-0 w-full h-full object-contain rounded-md transition-opacity ${ready ? 'opacity-100' : 'opacity-40'}`} />}
                            {!ready && !error && (
                                <div className="absolute inset-0 flex flex-col items-center justify-center gap-2 text-sm text-white/90">
                                    <Loader2 className="w-6 h-6 animate-spin" />{t('share.generating')}
                                </div>
                            )}
                            {error && (
                                <div className="absolute inset-0 flex flex-col items-center justify-center gap-3 p-4 text-center text-sm text-ds-danger">
                                    <p>{t('share.error')}</p>
                                    <button type="button" onClick={() => setAttempt(a => a + 1)} className="underline font-bold">{t('share.retry')}</button>
                                </div>
                            )}
                        </div>
                    </div>

                    {/* Opciones */}
                    <div className="space-y-4">
                        {kinds.length > 1 && (
                            <fieldset>
                                <legend className="mb-2 text-xs 3xl:text-sm font-bold uppercase tracking-wider text-ds-soft">{t('share.what')}</legend>
                                <div className={`grid gap-2 ${kinds.length === 3 ? 'grid-cols-3' : 'grid-cols-2'}`}>
                                    {kinds.map(k => (
                                        <button key={k} type="button" aria-pressed={kind === k} onClick={() => setKind(k)} className={chip(kind === k)}>
                                            {t(k === 'tree' ? 'share.variantTree' : k === 'summary' ? 'share.variantSummary' : 'share.variantMine')}
                                        </button>
                                    ))}
                                </div>
                                {kind === 'mine' && mineId != null && mineList.length > 1 && (
                                    <select value={mineId} onChange={e => setMineId(Number(e.target.value))} aria-label={t('share.whichGift')}
                                        className="mt-2 w-full px-3 py-2 rounded-lg border border-ds-border bg-ds-input text-sm text-ds-text">
                                        {mineList.map((g, i) => <option key={g.id} value={g.id}>{t('share.giftOption', { n: i + 1, day: g.day })}</option>)}
                                    </select>
                                )}
                            </fieldset>
                        )}
                        <fieldset>
                            <legend className="mb-2 text-xs 3xl:text-sm font-bold uppercase tracking-wider text-ds-soft">{t('share.format')}</legend>
                            <div className="grid grid-cols-1 gap-2">
                                {FORMATS.map(f => (
                                    <button key={f} type="button" aria-pressed={format === f} onClick={() => setFormat(f)} className={chip(format === f)}>
                                        <span className="block">{t(`share.formats.${f}`)}</span>
                                        <span className="block text-xs font-normal text-ds-soft">{SHARE_FORMATS[f].w}×{SHARE_FORMATS[f].h} · {t(`share.formatsUse.${f}`)}</span>
                                    </button>
                                ))}
                            </div>
                        </fieldset>
                        <div className="grid grid-cols-1 gap-2">
                            {shareFiles && (
                                <button type="button" disabled={!ready} onClick={() => png && shareBlob(png.blob, name, shareText)} className={`${btn} bg-ds-accent hover:bg-ds-accent-hover text-ds-on-accent`}>
                                    <Share2 className="w-4 h-4" />{t('share.shareImage')}
                                </button>
                            )}
                            <button type="button" disabled={!ready} onClick={() => png && downloadBlob(png.blob, name)}
                                className={`${btn} ${shareFiles ? 'border border-ds-border bg-ds-raised hover:border-ds-accent/60' : 'bg-ds-accent hover:bg-ds-accent-hover text-ds-on-accent'}`}>
                                <Download className="w-4 h-4" />{t('share.download')}
                            </button>
                            <button type="button" onClick={copyLink} className={`${btn} border border-ds-border bg-ds-raised hover:border-ds-accent/60`}>
                                {copied ? <Check className="w-4 h-4 text-ds-ok" /> : <Link2 className="w-4 h-4" />}{copied ? t('share.linkCopied') : t('share.copyLink')}
                            </button>
                        </div>
                        {mine && <p className="text-xs 3xl:text-sm text-ds-soft">{t('share.mineNote')}</p>}
                    </div>
                </div>

                {/* La tarjeta a tamaño real, fuera de la pantalla: de aquí sale el PNG */}
                {createPortal(
                    <div aria-hidden style={{ position: 'fixed', left: -100000, top: 0, pointerEvents: 'none' }}>
                        {cardTree && <ShareCard ref={cardRef} format={format} tree={cardTree} mine={mine} summary={kind === 'summary'} />}
                    </div>,
                    document.body,
                )}
            </div>
        </div>
    );
}
