import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ArrowLeft, ArrowRight, Loader2, Palette, Trash2, X } from 'lucide-react';
import api from '../../services/api';
import TreeScene, { type PlacedGift } from '../../components/gift-tree/TreeScene';
import Ornament from '../../components/gift-tree/Ornament';
import GiftBox from '../../components/gift-tree/GiftBox';
import FormattedMessage from '../../components/gift-tree/FormattedMessage';
import DrawingEditor, { renderDrawing, type DrawOp } from '../../components/gift-tree/DrawingEditor';
import { ORNAMENTS as ORN_LIST, WRAPS as WRAP_LIST, type GiftSize, type Zone } from '../../components/gift-tree/art';

const ORNAMENTS: readonly string[] = ORN_LIST;
const WRAPS: readonly string[] = WRAP_LIST;
import type { PublicTree } from './types';

// Árbol de regalos A4c: el modal para regalar. En PC todo en una pantalla; en el móvil por pasos.
// Lo escrito se guarda en el navegador (borrador local) hasta que el pago sale bien.

type PickZone = 'tree' | 'under' | 'room';
type Provider = 'paypal' | 'mercadopago';

interface Draft {
    zone: PickZone;
    slot: number | null;
    ornament: string;
    day: number;
    message: string;
    anonymous: boolean;
    email: string;
    amount: string;
    provider: Provider;
    drawing: DrawOp[];
}

const MAX_MESSAGE = 500;
const STEPS = ['place', 'ornament', 'message', 'pay'] as const;
type Step = typeof STEPS[number];

const draftKey = (channel: string) => `gifttree-draft:${channel.toLowerCase()}`;
export const pendingKey = (channel: string) => `gifttree-pending:${channel.toLowerCase()}`;

function loadDraft(channel: string): Partial<Draft> {
    try { return JSON.parse(localStorage.getItem(draftKey(channel)) || '{}'); } catch { return {}; }
}

export function sizeFor(data: PublicTree, amount: number): GiftSize {
    const usd = amount * (data.event.rateToUsd ?? 0);
    const ev = data.event;
    return usd >= ev.sizeGiantUsd ? 'giant' : usd >= ev.sizeLargeUsd ? 'large' : usd >= ev.sizeMediumUsd ? 'medium' : 'small';
}

interface Props {
    data: PublicTree;
    initial: { zone: Zone; slot: number } | null;
    onClose: () => void;
    onPaid: (info: { stoleStar: boolean }) => void;
}

