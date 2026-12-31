import { useEffect, useState } from 'react';
import { ShieldOff } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Alert, Button, Empty, Input, Spinner } from '../../../components/ds';
import api from '../../../services/api';
import Dialog from './Dialog';
import { errorCode, type BanPage, type ServerBan } from './types';

/** Personas vetadas, con buscador. Quitar el veto se confirma en la ventana de la acción. */
export default function BansDialog({ guildId, canEdit, onUnban, onClose }: { guildId: string; canEdit: boolean; onUnban: (b: ServerBan) => void; onClose: () => void }) {
    const { t } = useTranslation('discordmanage');
    const [text, setText] = useState('');
    const [ask, setAsk] = useState({ q: '', page: 1, n: 0 });
    const [list, setList] = useState<BanPage | null>(null);
    const [error, setError] = useState('');
    const [loading, setLoading] = useState(true);

    useEffect(() => {
        const id = window.setTimeout(() => setAsk(a => a.q === text.trim() ? a : { ...a, q: text.trim(), page: 1 }), 350);
        return () => window.clearTimeout(id);
    }, [text]);
    useEffect(() => {
        let live = true;
        setLoading(true); setError('');
        api.get(`/discord/server/${guildId}/bans`, { params: { q: ask.q || undefined, page: ask.page } })
            .then(r => { if (live) setList(r.data); }, e => { if (live) { setList(null); setError(errorCode(e)); } })
            .finally(() => { if (live) setLoading(false); });
        return () => { live = false; };
    }, [guildId, ask]);

    return (
        <Dialog wide title={t('actions.bans')} onClose={onClose}>
            <div className="space-y-4">
                <Input type="search" aria-label={t('members.search')} value={text} maxLength={100} placeholder={t('actions.bansSearch')} onChange={e => setText(e.target.value)} />
                {error && <><Alert tone="danger">{t(`actions.errors.${error}`, { defaultValue: t(`errors.${error}`, { defaultValue: t('actions.errors.unexpected') }) })}</Alert><Button variant="secondary" onClick={() => setAsk(a => ({ ...a, n: a.n + 1 }))}>{t('retry')}</Button></>}
                {!list && loading && <div className="flex justify-center py-10"><Spinner /></div>}
                {list?.partial && <Alert tone="info">{t('actions.bansPartial')}</Alert>}
                {list && list.total === 0 && <Empty icon={<ShieldOff />} title={t(ask.q ? 'members.none' : 'actions.noBans')} />}
                {list && list.total > 0 && <div aria-busy={loading} className={loading ? 'opacity-60' : undefined}>
                    <p className="text-sm text-ds-soft mb-3">{t('members.found', { count: list.total })}</p>
                    <ul className="space-y-1.5">{list.items.map(b => (
                        <li key={b.id} data-ban={b.id} className="flex flex-wrap items-center gap-3 px-3 py-2.5 rounded-lg bg-ds-bg border border-ds-border">
                            <img src={b.avatar} alt="" loading="lazy" className="w-10 h-10 rounded-full shrink-0 bg-ds-raised" />
                            <span className="min-w-0 flex-1 basis-40"><span className="block font-semibold text-sm text-ds-text break-words">{b.name}</span><span className="block text-xs text-ds-soft break-words">@{b.username}{b.reason && ` · ${t('actions.because', { reason: b.reason })}`}</span></span>
                            {canEdit && <Button size="sm" variant="secondary" onClick={() => onUnban(b)}>{t('actions.unban')}</Button>}
                        </li>))}</ul>
                    {list.pages > 1 && <div className="flex items-center justify-center gap-4 mt-5">
                        <Button variant="secondary" size="sm" disabled={list.page <= 1 || loading} onClick={() => setAsk(a => ({ ...a, page: list.page - 1 }))}>{t('members.prev')}</Button>
                        <span className="text-sm text-ds-soft">{t('members.page', { page: list.page, pages: list.pages })}</span>
                        <Button variant="secondary" size="sm" disabled={list.page >= list.pages || loading} onClick={() => setAsk(a => ({ ...a, page: list.page + 1 }))}>{t('members.next')}</Button>
                    </div>}
                </div>}
            </div>
        </Dialog>
    );
}
