import { useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { CalendarPlus, Pencil } from 'lucide-react';
import api from '../../../../services/api';
import { Card, Field, Select, Toggle, inputClass } from '../../../../components/overlay-editor/ui';
import { run, type SeriesEdit } from '../hooks';
import type { SeriesEvent, SeriesEventDate } from '../types';
import { ConfirmButton, Grid2, Notice, area, muted } from './ui';

const MINE = Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC';
const LENGTHS = [30, 60, 90, 120, 180, 240, 360];
/** Cuántas fechas se ven de cada evento antes de pedir el resto. */
const FIRST = 3;
const empty = (timeZone: string) => ({ id: null as number | null, title: '', note: '', start: '', timeZone, minutes: null as number | null, weekly: false, until: '' });

/** Calendario de la serie: se publica al momento, sin el botón «Guardar». Las fechas las calcula el servidor. */
export default function CalendarTab({ edit, max, onDone }: { edit: SeriesEdit; max: number; onDone: (code: string | null, ok?: string) => void }) {
    const { t, i18n } = useTranslation('series');
    const id = edit.draft!.id, events = edit.events;
    const [form, setForm] = useState(() => empty(MINE));
    const [busy, setBusy] = useState(false);
    const [moving, setMoving] = useState<{ event: number; date: string; to: string } | null>(null);
    const [open, setOpen] = useState<number | null>(null);
    const top = useRef<HTMLDivElement>(null);
    const zones = useMemo(() => {
        let all: string[] = [];
        try { all = (Intl as unknown as { supportedValuesOf(k: string): string[] }).supportedValuesOf('timeZone'); } catch { /* navegador antiguo: queda la propia */ }
        return [...new Set([MINE, form.timeZone, ...all, 'UTC'])].map(z => ({ value: z, label: z.replaceAll('_', ' ') }));
    }, [form.timeZone]);

    const when = (iso: string, timeZone?: string) => new Date(iso).toLocaleString(i18n.language, { weekday: 'short', day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit', timeZone });
    /** «2027-01-09T20:00» es la hora del evento, no la de quien mira: se escribe tal cual. */
    const local = (text: string, options: Intl.DateTimeFormatOptions) => new Date(`${text}:00Z`).toLocaleString(i18n.language, { ...options, timeZone: 'UTC' });
    const length = (m: number) => (m < 60 ? t('calendar.minutes', { n: m }) : t('calendar.hours', { n: (m / 60).toLocaleString(i18n.language, { maximumFractionDigits: 2 }) }));

    const act = async (work: () => Promise<{ data: { events: SeriesEvent[] } }>, ok: string) => {
        setBusy(true);
        const code = await run(async () => { edit.setEvents((await work()).data.events); });
        setBusy(false);
        onDone(code, ok);
        return !code;
    };
    const send = async () => {
        const body = { title: form.title, note: form.note, start: form.start, timeZone: form.timeZone, minutes: form.minutes, weekly: form.weekly, until: form.weekly ? form.until || null : null };
        const ok = await act(() => (form.id == null ? api.post(`/series/${id}/events`, body) : api.put(`/series/${id}/events/${form.id}`, body)), form.id == null ? 'calendar.added' : 'calendar.saved');
        if (ok) setForm(empty(form.timeZone));
    };
    const change = async (e: SeriesEvent, d: SeriesEventDate, body: { canceled: boolean; to?: string }, ok: string) => {
        if (await act(() => api.put(`/series/${id}/events/${e.id}/dates/${d.date}`, body), ok)) setMoving(null);
    };
    const load = (e: SeriesEvent) => { setForm({ id: e.id, title: e.title, note: e.note, start: e.start, timeZone: e.timeZone, minutes: e.minutes ?? null, weekly: e.weekly, until: e.until ?? '' }); top.current?.scrollIntoView({ block: 'start' }); };

    const active = events.filter(e => e.dates.length > 0), done = events.filter(e => e.dates.length === 0);
    const full = active.length >= max && (form.id == null || done.some(e => e.id === form.id));
    const lengths = [...new Set([...LENGTHS, ...(form.minutes ? [form.minutes] : [])])].sort((a, b) => a - b);

    const row = (e: SeriesEvent) => (
        <li key={e.id} className="py-4 first:pt-0 last:pb-0" data-testid="event">
            <div className="flex flex-col sm:flex-row gap-3 sm:items-start">
                <div className="flex-1 min-w-0">
                    <p className="font-bold text-ds-text text-sm 3xl:text-base break-words">{e.title}</p>
                    <p className="text-xs 3xl:text-sm text-ds-soft break-words">
                        {e.weekly
                            ? t(e.until ? 'calendar.weeklyUntil' : 'calendar.weeklyOn', { day: local(e.start, { weekday: 'long' }), time: local(e.start, { hour: '2-digit', minute: '2-digit' }), until: e.until ? local(`${e.until}T00:00`, { dateStyle: 'medium' }) : '' })
                            : local(e.start, { dateStyle: 'medium', timeStyle: 'short' })}
                        {` · ${e.timeZone.replaceAll('_', ' ')}`}{e.minutes ? ` · ${length(e.minutes)}` : ''}
                    </p>
                    {e.note && <p className="mt-2 text-sm 3xl:text-base text-ds-soft whitespace-pre-line break-words">{e.note}</p>}
                </div>
                <div className="flex gap-2 shrink-0">
                    <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={busy} onClick={() => load(e)}><Pencil className="w-4 h-4" />{t('calendar.edit')}</button>
                    <ConfirmButton disabled={busy} label={t('calendar.delete')} confirm={t('calendar.deleteConfirm')} onConfirm={async () => { if (await act(() => api.delete(`/series/${id}/events/${e.id}`), 'calendar.deleted') && form.id === e.id) setForm(empty(MINE)); }} />
                </div>
            </div>
            {e.dates.length > 0 && (
                <ul className="mt-3 rounded-lg border border-ds-border divide-y divide-ds-border">
                    {e.dates.slice(0, open === e.id ? undefined : FIRST).map(d => (
                        <li key={d.date} className="px-3 py-2 flex flex-wrap items-center gap-x-3 gap-y-2" data-testid="date">
                            <span className={`flex-1 min-w-[11rem] text-sm 3xl:text-base ${d.canceled ? 'line-through text-ds-soft' : 'text-ds-text'}`}>{when(d.startsAt)}</span>
                            {d.canceled && <span className="text-xs 3xl:text-sm font-bold text-ds-danger">{t('calendar.canceled')}</span>}
                            {d.moved && !d.canceled && <span className="text-xs 3xl:text-sm font-bold text-ds-warn">{t('calendar.moved')}</span>}
                            {moving?.event === e.id && moving.date === d.date ? (
                                <span className="w-full flex flex-wrap items-center gap-2">
                                    <input type="datetime-local" className={`${inputClass} sm:!w-auto`} aria-label={t('calendar.newTime')} value={moving.to} onChange={x => setMoving({ ...moving, to: x.target.value })} />
                                    {e.timeZone !== MINE && <span className="text-xs 3xl:text-sm text-ds-soft">{t('calendar.zoneOf', { zone: e.timeZone.replaceAll('_', ' ') })}</span>}
                                    <button type="button" className="ds-btn ds-btn--primary ds-btn--sm" disabled={busy || !moving.to} onClick={() => change(e, d, { canceled: false, to: moving.to }, 'calendar.dateMoved')}>{t('calendar.move')}</button>
                                    <button type="button" className="ds-btn ds-btn--ghost ds-btn--sm" onClick={() => setMoving(null)}>{t('calendar.back')}</button>
                                </span>
                            ) : (
                                <span className="flex flex-wrap gap-2">
                                    {(d.canceled || d.moved) && <button type="button" className="ds-btn ds-btn--ghost ds-btn--sm" disabled={busy} onClick={() => change(e, d, { canceled: false }, 'calendar.dateRestored')}>{t('calendar.restore')}</button>}
                                    {!d.canceled && e.weekly && <button type="button" className="ds-btn ds-btn--ghost ds-btn--sm" disabled={busy} onClick={() => setMoving({ event: e.id, date: d.date, to: d.moved ? '' : `${d.date}${e.start.slice(10)}` })}>{t('calendar.moveThis')}</button>}
                                    {!d.canceled && <ConfirmButton className="ds-btn ds-btn--ghost ds-btn--sm" disabled={busy} label={t('calendar.cancelThis')} confirm={t('calendar.cancelConfirm')} onConfirm={() => change(e, d, { canceled: true }, 'calendar.dateCanceled')} />}
                                </span>
                            )}
                        </li>
                    ))}
                    {e.dates.length > FIRST && <li className="px-3 py-1.5"><button type="button" className="ds-btn ds-btn--ghost ds-btn--sm" aria-expanded={open === e.id} onClick={() => setOpen(open === e.id ? null : e.id)}>{t(open === e.id ? 'calendar.less' : 'calendar.more')}</button></li>}
                </ul>
            )}
        </li>
    );

    return (
        <div className="space-y-6" ref={top}>
            <Card title={t(form.id == null ? 'calendar.newTitle' : 'calendar.editTitle')} description={t('calendar.desc')}>
                <div className="space-y-4">
                    {full && <Notice tone="warn"><p>{t('errors.event_limit')}</p></Notice>}
                    <Field label={t('calendar.title')}><input className={inputClass} maxLength={80} value={form.title} aria-label={t('calendar.title')} placeholder={t('calendar.titlePlaceholder')} onChange={e => setForm({ ...form, title: e.target.value })} /></Field>
                    <Grid2>
                        <Field label={t('calendar.start')} hint={t('calendar.startHint')}><input type="datetime-local" className={inputClass} value={form.start} aria-label={t('calendar.start')} onChange={e => setForm({ ...form, start: e.target.value })} /></Field>
                        <Field label={t('calendar.length')}><Select value={String(form.minutes ?? '')} onChange={v => setForm({ ...form, minutes: v ? Number(v) : null })} options={[{ value: '', label: t('calendar.noLength') }, ...lengths.map(m => ({ value: String(m), label: length(m) }))]} /></Field>
                    </Grid2>
                    <Field label={t('calendar.zone')} hint={t(form.timeZone === MINE ? 'calendar.zoneMine' : 'calendar.zoneOther')}><Select value={form.timeZone} onChange={v => setForm({ ...form, timeZone: v })} options={zones} /></Field>
                    <Toggle checked={form.weekly} onChange={v => setForm({ ...form, weekly: v })} label={t('calendar.weekly')} hint={t('calendar.weeklyHint')} />
                    {form.weekly && <Field label={t('calendar.until')} hint={t('calendar.untilHint')}><input type="date" className={`${inputClass} sm:max-w-xs`} value={form.until} min={form.start.slice(0, 10) || undefined} aria-label={t('calendar.until')} onChange={e => setForm({ ...form, until: e.target.value })} /></Field>}
                    <Field label={t('calendar.note')} hint={t('calendar.noteHint')}><textarea className={area} rows={2} maxLength={300} value={form.note} aria-label={t('calendar.note')} onChange={e => setForm({ ...form, note: e.target.value })} /></Field>
                    <div className="flex flex-wrap gap-2">
                        <button type="button" className="ds-btn ds-btn--primary" disabled={busy || full || form.title.trim().length < 3 || !form.start} onClick={send}><CalendarPlus className="w-4 h-4" />{t(busy ? 'calendar.sending' : form.id == null ? 'calendar.add' : 'calendar.save')}</button>
                        {form.id != null && <button type="button" className="ds-btn ds-btn--ghost" disabled={busy} onClick={() => setForm(empty(MINE))}>{t('calendar.back')}</button>}
                    </div>
                </div>
            </Card>
            <Card title={t('calendar.listTitle')} description={t('calendar.usage', { n: active.length, max })}>
                {active.length === 0 ? <p className={muted}>{t('calendar.none')}</p> : <ul className="divide-y divide-ds-border">{active.map(row)}</ul>}
            </Card>
            {done.length > 0 && <Card title={t('calendar.doneTitle')} description={t('calendar.doneDesc')}><ul className="divide-y divide-ds-border">{done.map(row)}</ul></Card>}
        </div>
    );
}
