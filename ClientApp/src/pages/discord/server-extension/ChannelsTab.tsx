import { FolderTree, Hash, Lock, Megaphone, MessagesSquare, Mic, Radio } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Alert, Empty } from '../../../components/ds';
import { ConfigCard } from '../../../components/dashboard/config';
import type { ServerOverview } from './types';

export const KIND: Record<number, [typeof Hash, string]> = { 0: [Hash, 'text'], 2: [Mic, 'voice'], 5: [Megaphone, 'news'], 13: [Radio, 'stage'], 15: [MessagesSquare, 'forum'], 16: [MessagesSquare, 'media'] };

export default function ChannelsTab({ data }: { data: ServerOverview }) {
    const { t } = useTranslation('discordmanage');
    const total = data.categories.reduce((n, c) => n + c.channels.length, 0);
    return (
        <div className="space-y-6">
            {!data.bot.isAdmin && <Alert tone="warn">{t('channels.hidden')}</Alert>}
            <p className="text-sm text-ds-soft">{t('channels.total', { channels: total, categories: data.categories.filter(c => c.id).length })}</p>
            {data.categories.length === 0 && <Empty icon={<Hash />} title={t('channels.none')} />}
            <div className="grid grid-cols-1 lg:grid-cols-2 2xl:grid-cols-3 gap-6 items-start">
                {data.categories.map(c => (
                    <ConfigCard key={c.id ?? 'loose'} icon={c.private ? <Lock /> : <FolderTree />} title={c.name ?? t('channels.loose')}
                        hint={c.private ? t('channels.privateCategory') : undefined}>
                        {c.channels.length === 0 && <p className="text-sm text-ds-soft">{t('channels.empty')}</p>}
                        <ul className="space-y-1.5">
                            {c.channels.map(ch => {
                                const [Icon, kind] = KIND[ch.type] ?? [Hash, 'other'];
                                return (
                                    <li key={ch.id} className="flex items-center gap-2 px-3 py-2 rounded-lg bg-ds-bg border border-ds-border text-sm">
                                        <Icon className="w-4 h-4 shrink-0 text-ds-soft" aria-label={t(`channels.kind.${kind}`)} />
                                        <div className="min-w-0 flex-1">
                                            <p className="font-semibold text-ds-text truncate">{ch.name}</p>
                                            {ch.topic && <p className="text-xs text-ds-soft truncate" title={ch.topic}>{ch.topic}</p>}
                                        </div>
                                        {ch.private && <Lock className="w-3.5 h-3.5 shrink-0 text-ds-soft" aria-label={t('channels.private')} />}
                                        <span className="text-xs text-ds-soft shrink-0">{t(`channels.kind.${kind}`)}</span>
                                    </li>
                                );
                            })}
                        </ul>
                    </ConfigCard>
                ))}
            </div>
        </div>
    );
}
