import { useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ChevronLeft, ChevronRight, Filter, LayoutGrid, List, Pause, Play, Plus, Search, Upload, Heart } from 'lucide-react';
import { Card, Field, Toggle, inputClass } from '../../../components/overlay-editor/ui';
import { TERMS_VERSION } from '../../legal/soundLibraryTerms';
import { CATEGORIES, MEDIA_TYPES, MOODS, fmtCount, fmtDuration, type Category, type LibrarySound, type MediaType, type Mood } from './data';
import type { Draft } from './store';
import type { LiveDraft } from './live';
import { LiveCreateDialog, PublishDialog } from './LiveCreate';
import { ReportDialog } from './LiveReport';
import { Chip, Dialog, Notice, SoundCard, SubTabs, Tag, Waveform, usePreview } from './shared';

type Sub = 'explore' | 'mine' | 'favs';
type Sort = 'trend' | 'popular' | 'subs' | 'followers' | 'new';
type Dur = 'short' | 'medium' | 'long';

const durOf = (d: number): Dur => (d < 2 ? 'short' : d <= 7 ? 'medium' : 'long');

export default function LibraryTab({ d, onNavigateTakedowns }: { d: Draft; onNavigateTakedowns: () => void }) {
    const { t, i18n } = useTranslation('soundlibrary');
    const preview = usePreview();
    const [sub, setSub] = useState<Sub>('explore');
    const [q, setQ] = useState('');
    const [sort, setSort] = useState<Sort>('trend');
    const [view, setView] = useState<'grid' | 'list'>('grid');
    const [showFilters, setShowFilters] = useState(true);
    const [origins, setOrigins] = useState<Set<'decatron' | 'community'>>(new Set());
    const [durs, setDurs] = useState<Set<Dur>>(new Set());
    const [types, setTypes] = useState<Set<MediaType>>(new Set());
    const [cats, setCats] = useState<Set<Category>>(new Set());
    const [moods, setMoods] = useState<Set<Mood>>(new Set());
    const [adding, setAdding] = useState<LibrarySound | null>(null);
    const [creating, setCreating] = useState(false);
    const [featIdx, setFeatIdx] = useState(0);
    const [publishing, setPublishing] = useState<LibrarySound | null>(null);
    const [mineMsg, setMineMsg] = useState<string | null>(null);
    const [flagging, setFlagging] = useState<LibrarySound | null>(null);
    const live = d.live ? (d as LiveDraft) : null;
    // Panel real: los órdenes por rol (F4.5b) cuentan los usos de la semana según el rol de quien pidió; además «Nuevos».
    const sorts: Sort[] = live ? ['trend', 'popular', 'subs', 'followers', 'new'] : ['trend', 'popular', 'subs', 'followers'];

    const toggle = <T,>(set: Set<T>, v: T, fn: (s: Set<T>) => void) => { const n = new Set(set); if (n.has(v)) n.delete(v); else n.add(v); fn(n); };

    const library = d.sounds.filter(s => s.origin !== 'mine' || s.visibility === 'public');
    const filtered = useMemo(() => {
        const text = q.trim().toLowerCase();
        const list = library.filter(s =>
            (!s.takedown)
            && (d.showAdult || !s.adult)
            && (!text || s.name.toLowerCase().includes(text) || s.tags.some(x => x.includes(text)) || s.author.toLowerCase().includes(text))
            && (origins.size === 0 || origins.has(s.origin === 'decatron' ? 'decatron' : 'community'))
            && (types.size === 0 || types.has(s.type))
            && (durs.size === 0 || durs.has(durOf(s.duration)))
            && (cats.size === 0 || cats.has(s.category))
            && (moods.size === 0 || s.moods.some(m => moods.has(m))));
        const key: Record<Sort, (s: LibrarySound) => number> = { trend: s => s.trend, popular: s => s.plays, subs: s => s.subPlays, followers: s => s.followerPlays, new: s => (s.publishedAt ? Date.parse(s.publishedAt) : 0) };
        return [...list].sort((a, b) => key[sort](b) - key[sort](a));
    }, [library, q, origins, types, durs, cats, moods, sort, d.showAdult]);

    const featured = library.filter(s => s.featured);
    const mine = d.sounds.filter(s => s.origin === 'mine');
    const favs = d.sounds.filter(s => d.favs.has(s.id));
    const anyFilter = origins.size + types.size + durs.size + cats.size + moods.size > 0 || q !== '';

    const card = (s: LibrarySound) => (
        <SoundCard key={s.id} sound={s} playing={preview.playing === s.id} onPlay={() => preview.play(s.id, s.duration)}
            fav={d.favs.has(s.id)} onFav={() => d.toggleFav(s.id)} onAdd={() => setAdding(s)}
            onFlag={live && s.origin !== 'mine' ? () => setFlagging(s) : undefined} />
    );

    const row = (s: LibrarySound) => (
        <div key={s.id} className="flex items-center gap-3 px-3 py-2 rounded-lg border border-ds-border bg-ds-surface">
            <button type="button" onClick={() => preview.play(s.id, s.duration)} className="w-9 h-9 shrink-0 rounded-full bg-ds-accent text-ds-on-accent flex items-center justify-center" aria-label={t('card.play', { name: s.name })}>
                {preview.playing === s.id ? <Pause className="w-4 h-4" /> : <Play className="w-4 h-4 ml-0.5" />}
            </button>
            <div className="min-w-0 flex-1">
                <p className="font-bold text-sm 3xl:text-base text-ds-text truncate">{s.name}</p>
                <p className="text-xs 3xl:text-sm text-ds-soft truncate">{t(`type.${s.type}`)} · {t('card.by', { author: s.author })} · {t(`cat.${s.category}`)} · {s.moods.map(m => t(`mood.${m}`)).join(', ')}</p>
            </div>
            <div className="hidden md:block w-40 h-6"><Waveform seed={s.id} active={preview.playing === s.id} bars={36} /></div>
            <span className="hidden sm:inline text-xs 3xl:text-sm text-ds-soft w-16 text-right">{fmtCount(s.plays)}</span>
            <span className="text-xs 3xl:text-sm text-ds-soft w-12 text-right">{fmtDuration(s.duration)}</span>
            <Tag tone={s.origin === 'decatron' ? 'accent' : undefined}>{t(`origin.${s.origin}`)}</Tag>
            <button type="button" onClick={() => d.toggleFav(s.id)} className={`p-1.5 rounded-md border ${d.favs.has(s.id) ? 'border-ds-accent text-ds-accent-text' : 'border-ds-border text-ds-soft'}`} aria-label={t('card.fav')}><Heart className={`w-4 h-4 ${d.favs.has(s.id) ? 'fill-current' : ''}`} /></button>
            <button type="button" onClick={() => setAdding(s)} className="p-1.5 rounded-md border border-ds-border text-ds-soft hover:text-ds-text" aria-label={t('card.add')}><Plus className="w-4 h-4" /></button>
        </div>
    );

    const grid = (list: LibrarySound[]) => view === 'grid'
        ? <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-3 2xl:grid-cols-4 4xl:grid-cols-5 gap-3 3xl:gap-4">{list.map(card)}</div>
        : <div className="space-y-2">{list.map(row)}</div>;

    return (
        <div className="space-y-6">
            <div className="flex flex-wrap items-end justify-between gap-3">
                <SubTabs<Sub> value={sub} onChange={setSub} items={[
                    { id: 'explore', label: t('library.explore') },
                    { id: 'mine', label: t('library.mine'), count: mine.length },
                    { id: 'favs', label: t('library.favs'), count: favs.length },
                ]} />
                <button type="button" className="ds-btn ds-btn--primary" onClick={() => setCreating(true)}><Upload className="w-4 h-4" />{t('library.create')}</button>
            </div>

            {sub === 'explore' && (
                <>
                    <div className="space-y-3">
                        <div className="flex flex-col lg:flex-row gap-3">
                            <div className="relative flex-1 lg:min-w-[16rem]">
                                <Search className="w-4 h-4 absolute left-3 top-1/2 -translate-y-1/2 text-ds-soft" />
                                <input className={`${inputClass} pl-9`} value={q} onChange={e => setQ(e.target.value)} placeholder={t('library.searchPh')} />
                            </div>
                            <div className="flex flex-wrap gap-2">
                                {sorts.map(x => (
                                    <button key={x} type="button" onClick={() => setSort(x)} className={sort === x ? 'ds-btn ds-btn--primary ds-btn--sm' : 'ds-btn ds-btn--secondary ds-btn--sm'}>{t(`library.sort.${x}`)}</button>
                                ))}
                            </div>
                        </div>
                        {live && (sort === 'subs' || sort === 'followers') && (
                            <label className="flex flex-col sm:flex-row sm:items-center gap-2 text-sm 3xl:text-base text-ds-soft">
                                <span className="shrink-0">{t('library.roleMode.label')}</span>
                                <select className={`${inputClass} sm:w-auto`} value={live.exploreRoleMode} onChange={e => live.setExploreRoleMode(e.target.value as 'and_up' | 'only')}>
                                    <option value="and_up">{t(`library.roleMode.and_up.${sort}`)}</option>
                                    <option value="only">{t(`library.roleMode.only.${sort}`)}</option>
                                </select>
                            </label>
                        )}
                        <p className="text-sm 3xl:text-base text-ds-soft">
                            <span className="mr-1">{t('library.trendingWords')}</span>
                            {d.trendingWords.map((w, i) => (
                                <span key={w}><button type="button" className="font-semibold text-ds-text hover:text-ds-accent-text" onClick={() => setQ(w)}>{w}</button>{i < d.trendingWords.length - 1 ? ', ' : ''}</span>
                            ))}
                        </p>
                    </div>

                    <div className="flex flex-col lg:flex-row gap-6 items-start">
                        {showFilters && (
                            <aside className="w-full lg:w-64 3xl:w-72 shrink-0 rounded-lg border border-ds-border bg-ds-surface p-4 space-y-5">
                                <div className="flex items-center justify-between">
                                    <span className="flex items-center gap-2 font-bold text-ds-text text-sm 3xl:text-base"><Filter className="w-4 h-4" />{t('library.filters')}</span>
                                    <button type="button" className="text-xs underline text-ds-soft" onClick={() => setShowFilters(false)}>{t('library.hideFilters')}</button>
                                </div>
                                <FilterGroup title={t('library.fOrigin')}>
                                    {(['decatron', 'community'] as const).map(o => <Chip key={o} active={origins.has(o)} onClick={() => toggle(origins, o, setOrigins)}>{t(`origin.${o}`)}</Chip>)}
                                </FilterGroup>
                                <FilterGroup title={t('library.fType')}>
                                    {MEDIA_TYPES.map(x => <Chip key={x} active={types.has(x)} onClick={() => toggle(types, x, setTypes)}>{t(`type.${x}`)}</Chip>)}
                                </FilterGroup>
                                <FilterGroup title={t('library.fDuration')}>
                                    {(['short', 'medium', 'long'] as Dur[]).map(x => <Chip key={x} active={durs.has(x)} onClick={() => toggle(durs, x, setDurs)}>{t(`library.dur.${x}`)}</Chip>)}
                                </FilterGroup>
                                <FilterGroup title={t('library.fCategory')}>
                                    {CATEGORIES.map(c => <Chip key={c} active={cats.has(c)} onClick={() => toggle(cats, c, setCats)}>{t(`cat.${c}`)}</Chip>)}
                                </FilterGroup>
                                <FilterGroup title={t('library.fMood')}>
                                    {MOODS.map(m => <Chip key={m} active={moods.has(m)} onClick={() => toggle(moods, m, setMoods)}>{t(`mood.${m}`)}</Chip>)}
                                </FilterGroup>
                                <div className="pt-2 border-t border-ds-border">
                                    <Toggle checked={d.showAdult} onChange={d.setShowAdult} label={t('library.showAdult')} hint={t('library.showAdultHint')} />
                                </div>
                                {anyFilter && (
                                    <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm w-full" onClick={() => { setQ(''); setOrigins(new Set()); setTypes(new Set()); setDurs(new Set()); setCats(new Set()); setMoods(new Set()); }}>
                                        {t('library.clearFilters')}
                                    </button>
                                )}
                            </aside>
                        )}

                        <div className="flex-1 min-w-0 space-y-6 w-full">
                            {!showFilters && <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => setShowFilters(true)}><Filter className="w-4 h-4" />{t('library.showFilters')}</button>}

                            {!anyFilter && featured.length > 0 && (
                                <Card title={t('library.featured')} description={t('library.featuredDesc')} actions={
                                    <div className="flex gap-2">
                                        <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm ds-icon-btn" aria-label="←" onClick={() => setFeatIdx(i => (i - 1 + featured.length) % featured.length)}><ChevronLeft className="w-4 h-4" /></button>
                                        <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm ds-icon-btn" aria-label="→" onClick={() => setFeatIdx(i => (i + 1) % featured.length)}><ChevronRight className="w-4 h-4" /></button>
                                    </div>
                                }>
                                    <div className="grid grid-cols-1 sm:grid-cols-2 xl:grid-cols-3 gap-3">
                                        {[0, 1, 2].map(k => featured[(featIdx + k) % featured.length]).filter((v, i, a) => a.indexOf(v) === i).map(card)}
                                    </div>
                                </Card>
                            )}

                            <div className="flex items-center justify-between gap-3">
                                <h3 className="font-bold text-ds-text text-base 3xl:text-lg">{t(`library.sort.${sort}`)} <span className="text-sm font-normal text-ds-soft">· {t('library.results', { count: filtered.length })}</span></h3>
                                {live && (sort === 'subs' || sort === 'followers') && <p className="text-xs 3xl:text-sm text-ds-soft">{t('library.roleMode.note')}</p>}
                                <div className="flex gap-1">
                                    <button type="button" aria-label={t('library.grid')} onClick={() => setView('grid')} className={view === 'grid' ? 'ds-btn ds-btn--primary ds-btn--sm ds-icon-btn' : 'ds-btn ds-btn--secondary ds-btn--sm ds-icon-btn'}><LayoutGrid className="w-4 h-4" /></button>
                                    <button type="button" aria-label={t('library.list')} onClick={() => setView('list')} className={view === 'list' ? 'ds-btn ds-btn--primary ds-btn--sm ds-icon-btn' : 'ds-btn ds-btn--secondary ds-btn--sm ds-icon-btn'}><List className="w-4 h-4" /></button>
                                </div>
                            </div>
                            {filtered.length === 0 ? <Notice tone="info">{t('library.noResults')}</Notice> : grid(filtered)}
                        </div>
                    </div>
                </>
            )}

            {sub === 'mine' && (
                <div className="space-y-4">
                    <Notice tone="info">{t('mine.intro')}</Notice>
                    {mineMsg && <Notice tone="warn">{mineMsg}</Notice>}
                    {live && mine.length === 0 && <Notice tone="info">{t('live.noMine')}</Notice>}
                    <div className="space-y-2">
                        {mine.map(s => (
                            <div key={s.id} className="flex flex-wrap items-center gap-3 p-3 rounded-lg border border-ds-border bg-ds-surface">
                                <button type="button" onClick={() => preview.play(s.id, s.duration)} className="w-9 h-9 shrink-0 rounded-full bg-ds-accent text-ds-on-accent flex items-center justify-center" aria-label={t('card.play', { name: s.name })}>
                                    {preview.playing === s.id ? <Pause className="w-4 h-4" /> : <Play className="w-4 h-4 ml-0.5" />}
                                </button>
                                <div className="min-w-0 flex-1">
                                    <p className="font-bold text-sm 3xl:text-base text-ds-text truncate">{s.name}</p>
                                    <p className="text-xs 3xl:text-sm text-ds-soft">{t(`type.${s.type}`)} · {t(`cat.${s.category}`)} · {fmtDuration(s.duration)} · {s.visibility === 'public' ? t('mine.usesOthers', { count: s.plays }) : t('mine.onlyYou')}</p>
                                </div>
                                {s.takedown === 'hidden'
                                    ? <button type="button" onClick={onNavigateTakedowns}><Tag tone="warn">{t('mine.takedownHidden')}</Tag></button>
                                    : <Tag tone={s.visibility === 'public' ? 'ok' : undefined}>{t(`visibility.${s.visibility}`)}</Tag>}
                                <button type="button" disabled={!!s.takedown} className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => {
                                    if (!live) { d.updateSound(s.id, { visibility: s.visibility === 'public' ? 'private' : 'public' }); return; }
                                    if (s.visibility !== 'public') { setPublishing(s); return; }
                                    live.actions.unpublish(s.id).then(err => setMineMsg(err ? t(`live.err.${err}`, { defaultValue: t('live.err.unknown') }) : null));
                                }}>
                                    {s.visibility === 'public' ? t('mine.makePrivate') : t('mine.publish')}
                                </button>
                                <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => setAdding(s)}><Plus className="w-4 h-4" />{t('card.add')}</button>
                            </div>
                        ))}
                    </div>
                    <p className="text-xs 3xl:text-sm text-ds-soft">{t('mine.note')}</p>
                </div>
            )}

            {sub === 'favs' && (favs.length === 0 ? <Notice tone="info">{t('library.noFavs')}</Notice> : grid(favs))}

            {adding && <AddToProfilesDialog d={d} sound={adding} onClose={() => setAdding(null)} />}
            {creating && <CreateDialog d={d} onClose={() => setCreating(false)} onCreated={() => { setCreating(false); setSub('mine'); }} />}
            {publishing && live && <PublishDialog d={live} sound={publishing} onClose={() => setPublishing(null)} />}
            {flagging && <ReportDialog sound={flagging} takedownHref={`${i18n.language?.startsWith('en') ? '/sound-takedown' : '/retiro-sonidos'}?sound=${flagging.id}`} onClose={() => setFlagging(null)} />}
        </div>
    );
}

