import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router-dom';
import { FastForward, Lock, LockOpen } from 'lucide-react';
import { Card } from '../../../../components/overlay-editor/ui';
import type { PlayerQueueCfg } from '../hooks';
import type { TabId } from '../types';
import { Notice } from './ui';

interface Props { cfg: PlayerQueueCfg; onNavigate: (t: TabId) => void }

const cmd = (names: string[]) => (names[0] ? `!${names[0]}` : '—');

// ─────────────────────────────── Guía ───────────────────────────────

export function GuideTab({ cfg, onNavigate }: Props) {
    const { t } = useTranslation('playerqueue');
    const s = cfg.settings!;
    const srv = cfg.server!;
    const c = s.commands;
    const link = (tab: TabId) => (
        <button type="button" className="underline font-bold text-ds-accent-text" onClick={() => onNavigate(tab)}>{t(`tabs.${tab}`)}</button>
    );
    const step = (n: number, title: string, body: React.ReactNode, done?: boolean) => (
        <div className="flex gap-4">
            <span className={`w-8 h-8 3xl:w-10 3xl:h-10 shrink-0 rounded-full font-black flex items-center justify-center text-sm 3xl:text-base ${done ? 'bg-ds-ok text-ds-on-accent' : 'bg-ds-accent text-ds-on-accent'}`}>{done ? '✓' : n}</span>
            <div className="flex-1 min-w-0 space-y-2">
                <h4 className="font-bold text-ds-text text-sm 3xl:text-base">{title}</h4>
                <div className="text-sm 3xl:text-base text-ds-soft space-y-2">{body}</div>
            </div>
        </div>
    );

    return (
        <div className="space-y-6">
            {!s.enabled && <Notice tone="warn">{t('guide.disabled')}</Notice>}

            <Card title={t('guide.title')} description={t('guide.description')}>
                <div className="space-y-6">
                    {step(1, t('guide.step1Title'), <p>{t('guide.step1Body')} {link('modes')}</p>)}
                    {step(2, t('guide.step2Title'), <p>{t('guide.step2Body', { join: cmd(c.join) })} {link('entry')}</p>)}
                    {step(3, t('guide.step3Title'), <p>{t('guide.step3Body')} {link('points')}</p>, s.pointsEnabled && (cfg.rewardCreated.twitch || cfg.rewardCreated.kick))}
                    {step(4, t('guide.step4Title'), <p>{t('guide.step4Body')} {link('rotation')}</p>)}
                    {step(5, t('guide.step5Title'), <p>{t('guide.step5Body', { open: cmd(c.open) })} {link('live')}</p>, cfg.live?.isOpen)}
                    {step(6, t('guide.step6Title'), <p>{t('guide.step6Body', { next: cmd(c.next) })}</p>)}
                    {step(7, t('guide.step7Title'), <p>{t('guide.step7Body')} {link('obsLink')}</p>)}
                </div>
            </Card>

            <Card title={t('guide.commandsTitle')}>
                <ul className="space-y-1.5 text-sm 3xl:text-base text-ds-soft">
                    <li><b className="text-ds-text">{cmd(c.join)} {srv.lolRoles[2]}</b> — {t('guide.cmdJoin')}</li>
                    <li><b className="text-ds-text">{cmd(c.join)} Nombre#TAG mid</b> — {t('guide.cmdJoinRiot')}</li>
                    <li><b className="text-ds-text">{cmd(c.leave)}</b> — {t('guide.cmdLeave')}</li>
                    <li><b className="text-ds-text">{cmd(c.list)}</b> — {t('guide.cmdList')}</li>
                    <li><b className="text-ds-text">{cmd(c.ready)}</b> — {t('guide.cmdReady')}</li>
                    <li><b className="text-ds-text">{cmd(c.open)} · {cmd(c.close)}</b> — {t('guide.cmdOpenClose')}</li>
                    <li><b className="text-ds-text">{cmd(c.next)}</b> — {t('guide.cmdNext')}</li>
                    <li><b className="text-ds-text">{cmd(c.remove)} @usuario</b> — {t('guide.cmdRemove')}</li>
                    <li><b className="text-ds-text">{cmd(c.clear)}</b> — {t('guide.cmdClear')}</li>
                    <li><b className="text-ds-text">{cmd(c.mode)} flex</b> — {t('guide.cmdMode')}</li>
                </ul>
                <p className="mt-3 text-sm 3xl:text-base text-ds-soft">{t('guide.commandsNote')} {link('commands')}</p>
            </Card>

            <Card title={t('guide.rulesTitle')}>
                <ul className="list-disc pl-5 space-y-1.5 text-sm 3xl:text-base text-ds-soft">
                    <li>{t('guide.rule1')}</li>
                    <li>{t('guide.rule2')}</li>
                    <li>{t('guide.rule3')}</li>
                    <li>{t('guide.rule4')}</li>
                    <li>{t('guide.rule5')}</li>
                    <li>{t('guide.rule6')}</li>
                </ul>
            </Card>

            {srv.hasKick && (
                <Card title={t('guide.kickTitle')}>
                    <ul className="list-disc pl-5 space-y-1.5 text-sm 3xl:text-base text-ds-soft">
                        <li>{t('guide.kick1')}</li>
                        <li>{t('guide.kick2')}</li>
                        <li>{t('guide.kick3')}</li>
                    </ul>
                </Card>
            )}

            <Card title={t('guide.plansTitle')} description={t('guide.plansDesc')}>
                <ul className="space-y-1 text-sm 3xl:text-base text-ds-soft">
                    <li>{t('guide.planQueue', { max: srv.limits.maxQueueSize })}</li>
                    <li>{t('guide.planModes', { max: srv.limits.maxCustomModes })}</li>
                    <li>{srv.limits.historyDays ? t('guide.planHistory', { days: srv.limits.historyDays }) : t('guide.planHistoryUnlimited')}</li>
                    <li>{t('guide.planDesigns', { max: srv.limits.maxDesigns })}</li>
                    <li>{srv.limits.canHidePromo ? t('guide.planPromoHide') : t('guide.planPromoShown')}</li>
                </ul>
                <p className="mt-3 text-sm 3xl:text-base text-ds-soft">{t('guide.plansMore')} <a href="/supporters" className="underline font-bold text-ds-accent-text">/supporters</a></p>
                <p className="mt-3 text-sm 3xl:text-base text-ds-soft">
                    {t('guide.docsText')}{' '}
                    <Link to="/dashboard/docs/player-queue/setup" className="font-bold text-ds-accent-text hover:underline">{t('guide.docs')} →</Link>
                </p>
            </Card>
        </div>
    );
}

