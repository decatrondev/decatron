import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Ban, Check, Eye, EyeOff, X } from 'lucide-react';
import api from '../../../../services/api';
import { Card, CopyButton, Field, Select, Toggle, inputClass } from '../../../../components/overlay-editor/ui';
import { PlatformTag } from '../../player-queue-extension/components/ui';
import { run, type SeriesEdit } from '../hooks';
import type { SeriesMember, SeriesServer } from '../types';
import { ConfirmButton, Grid2, Notice, muted, useDates } from './ui';

type Done = (code: string | null, ok?: string) => void;

function Person({ m, date, state }: { m: SeriesMember; date: string; state?: string }) {
    const { t } = useTranslation('series');
    return (
        <div className="min-w-0 flex-1">
            <p className="flex flex-wrap items-center gap-2 text-sm 3xl:text-base">
                <b className="text-ds-text break-all">{m.displayName}</b>
                {m.platform !== 'other' && <PlatformTag platform={m.platform} />}
                <span className="text-ds-soft break-all">{t('people.minecraft', { name: m.mcName })}</span>
            </p>
            <p className="text-xs 3xl:text-sm text-ds-soft">{date}</p>
            {state && <p className="mt-1 text-sm 3xl:text-base text-ds-text">{state}</p>}
            {m.answer && <p className="mt-1 text-sm 3xl:text-base text-ds-text whitespace-pre-line break-words">{m.answer}</p>}
            {m.needsCheck && <p className="mt-1 text-xs 3xl:text-sm text-ds-warn">{t('people.needsCheck')}</p>}
        </div>
    );
}

function usePeople(edit: SeriesEdit, onDone: Done) {
    const [busy, setBusy] = useState(false);
    const act = async (work: () => Promise<unknown>, ok: string) => {
        setBusy(true);
        const code = await run(work);
        await edit.refreshMembers();
        setBusy(false);
        onDone(code, ok);
    };
    const id = edit.draft!.id;
    return {
        busy,
        decide: (m: SeriesMember, action: 'accept' | 'reject' | 'remove') => act(() => api.post(`/series/${id}/members/${m.id}/${action}`), `people.done_${action}`),
        hide: (m: SeriesMember) => act(() => api.put(`/series/${id}/members/${m.id}/hide-channel`, { on: !m.hideChannel }), m.hideChannel ? 'people.channelShownDone' : 'people.channelHiddenDone'),
        block: (m: SeriesMember, everywhere: boolean) => act(() => api.post('/series/blocks', { login: m.login, seriesId: everywhere ? null : id }), 'blocks.done'),
    };
}

const row = 'flex flex-col sm:flex-row sm:items-start gap-3 py-4 first:pt-0 last:pb-0';