function FilterGroup({ title, children }: { title: string; children: React.ReactNode }) {
    return (
        <div>
            <p className="text-xs 3xl:text-sm font-bold uppercase text-ds-soft mb-2">{title}</p>
            <div className="flex flex-wrap gap-1.5">{children}</div>
        </div>
    );
}

function AddToProfilesDialog({ d, sound, onClose }: { d: Draft; sound: LibrarySound; onClose: () => void }) {
    const { t } = useTranslation('soundlibrary');
    const [sel, setSel] = useState<Set<number>>(new Set([d.activeProfile]));
    const [done, setDone] = useState(false);
    return (
        <Dialog title={t('add.title', { name: sound.name })} onClose={onClose} footer={done ? (
            <button type="button" className="ds-btn ds-btn--primary" onClick={onClose}>{t('common.close')}</button>
        ) : (
            <>
                <button type="button" className="ds-btn ds-btn--secondary" onClick={onClose}>{t('common.cancel')}</button>
                <button type="button" className="ds-btn ds-btn--primary" disabled={sel.size === 0} onClick={() => { d.addToProfiles(sound, [...sel]); setDone(true); }}>{t('add.confirm', { count: sel.size })}</button>
            </>
        )}>
            {done ? <Notice tone="ok">{t('add.done')}</Notice> : (
                <>
                    <p className="text-sm 3xl:text-base text-ds-soft">{t('add.desc')}</p>
                    <div className="space-y-2">
                        {d.profiles.map(p => (
                            <label key={p.id} className="flex items-center gap-3 p-3 rounded-lg border border-ds-border cursor-pointer">
                                <input type="checkbox" checked={sel.has(p.id)} onChange={() => setSel(prev => { const n = new Set(prev); if (n.has(p.id)) n.delete(p.id); else n.add(p.id); return n; })} />
                                <span className="flex-1 font-semibold text-ds-text">{p.name}</span>
                                <span className="text-xs 3xl:text-sm text-ds-soft">{t('add.buttons', { count: p.buttons.length })}</span>
                            </label>
                        ))}
                    </div>
                    {sound.origin !== 'mine' && <p className="text-xs 3xl:text-sm text-ds-soft">{t('add.noSpace')}</p>}
                </>
            )}
        </Dialog>
    );
}

