import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Plus, X } from 'lucide-react';
import { Card, Field, Select, Slider, Toggle } from '../../../components/overlay-editor/ui';
import type { AlertEffect } from '../sound-alerts-extension/types';
import { fmtDuration, soundById, type BoardButton, type ButtonEffect, type LibrarySound } from './data';
import { Dialog, Grid2, Notice, Tag } from './shared';

// Efecto de pantalla completa de un botón en el panel real. Reglas del servidor: SoundButtonEffects.cs.

export const newEffect = (soundId: number): ButtonEffect => ({ soundId, withSound: false, volume: 80, layer: 'behind', fit: 'cover' });

/** El efecto de la vista previa: null si no tiene, está retirado o no se conoce su archivo. */
export function previewEffect(b: BoardButton | undefined): AlertEffect | null {
    const s = b?.effect ? soundById(b.effect.soundId) : undefined;
    if (!b?.effect || !s?.fileUrl || s.takedown === 'removed') return null;
    return { fileUrl: s.fileUrl, fileType: s.type === 'video' ? 'video' : 'image', volume: 0, layer: b.effect.layer, fit: b.effect.fit };
}

/** Un MP4 o un JPG no pueden tener transparencia: tapan todo lo que haya debajo. */
const opaque = (s: LibrarySound) => /\.(mp4|jpe?g)(\?|$)/i.test(s.fileUrl ?? '');

const length = (s: LibrarySound) => (s.type === 'video' && s.duration > 0 ? ` · ${fmtDuration(s.duration)}` : '');

export function EffectCard({ sounds, favs, b, upd, onGoLibrary }: { sounds: LibrarySound[]; favs: Set<number>; b: BoardButton; upd: (p: Partial<BoardButton>) => void; onGoLibrary: () => void }) {
    const { t } = useTranslation('soundlibrary');
    const [picking, setPicking] = useState(false);
    const fx = b.effect;
    const s = fx ? soundById(fx.soundId) : undefined;
    const set = (p: Partial<ButtonEffect>) => fx && upd({ effect: { ...fx, ...p } });
    const options = sounds.filter(x => x.type !== 'sound' && x.takedown !== 'removed' && (favs.has(x.id) || x.origin === 'mine'));
    return (
        <Card title={t('effect.title')} description={t('effect.desc')}>
            {!fx ? (
                <div className="space-y-3">
                    <p className="text-sm 3xl:text-base text-ds-soft">{t('effect.none')}</p>
                    <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => setPicking(true)}><Plus className="w-4 h-4" />{t('effect.choose')}</button>
                </div>
            ) : (
                <div className="space-y-4">
                    <div className="flex flex-wrap items-center gap-3 p-2 rounded-lg border border-ds-border bg-ds-bg">
                        <div className="min-w-0 flex-1">
                            <p className="font-semibold text-sm 3xl:text-base text-ds-text truncate">{s?.name ?? t('effect.unknown')}{s?.takedown === 'removed' && <> <Tag tone="danger">{t('tdLive.removedTag')}</Tag></>}</p>
                            {s && <p className="text-xs 3xl:text-sm text-ds-soft">{t(`type.${s.type}`)}{length(s)}</p>}
                        </div>
                        <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => setPicking(true)}>{t('effect.change')}</button>
                        <button type="button" className="ds-btn ds-btn--ghost ds-btn--sm" onClick={() => upd({ effect: null })}><X className="w-4 h-4" />{t('effect.remove')}</button>
                    </div>
                    {s?.takedown === 'removed' && <Notice tone="warn">{t('effect.removed')}</Notice>}
                    {s && opaque(s) && <Notice tone="warn">{t('effect.opaque')}</Notice>}
                    <Grid2>
                        <Field label={t('effect.layer')} hint={t('effect.layerHint')}>
                            <Select<ButtonEffect['layer']> value={fx.layer} onChange={layer => set({ layer })} options={[{ value: 'behind', label: t('effect.behind') }, { value: 'front', label: t('effect.front') }]} />
                        </Field>
                        <Field label={t('effect.fit')} hint={t('effect.fitHint')}>
                            <Select<ButtonEffect['fit']> value={fx.fit} onChange={fit => set({ fit })} options={[{ value: 'cover', label: t('effect.cover') }, { value: 'contain', label: t('effect.contain') }]} />
                        </Field>
                    </Grid2>
                    {s?.type === 'video' && (
                        <>
                            <Toggle checked={fx.withSound} onChange={withSound => set({ withSound })} label={t('effect.withSound')} hint={t('effect.withSoundHint')} />
                            {fx.withSound && <Field label={t('effect.volume')}><Slider value={fx.volume} min={0} max={100} suffix="%" onChange={volume => set({ volume })} /></Field>}
                            {fx.withSound && b.bits !== null && s.category === 'music' && <Notice tone="warn">{t('effect.bitsMusic')}</Notice>}
                        </>
                    )}
                    <p className="text-xs 3xl:text-sm text-ds-soft">{t('effect.duration')}</p>
                </div>
            )}
            {picking && (
                <Dialog title={t('effect.choose')} onClose={() => setPicking(false)}>
                    {options.length === 0 ? <Notice tone="info">{t('effect.empty')}</Notice> : (
                        <div className="space-y-1 max-h-80 overflow-y-auto">
                            {options.map(x => (
                                <button key={x.id} type="button" className="w-full flex items-center justify-between gap-3 p-2 rounded-lg border border-ds-border hover:border-ds-accent text-left"
                                    onClick={() => { upd({ effect: { ...(fx ?? newEffect(x.id)), soundId: x.id } }); setPicking(false); }}>
                                    <span className="font-semibold text-sm 3xl:text-base text-ds-text truncate">{x.name}</span>
                                    <span className="text-xs 3xl:text-sm text-ds-soft shrink-0">{t(`type.${x.type}`)}{length(x)}</span>
                                </button>
                            ))}
                        </div>
                    )}
                    <p className="text-xs 3xl:text-sm text-ds-soft">{t('effect.pickerHint')}</p>
                    <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={onGoLibrary}>{t('board.addFromLibrary')}</button>
                </Dialog>
            )}
        </Card>
    );
}
