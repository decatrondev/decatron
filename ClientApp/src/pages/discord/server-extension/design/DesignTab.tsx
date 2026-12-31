import { useEffect, useMemo, useRef, useState } from 'react';
import { BookmarkPlus, Eraser, History, LayoutTemplate, ListChecks, PencilRuler, Redo2, Send, Sparkles, Trash2, Undo2 } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Alert, Badge, Button, IconButton, Segmented, Spinner } from '../../../../components/ds';
import { ConfigCard } from '../../../../components/dashboard/config';
import Dialog from '../Dialog';
import type { ServerOverview } from '../types';
import { ApplyProgress, HistoryDialog, ReviewDialog } from './ApplyViews';
import AiDialog from './AiDialog';
import { diff, LOOSE, type Change, type Design } from './model';
import RolesEditor from './RolesEditor';
import SaveTemplateDialog from './SaveTemplateDialog';
import StructureEditor from './StructureEditor';
import TemplateDialog from './TemplateDialog';
import { markAll } from './templates';
import { useDraft } from './useDraft';
import { useProposal } from './useProposal';

/** shared: código de una plantilla recibida por enlace que se pidió ver. */
interface Props { data: ServerOverview; onApplied: () => void; shared?: string | null; onShared: (added: boolean) => void }

export default function DesignTab(props: Props) {
    const { data } = props;
    const { t } = useTranslation('discordmanage');
    if (!data.you.canEdit) return <Alert tone="info">{t('design.onlyPrimary')}</Alert>;
    return <Designer key={data.guild.id} {...props} />;
}