/** Antes de la primera subida: el dueño de la cuenta acepta los términos de la biblioteca (una vez por versión). */
function TermsStep({ d, onClose }: { d: Draft; onClose: () => void }) {
    const { t, i18n } = useTranslation('soundlibrary');
    const [read, setRead] = useState(false);
    const href = i18n.language?.startsWith('en') ? '/sound-library-terms' : '/terminos-biblioteca';
    return (
        <Dialog title={t('terms.title')} onClose={onClose} footer={
            <>
                <button type="button" className="ds-btn ds-btn--secondary" onClick={onClose}>{t('common.cancel')}</button>
                <button type="button" className="ds-btn ds-btn--primary" disabled={!read} onClick={() => d.setTermsAccepted(true)}>{t('terms.accept')}</button>
            </>
        }>
            <p className="text-sm 3xl:text-base text-ds-soft">{t('terms.intro')}</p>
            <ul className="list-disc ml-5 space-y-1 text-sm 3xl:text-base text-ds-text">
                {[1, 2, 3, 4, 5, 6].map(i => <li key={i}>{t(`terms.point${i}`)}</li>)}
            </ul>
            <a href={href} target="_blank" rel="noreferrer" className="inline-block text-sm 3xl:text-base font-semibold text-ds-accent-text hover:underline">{t('terms.readAll')} ↗</a>
            <label className="flex items-start gap-2 text-sm 3xl:text-base text-ds-text cursor-pointer">
                <input type="checkbox" className="mt-1" checked={read} onChange={e => setRead(e.target.checked)} />
                <span>{t('terms.check', { version: TERMS_VERSION })}</span>
            </label>
            <p className="text-xs 3xl:text-sm text-ds-soft">{t('terms.ownerOnly')}</p>
        </Dialog>
    );
}

