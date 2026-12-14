import { useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router-dom';
import { AlertTriangle, CheckCircle2, ImageDown, Loader2, Plus, Send, Trash2, XCircle } from 'lucide-react';
import { Card, Field, Toggle, NumberInput, Select, CopyButton, inputClass } from '../../../../components/overlay-editor/ui';
import { TtsSection } from '../../event-alerts-extension/components/TtsSection';
import { DEFAULT_TTS } from '../../event-alerts-extension/constants/defaults';
import type { GiftTreeCfg } from '../hooks/useGiftTreeConfig';
import type { ChatKind, GiftTreeChatSettings, TabId } from '../types';
import api from '../../../../services/api';
import TreeScene, { type PlacedGift } from '../../../../components/gift-tree/TreeScene';
import { ORNAMENTS, WRAPS, sceneUrl, treeUrl, type GiftSize } from '../../../../components/gift-tree/art';
import ShareDialog from '../../../../components/gift-tree/share/ShareDialog';
import type { PublicTree } from '../../../gift-tree-public/types';


interface Props { cfg: GiftTreeCfg }

function Notice({ tone, children }: { tone: 'warn' | 'ok' | 'danger'; children: React.ReactNode }) {
    const cls = tone === 'ok' ? 'border-ds-ok/40 bg-ds-ok/10 text-ds-ok'
        : tone === 'danger' ? 'border-ds-danger/40 bg-ds-danger/10 text-ds-danger'
            : 'border-ds-warn/40 bg-ds-warn/10 text-ds-warn';
    const Icon = tone === 'ok' ? CheckCircle2 : tone === 'danger' ? XCircle : AlertTriangle;
    return (
        <div className={`flex items-start gap-3 p-4 rounded-lg border text-sm 3xl:text-base ${cls}`}>
            <Icon className="w-5 h-5 shrink-0 mt-0.5" />
            <div className="min-w-0">{children}</div>
        </div>
    );
}

/** Mínimo en minutos ↔ "HH:MM" para el campo de hora. */
const toTime = (m: number) => `${String(Math.floor(m / 60)).padStart(2, '0')}:${String(m % 60).padStart(2, '0')}`;
const fromTime = (v: string) => { const [h, m] = v.split(':').map(Number); return (h || 0) * 60 + (m || 0); };

// ─────────────────────────────── Guía ───────────────────────────────

export function GuideTab({ cfg, onNavigate, onActivate }: Props & { onNavigate: (t: TabId) => void; onActivate: () => void }) {
    const { t } = useTranslation('gifttree');
    const s = cfg.server!;
    const ev = cfg.event!;
    const hasPayment = s.payments.paypal || s.payments.mercadoPago;
    const step = (n: number, title: string, body: React.ReactNode, done?: boolean) => (
        <div className="flex gap-4">
            <span className={`w-8 h-8 3xl:w-10 3xl:h-10 shrink-0 rounded-full font-black flex items-center justify-center text-sm 3xl:text-base ${done ? 'bg-ds-ok text-ds-on-accent' : 'bg-ds-accent text-ds-on-accent'}`}>{done ? '✓' : n}</span>
            <div className="flex-1 min-w-0 space-y-2">
                <h4 className="font-bold text-ds-text text-sm 3xl:text-base">{title}</h4>
                <div className="text-sm 3xl:text-base text-ds-soft space-y-2">{body}</div>
            </div>
        </div>
    );

    return (
        <div className="space-y-6">
            {!hasPayment && (
                <Notice tone="warn">
                    {t('guide.noPayment')}{' '}
                    <a href="/features/tips" className="underline font-bold">{t('guide.goTips')}</a>
                </Notice>
            )}
            {hasPayment && ev.status === 'draft' && (
                <Notice tone="warn">
                    {t('guide.draft')}{' '}
                    <button className="underline font-bold" onClick={onActivate}>{t('guide.activateNow')}</button>
                </Notice>
            )}
            {ev.status === 'active' && <Notice tone="ok">{t('guide.active')}</Notice>}
            {ev.status === 'closed' && <Notice tone="warn">{t('guide.closed')}</Notice>}

            <Card title={t('guide.title')} description={t('guide.description')}>
                <div className="space-y-6">
                    {step(1, t('guide.step1Title'), (
                        <>
                            <p>{t('guide.step1Body')}</p>
                            <ul className="space-y-1">
                                <li>PayPal: <b className={s.payments.paypal ? 'text-ds-ok' : 'text-ds-soft'}>{s.payments.paypal ? t('guide.connected') : t('guide.notConnected')}</b></li>
                                {s.payments.mercadoPagoAvailable && (
                                    <li>Mercado Pago: <b className={s.payments.mercadoPago ? 'text-ds-ok' : 'text-ds-soft'}>{s.payments.mercadoPago ? t('guide.connected') : t('guide.notConnected')}</b></li>
                                )}
                            </ul>
                            {!s.isOwner && <p className="text-ds-warn">{t('guide.ownerOnly')}</p>}
                        </>
                    ), hasPayment)}
                    {step(2, t('guide.step2Title'), (
                        <p>{t('guide.step2Body')} <button className="underline font-bold text-ds-accent-text" onClick={() => onNavigate('scene')}>{t('tabs.scene')}</button></p>
                    ))}
                    {step(3, t('guide.step3Title'), (
                        <p>{t('guide.step3Body')} <button className="underline font-bold text-ds-accent-text" onClick={() => onNavigate('amounts')}>{t('tabs.amounts')}</button></p>
                    ))}
                    {step(4, t('guide.step4Title'), <p>{t('guide.step4Body')}</p>, ev.status === 'active')}
                    {step(5, t('guide.step5Title'), (
                        <>
                            <p>{t('guide.step5Body')}</p>
                            <div className="flex flex-col sm:flex-row sm:items-center gap-2">
                                <code className="flex-1 min-w-0 truncate px-3 py-2 rounded-lg bg-ds-bg border border-ds-border text-ds-text text-xs 3xl:text-sm">{s.publicUrl}</code>
                                <CopyButton text={s.publicUrl} label={t('common.copy')} doneLabel={t('common.copied')} />
                            </div>
                        </>
                    ))}
                    {step(6, t('guide.step6Title'), (
                        <p>{t('guide.step6Body')} <button className="underline font-bold text-ds-accent-text" onClick={() => onNavigate('obsLink')}>{t('tabs.obsLink')}</button></p>
                    ))}
                    {step(7, t('guide.step7Title'), (
                        <p>{t('guide.step7Body')} <button className="underline font-bold text-ds-accent-text" onClick={() => onNavigate('reminders')}>{t('tabs.reminders')}</button></p>
                    ))}
                </div>
            </Card>

            <Card title={t('guide.rulesTitle')}>
                <ul className="list-disc pl-5 space-y-1.5 text-sm 3xl:text-base text-ds-soft">
                    <li>{t('guide.rule1')}</li>
                    <li>{t('guide.rule2')}</li>
                    <li>{t('guide.rule3')}</li>
                    <li>{t('guide.rule4')}</li>
                    <li>{t('guide.rule5')}</li>
                    <li>{t('guide.rule6')}</li>
                </ul>
                <p className="mt-4 text-sm 3xl:text-base text-ds-soft">
                    {t('guide.docsText')}{' '}
                    <Link to="/dashboard/docs/gift-tree/setup" className="font-bold text-ds-accent-text hover:underline">{t('guide.docs')} →</Link>
                </p>
            </Card>
        </div>
    );
}

// ─────────────────────────────── Evento ───────────────────────────────

export function EventTab({ cfg }: Props) {
    const { t } = useTranslation('gifttree');
    const ev = cfg.event!;
    const zones = useMemo(() => {
        try { return (Intl as any).supportedValuesOf('timeZone') as string[]; } catch { return [ev.timeZone]; }
    }, [ev.timeZone]);
    const zoneOptions = (zones.includes(ev.timeZone) ? zones : [ev.timeZone, ...zones]).map(z => ({ value: z, label: z }));

    return (
        <div className="space-y-6">
            <Card title={t('event.title')} description={t('event.description', { year: ev.year })}>
                <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
                    <Field label={t('event.status')} hint={t(`event.statusHint.${ev.status}`)}>
                        <Select value={ev.status} onChange={v => cfg.updateEvent({ status: v })}
                            options={(['draft', 'active', 'closed'] as const).map(v => ({ value: v, label: t(`status.${v}`) }))} />
                    </Field>
                    <Field label={t('event.currency')} hint={t('event.currencyHint')}>
                        <input className={inputClass} value={ev.currency} readOnly />
                    </Field>
                    <Field label={t('event.timeZone')} hint={t('event.timeZoneHint')}>
                        <Select value={ev.timeZone} onChange={v => cfg.updateEvent({ timeZone: v })} options={zoneOptions} />
                    </Field>
                    <Field label={t('event.unlockTime')} hint={t('event.unlockTimeHint')}>
                        <input type="time" className={inputClass} value={toTime(ev.unlockMinute)} onChange={e => cfg.updateEvent({ unlockMinute: fromTime(e.target.value) })} />
                    </Field>
                </div>
            </Card>
            <Card title={t('event.daysTitle')}>
                <p className="text-sm 3xl:text-base text-ds-soft">{t('event.daysBody', { first: ev.firstDay, last: ev.lastDay })}</p>
            </Card>
        </div>
    );
}

// ─────────────────────────────── Árbol y escena ───────────────────────────────

export function SceneTab({ cfg }: Props) {
    const { t } = useTranslation('gifttree');
    const s = cfg.server!;
    const ev = cfg.event!;
    const [slots, setSlots] = useState(false);
    const [still, setStill] = useState(false);
    // Regalos de ejemplo: muestran cómo se ve el árbol con algunos adornos de cada tamaño.
    const demo = useMemo<PlacedGift[]>(() => {
        const sizes: GiftSize[] = ['small', 'small', 'medium', 'small', 'large', 'small', 'medium', 'small', 'small', 'giant'];
        const tree = [1, 5, 9, 12, 16, 19, 23, 26, 30, 34, 37].map((slot, i) => ({
            id: `t${slot}`, zone: 'tree' as const, slot, kind: ORNAMENTS[i % ORNAMENTS.length], size: sizes[i % sizes.length],
        }));
        const under = [2, 4, 9, 11, 13].map((slot, i) => ({
            id: `u${slot}`, zone: 'under' as const, slot, kind: WRAPS[i % WRAPS.length], size: (['small', 'medium', 'large', 'small', 'giant'] as GiftSize[])[i],
        }));
        const room = [0, 1, 2].map(i => ({ id: `r${i}`, zone: 'room' as const, slot: i, kind: WRAPS[(i + 5) % WRAPS.length], size: 'small' as GiftSize }));
        return [...tree, ...under, ...room];
    }, []);
    const thumb = (items: string[], value: string, kind: 'trees' | 'scenes', onPick: (v: string) => void) => (
        <div className={`grid gap-2 ${kind === 'trees' ? 'grid-cols-3 sm:grid-cols-4 lg:grid-cols-5 2xl:grid-cols-7' : 'grid-cols-2 sm:grid-cols-3 lg:grid-cols-4'}`}>
            {items.map(k => (
                <button key={k} type="button" onClick={() => onPick(k)} aria-pressed={value === k}
                    className={`rounded-lg border-2 overflow-hidden text-left transition-colors ${value === k ? 'border-ds-accent' : 'border-ds-border hover:border-ds-accent/60'}`}>
                    <div className={`bg-ds-bg ${kind === 'trees' ? 'aspect-[2/3] p-1' : 'aspect-video'}`}>
                        <img src={kind === 'trees' ? treeUrl(k, true) : sceneUrl(k, true)} alt="" loading="lazy" draggable={false}
                            className={`w-full h-full ${kind === 'trees' ? 'object-contain' : 'object-cover'}`} />
                    </div>
                    <span className={`block px-2 py-1.5 text-xs 3xl:text-sm font-semibold truncate ${value === k ? 'bg-ds-accent/10 text-ds-text' : 'text-ds-soft'}`}>
                        {t(`catalog.${kind}.${k}`)}
                    </span>
                </button>
            ))}
        </div>
    );
    return (
        <div className="space-y-6">
            <Card title={t('scene.previewTitle')} description={t('scene.previewDescription')}>
                <div className="rounded-lg overflow-hidden border border-ds-border">
                    <TreeScene scene={ev.scene} tree={ev.treeVariant} gifts={demo} star={{ enabled: ev.starEnabled, holder: t('scene.demoStar') }}
                        decorations={cfg.goals.slice(0, 2).map(g => g.decorationKey)} sackCount={3} showSlots={slots} still={still}
                        labels={{ star: t('scene.demoStar'), sack: t('scene.sack') }} />
                </div>
                <div className="flex flex-wrap gap-x-6 gap-y-2 mt-3">
                    <Toggle label={t('scene.showSlots')} checked={slots} onChange={setSlots} />
                    <Toggle label={t('scene.still')} checked={still} onChange={setStill} />
                </div>
                <p className="text-xs 3xl:text-sm text-ds-soft mt-2">{t('scene.demoNote')}</p>
            </Card>
            <Card title={t('scene.treeTitle')} description={t('scene.treeDescription')}>
                {thumb(s.catalog.trees, ev.treeVariant, 'trees', v => cfg.updateEvent({ treeVariant: v }))}
                <p className="text-xs 3xl:text-sm text-ds-soft mt-3">{t('scene.slots', { tree: ev.treeSlots, under: ev.underSlots })}</p>
            </Card>
            <Card title={t('scene.sceneTitle')} description={t('scene.sceneDescription')}>
                {thumb(s.catalog.scenes, ev.scene, 'scenes', v => cfg.updateEvent({ scene: v }))}
            </Card>
        </div>
    );
}

// ─────────────────────────────── Montos y tamaños ───────────────────────────────

export function AmountsTab({ cfg }: Props) {
    const { t } = useTranslation('gifttree');
    const ev = cfg.event!;
    const min = cfg.server!.limits.platformMinUsd;
    const ordered = ev.minAmountUsd >= min && ev.sizeMediumUsd >= ev.minAmountUsd && ev.sizeLargeUsd > ev.sizeMediumUsd && ev.sizeGiantUsd > ev.sizeLargeUsd;
    return (
        <div className="space-y-6">
            <Card title={t('amounts.title')} description={t('amounts.description')}>
                <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
                    <Field label={t('amounts.min')} hint={t('amounts.minHint', { min })}>
                        <NumberInput value={ev.minAmountUsd} min={min} max={10000} step={0.5} onChange={v => cfg.updateEvent({ minAmountUsd: v })} />
                    </Field>
                </div>
            </Card>
            <Card title={t('amounts.sizesTitle')} description={t('amounts.sizesDescription')}>
                <div className="grid grid-cols-1 md:grid-cols-3 gap-4">
                    <Field label={t('amounts.medium')}><NumberInput value={ev.sizeMediumUsd} min={min} max={10000} step={0.5} onChange={v => cfg.updateEvent({ sizeMediumUsd: v })} /></Field>
                    <Field label={t('amounts.large')} hint={t('amounts.largeHint')}><NumberInput value={ev.sizeLargeUsd} min={min} max={10000} step={0.5} onChange={v => cfg.updateEvent({ sizeLargeUsd: v })} /></Field>
                    <Field label={t('amounts.giant')} hint={t('amounts.giantHint')}><NumberInput value={ev.sizeGiantUsd} min={min} max={10000} step={1} onChange={v => cfg.updateEvent({ sizeGiantUsd: v })} /></Field>
                </div>
                <ul className="mt-4 space-y-1 text-sm 3xl:text-base text-ds-soft">
                    <li>{t('amounts.summarySmall', { from: ev.minAmountUsd, to: ev.sizeMediumUsd })}</li>
                    <li>{t('amounts.summaryMedium', { from: ev.sizeMediumUsd, to: ev.sizeLargeUsd })}</li>
                    <li>{t('amounts.summaryLarge', { from: ev.sizeLargeUsd, to: ev.sizeGiantUsd })}</li>
                    <li>{t('amounts.summaryGiant', { from: ev.sizeGiantUsd })}</li>
                </ul>
                {!ordered && <div className="mt-4"><Notice tone="danger">{t('errors.invalid_sizes')}</Notice></div>}
                <p className="text-xs 3xl:text-sm text-ds-soft mt-3">{t('amounts.usdNote', { currency: ev.currency })}</p>
            </Card>
            <Card title={t('amounts.starTitle')}>
                <Toggle checked={ev.starEnabled} onChange={v => cfg.updateEvent({ starEnabled: v })} label={t('amounts.star')} hint={t('amounts.starHint')} />
            </Card>
        </div>
    );
}

// ─────────────────────────────── Metas del salón ───────────────────────────────

export function GoalsTab({ cfg }: Props) {
    const { t } = useTranslation('gifttree');
    const s = cfg.server!;
    const goals = cfg.goals;
    const set = (i: number, patch: Partial<typeof goals[number]>) => cfg.updateGoals(goals.map((g, j) => j === i ? { ...g, ...patch } : g));
    const add = () => {
        const next = (goals.length ? Math.max(...goals.map(g => g.threshold)) : 0) + 10;
        const used = new Set(goals.map(g => g.decorationKey));
        cfg.updateGoals([...goals, { threshold: next, decorationKey: s.catalog.decorations.find(d => !used.has(d)) ?? s.catalog.decorations[0], label: '' }]);
    };
    const thresholds = goals.map(g => g.threshold);
    const duplicated = new Set(thresholds.filter((v, i) => thresholds.indexOf(v) !== i));

    return (
        <Card title={t('goals.title')} description={t('goals.description')}
            actions={<button className="ds-btn ds-btn--secondary ds-btn--sm" onClick={add} disabled={goals.length >= s.limits.maxGoals}><Plus className="w-4 h-4" />{t('goals.add')}</button>}>
            <p className="text-sm 3xl:text-base text-ds-soft mb-4">{t('goals.progress', { gifts: s.summary.paidGifts, reached: s.summary.goalsReached, total: goals.length })}</p>
            {goals.length === 0 && <p className="text-sm 3xl:text-base text-ds-soft">{t('goals.empty')}</p>}
            <div className="space-y-3">
                {goals.map((g, i) => (
                    <div key={i} className="grid grid-cols-1 sm:grid-cols-[8rem_1fr_1fr_auto] gap-2 items-end p-3 rounded-lg border border-ds-border bg-ds-bg">
                        <Field label={t('goals.threshold')}>
                            <NumberInput value={g.threshold} min={1} max={100000} onChange={v => set(i, { threshold: Math.round(v) })} />
                        </Field>
                        <Field label={t('goals.decoration')}>
                            <Select value={g.decorationKey} onChange={v => set(i, { decorationKey: v })}
                                options={s.catalog.decorations.map(d => ({ value: d, label: t(`catalog.decorations.${d}`) }))} />
                        </Field>
                        <Field label={t('goals.label')}>
                            <input className={inputClass} maxLength={60} value={g.label ?? ''} placeholder={t(`catalog.decorations.${g.decorationKey}`)} onChange={e => set(i, { label: e.target.value })} />
                        </Field>
                        <button className="ds-btn ds-btn--secondary ds-icon-btn" aria-label={t('goals.remove')} onClick={() => cfg.updateGoals(goals.filter((_, j) => j !== i))}>
                            <Trash2 className="w-4 h-4" />
                        </button>
                        {duplicated.has(g.threshold) && <p className="sm:col-span-4 text-xs 3xl:text-sm text-ds-danger">{t('errors.duplicate_goal')}</p>}
                    </div>
                ))}
            </div>
        </Card>
    );
}

// ─────────────────────────────── Apertura ───────────────────────────────

export function OpeningTab({ cfg }: Props) {
    const { t } = useTranslation('gifttree');
    const st = cfg.settings;
    const option = (value: 'manual' | 'auto') => (
        <label key={value} className={`flex items-start gap-3 p-4 rounded-lg border cursor-pointer ${st.openMode === value ? 'border-ds-accent bg-ds-accent/10' : 'border-ds-border bg-ds-bg'}`}>
            <input type="radio" className="mt-1" checked={st.openMode === value} onChange={() => cfg.updateSettings({ openMode: value })} />
            <span>
                <span className="block font-bold text-ds-text text-sm 3xl:text-base">{t(`opening.${value}`)}</span>
                <span className="block text-xs 3xl:text-sm text-ds-soft mt-0.5">{t(`opening.${value}Hint`)}</span>
            </span>
        </label>
    );
    return (
        <div className="space-y-6">
            <Card title={t('opening.title')} description={t('opening.description')}>
                <div className="grid grid-cols-1 md:grid-cols-2 gap-3">{option('manual')}{option('auto')}</div>
            </Card>
            <Card title={t('opening.chatTitle')}>
                <Toggle checked={st.announceOpenings} onChange={v => cfg.updateSettings({ announceOpenings: v })} label={t('opening.announce')} hint={t('opening.announceHint')} />
            </Card>
        </div>
    );
}

// ─────────────────────────────── Voz ───────────────────────────────

export function VoiceTab({ cfg }: Props) {
    const { t } = useTranslation('gifttree');
    const voice = cfg.settings.voice ?? { ...DEFAULT_TTS };
    return (
        <div className="space-y-6">
            <Card title={t('voice.title')} description={t('voice.description')}>
                <TtsSection
                    config={voice}
                    onChange={patch => cfg.updateSettings({ voice: { ...voice, ...patch } })}
                    messageVariables="({username}, {amount}, {day})"
                    hasUserMessage
                    suggestedTemplate={t('voice.suggested')}
                    eventType="tips"
                />
            </Card>
        </div>
    );
}

// ─────────────────────────────── Recordatorios ───────────────────────────────

export function RemindersTab({ cfg }: Props) {
    const { t } = useTranslation('gifttree');
    const st = cfg.settings;
    const chat = st.chat;
    const lim = cfg.server!.limits.chat ?? { maxMessage: 300, maxCooldownSeconds: 60, maxGraceMinutes: 120, minStartDelay: 1, maxStartDelay: 240, minSummaryFrom: 2, maxSummaryFrom: 100 };
    const setChat = (patch: Partial<GiftTreeChatSettings>) => cfg.updateSettings({ chat: { ...chat, ...patch } });
    const [hour, setHour] = useState(2);
    const addHour = () => {
        if (hour < 1 || hour > 48 || st.reminderHours.includes(hour) || st.reminderHours.length >= 6) return;
        cfg.updateSettings({ reminderHours: [...st.reminderHours, hour].sort((a, b) => b - a) });
    };
    const clamp = (v: number, min: number, max: number) => Math.min(max, Math.max(min, Math.round(v || 0)));

    return (
        <div className="space-y-6">
            <ChatWhere cfg={cfg} />

            <Card title={t('reminders.title')} description={t('reminders.description')}>
                <div className="space-y-5">
                    <Toggle checked={st.remindersEnabled} onChange={v => cfg.updateSettings({ remindersEnabled: v })} label={t('reminders.enabled')} hint={t('reminders.enabledHint')} />
                    <Field label={t('reminders.hours')} hint={t('reminders.hoursHint')}>
                        <div className="flex flex-wrap items-center gap-2">
                            {st.reminderHours.map(h => (
                                <span key={h} className="inline-flex items-center gap-1 px-3 py-1.5 rounded-full border border-ds-border bg-ds-bg text-sm 3xl:text-base text-ds-text">
                                    {t('reminders.hoursBefore', { count: h })}
                                    <button aria-label={t('reminders.removeHour')} onClick={() => cfg.updateSettings({ reminderHours: st.reminderHours.filter(x => x !== h) })} className="text-ds-soft hover:text-ds-danger">×</button>
                                </span>
                            ))}
                            <div className="flex items-center gap-2">
                                <div className="w-24"><NumberInput value={hour} min={1} max={48} onChange={v => setHour(Math.round(v))} /></div>
                                <button className="ds-btn ds-btn--secondary ds-btn--sm" onClick={addHour} disabled={st.reminderHours.length >= 6}><Plus className="w-4 h-4" />{t('reminders.addHour')}</button>
                            </div>
                        </div>
                    </Field>
                    <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
                        <Field label={t('reminders.grace')} hint={t('reminders.graceHint')}>
                            <NumberInput value={chat.reminderGraceMinutes} min={0} max={lim.maxGraceMinutes} onChange={v => setChat({ reminderGraceMinutes: clamp(v, 0, lim.maxGraceMinutes) })} />
                        </Field>
                        <div className="md:pt-6">
                            <Toggle checked={chat.reminderOnlyWithGifts} onChange={v => setChat({ reminderOnlyWithGifts: v })} label={t('reminders.onlyWithGifts')} hint={t('reminders.onlyWithGiftsHint')} />
                        </div>
                    </div>
                    <ChatMessage cfg={cfg} kind="reminder" value={st.reminderMessage} max={cfg.server!.limits.maxReminderMessage}
                        onChange={v => cfg.updateSettings({ reminderMessage: v })} />
                </div>
            </Card>

            <Card title={t('reminders.startTitle')} description={t('reminders.startDescription')}>
                <div className="space-y-5">
                    <Toggle checked={chat.startEnabled} onChange={v => setChat({ startEnabled: v })} label={t('reminders.startEnabled')} hint={t('reminders.startEnabledHint')} />
                    <Field label={t('reminders.startDelay')} hint={t('reminders.startDelayHint')}>
                        <div className="w-32"><NumberInput value={chat.startDelayMinutes} min={lim.minStartDelay} max={lim.maxStartDelay} onChange={v => setChat({ startDelayMinutes: clamp(v, lim.minStartDelay, lim.maxStartDelay) })} /></div>
                    </Field>
                    <ChatMessage cfg={cfg} kind="start" value={chat.startMessage} max={lim.maxMessage} onChange={v => setChat({ startMessage: v })} />
                </div>
            </Card>

            <Card title={t('reminders.giftsTitle')} description={t('reminders.giftsDescription')}>
                <div className="space-y-5">
                    <Toggle checked={chat.giftEnabled} onChange={v => setChat({ giftEnabled: v })} label={t('reminders.giftEnabled')} hint={t('reminders.giftEnabledHint')} />
                    <Field label={t('reminders.giftMin')} hint={t('reminders.giftMinHint')}>
                        <div className="w-32"><NumberInput value={chat.giftMinUsd} min={0} max={10000} step={0.5} onChange={v => setChat({ giftMinUsd: Math.min(10000, Math.max(0, v || 0)) })} /></div>
                    </Field>
                    <ChatMessage cfg={cfg} kind="gift" value={chat.giftMessage} max={lim.maxMessage} onChange={v => setChat({ giftMessage: v })} />
                    <div className="border-t border-ds-border pt-5 space-y-5">
                        <Toggle checked={chat.starEnabled} onChange={v => setChat({ starEnabled: v })} label={t('reminders.starEnabled')} hint={cfg.event!.starEnabled ? t('reminders.starEnabledHint') : t('reminders.starOff')} />
                        <ChatMessage cfg={cfg} kind="star" value={chat.starMessage} max={lim.maxMessage} onChange={v => setChat({ starMessage: v })} />
                    </div>
                </div>
            </Card>

            <Card title={t('reminders.openingsTitle')} description={t('reminders.openingsDescription')}>
                <div className="space-y-5">
                    <Toggle checked={st.announceOpenings} onChange={v => cfg.updateSettings({ announceOpenings: v })} label={t('opening.announce')} hint={t('opening.announceHint')} />
                    <ChatMessage cfg={cfg} kind="opening" value={chat.openingMessage} max={lim.maxMessage} onChange={v => setChat({ openingMessage: v })} />
                    <Field label={t('reminders.summaryFrom')} hint={t('reminders.summaryFromHint')}>
                        <div className="w-32"><NumberInput value={chat.openingSummaryFrom} min={lim.minSummaryFrom} max={lim.maxSummaryFrom} onChange={v => setChat({ openingSummaryFrom: clamp(v, lim.minSummaryFrom, lim.maxSummaryFrom) })} /></div>
                    </Field>
                    <ChatMessage cfg={cfg} kind="openingSummary" value={chat.openingSummaryMessage} max={lim.maxMessage} onChange={v => setChat({ openingSummaryMessage: v })} />
                </div>
            </Card>

            <Card title={t('reminders.goalsTitle')}>
                <div className="space-y-5">
                    <Toggle checked={st.announceGoals} onChange={v => cfg.updateSettings({ announceGoals: v })} label={t('reminders.announceGoals')} hint={t('reminders.announceGoalsHint')} />
                    <ChatMessage cfg={cfg} kind="goal" value={chat.goalMessage} max={lim.maxMessage} onChange={v => setChat({ goalMessage: v })} />
                </div>
            </Card>
        </div>
    );
}

interface ChatPlatformStatus { connected: boolean; botEnabled: boolean; live: boolean | null }

/** Dónde escribe el bot: Twitch y Kick con su estado (conectado, bot activo, en vivo ahora), interruptores y espera entre mensajes. */
function ChatWhere({ cfg }: Props) {
    const { t } = useTranslation('gifttree');
    const chat = cfg.settings.chat;
    const lim = cfg.server!.limits.chat;
    const [status, setStatus] = useState<{ twitch: ChatPlatformStatus; kick: ChatPlatformStatus } | null>(null);
    const [failed, setFailed] = useState(false);
    useEffect(() => {
        let alive = true;
        api.get('/gift-tree/chat-status')
            .then(r => { if (alive) setStatus({ twitch: r.data.twitch, kick: r.data.kick }); })
            .catch(() => { if (alive) setFailed(true); });
        return () => { alive = false; };
    }, []);

    const row = (platform: 'twitch' | 'kick') => {
        const p = status?.[platform];
        const on = chat[platform];
        let text: string; let tone: string;
        if (!status) { text = failed ? t('reminders.statusUnknown') : t('reminders.statusLoading'); tone = 'text-ds-soft'; }
        else if (!p!.connected) { text = t('reminders.statusNotConnected'); tone = 'text-ds-soft'; }
        else if (!p!.botEnabled) { text = t('reminders.statusBotOff'); tone = 'text-ds-warn'; }
        else if (p!.live === true) { text = t('reminders.statusLive'); tone = 'text-ds-ok'; }
        else if (p!.live === false) { text = t('reminders.statusOffline'); tone = 'text-ds-soft'; }
        else { text = t('reminders.statusLiveUnknown'); tone = 'text-ds-soft'; }
        return (
            <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-2 p-3 rounded-lg border border-ds-border bg-ds-bg">
                <Toggle checked={on} disabled={!!status && !p!.connected} onChange={v => cfg.updateSettings({ chat: { ...chat, [platform]: v } })}
                    label={platform === 'twitch' ? 'Twitch' : 'Kick'} />
                <span className={`text-sm 3xl:text-base ${tone}`}>{text}</span>
            </div>
        );
    };

    return (
        <Card title={t('reminders.whereTitle')} description={t('reminders.whereDescription')}>
            <div className="space-y-3">
                {row('twitch')}
                {row('kick')}
                {status && (status.twitch.connected && !status.twitch.botEnabled || status.kick.connected && !status.kick.botEnabled) && (
                    <Notice tone="warn">{t('reminders.botOffNotice')}</Notice>
                )}
                <Field label={t('reminders.cooldown')} hint={t('reminders.cooldownHint')}>
                    <div className="w-32"><NumberInput value={chat.cooldownSeconds} min={0} max={lim?.maxCooldownSeconds ?? 60}
                        onChange={v => cfg.updateSettings({ chat: { ...chat, cooldownSeconds: Math.min(lim?.maxCooldownSeconds ?? 60, Math.max(0, Math.round(v || 0))) } })} /></div>
                </Field>
            </div>
        </Card>
    );
}

const CHAT_VARS: Record<ChatKind, string[]> = {
    reminder: ['hours', 'day', 'url'],
    start: ['count', 'day', 'url'],
    gift: ['user', 'amount', 'day', 'url'],
    star: ['user', 'amount', 'url'],
    opening: ['user', 'amount', 'day', 'url'],
    openingSummary: ['count', 'day', 'url'],
    goal: ['count', 'decoration', 'url'],
};

/** Texto de un mensaje del chat con sus variables y el botón «Probar en el chat» (usa lo escrito aunque no esté guardado). */
function ChatMessage({ cfg, kind, value, max, onChange }: Props & { kind: ChatKind; value: string; max: number; onChange: (v: string) => void }) {
    const { t } = useTranslation('gifttree');
    const [busy, setBusy] = useState(false);
    const [result, setResult] = useState<{ tone: 'ok' | 'warn' | 'danger'; text: string } | null>(null);
    const vars = CHAT_VARS[kind].map(v => `{${v}}`).join(', ');

    const test = async () => {
        setBusy(true);
        setResult(null);
        try {
            const res = await api.post('/gift-tree/chat-test', { kind, settings: cfg.settings });
            const rows: { platform: string; sent: boolean; reason: string | null; live: boolean | null }[] = res.data.results ?? [];
            const name = (p: string) => (p === 'twitch' ? 'Twitch' : 'Kick');
            const sent = rows.filter(r => r.sent).map(r => name(r.platform));
            const problems = rows.filter(r => !r.sent && r.reason !== 'not_connected')
                .map(r => `${name(r.platform)}: ${t(`reminders.testReason.${r.reason}`)}.`);
            const offline = rows.some(r => r.sent && r.live !== true);
            const parts: string[] = [];
            if (sent.length > 0) parts.push(t('reminders.testSent', { platforms: sent.join(t('reminders.and')) }));
            else parts.push(t('reminders.testNothing'));
            parts.push(...problems);
            if (offline) parts.push(t('reminders.testOffline'));
            setResult({ tone: sent.length === 0 ? 'danger' : problems.length > 0 || offline ? 'warn' : 'ok', text: parts.join(' ') });
        } catch (err: unknown) {
            const code = (err as { response?: { data?: { error?: string } } })?.response?.data?.error ?? '';
            setResult({ tone: 'danger', text: code && code !== 'invalid_kind' ? t(`errors.${code}`, { defaultValue: t('reminders.testFailed') }) : t('reminders.testFailed') });
        } finally {
            setBusy(false);
        }
    };

    return (
        <Field label={t(`reminders.msg.${kind}`)} hint={t('reminders.varsHint', { vars })}>
            <textarea className={`${inputClass} min-h-[4.5rem]`} maxLength={max} value={value}
                placeholder={t(`reminders.default.${kind}`)} onChange={e => onChange(e.target.value)} />
            <div className="mt-2 flex flex-wrap items-center gap-3">
                <button className="ds-btn ds-btn--secondary ds-btn--sm inline-flex items-center gap-1.5" onClick={test} disabled={busy}>
                    <Send className="w-4 h-4" />{busy ? t('reminders.testing') : t('reminders.test')}
                </button>
                <span className="text-xs 3xl:text-sm text-ds-soft">{value.length}/{max}</span>
            </div>
            {result && <div className="mt-2"><Notice tone={result.tone}>{result.text}</Notice></div>}
        </Field>
    );
}

// ─────────────────────────────── Moderación ───────────────────────────────

export function ModerationTab({ cfg }: Props) {
    const { t } = useTranslation('gifttree');
    const st = cfg.settings;
    const toggleRole = (role: string, on: boolean) =>
        cfg.updateSettings({ moderatorRoles: on ? [...st.moderatorRoles.filter(r => r !== role), role] : st.moderatorRoles.filter(r => r !== role) });
    const sum = cfg.server!.summary;
    const modUrl = `${cfg.server!.publicUrl}?mod=1`;
    return (
        <div className="space-y-6">
            {sum.openReports > 0 && <Notice tone="warn">{t('moderation.openReports', { count: sum.openReports })}</Notice>}
            <Card title={t('moderation.queueTitle')} description={t('moderation.queueDescription')}>
                <dl className="grid grid-cols-2 md:grid-cols-4 gap-3">
                    {([['pendingDrawings', sum.pendingDrawings], ['openReportsLabel', sum.openReports], ['hiddenGifts', sum.hiddenGifts], ['blockedDonors', sum.blockedDonors]] as const).map(([k, v]) => (
                        <div key={k} className="rounded-lg border border-ds-border bg-ds-bg p-3">
                            <dt className="text-xs 3xl:text-sm text-ds-soft">{t(`moderation.${k}`)}</dt>
                            <dd className="text-2xl 3xl:text-3xl font-black text-ds-text">{v}</dd>
                        </div>
                    ))}
                </dl>
                <a href={modUrl} target="_blank" rel="noreferrer" className="mt-4 inline-flex items-center gap-2 px-4 py-2 rounded-lg bg-ds-accent text-white text-sm font-bold hover:opacity-90">{t('moderation.openQueue')}</a>
                <p className="mt-2 text-xs 3xl:text-sm text-ds-soft">{t('moderation.openQueueHint')}</p>
            </Card>
            <Card title={t('moderation.whoTitle')} description={t('moderation.whoDescription')}>
                <div className="space-y-4">
                    <Toggle checked={st.moderatorRoles.includes('moderator')} onChange={v => toggleRole('moderator', v)} label={t('moderation.moderators')} />
                    <Toggle checked={st.moderatorRoles.includes('lead_moderator')} onChange={v => toggleRole('lead_moderator', v)} label={t('moderation.leadModerators')} hint={t('moderation.leadModeratorsHint')} />
                </div>
                <p className="mt-4 text-xs 3xl:text-sm text-ds-soft">{t('moderation.editorsNote')}</p>
                {st.moderatorRoles.includes('moderator') && sum.modCheckUnavailable && (
                    <div className="mt-4"><Notice tone="warn">
                        {t('moderation.modCheckUnavailable')}{' '}
                        <a className="underline" href={`/api/auth/login?redirect=${encodeURIComponent('/features/gift-tree')}`}>{t('moderation.reauth')}</a>
                    </Notice></div>
                )}
            </Card>
            <Card title={t('moderation.contentTitle')}>
                <div className="space-y-4">
                    <Toggle checked={st.useWordFilter} onChange={v => cfg.updateSettings({ useWordFilter: v })} label={t('moderation.wordFilter')} hint={t('moderation.wordFilterHint')} />
                    <Toggle checked={st.allowDrawings} onChange={v => cfg.updateSettings({ allowDrawings: v })} label={t('moderation.drawings')} hint={t('moderation.drawingsHint')} />
                    <Toggle checked={st.allowAnonymous} onChange={v => cfg.updateSettings({ allowAnonymous: v })} label={t('moderation.anonymous')} hint={t('moderation.anonymousHint')} />
                    <Toggle checked={st.allowEmailNotify} onChange={v => cfg.updateSettings({ allowEmailNotify: v })} label={t('moderation.email')} hint={t('moderation.emailHint')} />
                </div>
            </Card>
        </div>
    );
}

// ─────────────────────────────── Promoción ───────────────────────────────

export function PromotionTab({ cfg, onNavigate }: Props & { onNavigate?: (t: TabId) => void }) {
    const { t } = useTranslation('gifttree');
    const st = cfg.settings;
    return (
        <div className="space-y-4">
        <ShareImagesCard channel={cfg.server?.channel} />
        <Card title={t('promotion.title')} description={t('promotion.description')}>
            <div className="space-y-4">
                <Toggle checked={st.showQrOnOverlay} onChange={v => cfg.updateSettings({ showQrOnOverlay: v })} label={t('promotion.qr')} hint={t('promotion.qrHint')} />
                <Toggle checked={st.showBrandOnOverlay} onChange={v => cfg.updateSettings({ showBrandOnOverlay: v })} label={t('promotion.brand')} hint={t('promotion.brandHint')} />
                {onNavigate && (
                    <p className="text-sm 3xl:text-base text-ds-soft">
                        {t('promotion.whereHint')}{' '}
                        <button className="underline font-bold text-ds-accent-text" onClick={() => onNavigate('obsEditor')}>{t('tabs.obsEditor')}</button>
                    </p>
                )}
            </div>
        </Card>
        </div>
    );
}

/** Imágenes para compartir (A8a): abre el mismo diálogo que la página pública, con el árbol tal como está guardado. */
function ShareImagesCard({ channel }: { channel: string | null | undefined }) {
    const { t } = useTranslation('gifttree');
    const [data, setData] = useState<PublicTree | null>(null);
    const [state, setState] = useState<'idle' | 'loading' | 'none' | 'error'>('idle');
    const open = async () => {
        if (!channel) { setState('none'); return; }
        setState('loading');
        try {
            const res = await api.get(`/gift-tree/public/${encodeURIComponent(channel.toLowerCase())}`);
            setData(res.data); setState('idle');
        } catch (err: any) { setState(err?.response?.status === 404 ? 'none' : 'error'); }
    };
    return (
        <Card title={t('share.panelTitle')} description={t('share.panelDescription')}>
            <div className="space-y-3">
                <button type="button" onClick={open} disabled={state === 'loading'}
                    className="inline-flex items-center gap-2 px-4 py-2.5 rounded-lg bg-ds-accent hover:bg-ds-accent-hover text-ds-on-accent text-sm 3xl:text-base font-bold disabled:opacity-60">
                    {state === 'loading' ? <Loader2 className="w-4 h-4 animate-spin" /> : <ImageDown className="w-4 h-4" />}{t('share.panelButton')}
                </button>
                <p className="text-xs 3xl:text-sm text-ds-soft">{t('share.panelSavedHint')}</p>
                {state === 'none' && <Notice tone="warn">{t('share.panelNoEvent')}</Notice>}
                {state === 'error' && <Notice tone="danger">{t('share.panelError')}</Notice>}
            </div>
            {data && <ShareDialog data={data} onClose={() => setData(null)} />}
        </Card>
    );
}
