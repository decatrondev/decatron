import { useCallback, useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Pause, Play } from 'lucide-react';
import api from '../../../services/api';
import { Card, Field, inputClass } from '../../../components/overlay-editor/ui';
import { Dialog, Notice, Tag } from './shared';

// F5.2 — Pestaña Retiros real: los sonidos de la cuenta con pedidos de retiro confirmados (uno por sonido), el plazo de 14 días,
// la apelación (solo el dueño de la cuenta) y los retiros que cuentan para la regla de 3.

type State = 'in_review' | 'appealed' | 'removed' | 'restored';
interface Case {
    soundId: number; name: string; soundStatus: string; mediaType: string; fileUrl: string | null; state: State;
    confirmedAt: string | null; appealDeadline: string | null; appealText: string | null; decidedAt: string | null; reports: number; originalUrls?: string[];
}
interface ReportDecision { soundId: number; name: string; state: 'removed_offensive' | 'marked_adult'; decidedAt: string }
interface Data { now: string; strikes: number; strikesToBlock: number; canAppeal: boolean; appealMin: number; appealMax: number; cases: Case[]; reportDecisions?: ReportDecision[] }

/** Fechas del servidor: las que vienen sin zona son UTC. */
const parseAt = (s: string) => new Date(/[zZ]|[+-]\d\d:\d\d$/.test(s) ? s : `${s}Z`);
const TONE: Record<State, 'warn' | 'accent' | 'danger' | 'ok'> = { in_review: 'warn', appealed: 'accent', removed: 'danger', restored: 'ok' };

interface NoticeItem { id: number; kind: string; soundId: number | null; soundName: string; detail: { deadline?: string; buttons?: string[] }; createdAt: string; seen: boolean; dm: string }

/** F5.4 — Avisos de la biblioteca: al abrir la pestaña se cargan y se marcan leídos (los nuevos se resaltan esta vez). */
function NoticesCard({ onSeen }: { onSeen?: () => void }) {
    const { t, i18n } = useTranslation('soundlibrary');
    const [items, setItems] = useState<NoticeItem[] | null>(null);
    const [error, setError] = useState(false);
    const [showAll, setShowAll] = useState(false);
    const seenRef = useRef(onSeen);
    seenRef.current = onSeen;
    useEffect(() => {
        api.get('/sound-library/notices').then(r => {
            setItems(r.data.notices);
            if (r.data.unseen > 0) api.post('/sound-library/notices/seen').then(() => seenRef.current?.()).catch(() => { /* se reintenta la próxima vez */ });
        }).catch(() => setError(true));
    }, []);
    if (error) return <Notice tone="danger">{t('notices.loadFailed')}</Notice>;
    if (!items || items.length === 0) return null;
    const date = (iso: string) => parseAt(iso).toLocaleString(i18n.language, { dateStyle: 'medium', timeStyle: 'short' });
    const day = (iso?: string) => (iso ? parseAt(iso).toLocaleDateString(i18n.language, { dateStyle: 'long' }) : '');
    const shown = showAll ? items : items.slice(0, 5);
    return (
        <Card title={t('notices.title')} description={t('notices.desc')}>
            <ul className="space-y-2">
                {shown.map(n => (
                    <li key={n.id} className={`p-3 rounded-lg border bg-ds-bg ${n.seen ? 'border-ds-border' : 'border-ds-warn/50'}`}>
                        <div className="flex flex-wrap items-center gap-2">
                            {!n.seen && <Tag tone="warn">{t('notices.new')}</Tag>}
                            <span className="text-xs 3xl:text-sm text-ds-soft">{date(n.createdAt)}</span>
                        </div>
                        <p className="mt-1 text-sm 3xl:text-base text-ds-text">
                            {t(`notices.kind.${n.kind}`, { name: n.soundName, date: day(n.detail?.deadline), buttons: (n.detail?.buttons ?? []).join(', '), defaultValue: n.soundName })}
                        </p>
                    </li>
                ))}
            </ul>
            {items.length > 5 && <button type="button" className="mt-3 ds-btn ds-btn--secondary ds-btn--sm" onClick={() => setShowAll(v => !v)}>{showAll ? t('notices.less') : t('notices.more', { count: items.length - 5 })}</button>}
            <p className="mt-3 text-xs 3xl:text-sm text-ds-soft">{t('notices.dmNote')}</p>
        </Card>
    );
}