function Designer({ data, onApplied, shared, onShared }: Props) {
    const { t, i18n } = useTranslation('discordmanage');
    const d = useDraft(data.guild.id);
    const [view, setView] = useState('structure');
    const [showChanges, setShowChanges] = useState(false);
    const [confirm, setConfirm] = useState(false);
    const [review, setReview] = useState(false);
    const [history, setHistory] = useState(false);
    const [applied, setApplied] = useState<number | null>(null);
    const [templates, setTemplates] = useState(false);
    const [saveTemplate, setSaveTemplate] = useState(false);
    const [askAi, setAskAi] = useState(false);
    const ai = useProposal(data.guild.id, d.settle);
    const [begin, setBegin] = useState<'zero' | 'template' | 'ai' | null>(null);
    const base = d.draft?.base, design = d.design;
    const { draft, change } = d;
    useEffect(() => {
        if (!begin || !draft || !design) return;
        setBegin(null);
        if (JSON.stringify(draft.base) !== JSON.stringify(design)) return; // otra persona ya había empezado: su borrador no se toca
        if (begin === 'zero') change(markAll(design, draft.locked, draft.required)); else if (begin === 'ai') setAskAi(true); else setTemplates(true);
    }, [begin, draft, design, change]);
    // Ver una plantilla recibida necesita un borrador; empezarlo no cambia nada en Discord
    const began = useRef(false), { loading, applying, error, start: startDraft } = d;
    useEffect(() => { if (!shared) began.current = false; }, [shared]);
    useEffect(() => {
        if (!shared || loading || began.current) return;
        if (applying || error) { onShared(false); return; }
        if (!draft) { began.current = true; startDraft(); }
    }, [shared, loading, applying, error, draft, startDraft, onShared]);
    const start = (how: 'zero' | 'template' | 'ai' | null) => { setBegin(how); d.start(); };
    const changes = useMemo(() => base && design ? diff(base, design) : [], [base, design]);
    const changed = useMemo(() => new Set(changes.filter(c => c.key).map(c => c.key)), [changes]);
    const message = (code: string) => t(`design.errors.${code}`, { defaultValue: t(`errors.${code}`, { defaultValue: t('design.errors.unexpected') }) });
    const named = (key?: string) => key && design ? [...design.roles, ...design.categories, ...design.categories.flatMap(c => c.channels)].find(x => x.key === key)?.name : undefined;

    const running = applied ?? d.applying;
    if (running) return <ApplyProgress key={running} guildId={data.guild.id} id={running} onContinue={async () => { await d.load(); setApplied(null); onApplied(); }} />;
    if (d.loading && !review) return <div className="flex justify-center py-16"><Spinner /></div>;
    if (!d.draft || !design) return (
        <div className="space-y-4">
            {d.error && <Alert tone="danger">{message(d.error.code)}</Alert>}
            {d.error ? <Button variant="secondary" onClick={d.load}>{t('retry')}</Button> : (
                <ConfigCard icon={<PencilRuler />} title={t('design.introTitle')}>
                    <div className="space-y-4 max-w-3xl">
                        <p className="text-sm text-ds-soft">{t('design.intro')}</p>
                        <ul className="list-disc pl-5 space-y-1.5 text-sm text-ds-text">{[1, 2, 4, 5, 7, 6, 3].map(n => <li key={n}>{t(`design.intro${n}`)}</li>)}</ul>
                        {!data.bot.isAdmin && <Alert tone="warn">{t('channels.hidden')}</Alert>}
                        <div className="flex flex-wrap gap-3"><Button onClick={() => start(null)}>{t('design.start')}</Button><Button variant="secondary" icon={<LayoutTemplate />} onClick={() => start('template')}>{t('templates.start')}</Button><Button variant="secondary" icon={<Sparkles />} onClick={() => start('ai')}>{t('ai.button')}</Button><Button variant="secondary" icon={<Eraser />} onClick={() => start('zero')}>{t('design.zero')}</Button><Button variant="ghost" icon={<BookmarkPlus />} onClick={() => setSaveTemplate(true)}>{t('templates.save.open')}</Button><Button variant="ghost" icon={<History />} onClick={() => setHistory(true)}>{t('apply.history')}</Button></div>
                    </div>
                </ConfigCard>
            )}
            {history && <HistoryDialog guildId={data.guild.id} onClose={() => setHistory(false)} />}
            {saveTemplate && <SaveTemplateDialog guildId={data.guild.id} draft={null} settle={d.settle} onClose={() => setSaveTemplate(false)} />}
        </div>
    );

    return (
        <div className="space-y-5">
            <Alert tone="info">{t('design.notApplied')}</Alert>
            {d.draft.outdated && <Alert tone="warn"><p className="mb-3">{t('design.outdated')}</p><Button size="sm" variant="secondary" onClick={() => setReview(true)}>{t('apply.bring')}</Button></Alert>}
            {d.state === 'conflict' && <Alert tone="danger" title={t('design.conflictTitle')}><p className="mb-3">{t('design.conflict')}</p><Button size="sm" onClick={d.load}>{t('design.reload')}</Button></Alert>}
            {d.error && <Alert tone="danger"><p className="mb-3">{named(d.error.key) ? `«${named(d.error.key)}»: ` : ''}{message(d.error.code)}</p><Button size="sm" variant="secondary" onClick={d.flush}>{t('retry')}</Button></Alert>}

            <div className="flex flex-wrap items-center gap-3 bg-ds-surface rounded-lg p-3 border border-ds-border">
                <Segmented value={view} onChange={setView} items={[{ id: 'structure', label: t('design.viewChannels') }, { id: 'roles', label: t('design.viewRoles') }]} />
                <span className="flex">
                    <IconButton label={t('design.undo')} icon={<Undo2 />} disabled={!d.canUndo} onClick={d.undo} />
                    <IconButton label={t('design.redo')} icon={<Redo2 />} disabled={!d.canRedo} onClick={d.redo} />
                </span>
                <span role="status" className="text-sm text-ds-soft">{t(`design.state.${d.state}`)}</span>
                <span className="flex flex-wrap gap-2 sm:ml-auto">
                    <Button size="sm" variant="secondary" icon={<ListChecks />} onClick={() => setShowChanges(true)}>{t('design.changes', { count: changes.length })}</Button>
                    <Button size="sm" variant="ghost" icon={<History />} onClick={() => setHistory(true)}>{t('apply.history')}</Button>
                    <Button size="sm" variant="ghost" icon={<Trash2 />} onClick={() => setConfirm(true)}>{t('design.discard')}</Button>
                    <Button size="sm" icon={<Send />} disabled={changes.length === 0} onClick={() => setReview(true)}>{t('apply.button')}</Button>
                </span>
            </div>
            {d.draft.updatedBy && <p className="text-xs text-ds-soft">{t('design.lastSaved', { name: d.draft.updatedBy, date: d.draft.updatedAt ? new Date(d.draft.updatedAt).toLocaleString(i18n.language, { dateStyle: 'medium', timeStyle: 'short' }) : '—' })}</p>}

            {view === 'structure' ? <StructureEditor design={design} changed={changed} required={d.draft.required} extra={<>
                <Button size="sm" variant="secondary" icon={<LayoutTemplate />} onClick={() => setTemplates(true)}>{t('templates.button')}</Button>
                <Button size="sm" variant="secondary" icon={<Sparkles />} onClick={() => setAskAi(true)}>{t('ai.button')}</Button>
                <Button size="sm" variant="secondary" icon={<BookmarkPlus />} onClick={() => setSaveTemplate(true)}>{t('templates.save.open')}</Button>
                <Button size="sm" variant="secondary" icon={<Eraser />} onClick={() => d.change(markAll(design, d.draft!.locked, d.draft!.required))}>{t('design.markAll')}</Button>
            </>} onChange={d.change} /> : <RolesEditor design={design} locked={d.draft.locked} changed={changed} onChange={d.change} />}

            {review && <ReviewDialog guildId={data.guild.id} settle={d.settle} onRebased={d.load} onApplied={id => { setReview(false); setApplied(id); }} onClose={() => setReview(false)} />}
            {(templates || shared) && <TemplateDialog key={shared ?? ''} design={design} guildId={data.guild.id} settle={d.settle} code={shared} onClose={() => { setTemplates(false); if (shared) onShared(false); }} onAdd={next => { d.change(next); setTemplates(false); if (shared) onShared(true); }} />}
            {saveTemplate && <SaveTemplateDialog guildId={data.guild.id} draft={design} settle={d.settle} onClose={() => setSaveTemplate(false)} />}
            {askAi && <AiDialog design={design} ai={ai} onClose={() => setAskAi(false)} onAdd={next => { d.change(next); ai.clear(); setAskAi(false); }} />}
            {history && <HistoryDialog guildId={data.guild.id} onClose={() => setHistory(false)} />}
            {showChanges && <Dialog title={t('design.changesTitle')} onClose={() => setShowChanges(false)}><ChangeList changes={changes} design={design} /></Dialog>}
            {confirm && <Dialog title={t('design.discardTitle')} onClose={() => setConfirm(false)}
                actions={<><Button variant="secondary" onClick={() => setConfirm(false)}>{t('design.cancel')}</Button><Button variant="danger" onClick={() => { setConfirm(false); d.discard(); }}>{t('design.discard')}</Button></>}>{t('design.discardText')}</Dialog>}
        </div>
    );
}