export default function GiftModal({ data, initial, onClose, onPaid }: Props) {
    const { t, i18n } = useTranslation('gifttree');
    const ev = data.event;
    const zeroDecimals = ['CLP', 'COP', 'PYG', 'JPY'].includes(ev.currency);
    const providers: Provider[] = [...(data.payments.mercadoPago ? ['mercadopago' as const] : []), ...(data.payments.paypal ? ['paypal' as const] : [])];

    const [d, setD] = useState<Draft>(() => {
        const saved = loadDraft(data.channel);
        const zone: PickZone = initial && initial.zone !== 'sack' ? (initial.zone as PickZone) : (saved.zone ?? 'tree');
        return {
            zone,
            slot: initial ? initial.slot : (saved.slot ?? null),
            ornament: saved.ornament ?? (zone === 'tree' ? ORNAMENTS[0] : WRAPS[0]),
            day: saved.day && saved.day >= ev.firstDay && saved.day <= ev.lastDay ? saved.day : Math.min(Math.max(ev.currentDay, ev.firstDay), ev.lastDay),
            message: saved.message ?? '',
            anonymous: data.settings.allowAnonymous ? (saved.anonymous ?? false) : false,
            email: data.settings.allowEmailNotify ? (saved.email ?? data.me?.email ?? '') : '',
            amount: saved.amount ?? (ev.minAmount != null ? String(ev.minAmount) : ''),
            provider: saved.provider && providers.includes(saved.provider) ? saved.provider : providers[0],
            drawing: data.settings.allowDrawings && Array.isArray(saved.drawing) ? saved.drawing : [],
        };
    });
    const [step, setStep] = useState<Step>('place');
    const [busy, setBusy] = useState(false);
    const [error, setError] = useState<string | null>(null);
    const [preview, setPreview] = useState(false);
    const [drawOpen, setDrawOpen] = useState(false);
    const [drawThumb, setDrawThumb] = useState<string | null>(null);
    useEffect(() => {
        let alive = true;
        if (!d.drawing.length) { setDrawThumb(null); return; }
        renderDrawing(d.drawing).then(url => { if (alive) setDrawThumb(url); }).catch(() => { /* sin vista previa */ });
        return () => { alive = false; };
    }, [d.drawing]);

    const set = <K extends keyof Draft>(k: K, v: Draft[K]) => setD(prev => {
        const next = { ...prev, [k]: v };
        if (k === 'zone') {
            next.slot = null;
            const list = v === 'tree' ? ORNAMENTS : WRAPS;
            if (!list.includes(next.ornament)) next.ornament = list[0];
        }
        return next;
    });

    const drawOpenRef = useRef(false);
    drawOpenRef.current = drawOpen;

    // Borrador local
    useEffect(() => { try { localStorage.setItem(draftKey(data.channel), JSON.stringify(d)); } catch { /* sin espacio */ } }, [d, data.channel]);

    useEffect(() => {
        const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape' && !busy && !drawOpenRef.current) onClose(); };
        window.addEventListener('keydown', onKey);
        document.body.style.overflow = 'hidden';
        return () => { window.removeEventListener('keydown', onKey); document.body.style.overflow = ''; };
    }, [onClose, busy]);

    const amountNum = Number((d.amount || '').replace(',', '.'));
    const min = ev.minAmount ?? 0;
    const size = sizeFor(data, Number.isFinite(amountNum) ? amountNum : 0);
    const occupied = d.zone === 'tree' ? data.occupied.tree : d.zone === 'under' ? data.occupied.under : [];
    // El lugar que esta persona apartó al abrir PayPal sale «ocupado» en la página (que se recarga cada 30 s); no es de otro.
    // Sin esto la ventana de PayPal se cerraba sola mientras pedía el código de verificación.
    const [myHold, setMyHold] = useState<string | null>(null);
    const slotTaken = d.slot != null && occupied.includes(d.slot) && myHold !== `${d.zone}:${d.slot}`;
    const emailOk = !d.email.trim() || /^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(d.email.trim());

    const problems = useMemo(() => {
        const p: Partial<Record<Step, string>> = {};
        if (d.zone !== 'room' && (d.slot == null || slotTaken)) p.place = t('modal.pickSlot');
        if (d.message.length > MAX_MESSAGE) p.message = t('modal.messageTooLong');
        if (!emailOk) p.message = t('modal.badEmail');
        if (!Number.isFinite(amountNum) || amountNum <= 0 || amountNum < min) p.pay = t('modal.belowMin', { min: fmt(min) });
        if (!d.provider) p.pay = t('public.noPayments');
        return p;
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [d, slotTaken, emailOk, amountNum, min, t]);
    const ready = Object.keys(problems).length === 0;

    function fmt(v: number) {
        try { return new Intl.NumberFormat(i18n.language, { style: 'currency', currency: ev.currency, maximumFractionDigits: zeroDecimals ? 0 : 2 }).format(v); }
        catch { return `${v} ${ev.currency}`; }
    }

    const body = () => ({
        day: d.day, zone: d.zone, slot: d.zone === 'room' ? null : d.slot, ornamentKey: d.ornament, anonymous: d.anonymous,
        email: d.email.trim() || null, message: d.message.trim() || null, amount: amountNum, provider: d.provider,
    });

    const errorText = useCallback((e: any) => {
        const code = e?.response?.data?.error ?? e?.message;
        const known = ['slot_taken', 'below_minimum', 'too_many_pending', 'message_blocked', 'invalid_email', 'message_too_long', 'event_closed',
            'paypal_unavailable', 'mp_unavailable', 'fx_unavailable', 'login_required', 'payment_mismatch', 'payment_not_completed', 'invalid_slot', 'invalid_day', 'anonymous_disabled', 'email_disabled', 'blocked'];
        return known.includes(code) ? t(`modal.errors.${code}`) : t('public.errorGeneric');
    }, [t]);

    // ── Dibujo: se sube después de crear el regalo y antes de ir al pago. Si falla, el regalo sigue (sin dibujo).
    const drawingRef = useRef(d.drawing);
    drawingRef.current = d.drawing;
    const uploadDrawing = async (giftId: number) => {
        const ops = drawingRef.current;
        if (!data.settings.allowDrawings || !ops.length) return;
        try { await api.put(`/gift-tree/public/${data.channel}/gifts/${giftId}/drawing`, { image: await renderDrawing(ops) }); }
        catch { /* el regalo se puede pagar igual; el dibujo se pierde */ }
    };

    // ── Mercado Pago: se crea el regalo y se va al checkout. La vuelta la atiende la página (?mp_ref=).
    const payMercadoPago = async () => {
        setBusy(true); setError(null);
        try {
            const r = (await api.post(`/gift-tree/public/${data.channel}/gifts`, body())).data;
            await uploadDrawing(r.giftId);
            try { localStorage.setItem(pendingKey(data.channel), JSON.stringify({ giftId: r.giftId, reference: r.reference })); } catch { /* nada */ }
            window.location.href = r.initPoint;
        } catch (e) { setError(errorText(e)); setBusy(false); }
    };

    // ── PayPal: botones del SDK; createOrder crea el regalo, onApprove lo captura.
    const ppRef = useRef<HTMLDivElement>(null);
    const lastError = useRef<any>(null);
    const giftIdRef = useRef<number | null>(null);
    const [sdk, setSdk] = useState<'idle' | 'ready' | 'blocked'>(window.paypal ? 'ready' : 'idle');
    const pp = data.payments.paypal;

    useEffect(() => {
        if (!pp || d.provider !== 'paypal' || window.paypal) { if (window.paypal) setSdk('ready'); return; }
        const id = 'paypal-sdk-gifttree';
        if (document.getElementById(id)) return;
        const s = document.createElement('script');
        s.id = id;
        s.src = `https://www.paypal.com/sdk/js?client-id=${encodeURIComponent(pp.clientId)}&currency=${encodeURIComponent(pp.currency)}&merchant-id=${encodeURIComponent(pp.merchantId)}`;
        s.onload = () => setSdk('ready');
        s.onerror = () => setSdk('blocked');
        document.body.appendChild(s);
    }, [pp, d.provider]);

    // Los botones se dibujan una sola vez por combinación (SDK listo + PayPal elegido + formulario completo), en un
    // contenedor propio que se cierra con close() antes de quitarlo: PayPal falla si le borran el contenedor mientras dibuja.
    // Lo que cambia seguido (el formulario, la recarga de la página cada 30 s) se lee por referencias.
    const latest = useRef(body);
    latest.current = body;
    const cb = useRef({ onPaid, errorText, t, uploadDrawing });
    cb.current = { onPaid, errorText, t, uploadDrawing };
    const showPayPal = sdk === 'ready' && d.provider === 'paypal' && ready;
    useEffect(() => {
        const box = ppRef.current;
        if (!box || !showPayPal || !window.paypal) return;
        const holder = document.createElement('div');
        box.appendChild(holder);
        let instance: { render: (c: HTMLElement) => Promise<void>; close: () => void } | null = null;
        let alive = true;
        try {
            instance = window.paypal.Buttons({
                style: { layout: 'vertical', color: 'gold', shape: 'rect', label: 'pay', height: 45 },
                createOrder: async () => {
                    setError(null); lastError.current = null;
                    try {
                        const req = latest.current();
                        const r = (await api.post(`/gift-tree/public/${data.channel}/gifts`, req)).data;
                        giftIdRef.current = r.giftId;
                        if (req.slot != null) setMyHold(`${req.zone}:${req.slot}`);
                        await cb.current.uploadDrawing(r.giftId);
                        return r.orderId as string;
                    } catch (e) { lastError.current = e; throw e; }
                },
                onApprove: async ({ orderID }) => {
                    setBusy(true);
                    try {
                        const r = (await api.post(`/gift-tree/public/${data.channel}/gifts/${giftIdRef.current}/paypal-capture`, { orderId: orderID })).data;
                        try { localStorage.removeItem(draftKey(data.channel)); } catch { /* nada */ }
                        cb.current.onPaid({ stoleStar: !!r.stoleStar });
                    } catch (e) { setError(cb.current.errorText(e)); setBusy(false); }
                },
                onError: (err: unknown) => {
                    // PayPal cerró su ventana con un error: se anota el motivo (el servidor no lo ve) y se suelta el lugar.
                    const id = giftIdRef.current; giftIdRef.current = null;
                    if (id) {
                        const detail = err instanceof Error ? `${err.name}: ${err.message}` : (() => { try { return JSON.stringify(err); } catch { return String(err); } })();
                        api.post(`/gift-tree/public/${data.channel}/gifts/${id}/payment-failed`, { detail }).catch(() => { /* vence solo en 20 min */ });
                    }
                    setMyHold(null);
                    if (alive) setError(lastError.current ? cb.current.errorText(lastError.current) : cb.current.t('modal.errors.paypal'));
                },
                onCancel: () => {
                    // Cerró la ventana de PayPal: el regalo sin pagar se cancela y suelta el lugar.
                    const id = giftIdRef.current; giftIdRef.current = null;
                    setMyHold(null);
                    if (id) api.delete(`/gift-tree/public/${data.channel}/gifts/${id}`).catch(() => { /* vence solo en 20 min */ });
                },
            });
            Promise.resolve(instance.render(holder)).catch(() => { /* se cerró antes de terminar de dibujar */ });
        } catch { setSdk('blocked'); }
        return () => {
            alive = false;
            try { instance?.close(); } catch { /* ya cerrado */ }
            // Quitar el contenedor después de que PayPal termine de cerrar.
            window.setTimeout(() => holder.remove(), 0);
        };
    }, [showPayPal, data.channel]);

    // ── Escena para elegir lugar
    const sceneGifts: PlacedGift[] = useMemo(() => {
        const list: PlacedGift[] = data.gifts.filter(g => g.slot != null || g.zone === 'room').map((g, i) => ({
            id: g.id, zone: g.zone, slot: g.slot ?? i, kind: g.ornament, size: g.size, dimmed: true,
        }));
        // Lugares apartados por otros (pago en curso): se muestran ocupados con un adorno tenue.
        for (const z of ['tree', 'under'] as const) {
            for (const s of data.occupied[z]) if (!list.some(g => g.zone === z && g.slot === s)) list.push({ id: `h${z}${s}`, zone: z, slot: s, kind: z === 'tree' ? 'ball-silver' : 'wrap-silver', size: 'small', dimmed: true });
        }
        if (d.zone !== 'room' && d.slot != null && !slotTaken) list.push({ id: 'mine', zone: d.zone, slot: d.slot, kind: d.ornament, size, fresh: true });
        if (d.zone === 'room') list.push({ id: 'mine', zone: 'room', slot: list.filter(g => g.zone === 'room').length, kind: d.ornament, size, fresh: true });
        return list;
    }, [data, d.zone, d.slot, d.ornament, size, slotTaken]);

    const dayInfo = data.days.find(x => x.day === d.day);
    const label = 'block text-xs font-bold uppercase tracking-wide text-ds-soft mb-1.5';
    const input = 'w-full rounded-lg border border-pub-border bg-pub-raised px-3 py-2 text-sm 3xl:text-base text-ds-text focus:outline-none focus:border-pub-accent';
    const chip = (on: boolean) => `px-3 py-1.5 rounded-lg border text-sm font-semibold ${on ? 'border-pub-accent bg-pub-accent/15 text-ds-text' : 'border-pub-border text-ds-soft hover:text-ds-text'}`;
    const section = (s: Step) => `${step === s ? 'block' : 'hidden'} lg:block`;
    const idx = STEPS.indexOf(step);

    return (
        <div className="fixed inset-0 z-[100] flex items-stretch sm:items-center justify-center sm:p-4 bg-black/70 backdrop-blur-sm" role="dialog" aria-modal="true" aria-label={t('modal.title')}>
            <div className="relative w-full sm:max-w-3xl lg:max-w-6xl 3xl:max-w-[88rem] sm:rounded-lg border border-pub-border bg-pub-surface flex flex-col max-h-screen sm:max-h-[94vh]">
                <header className="flex items-center gap-3 px-4 sm:px-6 py-3 border-b border-pub-border">
                    <h2 className="text-lg 3xl:text-xl font-black text-ds-text">{t('modal.title')}</h2>
                    <span className="lg:hidden text-xs text-ds-soft">{t('modal.stepOf', { n: idx + 1, total: STEPS.length })} · {t(`modal.steps.${step}`)}</span>
                    {data.testMode && <span className="rounded border border-ds-warn/40 bg-ds-warn/10 px-2 py-0.5 text-xs text-ds-warn">{t('modal.test')}</span>}
                    <button type="button" onClick={onClose} disabled={busy} aria-label={t('public.close')} className="ml-auto p-1 rounded text-ds-soft hover:text-ds-text"><X className="w-5 h-5" /></button>
                </header>

                <div className="flex-1 overflow-y-auto px-4 sm:px-6 py-4 lg:grid lg:grid-cols-[minmax(0,1.15fr)_minmax(0,1fr)] lg:gap-6">
                    {/* 1. Lugar */}
                    <section className={`${section('place')} space-y-3 lg:sticky lg:top-0 lg:self-start`}>
                        <span className={label}>{t('modal.steps.place')}</span>
                        <div className="flex flex-wrap gap-2">
                            {(['tree', 'under', 'room'] as PickZone[]).map(z => (
                                <button key={z} type="button" className={chip(d.zone === z)} onClick={() => set('zone', z)}>{t(`public.zone.${z}`)}</button>
                            ))}
                        </div>
                        <p className="text-xs text-ds-soft">{t(`modal.zoneHint.${d.zone}`)}</p>
                        <div className="rounded-lg border border-pub-border overflow-hidden">
                            <TreeScene scene={ev.scene} tree={ev.treeVariant} gifts={sceneGifts}
                                star={{ enabled: ev.starEnabled, avatarUrl: data.star?.avatar ?? null }}
                                decorations={data.goals.list.filter(g => g.reached).map(g => g.decorationKey)}
                                sackCount={data.sack.count}
                                showSlots={d.zone !== 'room'}
                                selectedSlot={d.zone !== 'room' && d.slot != null ? { zone: d.zone, slot: d.slot } : null}
                                onSlotClick={(z, s) => { if (z === 'tree' || z === 'under') setD(prev => ({ ...prev, zone: z, slot: s, ornament: (z === 'tree' ? ORNAMENTS : WRAPS).includes(prev.ornament) ? prev.ornament : (z === 'tree' ? ORNAMENTS[0] : WRAPS[0]) })); }}
                                labels={{ freeSlot: n => t('public.freeSlot', { n: n + 1 }) }} />
                        </div>
                        {d.zone !== 'room' && <p className={`text-sm ${d.slot != null && !slotTaken ? 'text-pub-accent-hi' : 'text-ds-soft'}`}>
                            {d.slot != null && !slotTaken ? t('public.pickedSlot', { zone: t(`public.zone.${d.zone}`), n: d.slot + 1 }) : slotTaken ? t('modal.errors.slot_taken') : t('modal.pickSlot')}
                        </p>}
                    </section>

                    <div className="space-y-5 lg:mt-0">
                        {/* 2. Adorno y día */}
                        <section className={`${section('ornament')} space-y-4`}>
                            <div>
                                <span className={label}>{d.zone === 'tree' ? t('modal.ornament') : t('modal.wrap')}</span>
                                <div className="grid grid-cols-6 sm:grid-cols-8 lg:grid-cols-6 gap-2">
                                    {(d.zone === 'tree' ? ORNAMENTS : WRAPS).map(k => (
                                        <button key={k} type="button" onClick={() => set('ornament', k)} aria-pressed={d.ornament === k} title={t(`modal.kinds.${k}`)}
                                            className={`aspect-square rounded-lg border p-1.5 ${d.ornament === k ? 'border-pub-accent bg-pub-accent/15' : 'border-pub-border hover:border-pub-accent/50'}`}>
                                            {d.zone === 'tree' ? <Ornament kind={k} still className="w-full h-full" /> : <GiftBox wrap={k} still className="w-full h-full" />}
                                        </button>
                                    ))}
                                </div>
                            </div>
                            <div>
                                <label className={label} htmlFor="gt-day">{t('modal.day')}</label>
                                <select id="gt-day" className={input} value={d.day} onChange={e => set('day', Number(e.target.value))}>
                                    {data.days.map(x => <option key={x.day} value={x.day}>{t('public.dayN', { day: x.day })}{x.unlocked ? ` · ${t('modal.opensNow')}` : ''}</option>)}
                                </select>
                                <p className="mt-1 text-xs text-ds-soft">{dayInfo?.unlocked ? t('modal.dayPast') : t('modal.dayHint', { day: d.day })}</p>
                            </div>
                        </section>

                        {/* 3. Mensaje */}
                        <section className={`${section('message')} space-y-3`}>
                            <div>
                                <div className="flex items-center justify-between">
                                    <label className={label} htmlFor="gt-msg">{t('modal.message')}</label>
                                    <button type="button" className="mb-1.5 text-xs text-pub-accent-hi underline" onClick={() => setPreview(p => !p)}>{preview ? t('modal.edit') : t('modal.preview')}</button>
                                </div>
                                {preview
                                    ? <div className="min-h-[7rem] rounded-lg border border-pub-border bg-pub-raised p-3 text-sm text-ds-text">{d.message.trim() ? <FormattedMessage text={d.message} /> : <span className="text-ds-soft">{t('public.noMessage')}</span>}</div>
                                    : <textarea id="gt-msg" rows={5} className={input} value={d.message} maxLength={MAX_MESSAGE + 50} placeholder={t('modal.messagePlaceholder')} onChange={e => set('message', e.target.value)} />}
                                <div className="mt-1 flex justify-between gap-3 text-xs text-ds-soft">
                                    <span>{t('modal.formatHelp')}</span>
                                    <span className={d.message.length > MAX_MESSAGE ? 'text-ds-danger' : ''}>{d.message.length}/{MAX_MESSAGE}</span>
                                </div>
                                <p className="mt-1 text-xs text-ds-soft">{t('modal.privateUntil')}</p>
                            </div>
                            {data.settings.allowDrawings && (
                                <div>
                                    <span className={label}>{t('drawing.label')}</span>
                                    {drawThumb ? (
                                        <div className="flex items-center gap-3">
                                            <button type="button" onClick={() => setDrawOpen(true)} className="w-36 3xl:w-48 shrink-0 rounded-lg overflow-hidden border border-pub-border bg-white" aria-label={t('drawing.edit')}>
                                                <img src={drawThumb} alt={t('drawing.label')} className="w-full h-auto" />
                                            </button>
                                            <div className="flex flex-col gap-2">
                                                <button type="button" onClick={() => setDrawOpen(true)} className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-lg border border-pub-border text-sm text-ds-text"><Palette className="w-4 h-4" />{t('drawing.edit')}</button>
                                                <button type="button" onClick={() => set('drawing', [])} className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-lg border border-pub-border text-sm text-ds-soft hover:text-ds-text"><Trash2 className="w-4 h-4" />{t('drawing.remove')}</button>
                                            </div>
                                        </div>
                                    ) : (
                                        <button type="button" onClick={() => setDrawOpen(true)} className="inline-flex items-center gap-2 px-3 py-2 rounded-lg border border-dashed border-pub-border text-sm text-ds-text hover:border-pub-accent"><Palette className="w-4 h-4" />{t('drawing.add')}</button>
                                    )}
                                    <p className="mt-1 text-xs text-ds-soft">{t('drawing.reviewHint')}</p>
                                </div>
                            )}
                            {data.settings.allowAnonymous && (
                                <label className="flex items-start gap-2 text-sm text-ds-text cursor-pointer">
                                    <input type="checkbox" className="mt-1" checked={d.anonymous} onChange={e => set('anonymous', e.target.checked)} />
                                    <span>{t('modal.anonymous')}<span className="block text-xs text-ds-soft">{t('modal.anonymousHint')}</span></span>
                                </label>
                            )}
                            {data.settings.allowEmailNotify && (
                                <div>
                                    <label className={label} htmlFor="gt-mail">{t('modal.email')}</label>
                                    <input id="gt-mail" type="email" className={input} value={d.email} placeholder={t('modal.emailPlaceholder')} onChange={e => set('email', e.target.value)} />
                                    <p className="mt-1 text-xs text-ds-soft">{t('modal.emailHint')}</p>
                                </div>
                            )}
                        </section>

                        {/* 4. Monto y pago */}
                        <section className={`${section('pay')} space-y-3`}>
                            <div>
                                <label className={label} htmlFor="gt-amount">{t('modal.amount', { currency: ev.currency })}</label>
                                <div className="flex items-center gap-3">
                                    <input id="gt-amount" inputMode="decimal" className={`${input} max-w-[10rem]`} value={d.amount} onChange={e => set('amount', e.target.value.replace(/[^\d.,]/g, ''))} />
                                    <div className="w-10 h-10 shrink-0">{d.zone === 'tree' ? <Ornament kind={d.ornament} size={size} className="w-full h-full" /> : <GiftBox wrap={d.ornament} size={size} className="w-full h-full" />}</div>
                                    <span className="text-sm text-ds-soft">{t(`public.size.${size}`)}</span>
                                </div>
                                <p className="mt-1 text-xs text-ds-soft">{t('modal.amountHint', { min: fmt(min) })}</p>
                                <p className="mt-1 text-xs text-ds-soft">{t('modal.sizes', {
                                    medium: fmt(Math.ceil(ev.sizeMediumUsd / (ev.rateToUsd || 1))), large: fmt(Math.ceil(ev.sizeLargeUsd / (ev.rateToUsd || 1))), giant: fmt(Math.ceil(ev.sizeGiantUsd / (ev.rateToUsd || 1))),
                                })}</p>
                            </div>
                            {providers.length > 1 && (
                                <div className="flex flex-wrap gap-2">
                                    {providers.map(p => <button key={p} type="button" className={chip(d.provider === p)} onClick={() => set('provider', p)}>{p === 'paypal' ? 'PayPal' : 'Mercado Pago'}</button>)}
                                </div>
                            )}
                            {d.provider === 'mercadopago' && data.payments.mercadoPago && data.payments.mercadoPago.currency !== ev.currency && Number.isFinite(amountNum) && amountNum > 0 && (
                                <p className="text-xs text-ds-soft">{t('modal.mpConvert', { amount: (amountNum * data.payments.mercadoPago.rate).toLocaleString(i18n.language, { maximumFractionDigits: 2 }), currency: data.payments.mercadoPago.currency })}</p>
                            )}
                            {data.testMode && d.provider === 'mercadopago' && <p className="text-xs text-ds-warn">{t('modal.testHint')}</p>}
                            <p className="text-xs text-ds-soft">{t('modal.holdHint')}</p>

                            {error && <p className="text-sm text-ds-danger" role="alert">{error}</p>}
                            {!ready && <ul className="text-xs text-ds-warn list-disc pl-4">{Object.values(problems).map(p => <li key={p}>{p}</li>)}</ul>}

                            {d.provider === 'mercadopago' ? (
                                <button type="button" disabled={!ready || busy} onClick={payMercadoPago}
                                    className="w-full inline-flex items-center justify-center gap-2 px-4 py-3 rounded-lg bg-pub-accent hover:bg-pub-accent-hover text-white font-bold disabled:opacity-50 disabled:cursor-not-allowed">
                                    {busy && <Loader2 className="w-4 h-4 animate-spin" />}{t('modal.payMp', { amount: Number.isFinite(amountNum) ? fmt(amountNum) : '' })}
                                </button>
                            ) : (
                                <>
                                    {sdk === 'blocked' && <p className="text-sm text-ds-warn">{t('modal.paypalBlocked')}</p>}
                                    {busy && <p className="text-sm text-ds-soft inline-flex items-center gap-2"><Loader2 className="w-4 h-4 animate-spin" />{t('modal.processing')}</p>}
                                    <div ref={ppRef} />
                                </>
                            )}
                        </section>
                    </div>
                </div>

                {/* Pasos en el móvil */}
                <footer className="lg:hidden flex items-center justify-between gap-3 px-4 py-3 border-t border-pub-border">
                    <button type="button" disabled={idx === 0} onClick={() => setStep(STEPS[idx - 1])} className="inline-flex items-center gap-1 px-3 py-2 rounded-lg border border-pub-border text-sm text-ds-text disabled:opacity-40"><ArrowLeft className="w-4 h-4" />{t('modal.back')}</button>
                    <div className="flex gap-1.5">{STEPS.map((s, i) => <span key={s} className={`w-2 h-2 rounded-full ${i === idx ? 'bg-pub-accent' : 'bg-pub-border'}`} />)}</div>
                    {idx < STEPS.length - 1
                        ? <button type="button" disabled={!!problems[step]} onClick={() => setStep(STEPS[idx + 1])} className="inline-flex items-center gap-1 px-3 py-2 rounded-lg bg-pub-accent text-white text-sm font-bold disabled:opacity-40">{t('modal.next')}<ArrowRight className="w-4 h-4" /></button>
                        : <span className="w-[5.5rem]" />}
                </footer>
            </div>
            {drawOpen && <DrawingEditor initial={d.drawing} onClose={() => setDrawOpen(false)} onSave={ops => { set('drawing', ops); setDrawOpen(false); }} />}
        </div>
    );
}
