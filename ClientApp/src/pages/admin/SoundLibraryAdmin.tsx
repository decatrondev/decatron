import { useCallback, useEffect, useRef, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { ExternalLink, Music, Pause, Play, Settings2, ShieldAlert } from 'lucide-react';
import { Alert, Badge, Button, Field, Input, Spinner, Switch, Tabs } from '../../components/ds';
import { ConfigCard, ConfigHeader } from '../../components/dashboard/config';
import api from '../../services/api';

// Biblioteca de sonidos F5.2 — cola de pedidos de retiro por derechos de autor y ajustes del formulario público.
// Plan: .dev/plans/biblioteca-sonidos/PLAN.md «Decisiones de F5» y «Decisiones de F5.2».

type Group = 'live' | 'pending' | 'closed' | 'all';
interface Report {
    id: number; status: string; createdAt: string; confirmedAt: string | null; appealDeadline: string | null; decidedAt: string | null; decidedBy: string | null;
    strikeExpiresAt: string | null; claimantName: string | null; claimantEmail: string | null; originalUrl: string | null; detail: string; appealText: string | null;
    sound: { id: number; name: string; status: string; origin: string; mediaType: string; durationMs: number | null; fileUrl: string | null; author: string | null };
    otherLive: number; authorStrikes: number;
}
interface Settings { takedownsEnabled: boolean; takedownMaxPerEmailDay: number; takedownMaxPerIpDay: number; takedownMaxEmailsDay: number; updatedAt: string | null }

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
    const [draft, setDraft] = useState({ email: '', ip: '', mails: '' });
    const [msg, setMsg] = useState<{ ok: boolean; text: string } | null>(null);
    const [busy, setBusy] = useState(false);

    const apply = (d: Settings) => { setS(d); setDraft({ email: `${d.takedownMaxPerEmailDay}`, ip: `${d.takedownMaxPerIpDay}`, mails: `${d.takedownMaxEmailsDay}` }); };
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
                <Button loading={busy} onClick={() => save({ takedownMaxPerEmailDay: num(draft.email), takedownMaxPerIpDay: num(draft.ip), takedownMaxEmailsDay: num(draft.mails) })}>{t('admin.saveLimits')}</Button>
                {msg && <Alert tone={msg.ok ? 'ok' : 'danger'}>{msg.text}</Alert>}
            </div>
        </ConfigCard>
    );
}

export default function SoundLibraryAdmin() {
    const { t } = useTranslation('soundlibrary');
    const navigate = useNavigate();
    const [tab, setTab] = useState<'queue' | 'settings'>('queue');
    const [group, setGroup] = useState<Group>('live');
    const [data, setData] = useState<{ now: string; strikesToBlock: number; counts: Record<string, number>; reports: Report[] } | null>(null);
    const [enabled, setEnabled] = useState<boolean | null>(null);
    const [error, setError] = useState(false);
    const [note, setNote] = useState<{ ok: boolean; text: string } | null>(null);
    const [playing, setPlaying] = useState<number | null>(null);
    const audio = useRef<HTMLAudioElement | null>(null);

    const load = useCallback(async () => {
        try {
            const [q, s] = await Promise.all([api.get('/admin/sound-library/takedowns', { params: { group } }), api.get('/admin/sound-library/settings')]);
            setData(q.data); setEnabled(s.data.takedownsEnabled); setError(false);
        } catch { setError(true); }
    }, [group]);
    useEffect(() => { load(); }, [load]);
    useEffect(() => () => { audio.current?.pause(); }, []);

    const play = (r: Report) => {
        audio.current?.pause();
        if (playing === r.id || !r.sound.fileUrl) { setPlaying(null); return; }
        const a = new Audio(r.sound.fileUrl);
        a.onended = () => setPlaying(null);
        a.play().catch(() => setPlaying(null));
        audio.current = a; setPlaying(r.id);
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
            <Tabs items={[{ id: 'queue', label: t('admin.tabQueue') }, { id: 'settings', label: t('admin.tabSettings') }]} value={tab} onChange={v => setTab(v as 'queue' | 'settings')} />

            {tab === 'settings' ? <SettingsCard onSaved={load} /> : (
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
                                        <ReportRow key={r.id} r={r} now={data.now} strikesToBlock={data.strikesToBlock} playing={playing === r.id} onPlay={() => play(r)}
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
