import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router-dom';
import { Card, CopyButton, Toggle } from '../../../components/overlay-editor/ui';
import { ACTIVITY, TOP_USERS, soundById } from './data';
import type { Draft } from './store';
import { Notice, PhaseNotice, PlatformTag, Tag, Waveform } from './shared';
import type { TabId } from './data';
import { LiveRankOverlay } from './LiveRankOverlay';
import { LiveLastOverlay } from './LiveLastOverlay';

const BASE = `${window.location.origin}/overlay/soundalerts`;

/** Enlace del overlay de siempre (Todo / Solo Twitch / Solo Kick): sin cambios. */
export function ObsLinkTab({ live = false }: { live?: boolean }) {
    const { t } = useTranslation('soundlibrary');
    // Panel real: los enlaces y el estado «Conectado en OBS» de verdad están en la pestaña Enlace del Sound Alerts de siempre.
    if (live) return (
        <div className="space-y-6">
            <Notice tone="ok">{t('obs.linkSame')}</Notice>
            <Card title={t('obs.linkTitle')} description={t('obs.linkDesc')}>
                <p className="text-sm 3xl:text-base text-ds-soft">{t('live.linkInCurrent')}</p>
                <Link to="/overlays/sound-alerts" className="mt-4 inline-flex ds-btn ds-btn--secondary ds-btn--sm">{t('obs.openCurrent')}</Link>
            </Card>
        </div>
    );
    const links = [
        { k: 'all', url: `${BASE}?channel=tu_canal&source=all` },
        { k: 'twitch', url: `${BASE}?channel=tu_canal&source=twitch` },
        { k: 'kick', url: `${BASE}?channel=tu_canal&source=kick` },
    ];
    return (
        <div className="space-y-6">
            <Notice tone="ok">{t('obs.linkSame')}</Notice>
            <Card title={t('obs.linkTitle')} description={t('obs.linkDesc')}>
                <div className="space-y-3">
                    {links.map(l => (
                        <div key={l.k} className="flex flex-wrap items-center gap-2">
                            <span className="w-28 text-sm 3xl:text-base font-bold text-ds-text">{t(`obs.link.${l.k}`)}</span>
                            {l.k === 'all' ? <Tag tone="ok">{t('obs.connected', { count: 1 })}</Tag> : <Tag>{t('obs.notConnected')}</Tag>}
                            <code className="flex-1 min-w-0 truncate px-3 py-2 rounded-lg bg-ds-bg border border-ds-border text-xs 3xl:text-sm text-ds-text">{l.url}</code>
                            <CopyButton text={l.url} label={t('common.copy')} doneLabel={t('common.copied')} />
                        </div>
                    ))}
                </div>
                <p className="mt-4 text-xs 3xl:text-sm text-ds-soft">{t('obs.overlapHint')}</p>
            </Card>
        </div>
    );
}

/** Pestañas de diseño general que ya existen hoy: en el borrador solo se indica que se conservan. */
export function ObsSameTab({ tab }: { tab: TabId }) {
    const { t } = useTranslation('soundlibrary');
    const [platform, setPlatform] = useState<'twitch' | 'kick'>('twitch');
    return (
        <div className="space-y-6">
            <Card title={t('obs.platformTitle')} description={t('obs.platformDesc')}>
                <div className="flex gap-2">
                    {(['twitch', 'kick'] as const).map(p => <button key={p} type="button" onClick={() => setPlatform(p)} className={platform === p ? 'ds-btn ds-btn--primary ds-btn--sm' : 'ds-btn ds-btn--secondary ds-btn--sm'}>{t(`obs.link.${p}`)}</button>)}
                </div>
            </Card>
            <Card title={t(`tabs.${tab}`)} description={t('obs.sameDesc')}>
                <p className="text-sm 3xl:text-base text-ds-soft">{t(`obs.same.${tab}`)}</p>
                <p className="mt-3 text-sm 3xl:text-base text-ds-soft">{t('obs.globalNote')}</p>
                <Link to="/overlays/sound-alerts" className="mt-4 inline-flex ds-btn ds-btn--secondary ds-btn--sm">{t('obs.openCurrent')}</Link>
            </Card>
        </div>
    );
}

