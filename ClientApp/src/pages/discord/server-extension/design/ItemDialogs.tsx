import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Alert, Button, Checkbox, Field, Input, Segmented, Select, Textarea } from '../../../../components/ds';
import { ToggleRow } from '../../../../components/dashboard/config';
import Dialog from '../Dialog';
import OverwritesEditor from './OverwritesEditor';
import { has, isVoice, LIMITS, LOOSE, ROLE_GROUPS, setBit, type DCategory, type DChannel, type Design, type DRole } from './model';

const SLOW = [0, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600, 7200, 21600];
const nameError = (name: string) => !name.trim();

/** Botones de la ventana. Lo que ya existe en Discord no se quita: se marca para borrar. */
function useActions(item: { id?: string | null }, creating: boolean, invalid: boolean, onSave: () => void, onClose: () => void, onRemove?: () => void) {
    const { t } = useTranslation('discordmanage');
    return <>
        {!creating && onRemove && <Button variant="danger" onClick={onRemove}>{t(item.id ? 'design.markDelete' : 'design.remove')}</Button>}
        <Button variant="secondary" onClick={onClose}>{t('design.cancel')}</Button>
        <Button disabled={invalid} onClick={onSave}>{t('design.accept')}</Button>
    </>;
}

export function ChannelDialog({ design, channel, category, creating, required, onSave, onRemove, onClose }: {
    design: Design; channel: DChannel; category: string; creating: boolean; required: boolean; onSave: (ch: DChannel, category: string) => void; onRemove: () => void; onClose: () => void;
}) {
    const { t } = useTranslation('discordmanage');
    const [ch, setCh] = useState(channel);
    const [cat, setCat] = useState(category);
    const set = (v: Partial<DChannel>) => setCh({ ...ch, ...v });
    const parent = design.categories.find(c => c.key === cat)!;
    const text = !isVoice(ch.type);
    // Los de texto y anuncios se convierten entre sí; el resto de tipos solo se elige al crear.
    const types = !ch.id ? [0, 2, 5, 13, 15] : ch.type === 0 || ch.type === 5 ? [0, 5] : [ch.type];
    const limit = ch.type >= 15 ? LIMITS.forumTopic : LIMITS.topic;
    const pick = (key: string) => {
        setCat(key);
        if (key === LOOSE && ch.sync) set({ sync: false, overwrites: parent.overwrites });
    };
    const save = () => onSave({ ...ch, name: text ? ch.name.trim().toLowerCase().replace(/\s+/g, '-') : ch.name.trim(), topic: ch.topic?.trim() || null }, cat);
    const actions = useActions(ch, creating, nameError(ch.name), save, onClose, required ? undefined : onRemove);
    return (
        <Dialog wide title={creating ? t('design.newChannel') : t('design.editChannel')} onClose={onClose} actions={actions}>
            <div className="space-y-5">
                {required && <Alert tone="info">{t('design.requiredChannel')}</Alert>}
                <div className="grid grid-cols-1 sm:grid-cols-3 gap-4">
                    <Field label={t('design.name')} hint={text ? t('design.nameHint') : undefined}><Input autoFocus value={ch.name} maxLength={LIMITS.name} onChange={e => set({ name: e.target.value })} /></Field>
                    <Field label={t('design.type')} hint={design.community ? undefined : t('design.needsCommunity')}>
                        <Select value={ch.type} disabled={types.length === 1} onChange={e => set({ type: Number(e.target.value) })}>
                            {types.map(x => <option key={x} value={x} disabled={!design.community && x !== channel.type && [5, 13, 15].includes(x)}>{t(`channels.kind.${KIND[x] ?? 'other'}`)}</option>)}
                        </Select>
                    </Field>
                    <Field label={t('design.category')}><Select value={cat} onChange={e => pick(e.target.value)}>{design.categories.map(c => <option key={c.key} value={c.key} disabled={c.key !== category && (!!c.delete || (c.key !== LOOSE && c.channels.length >= LIMITS.perCategory))}>{c.key === LOOSE ? t('channels.loose') : c.name}</option>)}</Select></Field>
                </div>
                {text && <Field label={t(ch.type === 15 ? 'design.guidelines' : 'design.topic')}><Textarea rows={2} value={ch.topic ?? ''} maxLength={limit} onChange={e => set({ topic: e.target.value })} /></Field>}
                {ch.type !== 5 && <Field label={t('design.slowmode')} hint={t('design.slowmodeHint')}>
                    <Select value={ch.slowmode} onChange={e => set({ slowmode: Number(e.target.value) })}>
                        {[...new Set([...SLOW, ch.slowmode])].sort((a, b) => a - b).map(s => <option key={s} value={s}>{s === 0 ? t('design.off') : s < 60 ? t('design.seconds', { count: s }) : s < 3600 ? t('design.minutes', { count: Math.round(s / 60) }) : t('design.hours', { count: Math.round(s / 3600) })}</option>)}
                    </Select>
                </Field>}
                <div className="space-y-4">
                    <p className="font-semibold text-ds-text">{t('design.permissions')}</p>
                    {cat !== LOOSE && <ToggleRow title={t('design.sync')} description={t('design.syncHint', { name: parent.name })} checked={ch.sync} onChange={v => set({ sync: v, overwrites: v ? [] : parent.overwrites })} />}
                    {!ch.sync && <OverwritesEditor value={ch.overwrites} onChange={overwrites => set({ overwrites })} roles={design.roles} type={ch.type} />}
                </div>
            </div>
        </Dialog>
    );
}
const KIND: Record<number, string> = { 0: 'text', 2: 'voice', 5: 'news', 13: 'stage', 15: 'forum', 16: 'media' };

