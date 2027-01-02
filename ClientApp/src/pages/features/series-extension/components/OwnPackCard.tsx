import { useEffect, useRef, useState, type DragEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Download, Upload } from 'lucide-react';
import api from '../../../../services/api';
import { Card } from '../../../../components/overlay-editor/ui';
import { errorCode, type SeriesEdit } from '../hooks';
import { PackError, addMods, buildPack, readPack, removeFile, type Lookup, type PackDraft, type Step } from '../pack/pack';
import type { OwnPack } from '../types';
import PackProblems from './PackProblems';
import PackReview, { mb } from './PackReview';
import { ConfirmButton, Notice, muted, useDates } from './ui';

const PART = 8 * 1024 * 1024;
const code = (e: unknown) => (e instanceof PackError ? e.code : errorCode(e));
type Work = Step | { step: 'upload' | 'save'; done?: number; total?: number };

/** Modpack propio: se lee en el navegador, se revisa y solo entonces se sube, ya liviano. */
export default function OwnPackCard({ edit, maxMb }: { edit: SeriesEdit; maxMb: number }) {
    const { t, i18n } = useTranslation('series');
    const dates = useDates();
    const s = edit.draft!, picker = useRef<HTMLInputElement>(null), stop = useRef<AbortController | null>(null);
    const [pack, setPack] = useState<PackDraft | null>(null);
    const [work, setWork] = useState<Work | null>(null);
    const [error, setError] = useState<string | null>(null);
    const [over, setOver] = useState(false);
    const [opened, setOpened] = useState(0);
    useEffect(() => () => stop.current?.abort(), []);

    const lookup: Lookup = async hashes => (await api.post(`/series/${s.id}/pack/lookup`, { hashes })).data.files;
    /** Una tarea a la vez; cancelar no es un error. */
    const task = async (job: (signal: AbortSignal) => Promise<void>) => {
        const mine = new AbortController();
        stop.current?.abort(); stop.current = mine;
        setError(null);
        try { await job(mine.signal); } catch (e) { if (!mine.signal.aborted) setError(code(e)); } finally { if (stop.current === mine) setWork(null); }
    };
    const step = (signal: AbortSignal) => (w: Step) => { if (!signal.aborted) setWork(w); };

    const read = (file: File) => task(async signal => {
        setPack(null);
        const d = await readPack(file, file.name, lookup, step(signal), signal);
        if (!signal.aborted) { setPack(d); setOpened(n => n + 1); }
    });
    const add = (files: File[]) => task(async signal => { const d = await addMods(pack!, files, lookup, step(signal)); if (!signal.aborted) setPack(d); });
    const remove = (sha1: string) => task(async signal => { const d = await removeFile(pack!, sha1); if (!signal.aborted) setPack(d); });

    const take = (data: { packs: OwnPack[] } & Pick<typeof s, 'ownPackId' | 'packProjectId' | 'packVersionId' | 'packTitle' | 'packVersionName' | 'mcVersion' | 'loader'>) => {
        const { packs, ownPackId, packProjectId, packVersionId, packTitle, packVersionName, mcVersion, loader } = data;
        edit.setPacks(packs);
        // Guardar el borrador no cambia el juego de la serie: lo que se esté editando sigue ahí
        if (ownPackId !== s.ownPackId) edit.setSavedPart({ ownPackId, packProjectId, packVersionId, packTitle, packVersionName, mcVersion, loader });
    };
    const save = (name: string, note: string, rights: string[]) => task(async signal => {
        const file = await buildPack(pack!), upload = crypto.randomUUID();
        if (file.size > maxMb * 1048576) throw new PackError('pack_too_big');
        for (let at = 0; at < file.size; at += PART) {
            setWork({ step: 'upload', done: at, total: file.size });
            await api.post(`/series/${s.id}/pack/upload`, file.slice(at, at + PART), { params: { upload, offset: at }, headers: { 'Content-Type': 'application/octet-stream' }, signal });
        }
        setWork({ step: 'save' });
        take((await api.post(`/series/${s.id}/pack`, { upload, name, note, rights, problems: pack!.problems })).data);
        setPack(null);
    });
    const act = (call: () => Promise<{ data: Parameters<typeof take>[0] }>) => task(async () => { take((await call()).data); });
    const download = (p: OwnPack) => task(async signal => {
        const { data } = await api.get(`/series/${s.id}/pack/${p.id}/file`, { responseType: 'blob', signal });
        const a = document.createElement('a');
        a.href = URL.createObjectURL(data); a.download = `${p.name} v${p.number}.mrpack`; a.click();
        window.setTimeout(() => URL.revokeObjectURL(a.href), 10000);
    });

    if (!s.canSeeAddress) return <Card title={t('pack.title')}><Notice tone="info"><p className="font-bold">{t(s.ownPackId ? 'pack.inUse' : 'pack.none')}</p><p>{t('pack.ownerOnly')}</p></Notice></Card>;

    const draft = edit.packs.find(p => !p.publishedAt), published = edit.packs.filter(p => p.publishedAt).sort((a, b) => Number(b.id === s.ownPackId) - Number(a.id === s.ownPackId) || b.number - a.number);
    const paper = ['paper', 'purpur', 'spigot'].includes(edit.gate?.loader ?? '');
    const percent = work?.total ? Math.round(((work.done ?? 0) / work.total) * 100) : null;
    const drop = (e: DragEvent) => { e.preventDefault(); setOver(false); const f = e.dataTransfer.files[0]; if (f && !work) read(f); };
    const info = (p: OwnPack) => <p className={muted}>Minecraft {p.mcVersion} · {t(`loaders.${p.loader}`)} {p.loaderVersion} · {t('pack.fileCount', { count: p.mods })} · {mb(p.size, i18n.language)}</p>;

    return (
        <Card title={t('pack.title')} description={t('pack.desc')}>
            <div className="space-y-5">
                {paper && (pack || edit.packs.length > 0) && <Notice tone="warn"><p>{t('pack.paper')}</p></Notice>}
                {work && (
                    <div className="border border-ds-border rounded-lg p-4" role="status">
                        <div className="flex flex-wrap items-center justify-between gap-3">
                            <p className="text-sm 3xl:text-base text-ds-text">{t(`pack.step.${work.step}`)}{percent != null && ` ${percent} %`}</p>
                            {work.step !== 'save' && <button type="button" className="ds-btn ds-btn--ghost ds-btn--sm" onClick={() => { stop.current?.abort(); setWork(null); }}>{t('pack.cancel')}</button>}
                        </div>
                        <div className="h-2 mt-3 rounded bg-ds-border overflow-hidden"><div className={`h-full bg-ds-accent transition-all ${percent == null ? 'animate-pulse' : ''}`} style={{ width: `${percent ?? 100}%` }} /></div>
                    </div>
                )}
                {error && <Notice tone="danger"><p>{t(`errors.${error}`, { max: maxMb, defaultValue: t('errors.failed') })}</p></Notice>}

                {pack ? <PackReview key={opened} pack={pack} maxMb={maxMb} busy={!!work} onAdd={add} onRemove={remove} onSave={save} onCancel={() => { stop.current?.abort(); setWork(null); setPack(null); setError(null); }} /> : (
                    <>
                        {draft && (
                            <div className="border border-ds-border rounded-lg p-4 space-y-3">
                                <div><p className="font-bold text-ds-text text-sm 3xl:text-base break-words">{t('pack.draft')}: {draft.name} v{draft.number}</p>{info(draft)}{draft.note && <p className={`mt-1 whitespace-pre-wrap break-words ${muted}`}>{draft.note}</p>}</div>
                                <p className={`text-sm 3xl:text-base ${draft.testedAt ? 'text-ds-ok' : draft.blocking ? 'text-ds-danger' : 'text-ds-warn'}`}>{draft.testedAt ? t('pack.tested', { when: dates(draft.testedAt) }) : t(draft.blocking ? 'pack.mustTest' : 'pack.notTested')}</p>
                                {!draft.testedAt && <p className={muted}>{t('pack.howToTest')}</p>}
                                <PackProblems problems={draft.problems} saved />
                                <div className="flex flex-wrap gap-2">
                                    <ConfirmButton className="ds-btn ds-btn--primary ds-btn--sm" disabled={!!work || (draft.blocking > 0 && !draft.testedAt)} label={t('pack.publish')} confirm={t(s.ownPackId || s.packVersionId ? 'pack.publishYes' : 'pack.publishFirst')} onConfirm={() => act(() => api.post(`/series/${s.id}/pack/${draft.id}/publish`))} />
                                    <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={!!work} onClick={() => download(draft)}><Download className="w-4 h-4" />{t('pack.download')}</button>
                                    <ConfirmButton className="ds-btn ds-btn--ghost ds-btn--sm" disabled={!!work} label={t('pack.discard')} confirm={t('pack.discardYes')} onConfirm={() => act(() => api.delete(`/series/${s.id}/pack/${draft.id}`))} />
                                </div>
                            </div>
                        )}
                        {published.length > 0 && (
                            <div>
                                <h4 className="font-bold text-ds-text text-sm 3xl:text-base">{t('pack.versions')}</h4>
                                <p className={`mt-1 ${muted}`}>{t('pack.versionsBody')}</p>
                                <ul className="mt-3 divide-y divide-ds-border border border-ds-border rounded-lg">
                                    {published.map(p => (
                                        <li key={p.id} className="p-3 space-y-2">
                                            <p className="font-bold text-ds-text text-sm 3xl:text-base break-words">{p.name} v{p.number}{p.id === s.ownPackId && <span className="ml-2 inline-flex px-2 py-0.5 rounded text-xs 3xl:text-sm border border-ds-ok/40 text-ds-ok">{t('pack.now')}</span>}</p>
                                            {info(p)}
                                            <p className={muted}>{t('pack.publishedAt', { when: dates(p.publishedAt) })}</p>
                                            {p.note && <p className={`whitespace-pre-wrap break-words ${muted}`}>{p.note}</p>}
                                            <div className="flex flex-wrap gap-2">
                                                {p.id === s.ownPackId ? <ConfirmButton className="ds-btn ds-btn--ghost ds-btn--sm" disabled={!!work} label={t('pack.stop')} confirm={t('pack.stopYes')} onConfirm={() => act(() => api.post(`/series/${s.id}/pack/stop`))} />
                                                    : <ConfirmButton disabled={!!work} label={t('pack.goBack')} confirm={t('pack.publishYes')} onConfirm={() => act(() => api.post(`/series/${s.id}/pack/${p.id}/publish`))} />}
                                                <button type="button" className="ds-btn ds-btn--ghost ds-btn--sm" disabled={!!work} onClick={() => download(p)}><Download className="w-4 h-4" />{t('pack.download')}</button>
                                                {p.id !== s.ownPackId && <ConfirmButton className="ds-btn ds-btn--ghost ds-btn--sm" disabled={!!work} label={t('pack.delete')} confirm={t('pack.deleteYes')} onConfirm={() => act(() => api.delete(`/series/${s.id}/pack/${p.id}`))} />}
                                            </div>
                                        </li>
                                    ))}
                                </ul>
                            </div>
                        )}
                        {!work && (
                            <div onDragOver={e => { e.preventDefault(); setOver(true); }} onDragLeave={() => setOver(false)} onDrop={drop}
                                className={`border border-dashed rounded-lg p-6 text-center ${over ? 'border-ds-accent bg-ds-accent/10' : 'border-ds-border'}`}>
                                <p className="font-bold text-ds-text text-sm 3xl:text-base">{t(edit.packs.length ? 'pack.dropNew' : 'pack.drop')}</p>
                                <p className={`mt-1 ${muted}`}>{t('pack.dropHint')}</p>
                                <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm mt-4" onClick={() => picker.current?.click()}><Upload className="w-4 h-4" />{t('pack.choose')}</button>
                                <input ref={picker} type="file" accept=".mrpack,.zip" hidden onChange={e => { const f = e.target.files?.[0]; e.target.value = ''; if (f) read(f); }} />
                                {draft && <p className="mt-3 text-xs 3xl:text-sm text-ds-soft">{t('pack.replaceDraft')}</p>}
                            </div>
                        )}
                        <p className="text-xs 3xl:text-sm text-ds-soft">{t('pack.launcherVersion')}</p>
                    </>
                )}
            </div>
        </Card>
    );
}
