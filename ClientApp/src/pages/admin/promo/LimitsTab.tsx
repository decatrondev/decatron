import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Gauge } from 'lucide-react';
import { Alert, Button, Field, Input, Textarea } from '../../../components/ds';
import { ConfigCard, ToggleRow } from '../../../components/dashboard/config';
import { errorCodes, promoAdminApi } from './api';
import { errorText } from './shared';
import type { PromoLimits } from './types';

/** Nombres sin «!», en minúsculas y sin repetir; acepta una lista JSON o texto separado por comas, espacios o saltos de línea. */
function parseNames(raw: string): string[] {
    let list: string[];
    try { const j = JSON.parse(raw); list = Array.isArray(j) ? j.map(String) : raw.split(/[\s,]+/); } catch { list = raw.split(/[\s,]+/); }
    return [...new Set(list.map(n => n.trim().replace(/^!+/, '').toLowerCase()).filter(Boolean))];
}

export function LimitsTab({ limits, onChanged, notify }: { limits: PromoLimits; onChanged: () => Promise<void>; notify: (ok: boolean, text: string) => void }) {
    const { t } = useTranslation('promo');
    const [v, setV] = useState<PromoLimits>(limits);
    // Lista de exclusión de {{commands}} (F10): se edita como texto («dstart, dpause, so…») y se guarda como lista JSON.
    const [excludedText, setExcludedText] = useState(() => parseNames(limits.commandsExcluded).join(', '));
    const [saving, setSaving] = useState(false);
    const [error, setError] = useState<string | null>(null);

    const save = async () => {
        setSaving(true); setError(null);
        try { await promoAdminApi.updateLimits({ ...v, commandsExcluded: JSON.stringify(parseNames(excludedText)) }); await onChanged(); notify(true, t('admin.toast.saved')); }
        catch (e) { setError(errorText(t, errorCodes(e))); }
        finally { setSaving(false); }
    };

    return (
        <ConfigCard icon={<Gauge />} title={t('admin.limits.title')} hint={t('admin.limits.hint')}>
            <div className="space-y-4 max-w-xl">
                {error && <Alert tone="danger">{error}</Alert>}
                <Field label={t('admin.limits.minGap')} hint={t('admin.limits.minGapHint')}>
                    <Input type="number" min={10} max={3600} value={v.minGapSeconds} onChange={e => setV({ ...v, minGapSeconds: Number(e.target.value) || 0 })} />
                </Field>
                <Field label={t('admin.limits.hourlyCap')} hint={t('admin.limits.hourlyCapHint')}>
                    <Input type="number" min={30} max={3600} value={v.hourlyCapSeconds} onChange={e => setV({ ...v, hourlyCapSeconds: Number(e.target.value) || 0 })} />
                </Field>
                <Field label={t('admin.limits.minDuration')} hint={t('admin.limits.minDurationHint')}>
                    <Input type="number" min={1} max={300} value={v.minDurationSeconds} onChange={e => setV({ ...v, minDurationSeconds: Number(e.target.value) || 0 })} />
                </Field>
                <Field label={t('admin.limits.maxDuration')} hint={t('admin.limits.maxDurationHint')}>
                    <Input type="number" min={1} max={300} value={v.maxDurationSeconds} onChange={e => setV({ ...v, maxDurationSeconds: Number(e.target.value) || 0 })} />
                </Field>
                <Field label={t('admin.limits.minScale')} hint={t('admin.limits.minScaleHint')}>
                    <Input type="number" min={20} max={300} value={v.minScalePercent} onChange={e => setV({ ...v, minScalePercent: Number(e.target.value) || 0 })} />
                </Field>
                <Field label={t('admin.limits.maxScale')} hint={t('admin.limits.maxScaleHint')}>
                    <Input type="number" min={20} max={300} value={v.maxScalePercent} onChange={e => setV({ ...v, maxScalePercent: Number(e.target.value) || 0 })} />
                </Field>
                <Field label={t('admin.limits.maxMargin')} hint={t('admin.limits.maxMarginHint')}>
                    <Input type="number" min={0} max={1000} value={v.maxZoneMargin} onChange={e => setV({ ...v, maxZoneMargin: Number(e.target.value) || 0 })} />
                </Field>
                <ToggleRow title={t('admin.limits.oneAtATime')} description={t('admin.limits.oneAtATimeHint')} checked={v.oneAtATime} onChange={on => setV({ ...v, oneAtATime: on })} />
                <Field label={t('admin.limits.botPerOwn')} hint={t('admin.limits.botPerOwnHint')}>
                    <Input type="number" min={0} max={10} value={v.botPerOwn} onChange={e => setV({ ...v, botPerOwn: Math.max(0, Number(e.target.value) || 0) })} />
                </Field>
                <Field label={t('admin.limits.ownInterval')} hint={t('admin.limits.ownIntervalHint')}>
                    <Input type="number" min={1} max={240} value={v.ownMinIntervalMinutes} onChange={e => setV({ ...v, ownMinIntervalMinutes: Number(e.target.value) || 1 })} />
                </Field>
                <Field label={t('admin.limits.freeMinInterval')} hint={t('admin.limits.freeMinIntervalHint')}>
                    <Input type="number" min={5} max={240} value={v.freeMinIntervalMinutes} onChange={e => setV({ ...v, freeMinIntervalMinutes: Number(e.target.value) || 15 })} />
                </Field>
                <Field label={t('admin.limits.freeMinDuration')} hint={t('admin.limits.freeMinDurationHint')}>
                    <Input type="number" min={3} max={60} value={v.freeMinDurationSeconds} onChange={e => setV({ ...v, freeMinDurationSeconds: Number(e.target.value) || 10 })} />
                </Field>
                <Field label={t('admin.limits.commandsAutoCount', { v: '{{commands}}', interpolation: { escapeValue: false } })} hint={t('admin.limits.commandsAutoCountHint', { v: '{{commands}}', interpolation: { escapeValue: false } })}>
                    <Input type="number" min={1} max={10} value={v.commandsAutoCount} onChange={e => setV({ ...v, commandsAutoCount: Number(e.target.value) || 5 })} />
                </Field>
                <Field label={t('admin.limits.commandsExcluded', { v: '{{commands}}', interpolation: { escapeValue: false } })} hint={t('admin.limits.commandsExcludedHint')}>
                    <Textarea className="font-mono" rows={3} value={excludedText} onChange={e => setExcludedText(e.target.value)} />
                </Field>
                <h4 className="font-bold text-ds-text text-sm 3xl:text-base pt-2">{t('admin.limits.ownTplTitle')}</h4>
                <p className="text-sm 3xl:text-base text-ds-soft -mt-2">{t('admin.limits.ownTplHint')}</p>
                <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
                    <Field label={t('admin.limits.ownTplMaxWidth')}>
                        <Input type="number" min={100} max={3840} value={v.ownTplMaxWidth} onChange={e => setV({ ...v, ownTplMaxWidth: Number(e.target.value) || 1920 })} />
                    </Field>
                    <Field label={t('admin.limits.ownTplMaxHeight')}>
                        <Input type="number" min={40} max={2160} value={v.ownTplMaxHeight} onChange={e => setV({ ...v, ownTplMaxHeight: Number(e.target.value) || 1080 })} />
                    </Field>
                    <Field label={t('admin.limits.ownTplMaxElements')} hint={t('admin.limits.ownTplMaxElementsHint')}>
                        <Input type="number" min={1} max={60} value={v.ownTplMaxElements} onChange={e => setV({ ...v, ownTplMaxElements: Number(e.target.value) || 30 })} />
                    </Field>
                    <Field label={t('admin.limits.ownTplMaxKb')} hint={t('admin.limits.ownTplMaxKbHint')}>
                        <Input type="number" min={8} max={96} value={v.ownTplMaxKb} onChange={e => setV({ ...v, ownTplMaxKb: Number(e.target.value) || 64 })} />
                    </Field>
                </div>
                <h4 className="font-bold text-ds-text text-sm 3xl:text-base pt-2">{t('admin.limits.freeLockTitle')}</h4>
                <p className="text-sm 3xl:text-base text-ds-soft -mt-2">{t('admin.limits.freeLockHint')}</p>
                <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
                    <Field label={t('admin.limits.freeLockCanvas')} hint={t('admin.limits.freeLockCanvasHint')}>
                        <Input type="number" min={10} max={100} value={v.freeLockCanvasPercent} onChange={e => setV({ ...v, freeLockCanvasPercent: Number(e.target.value) || 60 })} />
                    </Field>
                    <Field label={t('admin.limits.freeLockTitlePx')}>
                        <Input type="number" min={6} max={200} value={v.freeLockTitlePx} onChange={e => setV({ ...v, freeLockTitlePx: Number(e.target.value) || 20 })} />
                    </Field>
                    <Field label={t('admin.limits.freeLockQrPx')}>
                        <Input type="number" min={16} max={600} value={v.freeLockQrPx} onChange={e => setV({ ...v, freeLockQrPx: Number(e.target.value) || 64 })} />
                    </Field>
                    <Field label={t('admin.limits.freeLockLinkPx')}>
                        <Input type="number" min={6} max={200} value={v.freeLockLinkPx} onChange={e => setV({ ...v, freeLockLinkPx: Number(e.target.value) || 16 })} />
                    </Field>
                </div>
                <Button loading={saving} onClick={save}>{t('admin.limits.save')}</Button>
            </div>
        </ConfigCard>
    );
}
