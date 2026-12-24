import { useTranslation } from 'react-i18next';
import { FastForward, Pause, Play } from 'lucide-react';
import { Card } from '../../../components/overlay-editor/ui';
import { LIMITS, type TabId } from './data';
import { fmtMax, type Draft } from './store';
import type { LiveDraft } from './live';
import { LiveQueueCard } from './LiveQueue';
import { Bar, Notice, PhaseNotice, PlatformTag } from './shared';
import AlertPreview from './AlertPreview';
import { useContext, useState } from 'react';
import { LiveAlertPreview, LiveDesignContext } from './LiveDesign';

interface Props { d: Draft; onNavigate: (t: TabId) => void }

export function GuideTab({ onNavigate }: Props) {
    const { t } = useTranslation('soundlibrary');
    const link = (tab: TabId) => <button type="button" className="underline font-bold text-ds-accent-text" onClick={() => onNavigate(tab)}>{t(`tabs.${tab}`)}</button>;
    const step = (n: number, title: string, body: React.ReactNode) => (
        <div className="flex gap-4">
            <span className="w-8 h-8 3xl:w-10 3xl:h-10 shrink-0 rounded-full font-black flex items-center justify-center text-sm 3xl:text-base bg-ds-accent text-ds-on-accent">{n}</span>
            <div className="flex-1 min-w-0 space-y-2">
                <h4 className="font-bold text-ds-text text-sm 3xl:text-base">{title}</h4>
                <div className="text-sm 3xl:text-base text-ds-soft">{body}</div>
            </div>
        </div>
    );
    const tiers = Object.entries(LIMITS) as [keyof typeof LIMITS, typeof LIMITS[keyof typeof LIMITS]][];
    return (
        <div className="space-y-6">
            <Card title={t('guide.title')} description={t('guide.description')}>
                <div className="space-y-6">
                    {step(1, t('guide.s1t'), <p>{t('guide.s1b')} {link('library')}</p>)}
                    {step(2, t('guide.s2t'), <p>{t('guide.s2b')} {link('board')}</p>)}
                    {step(3, t('guide.s3t'), <p>{t('guide.s3b')} {link('requests')}</p>)}
                    {step(4, t('guide.s4t'), <p>{t('guide.s4b')} {link('obsLink')}</p>)}
                    {step(5, t('guide.s5t'), <p>{t('guide.s5b')} {link('activity')}</p>)}
                </div>
            </Card>

            <Card title={t('guide.rulesTitle')}>
                <ul className="list-disc pl-5 space-y-1.5 text-sm 3xl:text-base text-ds-soft">
                    {[1, 2, 3, 4, 5, 6, 7, 8].map(i => <li key={i}>{t(`guide.rule${i}`)}</li>)}
                </ul>
                <p className="mt-3 text-sm 3xl:text-base text-ds-soft">{t('guide.rulesMore')} {link('takedowns')}</p>
            </Card>

            <Card title={t('guide.plansTitle')} description={t('guide.plansDesc')}>
                <div className="overflow-x-auto">
                    <table className="w-full text-sm 3xl:text-base">
                        <thead>
                            <tr className="text-xs 3xl:text-sm uppercase text-ds-soft border-b border-ds-border">
                                <th className="text-left py-2 pr-3" />
                                {tiers.map(([k]) => <th key={k} className="text-right py-2 px-2">{t(`tier.${k}`)}</th>)}
                            </tr>
                        </thead>
                        <tbody>
                            <tr className="border-b border-ds-border/60"><td className="py-2 pr-3 text-ds-text">{t('guide.pActive')}</td>{tiers.map(([k, v]) => <td key={k} className="py-2 px-2 text-right text-ds-text">{v.active ?? t('guide.noLimit')}</td>)}</tr>
                            <tr className="border-b border-ds-border/60"><td className="py-2 pr-3 text-ds-text">{t('guide.pProfiles')}</td>{tiers.map(([k, v]) => <td key={k} className="py-2 px-2 text-right text-ds-text">{v.profiles ?? t('guide.noLimit')}</td>)}</tr>
                            <tr className="border-b border-ds-border/60"><td className="py-2 pr-3 text-ds-text">{t('guide.pStorage')}</td>{tiers.map(([k, v]) => <td key={k} className="py-2 px-2 text-right text-ds-text">{v.storage}</td>)}</tr>
                            <tr><td className="py-2 pr-3 text-ds-text">{t('guide.pRest')}</td>{tiers.map(([k]) => <td key={k} className="py-2 px-2 text-right text-ds-text">{t('guide.noLimit')}</td>)}</tr>
                        </tbody>
                    </table>
                </div>
                <p className="mt-3 text-xs 3xl:text-sm text-ds-soft">{t('guide.plansNote')}</p>
            </Card>

            <Card title={t('guide.vodTitle')}>
                <ol className="list-decimal pl-5 space-y-1.5 text-sm 3xl:text-base text-ds-soft">
                    <li>{t('guide.vod1')}</li><li>{t('guide.vod2')}</li><li>{t('guide.vod3')}</li>
                </ol>
            </Card>
        </div>
    );
}

