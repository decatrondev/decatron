import { useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ArrowDown, ArrowUp, ChevronsUp, Copy, Check, Lock, LockOpen, SkipForward, Trash2, UserCheck, UserMinus, FastForward, Star, Coins } from 'lucide-react';
import { Card } from '../../../../components/overlay-editor/ui';
import type { PlayerQueueCfg } from '../hooks';
import type { QueueEntry, TabId } from '../types';
import { Notice, PlatformTag } from './ui';

interface Props { cfg: PlayerQueueCfg; onNavigate: (t: TabId) => void; onResult: (ok: boolean, text: string) => void }

/** Diferencia entre el reloj del servidor y el del navegador, para la cuenta regresiva de !listo. */
function useServerClock(serverNow?: string) {
    const [skew, setSkew] = useState(0);
    const [, tick] = useState(0);
    useEffect(() => { if (serverNow) setSkew(new Date(serverNow).getTime() - Date.now()); }, [serverNow]);
    useEffect(() => { const id = window.setInterval(() => tick(x => x + 1), 1000); return () => window.clearInterval(id); }, []);
    return () => Date.now() + skew;
}

function CopyId({ text }: { text: string }) {
    const { t } = useTranslation('playerqueue');
    const [done, setDone] = useState(false);
    return (
        <button type="button" title={t('live.copyId')} aria-label={t('live.copyId')}
            onClick={() => { navigator.clipboard?.writeText(text).then(() => { setDone(true); window.setTimeout(() => setDone(false), 1500); }).catch(() => undefined); }}
            className="inline-flex items-center gap-1 max-w-full px-2 py-0.5 rounded border border-ds-border bg-ds-bg text-xs 3xl:text-sm text-ds-text hover:border-ds-accent">
            <span className="truncate">{text}</span>
            {done ? <Check className="w-3.5 h-3.5 text-ds-ok shrink-0" /> : <Copy className="w-3.5 h-3.5 text-ds-soft shrink-0" />}
        </button>
    );
}

function IconBtn({ label, onClick, children, danger, disabled }: { label: string; onClick: () => void; children: React.ReactNode; danger?: boolean; disabled?: boolean }) {
    return (
        <button type="button" title={label} aria-label={label} onClick={onClick} disabled={disabled}
            className={`ds-btn ds-btn--secondary ds-btn--sm ds-icon-btn disabled:opacity-40 ${danger ? 'hover:text-ds-danger' : ''}`}>
            {children}
        </button>
    );
}

