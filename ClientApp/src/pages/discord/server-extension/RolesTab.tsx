import { useState } from 'react';
import { ChevronDown, Shield } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Badge } from '../../../components/ds';
import { ConfigCard } from '../../../components/dashboard/config';
import type { ServerOverview } from './types';

/** El color del rol es un dato de Discord, no del diseño del panel. */
export const RoleDot = ({ color }: { color?: string | null }) => <span aria-hidden className="w-3 h-3 rounded-full shrink-0 border border-ds-border bg-ds-raised" style={color ? { background: color } : undefined} />;

export default function RolesTab({ data, onMembers }: { data: ServerOverview; onMembers: (roleId: string) => void }) {
    const { t } = useTranslation('discordmanage');
    const [open, setOpen] = useState<string | null>(null);
    return (
        <ConfigCard icon={<Shield />} title={t('roles.title', { count: data.roles.length })} hint={t('roles.hint')}>
            <ul className="space-y-1.5">
                {data.roles.map(r => (
                    <li key={r.id} className="rounded-lg bg-ds-bg border border-ds-border">
                        <button type="button" aria-expanded={open === r.id} onClick={() => setOpen(open === r.id ? null : r.id)} className="w-full flex flex-wrap items-center gap-x-3 gap-y-1 px-3 py-2.5 text-left text-sm">
                            <RoleDot color={r.color} />
                            <span className="font-semibold text-ds-text break-words min-w-0">{r.name}</span>
                            {r.admin && <Badge tone="accent">{t('roles.admin')}</Badge>}
                            {r.managed && <Badge>{t('roles.managed')}</Badge>}
                            {r.aboveBot && !r.managed && <Badge tone="warn">{t('roles.aboveBot')}</Badge>}
                            <span className="ml-auto text-xs text-ds-soft">{r.members == null ? '' : t('roles.members', { count: r.members })}</span>
                            <ChevronDown aria-hidden className={`w-4 h-4 text-ds-soft transition-transform ${open === r.id ? 'rotate-180' : ''}`} />
                        </button>
                        {open === r.id && (
                            <div className="px-3 pb-3 pt-2 border-t border-ds-border space-y-3 text-sm">
                                <p className="text-ds-soft">{[t(r.hoist ? 'roles.hoist' : 'roles.noHoist'), t(r.mentionable ? 'roles.mentionable' : 'roles.noMentionable')].join(' · ')}</p>
                                {r.admin && <p className="text-ds-text">{t('roles.adminNote')}</p>}
                                {r.permissions.length === 0 ? <p className="text-ds-soft">{t('roles.noPermissions')}</p> : (
                                    <ul className="flex flex-wrap gap-1.5">{r.permissions.map(p => <li key={p}><Badge>{t(`permissions.${p}`)}</Badge></li>)}</ul>
                                )}
                                {!r.everyone && !!r.members && <button type="button" onClick={() => onMembers(r.id)} className="font-bold text-ds-accent-text hover:underline">{t('roles.seeMembers')} →</button>}
                            </div>
                        )}
                    </li>
                ))}
            </ul>
        </ConfigCard>
    );
}
