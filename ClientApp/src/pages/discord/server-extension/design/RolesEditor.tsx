import { useState } from 'react';
import { ArrowDown, ArrowUp, GripVertical, Lock, Plus, RotateCcw } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Badge, Button, IconButton } from '../../../../components/ds';
import { RoleDot } from '../RolesTab';
import { RoleDialog } from './ItemDialogs';
import { has, LIMITS, markRole, newKey, placeRole, removeRole, type Design, type DRole } from './model';

export default function RolesEditor({ design, locked, changed, onChange }: { design: Design; locked: Set<string>; changed: Set<string>; onChange: (d: Design) => void }) {
    const { t } = useTranslation('discordmanage');
    const [drag, setDrag] = useState<string | null>(null);
    const [over, setOver] = useState<string | null>(null);
    const [open, setOpen] = useState<{ role: DRole; creating: boolean } | null>(null);
    const last = design.roles.length - 1;
    const first = design.roles.filter(r => locked.has(r.key)).length;
    const end = () => { setDrag(null); setOver(null); };
    const save = (r: DRole) => {
        const roles = [...design.roles];
        if (open!.creating) roles.splice(last, 0, r); // encima de @everyone, como hace Discord
        onChange({ ...design, roles: open!.creating ? roles : roles.map(x => x.key === r.key ? r : x) });
        setOpen(null);
    };
    return (
        <div className="space-y-4">
            <div className="flex flex-wrap items-center gap-3">
                <Button size="sm" icon={<Plus />} disabled={design.roles.length >= LIMITS.roles} onClick={() => setOpen({ creating: true, role: { key: newKey(), name: '', color: null, hoist: false, mentionable: false, permissions: '0', managed: false } })}>{t('design.newRole')}</Button>
                <span className="text-sm text-ds-soft">{t('design.rolesHint')}</span>
            </div>
            <ul className="space-y-1.5 bg-ds-surface rounded-lg p-4 border border-ds-border">
                {design.roles.map((r, i) => {
                    const fixed = locked.has(r.key), everyone = i === last;
                    const movable = !fixed && !everyone && !r.delete;
                    const editable = !fixed && !r.managed && !r.delete;
                    return (
                        <li key={r.key} data-role={r.key} draggable={movable} onDragStart={e => { e.dataTransfer.effectAllowed = 'move'; e.dataTransfer.setData('text/plain', r.key); setDrag(r.key); }} onDragEnd={end}
                            onDragOver={e => { if (drag && !fixed) { e.preventDefault(); if (over !== r.key) setOver(r.key); } }}
                            onDrop={e => { if (!drag) return; e.preventDefault(); const from = design.roles.findIndex(x => x.key === drag); onChange(placeRole(design, drag, from < i ? i - 1 : i, locked)); end(); }}
                            className={`flex items-center gap-2 pl-2 pr-1 py-1 rounded-lg bg-ds-bg border text-sm ${over === r.key ? 'border-ds-accent' : 'border-ds-border'} ${drag === r.key ? 'opacity-40' : ''} ${movable ? 'sm:cursor-grab' : ''}`}>
                            {r.delete ? <span aria-hidden className="hidden sm:block w-4 h-4" /> : movable ? <GripVertical aria-hidden className="hidden sm:block w-4 h-4 text-ds-faint" /> : <Lock className="w-4 h-4 text-ds-faint" aria-label={t(everyone ? 'design.alwaysLast' : 'design.outOfReach')} />}
                            <RoleDot color={r.color} />
                            {editable ? <button type="button" onClick={() => setOpen({ role: r, creating: false })} className="min-w-0 py-1.5 text-left font-semibold text-ds-text truncate hover:text-ds-accent-text">{r.name}</button>
                                : <span className={`min-w-0 py-1.5 font-semibold text-ds-soft truncate ${r.delete ? 'line-through' : ''}`}>{r.name}</span>}
                            <span className="hidden sm:flex gap-1.5">{has(r.permissions, 'ADMINISTRATOR') && <Badge tone="accent">{t('roles.admin')}</Badge>}{r.managed && <Badge>{t('roles.managed')}</Badge>}</span>
                            {r.delete ? <Badge tone="danger">{t('design.toDelete')}</Badge> : !r.id ? <Badge tone="ok">{t('design.new')}</Badge> : changed.has(r.key) ? <Badge tone="warn">{t('design.changed')}</Badge> : null}
                            <span className="ml-auto flex shrink-0">
                                {r.delete && <IconButton size="sm" label={t('design.keep', { name: r.name })} icon={<RotateCcw />} onClick={() => onChange(markRole(design, r.key, false))} />}
                                {movable && <>
                                    <IconButton size="sm" label={t('design.up', { name: r.name })} icon={<ArrowUp />} disabled={i <= first} onClick={() => onChange(placeRole(design, r.key, i - 1, locked))} />
                                    <IconButton size="sm" label={t('design.down', { name: r.name })} icon={<ArrowDown />} disabled={i >= last - 1} onClick={() => onChange(placeRole(design, r.key, i + 1, locked))} />
                                </>}
                            </span>
                        </li>
                    );
                })}
            </ul>
            {first > 0 && <p className="text-xs text-ds-soft">{t('design.lockedNote')}</p>}
            {open && <RoleDialog key={open.role.key} role={open.role} creating={open.creating} everyone={open.role.key === design.roles[last].key} onSave={save} onClose={() => setOpen(null)}
                onRemove={() => { onChange(open.role.id ? markRole(design, open.role.key, true) : removeRole(design, open.role.key)); setOpen(null); }} />}
        </div>
    );
}
