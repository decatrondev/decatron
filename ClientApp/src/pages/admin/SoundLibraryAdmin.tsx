import { useCallback, useEffect, useRef, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { ExternalLink, Flag, Music, Pause, Play, Settings2, ShieldAlert } from 'lucide-react';
import { Alert, Badge, Button, Field, Input, Spinner, Switch, Tabs } from '../../components/ds';
import { ConfigCard, ConfigHeader } from '../../components/dashboard/config';
import api from '../../services/api';
import { SoundOpeningCard } from './SoundOpeningCard';

// Biblioteca de sonidos F5.2 — cola de pedidos de retiro por derechos de autor y ajustes del formulario público.
// Plan: .dev/plans/biblioteca-sonidos/PLAN.md «Decisiones de F5» y «Decisiones de F5.2».

type Group = 'live' | 'pending' | 'closed' | 'all';
interface Report {
    id: number; status: string; createdAt: string; confirmedAt: string | null; appealDeadline: string | null; decidedAt: string | null; decidedBy: string | null;
    strikeExpiresAt: string | null; claimantName: string | null; claimantEmail: string | null; originalUrl: string | null; detail: string; appealText: string | null;
    sound: { id: number; name: string; status: string; origin: string; mediaType: string; durationMs: number | null; fileUrl: string | null; author: string | null };
    otherLive: number; authorStrikes: number;
}
interface Settings { takedownsEnabled: boolean; takedownMaxPerEmailDay: number; takedownMaxPerIpDay: number; takedownMaxEmailsDay: number; reportMaxPerUserDay: number; updatedAt: string | null }

const utc = (iso: string) => new Date(iso.endsWith('Z') ? iso : `${iso}Z`);
const TONE: Record<string, 'accent' | 'ok' | 'warn' | 'danger' | undefined> = {
    open: 'warn', appealed: 'accent', accepted: 'danger', appeal_rejected: 'danger', rejected: 'ok', appeal_accepted: 'ok', pending_email: undefined,
};

function ReportRow({ r, now, strikesToBlock, playing, onPlay, onDone }: {
    r: Report; now: string; strikesToBlock: number; playing: boolean; onPlay: () => void; onDone: (text: string, ok: boolean) => void;
}) {
    const { t, i18n } = useTranslation('soundlibrary');
    const [ask, setAsk] = useState<null | 'reject' | 'accept' | 'deny'>(null);
    const [busy, setBusy] = useState(false);
    const fmt = (iso: string | null) => (iso ? utc(iso).toLocaleString(i18n.language, { dateStyle: 'medium', timeStyle: 'short' }) : '—');
    const daysLeft = r.appealDeadline ? Math.ceil((utc(r.appealDeadline).getTime() - utc(now).getTime()) / 86_400_000) : null;

    const run = async () => {
        if (!ask) return;
        setBusy(true);
        try {
            if (ask === 'reject') await api.post(`/admin/sound-library/takedowns/${r.id}/reject`);
            else await api.post(`/admin/sound-library/takedowns/${r.id}/appeal-decision`, { accept: ask === 'accept' });
            onDone(t(`admin.done.${ask}`, { name: r.sound.name }), true);
        } catch { onDone(t('admin.actionFailed'), false); }
        finally { setBusy(false); setAsk(null); }
    };

    return (
        <li className="p-4 3xl:p-5 rounded-lg bg-ds-bg border border-ds-border space-y-3">
            <div className="flex flex-wrap items-center gap-3">
                <button type="button" disabled={!r.sound.fileUrl} onClick={onPlay} aria-label={t('card.play', { name: r.sound.name })}
                    className="w-9 h-9 rounded-full bg-ds-accent text-ds-on-accent flex items-center justify-center shrink-0 disabled:opacity-40">
                    {playing ? <Pause className="w-4 h-4" /> : <Play className="w-4 h-4 ml-0.5" />}
                </button>
                <div className="min-w-0 flex-1">
                    <p className="font-black text-ds-text truncate">#{r.id} · {r.sound.name || t('admin.noSound')}</p>
                    <p className="text-xs 3xl:text-sm text-ds-soft">
                        {t('admin.author')}: {r.sound.author ?? '—'} · {t(`admin.soundStatus.${r.sound.status}`, { defaultValue: r.sound.status })}
                        {r.sound.origin === 'user' && <> · {t('admin.strikes', { count: r.authorStrikes, max: strikesToBlock })}</>}
                    </p>
                </div>
                <Badge tone={TONE[r.status]}>{t(`admin.status.${r.status}`, { defaultValue: r.status })}</Badge>
            </div>

            <dl className="grid grid-cols-1 md:grid-cols-2 gap-x-6 gap-y-1.5 text-sm 3xl:text-base">
                <div><dt className="inline text-ds-soft">{t('admin.claimant')}: </dt><dd className="inline text-ds-text break-words">{r.claimantName} · {r.claimantEmail}</dd></div>
                <div className="min-w-0"><dt className="inline text-ds-soft">{t('admin.original')}: </dt>
                    <dd className="inline">{r.originalUrl
                        ? <a href={r.originalUrl} target="_blank" rel="noopener noreferrer nofollow" className="text-ds-accent hover:underline break-all inline-flex items-center gap-1">{r.originalUrl}<ExternalLink className="w-3 h-3 shrink-0" /></a>
                        : '—'}</dd></div>
                <div><dt className="inline text-ds-soft">{t('admin.sent')}: </dt><dd className="inline text-ds-text">{fmt(r.createdAt)}</dd></div>
                <div><dt className="inline text-ds-soft">{t('admin.confirmed')}: </dt><dd className="inline text-ds-text">{fmt(r.confirmedAt)}</dd></div>
                {r.status === 'open' && daysLeft !== null && (
                    <div><dt className="inline text-ds-soft">{t('admin.deadline')}: </dt>
                        <dd className="inline text-ds-text">{fmt(r.appealDeadline)} ({daysLeft > 0 ? t('admin.daysLeft', { count: daysLeft }) : t('admin.dueNow')})</dd></div>
                )}
                {r.decidedAt && <div><dt className="inline text-ds-soft">{t('admin.decided')}: </dt><dd className="inline text-ds-text">{fmt(r.decidedAt)}{r.decidedBy ? ` · ${r.decidedBy}` : ` · ${t('admin.byDeadline')}`}</dd></div>}
                {r.strikeExpiresAt && <div><dt className="inline text-ds-soft">{t('admin.strikeUntil')}: </dt><dd className="inline text-ds-text">{fmt(r.strikeExpiresAt)}</dd></div>}
            </dl>
            {r.detail && <div className="text-sm 3xl:text-base"><p className="text-ds-soft">{t('admin.detail')}</p><p className="text-ds-text whitespace-pre-line break-words">{r.detail}</p></div>}
            {r.appealText && <div className="text-sm 3xl:text-base rounded-md border border-ds-border p-3"><p className="text-ds-soft">{t('admin.appeal')}</p><p className="text-ds-text whitespace-pre-line break-words">{r.appealText}</p></div>}
            {r.otherLive > 0 && <p className="text-xs 3xl:text-sm text-ds-soft">{t('admin.otherLive', { count: r.otherLive })}</p>}

            {(r.status === 'open' || r.status === 'appealed') && (
                ask ? (
                    <div className="flex flex-wrap items-center gap-2">
                        <span className="text-sm text-ds-text">{t(`admin.ask.${ask}`)}</span>
                        <Button size="sm" variant={ask === 'deny' ? 'danger' : 'primary'} loading={busy} onClick={run}>{t('admin.yes')}</Button>
                        <Button size="sm" variant="secondary" disabled={busy} onClick={() => setAsk(null)}>{t('common.cancel')}</Button>
                    </div>
                ) : (
                    <div className="flex flex-wrap items-center gap-2">
                        {r.status === 'open' && <Button size="sm" variant="secondary" onClick={() => setAsk('reject')}>{t('admin.reject')}</Button>}
                        {r.status === 'appealed' && <>
                            <Button size="sm" variant="secondary" onClick={() => setAsk('accept')}>{t('admin.acceptAppeal')}</Button>
                            <Button size="sm" variant="secondary" onClick={() => setAsk('deny')}>{t('admin.denyAppeal')}</Button>
                        </>}
                        {r.status === 'open' && <span className="text-xs 3xl:text-sm text-ds-soft">{daysLeft !== null && daysLeft > 0 ? t('admin.openHint') : t('admin.dueHint')}</span>}
                    </div>
                )
            )}
        </li>
    );
}

function SettingsCard({ onSaved }: { onSaved: () => void }) {
    const { t, i18n } = useTranslation('soundlibrary');
    const [s, setS] = useState<Settings | null>(null);
    const [draft, setDraft] = useState({ email: '', ip: '', mails: '', reports: '' });
    const [msg, setMsg] = useState<{ ok: boolean; text: string } | null>(null);
    const [busy, setBusy] = useState(false);

    const apply = (d: Settings) => { setS(d); setDraft({ email: `${d.takedownMaxPerEmailDay}`, ip: `${d.takedownMaxPerIpDay}`, mails: `${d.takedownMaxEmailsDay}`, reports: `${d.reportMaxPerUserDay}` }); };
    useEffect(() => { api.get('/admin/sound-library/settings').then(r => apply(r.data)).catch(() => setMsg({ ok: false, text: t('admin.loadFailed') })); }, [t]);

    const save = async (body: object) => {
        setBusy(true); setMsg(null);
        try { const r = await api.put('/admin/sound-library/settings', body); apply(r.data); setMsg({ ok: true, text: t('live.saved') }); onSaved(); }
        catch { setMsg({ ok: false, text: t('admin.badLimit') }); }
        finally { setBusy(false); }
    };
    if (!s) return msg ? <Alert tone="danger">{msg.text}</Alert> : <Spinner />;
    const num = (v: string) => (v.trim() === '' ? NaN : Number(v));

    return (
        <ConfigCard icon={<Settings2 />} title={t('admin.settingsTitle')} hint={s.updatedAt ? t('admin.updated', { date: utc(s.updatedAt).toLocaleString(i18n.language) }) : t('admin.defaults')}>
            <div className="space-y-5">
                <Switch checked={s.takedownsEnabled} disabled={busy} onChange={v => save({ takedownsEnabled: v })} label={t('admin.formOn')} />
                <p className="text-sm 3xl:text-base text-ds-soft">{t('admin.formOnHint')}</p>
                <div className="grid grid-cols-1 sm:grid-cols-3 gap-4">
                    <Field label={t('admin.maxEmail')}><Input type="number" min={1} max={1000} value={draft.email} onChange={e => setDraft({ ...draft, email: e.target.value })} /></Field>
                    <Field label={t('admin.maxIp')}><Input type="number" min={1} max={1000} value={draft.ip} onChange={e => setDraft({ ...draft, ip: e.target.value })} /></Field>
                    <Field label={t('admin.maxMails')} hint={t('admin.maxMailsHint')}><Input type="number" min={1} max={1000} value={draft.mails} onChange={e => setDraft({ ...draft, mails: e.target.value })} /></Field>
                </div>
                <div className="grid grid-cols-1 sm:grid-cols-3 gap-4">
                    <Field label={t('admin.maxReports')} hint={t('admin.maxReportsHint')}><Input type="number" min={1} max={1000} value={draft.reports} onChange={e => setDraft({ ...draft, reports: e.target.value })} /></Field>
                </div>
                <Button loading={busy} onClick={() => save({ takedownMaxPerEmailDay: num(draft.email), takedownMaxPerIpDay: num(draft.ip), takedownMaxEmailsDay: num(draft.mails), reportMaxPerUserDay: num(draft.reports) })}>{t('admin.saveLimits')}</Button>
                {msg && <Alert tone={msg.ok ? 'ok' : 'danger'}>{msg.text}</Alert>}
            </div>
        </ConfigCard>
    );
}

interface ReportSound {
    soundId: number; name: string; status: string; origin: string; mediaType: string; adult: boolean; visibility: string; fileUrl: string | null; author: string | null;
    openCount: number; lastAt: string;
    reports: { id: number; reason: string; detail: string; reporter: string | null; status: string; createdAt: string; decidedAt: string | null; decidedBy: string | null }[];
}
const REPORT_TONE: Record<string, 'ok' | 'warn' | 'danger' | undefined> = { open: 'warn', rejected: 'ok', accepted: 'danger', adult_marked: 'warn' };

function ReportsPanel({ playing, onPlay }: { playing: string | null; onPlay: (key: string, url: string | null) => void }) {
    const { t, i18n } = useTranslation('soundlibrary');
    const [group, setGroup] = useState<'live' | 'closed'>('live');
    const [data, setData] = useState<{ openSounds: number; sounds: ReportSound[] } | null>(null);
    const [error, setError] = useState(false);
    const [note, setNote] = useState<{ ok: boolean; text: string } | null>(null);
    const [ask, setAsk] = useState<{ soundId: number; action: 'dismiss' | 'remove' | 'adult' } | null>(null);
    const [busy, setBusy] = useState(false);

    const load = useCallback(async () => {
        try { setData((await api.get('/admin/sound-library/reports', { params: { group } })).data); setError(false); } catch { setError(true); }
    }, [group]);
    useEffect(() => { load(); }, [load]);
    const fmt = (iso: string | null) => (iso ? utc(iso).toLocaleString(i18n.language, { dateStyle: 'medium', timeStyle: 'short' }) : '—');

    const run = async () => {
        if (!ask) return;
        const s = data?.sounds.find(x => x.soundId === ask.soundId);
        setBusy(true);
        try {
            await api.post(`/admin/sound-library/reports/${ask.soundId}/decide`, { action: ask.action });
            setNote({ ok: true, text: t(`admin.rep.done.${ask.action}`, { name: s?.name ?? '' }) });
        } catch { setNote({ ok: false, text: t('admin.actionFailed') }); }
        finally { setBusy(false); setAsk(null); load(); }
    };

    return (
        <ConfigCard icon={<Flag />} title={t('admin.rep.title')} hint={t('admin.rep.hint')}>
            <div className="space-y-4">
                <div className="flex flex-wrap gap-2" role="group" aria-label={t('admin.rep.title')}>
                    {(['live', 'closed'] as const).map(g => (
                        <Button key={g} size="sm" variant={group === g ? 'primary' : 'secondary'} aria-pressed={group === g} onClick={() => setGroup(g)}>
                            {g === 'live' ? `${t('admin.rep.live')} (${data?.openSounds ?? 0})` : t('admin.rep.closed')}
                        </Button>
                    ))}
                </div>
                {note && <Alert tone={note.ok ? 'ok' : 'danger'}>{note.text}</Alert>}
                {error ? <Alert tone="danger">{t('admin.loadFailed')}</Alert> : !data ? <Spinner /> : data.sounds.length === 0
                    ? <p className="text-sm 3xl:text-base text-ds-soft">{t('admin.empty')}</p> : (
                    <ul className="space-y-3">
                        {data.sounds.map(s => {
                            const key = `r${s.soundId}`;
                            return (
                                <li key={s.soundId} className="p-4 3xl:p-5 rounded-lg bg-ds-bg border border-ds-border space-y-3">
                                    <div className="flex flex-wrap items-center gap-3">
                                        <button type="button" disabled={!s.fileUrl} onClick={() => onPlay(key, s.fileUrl)} aria-label={t('card.play', { name: s.name })}
                                            className="w-9 h-9 rounded-full bg-ds-accent text-ds-on-accent flex items-center justify-center shrink-0 disabled:opacity-40">
                                            {playing === key ? <Pause className="w-4 h-4" /> : <Play className="w-4 h-4 ml-0.5" />}
                                        </button>
                                        <div className="min-w-0 flex-1">
                                            <p className="font-black text-ds-text truncate">{s.name}</p>
                                            <p className="text-xs 3xl:text-sm text-ds-soft">
                                                {t('admin.author')}: {s.author ?? '—'} · {t(`admin.soundStatus.${s.status}`, { defaultValue: s.status })}{s.adult ? ' · +18' : ''}
                                            </p>
                                        </div>
                                        {s.openCount > 0 && <Badge tone="warn">{t('admin.rep.count', { count: s.openCount })}</Badge>}
                                    </div>
                                    <ul className="space-y-2">
                                        {s.reports.map(r => (
                                            <li key={r.id} className="text-sm 3xl:text-base border-l-2 border-ds-border pl-3">
                                                <div className="flex flex-wrap items-center gap-x-2 gap-y-1">
                                                    <span className="font-semibold text-ds-text">{t(`report.reason.${r.reason}`, { defaultValue: r.reason })}</span>
                                                    <span className="text-xs 3xl:text-sm text-ds-soft">{r.reporter ?? '—'} · {fmt(r.createdAt)}</span>
                                                    {r.status !== 'open' && <Badge tone={REPORT_TONE[r.status]}>{t(`admin.rep.status.${r.status}`, { defaultValue: r.status })}</Badge>}
                                                    {r.decidedBy && <span className="text-xs 3xl:text-sm text-ds-soft">{r.decidedBy} · {fmt(r.decidedAt)}</span>}
                                                </div>
                                                {r.detail && <p className="text-ds-text whitespace-pre-line break-words">{r.detail}</p>}
                                            </li>
                                        ))}
                                    </ul>
                                    {s.openCount > 0 && (ask?.soundId === s.soundId ? (
                                        <div className="flex flex-wrap items-center gap-2">
                                            <span className="text-sm text-ds-text">{t(`admin.rep.ask.${ask.action}`)}</span>
                                            <Button size="sm" variant={ask.action === 'remove' ? 'danger' : 'primary'} loading={busy} onClick={run}>{t('admin.yes')}</Button>
                                            <Button size="sm" variant="secondary" disabled={busy} onClick={() => setAsk(null)}>{t('common.cancel')}</Button>
                                        </div>
                                    ) : (
                                        <div className="flex flex-wrap items-center gap-2">
                                            <Button size="sm" variant="secondary" onClick={() => setAsk({ soundId: s.soundId, action: 'dismiss' })}>{t('admin.rep.dismiss')}</Button>
                                            {!s.adult && <Button size="sm" variant="secondary" onClick={() => setAsk({ soundId: s.soundId, action: 'adult' })}>{t('admin.rep.adult')}</Button>}
                                            <Button size="sm" variant="secondary" onClick={() => setAsk({ soundId: s.soundId, action: 'remove' })}>{t('admin.rep.remove')}</Button>
                                        </div>
                                    ))}
                                </li>
                            );
                        })}
                    </ul>
                )}
            </div>
        </ConfigCard>
    );
}

export default function SoundLibraryAdmin() {
    const { t } = useTranslation('soundlibrary');
    const navigate = useNavigate();
    const [tab, setTab] = useState<'queue' | 'reports' | 'settings' | 'opening'>('queue');
    const [group, setGroup] = useState<Group>('live');
    const [data, setData] = useState<{ now: string; strikesToBlock: number; counts: Record<string, number>; reports: Report[] } | null>(null);
    const [enabled, setEnabled] = useState<boolean | null>(null);
    const [error, setError] = useState(false);
    const [note, setNote] = useState<{ ok: boolean; text: string } | null>(null);
    const [playing, setPlaying] = useState<string | null>(null);
    const audio = useRef<HTMLAudioElement | null>(null);

    const load = useCallback(async () => {
        try {
            const [q, s] = await Promise.all([api.get('/admin/sound-library/takedowns', { params: { group } }), api.get('/admin/sound-library/settings')]);
            setData(q.data); setEnabled(s.data.takedownsEnabled); setError(false);
        } catch { setError(true); }
    }, [group]);
    useEffect(() => { load(); }, [load]);
    useEffect(() => () => { audio.current?.pause(); }, []);

    const play = (key: string, url: string | null) => {
        audio.current?.pause();
        if (playing === key || !url) { setPlaying(null); return; }
        const a = new Audio(url);
        a.onended = () => setPlaying(null);
        a.play().catch(() => setPlaying(null));
        audio.current = a; setPlaying(key);
    };

    const c = data?.counts ?? {};
    const n = (...keys: string[]) => keys.reduce((sum, k) => sum + (c[k] ?? 0), 0);
    const groups: { id: Group; label: string }[] = [
        { id: 'live', label: `${t('admin.group.live')} (${n('open', 'appealed')})` },
        { id: 'pending', label: `${t('admin.group.pending')} (${n('pending_email')})` },
        { id: 'closed', label: `${t('admin.group.closed')} (${n('accepted', 'rejected', 'appeal_accepted', 'appeal_rejected')})` },
        { id: 'all', label: t('admin.group.all') },
    ];

    return (
        <div className="panel-scale space-y-6">
            <ConfigHeader onBack={() => navigate('/admin')} icon={<Music />} title={t('admin.title')} subtitle={t('admin.subtitle')} />
            {enabled === false && <Alert tone="warn">{t('admin.formOff')}</Alert>}
            <Tabs items={[{ id: 'queue', label: t('admin.tabQueue') }, { id: 'reports', label: t('admin.tabReports') }, { id: 'settings', label: t('admin.tabSettings') }, { id: 'opening', label: t('opening.tab') }]} value={tab} onChange={v => setTab(v as 'queue' | 'reports' | 'settings')} />

            {tab === 'opening' ? <SoundOpeningCard /> : tab === 'settings' ? <SettingsCard onSaved={load} /> : tab === 'reports' ? <ReportsPanel playing={playing} onPlay={play} /> : (
                <ConfigCard icon={<ShieldAlert />} title={t('admin.queueTitle')} hint={t('admin.queueHint')}>
                    <div className="space-y-4">
                        <div className="flex flex-wrap gap-2" role="group" aria-label={t('admin.queueTitle')}>
                            {groups.map(g => (
                                <Button key={g.id} size="sm" variant={group === g.id ? 'primary' : 'secondary'} aria-pressed={group === g.id} onClick={() => setGroup(g.id)}>{g.label}</Button>
                            ))}
                        </div>
                        {note && <Alert tone={note.ok ? 'ok' : 'danger'}>{note.text}</Alert>}
                        {error ? <Alert tone="danger">{t('admin.loadFailed')}</Alert>
                            : !data ? <Spinner />
                            : data.reports.length === 0 ? <p className="text-sm 3xl:text-base text-ds-soft">{t('admin.empty')}</p>
                            : (
                                <ul className="space-y-3">
                                    {data.reports.map(r => (
                                        <ReportRow key={r.id} r={r} now={data.now} strikesToBlock={data.strikesToBlock} playing={playing === `t${r.id}`} onPlay={() => play(`t${r.id}`, r.sound.fileUrl)}
                                            onDone={(text, ok) => { setNote({ ok, text }); load(); }} />
                                    ))}
                                </ul>
                            )}
                    </div>
                </ConfigCard>
            )}
        </div>
    );
}
