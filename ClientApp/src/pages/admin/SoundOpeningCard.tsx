import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { DoorOpen } from 'lucide-react';
import { Alert, Badge, Button, Spinner, Switch } from '../../components/ds';
import { ConfigCard } from '../../components/dashboard/config';
import api from '../../services/api';

// Abrir la biblioteca de sonidos a todas las cuentas, o a una sola (SoundOpeningController).

interface Account { ownerId: number; login: string; enabled: boolean; access: 'on' | 'off' | null; migratedAt: string | null; buttons: number; assigned: number }
interface Opening { open: boolean; accounts: Account[] }

export function SoundOpeningCard() {
    const { t } = useTranslation('soundlibrary');
    const [o, setO] = useState<Opening | null>(null);
    const [ask, setAsk] = useState(false);
    const [busy, setBusy] = useState(false);
    const [error, setError] = useState<string | null>(null);
    useEffect(() => { api.get('/admin/sound-library/opening').then(r => setO(r.data)).catch(() => setError(t('admin.loadFailed'))); }, [t]);
    const put = async (path: string, body: object) => {
        setBusy(true); setError(null);
        try { setO((await api.put(`/admin/sound-library/opening${path}`, body)).data); } catch { setError(t('admin.actionFailed')); }
        finally { setBusy(false); setAsk(false); }
    };
    return (
        <ConfigCard icon={<DoorOpen />} title={t('opening.title')} hint={t('opening.hint')}>
            {error && <Alert tone="danger">{error}</Alert>}
            {!o ? !error && <Spinner /> : (
                <div className="space-y-5">
                    <div className="flex items-center gap-3">
                        <Switch checked={o.open} disabled={busy || ask} onChange={() => setAsk(true)} label={t('opening.open')} />
                        <span className="text-sm 3xl:text-base font-bold text-ds-text">{t('opening.open')}</span>
                    </div>
                    <p className="text-sm 3xl:text-base text-ds-soft">{t(o.open ? 'opening.openOn' : 'opening.openOff')}</p>
                    {ask && (
                        <div className="flex flex-wrap items-center gap-2">
                            <span className="text-sm 3xl:text-base text-ds-text">{t(o.open ? 'opening.askClose' : 'opening.askOpen')}</span>
                            <Button size="sm" variant={o.open ? 'danger' : 'primary'} loading={busy} onClick={() => put('', { open: !o.open })}>{t('admin.yes')}</Button>
                            <Button size="sm" variant="secondary" disabled={busy} onClick={() => setAsk(false)}>{t('common.cancel')}</Button>
                        </div>
                    )}
                    <ul className="space-y-2">
                        {o.accounts.map(a => (
                            <li key={a.ownerId} data-account={a.login} className="flex flex-wrap items-center gap-3 p-3 rounded-lg bg-ds-bg border border-ds-border text-sm 3xl:text-base">
                                <span className="font-bold text-ds-text min-w-[8rem] flex-1 truncate">{a.login}</span>
                                <Badge tone={a.enabled ? 'ok' : undefined}>{t(a.enabled ? 'opening.new' : 'opening.old')}</Badge>
                                <span className="text-ds-soft">{t('opening.counts', { buttons: a.buttons, assigned: a.assigned })}</span>
                                <select className="ds-input !w-auto" disabled={busy} aria-label={`${t('opening.access')} ${a.login}`} value={a.access ?? ''} onChange={e => put(`/accounts/${a.ownerId}`, { access: e.target.value || null })}>
                                    <option value="">{t(o.open ? 'opening.autoNew' : 'opening.autoOld')}</option><option value="on">{t('opening.on')}</option><option value="off">{t('opening.off')}</option>
                                </select>
                            </li>
                        ))}
                    </ul>
                </div>
            )}
        </ConfigCard>
    );
}