export default function LiveTab({ cfg, onNavigate, onResult }: Props) {
    const { t } = useTranslation('playerqueue');
    const live = cfg.live!;
    const s = cfg.settings!;
    const now = useServerClock(live.now);
    const [busy, setBusy] = useState(false);
    const [confirmClear, setConfirmClear] = useState(false);
    const mode = useMemo(() => cfg.modes.find(m => m.id === live.activeModeId) ?? null, [cfg.modes, live.activeModeId]);

    const run = async (path: string, body?: unknown, okText?: string) => {
        setBusy(true);
        const err = await cfg.action(path, body);
        setBusy(false);
        if (err) onResult(false, t(`errors.${err}`, { defaultValue: t('errors.failed') }));
        else if (okText) onResult(true, okText);
    };

    const toggleMissing = (role: string) => {
        const set = new Set(live.missingRoles);
        if (set.has(role)) set.delete(role); else set.add(role);
        run('missing-roles', { roles: [...set] });
    };

    const statusLabel = (e: QueueEntry) => {
        if (e.status === 'called' && e.callDeadline) {
            const left = Math.max(0, Math.round((new Date(e.callDeadline).getTime() - now()) / 1000));
            return t('live.calledLeft', { time: `${Math.floor(left / 60)}:${String(left % 60).padStart(2, '0')}` });
        }
        return e.status === 'called' ? t('live.called') : e.status === 'playing' ? t('live.playing') : t('live.waiting');
    };

    const who = (e: QueueEntry) => (
        <div className="min-w-0 flex-1 space-y-1">
            <div className="flex flex-wrap items-center gap-2">
                <span className="font-bold text-ds-text truncate">{e.displayName}</span>
                <PlatformTag platform={e.platform} />
                {e.role && <span className="text-xs 3xl:text-sm text-ds-soft">{e.role}</span>}
                {e.prioritized && <span title={t('live.priority')} className="inline-flex"><Star className="w-4 h-4 text-ds-warn" /></span>}
                {e.source === 'points' && <span title={t('live.fromPoints')} className="inline-flex"><Coins className="w-4 h-4 text-ds-soft" /></span>}
            </div>
            <div className="flex flex-wrap items-center gap-2 text-xs 3xl:text-sm text-ds-soft">
                {e.gameAccount ? <CopyId text={e.gameAccount} /> : <span>{t('live.noGameAccount')}</span>}
                {e.playedThisSession > 0 && <span>{t('live.played', { count: e.playedThisSession })}</span>}
                {e.missedCalls > 0 && <span className="text-ds-warn">{t('live.missed', { count: e.missedCalls })}</span>}
            </div>
        </div>
    );

    return (
        <div className="space-y-6">
            {!s.enabled && (
                <Notice tone="warn">{t('live.disabled')}</Notice>
            )}

            <Card title={t('live.controlsTitle')} description={t('live.controlsDesc')}>
                <div className="space-y-4">
                    <div className="flex flex-wrap items-center gap-2">
                        {live.isOpen ? (
                            <button type="button" disabled={busy} onClick={() => run('close', undefined, t('live.closedOk'))} className="ds-btn ds-btn--secondary">
                                <Lock className="w-4 h-4" />{t('live.close')}
                            </button>
                        ) : (
                            <button type="button" disabled={busy} onClick={() => run('open', undefined, t('live.openedOk'))} className="ds-btn ds-btn--primary">
                                <LockOpen className="w-4 h-4" />{t('live.open')}
                            </button>
                        )}
                        <button type="button" disabled={busy} onClick={() => run('next', undefined, t('live.nextOk'))} className="ds-btn ds-btn--secondary">
                            <FastForward className="w-4 h-4" />{t('live.next')}
                        </button>
                        {!confirmClear ? (
                            <button type="button" disabled={busy || (live.group.length + live.waiting.length === 0)} onClick={() => setConfirmClear(true)} className="ds-btn ds-btn--secondary">
                                <Trash2 className="w-4 h-4" />{t('live.clear')}
                            </button>
                        ) : (
                            <span className="inline-flex flex-wrap items-center gap-2">
                                <span className="text-sm 3xl:text-base text-ds-warn font-bold">{t('live.clearConfirm')}</span>
                                <button type="button" disabled={busy} onClick={() => { setConfirmClear(false); run('clear', undefined, t('live.clearedOk')); }} className="ds-btn ds-btn--danger ds-btn--sm">{t('live.clearYes')}</button>
                                <button type="button" onClick={() => setConfirmClear(false)} className="ds-btn ds-btn--secondary ds-btn--sm">{t('common.cancel')}</button>
                            </span>
                        )}
                    </div>
                    <p className="text-xs 3xl:text-sm text-ds-soft">{t('live.nextHint')}</p>

                    <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
                        <div>
                            <label className="block text-xs 3xl:text-sm font-bold text-ds-soft mb-1 uppercase">{t('live.mode')}</label>
                            <select className="w-full px-3 py-2 rounded-lg bg-ds-bg border border-ds-border text-ds-text text-sm 3xl:text-base"
                                value={live.activeModeId ?? ''} disabled={busy}
                                onChange={e => run(`mode/${e.target.value}`, undefined, t('live.modeOk'))}>
                                {cfg.modes.map(m => <option key={m.id} value={m.id}>{m.name} · {t('modes.slotsShort', { count: m.slots })}</option>)}
                            </select>
                            <button type="button" className="mt-1 text-xs 3xl:text-sm underline text-ds-accent-text" onClick={() => onNavigate('modes')}>{t('live.editModes')}</button>
                        </div>
                        {mode?.usesRoles && (
                            <div>
                                <label className="block text-xs 3xl:text-sm font-bold text-ds-soft mb-1 uppercase">{t('live.missingRoles')}</label>
                                <div className="flex flex-wrap gap-2">
                                    {mode.roles.map(r => {
                                        const on = live.missingRoles.includes(r);
                                        return (
                                            <button key={r} type="button" disabled={busy} onClick={() => toggleMissing(r)}
                                                className={on ? 'ds-btn ds-btn--primary ds-btn--sm' : 'ds-btn ds-btn--secondary ds-btn--sm'}>{r}</button>
                                        );
                                    })}
                                </div>
                                <p className="mt-1 text-xs 3xl:text-sm text-ds-soft">{s.roleStrict ? t('live.missingStrict') : t('live.missingLoose')}</p>
                            </div>
                        )}
                    </div>
                </div>
            </Card>

            <Card title={t('live.groupTitle', { count: live.group.length, slots: mode?.slots ?? 0 })} description={t('live.groupDesc')}>
                {live.group.length === 0 ? (
                    <p className="text-sm 3xl:text-base text-ds-soft">{t('live.groupEmpty')}</p>
                ) : (
                    <ul className="divide-y divide-ds-border">
                        {live.group.map(e => (
                            <li key={e.id} className="py-3 flex flex-col sm:flex-row sm:items-center gap-3">
                                {who(e)}
                                <div className="flex items-center gap-2 shrink-0">
                                    <span className={`text-xs 3xl:text-sm font-bold ${e.status === 'called' ? 'text-ds-warn' : 'text-ds-ok'}`}>{statusLabel(e)}</span>
                                    {e.status === 'called' && (
                                        <>
                                            <IconBtn label={t('live.markReady')} disabled={busy} onClick={() => run(`entries/${e.id}/ready`)}><UserCheck className="w-4 h-4" /></IconBtn>
                                            <IconBtn label={t('live.skip')} disabled={busy} onClick={() => run(`entries/${e.id}/skip`)}><SkipForward className="w-4 h-4" /></IconBtn>
                                        </>
                                    )}
                                    <IconBtn label={t('live.remove')} danger disabled={busy} onClick={() => run(`entries/${e.id}/remove`)}><UserMinus className="w-4 h-4" /></IconBtn>
                                </div>
                            </li>
                        ))}
                    </ul>
                )}
            </Card>

            <Card title={t('live.waitingTitle', { count: live.waiting.length, max: live.maxSize })} description={t('live.waitingDesc')}>
                {live.waiting.length === 0 ? (
                    <p className="text-sm 3xl:text-base text-ds-soft">{live.isOpen ? t('live.waitingEmptyOpen') : t('live.waitingEmptyClosed')}</p>
                ) : (
                    <ol className="divide-y divide-ds-border">
                        {live.waiting.map((e, i) => (
                            <li key={e.id} className="py-3 flex flex-col sm:flex-row sm:items-center gap-3">
                                <div className="flex items-center gap-3 min-w-0 flex-1">
                                    <span className="w-8 3xl:w-10 shrink-0 text-center font-black text-ds-soft">#{i + 1}</span>
                                    {who(e)}
                                </div>
                                <div className="flex items-center gap-2 shrink-0">
                                    <IconBtn label={t('live.toTop')} disabled={busy || i === 0} onClick={() => run(`entries/${e.id}/move`, { index: 0 })}><ChevronsUp className="w-4 h-4" /></IconBtn>
                                    <IconBtn label={t('live.up')} disabled={busy || i === 0} onClick={() => run(`entries/${e.id}/move`, { index: i - 1 })}><ArrowUp className="w-4 h-4" /></IconBtn>
                                    <IconBtn label={t('live.down')} disabled={busy || i === live.waiting.length - 1} onClick={() => run(`entries/${e.id}/move`, { index: i + 1 })}><ArrowDown className="w-4 h-4" /></IconBtn>
                                    <IconBtn label={t('live.toBack')} disabled={busy || i === live.waiting.length - 1} onClick={() => run(`entries/${e.id}/skip`)}><SkipForward className="w-4 h-4" /></IconBtn>
                                    <IconBtn label={t('live.remove')} danger disabled={busy} onClick={() => run(`entries/${e.id}/remove`)}><UserMinus className="w-4 h-4" /></IconBtn>
                                </div>
                            </li>
                        ))}
                    </ol>
                )}
            </Card>

            <p className="text-xs 3xl:text-sm text-ds-soft">{t('live.privacy')}</p>
        </div>
    );
}
