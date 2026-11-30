import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ArrowDown, ArrowUp, X } from 'lucide-react';
import api from '../../../services/api';
import { Card, Field, Select } from '../../../components/overlay-editor/ui';
import type { CommandsInfo } from './types';

/**
 * {{commands}} del canal (etapa 2, F10): «Automático» usa los comandos del canal con los filtros de Decatron (sin los del Timer, de moderación ni
 * los que solo pueden usar mods); «Elegidos» usa los que marque el streamer, en su orden, hasta el máximo. Se guarda al instante.
 */
export function CommandsCard({ info, onSaved }: { info: CommandsInfo; onSaved: (next: CommandsInfo) => void }) {
    const { t } = useTranslation('promo');
    const [busy, setBusy] = useState(false);
    const [error, setError] = useState<string | null>(null);
    const [adding, setAdding] = useState('');

    const save = async (mode: string, pick: string[]) => {
        setBusy(true); setError(null);
        try {
            const r = await api.put('/promo-panel/commands', { mode, pick });
            onSaved(r.data.commands);
        } catch (e) {
            const code = (e as { response?: { data?: { errors?: string[] } } })?.response?.data?.errors?.[0];
            setError(t(`panel.commands.errors.${code ?? 'unknown'}`, { defaultValue: t('panel.commands.errors.unknown') }));
        }
        setBusy(false);
    };
    const move = (i: number, d: number) => {
        const next = [...info.pick]; const j = i + d;
        if (j < 0 || j >= next.length) return;
        [next[i], next[j]] = [next[j], next[i]];
        void save('pick', next);
    };
    const available = info.options.filter(o => !info.pick.includes(o.name.toLowerCase()));

    return (
        <Card title={t('panel.commands.title')} description={t('panel.commands.description', { v: '{{commands}}', interpolation: { escapeValue: false } })}>
            <div className="space-y-5">
                <Field label={t('panel.commands.mode')}>
                    <div className="max-w-sm">
                        <Select value={info.mode} onChange={v => void save(v, info.pick)} options={[{ value: 'auto', label: t('panel.commands.auto') }, { value: 'pick', label: t('panel.commands.pick') }]} />
                    </div>
                </Field>
                <p className="text-sm 3xl:text-base text-ds-soft">{info.mode === 'auto' ? t('panel.commands.autoHint') : t('panel.commands.pickHint', { max: info.maxPick })}</p>

                {info.mode === 'pick' && (
                    <div className="space-y-3">
                        {info.pick.length === 0 && <p className="text-sm text-ds-soft">{t('panel.commands.pickEmpty')}</p>}
                        <ol className="space-y-2">
                            {info.pick.map((name, i) => {
                                const opt = info.options.find(o => o.name.toLowerCase() === name);
                                return (
                                    <li key={name} className="flex items-center gap-2 rounded-lg border border-ds-border bg-ds-raised/40 px-3 py-2">
                                        <span className="text-ds-faint text-xs w-5">{i + 1}.</span>
                                        <div className="flex-1 min-w-0 flex flex-col sm:flex-row sm:items-center sm:gap-3">
                                            <span className="font-mono text-sm 3xl:text-base text-ds-text truncate">!{opt?.name ?? name}</span>
                                            {!opt && <span className="text-xs text-ds-warn">{t('panel.commands.gone')}</span>}
                                            {opt && !opt.forEveryone && <span className="text-xs text-ds-soft">{t('panel.commands.restricted')}</span>}
                                        </div>
                                        <button className="ds-btn ds-btn--ghost ds-btn--sm" disabled={busy || i === 0} aria-label={t('panel.commands.up')} onClick={() => move(i, -1)}><ArrowUp className="w-4 h-4" /></button>
                                        <button className="ds-btn ds-btn--ghost ds-btn--sm" disabled={busy || i === info.pick.length - 1} aria-label={t('panel.commands.down')} onClick={() => move(i, 1)}><ArrowDown className="w-4 h-4" /></button>
                                        <button className="ds-btn ds-btn--ghost ds-btn--sm" disabled={busy} aria-label={t('panel.commands.remove')} onClick={() => void save('pick', info.pick.filter(n => n !== name))}><X className="w-4 h-4" /></button>
                                    </li>
                                );
                            })}
                        </ol>
                        {info.pick.length < info.maxPick && available.length > 0 && (
                            <div className="flex flex-wrap items-end gap-2">
                                <div className="min-w-[14rem] flex-1 max-w-sm">
                                    <Field label={t('panel.commands.add')}>
                                        <Select value={adding} onChange={setAdding} options={[{ value: '', label: t('panel.commands.choose') }, ...available.map(o => ({ value: o.name.toLowerCase(), label: `!${o.name}` }))]} />
                                    </Field>
                                </div>
                                <button className="ds-btn ds-btn--primary ds-btn--sm" disabled={busy || !adding} onClick={() => { const n = adding; setAdding(''); void save('pick', [...info.pick, n]); }}>{t('panel.commands.addButton')}</button>
                            </div>
                        )}
                    </div>
                )}

                <div className="rounded-lg border border-ds-border bg-ds-raised/40 p-3">
                    <p className="text-xs 3xl:text-sm font-bold uppercase text-ds-soft mb-1">{t('panel.commands.preview')}</p>
                    <p className="font-mono text-sm 3xl:text-base text-ds-text break-words">{info.text || t('panel.commands.previewEmpty')}</p>
                </div>
                {error && <p className="text-sm 3xl:text-base text-ds-danger" role="alert">{error}</p>}
            </div>
        </Card>
    );
}
