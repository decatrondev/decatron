import { useEffect, useMemo, useRef, useState } from 'react';
import { useParams, useSearchParams } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { Check, Coins, Copy, HandCoins, MessageSquare, Pause, Play, Search, Volume2 } from 'lucide-react';
import api from '../services/api';
import { Chip, Notice } from './song-request-public/shared';
import RankingTab, { type RankingPeriod } from './sounds-public/RankingTab';

// Página pública de sonidos: /sonidos/:channelName y /sounds/:channelName (.dev/plans/biblioteca-sonidos/PLAN.md, F6.1).
// Mismo marco que /sr/:channelName. Se escucha cada sonido del perfil activo y se ve cómo pedirlo; desde aquí no se cobra nada.

type Kind = 'reward' | 'command' | 'tip';
interface Way { kind: Kind; platform: 'twitch' | 'kick' | null; title: string | null; cost: number | null; command: string | null; role: string | null; tipMin: number | null; limited: boolean }
interface Media { url: string; type: 'sound' | 'video' | 'image' | 'gif' }
interface Sound { id: number; name: string; adult: boolean; author: string | null; imageUrl: string | null; media: Media[]; ways: Way[]; cooldownS: number; userCooldownS: number; perStreamLimit: number | null }
interface PageData {
    enabled: boolean;
    channel: { login: string; displayName: string; avatarUrl?: string | null };
    soundsOff?: boolean; paused?: boolean; tipUrl?: string | null; tipCurrency?: string | null; sounds?: Sound[];
    ranking?: { periods: RankingPeriod[]; defaultPeriod: RankingPeriod } | null;
}

const REFRESH_MS = 30_000;
const KINDS: Kind[] = ['reward', 'command', 'tip'];
const ICON = { reward: Coins, command: MessageSquare, tip: HandCoins };
const PLATFORM = { twitch: 'Twitch', kick: 'Kick' };
const norm = (s: string) => s.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase();

