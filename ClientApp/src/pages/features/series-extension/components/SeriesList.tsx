import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Blocks, Plus } from 'lucide-react';
import api from '../../../../services/api';
import { Card, inputClass } from '../../../../components/overlay-editor/ui';
import { errorCode } from '../hooks';
import type { SeriesServer } from '../types';
import { StatusTag, muted, useDates } from './ui';

export default function SeriesList({ server, onOpen, onError }: { server: SeriesServer; onOpen: (id: number, created?: boolean) => void; onError: (code: string) => void }) {
    const { t } = useTranslation('series');
    const date = useDates();
    const [name, setName] = useState('');
    const [busy, setBusy] = useState(false);
    const { limits, series } = server;
    const active = series.filter(s => s.status === 'open' || s.status === 'closed').length;
    const full = series.length >= limits.maxSaved;

    const create = async () => {
        setBusy(true);
        try {
            const { data } = await api.post('/series', { name, maxPlayers: 20, visibility: 'link' });
            setName('');
            onOpen(data.series.id, true);
        } catch (e) { onError(errorCode(e)); }
        finally { setBusy(false); }
    };

    return (
        <div className="space-y-6">
            <Card title={t('list.newTitle')} description={t('list.newDesc')}>
                <form className="flex flex-col sm:flex-row gap-3" onSubmit={e => { e.preventDefault(); create(); }}>
                    <input className={inputClass} value={name} maxLength={60} onChange={e => setName(e.target.value)} placeholder={t('list.namePlaceholder')} aria-label={t('general.name')} disabled={full} />
                    <button type="submit" className="ds-btn ds-btn--primary whitespace-nowrap" disabled={busy || full || name.trim().length < 3}><Plus className="w-4 h-4" />{t('list.create')}</button>
                </form>
                <p className={`mt-3 ${muted}`}>{t('list.usage', { active, maxActive: limits.maxActive, saved: series.length, maxSaved: limits.maxSaved })}</p>
                {full && <p className="mt-2 text-sm 3xl:text-base text-ds-warn">{t('errors.saved_limit')}</p>}
            </Card>

            {series.length === 0 ? <Card><p className={muted}>{t('list.empty')}</p></Card> : (
                <div className="grid grid-cols-1 md:grid-cols-2 gap-4 3xl:gap-6">
                    {series.map(s => (
                        <button key={s.id} type="button" onClick={() => onOpen(s.id)}
                            className="flex flex-col justify-start text-left min-w-0 bg-ds-surface rounded-lg border border-ds-border overflow-hidden hover:border-ds-accent focus:outline-none focus:ring-2 focus:ring-ds-accent/40">
                            <div className={`w-full bg-ds-bg flex items-center justify-center ${s.imageUrl ? 'aspect-video' : 'h-24 3xl:h-32'}`}>
                                {s.imageUrl ? <img src={s.imageUrl} alt="" className="w-full h-full object-cover" /> : <Blocks className="w-10 h-10 3xl:w-14 3xl:h-14 text-ds-faint" />}
                            </div>
                            <div className="w-full p-4 3xl:p-5 space-y-2">
                                <div className="flex items-start justify-between gap-3">
                                    <h3 className="font-bold text-ds-text text-base 3xl:text-lg break-words min-w-0">{s.name}</h3>
                                    <StatusTag status={s.status} />
                                </div>
                                <p className={muted}>{s.packTitle ? `${s.packTitle} · ` : ''}{s.mcVersion ? `Minecraft ${s.mcVersion}` : t('list.noVersion')}{s.loader !== 'vanilla' ? ` · ${t(`loaders.${s.loader}`)}` : ''}</p>
                                <p className={muted}>{t('list.players', { n: s.accepted, max: s.maxPlayers })}{s.startsAt ? ` · ${date(s.startsAt)}` : ''}</p>
                                {s.pending > 0 && <p className="text-sm 3xl:text-base font-bold text-ds-accent-text">{t('list.pending', { count: s.pending })}</p>}
                            </div>
                        </button>
                    ))}
                </div>
            )}
        </div>
    );
}
