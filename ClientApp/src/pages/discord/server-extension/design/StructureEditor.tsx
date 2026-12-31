import { useState, type DragEvent, type ReactNode } from 'react';
import { ArrowDown, ArrowUp, FolderPlus, GripVertical, Lock, Pencil, Plus, RotateCcw } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Badge, Button, IconButton } from '../../../../components/ds';
import { KIND } from '../ChannelsTab';
import { CategoryDialog, ChannelDialog, DeleteCategoryDialog } from './ItemDialogs';
import { accessOf, channelCount, LIMITS, LOOSE, markCategory, markChannel, moveCategory, moveChannel, newKey, nudgeCategory, nudgeChannel, removeCategory, removeChannel, saveChannel, unmarkCategory, type DCategory, type DChannel, type Design } from './model';

type Drag = { kind: 'channel' | 'category'; key: string };
type Open = { kind: 'channel'; item: DChannel; category: string; creating: boolean } | { kind: 'category'; item: DCategory; creating: boolean };

export default function StructureEditor({ design, changed, required, extra, onChange }: { design: Design; changed: Set<string>; required: Set<string>; extra?: ReactNode; onChange: (d: Design) => void }) {
    const { t } = useTranslation('discordmanage');
    const [drag, setDrag] = useState<Drag | null>(null);
    const [over, setOver] = useState<string | null>(null);
    const [open, setOpen] = useState<Open | null>(null);
    const [deleting, setDeleting] = useState<DCategory | null>(null);
    const everyone = design.roles[design.roles.length - 1].key;
    const full = channelCount(design) >= LIMITS.channels;
    const tag = (item: { key: string; id?: string | null; delete?: boolean }) => item.delete ? <Badge tone="danger">{t('design.toDelete')}</Badge> : !item.id ? <Badge tone="ok">{t('design.new')}</Badge> : changed.has(item.key) ? <Badge tone="warn">{t('design.changed')}</Badge> : null;

    const end = () => { setDrag(null); setOver(null); };
    const begin = (d: Drag) => (e: DragEvent) => { e.stopPropagation(); e.dataTransfer.effectAllowed = 'move'; e.dataTransfer.setData('text/plain', d.key); setDrag(d); };
    const allow = (id: string, ok: boolean) => (e: DragEvent) => { if (!ok) return; e.preventDefault(); e.stopPropagation(); if (over !== id) setOver(id); };
    const roomFor = (c: DCategory) => !c.delete && (c.key === LOOSE || c.channels.length < LIMITS.perCategory || c.channels.some(x => x.key === drag?.key));
    const dropOnChannel = (c: DCategory, before: string) => (e: DragEvent) => { if (drag?.kind !== 'channel') return; e.preventDefault(); e.stopPropagation(); onChange(moveChannel(design, drag.key, c.key, before)); end(); };
    const dropOnCategory = (c: DCategory) => (e: DragEvent) => {
        if (!drag) return;
        e.preventDefault();
        onChange(drag.kind === 'channel' ? moveChannel(design, drag.key, c.key, null) : moveCategory(design, drag.key, c.key));
        end();
    };

    return (
        <div className="space-y-4">
            <div className="flex flex-wrap items-center gap-3">
                <Button size="sm" icon={<FolderPlus />} disabled={full} onClick={() => setOpen({ kind: 'category', creating: true, item: { key: newKey(), name: '', overwrites: [], channels: [] } })}>{t('design.newCategory')}</Button>
                {extra}
                <span className="text-sm text-ds-soft">{t('design.dragHint')}</span>
            </div>
            <div className="grid grid-cols-1 lg:grid-cols-2 2xl:grid-cols-3 gap-4 items-start">
                {design.categories.map((c, ci) => {
                    const loose = c.key === LOOSE;
                    return (
                        <section key={c.key} aria-label={loose ? t('channels.loose') : c.name} data-category={c.key}
                            onDragOver={allow(c.key, drag?.kind === 'channel' ? roomFor(c) : drag?.kind === 'category' && !loose)} onDrop={dropOnCategory(c)}
                            className={`bg-ds-surface rounded-lg p-4 border transition-colors ${over === c.key ? 'border-ds-accent' : 'border-ds-border'} ${drag?.key === c.key ? 'opacity-40' : ''}`}>
                            <header className="flex items-center gap-2 mb-3">
                                {!loose && !c.delete && <span draggable onDragStart={begin({ kind: 'category', key: c.key })} onDragEnd={end} title={t('design.drag')} className="hidden sm:block cursor-grab text-ds-faint"><GripVertical className="w-4 h-4" /></span>}
                                <h3 className={`font-black truncate min-w-0 ${c.delete ? 'line-through text-ds-soft' : 'text-ds-text'}`}>{loose ? t('channels.loose') : c.name}</h3>
                                {!loose && accessOf(c.overwrites, everyone, null) === 'private' && <Lock className="w-3.5 h-3.5 shrink-0 text-ds-soft" aria-label={t('channels.privateCategory')} />}
                                {!loose && tag(c)}
                                <span className="ml-auto flex shrink-0">
                                    {c.delete && <IconButton size="sm" label={t('design.keep', { name: c.name })} icon={<RotateCcw />} onClick={() => onChange(unmarkCategory(design, c.key))} />}
                                    {!loose && !c.delete && <>
                                        <IconButton size="sm" label={t('design.up', { name: c.name })} icon={<ArrowUp />} disabled={ci <= 1} onClick={() => onChange(nudgeCategory(design, c.key, -1))} />
                                        <IconButton size="sm" label={t('design.down', { name: c.name })} icon={<ArrowDown />} disabled={ci === design.categories.length - 1} onClick={() => onChange(nudgeCategory(design, c.key, 1))} />
                                        <IconButton size="sm" label={t('design.edit', { name: c.name })} icon={<Pencil />} onClick={() => setOpen({ kind: 'category', item: c, creating: false })} />
                                    </>}
                                </span>
                            </header>
                            {c.delete && c.channels.some(x => !x.delete) && <p className="mb-3 text-sm text-ds-soft">{t('design.releases')}</p>}
                            <ul className="space-y-1.5">
                                {c.channels.map((ch, i) => {
                                    const [Icon, kind] = KIND[ch.type] ?? KIND[0];
                                    return (
                                        <li key={ch.key} data-channel={ch.key} draggable={!ch.delete} onDragStart={begin({ kind: 'channel', key: ch.key })} onDragEnd={end}
                                            onDragOver={allow(ch.key, drag?.kind === 'channel' && roomFor(c))} onDrop={dropOnChannel(c, ch.key)}
                                            className={`flex items-center gap-2 pl-2 pr-1 py-1 rounded-lg bg-ds-bg border text-sm ${ch.delete ? '' : 'sm:cursor-grab'} ${over === ch.key ? 'border-ds-accent' : 'border-ds-border'} ${drag?.key === ch.key ? 'opacity-40' : ''}`}>
                                            <Icon className="w-4 h-4 shrink-0 text-ds-soft" aria-label={t(`channels.kind.${kind}`)} />
                                            {ch.delete ? <span className="min-w-0 flex-1 py-1.5 font-semibold text-ds-soft line-through truncate">{ch.name}</span> : <button type="button" onClick={() => setOpen({ kind: 'channel', item: ch, category: c.key, creating: false })} className="min-w-0 flex-1 text-left py-1.5 font-semibold text-ds-text truncate hover:text-ds-accent-text">{ch.name}</button>}
                                            {accessOf(ch.sync ? c.overwrites : ch.overwrites, everyone, ch.type) === 'private' && <Lock className="w-3.5 h-3.5 shrink-0 text-ds-soft" aria-label={t('channels.private')} />}
                                            {tag(ch)}
                                            {ch.delete ? <IconButton size="sm" label={t('design.keep', { name: ch.name })} icon={<RotateCcw />} onClick={() => onChange(markChannel(design, ch.key, false))} /> : <span className="flex shrink-0">
                                                <IconButton size="sm" label={t('design.up', { name: ch.name })} icon={<ArrowUp />} disabled={i === 0} onClick={() => onChange(nudgeChannel(design, c.key, ch.key, -1))} />
                                                <IconButton size="sm" label={t('design.down', { name: ch.name })} icon={<ArrowDown />} disabled={i === c.channels.length - 1} onClick={() => onChange(nudgeChannel(design, c.key, ch.key, 1))} />
                                            </span>}
                                        </li>
                                    );
                                })}
                            </ul>
                            <button type="button" disabled={full || c.delete || (!loose && c.channels.length >= LIMITS.perCategory)}
                                onClick={() => setOpen({ kind: 'channel', category: c.key, creating: true, item: { key: newKey(), name: '', type: 0, topic: null, slowmode: 0, sync: !loose, overwrites: [] } })}
                                className="mt-2 w-full flex items-center justify-center gap-2 px-3 py-2 rounded-lg border border-dashed border-ds-border text-sm font-semibold text-ds-soft hover:text-ds-text hover:border-ds-accent disabled:opacity-40"><Plus className="w-4 h-4" />{t('design.newChannel')}</button>
                        </section>
                    );
                })}
            </div>
            {open?.kind === 'channel' && <ChannelDialog key={open.item.key} design={design} channel={open.item} category={open.category} creating={open.creating} required={required.has(open.item.key)} onClose={() => setOpen(null)}
                onSave={(ch, cat) => { onChange(saveChannel(design, cat, ch)); setOpen(null); }} onRemove={() => { onChange(open.item.id ? markChannel(design, open.item.key, true) : removeChannel(design, open.item.key)); setOpen(null); }} />}
            {open?.kind === 'category' && <CategoryDialog key={open.item.key} design={design} category={open.item} creating={open.creating} onClose={() => setOpen(null)}
                onSave={c => { onChange({ ...design, categories: open.creating ? [...design.categories, c] : design.categories.map(x => x.key === c.key ? c : x) }); setOpen(null); }}
                onRemove={() => {
                    setOpen(null);
                    if (!open.item.id) onChange(removeCategory(design, open.item.key));
                    else if (open.item.channels.some(x => !x.delete)) setDeleting(open.item);
                    else onChange(markCategory(design, open.item.key, false, required));
                }} />}
            {deleting && <DeleteCategoryDialog category={deleting} onClose={() => setDeleting(null)} onConfirm={all => { onChange(markCategory(design, deleting.key, all, required)); setDeleting(null); }} />}
        </div>
    );
}