export function CategoryDialog({ design, category, creating, onSave, onRemove, onClose }: { design: Design; category: DCategory; creating: boolean; onSave: (c: DCategory) => void; onRemove: () => void; onClose: () => void }) {
    const { t } = useTranslation('discordmanage');
    const [c, setC] = useState(category);
    const synced = c.channels.filter(x => x.sync).length;
    const actions = useActions(c, creating, nameError(c.name), () => onSave({ ...c, name: c.name.trim() }), onClose, onRemove);
    return (
        <Dialog wide title={creating ? t('design.newCategory') : t('design.editCategory')} onClose={onClose} actions={actions}>
            <div className="space-y-5">
                <Field label={t('design.name')}><Input autoFocus value={c.name} maxLength={LIMITS.name} onChange={e => setC({ ...c, name: e.target.value })} /></Field>
                <p className="font-semibold text-ds-text">{t('design.permissions')}</p>
                {synced > 0 && <Alert tone="info">{t('design.categoryAffects', { count: synced })}</Alert>}
                <OverwritesEditor value={c.overwrites} onChange={overwrites => setC({ ...c, overwrites })} roles={design.roles} type={null} />
            </div>
        </Dialog>
    );
}

/** Qué pasa con los canales de una categoría que se marca para borrar. */
export function DeleteCategoryDialog({ category, onConfirm, onClose }: { category: DCategory; onConfirm: (withChannels: boolean) => void; onClose: () => void }) {
    const { t } = useTranslation('discordmanage');
    const [mode, setMode] = useState('only');
    return (
        <Dialog title={t('design.deleteCategoryTitle', { name: category.name })} onClose={onClose} actions={<>
            <Button variant="secondary" onClick={onClose}>{t('design.cancel')}</Button>
            <Button variant="danger" onClick={() => onConfirm(mode === 'all')}>{t('design.markDelete')}</Button>
        </>}>
            <div className="space-y-4">
                <Segmented value={mode} onChange={setMode} items={[{ id: 'only', label: t('design.deleteOnly') }, { id: 'all', label: t('design.deleteAll') }]} />
                <p className="text-sm text-ds-soft">{t(mode === 'only' ? 'design.deleteOnlyHint' : 'design.deleteAllHint', { count: category.channels.length })}</p>
            </div>
        </Dialog>
    );
}

export function RoleDialog({ role, everyone, creating, onSave, onRemove, onClose }: { role: DRole; everyone: boolean; creating: boolean; onSave: (r: DRole) => void; onRemove: () => void; onClose: () => void }) {
    const { t } = useTranslation('discordmanage');
    const [r, setR] = useState(role);
    const set = (v: Partial<DRole>) => setR({ ...r, ...v });
    const actions = useActions(r, creating, nameError(r.name), () => onSave({ ...r, name: r.name.trim() }), onClose, everyone ? undefined : onRemove);
    const admin = has(r.permissions, 'ADMINISTRATOR');
    return (
        <Dialog wide title={creating ? t('design.newRole') : everyone ? '@everyone' : t('design.editRole')} onClose={onClose} actions={actions}>
            <div className="space-y-5">
                {everyone ? <Alert tone="info">{t('design.everyoneNote')}</Alert> : <>
                    <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
                        <Field label={t('design.name')}><Input autoFocus value={r.name} maxLength={LIMITS.name} onChange={e => set({ name: e.target.value })} /></Field>
                        <div>
                            <Field label={t('design.color')}><Input type="color" value={r.color ?? '#99aab5'} disabled={!r.color} onChange={e => set({ color: e.target.value })} /></Field>
                            <div className="mt-2"><Checkbox label={t('design.useColor')} checked={!!r.color} onChange={e => set({ color: e.target.checked ? '#99aab5' : null })} /></div>
                        </div>
                    </div>
                    <ToggleRow title={t('design.hoist')} description={t('design.hoistHint')} checked={r.hoist} onChange={hoist => set({ hoist })} />
                    <ToggleRow title={t('design.mentionable')} description={t('design.mentionableHint')} checked={r.mentionable} onChange={mentionable => set({ mentionable })} />
                </>}
                {admin && <Alert tone="warn">{t('design.adminWarning')}</Alert>}
                {ROLE_GROUPS.map(([group, names]) => (
                    <fieldset key={group}>
                        <legend className="font-semibold text-ds-text mb-2">{t(`design.group.${group}`)}</legend>
                        <div className="grid grid-cols-1 sm:grid-cols-2 gap-x-6 gap-y-2">
                            {names.map(p => <Checkbox key={p} label={t(`permissions.${p}`)} checked={has(r.permissions, p)} onChange={e => set({ permissions: setBit(r.permissions, p, e.target.checked) })} />)}
                        </div>
                    </fieldset>
                ))}
            </div>
        </Dialog>
    );
}