export function LiveTakedowns({ onSeen }: { onSeen?: () => void }) {
    const { t, i18n } = useTranslation('soundlibrary');
    const [data, setData] = useState<Data | null>(null);
    const [error, setError] = useState(false);
    const [appealing, setAppealing] = useState<Case | null>(null);
    const [text, setText] = useState('');
    const [busy, setBusy] = useState(false);
    const [msg, setMsg] = useState<{ ok: boolean; text: string } | null>(null);
    const [playing, setPlaying] = useState<number | null>(null);
    const audio = useRef<HTMLAudioElement | null>(null);

    const load = useCallback(async () => {
        try { setData((await api.get('/sound-library/takedowns')).data); setError(false); } catch { setError(true); }
    }, []);
    useEffect(() => { load(); }, [load]);
    useEffect(() => () => { audio.current?.pause(); }, []);

    const play = (c: Case) => {
        audio.current?.pause();
        if (playing === c.soundId || !c.fileUrl) { setPlaying(null); return; }
        const a = new Audio(c.fileUrl);
        a.onended = () => setPlaying(null);
        a.play().catch(() => setPlaying(null));
        audio.current = a; setPlaying(c.soundId);
    };

    const send = async () => {
        if (!appealing) return;
        setBusy(true);
        try {
            await api.post(`/sound-library/sounds/${appealing.soundId}/appeal`, { text });
            setMsg({ ok: true, text: t('tdLive.appealSent', { name: appealing.name }) });
            setAppealing(null); setText('');
            await load();
        } catch (e: any) { // eslint-disable-line @typescript-eslint/no-explicit-any
            const code = e?.response?.data?.error;
            setMsg({ ok: false, text: t(`tdLive.err.${code}`, { defaultValue: t('live.err.unknown') }) });
            setAppealing(null);
        } finally { setBusy(false); }
    };

    const fmt = (iso: string | null) => (iso ? parseAt(iso).toLocaleDateString(i18n.language, { dateStyle: 'medium' }) : '');
    const daysLeft = (c: Case) => (c.appealDeadline && data ? Math.max(0, Math.ceil((parseAt(c.appealDeadline).getTime() - parseAt(data.now).getTime()) / 86_400_000)) : 0);

    if (error) return <Notice tone="danger">{t('tdLive.loadFailed')}</Notice>;
    if (!data) return null;
    const blocked = data.strikes >= data.strikesToBlock;

    return (
        <div className="space-y-6">
            {msg && <Notice tone={msg.ok ? 'ok' : 'danger'}>{msg.text}</Notice>}
            <NoticesCard onSeen={onSeen} />
            <Card title={t('td.countTitle')}>
                <div className="flex flex-wrap items-center gap-6">
                    <div><p className={`text-3xl font-black ${blocked ? 'text-ds-danger' : 'text-ds-text'}`}>{data.strikes} / {data.strikesToBlock}</p><p className="text-xs 3xl:text-sm text-ds-soft">{t('td.countLabel')}</p></div>
                    <p className="flex-1 min-w-[200px] text-sm 3xl:text-base text-ds-soft">{blocked ? t('tdLive.blocked') : t('td.countDesc')}</p>
                </div>
            </Card>

            <Card title={t('td.listTitle')} description={t('tdLive.listDesc')}>
                {data.cases.length === 0 ? <p className="text-sm 3xl:text-base text-ds-soft">{t('tdLive.empty')}</p> : (
                    <div className="space-y-3">
                        {data.cases.map(c => (
                            <div key={c.soundId} className="p-4 rounded-lg border border-ds-border bg-ds-bg space-y-2">
                                <div className="flex flex-wrap items-center gap-2">
                                    <button type="button" disabled={!c.fileUrl} onClick={() => play(c)} aria-label={t('card.play', { name: c.name })}
                                        className="w-8 h-8 rounded-full bg-ds-accent text-ds-on-accent flex items-center justify-center shrink-0 disabled:opacity-40">
                                        {playing === c.soundId ? <Pause className="w-4 h-4" /> : <Play className="w-4 h-4 ml-0.5" />}
                                    </button>
                                    <span className="font-bold text-ds-text">{c.name}</span>
                                    <Tag>{t('td.reason.copyright')}</Tag>
                                    <span className="text-xs 3xl:text-sm text-ds-soft">{fmt(c.confirmedAt)}</span>
                                    <span className="ml-auto"><Tag tone={TONE[c.state]}>{t(`tdLive.state.${c.state}`, { days: daysLeft(c) })}</Tag></span>
                                </div>
                                <p className="text-sm 3xl:text-base text-ds-soft">{t(`tdLive.body.${c.state}`, { days: daysLeft(c) })}</p>
                                {/* El autor ve la obra que se reclama, nunca quién la reclama. Solo http(s): el enlace lo escribió un tercero. */}
                                {(c.originalUrls ?? []).filter(u => /^https?:\/\//i.test(u)).map(u => (
                                    <p key={u} className="text-sm 3xl:text-base text-ds-soft break-all">{t('tdLive.original')} <a href={u} target="_blank" rel="noopener noreferrer nofollow" className="text-ds-text underline">{u}</a></p>
                                ))}
                                {c.appealText && <p className="text-sm 3xl:text-base text-ds-text whitespace-pre-line break-words border-l-2 border-ds-border pl-3">{c.appealText}</p>}
                                {c.state === 'in_review' && (data.canAppeal
                                    ? <button type="button" className="ds-btn ds-btn--primary ds-btn--sm" onClick={() => { setMsg(null); setAppealing(c); }}>{t('td.appeal')}</button>
                                    : <p className="text-xs 3xl:text-sm text-ds-soft">{t('tdLive.ownerOnly')}</p>)}
                            </div>
                        ))}
                    </div>
                )}
            </Card>

            {(data.reportDecisions?.length ?? 0) > 0 && (
                <Card title={t('tdLive.reportsTitle')} description={t('tdLive.reportsDesc')}>
                    <div className="space-y-3">
                        {data.reportDecisions!.map(r => (
                            <div key={r.soundId} className="p-4 rounded-lg border border-ds-border bg-ds-bg space-y-2">
                                <div className="flex flex-wrap items-center gap-2">
                                    <span className="font-bold text-ds-text">{r.name}</span>
                                    <Tag>{t('td.reason.offensive')}</Tag>
                                    <span className="text-xs 3xl:text-sm text-ds-soft">{fmt(r.decidedAt)}</span>
                                    <span className="ml-auto"><Tag tone={r.state === 'removed_offensive' ? 'danger' : 'warn'}>{t(`tdLive.report.${r.state}`)}</Tag></span>
                                </div>
                                <p className="text-sm 3xl:text-base text-ds-soft">{t(`tdLive.reportBody.${r.state}`)}</p>
                            </div>
                        ))}
                    </div>
                </Card>
            )}

            <Card title={t('td.howTitle')}>
                <ol className="list-decimal pl-5 space-y-1.5 text-sm 3xl:text-base text-ds-soft">
                    <li>{t('td.how1')}</li><li>{t('tdLive.how2')}</li><li>{t('td.how3')}</li><li>{t('td.how4')}</li><li>{t('tdLive.how5')}</li>
                </ol>
            </Card>

            {appealing && (
                <Dialog title={t('td.appealTitle')} onClose={() => setAppealing(null)} footer={
                    <>
                        <button type="button" className="ds-btn ds-btn--secondary" onClick={() => setAppealing(null)}>{t('common.cancel')}</button>
                        <button type="button" className="ds-btn ds-btn--primary" disabled={busy || text.trim().length < data.appealMin} onClick={send}>{t('td.appealSend')}</button>
                    </>
                }>
                    <p className="text-sm 3xl:text-base text-ds-soft">{t('td.appealDesc')}</p>
                    <Field label={t('td.appealText')} hint={t('tdLive.appealHint', { min: data.appealMin, max: data.appealMax })}>
                        <textarea className={`${inputClass} min-h-[120px]`} maxLength={data.appealMax} value={text} onChange={e => setText(e.target.value)} />
                    </Field>
                </Dialog>
            )}
        </div>
    );
}
