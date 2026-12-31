import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Copy, Download } from 'lucide-react';
import api from '../../../../services/api';
import { Card } from '../../../../components/overlay-editor/ui';
import { errorCode, run, type SeriesEdit } from '../hooks';
import { ConfirmButton, Notice, muted, useDates } from './ui';

/** El complemento publicado: qué servidores hay y para qué Minecraft. El de Paper es un solo archivo para todas. */
const VERSION = '0.3.0';
const SERVERS = {
    paper: { name: 'Paper · Purpur · Spigot', minecraft: null, folder: 'plugins', config: 'plugins/DecatronGate' },
    fabric: { name: 'Fabric', minecraft: ['26.4.1', '1.21.1', '1.20.1'], folder: 'mods', config: 'config' },
    neoforge: { name: 'NeoForge', minecraft: ['26.4.1', '1.21.1'], folder: 'mods', config: 'config' },
    forge: { name: 'Forge', minecraft: ['1.20.1'], folder: 'mods', config: 'config' },
};
type Server = keyof typeof SERVERS;
const link = (file: string) => `https://github.com/decatrondev/decatron-launcher/releases/download/gate-v${VERSION}/decatron-gate-${file}-${VERSION}.jar`;
const FILE = 'decatron-gate.properties';

export default function GateCard({ edit }: { edit: SeriesEdit }) {
    const { t, i18n } = useTranslation('series');
    const dates = useDates();
    const [key, setKey] = useState<string | null>(null);
    const [busy, setBusy] = useState(false);
    const [copied, setCopied] = useState(false);
    const [error, setError] = useState<string | null>(null);
    const s = edit.draft!, gate = edit.gate;
    // Sin elegir: el que ya está conectado o el que pide la serie; sin mods, Paper
    const reported = gate?.loader && (gate.loader in SERVERS ? gate.loader : ['purpur', 'spigot'].includes(gate.loader) ? 'paper' : null);
    const [picked, setPicked] = useState<Server | null>(null);
    const server = picked ?? ((reported ?? (s.loader in SERVERS ? s.loader : s.loader === 'quilt' ? 'fabric' : 'paper')) as Server);
    const { name, minecraft, folder, config } = SERVERS[server];
    const noVersion = !!minecraft && !!s.mcVersion && !minecraft.includes(s.mcVersion);
    // Un servidor de plugins no carga los mods del modpack
    const noMods = server === 'paper' && s.loader !== 'vanilla';
    const otherLoader = server !== 'paper' && s.loader !== 'vanilla' && s.loader !== server;

    const renew = async () => {
        setBusy(true); setError(null); setCopied(false);
        try { const { data } = await api.post(`/series/${s.id}/gate`); setKey(data.key); edit.setGate(data.gate); }
        catch (e) { setError(errorCode(e)); }
        finally { setBusy(false); }
    };
    const remove = async () => {
        const code = await run(() => api.delete(`/series/${s.id}/gate`));
        setError(code);
        if (!code) { setKey(null); edit.setGate(null); }
    };
    const copy = async () => { try { await navigator.clipboard.writeText(key!); setCopied(true); } catch { setCopied(false); } };
    const save = () => {
        const a = document.createElement('a');
        a.href = URL.createObjectURL(new Blob([`key=${key}\nlanguage=${i18n.language.startsWith('en') ? 'en' : 'es'}\n`], { type: 'text/plain' }));
        a.download = FILE;
        a.click();
        URL.revokeObjectURL(a.href);
    };

    return (
        <Card title={t('gate.title')} description={t('gate.desc')}>
            <div className="space-y-5">
                {gate && (gate.connected
                    ? <Notice tone="ok"><p className="font-bold">{t('gate.connected')}</p><p>{t('gate.connectedInfo', { mc: gate.mcVersion ?? '?', version: gate.modVersion ?? '?', online: gate.online })}</p></Notice>
                    : gate.lastSeenAt
                        ? <Notice tone="warn"><p className="font-bold">{t('gate.lost')}</p><p>{t('gate.lostInfo', { when: dates(gate.lastSeenAt) })}</p></Notice>
                        : <Notice tone="info"><p className="font-bold">{t('gate.waiting')}</p><p>{t('gate.waitingInfo')}</p></Notice>)}
                {gate?.connected && gate.mcVersion && s.mcVersion && gate.mcVersion !== s.mcVersion && <Notice tone="warn"><p>{t('gate.otherVersion', { server: gate.mcVersion, series: s.mcVersion })}</p></Notice>}
                {gate?.modVersion === '0.1.0' && <Notice tone="warn"><p>{t('gate.oldMod')}</p></Notice>}

                <div>
                    <h4 className="font-bold text-ds-text text-sm 3xl:text-base">{t('gate.step1')}</h4>
                    <p className={`mt-1 ${muted}`}>{t('gate.pickServer')}</p>
                    <div className="flex flex-wrap gap-2 mt-3" role="group" aria-label={t('gate.pickServer')}>
                        {(Object.keys(SERVERS) as Server[]).map(k => (
                            <button key={k} type="button" aria-pressed={k === server} className={`ds-btn ds-btn--sm ${k === server ? 'ds-btn--primary' : 'ds-btn--secondary'}`} onClick={() => setPicked(k)}>{SERVERS[k].name}</button>
                        ))}
                    </div>
                    <p className={`mt-3 ${muted}`}>{t(server === 'paper' ? 'gate.step1Paper' : 'gate.step1Body', { server: name, folder })}</p>
                    <div className="flex flex-wrap gap-2 mt-3">
                        {(minecraft ?? [null]).map(mc => (
                            <a key={mc ?? server} className={`ds-btn ds-btn--sm ${!mc || mc === s.mcVersion ? 'ds-btn--primary' : 'ds-btn--secondary'}`} href={link(mc ? `${server}-${mc}` : server)}><Download className="w-4 h-4" />{mc ? `${name} · ${mc}` : t('gate.download')}</a>
                        ))}
                    </div>
                    {noVersion && <p className="mt-2 text-xs 3xl:text-sm text-ds-warn">{t('gate.noVersion', { version: s.mcVersion, server: name })}</p>}
                    {noMods && <p className="mt-2 text-xs 3xl:text-sm text-ds-warn">{t('gate.noMods', { loader: t(`loaders.${s.loader}`) })}</p>}
                    {otherLoader && <p className="mt-2 text-xs 3xl:text-sm text-ds-warn">{t('gate.otherLoader', { loader: t(`loaders.${s.loader}`), server: name })}</p>}
                </div>

                <div>
                    <h4 className="font-bold text-ds-text text-sm 3xl:text-base">{t('gate.step2')}</h4>
                    <p className={`mt-1 ${muted}`}>{t('gate.step2Body', { file: `${config}/${FILE}` })}</p>
                    {key && (
                        <div className="mt-3 p-3 border border-ds-border rounded-lg space-y-3">
                            <code className="block break-all text-ds-text text-sm 3xl:text-base">{key}</code>
                            <p className="text-xs 3xl:text-sm text-ds-warn">{t('gate.once')}</p>
                            <div className="flex flex-wrap gap-2">
                                <button type="button" className="ds-btn ds-btn--primary ds-btn--sm" onClick={save}><Download className="w-4 h-4" />{t('gate.saveFile')}</button>
                                <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={copy}><Copy className="w-4 h-4" />{t(copied ? 'gate.copied' : 'gate.copy')}</button>
                            </div>
                        </div>
                    )}
                    <div className="flex flex-wrap items-center gap-3 mt-3">
                        {gate ? (
                            <>
                                {!key && <span className={muted}>{t('gate.current', { hint: gate.keyHint, when: dates(gate.createdAt) })}</span>}
                                <ConfirmButton label={t('gate.renew')} confirm={t('gate.renewYes')} disabled={busy} onConfirm={renew} />
                                <ConfirmButton label={t('gate.remove')} confirm={t('gate.removeYes')} disabled={busy} onConfirm={remove} className="ds-btn ds-btn--ghost ds-btn--sm" />
                            </>
                        ) : <button type="button" className="ds-btn ds-btn--primary ds-btn--sm" disabled={busy} onClick={renew}>{t('gate.create')}</button>}
                    </div>
                    {gate && <p className="mt-2 text-xs 3xl:text-sm text-ds-soft">{t('gate.renewHint')}</p>}
                </div>

                <div>
                    <h4 className="font-bold text-ds-text text-sm 3xl:text-base">{t('gate.step3')}</h4>
                    <p className={`mt-1 ${muted}`}>{t('gate.step3Whitelist')}</p>
                    <p className={`mt-1 ${muted}`}>{t('gate.step3Body')}</p>
                </div>
                {error && <Notice tone="danger">{t(`errors.${error}`, { defaultValue: t('errors.failed') })}</Notice>}
            </div>
        </Card>
    );
}
