import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Ban, Check, Eye, EyeOff, X } from 'lucide-react';
import api from '../../services/api';
import type { ModGift } from './types';

// Árbol de regalos — acciones de moderación sobre un regalo (A5b): en el panel de moderación y en el detalle del regalo.

export const btn = 'inline-flex items-center gap-1.5 px-3 py-2 rounded-lg border border-pub-border text-sm font-semibold text-ds-text hover:border-pub-accent/60 disabled:opacity-50';
const btnDanger = 'inline-flex items-center gap-1.5 px-3 py-2 rounded-lg border border-pub-border text-sm font-semibold text-ds-text hover:border-ds-danger/60 disabled:opacity-50';

/** Acciones de moderación sobre un regalo: dibujo, ocultar y bloquear. También se usan en el detalle del regalo. */
export default function ModActions({ channel, gift, onDone }: {
    channel: string;
    gift: Pick<ModGift, 'id' | 'hidden' | 'hasDrawing' | 'drawingStatus'> & { status?: string };
    onDone: () => void;
}) {
    const { t } = useTranslation('gifttree');
    const [busy, setBusy] = useState(false);
    const [blocking, setBlocking] = useState(false);
    const [reason, setReason] = useState('');
    const [hideAll, setHideAll] = useState(true);
    const [error, setError] = useState<string | null>(null);
    const base = `/gift-tree/mod/${encodeURIComponent(channel)}`;

    const run = async (fn: () => Promise<unknown>) => {
        setBusy(true); setError(null);
        try { await fn(); onDone(); }
        catch (e: any) {
            const code = e?.response?.data?.error;
            setError(code === 'cannot_block_owner' ? t('mod.errors.cannotBlockOwner') : code === 'not_reviewable' ? t('mod.errors.drawingChanged') : t('public.errorGeneric'));
        } finally { setBusy(false); }
    };

    return (
        <div className="space-y-2">
            <div className="flex flex-wrap gap-2">
                {gift.hasDrawing && gift.drawingStatus !== 'approved' && (
                    <button type="button" disabled={busy} className={btn} onClick={() => run(() => api.post(`${base}/gifts/${gift.id}/drawing`, { approve: true }))}>
                        <Check className="w-4 h-4" />{t('mod.approveDrawing')}
                    </button>
                )}
                {gift.hasDrawing && gift.drawingStatus !== 'rejected' && (
                    <button type="button" disabled={busy} className={btnDanger} onClick={() => run(() => api.post(`${base}/gifts/${gift.id}/drawing`, { approve: false }))}>
                        <X className="w-4 h-4" />{t('mod.rejectDrawing')}
                    </button>
                )}
                <button type="button" disabled={busy} className={gift.hidden ? btn : btnDanger} onClick={() => run(() => api.post(`${base}/gifts/${gift.id}/hide`, { hidden: !gift.hidden }))}>
                    {gift.hidden ? <><Eye className="w-4 h-4" />{t('mod.unhide')}</> : <><EyeOff className="w-4 h-4" />{t('mod.hide')}</>}
                </button>
                {!blocking && (
                    <button type="button" disabled={busy} className={btnDanger} onClick={() => setBlocking(true)}>
                        <Ban className="w-4 h-4" />{t('mod.block')}
                    </button>
                )}
            </div>
            {blocking && (
                <div className="rounded-lg border border-pub-border bg-pub-raised p-3 space-y-2">
                    <p className="text-sm text-ds-text font-semibold">{t('mod.blockTitle')}</p>
                    <p className="text-xs text-ds-soft">{t('mod.blockHint')}</p>
                    <input value={reason} onChange={e => setReason(e.target.value)} maxLength={300} placeholder={t('mod.blockReason')}
                        className="w-full rounded-lg border border-pub-border bg-pub-surface p-2 text-sm text-ds-text" />
                    <label className="flex items-center gap-2 text-sm text-ds-text">
                        <input type="checkbox" checked={hideAll} onChange={e => setHideAll(e.target.checked)} />{t('mod.blockHideAll')}
                    </label>
                    <p className="text-xs text-ds-soft">{t('mod.blockNoRefund')}</p>
                    <div className="flex gap-2">
                        <button type="button" disabled={busy} className="px-3 py-2 rounded-lg bg-ds-danger-solid text-white text-sm font-bold disabled:opacity-50"
                            onClick={() => run(() => api.post(`${base}/blocks`, { giftId: gift.id, reason, hideExisting: hideAll }))}>{t('mod.blockConfirm')}</button>
                        <button type="button" className="px-3 py-2 rounded-lg border border-pub-border text-sm text-ds-soft" onClick={() => setBlocking(false)}>{t('public.cancel')}</button>
                    </div>
                </div>
            )}
            {error && <p className="text-sm text-ds-danger">{error}</p>}
        </div>
    );
}