export function RequestsTab({ edit, onDone }: { edit: SeriesEdit; onDone: Done }) {
    const { t } = useTranslation('series');
    const date = useDates();
    const { busy, decide, block } = usePeople(edit, onDone);
    const s = edit.draft!;
    const pending = edit.members.filter(m => m.status === 'pending');
    const past = edit.members.filter(m => m.status === 'rejected' || m.status === 'removed' || m.status === 'left');
    const accepted = edit.members.filter(m => m.status === 'accepted').length;
    const full = accepted >= s.maxPlayers;
    const ended = s.status === 'ended';
    return (
        <div className="space-y-6">
            {full && pending.length > 0 && <Notice tone="warn"><p>{t('errors.full')}</p></Notice>}
            <Card title={t('people.pendingTitle', { n: pending.length })} description={s.question ? t('people.question', { q: s.question }) : undefined}>
                {pending.length === 0 ? <p className={muted}>{t(s.status === 'open' ? 'people.noPending' : 'people.noPendingClosed')}</p> : (
                    <ul className="divide-y divide-ds-border">
                        {pending.map(m => (
                            <li key={m.id} className={row}>
                                <Person m={m} date={date(m.requestedAt)} />
                                <div className="flex flex-wrap gap-2 shrink-0">
                                    <button type="button" className="ds-btn ds-btn--primary ds-btn--sm" disabled={busy || full || ended} onClick={() => decide(m, 'accept')}><Check className="w-4 h-4" />{t('people.accept')}</button>
                                    <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={busy || ended} onClick={() => decide(m, 'reject')}><X className="w-4 h-4" />{t('people.reject')}</button>
                                    <ConfirmButton disabled={busy} label={<><Ban className="w-4 h-4" />{t('people.block')}</>} confirm={t('people.blockConfirm')} onConfirm={() => block(m, true)} className="ds-btn ds-btn--ghost ds-btn--sm" />
                                </div>
                            </li>
                        ))}
                    </ul>
                )}
            </Card>
            {past.length > 0 && (
                <Card title={t('people.pastTitle')} description={t('people.pastDesc')}>
                    <ul className="divide-y divide-ds-border">
                        {past.map(m => (
                            <li key={m.id} className={row}>
                                <Person m={m} date={`${t(`people.status_${m.status}`)} · ${date(m.decidedAt ?? m.requestedAt)}`} />
                                {m.status !== 'left' && <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm shrink-0" disabled={busy || full || ended} onClick={() => decide(m, 'accept')}>{t('people.acceptAnyway')}</button>}
                            </li>
                        ))}
                    </ul>
                </Card>
            )}
        </div>
    );
}

export function PlayersTab({ edit, onDone }: { edit: SeriesEdit; onDone: Done }) {
    const { t } = useTranslation('series');
    const date = useDates();
    const { busy, decide, block, hide } = usePeople(edit, onDone);
    const s = edit.draft!;
    const players = edit.members.filter(m => m.status === 'accepted');
    const shared = s.publicPlayers, url = `${window.location.origin}/api/public/series/${s.code}/players`;
    const [saving, setSaving] = useState(false);
    const share = async (on: boolean) => {
        setSaving(true);
        const code = await run(() => api.put(`/series/${s.id}/public-players`, { on }));
        setSaving(false);
        if (!code) edit.setSavedPart({ publicPlayers: on });
        onDone(code, on ? 'people.sharedOn' : 'people.sharedOff');
    };
    /** Solo cuando el servidor de Minecraft manda vidas. */
    const state = (m: SeriesMember) => (m.lives == null ? t('people.neverIn') : [
        t('people.lives', { n: m.lives }), m.deaths != null && t('people.deaths', { n: m.deaths }),
        m.outSince && t('people.outSince', { when: date(m.outSince) }), m.recovered && t('people.recovered'),
    ].filter(Boolean).join(' · '));
    return (
        <div className="space-y-6">
        <Card title={t('people.shareTitle')} description={t('people.shareDesc')}>
            <div className="space-y-4">
                <Toggle checked={shared} disabled={saving} onChange={share} label={t('people.share')} hint={t('people.shareHint')} />
                {shared && (
                    <div className="flex flex-col sm:flex-row gap-2">
                        <input className={inputClass} readOnly value={url} aria-label={t('people.shareUrl')} onFocus={e => e.target.select()} />
                        <CopyButton text={url} label={t('people.copy')} doneLabel={t('people.copied')} />
                    </div>
                )}
                {shared && s.status !== 'open' && s.status !== 'closed' && <Notice tone="warn"><p>{t('people.shareInactive')}</p></Notice>}
                <p className="text-xs 3xl:text-sm text-ds-soft">{s.livesAt ? t('people.livesAt', { when: date(s.livesAt) }) : t('people.noLives')}</p>
            </div>
        </Card>
        <Card title={t('people.playersTitle', { n: players.length, max: s.maxPlayers })} description={t('people.playersDesc')}>
            {players.length === 0 ? <p className={muted}>{t('people.noPlayers')}</p> : (
                <ul className="divide-y divide-ds-border">
                    {players.map(m => (
                        <li key={m.id} className={row}>
                            <Person m={m} date={date(m.decidedAt)} state={s.livesAt ? state(m) : undefined} />
                            <div className="flex flex-wrap gap-2 shrink-0">
                                {shared && m.platform !== 'other' && <button type="button" className="ds-btn ds-btn--ghost ds-btn--sm" disabled={busy} title={t(m.hideChannel ? 'people.channelHidden' : 'people.channelShown')} onClick={() => hide(m)}>{m.hideChannel ? <Eye className="w-4 h-4" /> : <EyeOff className="w-4 h-4" />}{t(m.hideChannel ? 'people.showChannel' : 'people.hideChannel')}</button>}
                                <ConfirmButton disabled={busy || s.status === 'ended'} label={t('people.remove')} confirm={t('people.removeConfirm')} onConfirm={() => decide(m, 'remove')} />
                                <ConfirmButton disabled={busy} label={t('people.blockHere')} confirm={t('people.blockHereConfirm')} onConfirm={() => block(m, false)} className="ds-btn ds-btn--ghost ds-btn--sm" />
                                <ConfirmButton disabled={busy} label={<><Ban className="w-4 h-4" />{t('people.block')}</>} confirm={t('people.blockConfirm')} onConfirm={() => block(m, true)} className="ds-btn ds-btn--ghost ds-btn--sm" />
                            </div>
                        </li>
                    ))}
                </ul>
            )}
        </Card>
        </div>
    );
}

export function BlocksTab({ server, reload, onDone }: { server: SeriesServer; reload: () => Promise<void>; onDone: Done }) {
    const { t } = useTranslation('series');
    const date = useDates();
    const [login, setLogin] = useState('');
    const [note, setNote] = useState('');
    const [where, setWhere] = useState('all');
    const [busy, setBusy] = useState(false);
    const nameOf = (id: number | null) => (id == null ? t('blocks.all') : server.series.find(s => s.id === id)?.name ?? '—');
    const act = async (work: () => Promise<unknown>, ok: string) => {
        setBusy(true);
        const code = await run(work);
        await reload();
        setBusy(false);
        onDone(code, ok);
        return !code;
    };
    return (
        <div className="space-y-6">
            <Card title={t('blocks.title')} description={t('blocks.desc')}>
                <form className="space-y-4" onSubmit={async e => { e.preventDefault(); if (await act(() => api.post('/series/blocks', { login, note, seriesId: where === 'all' ? null : Number(where) }), 'blocks.done')) { setLogin(''); setNote(''); } }}>
                    <Grid2>
                        <Field label={t('blocks.login')} hint={t('blocks.loginHint')}><input className={inputClass} value={login} maxLength={26} spellCheck={false} autoCapitalize="none" onChange={e => setLogin(e.target.value)} /></Field>
                        <Field label={t('blocks.where')}><Select value={where} onChange={setWhere} options={[{ value: 'all', label: t('blocks.all') }, ...server.series.map(s => ({ value: String(s.id), label: s.name }))]} /></Field>
                    </Grid2>
                    <Field label={t('blocks.note')} hint={t('blocks.noteHint')}><input className={inputClass} value={note} maxLength={200} onChange={e => setNote(e.target.value)} /></Field>
                    <button type="submit" className="ds-btn ds-btn--primary" disabled={busy || login.trim().length < 2}><Ban className="w-4 h-4" />{t('blocks.add')}</button>
                </form>
            </Card>
            <Card title={t('blocks.listTitle', { n: server.blocks.length })}>
                {server.blocks.length === 0 ? <p className={muted}>{t('blocks.empty')}</p> : (
                    <ul className="divide-y divide-ds-border">
                        {server.blocks.map(b => (
                            <li key={b.id} className={row}>
                                <div className="min-w-0 flex-1 text-sm 3xl:text-base">
                                    <p><b className="text-ds-text break-all">{b.login}</b>{b.mcName && <span className="text-ds-soft"> · {t('people.minecraft', { name: b.mcName })}</span>}</p>
                                    <p className="text-xs 3xl:text-sm text-ds-soft">{nameOf(b.seriesId)} · {date(b.createdAt)}</p>
                                    {b.note && <p className="mt-1 text-ds-text break-words">{b.note}</p>}
                                </div>
                                <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm shrink-0" disabled={busy} onClick={() => act(() => api.delete(`/series/blocks/${b.id}`), 'blocks.removed')}>{t('blocks.remove')}</button>
                            </li>
                        ))}
                    </ul>
                )}
            </Card>
        </div>
    );
}
