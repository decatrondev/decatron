import { useTranslation } from 'react-i18next';
import { KIND } from '../ChannelsTab';
import { RoleDot } from '../RolesTab';
import { accessOf, has, type DCategory, type DChannel, type Design } from './model';
import type { Preview } from './templates';

/** Lo que se añadiría al borrador, con quién ve o escribe en cada categoría. */
export default function ProposalPreview({ design, plan, topics }: { design: Design; plan: Preview; /** Enseña también los temas (revisión de plantillas). */ topics?: boolean }) {
    const { t } = useTranslation('discordmanage');
    const everyone = design.roles[design.roles.length - 1].key;
    const names = new Map([...design.roles, ...plan.roles].map(r => [r.key, r.name]));
    const access = (c: DCategory) => {
        const kind = accessOf(c.overwrites, everyone, null);
        const roles = c.overwrites.filter(o => o.target !== everyone && has(o.allow, kind === 'private' ? 'VIEW_CHANNEL' : 'SEND_MESSAGES')).map(o => names.get(o.target)).filter(Boolean);
        return kind === 'public' ? t('ai.public') : t(`ai.${kind}${roles.length ? '' : 'Nobody'}`, { roles: roles.join(', ') });
    };
    const list = (channels: DChannel[]) => <ul className="mt-1 space-y-1 text-ds-soft">{channels.map(x => { const [Icon, kind] = KIND[x.type] ?? KIND[0]; return <li key={x.key} className="flex items-center gap-2"><Icon className="w-4 h-4 shrink-0" aria-label={t(`channels.kind.${kind}`)} /><span className="break-words min-w-0">{x.name}{topics && x.topic && <span className="block text-xs">{x.topic}</span>}</span></li>; })}</ul>;
    return (
        <div className="grid grid-cols-1 sm:grid-cols-2 gap-5 items-start text-sm" data-preview>
            <div className="space-y-3">
                <h4 className="font-semibold text-ds-text">{t('design.kind.channel')}</h4>
                {!!plan.loose?.length && <div><p className="font-semibold text-ds-text">{t('channels.loose')}</p>{list(plan.loose)}</div>}
                {plan.categories.map(c => (
                    <div key={c.key}>
                        <p className="font-semibold text-ds-text break-words">{c.name}</p>
                        <p className="text-xs text-ds-soft break-words" data-access>{access(c)}</p>
                        {list(c.channels)}
                    </div>
                ))}
            </div>
            <div className="space-y-3">
                <h4 className="font-semibold text-ds-text">{t('design.kind.role')}</h4>
                {plan.roles.length + plan.reused.length === 0 && <p className="text-ds-soft">{t('ai.noRoles')}</p>}
                <ul className="space-y-1 text-ds-soft">
                    {plan.roles.map(r => <li key={r.key} className="flex items-center gap-2"><RoleDot color={r.color} /><span className="break-words min-w-0">{r.name}{has(r.permissions, 'MANAGE_MESSAGES') && ` · ${t('ai.moderates')}`}</span></li>)}
                    {plan.reused.map(r => <li key={r.key} className="flex items-center gap-2"><RoleDot color={r.color} /><span className="break-words min-w-0">{t('templates.reused', { name: r.name })}</span></li>)}
                </ul>
            </div>
        </div>
    );
}