function ChangeList({ changes, design }: { changes: Change[]; design: Design }) {
    const { t } = useTranslation('discordmanage');
    const place = (key?: string) => key === LOOSE ? t('channels.loose') : design.categories.find(c => c.key === key)?.name ?? '';
    if (!changes.length) return <p>{t('design.noChanges')}</p>;
    const text = (c: Change) => {
        if (c.fields[0] === 'order') return c.to ? t('design.reorderedIn', { place: place(c.to) }) : t(`design.reordered.${c.kind}`);
        if (c.op === 'delete') return '';
        if (c.op === 'move') return t(c.fields.length ? 'design.movedInherits' : 'design.moved', { place: place(c.to) });
        if (c.op === 'create') return c.to ? t('design.createdIn', { place: place(c.to) }) : t('design.created');
        return c.fields.map(f => t(`design.field.${f}`)).join(', ');
    };
    return (
        <div className="space-y-5">
            {(['role', 'category', 'channel'] as const).filter(k => changes.some(c => c.kind === k)).map(k => (
                <div key={k}>
                    <h4 className="font-semibold text-ds-text mb-2">{t(`design.kind.${k}`)}</h4>
                    <ul className="space-y-1.5">
                        {changes.filter(c => c.kind === k).map((c, i) => (
                            <li key={i} className="flex flex-wrap items-center gap-x-2 gap-y-1 px-3 py-2 rounded-lg bg-ds-bg border border-ds-border text-sm">
                                <Badge tone={c.op === 'create' ? 'ok' : c.op === 'update' ? 'warn' : c.op === 'delete' ? 'danger' : 'accent'}>{t(`design.op.${c.op}`)}</Badge>
                                {c.name && <span className="font-semibold text-ds-text break-all">{c.name}</span>}<span className="text-ds-soft">{text(c)}</span>
                            </li>
                        ))}
                    </ul>
                </div>
            ))}
        </div>
    );
}
