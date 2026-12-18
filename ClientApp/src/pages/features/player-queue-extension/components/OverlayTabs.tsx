// Cola de jugadores — pestañas del overlay de OBS (F6), una por tema como en el Árbol de regalos y Song Request: Enlace (con los
// diseños guardados y la tarjeta de Decatron), Editor, Contenido, Estilo y Animaciones. Todo lo dibuja QueueStage, el mismo
// componente de OBS. Los diseños tienen su propio Guardar (barra de arriba), aparte de los ajustes de la cola.
import { useCallback, useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router-dom';
import { Copy, Eye, Plus, RotateCcw, Save, Trash2, CheckCircle2 } from 'lucide-react';
import OverlayCanvasEditor from '../../../../components/overlay-editor/OverlayCanvasEditor';
import type { EditorElement, Rect } from '../../../../components/overlay-editor/OverlayCanvasEditor';
import { Card, ColorField, Field, NumberInput, ScaledCanvas, Select, Slider, Toggle, CHECKER_BG, inputClass } from '../../../../components/overlay-editor/ui';
import { LinkRow, Warning, useOverlayStatus } from '../../../../components/overlay-editor/OverlayLinks';
import { ShowHideCard } from '../../../../components/music-overlay/DesignTabs';
import { THEME_PRESETS } from '../../../../components/music-overlay/presets';
import QueueStage, { type StageT } from '../../../../components/player-queue/overlay/QueueStage';
import { BLOCKS, FONT_FAMILIES, LAYOUTS, defaultDesign, demoSnapshot } from '../../../../components/player-queue/overlay/model';
import type { BlockId, QueueLayout, QueueOverlayDesign, QueueShow, QueueSnapshot, QueueTitles, TextShadow } from '../../../../components/player-queue/overlay/model';
import type { PlayerQueueCfg } from '../hooks';
import type { QueueDesigns } from '../overlayHooks';
import type { TabId } from '../types';
import { Grid2, Notice } from './ui';

interface Props { cfg: PlayerQueueCfg; designs: QueueDesigns }

/** Textos del overlay en el idioma del canal (el mismo que verá OBS). */
function useStageT(lang: 'es' | 'en'): StageT {
    const { t } = useTranslation('playerqueue', { lng: lang });
    return useCallback((key, vars) => t(`overlay.stage.${key}`, vars as Record<string, unknown>) as string, [t]);
}

type DemoEvent = 'join' | 'call' | 'toEnd' | 'mode' | 'toggleOpen' | 'many';

/** Cola de ejemplo con el modo y el comando reales del canal; los botones de prueba la cambian para ver las animaciones. */
function useDemo(cfg: PlayerQueueCfg) {
    const { t } = useTranslation('playerqueue');
    const srv = cfg.server!;
    const mode = cfg.modes.find(m => m.id === cfg.live?.activeModeId) ?? cfg.modes[0] ?? null;
    const join = cfg.settings?.commandEnabled && cfg.settings.commands.join[0] ? `!${cfg.settings.commands.join[0]}` : null;
    const build = useCallback((extra = 0, closed = false) => demoSnapshot({
        lang: srv.lang, display: srv.channel ?? '', joinCommand: join, modeName: mode?.name ?? t('overlay.demoMode'),
        usesRoles: mode?.usesRoles ?? false, slots: mode?.slots ?? 4, extraWaiting: extra, closed,
    }), [srv.lang, srv.channel, join, mode?.name, mode?.usesRoles, mode?.slots, t]);
    const [snap, setSnap] = useState<QueueSnapshot>(() => build());
    useEffect(() => { setSnap(build()); }, [build]);

    const fire = (e: DemoEvent) => setSnap(s => {
        const next = structuredClone(s);
        next.serverNow = new Date().toISOString();
        if (e === 'join') {
            const id = Math.max(0, ...next.waiting.map(p => p.id), ...next.group.map(p => p.id)) + 1;
            next.waiting.push({ id, name: t('overlay.demoNew'), platform: id % 2 ? 'kick' : 'twitch', role: next.mode?.usesRoles ? 'mid' : null, prioritized: false, status: 'waiting', callDeadline: null });
            next.waitingCount = next.waiting.length;
        } else if (e === 'call' && next.waiting.length) {
            const p = next.waiting.shift()!;
            next.group = [...next.group.filter(g => g.status !== 'called'), { ...p, status: 'called', callDeadline: new Date(Date.now() + 60_000).toISOString() }];
            next.waitingCount = next.waiting.length;
        } else if (e === 'toEnd' && next.waiting.length > 1) {
            next.waiting.push(next.waiting.shift()!);
        } else if (e === 'mode' && next.mode) {
            next.mode = { ...next.mode, name: next.mode.name === t('overlay.demoMode2') ? (mode?.name ?? t('overlay.demoMode')) : t('overlay.demoMode2') };
        } else if (e === 'toggleOpen') {
            next.isOpen = !next.isOpen;
        } else if (e === 'many') {
            return build(next.waiting.length + 10 - 7, !next.isOpen);
        }
        return next;
    });
    return { snap, fire, reset: () => setSnap(build()) };
}

/** Vista previa del overlay con el diseño que se edita y los botones de prueba. */
function Preview({ cfg, designs }: Props) {
    const { t } = useTranslation('playerqueue');
    const st = useStageT(cfg.server!.lang);
    const demo = useDemo(cfg);
    const d = designs.draft;
    const events: DemoEvent[] = ['join', 'call', 'toEnd', 'mode', 'toggleOpen', 'many'];
    return (
        <Card title={t('overlay.preview.title')} description={t('overlay.preview.description')}>
            <div className="flex flex-wrap gap-2 mb-3">
                {events.map(e => (
                    <button key={e} onClick={() => demo.fire(e)} className="ds-btn ds-btn--secondary ds-btn--sm">{t(`overlay.preview.${e}`)}</button>
                ))}
                <button onClick={demo.reset} className="ds-btn ds-btn--ghost ds-btn--sm inline-flex items-center gap-1.5"><RotateCcw className="w-4 h-4" />{t('overlay.preview.reset')}</button>
            </div>
            <ScaledCanvas width={d.canvas.width} height={d.canvas.height} background={CHECKER_BG} maxScale={Math.min(1, 520 / d.canvas.height)}>
                <QueueStage snapshot={demo.snap} design={d} t={st} />
            </ScaledCanvas>
            {!demo.snap.isOpen && d.closed === 'hide' && <p className="text-xs 3xl:text-sm text-ds-soft mt-2">{t('overlay.preview.hiddenNote')}</p>}
        </Card>
    );
}

/** Barra de arriba de todas las pestañas del overlay: qué diseño se edita, su nombre y su Guardar. */
export function DesignBar({ designs, onNavigate }: { designs: QueueDesigns; onNavigate: (t: TabId) => void }) {
    const { t } = useTranslation('playerqueue');
    const [msg, setMsg] = useState<{ ok: boolean; text: string } | null>(null);
    const editing = designs.items.find(d => d.id === designs.editingId) ?? null;
    useEffect(() => { if (!msg) return; const id = window.setTimeout(() => setMsg(null), 5000); return () => window.clearTimeout(id); }, [msg]);

    const save = async () => {
        const r = await designs.save(t('overlay.designs.defaultName'));
        setMsg({ ok: r.ok, text: r.ok ? t('overlay.designs.saved') : t(`overlay.errors.${r.error}`, { defaultValue: t('errors.failed') }) });
    };

    return (
        <div className="bg-ds-surface rounded-lg border border-ds-border p-4 space-y-3">
            <div className="flex flex-col lg:flex-row lg:items-end gap-3">
                <div className="flex-1 min-w-0 grid grid-cols-1 sm:grid-cols-2 gap-3">
                    <Field label={t('overlay.designs.editing')}>
                        {designs.items.length > 0 ? (
                            <select className={inputClass} value={designs.editingId ?? ''} onChange={e => e.target.value && designs.pick(Number(e.target.value))}>
                                {designs.editingId == null && <option value="">{t('overlay.designs.unsavedNew')}</option>}
                                {designs.items.map(d => <option key={d.id} value={d.id}>{d.name}{d.isActive ? ` · ${t('overlay.designs.activeShort')}` : ''}</option>)}
                            </select>
                        ) : <p className="text-sm 3xl:text-base text-ds-soft py-2">{t('overlay.designs.none')}</p>}
                    </Field>
                    <Field label={t('overlay.designs.name')}>
                        <input className={inputClass} maxLength={60} value={designs.draftName} placeholder={t('overlay.designs.defaultName')} onChange={e => designs.setDraftName(e.target.value)} />
                    </Field>
                </div>
                <div className="flex flex-wrap items-center gap-2">
                    {editing?.isActive && <span className="px-2 py-1 rounded-full text-xs 3xl:text-sm font-bold bg-ds-ok/10 text-ds-ok inline-flex items-center gap-1"><CheckCircle2 className="w-3.5 h-3.5" />{t('overlay.designs.activeOnObs')}</span>}
                    {designs.dirty && <span className="text-xs 3xl:text-sm font-bold text-ds-warn">{t('overlay.designs.unsaved')}</span>}
                    {designs.dirty && editing && <button onClick={designs.discard} className="ds-btn ds-btn--ghost ds-btn--sm">{t('overlay.designs.discard')}</button>}
                    <button onClick={save} disabled={designs.saving || !designs.dirty} className={designs.saving || !designs.dirty ? 'ds-btn ds-btn--secondary ds-btn--sm opacity-60 cursor-not-allowed inline-flex items-center gap-1.5' : 'ds-btn ds-btn--primary ds-btn--sm inline-flex items-center gap-1.5'}>
                        <Save className="w-4 h-4" />{designs.saving ? t('saving') : t('overlay.designs.save')}
                    </button>
                </div>
            </div>
            {editing && !editing.isActive && (
                <p className="text-xs 3xl:text-sm text-ds-soft">
                    {t('overlay.designs.notActiveHint')}{' '}
                    <button className="underline font-bold text-ds-accent-text" onClick={() => onNavigate('obsLink')}>{t('tabs.obsLink')}</button>
                </p>
            )}
            {msg && <p className={`text-sm 3xl:text-base ${msg.ok ? 'text-ds-ok' : 'text-ds-danger'}`}>{msg.text}</p>}
        </div>
    );
}

// ─────────────────────────────── Enlace ───────────────────────────────

export function OverlayLinkTab({ cfg, designs }: Props) {
    const { t } = useTranslation('playerqueue');
    const { status, loaded } = useOverlayStatus('/player-queue/overlay-status');
    const [msg, setMsg] = useState<{ ok: boolean; text: string } | null>(null);
    const [newName, setNewName] = useState('');
    const [confirmDelete, setConfirmDelete] = useState<number | null>(null);
    const key = status.overlayKey ?? cfg.server!.channel ?? '';
    const base = `${window.location.origin}/overlay/player-queue?channel=${key}`;
    const both = !!status.hasTwitch && !!status.hasKick;
    const common = { copyLabel: t('common.copy'), copiedLabel: t('common.copied'), loaded };
    const atLimit = designs.items.length >= designs.max;

    const run = async (p: Promise<{ ok: boolean; error?: string }>, okText: string) => {
        const r = await p;
        setMsg({ ok: r.ok, text: r.ok ? okText : t(`overlay.errors.${r.error}`, { defaultValue: t('errors.failed') }) });
    };

    const create = (from: QueueLayout | 'copy') => {
        designs.createNew(newName.trim() || t('overlay.designs.defaultName'), from);
        setNewName('');
        setMsg({ ok: true, text: t('overlay.designs.createdDraft') });
    };

    return (
        <div className="space-y-6">
            <Card title={t('overlay.link.title')} description={t('overlay.link.description')}>
                <div className="space-y-4">
                    <LinkRow url={base} name={both ? t('overlay.link.all') : undefined} hint={both ? t('overlay.link.allHint') : undefined} recommended={both}
                        connected={both ? status.all > 0 : status.total > 0} {...common} />
                    {both && (
                        <>
                            <LinkRow url={`${base}&source=twitch`} name={t('overlay.link.twitch')} hint={t('overlay.link.twitchHint')} connected={status.twitch > 0} {...common} />
                            <LinkRow url={`${base}&source=kick`} name={t('overlay.link.kick')} hint={t('overlay.link.kickHint')} connected={status.kick > 0} {...common} />
                        </>
                    )}
                </div>
                <ol className="list-decimal pl-5 mt-4 space-y-1 text-sm 3xl:text-base text-ds-soft">
                    <li>{t('overlay.link.step1')}</li>
                    <li>{t('overlay.link.step2', { width: designs.draft.canvas.width, height: designs.draft.canvas.height })}</li>
                    <li>{t('overlay.link.step3')}</li>
                </ol>
                <p className="text-xs 3xl:text-sm text-ds-soft mt-3">{t('overlay.link.privacy')}</p>
                {status.warnings.includes('mixed') && <Warning title={t('overlay.link.warnMixedTitle')} text={t('overlay.link.warnMixed')} />}
                {status.warnings.includes('repeated') && !status.warnings.includes('mixed') && <Warning title={t('overlay.link.warnRepTitle')} text={t('overlay.link.warnRep')} />}
            </Card>

            <Card title={t('overlay.designs.title')} description={t('overlay.designs.description', { count: designs.items.length, max: designs.max })}>
                {designs.loadError && <Notice tone="danger">{t('overlay.designs.loadFailed')}</Notice>}
                <div className="space-y-2">
                    {designs.items.length === 0 && <p className="text-sm 3xl:text-base text-ds-soft">{t('overlay.designs.emptyList')}</p>}
                    {designs.items.map(d => (
                        <div key={d.id} className={`flex flex-col sm:flex-row sm:items-center gap-2 p-3 rounded-lg border ${d.id === designs.editingId ? 'border-ds-accent bg-ds-accent/5' : 'border-ds-border'}`}>
                            <div className="flex-1 min-w-0">
                                <p className="text-sm 3xl:text-base font-bold text-ds-text truncate">{d.name}</p>
                                <p className="text-xs 3xl:text-sm text-ds-soft">{t(`overlay.layouts.${d.data?.layout ?? 'list'}`)}</p>
                            </div>
                            <div className="flex flex-wrap items-center gap-2">
                                {d.isActive
                                    ? <span className="px-2 py-1 rounded-full text-xs 3xl:text-sm font-bold bg-ds-ok/10 text-ds-ok">{t('overlay.designs.activeOnObs')}</span>
                                    : <button onClick={() => run(designs.activate(d.id), t('overlay.designs.activated'))} className="ds-btn ds-btn--secondary ds-btn--sm">{t('overlay.designs.useInObs')}</button>}
                                {d.id !== designs.editingId && <button onClick={() => designs.pick(d.id)} className="ds-btn ds-btn--ghost ds-btn--sm inline-flex items-center gap-1.5"><Eye className="w-4 h-4" />{t('overlay.designs.edit')}</button>}
                                {confirmDelete === d.id ? (
                                    <>
                                        <button onClick={() => { setConfirmDelete(null); run(designs.remove(d.id), t('overlay.designs.deleted')); }} className="ds-btn ds-btn--danger ds-btn--sm">{t('overlay.designs.deleteYes')}</button>
                                        <button onClick={() => setConfirmDelete(null)} className="ds-btn ds-btn--ghost ds-btn--sm">{t('common.cancel')}</button>
                                    </>
                                ) : (
                                    <button onClick={() => setConfirmDelete(d.id)} className="ds-btn ds-btn--ghost ds-icon-btn ds-btn--sm" aria-label={t('overlay.designs.delete')} title={t('overlay.designs.delete')}><Trash2 className="w-4 h-4" /></button>
                                )}
                            </div>
                        </div>
                    ))}
                </div>
                <div className="mt-4 pt-4 border-t border-ds-border">
                    {atLimit ? (
                        <p className="text-sm 3xl:text-base text-ds-warn">
                            {t('overlay.designs.limit', { max: designs.max })} <Link to="/supporters" className="underline font-bold">{t('overlay.designs.seePlans')}</Link>
                        </p>
                    ) : (
                        <div className="space-y-3">
                            <Field label={t('overlay.designs.newName')}>
                                <input className={inputClass} maxLength={60} value={newName} placeholder={t('overlay.designs.defaultName')} onChange={e => setNewName(e.target.value)} />
                            </Field>
                            <div className="flex flex-wrap gap-2">
                                {LAYOUTS.map(l => (
                                    <button key={l} onClick={() => create(l)} className="ds-btn ds-btn--secondary ds-btn--sm inline-flex items-center gap-1.5"><Plus className="w-4 h-4" />{t(`overlay.layouts.${l}`)}</button>
                                ))}
                                {designs.items.length > 0 && <button onClick={() => create('copy')} className="ds-btn ds-btn--secondary ds-btn--sm inline-flex items-center gap-1.5"><Copy className="w-4 h-4" />{t('overlay.designs.copyCurrent')}</button>}
                            </div>
                            <p className="text-xs 3xl:text-sm text-ds-soft">{t('overlay.designs.newHint')}</p>
                        </div>
                    )}
                </div>
                {msg && <p className={`mt-3 text-sm 3xl:text-base ${msg.ok ? 'text-ds-ok' : 'text-ds-danger'}`}>{msg.text}</p>}
            </Card>

            <Card title={t('overlay.promo.title')} description={t('overlay.promo.description')}>
                <Toggle checked={designs.canHidePromo ? designs.showPromo : true} disabled={!designs.canHidePromo}
                    onChange={v => run(designs.setPromo(v), v ? t('overlay.promo.shown') : t('overlay.promo.hidden'))} label={t('overlay.promo.show')} />
                {!designs.canHidePromo && (
                    <p className="text-xs 3xl:text-sm text-ds-warn mt-3">{t('overlay.promo.locked')} <Link to="/supporters" className="underline font-bold">{t('overlay.designs.seePlans')}</Link></p>
                )}
            </Card>

            <Preview cfg={cfg} designs={designs} />
        </div>
    );
}

// ─────────────────────────────── Editor ───────────────────────────────

export function OverlayEditorTab({ cfg, designs }: Props) {
    const { t } = useTranslation('playerqueue');
    const st = useStageT(cfg.server!.lang);
    const demo = useDemo(cfg);
    const d = designs.draft;
    const elements: EditorElement[] = BLOCKS.map(id => ({
        id, label: t(`overlay.blocks.${id}`), enabled: d[id].enabled, x: d[id].x, y: d[id].y, width: d[id].width, height: d[id].height, toggleable: true,
    }));
    const patchBlock = (id: string, patch: Partial<Rect>) => designs.setDraft({ [id]: { ...d[id as BlockId], ...patch } } as Partial<QueueOverlayDesign>);
    const toggle = (id: string, enabled: boolean) => designs.setDraft({ [id]: { ...d[id as BlockId], enabled } } as Partial<QueueOverlayDesign>);

    return (
        <div className="space-y-6">
            <Card title={t('overlay.editor.layoutTitle')} description={t('overlay.editor.layoutHint')}>
                <div className="grid grid-cols-1 md:grid-cols-3 gap-3">
                    {LAYOUTS.map(l => (
                        <button key={l} onClick={() => designs.switchLayout(l)}
                            className={`text-left p-4 rounded-lg border transition-all ${d.layout === l ? 'border-ds-accent bg-ds-accent/10' : 'border-ds-border hover:border-ds-accent'}`}>
                            <p className="text-sm 3xl:text-base font-bold text-ds-text">{t(`overlay.layouts.${l}`)}</p>
                            <p className="text-xs 3xl:text-sm text-ds-soft mt-1">{t(`overlay.layoutHints.${l}`)}</p>
                        </button>
                    ))}
                </div>
            </Card>
            <OverlayCanvasEditor
                canvas={d.canvas}
                elements={elements}
                onRectChange={patchBlock}
                onToggle={toggle}
                onCanvasChange={size => designs.setDraft({ canvas: size })}
                title={t('overlay.editor.title')}
                description={t('overlay.editor.description')}
                selectedExtra={id => <p className="text-xs 3xl:text-sm text-ds-soft">{t(`overlay.editor.hints.${id}`)}</p>}
                layersActions={
                    <button onClick={() => { const base = defaultDesign(d.layout); designs.setDraft({ canvas: base.canvas, header: base.header, playing: base.playing, next: base.next, call: base.call }); }}
                        className="ds-btn ds-btn--ghost ds-btn--sm inline-flex items-center gap-1.5"><RotateCcw className="w-4 h-4" />{t('overlay.editor.resetPositions')}</button>
                }
            >
                <QueueStage snapshot={demo.snap} design={d} t={st} forceVisible />
            </OverlayCanvasEditor>
        </div>
    );
}

// ─────────────────────────────── Contenido ───────────────────────────────

const SHOW_KEYS: (keyof QueueShow)[] = ['status', 'mode', 'slots', 'waitingCount', 'position', 'platform', 'role', 'priority', 'countdown'];
const TITLE_KEYS: (keyof QueueTitles)[] = ['header', 'playing', 'next', 'call', 'closed', 'empty', 'more'];

export function OverlayContentTab({ cfg, designs }: Props) {
    const { t } = useTranslation('playerqueue');
    const st = useStageT(cfg.server!.lang);
    const d = designs.draft;
    const setShow = (p: Partial<QueueShow>) => designs.setDraft({ show: { ...d.show, ...p } });
    const setTitle = (k: keyof QueueTitles, v: string) => designs.setDraft({ titles: { ...d.titles, [k]: v } });
    const join = cfg.settings?.commands.join[0] ? `!${cfg.settings.commands.join[0]}` : '!unirse';
    const placeholders: Record<keyof QueueTitles, string> = {
        header: st('title'), playing: st('playing'), next: st('next'), call: st('call', { command: join }), closed: st('closed'), empty: st('empty'), more: st('more', { count: 4 }),
    };
    return (
        <div className="space-y-6">
            <Preview cfg={cfg} designs={designs} />
            <Card title={t('overlay.content.showTitle')} description={t('overlay.content.showHint')}>
                <Grid2>
                    {SHOW_KEYS.map(k => <Toggle key={k} checked={d.show[k]} onChange={v => setShow({ [k]: v })} label={t(`overlay.content.show.${k}`)} hint={t(`overlay.content.showHints.${k}`, { defaultValue: '' }) || undefined} />)}
                </Grid2>
                <p className="text-xs 3xl:text-sm text-ds-soft mt-3">{t('overlay.content.never')}</p>
            </Card>
            <Card title={t('overlay.content.listTitle')}>
                <Grid2>
                    <Field label={t('overlay.content.nextCount')} hint={t('overlay.content.nextCountHint')}>
                        <NumberInput value={d.nextCount} min={0} max={30} onChange={v => designs.setDraft({ nextCount: v })} />
                    </Field>
                    <div className="pt-5"><Toggle checked={d.showEmpty} onChange={v => designs.setDraft({ showEmpty: v })} label={t('overlay.content.showEmpty')} /></div>
                </Grid2>
            </Card>
            <Card title={t('overlay.content.closedTitle')} description={t('overlay.content.closedHint')}>
                <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
                    {(['show', 'hide'] as const).map(v => (
                        <button key={v} onClick={() => designs.setDraft({ closed: v })}
                            className={`text-left p-4 rounded-lg border transition-all ${d.closed === v ? 'border-ds-accent bg-ds-accent/10' : 'border-ds-border hover:border-ds-accent'}`}>
                            <p className="text-sm 3xl:text-base font-bold text-ds-text">{t(`overlay.content.closed.${v}`)}</p>
                            <p className="text-xs 3xl:text-sm text-ds-soft mt-1">{t(`overlay.content.closedHints.${v}`)}</p>
                        </button>
                    ))}
                </div>
            </Card>
            <Card title={t('overlay.content.titlesTitle')} description={t('overlay.content.titlesHint')}>
                <Grid2>
                    {TITLE_KEYS.map(k => (
                        <Field key={k} label={t(`overlay.content.titles.${k}`)}>
                            <input className={inputClass} maxLength={80} value={d.titles[k]} placeholder={placeholders[k]} onChange={e => setTitle(k, e.target.value)} />
                        </Field>
                    ))}
                </Grid2>
            </Card>
        </div>
    );
}

// ─────────────────────────────── Estilo ───────────────────────────────

export function OverlayStyleTab({ cfg, designs }: Props) {
    const { t: to } = useTranslation('overlays');
    const { t } = useTranslation('playerqueue');
    const d = designs.draft;
    const setTheme = (p: Partial<QueueOverlayDesign['theme']>) => designs.setDraft({ theme: { ...d.theme, ...p } });
    return (
        <div className="space-y-6">
            <Preview cfg={cfg} designs={designs} />
            <Card title={to('musicOverlay.theme.presetsTitle')} description={to('musicOverlay.theme.presetsDescription')}>
                <div className="grid grid-cols-2 sm:grid-cols-3 lg:grid-cols-4 gap-3">
                    {THEME_PRESETS.map(p => (
                        <button key={p.id}
                            onClick={() => designs.setDraft({ theme: { ...d.theme, ...p.theme }, font: p.font, textColor: p.primary, secondaryColor: p.secondary, textShadow: p.shadow })}
                            className="text-left p-3 rounded-lg border border-ds-border hover:border-ds-accent transition-all">
                            <div className="flex h-8 rounded-lg overflow-hidden mb-2 border border-ds-border/10">
                                {p.swatch.map((c, i) => <span key={i} className="flex-1" style={{ background: c === '#00000000' ? 'repeating-conic-gradient(#e5e7eb 0% 25%, #fff 0% 50%) 50% / 10px 10px' : c }} />)}
                            </div>
                            <p className="text-sm 3xl:text-base font-bold text-ds-text" style={{ fontFamily: `'${p.font}', system-ui` }}>{to(`musicOverlay.theme.presets.${p.id}`)}</p>
                        </button>
                    ))}
                </div>
            </Card>
            <Card title={to('musicOverlay.theme.panelTitle')}>
                <Grid2>
                    <ColorField label={to('musicOverlay.theme.panelBackground')} value={d.theme.panelBackground} onChange={v => setTheme({ panelBackground: v })} />
                    <ColorField label={to('musicOverlay.theme.panelBorder')} value={d.theme.panelBorderColor} onChange={v => setTheme({ panelBorderColor: v })} />
                    <Field label={to('musicOverlay.theme.borderWidth')}><Slider value={d.theme.panelBorderWidth} min={0} max={8} onChange={v => setTheme({ panelBorderWidth: v })} suffix="px" /></Field>
                    <Field label={to('musicOverlay.theme.radius')}><Slider value={d.theme.panelRadius} min={0} max={60} onChange={v => setTheme({ panelRadius: v })} suffix="px" /></Field>
                    <Field label={to('musicOverlay.theme.blur')} hint={to('musicOverlay.theme.blurHint')}><Slider value={d.theme.panelBlur} min={0} max={30} onChange={v => setTheme({ panelBlur: v })} suffix="px" /></Field>
                    <ColorField label={to('musicOverlay.theme.accent')} value={d.theme.accent} onChange={v => setTheme({ accent: v })} hint={t('overlay.style.accentHint')} />
                    <div className="pt-5"><Toggle checked={d.theme.panelShadow} onChange={v => setTheme({ panelShadow: v })} label={to('musicOverlay.theme.shadow')} /></div>
                </Grid2>
            </Card>
            <Card title={t('overlay.style.typo')}>
                <Grid2>
                    <Field label={to('musicOverlay.typography.font')}>
                        <Select value={d.font} onChange={v => designs.setDraft({ font: v })} options={FONT_FAMILIES.map(f => ({ value: f, label: f }))} />
                    </Field>
                    <Field label={t('overlay.style.fontSize')}><Slider value={d.fontSize} min={12} max={60} onChange={v => designs.setDraft({ fontSize: v })} suffix="px" /></Field>
                    <Field label={to('musicOverlay.typography.shadow')}>
                        <Select<TextShadow> value={d.textShadow} onChange={v => designs.setDraft({ textShadow: v })}
                            options={(['none', 'soft', 'strong', 'glow'] as TextShadow[]).map(x => ({ value: x, label: to(`musicOverlay.typography.shadows.${x}`) }))} />
                    </Field>
                    <div />
                    <ColorField label={t('overlay.style.textColor')} value={d.textColor} onChange={v => designs.setDraft({ textColor: v })} />
                    <ColorField label={t('overlay.style.text2Color')} value={d.secondaryColor} onChange={v => designs.setDraft({ secondaryColor: v })} hint={t('overlay.style.text2Hint')} />
                </Grid2>
            </Card>
        </div>
    );
}

// ─────────────────────────────── Animaciones ───────────────────────────────

export function OverlayAnimTab({ cfg, designs }: Props) {
    const { t: to } = useTranslation('overlays');
    const { t } = useTranslation('playerqueue');
    const d = designs.draft;
    const setAnim = (p: Partial<QueueOverlayDesign['anim']>) => designs.setDraft({ anim: { ...d.anim, ...p } });
    const keys = useMemo(() => ['join', 'called', 'toEnd', 'modeChange'] as const, []);
    return (
        <div className="space-y-6">
            <Preview cfg={cfg} designs={designs} />
            <Card title={t('overlay.anim.title')} description={t('overlay.anim.description')}>
                <Grid2>
                    {keys.map(k => <Toggle key={k} checked={d.anim[k]} onChange={v => setAnim({ [k]: v })} label={t(`overlay.anim.${k}`)} hint={t(`overlay.anim.${k}Hint`)} />)}
                    <Field label={t('overlay.anim.duration')}><Slider value={d.anim.durationMs} min={200} max={2000} step={50} onChange={v => setAnim({ durationMs: v })} suffix=" ms" /></Field>
                </Grid2>
            </Card>
            {d.closed === 'hide'
                ? (
                    <>
                        <ShowHideCard title={to('musicOverlay.animations.enterTitle')} description={t('overlay.anim.enterHint')} value={d.enter} onChange={v => designs.setDraft({ enter: v })} />
                        <ShowHideCard title={to('musicOverlay.animations.exitTitle')} description={t('overlay.anim.exitHint')} value={d.exit} onChange={v => designs.setDraft({ exit: v })} />
                    </>
                )
                : <Notice tone="info">{t('overlay.anim.enterOnlyHidden')}</Notice>}
        </div>
    );
}
