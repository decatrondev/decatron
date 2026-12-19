import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Upload } from 'lucide-react';
import { Field, Toggle, inputClass } from '../../../components/overlay-editor/ui';
import { CATEGORIES, MOODS, type Category, type LibrarySound, type MediaType, type Mood } from './data';
import type { ClipItem, LiveDraft, NewSoundMeta } from './live';
import { Chip, Dialog, Notice } from './shared';

// Panel real (F3.3): «Crear» de verdad. Subir un archivo (galería de siempre + registro en la biblioteca, nace privado) o importar
// un tramo de un clip del propio canal de Twitch (hasta 60 s; para publicar, hasta 30 s). Publicar pide la casilla de derechos.

const PUBLIC_MAX_S = 30;
const CLIP_MAX_S = 60;

const typeOf = (name: string): MediaType => {
    const ext = name.split('.').pop()?.toLowerCase() ?? '';
    if (ext === 'gif') return 'gif';
    if (['mp4', 'webm', 'mov', 'mkv'].includes(ext)) return 'video';
    if (['png', 'jpg', 'jpeg', 'webp', 'svg'].includes(ext)) return 'image';
    return 'sound';
};

export function LiveCreateDialog({ d, onClose, onCreated }: { d: LiveDraft; onClose: () => void; onCreated: () => void }) {
    const { t } = useTranslation('soundlibrary');
    const [source, setSource] = useState<'file' | 'clip'>('file');
    const [file, setFile] = useState<File | null>(null);
    const [clips, setClips] = useState<ClipItem[]>([]);
    const [cursor, setCursor] = useState<string | null>(null);
    const [clipsError, setClipsError] = useState<string | null>(null);
    const [clipsLoading, setClipsLoading] = useState(false);
    const [clip, setClip] = useState<ClipItem | null>(null);
    const [mode, setMode] = useState<'sound' | 'video'>('sound');
    const [start, setStart] = useState(0);
    const [end, setEnd] = useState(6);
    const [name, setName] = useState('');
    const [category, setCategory] = useState<Category>('memes');
    const [moods, setMoods] = useState<Set<Mood>>(new Set());
    const [tags, setTags] = useState('');
    const [adult, setAdult] = useState(false);
    const [publicToo, setPublicToo] = useState(false);
    const [rights, setRights] = useState(false);
    const [busy, setBusy] = useState(false);
    const [error, setError] = useState<string | null>(null);

    const loadClips = async (after?: string | null) => {
        setClipsLoading(true);
        const r = await d.actions.clips(after);
        setClipsLoading(false);
        if (r.error) { setClipsError(r.error); return; }
        setClips(prev => (after ? [...prev, ...r.clips] : r.clips));
        setCursor(r.cursor);
    };
    useEffect(() => { if (source === 'clip' && clips.length === 0 && !clipsError) loadClips(); }, [source]); // eslint-disable-line react-hooks/exhaustive-deps

    const total = clip ? clip.durationMs / 1000 : 0;
    const length = end - start;
    const tooLongToPublish = source === 'clip' && length > PUBLIC_MAX_S;
    const hasSource = source === 'file' ? !!file : !!clip;
    const can = hasSource && name.trim() !== '' && !busy && (!publicToo || (rights && !tooLongToPublish))
        && (source === 'file' || (length >= 0.5 && length <= CLIP_MAX_S));

    const pickClip = (c: ClipItem) => {
        setClip(c);
        const s = c.durationMs / 1000;
        setStart(0);
        setEnd(Math.min(s, 6));
        if (!name) setName(c.title.slice(0, 60));
    };

    const create = async () => {
        setBusy(true); setError(null);
        const meta: NewSoundMeta = { name: name.trim(), category, moods: [...moods], tags: tags.split(',').map(x => x.trim()).filter(Boolean), adult };
        const err = source === 'file'
            ? await d.actions.upload(file!, typeOf(file!.name), meta, publicToo, rights)
            : await d.actions.importClip(clip!.id, mode, Math.round(start * 1000), Math.round(end * 1000), meta, publicToo, rights);
        setBusy(false);
        if (err) { setError(err); return; }
        onCreated();
    };

    return (
        <Dialog wide title={t('create.title')} onClose={busy ? () => { /* esperando */ } : onClose} footer={
            <>
                <button type="button" className="ds-btn ds-btn--secondary" disabled={busy} onClick={onClose}>{t('common.cancel')}</button>
                <button type="button" className="ds-btn ds-btn--primary" disabled={!can} onClick={create}>{busy ? t('live.working') : t('create.save')}</button>
            </>
        }>
            <div className="flex gap-2">
                <button type="button" className={source === 'file' ? 'ds-btn ds-btn--primary ds-btn--sm' : 'ds-btn ds-btn--secondary ds-btn--sm'} onClick={() => setSource('file')}>{t('create.fromFile')}</button>
                <button type="button" className={source === 'clip' ? 'ds-btn ds-btn--primary ds-btn--sm' : 'ds-btn ds-btn--secondary ds-btn--sm'} onClick={() => setSource('clip')}>{t('create.fromClip')}</button>
            </div>

            {source === 'file' ? (
                <>
                    <label className="block rounded-lg border-2 border-dashed border-ds-border p-6 text-center cursor-pointer hover:border-ds-accent">
                        <Upload className="w-6 h-6 mx-auto text-ds-soft" />
                        <p className="mt-2 font-semibold text-ds-text">{file?.name || t('create.drop')}</p>
                        <p className="text-xs 3xl:text-sm text-ds-soft">{t('create.dropHint')}</p>
                        <input type="file" accept="audio/*,video/mp4,video/webm,image/png,image/jpeg,image/webp,image/gif" className="hidden" onChange={e => {
                            const f = e.target.files?.[0];
                            if (!f) return;
                            setFile(f);
                            if (!name) setName(f.name.replace(/\.[^.]+$/, '').slice(0, 60));
                        }} />
                    </label>
                    {file && <p className="text-sm 3xl:text-base text-ds-soft">{t('create.detected', { type: t(`type.${typeOf(file.name)}`) })} {typeOf(file.name) === 'sound' && t('live.autoProcess')}</p>}
                </>
            ) : (
                <div className="space-y-3">
                    <p className="text-sm 3xl:text-base text-ds-soft">{t('live.clipsIntro', { max: CLIP_MAX_S, pub: PUBLIC_MAX_S })}</p>
                    {clipsError && <Notice tone="warn">{t(`live.err.${clipsError}`, { defaultValue: t('live.err.unknown') })}</Notice>}
                    <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-3 gap-2 max-h-72 overflow-y-auto">
                        {clips.map(c => (
                            <button key={c.id} type="button" onClick={() => pickClip(c)}
                                className={`text-left rounded-lg border p-2 ${clip?.id === c.id ? 'border-ds-accent bg-ds-accent/10' : 'border-ds-border bg-ds-bg hover:border-ds-faint'}`}>
                                {c.thumbnailUrl && <img src={c.thumbnailUrl} alt="" className="w-full aspect-video object-cover rounded" loading="lazy" />}
                                <p className="mt-1 text-sm font-semibold text-ds-text truncate">{c.title}</p>
                                <p className="text-xs text-ds-soft">{Math.round(c.durationMs / 1000)} s · {t('live.views', { count: c.viewCount })}{c.importedSoundIds.length > 0 ? ` · ${t('live.imported')}` : ''}</p>
                            </button>
                        ))}
                    </div>
                    {clipsLoading && <p className="text-sm text-ds-soft">{t('live.loading')}</p>}
                    {!clipsLoading && clips.length === 0 && !clipsError && <Notice tone="info">{t('live.noClips')}</Notice>}
                    {cursor && !clipsLoading && <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => loadClips(cursor)}>{t('live.moreClips')}</button>}

                    {clip && (
                        <div className="rounded-lg border border-ds-border bg-ds-bg p-4 space-y-3">
                            <div className="flex gap-2">
                                {(['sound', 'video'] as const).map(m => (
                                    <button key={m} type="button" onClick={() => setMode(m)} className={mode === m ? 'ds-btn ds-btn--primary ds-btn--sm' : 'ds-btn ds-btn--secondary ds-btn--sm'}>{t(`live.mode.${m}`)}</button>
                                ))}
                            </div>
                            <p className="text-xs 3xl:text-sm font-bold uppercase text-ds-soft">{t('create.trim')}</p>
                            <div className="grid grid-cols-2 gap-4">
                                <Field label={t('create.start', { s: start.toFixed(1) })}><input type="range" min={0} max={total} step={0.1} value={start} onChange={e => setStart(Math.min(+e.target.value, end - 0.5))} className="w-full accent-[rgb(var(--dc-accent))]" /></Field>
                                <Field label={t('create.end', { s: end.toFixed(1) })}><input type="range" min={0} max={total} step={0.1} value={end} onChange={e => setEnd(Math.max(+e.target.value, start + 0.5))} className="w-full accent-[rgb(var(--dc-accent))]" /></Field>
                            </div>
                            <p className="text-xs 3xl:text-sm text-ds-soft">{t('live.length', { s: length.toFixed(1) })} {mode === 'sound' ? t('live.autoProcess') : t('live.videoNote')}</p>
                            {tooLongToPublish && <Notice tone="warn">{t('live.tooLongToPublish', { pub: PUBLIC_MAX_S })}</Notice>}
                        </div>
                    )}
                </div>
            )}

            <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
                <Field label={t('create.name')}><input className={inputClass} value={name} maxLength={60} onChange={e => setName(e.target.value)} /></Field>
                <Field label={t('create.category')}>
                    <select className={inputClass} value={category} onChange={e => setCategory(e.target.value as Category)}>
                        {CATEGORIES.map(c => <option key={c} value={c}>{t(`cat.${c}`)}</option>)}
                    </select>
                </Field>
            </div>
            <Field label={t('create.moods')}>
                <div className="flex flex-wrap gap-1.5">{MOODS.map(m => <Chip key={m} active={moods.has(m)} onClick={() => setMoods(prev => { const n = new Set(prev); if (n.has(m)) n.delete(m); else if (n.size < 3) n.add(m); return n; })}>{t(`mood.${m}`)}</Chip>)}</div>
            </Field>
            <Field label={t('create.tags')} hint={t('create.tagsHint')}><input className={inputClass} value={tags} onChange={e => setTags(e.target.value)} placeholder={t('create.tagsPh')} /></Field>
            <div className="space-y-3 pt-2 border-t border-ds-border">
                <Toggle checked={adult} onChange={setAdult} label={t('create.adult')} hint={t('create.adultHint')} />
                <Toggle checked={publicToo} onChange={setPublicToo} label={t('create.public')} hint={t('create.publicHint')} />
                {publicToo && (
                    <label className="flex items-start gap-3 cursor-pointer">
                        <input type="checkbox" className="mt-1" checked={rights} onChange={e => setRights(e.target.checked)} />
                        <span className="text-sm 3xl:text-base text-ds-text">{t('create.rights')}</span>
                    </label>
                )}
            </div>
            {busy && <Notice tone="info">{source === 'clip' ? t('live.importing') : t('live.uploading')}</Notice>}
            {error && <Notice tone="warn">{t(`live.err.${error}`, { defaultValue: t('live.err.unknown') })}</Notice>}
            <p className="text-xs 3xl:text-sm text-ds-soft">{t('create.limits')}</p>
        </Dialog>
    );
}