export default function SoundsPublicPage() {
    const { channelName = '' } = useParams<{ channelName: string }>();
    const channel = channelName.toLowerCase();
    const { t, i18n, ready } = useTranslation('soundlibrary');
    const [status, setStatus] = useState<'loading' | 'ok' | 'disabled' | 'notfound' | 'error'>('loading');
    const [data, setData] = useState<PageData | null>(null);
    const [params, setParams] = useSearchParams();
    const tab = params.get('tab') === 'ranking' && data?.ranking ? 'ranking' : 'sounds';
    const setTab = (next: 'sounds' | 'ranking') => {
        stop();
        setParams(prev => {
            const p = new URLSearchParams(prev);
            if (next === 'sounds') p.delete('tab'); else p.set('tab', next);
            return p;
        }, { replace: true });
    };
    const [search, setSearch] = useState('');
    const [kind, setKind] = useState<Kind | 'all'>('all');
    const [volume, setVolume] = useState(60);
    const [playing, setPlaying] = useState<{ id: number; media: Media } | null>(null);
    const [adultOk, setAdultOk] = useState(false);
    const [asking, setAsking] = useState<Sound | null>(null);
    const [copied, setCopied] = useState<string | null>(null);
    const audio = useRef<HTMLAudioElement | null>(null);
    const video = useRef<HTMLVideoElement | null>(null);

    useEffect(() => {
        let alive = true;
        const load = async (quiet: boolean) => {
            try {
                const res = await api.get(`/public/sounds/${encodeURIComponent(channel)}`);
                if (!alive) return;
                setData(res.data);
                setStatus(res.data.enabled ? 'ok' : 'disabled');
            } catch (e) {
                // Una actualización automática que falla no borra lo que ya se ve
                if (alive && !quiet) setStatus((e as { response?: { status?: number } })?.response?.status === 404 ? 'notfound' : 'error');
            }
        };
        setStatus('loading');
        load(false);
        const id = window.setInterval(() => { if (!document.hidden) load(true); }, REFRESH_MS);
        return () => { alive = false; window.clearInterval(id); };
    }, [channel]);

    const name = data?.channel.displayName ?? channelName;
    useEffect(() => { if (data && ready) document.title = t('page.pageTitle', { name: data.channel.displayName }); }, [data, t, ready]);

    // Se comparte por enlace, no se busca en Google (como el ranking de watchtime)
    useEffect(() => {
        const el = document.createElement('meta');
        el.name = 'robots'; el.content = 'noindex';
        document.head.appendChild(el);
        return () => el.remove();
    }, []);

    useEffect(() => () => { audio.current?.pause(); }, []);
    useEffect(() => {
        if (audio.current) audio.current.volume = volume / 100;
        if (video.current) video.current.volume = volume / 100;
    }, [volume, playing]);

    const stop = () => { audio.current?.pause(); audio.current = null; setPlaying(null); };
    const start = (s: Sound) => {
        stop();
        // Con varios archivos suena uno al azar, igual que en el stream
        const media = s.media[Math.floor(Math.random() * s.media.length)];
        if (media.type === 'sound') {
            const a = new Audio(media.url);
            a.volume = volume / 100;
            const done = () => { if (audio.current === a) { audio.current = null; setPlaying(null); } };
            a.onended = done; a.onerror = done;
            audio.current = a;
            a.play().catch(done);
        }
        setPlaying({ id: s.id, media });
    };
    const toggle = (s: Sound) => {
        if (playing?.id === s.id) return stop();
        if (s.adult && !adultOk) return setAsking(s);
        start(s);
    };
    const copy = async (text: string) => {
        try { await navigator.clipboard.writeText(text); } catch { return; }
        setCopied(text);
        window.setTimeout(() => setCopied(c => (c === text ? null : c)), 1500);
    };

    const sounds = useMemo(() => data?.sounds ?? [], [data]);
    const kinds = KINDS.filter(k => sounds.some(s => s.ways.some(w => w.kind === k)));
    const activeKind = kind !== 'all' && kinds.includes(kind) ? kind : 'all';
    const query = norm(search.trim().replace(/^!/, ''));
    const shown = sounds.filter(s => (activeKind === 'all' || s.ways.some(w => w.kind === activeKind))
        && (!query || norm(s.name).includes(query) || s.ways.some(w => norm(w.command ?? w.title ?? '').includes(query))));

    const wait = (s: number) => (s < 60 ? t('page.seconds', { n: s }) : s < 3600 ? t('page.minutes', { n: Math.round(s / 6) / 10 }) : t('page.hours', { n: Math.round(s / 360) / 10 }));
    const limits = (s: Sound) => [
        s.cooldownS > 0 && t('page.cooldown', { time: wait(s.cooldownS) }),
        s.userCooldownS > 0 && t('page.userCooldown', { time: wait(s.userCooldownS) }),
        s.perStreamLimit && t('page.perStream', { count: s.perStreamLimit }),
    ].filter(Boolean).join(' · ');
    const money = (n: number) => `${n.toLocaleString(i18n.language, { maximumFractionDigits: 2 })} ${data?.tipCurrency ?? ''}`.trim();

    const small = 'text-xs 3xl:text-sm 4xl:text-base';
    const body = 'text-sm 3xl:text-base 4xl:text-lg';

    const renderWay = (s: Sound, w: Way, i: number) => {
        const Icon = ICON[w.kind];
        const note = [w.kind === 'command' && w.role && w.role !== 'everyone' ? t(`page.role.${w.role}`) : '', w.limited ? limits(s) : ''].filter(Boolean).join(' · ');
        return (
            <li key={i} className="flex items-start gap-2.5 py-2">
                <Icon className="w-4 h-4 4xl:w-5 4xl:h-5 mt-0.5 shrink-0 text-ds-soft" aria-hidden />
                <div className="min-w-0 flex-1">
                    {w.kind === 'reward' && (
                        <p className={`${body} break-words`}>
                            <span className="font-semibold">{w.title}</span>
                            <span className="text-ds-soft"> · {w.cost != null ? t('page.points', { n: w.cost.toLocaleString(i18n.language), platform: PLATFORM[w.platform!] }) : t('page.pointsNoCost', { platform: PLATFORM[w.platform!] })}</span>
                        </p>
                    )}
                    {w.kind === 'command' && <p className={`${body} font-mono font-semibold break-words`}>{w.command}</p>}
                    {w.kind === 'tip' && (
                        <p className={body}>
                            {t('page.tipFrom', { amount: money(w.tipMin ?? 0) })}
                            {data?.tipUrl && <> · <a href={data.tipUrl} className="font-semibold text-pub-accent-hi hover:underline">{t('page.tipGo')}</a></>}
                        </p>
                    )}
                    {note && <p className={`${small} text-ds-soft mt-0.5`}>{note}</p>}
                </div>
                {w.kind === 'command' && (
                    <button type="button" onClick={() => copy(w.command!)} aria-label={t('page.copy', { command: w.command })} title={t('page.copy', { command: w.command })}
                        className="shrink-0 p-1.5 rounded border border-pub-border text-ds-soft hover:text-ds-text hover:border-pub-accent/50 transition-colors">
                        {copied === w.command ? <Check className="w-4 h-4 text-ds-ok" /> : <Copy className="w-4 h-4" />}
                    </button>
                )}
            </li>
        );
    };

    const renderSound = (s: Sound) => {
        const on = playing?.id === s.id;
        const hidden = s.adult && !adultOk;
        return (
            <li key={s.id} className={`rounded-lg border bg-pub-surface p-4 4xl:p-6 transition-colors ${on ? 'border-pub-accent' : 'border-pub-border'}`}>
                <div className="flex items-center gap-3 4xl:gap-4">
                    <button type="button" onClick={() => toggle(s)} aria-label={t(on ? 'page.stop' : 'page.play', { name: s.name })}
                        className="w-11 h-11 4xl:w-14 4xl:h-14 shrink-0 rounded-full bg-pub-accent text-white flex items-center justify-center hover:brightness-110 transition">
                        {on ? <Pause className="w-5 h-5" /> : <Play className="w-5 h-5 ml-0.5" />}
                    </button>
                    <div className="min-w-0 flex-1">
                        <p className="flex items-center gap-2">
                            <span className="font-bold text-base 3xl:text-lg 4xl:text-2xl truncate">{s.name}</span>
                            {s.adult && <span className={`${small} font-mono shrink-0`}><Chip tone="amber">+18</Chip></span>}
                        </p>
                        {(s.author || s.media.length > 1) && (
                            <p className={`${small} text-ds-soft truncate`}>
                                {[s.author && t('page.by', { author: s.author }), s.media.length > 1 && t('page.random', { count: s.media.length })].filter(Boolean).join(' · ')}
                            </p>
                        )}
                    </div>
                    {s.imageUrl && !hidden && <img src={s.imageUrl} alt="" loading="lazy" className="w-11 h-11 4xl:w-14 4xl:h-14 shrink-0 rounded object-cover" />}
                </div>
                {on && playing.media.type === 'video' && (
                    <video ref={video} src={playing.media.url} autoPlay playsInline onEnded={stop} onError={stop} className="mt-3 w-full max-h-72 rounded bg-black" />
                )}
                {on && (playing.media.type === 'image' || playing.media.type === 'gif') && (
                    <img src={playing.media.url} alt={s.name} className="mt-3 w-full max-h-72 object-contain rounded" />
                )}
                <ul className="mt-3 pt-1 border-t border-pub-border-soft divide-y divide-pub-border-soft">{s.ways.map((w, i) => renderWay(s, w, i))}</ul>
            </li>
        );
    };

    // Los textos de este módulo se piden aparte: hasta que llegan no se dibuja nada (si no, se verían las claves)
    if (!ready) return <div className="min-h-screen bg-pub-bg" />;

    return (
        <div className="dark min-h-screen bg-pub-bg text-ds-text relative overflow-x-hidden">
            <div
                className="pointer-events-none fixed inset-0 opacity-[0.04]"
                style={{ backgroundImage: 'linear-gradient(#3161d8 1px, transparent 1px), linear-gradient(90deg, #3161d8 1px, transparent 1px)', backgroundSize: '40px 40px' }}
            />
            <div className="snd-page relative max-w-4xl 3xl:max-w-6xl mx-auto px-4 sm:px-6 py-10 sm:py-16 4xl:py-24">
                <header className="flex items-center gap-4 4xl:gap-6 mb-8 4xl:mb-12">
                    {data?.channel.avatarUrl
                        ? <img src={data.channel.avatarUrl} alt="" className="w-14 h-14 3xl:w-16 3xl:h-16 4xl:w-20 4xl:h-20 rounded-full border-2 border-pub-accent/40 shrink-0" />
                        : <div className="w-14 h-14 3xl:w-16 3xl:h-16 4xl:w-20 4xl:h-20 rounded-full bg-pub-raised border-2 border-pub-border shrink-0" />}
                    <div className="min-w-0 flex-1">
                        <p className={`font-mono ${small} uppercase tracking-widest text-pub-accent-hi/80`}>{t('page.label')}</p>
                        <h1 className="text-2xl sm:text-3xl 3xl:text-4xl 4xl:text-5xl font-black truncate">{name}</h1>
                    </div>
                    {status === 'ok' && (data?.soundsOff || data?.paused) && (
                        <span className={`font-mono ${small} shrink-0`}><Chip tone={data.soundsOff ? 'red' : 'amber'}>{t(data.soundsOff ? 'page.off' : 'page.paused')}</Chip></span>
                    )}
                </header>

                {status === 'loading' && <p className={`font-mono ${body} text-ds-soft animate-pulse`}>{t('page.loading')}</p>}
                {status === 'notfound' && <Notice text={t('page.notFound', { channel: channelName })} tone="error" />}
                {status === 'error' && <Notice text={t('page.error')} tone="error" />}
                {status === 'disabled' && <Notice text={t('page.disabled')} />}
                {status === 'ok' && data?.ranking && (
                    <nav role="tablist" className="flex mb-8 4xl:mb-12 border-b border-pub-border">
                        {(['sounds', 'ranking'] as const).map(id => (
                            <button key={id} type="button" role="tab" aria-selected={tab === id} onClick={() => setTab(id)}
                                className={`px-4 py-2.5 4xl:px-6 4xl:py-3.5 font-mono ${small} uppercase tracking-widest border-b-2 -mb-px transition-colors ${tab === id
                                    ? 'border-pub-accent text-pub-accent-hi' : 'border-transparent text-ds-soft hover:text-ds-text'}`}>
                                {t(`page.tabs.${id}`)}
                            </button>
                        ))}
                    </nav>
                )}
                {status === 'ok' && tab === 'ranking' && data?.ranking && <RankingTab channel={channel} periods={data.ranking.periods} defaultPeriod={data.ranking.defaultPeriod} />}
                {status === 'ok' && tab === 'sounds' && sounds.length === 0 && <Notice text={t(data?.soundsOff ? 'page.offBody' : 'page.empty')} />}

                {status === 'ok' && tab === 'sounds' && sounds.length > 0 && (
                    <>
                        <p className={`${body} text-ds-soft mb-5`}>
                            {t('page.intro')}{kinds.includes('reward') && <> {t('page.introPoints')}</>}
                        </p>
                        <div className="flex flex-wrap items-center gap-3 mb-4">
                            <div className="relative w-full sm:w-72 4xl:w-96">
                                <Search className="w-4 h-4 absolute left-3 top-1/2 -translate-y-1/2 text-ds-soft" aria-hidden />
                                <input value={search} maxLength={60} onChange={e => setSearch(e.target.value)} placeholder={t('page.search')} aria-label={t('page.search')}
                                    className={`w-full rounded-lg border border-pub-border bg-pub-surface pl-9 pr-4 py-2.5 4xl:py-3.5 ${body} placeholder:text-ds-soft focus:outline-none focus:border-pub-accent`} />
                            </div>
                            <label className="flex items-center gap-2 text-ds-soft sm:ml-auto">
                                <Volume2 className="w-4 h-4" aria-hidden />
                                <input type="range" min={0} max={100} value={volume} onChange={e => setVolume(Number(e.target.value))} aria-label={t('page.volume')} className="w-32 4xl:w-44 accent-pub-accent" />
                            </label>
                        </div>
                        {kinds.length > 1 && (
                            <div className="flex flex-wrap gap-2 mb-6" role="group" aria-label={t('page.filter')}>
                                {(['all', ...kinds] as const).map(k => (
                                    <button key={k} type="button" aria-pressed={activeKind === k} onClick={() => setKind(k)}
                                        className={`px-3.5 py-1.5 4xl:px-5 4xl:py-2.5 rounded-lg border ${body} transition-colors ${activeKind === k
                                            ? 'border-pub-accent text-ds-text bg-pub-raised' : 'border-pub-border text-ds-soft hover:text-ds-text'}`}>
                                        {t(`page.kind.${k}`)}
                                    </button>
                                ))}
                            </div>
                        )}
                        {shown.length === 0 ? <Notice text={t('page.noResults')} /> : <ul className="grid grid-cols-1 md:grid-cols-2 gap-4 4xl:gap-6">{shown.map(renderSound)}</ul>}
                    </>
                )}

                <footer className={`mt-16 pt-6 border-t border-pub-border font-mono ${small} text-ds-soft flex items-center justify-between flex-wrap gap-2`}>
                    <span>{t('page.footer')}</span>
                    <span className="text-pub-accent-hi/60">{window.location.host}</span>
                </footer>
            </div>

            {asking && (
                <div className="fixed inset-0 z-50 flex items-center justify-center p-4 bg-black/70" onClick={() => setAsking(null)} onKeyDown={e => { if (e.key === 'Escape') setAsking(null); }}>
                    <div role="dialog" aria-modal="true" aria-labelledby="adult-title" onClick={e => e.stopPropagation()} className="w-full max-w-md rounded-lg border border-pub-border bg-pub-surface p-6">
                        <h2 id="adult-title" className="text-lg 3xl:text-xl font-bold">{t('page.adultTitle')}</h2>
                        <p className={`${body} text-ds-soft mt-2`}>{t('page.adultBody')}</p>
                        <div className="flex flex-wrap justify-end gap-3 mt-6">
                            <button type="button" onClick={() => setAsking(null)} className={`px-4 py-2 rounded-lg border border-pub-border ${body} hover:border-pub-accent/50`}>{t('common.cancel')}</button>
                            <button type="button" autoFocus onClick={() => { const s = asking; setAdultOk(true); setAsking(null); start(s); }} className={`px-4 py-2 rounded-lg bg-pub-accent text-white font-semibold ${body}`}>{t('page.adultOk')}</button>
                        </div>
                    </div>
                </div>
            )}
            {/* 4K sin escalado del sistema: igual que /sr */}
            <style>{'@media (min-width: 3200px) { .snd-page { zoom: 1.6; } }'}</style>
        </div>
    );
}