export function SidePanel({ d, onNavigate }: Props) {
    const { t } = useTranslation('soundlibrary');
    const profile = d.profiles.find(p => p.id === d.activeProfile) ?? d.profiles[0] ?? { id: 0, name: '', buttons: [] };
    const active = profile.buttons.filter(b => b.enabled).length;
    const queued = d.activity.filter(a => a.status === 'queued');
    const playing = d.activity.find(a => a.status === 'playing');
    const design = useContext(LiveDesignContext);
    const [draftPid, setDraftPid] = useState(profile.buttons[2]?.id ?? profile.buttons[0]?.id);
    const pid = design ? design.previewId : draftPid;
    const setPid = design ? design.setPreviewId : setDraftPid;
    const pbtn = profile.buttons.find(b => b.id === pid) ?? profile.buttons[0];
    return (
        <div className="space-y-6 xl:sticky xl:top-6">
            {pbtn && (
                <Card title={t('preview.title')}>
                    <select className="w-full mb-3 px-3 py-2 border border-ds-border rounded-lg bg-ds-surface text-ds-text text-sm" value={pbtn.id} onChange={e => setPid(+e.target.value)}>
                        {profile.buttons.map(b => <option key={b.id} value={b.id}>{b.name}</option>)}
                    </select>
                    <AlertPreview button={pbtn} compact />
                </Card>
            )}
            {!pbtn && design && <Card title={t('preview.title')}><LiveAlertPreview design={design} /></Card>}
            {d.live ? (!(d as LiveDraft).sounding && <Notice tone="warn">{t('live.notSounding')}</Notice>) : (
                <Notice tone="warn">
                    <p className="font-bold">{t('side.issueTitle')}</p>
                    <p>{t('side.issueBody')} <button type="button" className="underline font-bold" onClick={() => onNavigate('rewards')}>{t('tabs.rewards')}</button></p>
                </Notice>
            )}

            {d.live ? <LiveQueueCard d={d as LiveDraft} compact /> : <Card title={t('side.queueTitle')}>
                <div className="space-y-4">
                    <div className="flex items-center justify-between">
                        <span className={`text-lg 3xl:text-xl font-black ${d.queuePaused ? 'text-ds-warn' : 'text-ds-ok'}`}>{d.queuePaused ? t('act.paused') : t('act.running')}</span>
                        <span className="text-xs 3xl:text-sm text-ds-soft">{t('side.inQueue', { count: queued.length })}</span>
                    </div>
                    {playing && <p className="text-sm 3xl:text-base text-ds-soft">{t('side.nowPlaying')} <b className="text-ds-text">{playing.button}</b> · {playing.user}</p>}
                    <div className="flex flex-wrap gap-2">
                        {d.queuePaused
                            ? <button type="button" className="ds-btn ds-btn--primary ds-btn--sm" onClick={() => d.setQueuePaused(false)}><Play className="w-4 h-4" />{t('act.resume')}</button>
                            : <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => d.setQueuePaused(true)}><Pause className="w-4 h-4" />{t('act.pause')}</button>}
                        <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => onNavigate('activity')}><FastForward className="w-4 h-4" />{t('act.skip')}</button>
                    </div>
                </div>
            </Card>}

            <Card title={t('side.boardTitle')}>
                <dl className="grid grid-cols-2 gap-3 text-sm 3xl:text-base">
                    <div><dt className="text-ds-soft">{t('side.profile')}</dt><dd className="font-bold text-ds-text truncate">{profile.name}</dd></div>
                    <div><dt className="text-ds-soft">{t('side.active')}</dt><dd className="font-bold text-ds-text">{active} / {fmtMax(d.plan.active)}</dd></div>
                    <div><dt className="text-ds-soft">{t('side.profiles')}</dt><dd className="font-bold text-ds-text">{d.profiles.length} / {fmtMax(d.plan.profiles)}</dd></div>
                    <div><dt className="text-ds-soft">{t('side.favs')}</dt><dd className="font-bold text-ds-text">{d.favs.size}</dd></div>
                </dl>
                <div className="mt-4">
                    <div className="flex justify-between text-xs 3xl:text-sm text-ds-soft mb-1"><span>{t('side.storage')}</span><span>{d.plan.storageUsedMb} / {fmtMax(d.plan.storageMb)} MB</span></div>
                    <Bar value={d.plan.storageUsedMb} max={Number.isFinite(d.plan.storageMb) ? d.plan.storageMb : Math.max(1, d.plan.storageUsedMb * 4)} />
                </div>
                <button type="button" className="mt-3 text-sm 3xl:text-base underline font-bold text-ds-accent-text" onClick={() => onNavigate('board')}>{t('side.openBoard')}</button>
            </Card>

            <Card title={t('side.recentTitle')}>
                <ul className="space-y-2 text-sm 3xl:text-base">
                    {d.activity.filter(a => a.status === 'played').slice(0, 5).map(a => (
                        <li key={a.id} className="flex items-center gap-2 min-w-0">
                            <PlatformTag platform={a.platform} />
                            <span className="truncate text-ds-text">{a.button}</span>
                            <span className="ml-auto text-xs text-ds-soft truncate">{a.user}</span>
                        </li>
                    ))}
                </ul>
                <button type="button" className="mt-3 text-sm 3xl:text-base underline font-bold text-ds-accent-text" onClick={() => onNavigate('activity')}>{t('side.openActivity')}</button>
            </Card>

            <Card title={t('side.publicTitle')}>
                <p className="text-sm 3xl:text-base text-ds-soft">{t('side.publicBody')}</p>
                <button type="button" className="mt-3 text-sm 3xl:text-base underline font-bold text-ds-accent-text" onClick={() => onNavigate('requests')}>{t('tabs.requests')}</button>
            </Card>
        </div>
    );
}
