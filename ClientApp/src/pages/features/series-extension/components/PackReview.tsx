import { useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Plus, Trash2 } from 'lucide-react';
import { Field, Toggle, inputClass } from '../../../../components/overlay-editor/ui';
import { heaviest, isMod, weight, type PackDraft, type PackFile } from '../pack/pack';
import PackProblems from './PackProblems';
import { Notice, area, muted } from './ui';

export const mb = (bytes: number, lang: string) => (bytes < 104858 ? `${Math.max(1, Math.round(bytes / 1024))} KB` : `${(bytes / 1048576).toLocaleString(lang, { maximumFractionDigits: bytes < 10485760 ? 1 : 0 })} MB`);

/** Lo leído del archivo, antes de subir nada: qué se reconoció, qué no, y qué choca. */
export default function PackReview({ pack, maxMb, busy, onAdd, onRemove, onSave, onCancel }: {
    pack: PackDraft; maxMb: number; busy: boolean; onAdd: (files: File[]) => void; onRemove: (sha1: string) => void;
    onSave: (name: string, note: string, rights: string[]) => void; onCancel: () => void;
}) {
    const { t, i18n } = useTranslation('series');
    const picker = useRef<HTMLInputElement>(null);
    const [name, setName] = useState(pack.name);
    const [note, setNote] = useState('');
    const [rights, setRights] = useState<Set<string>>(new Set());
    const own = pack.files.filter(f => f.origin === 'own'), missing = pack.files.filter(f => f.origin === 'missing'), mods = pack.files.filter(f => isMod(f.path)).length;
    const size = weight(pack), heavy = size > maxMb * 1048576, pending = own.filter(f => !rights.has(f.sha1)).length;
    const allow = (sha1: string, yes: boolean) => setRights(r => { const n = new Set(r); if (yes) n.add(sha1); else n.delete(sha1); return n; });
    const remove = (f: PackFile) => (
        <button type="button" className="ds-btn ds-btn--ghost ds-btn--sm shrink-0" disabled={busy} onClick={() => onRemove(f.sha1)} aria-label={`${t('pack.remove')}: ${f.title}`}><Trash2 className="w-4 h-4" />{t('pack.remove')}</button>
    );
    const row = 'flex flex-wrap items-center justify-between gap-x-4 gap-y-2 p-3';
    const box = 'mt-3 divide-y divide-ds-border border border-ds-border rounded-lg';
    const file = (f: PackFile) => <p className="text-xs 3xl:text-sm text-ds-soft break-all">{f.path.split('/').pop()} · {mb(f.size, i18n.language)}</p>;
    // Por qué todavía no se puede guardar; se dice al lado del botón
    const wait = missing.length ? 'pack.waitMissing' : pending ? 'pack.waitRights' : heavy ? 'pack.waitHeavy' : null;

    return (
        <div className="space-y-5">
            <div>
                <p className="font-bold text-ds-text text-base 3xl:text-lg break-words">{pack.name}</p>
                <p className={muted}>Minecraft {pack.mc} · {t(`loaders.${pack.loader}`)} {pack.loaderVersion} · {t('pack.count', { count: mods })}</p>
                <p className={`mt-1 ${heavy ? 'text-sm 3xl:text-base text-ds-danger' : muted}`}>{t('pack.weight', { size: mb(size, i18n.language), max: maxMb })}</p>
                <p className={`mt-1 ${muted}`}>{t('pack.fromModrinth', { count: pack.files.length - own.length - missing.length })}</p>
            </div>

            <PackProblems problems={pack.problems} />
            {pack.problems.length === 0 && <Notice tone="ok"><p>{t('pack.noProblems')}</p></Notice>}
            {pack.unread > 0 && <Notice tone="info"><p>{t('pack.unread', { count: pack.unread })}</p></Notice>}
            {heavy && <Notice tone="danger"><p>{t('pack.heavyHelp')}</p><p className="mt-2 font-bold">{t('pack.heaviest')}</p><ul className="list-disc pl-5 mt-1 break-all">{heaviest(pack).map(x => <li key={x.path}>{x.path} · {mb(x.size, i18n.language)}</li>)}</ul></Notice>}

            {missing.length > 0 && (
                <div>
                    <h4 className="font-bold text-ds-text text-sm 3xl:text-base">{t('pack.missingTitle', { count: missing.length })}</h4>
                    <p className={`mt-1 ${muted}`}>{t('pack.missingBody')}</p>
                    <ul className={box}>{missing.map(f => <li key={f.sha1} className={row}><div className="min-w-0 flex-1"><p className="font-bold text-ds-text text-sm 3xl:text-base break-words">{f.title}</p></div>{remove(f)}</li>)}</ul>
                </div>
            )}

            {own.length > 0 && (
                <div>
                    <h4 className="font-bold text-ds-text text-sm 3xl:text-base">{t('pack.ownTitle', { count: own.length })}</h4>
                    <p className={`mt-1 ${muted}`}>{t('pack.ownBody')}</p>
                    <ul className={box}>
                        {own.map(f => (
                            <li key={f.sha1} className={row}>
                                <div className="min-w-0 flex-1 basis-48"><p className="font-bold text-ds-text text-sm 3xl:text-base break-words">{pack.checks.get(f.sha1)?.title ?? f.title}</p>{file(f)}</div>
                                <div className="basis-56 grow sm:grow-0"><Toggle checked={rights.has(f.sha1)} disabled={busy} onChange={v => allow(f.sha1, v)} label={t('pack.rights')} /></div>
                                {remove(f)}
                            </li>
                        ))}
                    </ul>
                </div>
            )}

            <div>
                <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={busy} onClick={() => picker.current?.click()}><Plus className="w-4 h-4" />{t('pack.addMods')}</button>
                <input ref={picker} type="file" accept=".jar" multiple hidden onChange={e => { const files = [...(e.target.files ?? [])]; e.target.value = ''; if (files.length) onAdd(files); }} />
            </div>
            <details className="border border-ds-border rounded-lg p-3">
                <summary className="cursor-pointer font-bold text-sm 3xl:text-base text-ds-text">{t('pack.all', { count: pack.files.length })}</summary>
                <ul className={`${box} max-h-96 overflow-y-auto`}>{pack.files.map(f => <li key={f.sha1 + f.path} className={row}><div className="min-w-0 flex-1"><p className="text-ds-text text-sm 3xl:text-base break-words">{f.title}</p>{file(f)}</div>{remove(f)}</li>)}</ul>
            </details>
            {pack.skipped.length > 0 && (
                <details className="border border-ds-border rounded-lg p-3">
                    <summary className="cursor-pointer font-bold text-sm 3xl:text-base text-ds-text">{t('pack.skipped', { count: pack.skipped.length })}</summary>
                    <p className={`mt-2 ${muted}`}>{t('pack.skippedBody')}</p>
                    <ul className={`list-disc pl-5 mt-2 max-h-60 overflow-y-auto break-all ${muted}`}>{pack.skipped.map(x => <li key={x}>{x}</li>)}</ul>
                </details>
            )}

            <Field label={t('pack.name')}><input className={inputClass} value={name} maxLength={80} onChange={e => setName(e.target.value)} /></Field>
            <Field label={t('pack.note')} hint={t('pack.noteHint')}><textarea className={area} rows={3} value={note} maxLength={500} onChange={e => setNote(e.target.value)} /></Field>
            <div className="flex flex-wrap items-center gap-3">
                <button type="button" className="ds-btn ds-btn--primary" disabled={busy || !!wait} onClick={() => onSave(name, note, own.map(f => f.sha1))}>{t('pack.saveDraft')}</button>
                <button type="button" className="ds-btn ds-btn--ghost" disabled={busy} onClick={onCancel}>{t('pack.cancel')}</button>
                <span className={wait ? 'text-sm 3xl:text-base text-ds-warn' : muted}>{t(wait ?? 'pack.saveHint')}</span>
            </div>
        </div>
    );
}
