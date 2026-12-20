import { useEffect, useRef, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { CheckCircle, Pause, Play, Search } from 'lucide-react';
import { TAKEDOWN_TEXTS, type TakedownLang } from './soundTakedownTexts';

// Biblioteca de sonidos F5.1 — pedido público de retiro por derechos de autor, sin cuenta.
// /retiro-sonidos (español) y /sound-takedown (inglés); confirmación en …/confirmar y …/confirm.
// Sin sesión: se usa fetch y no el cliente del panel (que manda el token y redirige al iniciar sesión).

type PublicSound = { id: number; name: string; author: string | null; mediaType: string; durationMs: number | null; fileUrl: string | null; state: 'active' | 'in_review' | 'removed' };

const input = 'w-full px-4 py-3 rounded-lg bg-white dark:bg-pub-bg border border-[#dfe3ea] dark:border-pub-border text-[#1e293b] dark:text-[#f8fafc] placeholder-[#94a3b8] dark:placeholder-[#475569] focus:outline-none focus:ring-2 focus:ring-[#2f5fc6] focus:border-transparent transition-colors';
const label = 'block text-sm font-semibold text-[#1e293b] dark:text-[#f8fafc] mb-1.5';
const hint = 'mt-1 text-xs text-[#5b6475] dark:text-[#8b93a3]';
const card = 'bg-white dark:bg-pub-surface rounded-lg p-5 sm:p-6 border border-[#dfe3ea] dark:border-pub-border';
const h2 = 'text-xl font-bold tracking-tight text-[#12151c] dark:text-white mb-4';
const btnPrimary = 'inline-flex items-center justify-center gap-2 px-5 py-3 rounded-lg bg-[#2f5fc6] hover:bg-[#2752b0] text-white font-semibold disabled:opacity-50 transition-colors';
const btnSecondary = 'inline-flex items-center justify-center gap-2 px-3 py-2 rounded-lg border border-[#dfe3ea] dark:border-pub-border text-sm font-semibold text-[#1e293b] dark:text-[#f8fafc] hover:border-[#2f5fc6] transition-colors';
const note = 'rounded-lg border px-4 py-3 text-sm';
const warn = `${note} border-amber-500/40 bg-amber-500/10 text-amber-800 dark:text-amber-300`;
const bad = `${note} border-red-500/40 bg-red-500/10 text-red-700 dark:text-red-300`;

async function getJson(url: string) {
    const r = await fetch(url, { headers: { Accept: 'application/json' } });
    if (!r.ok) throw r;
    return r.json();
}

async function errorCode(e: unknown): Promise<string> {
    if (e instanceof Response) {
        if (e.status === 429) return 'rate';
        try { return (await e.json())?.code ?? 'generic'; } catch { return 'generic'; }
    }
    return 'generic';
}

function Header({ lang }: { lang: TakedownLang }) {
    const tx = TAKEDOWN_TEXTS[lang];
    return (
        <header className="mb-8 pb-8 border-b border-[#dfe3ea] dark:border-pub-border">
            <h1 className="text-3xl md:text-5xl font-black tracking-tight text-[#12151c] dark:text-white">{tx.title}</h1>
            <p className="mt-3 text-[#5b6475] dark:text-[#8b93a3]">{tx.subtitle}</p>
            <Link to={tx.other.to} className="mt-3 inline-block text-xs font-semibold text-[#2f5fc6] dark:text-pub-accent-hi hover:underline">{tx.other.label}</Link>
        </header>
    );
}

/** Un sonido con su botón de escuchar. */
function SoundRow({ s, lang, playing, onPlay, action }: { s: PublicSound; lang: TakedownLang; playing: boolean; onPlay: () => void; action?: React.ReactNode }) {
    const tx = TAKEDOWN_TEXTS[lang];
    const canPlay = !!s.fileUrl && (s.mediaType === 'sound' || s.mediaType === 'video');
    return (
        <div className="flex items-center gap-3 py-3">
            <button type="button" onClick={onPlay} disabled={!canPlay} aria-label={playing ? tx.stop : tx.listen}
                className="shrink-0 w-10 h-10 rounded-full flex items-center justify-center bg-[#2f5fc6] text-white disabled:opacity-30">
                {playing ? <Pause className="w-4 h-4" /> : <Play className="w-4 h-4 ml-0.5" />}
            </button>
            <div className="min-w-0 flex-1">
                <p className="font-semibold text-[#12151c] dark:text-white truncate">{s.name}</p>
                <p className="text-xs text-[#5b6475] dark:text-[#8b93a3] truncate">
                    {s.author ? tx.by(s.author) : ''}{s.durationMs ? `${s.author ? ' · ' : ''}${(s.durationMs / 1000).toFixed(1)} s` : ''}
                </p>
            </div>
            {action}
        </div>
    );
}

export default function SoundTakedownPage({ lang }: { lang: TakedownLang }) {
    const tx = TAKEDOWN_TEXTS[lang];
    const [params] = useSearchParams();
    const [enabled, setEnabled] = useState<boolean | null>(null);
    const [q, setQ] = useState('');
    const [results, setResults] = useState<PublicSound[] | null>(null);
    const [picked, setPicked] = useState<PublicSound | null>(null);
    const [linkMiss, setLinkMiss] = useState(false);
    const [form, setForm] = useState({ name: '', email: '', url: '', detail: '', statement: false, website: '' });
    const [sending, setSending] = useState(false);
    const [error, setError] = useState<string | null>(null);
    const [sentTo, setSentTo] = useState<string | null>(null);
    const [playing, setPlaying] = useState<number | null>(null);
    const audio = useRef<HTMLAudioElement | null>(null);

    useEffect(() => {
        getJson('/api/public/sound-library/takedown/config').then(r => setEnabled(!!r.enabled)).catch(() => setEnabled(false));
    }, []);

    // Enlace «Pedir retiro» de un sonido: viene elegido
    useEffect(() => {
        const id = Number(params.get('sound'));
        if (!enabled || !id) return;
        getJson(`/api/public/sound-library/takedown/sounds?id=${id}`)
            .then(r => { const s = (r.sounds as PublicSound[])[0]; if (s) setPicked(s); else setLinkMiss(true); })
            .catch(() => setLinkMiss(true));
    }, [enabled, params]);

    // Búsqueda al escribir (con una pausa corta)
    useEffect(() => {
        if (!enabled || picked) return;
        const term = q.trim();
        if (term.length < 2) { setResults(null); return; }
        const h = setTimeout(() => {
            getJson(`/api/public/sound-library/takedown/sounds?q=${encodeURIComponent(term)}`).then(r => setResults(r.sounds)).catch(() => setResults([]));
        }, 300);
        return () => clearTimeout(h);
    }, [q, enabled, picked]);

    useEffect(() => () => audio.current?.pause(), []);

    const play = (s: PublicSound) => {
        if (playing === s.id) { audio.current?.pause(); setPlaying(null); return; }
        audio.current?.pause();
        if (!s.fileUrl) return;
        const a = new Audio(s.fileUrl);
        a.onended = () => setPlaying(null);
        a.play().then(() => setPlaying(s.id)).catch(() => setPlaying(null));
        audio.current = a;
    };

    const submit = async (e: React.FormEvent) => {
        e.preventDefault();
        if (!picked) { setError('no_sound'); return; }
        setSending(true); setError(null);
        try {
            const r = await fetch('/api/public/sound-library/takedown', {
                method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
                body: JSON.stringify({ soundId: picked.id, name: form.name, email: form.email, originalUrl: form.url, detail: form.detail,
                    statement: form.statement, locale: lang, website: form.website }),
            });
            if (!r.ok) throw r;
            setSentTo(form.email.trim());
        } catch (err) {
            setError(await errorCode(err));
        } finally { setSending(false); }
    };

    const reset = () => {
        setSentTo(null); setPicked(null); setQ(''); setResults(null); setError(null); setLinkMiss(false);
        setForm({ name: '', email: form.email, url: '', detail: '', statement: false, website: '' });
    };

    return (
        <article className="max-w-3xl 3xl:max-w-4xl" lang={lang}>
            <Header lang={lang} />
            <div className="space-y-3 mb-8 text-[15px] 3xl:text-base leading-relaxed text-[#475569] dark:text-[#b4bccb]">
                {tx.intro.map((p, i) => <p key={i}>{p}</p>)}
                <p><Link to={tx.termsHref} className="font-semibold text-[#2f5fc6] dark:text-pub-accent-hi hover:underline">{tx.termsLink}</Link></p>
            </div>

            {enabled === null && <p className="text-[#5b6475] dark:text-[#8b93a3]">{tx.loading}</p>}
            {enabled === false && <p className={warn}>{tx.closed}</p>}

            {enabled && sentTo && (
                <div className={`${card} text-center space-y-4`}>
                    <CheckCircle className="w-14 h-14 text-green-500 mx-auto" />
                    <h2 className="text-2xl font-bold text-[#12151c] dark:text-white">{tx.sentTitle}</h2>
                    <p className="text-[#475569] dark:text-[#b4bccb]">{tx.sent(sentTo)}</p>
                    <p className="text-sm text-[#5b6475] dark:text-[#8b93a3]">{tx.sentSpam}</p>
                    <button type="button" className={btnSecondary} onClick={reset}>{tx.another}</button>
                </div>
            )}

            {enabled && !sentTo && (
                <form onSubmit={submit} className="space-y-6" noValidate>
                    <section className={card}>
                        <h2 className={h2}>{tx.step1}</h2>
                        {picked ? (
                            <>
                                <SoundRow s={picked} lang={lang} playing={playing === picked.id} onPlay={() => play(picked)}
                                    action={<button type="button" className={btnSecondary} onClick={() => { setPicked(null); setError(null); }}>{tx.change}</button>} />
                                {picked.state === 'in_review' && <p className={warn}>{tx.inReview}</p>}
                                {picked.state === 'removed' && <p className={warn}>{tx.removed}</p>}
                            </>
                        ) : (
                            <>
                                {linkMiss && <p className={`${warn} mb-4`}>{tx.notFound}</p>}
                                <label htmlFor="td-q" className={label}>{tx.searchLabel}</label>
                                <div className="relative">
                                    <Search className="w-4 h-4 absolute left-3 top-1/2 -translate-y-1/2 text-[#94a3b8]" />
                                    <input id="td-q" className={`${input} pl-9`} value={q} onChange={e => setQ(e.target.value)} placeholder={tx.searchPh} maxLength={60} autoComplete="off" />
                                </div>
                                {results === null && <p className={hint}>{tx.searchHint}</p>}
                                {results?.length === 0 && <p className="mt-3 text-sm text-[#5b6475] dark:text-[#8b93a3]">{tx.noResults}</p>}
                                {results && results.length > 0 && (
                                    <div className="mt-2 divide-y divide-[#dfe3ea] dark:divide-pub-border">
                                        {results.map(s => (
                                            <SoundRow key={s.id} s={s} lang={lang} playing={playing === s.id} onPlay={() => play(s)}
                                                action={<button type="button" className={btnSecondary} onClick={() => { setPicked(s); setError(null); }}>{tx.pick}</button>} />
                                        ))}
                                    </div>
                                )}
                            </>
                        )}
                    </section>

                    <section className={`${card} space-y-5`}>
                        <h2 className={h2}>{tx.step2}</h2>
                        <div>
                            <label htmlFor="td-name" className={label}>{tx.name}</label>
                            <input id="td-name" className={input} value={form.name} onChange={e => setForm(f => ({ ...f, name: e.target.value }))} maxLength={100} autoComplete="name" required />
                        </div>
                        <div>
                            <label htmlFor="td-email" className={label}>{tx.email}</label>
                            <input id="td-email" type="email" className={input} value={form.email} onChange={e => setForm(f => ({ ...f, email: e.target.value }))} maxLength={200} autoComplete="email" required />
                            <p className={hint}>{tx.emailHint}</p>
                        </div>
                        <div>
                            <label htmlFor="td-url" className={label}>{tx.url}</label>
                            <input id="td-url" type="url" className={input} value={form.url} onChange={e => setForm(f => ({ ...f, url: e.target.value }))} maxLength={500} placeholder="https://" required />
                            <p className={hint}>{tx.urlHint}</p>
                        </div>
                        <div>
                            <label htmlFor="td-detail" className={label}>{tx.detail}</label>
                            <textarea id="td-detail" rows={4} className={input} value={form.detail} onChange={e => setForm(f => ({ ...f, detail: e.target.value }))} maxLength={2000} placeholder={tx.detailPh} />
                        </div>
                        {/* Trampa para bots: oculta para las personas */}
                        <input type="text" name="website" tabIndex={-1} autoComplete="off" aria-hidden="true" className="hidden" value={form.website} onChange={e => setForm(f => ({ ...f, website: e.target.value }))} />
                        <label className="flex items-start gap-3 text-sm text-[#1e293b] dark:text-[#e6e9ef]">
                            <input type="checkbox" className="mt-1 w-4 h-4 accent-[#2f5fc6]" checked={form.statement} onChange={e => setForm(f => ({ ...f, statement: e.target.checked }))} />
                            <span>{tx.statement}</span>
                        </label>
                    </section>

                    {error && <p className={bad} role="alert">{tx.errors[error] ?? tx.errors.generic}</p>}
                    <button type="submit" className={btnPrimary} disabled={sending || picked?.state === 'in_review' || picked?.state === 'removed'}>
                        {sending ? tx.sending : tx.submit}
                    </button>
                </form>
            )}
        </article>
    );
}

/** Abrir el enlace del correo: confirma el pedido (y el sonido se oculta de la biblioteca). */
export function SoundTakedownConfirmPage({ lang }: { lang: TakedownLang }) {
    const tx = TAKEDOWN_TEXTS[lang];
    const c = tx.confirm;
    const [params] = useSearchParams();
    const [state, setState] = useState<{ code: string | null; sound?: string } | 'working'>('working');
    const once = useRef(false);

    useEffect(() => {
        if (once.current) return;
        once.current = true;
        fetch('/api/public/sound-library/takedown/confirm', {
            method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
            body: JSON.stringify({ token: params.get('token') ?? '' }),
        }).then(async r => {
            if (!r.ok) throw r;
            const d = await r.json();
            setState({ code: d.already ? 'already' : null, sound: d.sound ?? '' });
        }).catch(async e => setState({ code: await errorCode(e) }));
    }, [params]);

    const ok = state !== 'working' && (state.code === null || state.code === 'already');
    return (
        <article className="max-w-3xl 3xl:max-w-4xl" lang={lang}>
            <Header lang={lang} />
            <div className={`${card} space-y-4`}>
                <h2 className="text-2xl font-bold text-[#12151c] dark:text-white">{ok ? c.okTitle : c.title}</h2>
                {state === 'working' && <p className="text-[#5b6475] dark:text-[#8b93a3]">{c.working}</p>}
                {state !== 'working' && state.code === null && <p className="text-[#475569] dark:text-[#b4bccb]">{c.ok(state.sound ?? '')}</p>}
                {state !== 'working' && state.code === 'already' && <p className="text-[#475569] dark:text-[#b4bccb]">{c.already(state.sound ?? '')}</p>}
                {state !== 'working' && !ok && <p className={bad} role="alert">{c[state.code ?? 'generic'] ?? c.generic}</p>}
                {state !== 'working' && !ok && (
                    <Link to={lang === 'en' ? '/sound-takedown' : '/retiro-sonidos'} className={btnSecondary}>{c.back}</Link>
                )}
                {ok && <Link to={tx.termsHref} className="inline-block text-sm font-semibold text-[#2f5fc6] dark:text-pub-accent-hi hover:underline">{tx.termsLink}</Link>}
            </div>
        </article>
    );
}
