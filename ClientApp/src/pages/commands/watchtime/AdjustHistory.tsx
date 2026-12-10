import { useEffect, useState } from 'react';
import { History } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { ConfigCard } from '../../../components/dashboard/config';
import api from '../../../services/api';
import { formatDuration } from './config';

interface Entry { username: string; before: number; after: number; reason: string; actorName: string; createdAt: string }

/** Las últimas correcciones del canal. Sin ninguna, no ocupa lugar. */
export default function AdjustHistory({ version }: { version: number }) {
    const { t, i18n } = useTranslation('watchtime');
    const [items, setItems] = useState<Entry[]>([]);

    useEffect(() => {
        let alive = true;
        api.get('/watchtime/adjustments').then(res => { if (alive) setItems(res.data?.items ?? []); }).catch(() => { /* sin historial */ });
        return () => { alive = false; };
    }, [version]);

    if (items.length === 0) return null;
    const time = (s: number) => formatDuration(s, 'hours_minutes', i18n.language);
    return (
        <ConfigCard icon={<History />} title={t('adjust.historyTitle')} hint={t('adjust.historyHint')}>
            <ul className="divide-y divide-ds-border/60 text-sm">
                {items.map((e, i) => (
                    <li key={i} className="py-2 flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1">
                        <div className="min-w-0">
                            <span className="text-ds-text font-semibold break-all">{e.username}</span>{' '}
                            <span className="text-ds-soft tabular-nums">{time(e.before)} → {time(e.after)}</span>
                            {e.reason && <p className="text-ds-soft break-words">{e.reason}</p>}
                        </div>
                        <span className="text-xs text-ds-soft">{e.actorName} · {new Date(e.createdAt).toLocaleString(i18n.language, { dateStyle: 'short', timeStyle: 'short' })}</span>
                    </li>
                ))}
            </ul>
        </ConfigCard>
    );
}
