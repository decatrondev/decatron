import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Plus, Trash2 } from 'lucide-react';
import api from '../../../services/api';
import { Card, inputClass } from '../../../components/overlay-editor/ui';
import { usedVariables, type OwnCard, type VariablesInfo } from './types';

interface Row { name: string; value: string }
const toRows = (v: Record<string, string>): Row[] => Object.entries(v).map(([name, value]) => ({ name, value }));

/**
 * Mis variables (etapa 2, F10): nombre → valor que el streamer usa en sus promos como {{nombre}}. Cantidad por plan. Al quitar una que está en uso,
 * avisa en qué promos aparece (en pantalla saldría vacía).
 */
export function VariablesCard({ info, cards, onSaved }: { info: VariablesInfo; cards: OwnCard[]; onSaved: (next: VariablesInfo) => void }) {
    const { t } = useTranslation('promo');
    const [rows, setRows] = useState<Row[]>(() => toRows(info.values));
    const [busy, setBusy] = useState(false);
    const [error, setError] = useState<string | null>(null);
    const [saved, setSaved] = useState(false);
    useEffect(() => { setRows(toRows(info.values)); }, [info.values]);

    const dirty = JSON.stringify(rows) !== JSON.stringify(toRows(info.values));
    const set = (i: number, patch: Partial<Row>) => { setSaved(false); setRows(r => r.map((x, j) => (j === i ? { ...x, ...patch } : x))); };
    const usedBy = (name: string) => cards.filter(c => usedVariables([c.title, c.body]).has(name.toLowerCase()));
    const names = rows.map(r => r.name.trim().toLowerCase());
    // Promos que usan una variable que ya no está en la lista (saldría vacía en OBS).
    const orphans = [...new Set(cards.flatMap(c => [...usedVariables([c.title, c.body])]))].filter(n => !names.includes(n));

    const save = async () => {
        setBusy(true); setError(null); setSaved(false);
        try {
            const variables = Object.fromEntries(rows.filter(r => r.name.trim() || r.value.trim()).map(r => [r.name.trim().toLowerCase(), r.value]));
            const res = await api.put('/promo-panel/variables', { variables });
            onSaved(res.data.variables); setSaved(true);
        } catch (e) {
            const code = (e as { response?: { data?: { errors?: string[] } } })?.response?.data?.errors?.[0];
            setError(t(`panel.variables.errors.${code ?? 'unknown'}`, { defaultValue: t('panel.variables.errors.unknown'), max: info.max }));
        }
        setBusy(false);
    };

    return (
        <Card title={t('panel.variables.title')} description={t('panel.variables.description', { count: Object.keys(info.values).length, max: info.max, example: '{{discord}}', interpolation: { escapeValue: false } })}
            actions={rows.length < info.max ? <button className="ds-btn ds-btn--ghost ds-btn--sm" onClick={() => { setSaved(false); setRows(r => [...r, { name: '', value: '' }]); }}><Plus className="w-4 h-4" />{t('panel.variables.add')}</button> : undefined}>
            <div className="space-y-3">
                {rows.length === 0 && <p className="text-ds-soft">{t('panel.variables.empty')}</p>}
                {rows.map((r, i) => {
                    const users = r.name ? usedBy(r.name) : [];
                    return (
                        <div key={i} className="grid grid-cols-1 sm:grid-cols-[minmax(0,14rem)_minmax(0,1fr)_auto] gap-2 items-start">
                            <div>
                                <div className="flex items-center gap-1">
                                    <span className="text-ds-faint font-mono text-sm">{'{{'}</span>
                                    <input className={`${inputClass} font-mono`} maxLength={24} placeholder={t('panel.variables.namePlaceholder')} aria-label={t('panel.variables.name')}
                                        value={r.name} onChange={e => set(i, { name: e.target.value.toLowerCase().replace(/[^a-z0-9_]/g, '') })} />
                                    <span className="text-ds-faint font-mono text-sm">{'}}'}</span>
                                </div>
                                {users.length > 0 && <p className="text-xs text-ds-soft mt-1">{t('panel.variables.usedIn', { n: users.length })}</p>}
                            </div>
                            <input className={inputClass} maxLength={120} placeholder={t('panel.variables.valuePlaceholder')} aria-label={t('panel.variables.value')} value={r.value} onChange={e => set(i, { value: e.target.value })} />
                            <button className="ds-btn ds-btn--ghost ds-btn--sm" aria-label={t('panel.variables.remove')} onClick={() => { setSaved(false); setRows(rs => rs.filter((_, j) => j !== i)); }}><Trash2 className="w-4 h-4" /></button>
                        </div>
                    );
                })}
                {orphans.length > 0 && <p className="text-sm 3xl:text-base text-ds-warn">{t('panel.variables.orphans', { names: orphans.map(n => `{{${n}}}`).join(', '), interpolation: { escapeValue: false } })}</p>}
                {rows.length >= info.max && <p className="text-sm text-ds-soft">{t('panel.variables.quota', { max: info.max })}</p>}
                {error && <p className="text-sm 3xl:text-base text-ds-danger" role="alert">{error}</p>}
                <div className="flex items-center gap-3">
                    <button className="ds-btn ds-btn--primary ds-btn--sm" disabled={busy || !dirty} onClick={() => void save()}>{t('panel.variables.save')}</button>
                    {saved && !dirty && <span className="text-sm text-ds-ok">{t('panel.variables.saved')}</span>}
                </div>
            </div>
        </Card>
    );
}