// ─────────────────────────────── Panel lateral ───────────────────────────────

export function SidePanel({ cfg, onNavigate }: Props) {
    const { t } = useTranslation('playerqueue');
    const live = cfg.live!;
    const s = cfg.settings!;
    const mode = cfg.modes.find(m => m.id === live.activeModeId);
    const [busy, setBusy] = useState(false);
    const run = async (path: string) => { setBusy(true); await cfg.action(path); setBusy(false); };
    const next = live.waiting.slice(0, 5);

    return (
        <div className="space-y-6 xl:sticky xl:top-6">
            <Card title={t('side.title')}>
                <div className="space-y-4">
                    <div className="flex items-center justify-between gap-3">
                        <span className={`text-lg 3xl:text-xl font-black ${live.isOpen ? 'text-ds-ok' : 'text-ds-soft'}`}>{live.isOpen ? t('side.open') : t('side.closed')}</span>
                        <span className={`text-xs 3xl:text-sm ${cfg.connected ? 'text-ds-ok' : 'text-ds-warn'}`}>{cfg.connected ? t('side.liveOn') : t('side.liveOff')}</span>
                    </div>
                    {!s.enabled && <Notice tone="warn">{t('side.disabled')}</Notice>}
                    <dl className="grid grid-cols-2 gap-3 text-sm 3xl:text-base">
                        <div><dt className="text-ds-soft">{t('side.mode')}</dt><dd className="font-bold text-ds-text truncate">{mode?.name ?? '—'}</dd></div>
                        <div><dt className="text-ds-soft">{t('side.slots')}</dt><dd className="font-bold text-ds-text">{live.group.length} / {mode?.slots ?? 0}</dd></div>
                        <div><dt className="text-ds-soft">{t('side.waiting')}</dt><dd className="font-bold text-ds-text">{live.waiting.length} / {live.maxSize}</dd></div>
                        <div><dt className="text-ds-soft">{t('side.sessionPlays')}</dt><dd className="font-bold text-ds-text">{live.sessionPlays}</dd></div>
                    </dl>
                    <div className="flex flex-wrap gap-2">
                        {live.isOpen ? (
                            <button type="button" disabled={busy} onClick={() => run('close')} className="ds-btn ds-btn--secondary ds-btn--sm"><Lock className="w-4 h-4" />{t('live.close')}</button>
                        ) : (
                            <button type="button" disabled={busy} onClick={() => run('open')} className="ds-btn ds-btn--primary ds-btn--sm"><LockOpen className="w-4 h-4" />{t('live.open')}</button>
                        )}
                        <button type="button" disabled={busy} onClick={() => run('next')} className="ds-btn ds-btn--secondary ds-btn--sm"><FastForward className="w-4 h-4" />{t('live.next')}</button>
                    </div>
                </div>
            </Card>

            <Card title={t('side.groupTitle')}>
                {live.group.length === 0 ? <p className="text-sm 3xl:text-base text-ds-soft">{t('live.groupEmpty')}</p> : (
                    <ul className="space-y-1 text-sm 3xl:text-base">
                        {live.group.map(e => (
                            <li key={e.id} className="flex items-center justify-between gap-2">
                                <span className="truncate text-ds-text">{e.displayName}{e.role ? <span className="text-ds-soft"> · {e.role}</span> : null}</span>
                                <span className={`text-xs 3xl:text-sm font-bold ${e.status === 'called' ? 'text-ds-warn' : 'text-ds-ok'}`}>{e.status === 'called' ? t('live.called') : t('live.playing')}</span>
                            </li>
                        ))}
                    </ul>
                )}
            </Card>

            <Card title={t('side.nextTitle')}>
                {next.length === 0 ? <p className="text-sm 3xl:text-base text-ds-soft">{t('side.nobody')}</p> : (
                    <ol className="space-y-1 text-sm 3xl:text-base">
                        {next.map((e, i) => (
                            <li key={e.id} className="flex items-center gap-2 min-w-0">
                                <span className="w-6 shrink-0 text-ds-soft">#{i + 1}</span>
                                <span className="truncate text-ds-text">{e.displayName}{e.role ? <span className="text-ds-soft"> · {e.role}</span> : null}</span>
                            </li>
                        ))}
                    </ol>
                )}
                {live.waiting.length > next.length && <p className="mt-2 text-xs 3xl:text-sm text-ds-soft">{t('side.more', { count: live.waiting.length - next.length })}</p>}
                <button type="button" className="mt-3 text-sm 3xl:text-base underline font-bold text-ds-accent-text" onClick={() => onNavigate('live')}>{t('side.manage')}</button>
            </Card>

            <Card title={t('side.obsTitle')}>
                <p className="text-sm 3xl:text-base text-ds-soft">{t('side.obsBody')}</p>
                <button type="button" className="mt-3 text-sm 3xl:text-base underline font-bold text-ds-accent-text" onClick={() => onNavigate('obsLink')}>{t('side.obsOpen')}</button>
            </Card>

            {cfg.conflicts.length > 0 && (
                <Notice tone="warn">
                    {t('side.conflicts', { count: cfg.conflicts.length })}{' '}
                    <button type="button" className="underline font-bold" onClick={() => onNavigate('commands')}>{t('tabs.commands')}</button>
                </Notice>
            )}
        </div>
    );
}
