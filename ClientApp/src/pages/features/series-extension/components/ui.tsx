import { useEffect, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import type { SeriesStatus } from '../types';
import { labelClass } from '../../../../components/overlay-editor/ui';

export { Grid2, Notice } from '../../player-queue-extension/components/ui';

export const area = 'w-full px-3 py-2 border border-ds-border rounded-lg bg-ds-surface text-ds-text text-sm 3xl:text-base focus:outline-none focus:ring-2 focus:ring-ds-accent/40 resize-y';
export const muted = 'text-sm 3xl:text-base text-ds-soft';

export function StatusTag({ status }: { status: SeriesStatus }) {
    const { t } = useTranslation('series');
    const cls = status === 'open' ? 'border-ds-ok/40 text-ds-ok' : status === 'closed' ? 'border-ds-warn/40 text-ds-warn' : 'border-ds-border text-ds-soft';
    return <span className={`inline-flex items-center px-2 py-0.5 rounded text-xs 3xl:text-sm font-bold border whitespace-nowrap ${cls}`}>{t(`status.${status}`)}</span>;
}

/** Botón que pide confirmación en el mismo sitio: el primer clic avisa, el segundo hace. */
export function ConfirmButton({ label, confirm, onConfirm, disabled, className = 'ds-btn ds-btn--secondary ds-btn--sm' }: {
    label: ReactNode; confirm: string; onConfirm: () => void; disabled?: boolean; className?: string;
}) {
    const [armed, setArmed] = useState(false);
    useEffect(() => {
        if (!armed) return;
        const id = window.setTimeout(() => setArmed(false), 5000);
        return () => window.clearTimeout(id);
    }, [armed]);
    return (
        <button type="button" disabled={disabled} className={armed ? 'ds-btn ds-btn--danger ds-btn--sm' : className}
            onClick={() => { if (armed) { setArmed(false); onConfirm(); } else setArmed(true); }}>
            {armed ? confirm : label}
        </button>
    );
}

const pad = (n: number) => String(n).padStart(2, '0');
/** ISO (UTC) → valor de un campo de fecha y hora, en la hora de quien mira. */
const toLocal = (iso: string | null) => {
    if (!iso) return '';
    const d = new Date(iso);
    return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
};

export function DateField({ label, hint, value, onChange }: { label: string; hint?: string; value: string | null; onChange: (v: string | null) => void }) {
    return (
        <label className="block">
            <span className={labelClass}>{label}</span>
            <input type="datetime-local" className={area} value={toLocal(value)} onChange={e => {
                const d = new Date(e.target.value);
                onChange(e.target.value && !Number.isNaN(d.getTime()) ? d.toISOString() : null);
            }} />
            {hint && <span className="block text-xs 3xl:text-sm text-ds-soft mt-1">{hint}</span>}
        </label>
    );
}

export function useDates() {
    const { i18n } = useTranslation();
    return (iso: string | null) => (iso ? new Date(iso).toLocaleString(i18n.language, { dateStyle: 'medium', timeStyle: 'short' }) : '—');
}
