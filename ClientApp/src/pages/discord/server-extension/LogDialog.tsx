import { useCallback, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Alert, Button, Checkbox, Field, Select, Spinner } from '../../../components/ds';
import api from '../../../services/api';
import Dialog from './Dialog';
import { errorCode, type ServerOverview } from './types';

/** Canal de Discord donde se publican las acciones sobre miembros. */
export default function LogDialog({ data, onClose }: { data: ServerOverview; onClose: () => void }) {
    const { t, i18n } = useTranslation('discordmanage');
    const url = `/discord/server/${data.guild.id}/members/actions/log`;
    const [saved, setSaved] = useState<{ channelId: string; everything: boolean } | null>(null);
    const [channel, setChannel] = useState('');
    const [everything, setEverything] = useState(false);
    const [sure, setSure] = useState(false);
    const [error, setError] = useState('');
    const [ok, setOk] = useState(false);
    const [busy, setBusy] = useState(false);

    const load = useCallback(async () => {
        setError('');
        try { const r = (await api.get(url)).data; const s = { channelId: r.channelId ?? '', everything: r.everything }; setSaved(s); setChannel(s.channelId); setEverything(s.everything); } catch (e) { setError(errorCode(e)); }
    }, [url]);
    useEffect(() => { load(); }, [load]);

    const groups = data.categories.map(g => ({ ...g, channels: g.channels.filter(c => c.type === 0 || c.type === 5) })).filter(g => g.channels.length > 0);
    const picked = groups.flatMap(g => g.channels).find(c => c.id === channel);
    const gone = !!saved?.channelId && channel === saved.channelId && !picked;
    const open = !!picked && !picked.private; // lo ve todo el mundo
    const dirty = !!saved && (channel !== saved.channelId || (channel !== '' && everything !== saved.everything));

    const save = async () => {
        setBusy(true); setError(''); setOk(false);
        try { await api.put(url, { channelId: channel || undefined, everything, confirmPublic: open, lang: i18n.language.slice(0, 2) }); setSaved({ channelId: channel, everything }); setOk(true); setSure(false); } catch (e) { setError(errorCode(e)); }
        setBusy(false);
    };

    return (
        <Dialog title={t('actions.log.title')} onClose={() => { if (!busy) onClose(); }} actions={<>
            <Button variant="secondary" disabled={busy} onClick={onClose}>{t('actions.close')}</Button>
            <Button loading={busy} disabled={busy || !dirty || gone || (open && channel !== saved?.channelId && !sure)} onClick={save}>{t('actions.log.save')}</Button>
        </>}>
            <div className="space-y-4">
                <p className="text-sm text-ds-soft">{t('actions.log.intro')}</p>
                {error && <Alert tone="danger">{t(`actions.errors.${error}`, { defaultValue: t(`errors.${error}`, { defaultValue: t('actions.errors.unexpected') }) })}</Alert>}
                {!saved && (error ? <Button variant="secondary" onClick={load}>{t('retry')}</Button> : <div className="flex justify-center py-10"><Spinner /></div>)}
                {saved && <>
                    {gone && <Alert tone="warn">{t('actions.log.gone')}</Alert>}
                    <Field label={t('actions.log.channel')}>
                        <Select value={channel} onChange={e => { setChannel(e.target.value); setSure(false); setOk(false); }}>
                            <option value="">{t('actions.log.off')}</option>
                            {gone && <option value={channel}>{t('actions.log.unknown')}</option>}
                            {groups.map(g => <optgroup key={g.id ?? 'loose'} label={g.name ?? t('channels.loose')}>{g.channels.map(c => <option key={c.id} value={c.id}>{`# ${c.name}${c.private ? ` (${t('actions.log.private')})` : ''}`}</option>)}</optgroup>)}
                        </Select>
                    </Field>
                    {open && channel !== saved.channelId && <><Alert tone="warn">{t('actions.log.public')}</Alert><Checkbox label={t('actions.log.sure')} checked={sure} onChange={e => setSure(e.target.checked)} /></>}
                    {channel && !gone && <Checkbox label={t('actions.log.everything')} checked={everything} onChange={e => { setEverything(e.target.checked); setOk(false); }} />}
                    {ok && <Alert tone="ok">{t(saved.channelId ? 'actions.log.saved' : 'actions.log.savedOff')}</Alert>}
                </>}
            </div>
        </Dialog>
    );
}