/** Publicar un sonido propio: pide la casilla «tengo derecho a usarlo». */
export function PublishDialog({ d, sound, onClose }: { d: LiveDraft; sound: LibrarySound; onClose: () => void }) {
    const { t } = useTranslation('soundlibrary');
    const [rights, setRights] = useState(false);
    const [busy, setBusy] = useState(false);
    const [error, setError] = useState<string | null>(null);
    const go = async () => {
        setBusy(true);
        const err = await d.actions.publish(sound.id, rights);
        setBusy(false);
        if (err) setError(err); else onClose();
    };
    return (
        <Dialog title={t('live.publishTitle', { name: sound.name })} onClose={onClose} footer={
            <>
                <button type="button" className="ds-btn ds-btn--secondary" onClick={onClose}>{t('common.cancel')}</button>
                <button type="button" className="ds-btn ds-btn--primary" disabled={!rights || busy} onClick={go}>{t('mine.publish')}</button>
            </>
        }>
            <p className="text-sm 3xl:text-base text-ds-soft">{t('live.publishDesc', { pub: PUBLIC_MAX_S })}</p>
            <label className="flex items-start gap-3 cursor-pointer">
                <input type="checkbox" className="mt-1" checked={rights} onChange={e => setRights(e.target.checked)} />
                <span className="text-sm 3xl:text-base text-ds-text">{t('create.rights')}</span>
            </label>
            {error && <Notice tone="warn">{t(`live.err.${error}`, { defaultValue: t('live.err.unknown') })}</Notice>}
        </Dialog>
    );
}
