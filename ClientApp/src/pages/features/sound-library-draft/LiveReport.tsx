import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ExternalLink } from 'lucide-react';
import api from '../../../services/api';
import { Field, inputClass } from '../../../components/overlay-editor/ui';
import type { LibrarySound } from './data';
import { Dialog, Notice } from './shared';

// F5.3 — «Reportar o pedir retiro» desde la bandera de cada sonido ajeno: reporte de contenido ofensivo (con sesión; el sonido sigue
// visible hasta que decide un admin) y el enlace al formulario público de retiro por derechos de autor.

const REASONS = ['hate', 'sexual', 'violence', 'spam', 'other'] as const;
const DETAIL_MAX = 1000;

export function ReportDialog({ sound, takedownHref, onClose }: { sound: LibrarySound; takedownHref: string; onClose: () => void }) {
    const { t } = useTranslation('soundlibrary');
    const [reason, setReason] = useState<string | null>(null);
    const [detail, setDetail] = useState('');
    const [busy, setBusy] = useState(false);
    const [done, setDone] = useState<null | 'sent' | 'already'>(null);
    const [error, setError] = useState<string | null>(null);

    const send = async () => {
        if (!reason) return;
        setBusy(true); setError(null);
        try {
            const r = await api.post(`/sound-library/sounds/${sound.id}/report`, { reason, detail });
            setDone(r.data.already ? 'already' : 'sent');
        } catch (e: any) { // eslint-disable-line @typescript-eslint/no-explicit-any
            const code = e?.response?.data?.error;
            setError(t(`report.err.${code}`, { defaultValue: t('live.err.unknown') }));
        } finally { setBusy(false); }
    };

    return (
        <Dialog title={t('report.title', { name: sound.name })} onClose={onClose} footer={done ? (
            <button type="button" className="ds-btn ds-btn--primary" onClick={onClose}>{t('report.close')}</button>
        ) : (
            <>
                <button type="button" className="ds-btn ds-btn--secondary" onClick={onClose}>{t('common.cancel')}</button>
                <button type="button" className="ds-btn ds-btn--primary" disabled={!reason || busy} onClick={send}>{t('report.send')}</button>
            </>
        )}>
            {done ? <Notice tone="ok">{t(done === 'sent' ? 'report.sent' : 'report.already')}</Notice> : (
                <>
                    <p className="text-sm 3xl:text-base text-ds-soft">{t('report.desc')}</p>
                    <fieldset className="space-y-2">
                        <legend className="text-sm 3xl:text-base font-semibold text-ds-text mb-2">{t('report.reasonLabel')}</legend>
                        {REASONS.map(r => (
                            <label key={r} className="flex items-center gap-2 text-sm 3xl:text-base text-ds-text cursor-pointer">
                                <input type="radio" name="report-reason" value={r} checked={reason === r} onChange={() => setReason(r)} className="w-4 h-4 accent-[var(--ds-accent)]" />
                                {t(`report.reason.${r}`)}
                            </label>
                        ))}
                    </fieldset>
                    <Field label={t('report.detail')} hint={t('report.detailHint', { max: DETAIL_MAX })}>
                        <textarea className={`${inputClass} min-h-[90px]`} maxLength={DETAIL_MAX} value={detail} onChange={e => setDetail(e.target.value)} />
                    </Field>
                    {error && <Notice tone="danger">{error}</Notice>}
                    <div className="border-t border-ds-border pt-3 text-sm 3xl:text-base text-ds-soft">
                        {t('report.copyright')}{' '}
                        <a href={takedownHref} target="_blank" rel="noopener" className="text-ds-accent-text hover:underline inline-flex items-center gap-1">{t('report.copyrightLink')}<ExternalLink className="w-3 h-3" /></a>
                    </div>
                </>
            )}
        </Dialog>
    );
}
