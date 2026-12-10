import { useCallback, useEffect, useState } from 'react';
import api from '../../../services/api';
import { milestonesError, pickSettings, ranksError, type WatchtimeExtras, type WatchtimeSettings } from './config';

export type LurkerStatus = 'off' | 'ok' | 'needs_login' | 'unknown' | 'unavailable';

/** Carga y guarda la config de !watchtime (/api/watchtime). Con `skip` (sesión de Kick) no pide nada. */
export function useWatchtimeConfig(skip: boolean) {
    const [config, setConfig] = useState<WatchtimeSettings | null>(null);
    const [baseline, setBaseline] = useState('');
    const [extras, setExtras] = useState<WatchtimeExtras | null>(null);
    const [status, setStatus] = useState<{ lurkers: LurkerStatus; isOwner: boolean } | null>(null);
    const [loading, setLoading] = useState(!skip);
    const [saving, setSaving] = useState(false);

    const apply = (dto: Record<string, unknown>, channel: string) => {
        const next = pickSettings(dto);
        setConfig(next);
        setBaseline(JSON.stringify(next));
        setExtras({ channel, language: dto.language as WatchtimeExtras['language'], defaultMessages: dto.defaultMessages as WatchtimeExtras['defaultMessages'], defaultRanks: (dto.defaultRanks ?? []) as WatchtimeExtras['defaultRanks'] });
    };

    const loadStatus = useCallback(async () => {
        try {
            const res = await api.get('/watchtime/status');
            if (res.data?.success) setStatus({ lurkers: res.data.lurkers, isOwner: !!res.data.isOwner });
        } catch { /* sin aviso */ }
    }, []);

    useEffect(() => {
        if (skip) return;
        (async () => {
            try {
                const res = await api.get('/watchtime/config');
                if (res.data?.success) apply(res.data.config, res.data.channel ?? '');
            } catch { /* config queda en null: la pantalla avisa y no deja guardar encima */ } finally {
                setLoading(false);
            }
        })();
        loadStatus();
    }, [skip, loadStatus]);

    const set = useCallback(<K extends keyof WatchtimeSettings>(key: K, value: WatchtimeSettings[K]) => {
        setConfig(prev => prev && { ...prev, [key]: value });
    }, []);

    /** null si se guardó. */
    const save = async (): Promise<'empty' | 'milestones' | 'ranks' | 'failed' | null> => {
        if (!config) return 'failed';
        const blank = (s: string) => !s.trim();
        if (blank(config.commandName) || blank(config.customMessage) || (config.useFirstTimeMessage && blank(config.firstTimeMessage))
            || (config.useNotEnoughTimeMessage && blank(config.notEnoughTimeMessage)) || (config.useOfflineMessage && blank(config.offlineMessage))) return 'empty';
        if (milestonesError(config)) return 'milestones';
        if (ranksError(config)) return 'ranks';
        setSaving(true);
        try {
            const res = await api.post('/watchtime/config', config);
            if (!res.data?.success) return 'failed';
            apply(res.data.config, res.data.channel ?? '');
            loadStatus();
            return null;
        } catch {
            return 'failed';
        } finally {
            setSaving(false);
        }
    };

    // Lo guardado, no lo que está en pantalla: la página pública solo existe después de guardar
    const publicOn = !!baseline && !!(JSON.parse(baseline) as WatchtimeSettings).publicRanking;

    return { config, extras, publicOn, status, loading, saving, dirty: !!config && JSON.stringify(config) !== baseline, set, save };
}

export interface TabProps {
    config: WatchtimeSettings;
    extras: WatchtimeExtras;
    set: <K extends keyof WatchtimeSettings>(key: K, value: WatchtimeSettings[K]) => void;
}
