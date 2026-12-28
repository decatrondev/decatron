import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ArrowDown, ArrowUp, Copy, Eye, Pause, Play, Plus, Search, Trash2, Upload, X } from 'lucide-react';
import AlertPreview from './AlertPreview';
import { EffectCard } from './LiveEffect';
import { ButtonLookCard, OwnImage, ThumbCard } from './LiveButtonLook';
import SoundVisual, { type VisualStyle } from './SoundVisual';
import { Card, Field, NumberInput, Slider, Toggle, inputClass } from '../../../components/overlay-editor/ui';
import { fmtDuration, soundById, type BoardButton, type Role } from './data';
import { fmtMax, type Draft } from './store';
import type { LiveDraft } from './live';
import { ButtonRewardRules, CreateReward } from './LivePoints';
import { Dialog, Grid2, Notice, Tag, Waveform, usePreview } from './shared';

const ROLES: Role[] = ['everyone', 'followers', 'subs', 'vip', 'mods'];

export default function BoardTab({ d, onGoLibrary, onGoDesign }: { d: Draft; onGoLibrary: () => void; onGoDesign: () => void }) {
    const { t } = useTranslation('soundlibrary');
    const preview = usePreview();
    const profile = d.profiles.find(p => p.id === d.activeProfile) ?? d.profiles[0];
    const [selId, setSelId] = useState<number | null>(profile.buttons[2]?.id ?? profile.buttons[0]?.id ?? null);
    const [multi, setMulti] = useState(false);
    const [picked, setPicked] = useState<Set<number>>(new Set());
    const [q, setQ] = useState('');
    const [creating, setCreating] = useState<'twitch' | 'kick' | null>(null);
    const [newProfile, setNewProfile] = useState(false);
    const [profileName, setProfileName] = useState('');
    const [picking, setPicking] = useState(false);
    const [dragOver, setDragOver] = useState<number | null>(null);
    const [dropMsg, setDropMsg] = useState<string | null>(null);

    const sel = profile.buttons.find(b => b.id === selId) ?? null;
    const active = profile.buttons.filter(b => b.enabled).length;
    const visible = profile.buttons.filter(b => !q || b.name.toLowerCase().includes(q.toLowerCase()));
    const upd = (patch: Partial<BoardButton>) => sel && d.updateButton(profile.id, sel.id, patch);
    // F4.4 — Un botón con costo (recompensa o propina) que también tiene comando se pide gratis por el chat: al ponerle costo el
    // comando se apaga; si el streamer lo vuelve a prender, se avisa (decidido 2026-12-19).
    const hasCost = (b: Pick<BoardButton, 'rewardTwitch' | 'rewardKick' | 'tipMin' | 'bits'>) => !!b.rewardTwitch || !!b.rewardKick || b.tipMin !== null || b.bits !== null;
    const updCost = (patch: Partial<BoardButton>) => {
        if (!sel) return;
        const next = { ...sel, ...patch };
        // Al ponerle costo se apagan las dos formas gratis: comando y extensión
        upd(!hasCost(sel) && hasCost(next) ? { ...patch, commandEnabled: false, extensionFree: false } : patch);
    };
    const currency = d.live ? (d as LiveDraft).tips?.currency ?? 'USD' : 'USD';

    // F7.6 — Bits: precio de una lista fija. Twitch no deja cobrarlos por música ni por algo al azar, y con precio deja de ser gratis ahí.
    const bitsField = (b: BoardButton) => {
        const blocked = b.media.length > 1 ? 'bitsRandom' : b.media.some(m => soundById(m.soundId)?.category === 'music') ? 'bitsMusic'
            : b.effect?.withSound && soundById(b.effect.soundId)?.category === 'music' ? 'bitsMusic' : null;
        return (
            <>
                <Field label={t('board.bits')} hint={t('board.bitsHint')}>
                    <select className={inputClass} value={b.bits ?? 0} disabled={blocked !== null && b.bits === null}
                        onChange={e => { const v = Number(e.target.value); updCost(v ? { bits: v, extensionFree: false } : { bits: null }); }}>
                        <option value={0}>{t('board.bitsNone')}</option>
                        {(d as LiveDraft).bitsPrices.map(n => <option key={n} value={n}>{n} Bits</option>)}
                    </select>
                </Field>
                {blocked && <Notice tone={b.bits === null ? 'info' : 'warn'}>{t(`board.${blocked}`)}</Notice>}
            </>
        );
    };

    const move = (id: number, dir: -1 | 1) => {
        const list = [...profile.buttons];
        const i = list.findIndex(b => b.id === id);
        const j = i + dir;
        if (i < 0 || j < 0 || j >= list.length) return;
        [list[i], list[j]] = [list[j], list[i]];
        d.setButtons(profile.id, list);
    };
    const duplicate = (ids: number[]) => {
        const copies = profile.buttons.filter(b => ids.includes(b.id)).map((b, k) => ({ ...b, id: Date.now() + k, name: `${b.name} ${t('board.copySuffix')}` }));
        d.setButtons(profile.id, [...profile.buttons, ...copies]);
    };
    const remove = (ids: number[]) => {
        d.setButtons(profile.id, profile.buttons.filter(b => !ids.includes(b.id)));
        if (selId && ids.includes(selId)) setSelId(null);
        setPicked(new Set());
    };
    const togglePick = (id: number) => setPicked(prev => { const n = new Set(prev); if (n.has(id)) n.delete(id); else n.add(id); return n; });

    const ways = (b: BoardButton) => [
        b.rewardTwitch && t('board.wayTwitch'),
        b.rewardKick && t('board.wayKick'),
        b.commandEnabled && (b.command ? `!${b.command}` : `!${d.live ? (d as LiveDraft).command.name : 'sonido'} ${b.name}`),
        b.tipMin !== null && t('board.wayTip', { amount: b.tipMin, currency }),
        b.extensionFree && t('board.wayExtension'),
        b.bits !== null && `${b.bits} Bits`,
    ].filter(Boolean) as string[];

    return (
        <div className="space-y-6">
            <Card>
                <div className="flex flex-col lg:flex-row lg:items-center gap-3">
                    <div className="flex items-center gap-2 flex-1 min-w-0">
                        <span className="text-xs 3xl:text-sm font-bold uppercase text-ds-soft shrink-0">{t('board.profile')}</span>
                        <select className={`${inputClass} max-w-xs`} value={profile.id} onChange={e => { d.setActiveProfile(+e.target.value); setSelId(null); }}>
                            {d.profiles.map(p => <option key={p.id} value={p.id}>{p.name} ({p.buttons.length})</option>)}
                        </select>
                        <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm whitespace-nowrap" disabled={d.profiles.length >= d.plan.profiles} onClick={() => setNewProfile(true)}><Plus className="w-4 h-4" />{t('board.newProfile')}</button>
                    </div>
                    <p className="text-xs 3xl:text-sm text-ds-soft">{t('board.profilesUsed', { used: d.profiles.length, max: fmtMax(d.plan.profiles) })}</p>
                </div>
                <p className="mt-3 text-xs 3xl:text-sm text-ds-soft">{t('board.profileHint')}</p>
            </Card>

            <div className="grid grid-cols-1 2xl:grid-cols-5 gap-6 items-start">
                <div className="2xl:col-span-2 space-y-3 min-w-0">
                    <div className="rounded-lg border border-ds-border bg-ds-surface p-3 space-y-3">
                        <div className="flex items-center justify-between gap-2">
                            <span className={`text-sm 3xl:text-base font-bold ${active > d.plan.active ? 'text-ds-danger' : 'text-ds-text'}`}>{t('board.activeCount', { used: active, max: fmtMax(d.plan.active) })}</span>
                            <div className="relative w-40 3xl:w-56">
                                <Search className="w-3.5 h-3.5 absolute left-2.5 top-1/2 -translate-y-1/2 text-ds-soft" />
                                <input className={`${inputClass} pl-8 py-1.5`} value={q} onChange={e => setQ(e.target.value)} placeholder={t('board.search')} />
                            </div>
                        </div>
                        <div className="grid grid-cols-2 sm:grid-cols-3 2xl:grid-cols-2 3xl:grid-cols-3 gap-2">
                            {visible.map(b => {
                                const first = soundById(b.media[0]?.soundId ?? 0);
                                const isSel = multi ? picked.has(b.id) : selId === b.id;
                                return (
                                    <button key={b.id} type="button" onClick={() => (multi ? togglePick(b.id) : setSelId(b.id))}
                                        onDragOver={e => { e.preventDefault(); setDragOver(b.id); }} onDragLeave={() => setDragOver(null)}
                                        onDrop={e => { e.preventDefault(); setDragOver(null); const f = e.dataTransfer.files?.[0]; if (f) setDropMsg(t('board.dropped', { file: f.name, name: b.name })); }}
                                        className={`relative text-left rounded-lg border p-2 transition-colors ${dragOver === b.id ? 'border-ds-accent border-dashed bg-ds-accent/10' : isSel ? 'border-ds-accent bg-ds-accent/10' : 'border-ds-border bg-ds-bg hover:border-ds-faint'} ${b.enabled ? '' : 'opacity-50'}`}>
                                        <div className="h-10 mb-2"><Waveform seed={first?.id ?? b.id} bars={16} active={isSel} /></div>
                                        <p className="font-bold text-xs 3xl:text-sm text-ds-text truncate">{b.name}</p>
                                        {b.media.length > 0 && b.media.every(m => soundById(m.soundId)?.takedown === 'removed') && <Tag tone="danger">{t('tdLive.removedTag')}</Tag>}
                                        <p className="text-[10px] 3xl:text-xs text-ds-soft truncate">{b.media.length > 1 ? t('board.randomOf', { count: b.media.length }) : first ? fmtDuration(first.duration) : '—'}</p>
                                        {b.tipMin !== null && <span className="absolute top-1.5 right-1.5 rounded bg-ds-surface"><Tag>{b.tipMin} {currency}</Tag></span>}
                                    </button>
                                );
                            })}
                            <button type="button" onClick={onGoLibrary} className="rounded-lg border-2 border-dashed border-ds-border p-2 flex flex-col items-center justify-center text-ds-soft hover:text-ds-text hover:border-ds-accent min-h-[88px]">
                                <Plus className="w-5 h-5" /><span className="text-xs 3xl:text-sm font-semibold mt-1">{t('board.addFromLibrary')}</span>
                            </button>
                        </div>
                        <div className="flex flex-wrap items-center gap-2 pt-2 border-t border-ds-border">
                            <Toggle checked={multi} onChange={v => { setMulti(v); setPicked(new Set()); }} label={t('board.multi')} />
                            {multi && (
                                <>
                                    <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => setPicked(new Set(profile.buttons.map(b => b.id)))}>{t('board.selectAll')}</button>
                                    <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={picked.size === 0} onClick={() => duplicate([...picked])}><Copy className="w-4 h-4" />{t('board.duplicate')}</button>
                                    <button type="button" className="ds-btn ds-btn--danger ds-btn--sm" disabled={picked.size === 0} onClick={() => remove([...picked])}><Trash2 className="w-4 h-4" />{t('board.delete', { count: picked.size })}</button>
                                </>
                            )}
                        </div>
                    </div>
                    {dropMsg && <Notice tone="ok">{dropMsg}</Notice>}
                    <p className="text-xs 3xl:text-sm text-ds-soft">{t('board.dropHint')}</p>
                    <Notice tone="info">{t('board.migratedNote')}</Notice>
                </div>

                <div className="2xl:col-span-3 space-y-6 min-w-0">
                    {!sel ? <Notice tone="info">{t('board.pickOne')}</Notice> : (
                        <>
                            <Card title={sel.name} description={t('board.editorDesc')} actions={
                                <div className="flex gap-1">
                                    <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm ds-icon-btn" aria-label={t('board.up')} onClick={() => move(sel.id, -1)}><ArrowUp className="w-4 h-4" /></button>
                                    <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm ds-icon-btn" aria-label={t('board.down')} onClick={() => move(sel.id, 1)}><ArrowDown className="w-4 h-4" /></button>
                                    <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm ds-icon-btn" aria-label={t('board.duplicate')} onClick={() => duplicate([sel.id])}><Copy className="w-4 h-4" /></button>
                                    <button type="button" className="ds-btn ds-btn--danger ds-btn--sm ds-icon-btn" aria-label={t('board.delete', { count: 1 })} onClick={() => remove([sel.id])}><Trash2 className="w-4 h-4" /></button>
                                </div>
                            }>
                                <div className="space-y-4">
                                    <Grid2>
                                        <Field label={t('board.name')}><input className={inputClass} value={sel.name} maxLength={30} onChange={e => upd({ name: e.target.value })} /></Field>
                                        <Field label={t('board.who')} hint={t('board.whoHint')}>
                                            <select className={inputClass} value={sel.role} onChange={e => upd({ role: e.target.value as Role })}>
                                                {ROLES.map(r => <option key={r} value={r}>{t(`role.${r}`)}</option>)}
                                            </select>
                                        </Field>
                                    </Grid2>
                                    <Toggle checked={sel.enabled} onChange={v => upd({ enabled: v })} label={t('board.enabled')} hint={t('board.enabledHint')} />
                                    <div className="flex flex-wrap gap-2">
                                        <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => preview.play(sel.media[0]?.soundId ?? 0, 1)}><Eye className="w-4 h-4" />{t('board.listen')}</button>
                                    </div>
                                </div>
                            </Card>

                            <Card title={t('preview.title')} description={t('preview.desc')}>
                                <AlertPreview button={sel} />
                            </Card>

                            <Card title={t('board.mediaTitle')} description={t('board.mediaDesc')}>
                                <div className="space-y-2">
                                    {sel.media.map((m, i) => {
                                        const s = soundById(m.soundId);
                                        return (
                                            <div key={`${m.soundId}-${i}`} className="flex flex-wrap items-center gap-3 p-2 rounded-lg border border-ds-border bg-ds-bg">
                                                <button type="button" className="w-8 h-8 rounded-full bg-ds-accent text-ds-on-accent flex items-center justify-center shrink-0" onClick={() => preview.play(m.soundId, s?.duration)} aria-label={t('card.play', { name: s?.name ?? '' })}>
                                                    {preview.playing === m.soundId ? <Pause className="w-4 h-4" /> : <Play className="w-4 h-4 ml-0.5" />}
                                                </button>
                                                <div className="min-w-0 flex-1">
                                                    <p className="font-semibold text-sm 3xl:text-base text-ds-text truncate">{s?.name}{s?.takedown === 'removed' && <> <Tag tone="danger">{t('tdLive.removedTag')}</Tag></>}</p>
                                                    <p className="text-xs text-ds-soft">{s ? `${t(`origin.${s.origin}`)} · ${fmtDuration(s.duration)}` : ''}</p>
                                                </div>
                                                <div className="w-40 3xl:w-52"><Slider value={m.volume} min={0} max={100} suffix="%" onChange={v => upd({ media: sel.media.map((x, k) => (k === i ? { ...x, volume: v } : x)) })} /></div>
                                                <button type="button" className="ds-btn ds-btn--ghost ds-btn--sm ds-icon-btn" aria-label={t('board.removeMedia')} disabled={sel.media.length === 1} onClick={() => upd({ media: sel.media.filter((_, k) => k !== i) })}><X className="w-4 h-4" /></button>
                                            </div>
                                        );
                                    })}
                                </div>
                                <button type="button" className="mt-3 ds-btn ds-btn--secondary ds-btn--sm" onClick={() => setPicking(true)}><Plus className="w-4 h-4" />{t('board.addMedia')}</button>
                                <p className="mt-3 text-xs 3xl:text-sm text-ds-soft">{t('board.typesHint')}</p>
                            </Card>

                            <Card title={t('board.waysTitle')} description={t('board.waysDesc')}>
                                <div className="space-y-4">
                                    <Grid2>
                                        <Field label={t('board.rewardTwitch')}>
                                            <select className={inputClass} value={sel.rewardTwitch ?? ''} onChange={e => (d.live && e.target.value === '__new' ? setCreating('twitch') : updCost({ rewardTwitch: e.target.value || null }))}>
                                                <option value="">{t('board.none')}</option>
                                                {d.twitchRewards.map(r => <option key={r} value={r}>{r}</option>)}
                                                <option value="__new">{t('board.createReward')}</option>
                                            </select>
                                        </Field>
                                        <Field label={t('board.rewardKick')}>
                                            <select className={inputClass} value={sel.rewardKick ?? ''} onChange={e => (d.live && e.target.value === '__new' ? setCreating('kick') : updCost({ rewardKick: e.target.value || null }))}>
                                                <option value="">{t('board.none')}</option>
                                                {d.kickRewards.map(r => <option key={r} value={r}>{r}</option>)}
                                                <option value="__new">{t('board.createReward')}</option>
                                            </select>
                                        </Field>
                                    </Grid2>
                                    {d.live && creating && (
                                        <CreateReward key={`${sel.id}-${creating}`} d={d as LiveDraft} platform={creating} name={sel.name} onClose={() => setCreating(null)}
                                            onCreated={title => { updCost(creating === 'twitch' ? { rewardTwitch: title } : { rewardKick: title }); setCreating(null); }} />
                                    )}
                                    {d.live && (sel.rewardTwitch || sel.rewardKick) && <ButtonRewardRules b={sel} onChange={upd} />}
                                    <div className="grid grid-cols-1 md:grid-cols-[auto,1fr] gap-4 items-end">
                                        <Toggle checked={sel.commandEnabled} onChange={v => upd({ commandEnabled: v })} label={t('board.command')} />
                                        <Field label={t('board.commandWord')} hint={t('board.commandHint', { word: sel.command || '…', name: d.live ? (d as LiveDraft).command.name : 'sonido', button: sel.name })}>
                                            <input className={inputClass} value={sel.command} disabled={!sel.commandEnabled} onChange={e => upd({ command: e.target.value.replace(/\s/g, '').toLowerCase() })} />
                                        </Field>
                                    </div>
                                    {(() => {
                                        const clash = d.live ? (d as LiveDraft).commandConflicts.find(x => x.buttonId === sel.id && x.command === sel.command) : undefined;
                                        return clash ? <Notice tone="warn">{t('board.commandClash', { word: clash.command, with: t(`req.with.${clash.with}`) })}</Notice> : null;
                                    })()}
                                    {sel.commandEnabled && hasCost(sel) && <Notice tone="warn">{t('board.freeByCommand')}</Notice>}
                                    <div className="grid grid-cols-1 md:grid-cols-[auto,1fr] gap-4 items-end">
                                        <Toggle checked={sel.tipMin !== null} onChange={v => updCost({ tipMin: v ? 1 : null })} label={t('board.tip')} />
                                        <Field label={t('board.tipMin', { currency })} hint={t('board.tipHint')}>
                                            {sel.tipMin !== null ? <NumberInput value={sel.tipMin} min={1} max={1000} onChange={v => upd({ tipMin: v })} /> : <input className={inputClass} disabled value="—" />}
                                        </Field>
                                    </div>
                                    {d.live ? bitsField(sel) : (
                                        <div className="flex items-center justify-between gap-3 p-3 rounded-lg border border-ds-border bg-ds-bg">
                                            <div>
                                                <p className="text-sm 3xl:text-base font-semibold text-ds-text">{t('board.bits')}</p>
                                                <p className="text-xs 3xl:text-sm text-ds-soft">{t('board.bitsSoon')}</p>
                                            </div>
                                            <Tag>{t('common.soon')}</Tag>
                                        </div>
                                    )}
                                    {d.live ? (
                                        <>
                                            <Toggle checked={sel.extensionFree} onChange={v => upd(v ? { extensionFree: true, bits: null } : { extensionFree: false })} label={t('board.extensionFree')} hint={t('board.extensionFreeHint')} />
                                            {(sel.extensionFree || sel.bits !== null) && !(d as LiveDraft).extensionOn && <Notice tone="warn">{t('board.extensionOff')}</Notice>}
                                            {sel.extensionFree && hasCost(sel) && <Notice tone="warn">{t('board.extensionFreeCost')}</Notice>}
                                        </>
                                    ) : <p className="text-xs 3xl:text-sm text-ds-soft">{t('board.extensionAlways')}</p>}
                                </div>
                            </Card>

                            <Card title={t('board.limitsTitle')} description={t('board.limitsDesc')}>
                                <div className="grid grid-cols-1 md:grid-cols-3 gap-4">
                                    <Field label={t('board.cooldown')} hint={t('board.cooldownHint')}><NumberInput value={sel.cooldown} min={0} max={3600} onChange={v => upd({ cooldown: v })} /></Field>
                                    <Field label={t('board.userCooldown')} hint={t('board.userCooldownHint')}><NumberInput value={sel.userCooldown} min={0} max={3600} onChange={v => upd({ userCooldown: v })} /></Field>
                                    <Field label={t('board.perStream')} hint={t('board.perStreamHint')}>
                                        <NumberInput value={sel.perStream ?? 0} min={0} max={999} onChange={v => upd({ perStream: v === 0 ? null : v })} />
                                    </Field>
                                </div>
                            </Card>

                            {d.live ? <ButtonLookCard d={d as LiveDraft} b={sel} upd={upd} onGoDesign={onGoDesign} /> : (
                            <Card title={t('board.customTitle')} description={t('board.customDesc')}>
                                <div className="space-y-4">
                                    <Toggle checked={sel.custom} onChange={v => upd({ custom: v })} label={t('board.customToggle')} hint={t('board.customHint')} />
                                    {!sel.custom ? (
                                        <p className="text-sm 3xl:text-base text-ds-soft">{t('board.usingGlobal')} <button type="button" className="underline font-bold text-ds-accent-text" onClick={onGoDesign}>{t('board.editGlobal')}</button></p>
                                    ) : (
                                        <>
                                            <Grid2>
                                                <Field label={t('board.animation')}>
                                                    <select className={inputClass} value={sel.animation} onChange={e => upd({ animation: e.target.value as BoardButton['animation'] })}>
                                                        <option value="global">{t('board.animGlobal')}</option>
                                                        <option value="animation">{t('board.animPick')}</option>
                                                        <option value="gif">{t('board.animGif')}</option>
                                                    </select>
                                                </Field>
                                                <Field label={t('board.animText')} hint={t('board.vars')}><input className={inputClass} value={sel.animationText} onChange={e => upd({ animationText: e.target.value })} /></Field>
                                            </Grid2>
                                            {sel.animation !== 'global' && <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={onGoDesign}>{t('board.openEditor')}</button>}
                                        </>
                                    )}
                                    <div className="pt-3 border-t border-ds-border space-y-3">
                                        <Field label={t('board.chat')}>
                                            <select className={inputClass} value={sel.chat} onChange={e => upd({ chat: e.target.value as BoardButton['chat'] })}>
                                                <option value="global">{t('board.chatGlobal')}</option>
                                                <option value="custom">{t('board.chatCustom')}</option>
                                                <option value="none">{t('board.chatNone')}</option>
                                            </select>
                                        </Field>
                                        {sel.chat === 'custom' && <Field label={t('board.chatText')} hint={t('board.vars')}><input className={inputClass} value={sel.chatText} onChange={e => upd({ chatText: e.target.value })} /></Field>}
                                    </div>
                                </div>
                            </Card>
                            )}

                            <Card title={t('visual.title')} description={t('visual.desc')}>
                                <div className="space-y-4">
                                    <div className="grid grid-cols-1 sm:grid-cols-3 gap-2">
                                        {(['decatron', 'own', 'none'] as const).map(v => (
                                            <button key={v} type="button" onClick={() => upd({ visual: v })}
                                                className={`text-left p-3 rounded-lg border transition-colors ${sel.visual === v ? 'border-ds-accent bg-ds-accent/10' : 'border-ds-border bg-ds-bg hover:border-ds-faint'}`}>
                                                <p className="font-bold text-sm 3xl:text-base text-ds-text">{t(`visual.${v}`)}</p>
                                                <p className="text-xs 3xl:text-sm text-ds-soft mt-0.5">{t(`visual.${v}Hint`)}</p>
                                            </button>
                                        ))}
                                    </div>
                                    {sel.visual === 'decatron' && (
                                        <>
                                            <div className="grid grid-cols-3 gap-2">
                                                {(['mascot', 'eq', 'waves'] as VisualStyle[]).map(v => (
                                                    <button key={v} type="button" onClick={() => upd({ visualStyle: v })}
                                                        className={`rounded-lg border p-2 transition-colors ${sel.visualStyle === v ? 'border-ds-accent bg-ds-accent/10' : 'border-ds-border bg-ds-bg hover:border-ds-faint'}`}>
                                                        <div className="h-20 3xl:h-24 flex items-center justify-center" style={{ fontSize: 9 }}><SoundVisual style={v} color={sel.visualColor} size="5rem" /></div>
                                                        <p className="mt-1 text-xs 3xl:text-sm font-bold text-ds-text text-center">{t(`visual.style.${v}`)}</p>
                                                    </button>
                                                ))}
                                            </div>
                                            <div className="flex flex-wrap items-center gap-3">
                                                <span className="text-xs 3xl:text-sm font-bold uppercase text-ds-soft">{t('visual.color')}</span>
                                                <input type="color" value={sel.visualColor} onChange={e => upd({ visualColor: e.target.value })} className="h-9 w-14 rounded border border-ds-border bg-transparent" />
                                                <span className="text-xs 3xl:text-sm text-ds-soft">{t('visual.colorHint')}</span>
                                            </div>
                                        </>
                                    )}
                                    {d.live && sel.visual === 'own' && <OwnImage b={sel} upd={upd} />}
                                    {!d.live && sel.visual === 'own' && (
                                        <div className="space-y-3">
                                            <div className="flex gap-2">
                                                <button type="button" className={sel.ownImage === 'upload' ? 'ds-btn ds-btn--primary ds-btn--sm' : 'ds-btn ds-btn--secondary ds-btn--sm'} onClick={() => upd({ ownImage: 'upload' })}><Upload className="w-4 h-4" />{t('visual.upload')}</button>
                                                <button type="button" className={sel.ownImage === 'url' ? 'ds-btn ds-btn--primary ds-btn--sm' : 'ds-btn ds-btn--secondary ds-btn--sm'} onClick={() => upd({ ownImage: 'url' })}>{t('visual.byUrl')}</button>
                                            </div>
                                            {sel.ownImage === 'url' ? <input className={inputClass} placeholder="https://…/imagen.gif" /> : <p className="text-xs 3xl:text-sm text-ds-soft">{t('visual.uploadHint')}</p>}
                                        </div>
                                    )}
                                    {sel.visual === 'none' && <Notice tone="info">{t('visual.noneNote')}</Notice>}
                                    <p className="text-xs 3xl:text-sm text-ds-soft">{t('visual.onlySound')}</p>
                                </div>
                            </Card>

                            {d.live && <EffectCard key={`fx-${sel.id}`} sounds={d.sounds} favs={d.favs} b={sel} upd={upd} onGoLibrary={onGoLibrary} />}

                            {d.live ? <ThumbCard b={sel} upd={upd} summary={`${t('board.summary')}: ${ways(sel).join(' · ') || t('board.noWay')}`} /> : (
                            <Card title={t('board.thumbTitle')} description={t('board.thumbDesc')}>
                                <div className="flex flex-wrap items-center gap-4">
                                    <div className="w-28 rounded-lg border border-ds-border bg-ds-bg p-2">
                                        <div className="h-14"><Waveform seed={sel.media[0]?.soundId ?? 1} bars={14} active /></div>
                                        <p className="mt-1 text-xs font-bold text-ds-text truncate">{sel.name}</p>
                                    </div>
                                    <div className="space-y-2">
                                        <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm">{t('board.thumbUpload')}</button>
                                        <p className="text-xs 3xl:text-sm text-ds-soft">{t('board.thumbHint')}</p>
                                    </div>
                                </div>
                                <p className="mt-4 text-xs 3xl:text-sm text-ds-soft">{t('board.summary')}: {ways(sel).join(' · ') || t(d.live ? 'board.noWay' : 'board.onlyExtension')}</p>
                            </Card>
                            )}
                        </>
                    )}
                </div>
            </div>

            {newProfile && (
                <Dialog title={t('board.newProfile')} onClose={() => setNewProfile(false)} footer={
                    <>
                        <button type="button" className="ds-btn ds-btn--secondary" onClick={() => setNewProfile(false)}>{t('common.cancel')}</button>
                        <button type="button" className="ds-btn ds-btn--primary" disabled={!profileName.trim()} onClick={() => { d.addProfile(profileName.trim()); setProfileName(''); setNewProfile(false); setSelId(null); }}>{t('common.create')}</button>
                    </>
                }>
                    <Field label={t('board.profileName')}><input className={inputClass} value={profileName} onChange={e => setProfileName(e.target.value)} placeholder={t('board.profileNamePh')} /></Field>
                    <p className="text-xs 3xl:text-sm text-ds-soft">{t('board.profileSwitch')}</p>
                </Dialog>
            )}

            {picking && sel && (
                <Dialog title={t('board.addMedia')} onClose={() => setPicking(false)}>
                    <div className="space-y-1 max-h-80 overflow-y-auto">
                        {d.sounds.filter(s => d.favs.has(s.id) || s.origin === 'mine').map(s => (
                            <button key={s.id} type="button" className="w-full flex items-center justify-between gap-3 p-2 rounded-lg border border-ds-border hover:border-ds-accent text-left"
                                onClick={() => { upd({ media: [...sel.media, { soundId: s.id, volume: 80 }] }); setPicking(false); }}>
                                <span className="font-semibold text-sm text-ds-text truncate">{s.name}</span>
                                <span className="text-xs text-ds-soft">{t(`origin.${s.origin}`)} · {fmtDuration(s.duration)}</span>
                            </button>
                        ))}
                    </div>
                    <p className="text-xs 3xl:text-sm text-ds-soft">{t('board.pickerHint')}</p>
                </Dialog>
            )}
        </div>
    );
}
