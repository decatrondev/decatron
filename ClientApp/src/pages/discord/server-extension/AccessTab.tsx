import { useState } from 'react';
import { Bot, CheckCircle2, Link2, XCircle } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Alert, Badge, Button } from '../../../components/ds';
import { ConfigCard } from '../../../components/dashboard/config';
import api from '../../../services/api';
import { errorCode, type ServerOverview } from './types';

export default function AccessTab({ data, onChanged }: { data: ServerOverview; onChanged: () => Promise<void> }) {
    const { t } = useTranslation('discordmanage');
    const [saving, setSaving] = useState<string | null>(null);
    const [result, setResult] = useState<{ ok: boolean; code: string } | null>(null);
    const missing = data.bot.permissions.filter(p => !p.ok).length;

    const choose = async (channel: string) => {
        setSaving(channel); setResult(null);
        try {
            await api.put(`/discord/server/${data.guild.id}/primary`, { channel });
            await onChanged();
            setResult({ ok: true, code: channel });
        } catch (e) { setResult({ ok: false, code: errorCode(e) }); }
        finally { setSaving(null); }
    };

    return (
        <div className="grid grid-cols-1 lg:grid-cols-2 gap-6 items-start">
            <ConfigCard icon={<Bot />} title={t('access.botTitle')} hint={data.bot.topRole ? t('access.botRole', { role: data.bot.topRole }) : t('access.botNoRole')}>
                <div className="space-y-4">
                    <Alert tone={missing ? 'warn' : 'ok'}>{data.bot.isAdmin ? t('access.isAdmin') : missing ? t('access.missing', { count: missing }) : t('access.enough')}</Alert>
                    <ul className="space-y-2">
                        {data.bot.permissions.map(p => (
                            <li key={p.name} className="flex items-center gap-2 text-sm text-ds-text">
                                {p.ok ? <CheckCircle2 className="w-4 h-4 text-ds-ok shrink-0" aria-label={t('access.has')} /> : <XCircle className="w-4 h-4 text-ds-danger shrink-0" aria-label={t('access.hasNot')} />}
                                {t(`permissions.${p.name}`)}
                            </li>
                        ))}
                    </ul>
                    <p className="text-xs text-ds-soft">{t('access.hierarchy')}</p>
                </div>
            </ConfigCard>
            <ConfigCard icon={<Link2 />} title={t('access.linksTitle')} hint={t('access.linksHint')}>
                <div className="space-y-4">
                    <ul className="space-y-2">
                        {data.links.map(l => (
                            <li key={l.name} className="flex flex-wrap items-center gap-3 px-3 py-2.5 rounded-lg bg-ds-bg border border-ds-border text-sm">
                                <span className="font-semibold text-ds-text break-all">{l.name}</span>
                                <span className="ml-auto">{l.isPrimary ? <Badge tone="accent">{t('access.primary')}</Badge>
                                    : data.you.isOwner ? <Button size="sm" variant="secondary" loading={saving === l.name} disabled={saving !== null} onClick={() => choose(l.name)}>{t('access.makePrimary')}</Button>
                                        : <Badge>{t('access.secondary')}</Badge>}</span>
                            </li>
                        ))}
                    </ul>
                    {result && <Alert tone={result.ok ? 'ok' : 'danger'}>{result.ok ? t('access.changed', { channel: result.code }) : t(`errors.${result.code}`, { defaultValue: t('errors.unexpected') })}</Alert>}
                    {!data.you.isOwner && data.links.length > 1 && <p className="text-xs text-ds-soft">{t('access.onlyOwner')}</p>}
                </div>
            </ConfigCard>
        </div>
    );
}
