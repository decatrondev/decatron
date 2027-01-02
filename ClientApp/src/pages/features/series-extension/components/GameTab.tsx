import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Eye, EyeOff, Package, Search } from 'lucide-react';
import api from '../../../../services/api';
import { Card, Field, Select, inputClass } from '../../../../components/overlay-editor/ui';
import { errorCode, type SeriesEdit } from '../hooks';
import type { Loader, PackHit, PackVersion } from '../types';
import GateCard from './GateCard';
import MessagesCard from './MessagesCard';
import OwnPackCard from './OwnPackCard';
import { Grid2, Notice, muted } from './ui';

const LOADERS: Loader[] = ['vanilla', 'fabric', 'quilt', 'forge', 'neoforge'];

export default function GameTab({ edit, maxPackMb }: { edit: SeriesEdit; maxPackMb: number }) {
    const { t } = useTranslation('series');
    const s = edit.draft!;
    // Tapada siempre al abrir: el streamer puede tener el panel en pantalla
    const [showAddress, setShowAddress] = useState(false);
    const [searching, setSearching] = useState(false);
    const [query, setQuery] = useState('');
    const [hits, setHits] = useState<PackHit[] | null>(null);
    const [versions, setVersions] = useState<PackVersion[] | null>(null);
    const [error, setError] = useState<string | null>(null);

    // Búsqueda: espera a que se deje de escribir; una respuesta vieja no pisa a la nueva
    useEffect(() => {
        if (!searching) return;
        let alive = true;
        const id = window.setTimeout(async () => {
            try { const { data } = await api.get('/series/packs', { params: { q: query } }); if (alive) { setHits(data.packs); setError(null); } }
            catch (e) { if (alive) { setHits([]); setError(errorCode(e)); } }
        }, 350);
        return () => { alive = false; window.clearTimeout(id); };
    }, [query, searching]);

    useEffect(() => {
        setVersions(null);
        if (!s.packProjectId) return;
        let alive = true;
        api.get(`/series/packs/${s.packProjectId}/versions`)
            .then(({ data }) => { if (alive) { setVersions(data.versions); setError(null); } })
            .catch(e => { if (alive) { setVersions([]); setError(errorCode(e)); } });
        return () => { alive = false; };
    }, [s.packProjectId]);

    const useVersion = (v: PackVersion, extra: Partial<typeof s> = {}) => edit.set({
        ...extra, packVersionId: v.id, packVersionName: v.name, loader: v.loader, mcVersion: v.mcVersions.includes(s.mcVersion) ? s.mcVersion : v.mcVersions[v.mcVersions.length - 1],
    });
    const choose = async (hit: PackHit) => {
        try {
            const { data } = await api.get(`/series/packs/${hit.projectId}/versions`);
            const list = data.versions as PackVersion[];
            const best = list.find(v => v.channel === 'release') ?? list[0];
            if (!best) { setError('pack_not_found'); return; }
            useVersion(best, { packProjectId: hit.projectId, packTitle: hit.title });
            setSearching(false); setError(null);
        } catch (e) { setError(errorCode(e)); }
    };
    // Uno de Modrinth recién elegido reemplaza al propio cuando se guarda
    const own = s.ownPackId != null && !s.packProjectId;
    const byPack = own || !!s.packProjectId;
    const current = versions?.find(v => v.id === s.packVersionId);

    return (
        <div className="space-y-6">
            <Card title={t('game.packTitle')} description={t('game.packDesc')}>
                <div className="space-y-4">
                    {s.packProjectId ? (
                        <>
                            <div className="flex flex-wrap items-center gap-3">
                                <Package className="w-5 h-5 text-ds-accent-text shrink-0" />
                                <span className="font-bold text-ds-text text-sm 3xl:text-base break-words min-w-0">{s.packTitle}</span>
                                <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => setSearching(v => !v)}>{t('game.change')}</button>
                                <button type="button" className="ds-btn ds-btn--ghost ds-btn--sm" onClick={() => edit.set({ packProjectId: null, packVersionId: null, packTitle: null, packVersionName: null })}>{t('game.removePack')}</button>
                            </div>
                            <Field label={t('game.packVersion')} hint={t('game.packVersionHint')}>
                                <Select value={s.packVersionId ?? ''} onChange={v => { const found = versions?.find(x => x.id === v); if (found) useVersion(found); }}
                                    options={(versions?.length ? versions : []).map(v => ({ value: v.id, label: `${v.name} · Minecraft ${v.mcVersions.join(', ')}${v.channel !== 'release' ? ` · ${t('game.beta')}` : ''}` }))
                                        .concat(current || !s.packVersionId ? [] : [{ value: s.packVersionId, label: s.packVersionName ?? s.packVersionId }])} />
                            </Field>
                        </>
                    ) : !searching && (
                        <div className="flex flex-wrap items-center gap-3">
                            <p className={muted}>{t(own ? 'game.usingOwn' : 'game.noPack')}</p>
                            <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => setSearching(true)}><Search className="w-4 h-4" />{t('game.search')}</button>
                        </div>
                    )}
                    {error && <Notice tone="danger">{t(`errors.${error}`, { defaultValue: t('errors.failed') })}</Notice>}
                    {searching && (
                        <div className="space-y-3">
                            <input className={inputClass} autoFocus value={query} onChange={e => setQuery(e.target.value)} placeholder={t('game.searchPlaceholder')} aria-label={t('game.search')} />
                            {hits == null ? <p className={muted}>{t('loading')}</p> : hits.length === 0 ? !error && <p className={muted}>{t('game.noResults')}</p> : (
                                <ul className="divide-y divide-ds-border border border-ds-border rounded-lg max-h-96 overflow-y-auto">
                                    {hits.map(h => (
                                        <li key={h.projectId} className="flex items-center gap-3 p-3">
                                            {h.iconUrl ? <img src={h.iconUrl} alt="" className="w-10 h-10 rounded shrink-0" loading="lazy" /> : <Package className="w-10 h-10 p-2 text-ds-soft shrink-0" />}
                                            <div className="min-w-0 flex-1">
                                                <p className="font-bold text-ds-text text-sm 3xl:text-base truncate">{h.title}</p>
                                                <p className="text-xs 3xl:text-sm text-ds-soft line-clamp-2">{h.description}</p>
                                            </div>
                                            <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => choose(h)}>{t('game.use')}</button>
                                        </li>
                                    ))}
                                </ul>
                            )}
                        </div>
                    )}
                </div>
            </Card>

            <OwnPackCard edit={edit} maxMb={maxPackMb} />

            <Card title={t('game.versionTitle')} description={byPack ? t('game.versionByPack') : t('game.versionDesc')}>
                <Grid2>
                    <Field label={t('game.mcVersion')} hint={byPack ? undefined : t('game.mcVersionHint')}>
                        {current && current.mcVersions.length > 1
                            ? <Select value={s.mcVersion} onChange={v => edit.set({ mcVersion: v })} options={current.mcVersions.map(v => ({ value: v, label: v }))} />
                            : <input className={inputClass} value={s.mcVersion} maxLength={20} disabled={byPack} placeholder="1.21.4" onChange={e => edit.set({ mcVersion: e.target.value.trim() })} />}
                    </Field>
                    <Field label={t('game.loader')}>
                        {byPack ? <input className={inputClass} disabled value={t(`loaders.${s.loader}`)} />
                            : <Select value={s.loader} onChange={v => edit.set({ loader: v })} options={LOADERS.map(l => ({ value: l, label: t(`loaders.${l}`) }))} />}
                    </Field>
                </Grid2>
            </Card>

            <Card title={t('game.serverTitle')} description={t('game.serverDesc')}>
                <div className="space-y-4">
                    {!s.canSeeAddress ? (
                        <Notice tone="info"><p className="font-bold">{t(s.hasAddress ? 'game.addressSet' : 'game.addressMissing')}</p><p>{t('game.addressOwner')}</p></Notice>
                    ) : !showAddress ? (
                        <div>
                            <p className="font-bold text-ds-text text-sm 3xl:text-base">{t('game.address')}</p>
                            <div className="flex flex-wrap items-center gap-3 mt-2">
                                <span className={muted}>{s.serverAddress ? '••••••••••••' : t('game.addressMissing')}</span>
                                <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => setShowAddress(true)}><Eye className="w-4 h-4" />{t(s.serverAddress ? 'game.addressShow' : 'game.addressAdd')}</button>
                            </div>
                            <p className="mt-2 text-xs 3xl:text-sm text-ds-soft">{t('game.addressHint')}</p>
                        </div>
                    ) : <Field label={t('game.address')} hint={t('game.addressHint')}>
                        <input className={inputClass} value={s.serverAddress ?? ''} maxLength={260} placeholder="play.miserver.net" spellCheck={false} autoCapitalize="none" onChange={e => edit.set({ serverAddress: e.target.value.trim() || null })} />
                        <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm mt-2" onClick={() => setShowAddress(false)}><EyeOff className="w-4 h-4" />{t('game.addressHide')}</button>
                    </Field>}
                    {!edit.gate?.connected && <Notice tone="warn"><p>{t('game.addressWarn')}</p></Notice>}
                </div>
            </Card>

            <GateCard edit={edit} />
            <MessagesCard edit={edit} />
        </div>
    );
}
