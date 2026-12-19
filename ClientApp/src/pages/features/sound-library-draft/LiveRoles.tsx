import { useCallback, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { RefreshCw } from 'lucide-react';
import api from '../../../services/api';
import { Card } from '../../../components/overlay-editor/ui';
import { Notice, PlatformTag, Tag } from './shared';

// F4.5a — Roles de los espectadores: en el canje de una recompensa Twitch no dice si la persona es suscriptora, VIP o moderadora,
// así que se guardan aparte (listas completas de Twitch + avisos + revisión cada hora; Kick por las insignias del chat).

/* eslint-disable @typescript-eslint/no-explicit-any */

type ListStatus = 'ok' | 'missing_scope' | 'failed' | null;
interface RoleList { status: ListStatus; syncedAt: string | null; count: number | null }
interface RoleChannel {
    platform: 'twitch' | 'kick';
    subs: RoleList; vips: RoleList; mods: RoleList;
    events: { status: 'ok' | 'partial' | 'failed' | null; missing: string[]; checkedAt: string | null };
    people: number;
    lastError: string | null;
}
interface RolesState { channels: RoleChannel[]; tokenValid: boolean; missingScopes: Record<string, string[]>; syncing: boolean }

/** Fechas del servidor: las que vienen sin zona son UTC. */
const parseAt = (s: string) => new Date(/[zZ]|[+-]\d\d:\d\d$/.test(s) ? s : `${s}Z`);

export function LiveRolesCard() {
    const { t } = useTranslation('soundlibrary');
    const [state, setState] = useState<RolesState | null>(null);
    const [error, setError] = useState<string | null>(null);
    const [busy, setBusy] = useState(false);

    const load = useCallback(async () => {
        try {
            const r = (await api.get('/sound-library/board/roles')).data;
            setState({ channels: r.channels ?? [], tokenValid: !!r.tokenValid, missingScopes: r.missingScopes ?? {}, syncing: !!r.syncing });
            setError(null);
        } catch (e: any) {
            setError(e?.response?.data?.error || 'unknown');
        }
    }, []);

    useEffect(() => { void load(); }, [load]);
    // Mientras revisa, se consulta cada 5 s hasta que termine
    useEffect(() => {
        if (!state?.syncing) return;
        const id = window.setInterval(() => { void load(); }, 5000);
        return () => window.clearInterval(id);
    }, [state?.syncing, load]);

    const syncNow = async () => {
        setBusy(true); setError(null);
        try {
            await api.post('/sound-library/board/roles/sync');
            await load();
        } catch (e: any) {
            setError(e?.response?.data?.error || 'unknown');
        }
        setBusy(false);
    };

    const ago = (at: string | null) => {
        if (!at) return t('roles.never');
        const min = Math.max(0, Math.floor((Date.now() - parseAt(at).getTime()) / 60000));
        return min === 0 ? t('act.now') : t('act.ago', { count: min });
    };

    const listRow = (key: 'subs' | 'vips' | 'mods', l: RoleList, kick: boolean) => (
        <li key={key} className="py-2 flex flex-wrap items-center gap-2 text-sm 3xl:text-base">
            <span className="font-semibold text-ds-text">{t(`roles.list.${key}`)}</span>
            {kick ? (
                <span className="text-ds-soft">{t('roles.seenInChat', { count: l.count ?? 0 })}</span>
            ) : l.status === 'ok' ? (
                <>
                    <span className="text-ds-soft">{t('roles.count', { count: l.count ?? 0 })}</span>
                    <span className="ml-auto text-xs 3xl:text-sm text-ds-soft">{ago(l.syncedAt)}</span>
                    <Tag tone="ok">{t('roles.status.ok')}</Tag>
                </>
            ) : (
                <span className="ml-auto"><Tag tone={l.status === null ? undefined : 'warn'}>{t(`roles.status.${l.status ?? 'pending'}`)}</Tag></span>
            )}
        </li>
    );

    const missing = state ? Object.entries(state.missingScopes) : [];

    return (
        <Card title={t('roles.title')} description={t('roles.desc')}>
            <div className="space-y-4">
                {!state && !error && <p className="text-sm 3xl:text-base text-ds-soft">{t('live.loading')}</p>}
                {state && state.channels.length === 0 && <Notice tone="info">{t('roles.noChannels')}</Notice>}
                {state?.channels.map(c => (
                    <div key={c.platform} className="rounded-lg border border-ds-border p-3">
                        <div className="flex items-center gap-2 mb-1">
                            <PlatformTag platform={c.platform} />
                            <span className="text-xs 3xl:text-sm text-ds-soft">{t('roles.people', { count: c.people })}</span>
                        </div>
                        <ul className="divide-y divide-ds-border">
                            {listRow('subs', c.subs, c.platform === 'kick')}
                            {listRow('vips', c.vips, c.platform === 'kick')}
                            {listRow('mods', c.mods, c.platform === 'kick')}
                        </ul>
                        {c.platform === 'twitch' && c.events.status !== null && c.events.status !== 'ok' && (
                            <div className="mt-2"><Notice tone="warn">{t('roles.eventsMissing', { list: c.events.missing.map(m => t(`roles.event.${m.replace(/\./g, '_')}`, { defaultValue: m })).join(', ') })}</Notice></div>
                        )}
                        {c.platform === 'kick' && <p className="mt-2 text-xs 3xl:text-sm text-ds-soft">{t('roles.kickNote')}</p>}
                    </div>
                ))}
                {state && !state.tokenValid && state.channels.some(c => c.platform === 'twitch') && <Notice tone="warn">{t('roles.tokenInvalid')}</Notice>}
                {state && state.tokenValid && missing.length > 0 && (
                    <Notice tone="warn">{t('roles.missingScopes', { list: missing.map(([k]) => t(`roles.scope.${k}`)).join(', ') })}</Notice>
                )}
                <p className="text-xs 3xl:text-sm text-ds-soft">{t('roles.leadNote')}</p>
                <div className="flex flex-wrap items-center gap-2">
                    <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={busy || !!state?.syncing || !state?.channels.some(c => c.platform === 'twitch')} onClick={syncNow}>
                        <RefreshCw className={`w-4 h-4 ${state?.syncing ? 'animate-spin' : ''}`} />{state?.syncing ? t('roles.syncing') : t('roles.syncNow')}
                    </button>
                    <span className="text-xs 3xl:text-sm text-ds-soft">{t('roles.auto')}</span>
                </div>
                {error && <Notice tone="warn">{t(`roles.err.${error}`, { defaultValue: t('live.err.unknown') })}</Notice>}
            </div>
        </Card>
    );
}
