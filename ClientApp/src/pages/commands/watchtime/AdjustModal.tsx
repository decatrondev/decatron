import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Alert, Button, Checkbox, Field, Input, Segmented } from '../../../components/ds';
import ModalShell from '../../../components/dashboard/ModalShell';
import api from '../../../services/api';
import { formatDuration } from './config';

const MODES = ['add', 'subtract', 'zero'] as const;
type Mode = typeof MODES[number];
const MAX_SECONDS = 10_000 * 3600;

/** Corregir el tiempo de una persona del ranking: sumar, restar o poner en cero. */
export default function AdjustModal({ person, onClose, onDone }: {
    person: { userId: string; username: string; seconds: number }; onClose: () => void; onDone: () => void;
}) {
    const { t, i18n } = useTranslation('watchtime');
    const [mode, setMode] = useState<Mode>('add');
    const [hours, setHours] = useState('');
    const [minutes, setMinutes] = useState('');
    const [month, setMonth] = useState(false);
    const [reason, setReason] = useState('');
    const [saving, setSaving] = useState(false);
    const [failed, setFailed] = useState(false);

    const seconds = (Math.max(0, parseInt(hours, 10) || 0) * 60 + Math.max(0, parseInt(minutes, 10) || 0)) * 60;
    const after = mode === 'add' ? person.seconds + seconds : mode === 'subtract' ? Math.max(0, person.seconds - seconds) : 0;
    const valid = mode === 'zero' || (seconds > 0 && seconds <= MAX_SECONDS);
    const time = (s: number) => formatDuration(s, 'hours_minutes', i18n.language);

    const save = async () => {
        setSaving(true);
        setFailed(false);
        try {
            await api.post('/watchtime/adjust', { userId: person.userId, mode, seconds: mode === 'zero' ? 0 : seconds, includeMonth: month, reason: reason.trim() });
            onDone();
        } catch {
            setFailed(true);
            setSaving(false);
        }
    };

    return (
        <ModalShell title={t('adjust.title', { name: person.username })} onClose={saving ? undefined : onClose} actions={<>
            <Button variant="secondary" disabled={saving} onClick={onClose}>{t('adjust.cancel')}</Button>
            <Button variant={mode === 'zero' ? 'danger' : 'primary'} loading={saving} disabled={saving || !valid} onClick={save}>{t(`adjust.apply.${mode}`)}</Button>
        </>}>
            <div className="space-y-4 mt-3">
                <Segmented items={MODES.map(id => ({ id, label: t(`adjust.mode.${id}`) }))} value={mode} onChange={id => setMode(id as Mode)} />
                {mode !== 'zero' && (
                    <div className="grid grid-cols-2 gap-3">
                        <Field label={t('adjust.hours')}><Input type="number" min={0} max={10000} inputMode="numeric" value={hours} placeholder="0" onChange={e => setHours(e.target.value)} /></Field>
                        <Field label={t('adjust.minutes')}><Input type="number" min={0} max={59} inputMode="numeric" value={minutes} placeholder="0" onChange={e => setMinutes(e.target.value)} /></Field>
                    </div>
                )}
                {mode !== 'zero' && <Checkbox label={t('adjust.month')} checked={month} onChange={e => setMonth(e.target.checked)} />}
                <Field label={t('adjust.reason')}><Input value={reason} maxLength={200} onChange={e => setReason(e.target.value)} /></Field>
                <p className="text-sm text-ds-soft">{t('adjust.preview')} <span className="text-ds-text font-semibold">{time(person.seconds)} → {time(after)}</span></p>
                {mode !== 'add' && <p className="text-xs text-ds-soft">{t(mode === 'zero' ? 'adjust.zeroNote' : 'adjust.subtractNote')}</p>}
                {failed && <Alert tone="danger">{t('adjust.failed')}</Alert>}
            </div>
        </ModalShell>
    );
}