function CreateDialog({ d, onClose, onCreated }: { d: Draft; onClose: () => void; onCreated: () => void }) {
    const { t } = useTranslation('soundlibrary');
    const [source, setSource] = useState<'file' | 'clip'>('file');
    const [fileName, setFileName] = useState('');
    const [ftype, setFtype] = useState<MediaType>('sound');
    const [clip, setClip] = useState('');
    const [name, setName] = useState('');
    const [category, setCategory] = useState<Category>('memes');
    const [moods, setMoods] = useState<Set<Mood>>(new Set());
    const [tags, setTags] = useState('');
    const [adult, setAdult] = useState(false);
    const [publicToo, setPublicToo] = useState(false);
    const [rights, setRights] = useState(false);
    const [start, setStart] = useState(0);
    const [end, setEnd] = useState(6);
    const total = 9;
    const hasSource = source === 'file' ? fileName !== '' : clip.trim() !== '';
    const tooLong = end - start > 30;
    const can = hasSource && name.trim() !== '' && rights && !tooLong && end > start;

    const create = () => {
        d.addSound({
            id: Date.now(), name: name.trim(), type: source === 'clip' ? 'video' : ftype, origin: 'mine', author: 'tu_canal', category, moods: [...moods],
            tags: tags.split(',').map(x => x.trim()).filter(Boolean), duration: end - start, plays: 0, subPlays: 0, followerPlays: 0,
            trend: 0, adult, featured: false, visibility: publicToo ? 'public' : 'private',
        });
        onCreated();
    };

    if (!d.termsAccepted) return <TermsStep d={d} onClose={onClose} />;
    if (d.live) return <LiveCreateDialog d={d as LiveDraft} onClose={onClose} onCreated={onCreated} />;

    return (
        <Dialog wide title={t('create.title')} onClose={onClose} footer={
            <>
                <button type="button" className="ds-btn ds-btn--secondary" onClick={onClose}>{t('common.cancel')}</button>
                <button type="button" className="ds-btn ds-btn--primary" disabled={!can} onClick={create}>{t('create.save')}</button>
            </>
        }>
            <div className="flex gap-2">
                <button type="button" className={source === 'file' ? 'ds-btn ds-btn--primary ds-btn--sm' : 'ds-btn ds-btn--secondary ds-btn--sm'} onClick={() => setSource('file')}>{t('create.fromFile')}</button>
                <button type="button" className={source === 'clip' ? 'ds-btn ds-btn--primary ds-btn--sm' : 'ds-btn ds-btn--secondary ds-btn--sm'} onClick={() => setSource('clip')}>{t('create.fromClip')}</button>
            </div>
            {source === 'file' ? (
                <label className="block rounded-lg border-2 border-dashed border-ds-border p-6 text-center cursor-pointer hover:border-ds-accent">
                    <Upload className="w-6 h-6 mx-auto text-ds-soft" />
                    <p className="mt-2 font-semibold text-ds-text">{fileName || t('create.drop')}</p>
                    <p className="text-xs 3xl:text-sm text-ds-soft">{t('create.dropHint')}</p>
                    <input type="file" accept="audio/*,video/mp4,video/webm,image/png,image/jpeg,image/gif" className="hidden" onChange={e => {
                        const f = e.target.files?.[0];
                        if (!f) return;
                        const ext = f.name.split('.').pop()?.toLowerCase() ?? '';
                        setFtype(ext === 'gif' ? 'gif' : ['mp4', 'webm'].includes(ext) ? 'video' : ['png', 'jpg', 'jpeg'].includes(ext) ? 'image' : 'sound');
                        setFileName(f.name); if (!name) setName(f.name.replace(/\.[^.]+$/, ''));
                    }} />
                </label>
            ) : (
                <Field label={t('create.clipUrl')} hint={t('create.clipHint')}>
                    <input className={inputClass} value={clip} onChange={e => setClip(e.target.value)} placeholder="https://…/clip/…" />
                </Field>
            )}

            {hasSource && fileName && <p className="text-sm 3xl:text-base text-ds-soft">{t('create.detected', { type: t(`type.${ftype}`) })} {ftype === 'sound' && t('create.soundVisual')}</p>}
            {hasSource && ftype !== 'image' && (
                <div className="rounded-lg border border-ds-border bg-ds-bg p-4 space-y-3">
                    <p className="text-xs 3xl:text-sm font-bold uppercase text-ds-soft">{t('create.trim')}</p>
                    <div className="relative h-16">
                        <Waveform seed={7} bars={60} />
                        <div className="absolute inset-y-0 left-0 bg-ds-bg/80" style={{ width: `${(start / total) * 100}%` }} />
                        <div className="absolute inset-y-0 right-0 bg-ds-bg/80" style={{ width: `${((total - end) / total) * 100}%` }} />
                        <div className="absolute inset-y-0 border-x-2 border-ds-accent pointer-events-none" style={{ left: `${(start / total) * 100}%`, right: `${((total - end) / total) * 100}%` }} />
                    </div>
                    <div className="grid grid-cols-2 gap-4">
                        <Field label={t('create.start', { s: start.toFixed(1) })}><input type="range" min={0} max={total} step={0.1} value={start} onChange={e => setStart(Math.min(+e.target.value, end - 0.3))} className="w-full accent-[rgb(var(--dc-accent))]" /></Field>
                        <Field label={t('create.end', { s: end.toFixed(1) })}><input type="range" min={0} max={total} step={0.1} value={end} onChange={e => setEnd(Math.max(+e.target.value, start + 0.3))} className="w-full accent-[rgb(var(--dc-accent))]" /></Field>
                    </div>
                    <p className="text-xs 3xl:text-sm text-ds-soft">{t('create.auto', { s: (end - start).toFixed(1) })}</p>
                </div>
            )}

            <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
                <Field label={t('create.name')}><input className={inputClass} value={name} maxLength={40} onChange={e => setName(e.target.value)} /></Field>
                <Field label={t('create.category')}>
                    <select className={inputClass} value={category} onChange={e => setCategory(e.target.value as Category)}>
                        {CATEGORIES.map(c => <option key={c} value={c}>{t(`cat.${c}`)}</option>)}
                    </select>
                </Field>
            </div>
            <Field label={t('create.moods')}>
                <div className="flex flex-wrap gap-1.5">{MOODS.map(m => <Chip key={m} active={moods.has(m)} onClick={() => setMoods(prev => { const n = new Set(prev); if (n.has(m)) n.delete(m); else n.add(m); return n; })}>{t(`mood.${m}`)}</Chip>)}</div>
            </Field>
            <Field label={t('create.tags')} hint={t('create.tagsHint')}><input className={inputClass} value={tags} onChange={e => setTags(e.target.value)} placeholder={t('create.tagsPh')} /></Field>
            <div className="space-y-3 pt-2 border-t border-ds-border">
                <Toggle checked={adult} onChange={setAdult} label={t('create.adult')} hint={t('create.adultHint')} />
                <Toggle checked={publicToo} onChange={setPublicToo} label={t('create.public')} hint={t('create.publicHint')} />
                <label className="flex items-start gap-3 cursor-pointer">
                    <input type="checkbox" className="mt-1" checked={rights} onChange={e => setRights(e.target.checked)} />
                    <span className="text-sm 3xl:text-base text-ds-text">{t('create.rights')}</span>
                </label>
            </div>
            <p className="text-xs 3xl:text-sm text-ds-soft">{t('create.limits')}</p>
        </Dialog>
    );
}