/** F8 — Los tres overlays de OBS de la biblioteca. Ranking y último sonido ya son reales; el tablero sigue de muestra. */
export function ObsWidgetsTab({ d }: { d: Draft }) {
    const { t } = useTranslation('soundlibrary');
    const [sel, setSel] = useState<'last' | 'rank' | 'board'>(d.live ? 'rank' : 'last');
    const [rotate, setRotate] = useState(true);
    const last = d.activity.find(a => a.status === 'played' || a.status === 'playing') ?? ACTIVITY[0];
    const profile = d.profiles.find(p => p.id === d.activeProfile) ?? d.profiles[0];
    const url = `${window.location.origin}/overlay/sounds-${sel}?channel=tu_canal`;
    return (
        <div className="space-y-6">
            <div className="flex flex-wrap gap-2">
                {(['rank', 'last', 'board'] as const).map(w => (
                    <button key={w} type="button" onClick={() => setSel(w)} className={sel === w ? 'ds-btn ds-btn--primary ds-btn--sm' : 'ds-btn ds-btn--secondary ds-btn--sm'}>{t(`obs.w.${w}`)}</button>
                ))}
            </div>
            {d.live && sel === 'rank' && <LiveRankOverlay />}
            {d.live && sel === 'last' && <LiveLastOverlay />}
            {d.live && sel === 'board' && <PhaseNotice phase="8" />}
            {(!d.live || sel === 'board') && <Card title={t(`obs.w.${sel}`)} description={t(`obs.wDesc.${sel}`)}>
                <div className="rounded-lg border border-ds-border p-6 flex items-center justify-center min-h-[220px]" style={{ background: 'repeating-conic-gradient(rgb(var(--dc-border)) 0% 25%, transparent 0% 50%) 50% / 20px 20px' }}>
                    {sel === 'last' && (
                        <div className="rounded-xl bg-ds-surface/95 border border-ds-border px-5 py-3 shadow-xl min-w-[260px]">
                            <p className="text-xs uppercase font-bold text-ds-soft">{t('obs.lastLabel')}</p>
                            <p className="text-lg font-black text-ds-text">{last.button}</p>
                            <p className="text-sm text-ds-soft flex items-center gap-2"><PlatformTag platform={last.platform} />{last.user}</p>
                        </div>
                    )}
                    {sel === 'rank' && (
                        <div className="rounded-xl bg-ds-surface/95 border border-ds-border px-5 py-4 shadow-xl min-w-[280px]">
                            <p className="text-xs uppercase font-bold text-ds-soft mb-2">{t('obs.rankLabel')}</p>
                            <ol className="space-y-1">
                                {TOP_USERS.slice(0, 5).map((u, i) => (
                                    <li key={u.user} className="flex items-center gap-3 text-sm"><span className="w-6 font-black text-ds-accent-text">{i + 1}</span><span className="flex-1 font-semibold text-ds-text">{u.user}</span><span className="text-ds-soft">{u.count}</span></li>
                                ))}
                            </ol>
                        </div>
                    )}
                    {sel === 'board' && (
                        <div className="rounded-xl bg-ds-surface/95 border border-ds-border p-4 shadow-xl w-full max-w-xl">
                            <p className="text-xs uppercase font-bold text-ds-soft mb-3">{t('obs.boardLabel')}</p>
                            <div className="grid grid-cols-3 gap-2">
                                {profile.buttons.filter(b => b.enabled).slice(0, 6).map(b => (
                                    <div key={b.id} className="rounded-lg border border-ds-border bg-ds-bg p-2">
                                        <div className="h-6"><Waveform seed={soundById(b.media[0]?.soundId ?? 1)?.id ?? b.id} bars={12} /></div>
                                        <p className="mt-1 text-xs font-bold text-ds-text truncate">{b.name}</p>
                                        <p className="text-[10px] text-ds-soft truncate">{b.rewardTwitch ? t('obs.byReward') : b.commandEnabled ? `!sonido ${b.command}` : b.tipMin ? `${b.tipMin} USD` : ''}</p>
                                    </div>
                                ))}
                            </div>
                        </div>
                    )}
                </div>
                <div className="mt-4 space-y-3">
                    {sel === 'board' && <Toggle checked={rotate} onChange={setRotate} label={t('obs.rotate')} hint={t('obs.rotateHint')} />}
                    {!d.live && <div className="flex flex-wrap items-center gap-2">
                        <code className="flex-1 min-w-0 truncate px-3 py-2 rounded-lg bg-ds-bg border border-ds-border text-xs 3xl:text-sm text-ds-text">{url}</code>
                        <CopyButton text={url} label={t('common.copy')} doneLabel={t('common.copied')} />
                    </div>}
                    <p className="text-xs 3xl:text-sm text-ds-soft">{t('obs.wEditor')}</p>
                </div>
            </Card>}
        </div>
    );
}
