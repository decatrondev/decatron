import { useState } from 'react';
import { Check, Minus, Trash2, X } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Field, IconButton, Segmented, Select } from '../../../../components/ds';
import { RoleDot } from '../RolesTab';
import { accessOf, channelPermissions, clean, has, setBit, withAccess, type Access, type DRole, type Overwrite } from './model';

const STATES = [['deny', X, 'text-ds-danger'], ['neutral', Minus, 'text-ds-soft'], ['allow', Check, 'text-ds-ok']] as const;

/** Permisos propios de un canal o categoría (type null). Arriba lo habitual; abajo, rol por rol como en Discord. */
export default function OverwritesEditor({ value, onChange, roles, type }: { value: Overwrite[]; onChange: (v: Overwrite[]) => void; roles: DRole[]; type: number | null }) {
    const { t } = useTranslation('discordmanage');
    const everyone = roles[roles.length - 1].key;
    const [target, setTarget] = useState(everyone);
    const [extra, setExtra] = useState<string[]>([]);
    const shown = [everyone, ...new Set([...value.map(o => o.target), ...extra].filter(k => k !== everyone))];
    const own = value.find(o => o.target === target) ?? { target, allow: '0', deny: '0' };
    const nameOf = (key: string) => key.startsWith('m:') ? t('design.person', { id: key.slice(2) }) : roles.find(r => r.key === key)?.name ?? '—';

    const set = (perm: string, state: string) => {
        const next = { target, allow: setBit(own.allow, perm, state === 'allow'), deny: setBit(own.deny, perm, state === 'deny') };
        if (!extra.includes(target)) setExtra([...extra, target]);
        onChange(clean([...value.filter(o => o.target !== target), next]));
    };
    const remove = (key: string) => { setExtra(extra.filter(k => k !== key)); onChange(value.filter(o => o.target !== key)); setTarget(everyone); };

    return (
        <div className="space-y-4">
            <div>
                <Segmented value={accessOf(value, everyone, type)} onChange={a => onChange(withAccess(value, everyone, type, a as Access))}
                    items={['public', 'readonly', 'private'].map(id => ({ id, label: t(`design.access.${id}`) }))} />
                <p className="text-xs text-ds-soft mt-2">{t(`design.access.${accessOf(value, everyone, type)}Hint`)}</p>
            </div>
            <div className="grid grid-cols-1 sm:grid-cols-[13rem_1fr] gap-4">
                <div className="space-y-2">
                    <ul className="space-y-1">
                        {shown.map(key => (
                            <li key={key} className="flex items-center gap-1">
                                <button type="button" aria-pressed={target === key} onClick={() => setTarget(key)}
                                    className={`flex-1 min-w-0 flex items-center gap-2 px-2.5 py-2 rounded-lg border text-left text-sm ${target === key ? 'border-ds-accent text-ds-text bg-ds-raised' : 'border-ds-border text-ds-soft'}`}>
                                    <RoleDot color={roles.find(r => r.key === key)?.color} /><span className="truncate">{nameOf(key)}</span>
                                </button>
                                {key !== everyone && <IconButton size="sm" label={t('design.removeOverwrite', { name: nameOf(key) })} icon={<Trash2 />} onClick={() => remove(key)} />}
                            </li>
                        ))}
                    </ul>
                    <Field label={t('design.addRole')}>
                        <Select value="" onChange={e => { if (e.target.value) { setExtra([...extra, e.target.value]); setTarget(e.target.value); } }}>
                            <option value="">{t('design.chooseRole')}</option>
                            {roles.filter(r => !shown.includes(r.key)).map(r => <option key={r.key} value={r.key}>{r.name}</option>)}
                        </Select>
                    </Field>
                </div>
                <ul className="max-h-80 overflow-y-auto divide-y divide-ds-border border border-ds-border rounded-lg" aria-label={nameOf(target)}>
                    {channelPermissions(type).map(p => {
                        const now = has(own.deny, p) ? 'deny' : has(own.allow, p) ? 'allow' : 'neutral';
                        return (
                            <li key={p} className="flex items-center justify-between gap-3 px-3 py-2 text-sm text-ds-text">
                                <span>{t(`permissions.${p}`)}</span>
                                <span className="flex shrink-0 rounded-lg border border-ds-border overflow-hidden" role="group" aria-label={t(`permissions.${p}`)}>
                                    {STATES.map(([s, Icon, tone]) => (
                                        <button key={s} type="button" aria-pressed={now === s} aria-label={t(`design.${s}`)} title={t(`design.${s}`)} onClick={() => set(p, s)}
                                            className={`p-1.5 ${now === s ? `bg-ds-raised ${tone}` : 'text-ds-faint opacity-50 hover:opacity-100'}`}><Icon className="w-4 h-4" /></button>
                                    ))}
                                </span>
                            </li>
                        );
                    })}
                </ul>
            </div>
        </div>
    );
}
