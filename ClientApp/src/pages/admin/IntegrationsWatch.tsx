import { useEffect, useState } from 'react';
import { AlertCircle, CheckCircle2, Loader2 } from 'lucide-react';
import api from '../../services/api';
import IntegrationRequestsAdmin from './IntegrationRequestsAdmin';

// Admin: informe del vigía semanal del catálogo /integraciones (lee report.json que deja
// .dev/tools/integrations_watch.py). El texto de los avisos es el del changelog de Twitch (inglés): solo
// para decidir qué escribir en el catálogo; lo que se publica es siempre texto propio.

interface Finding {
    type: 'new_endpoint' | 'removed_endpoint' | 'new_event' | 'removed_event' | 'new_scope' | 'removed_scope' | 'changelog' | 'catalog_missing';
    key: string; label: string; seenAt: string; date?: string; affects?: string[];
}
interface Report {
    checkedAt: string; baselineRun: boolean; newThisRun: number; errors: string[]; findings: Finding[];
    counts: { endpoints: number; events: number; scopes: number; changelog: number };
}

const TYPE_LABEL: Record<Finding['type'], string> = {
    new_endpoint: 'Endpoint nuevo en Twitch', removed_endpoint: 'Endpoint quitado de Twitch',
    new_event: 'Evento nuevo en Twitch', removed_event: 'Evento quitado de Twitch',
    new_scope: 'Scope nuevo', removed_scope: 'Scope quitado',
    changelog: 'Novedad del changelog', catalog_missing: 'Está en nuestro catálogo y ya no en Twitch',
};

function WatchPanel() {
    const [report, setReport] = useState<Report | null>(null);
    const [state, setState] = useState<'loading' | 'ok' | 'none' | 'error'>('loading');
    const [onlyMine, setOnlyMine] = useState(false);

    useEffect(() => {
        api.get('/admin/integrations-watch')
            .then(r => { setReport(r.data); setState('ok'); })
            .catch(e => setState(e?.response?.status === 404 ? 'none' : 'error'));
    }, []);

    if (state === 'loading') return <div className="p-8"><Loader2 className="w-5 h-5 animate-spin" /></div>;
    if (state === 'none') return <p className="p-8 text-ds-soft">Todavía no hay informe: el vigía no ha corrido.</p>;
    if (state === 'error' || !report) return <p className="p-8 text-ds-danger flex items-center gap-2"><AlertCircle className="w-4 h-4" />No se pudo cargar el informe.</p>;

    const list = report.findings.filter(f => !onlyMine || f.type === 'catalog_missing' || (f.affects?.length ?? 0) > 0);
    const urgent = report.findings.filter(f => f.type === 'catalog_missing');

    return (
        <div>
            <p className="text-sm text-ds-soft">
                Última revisión: {new Date(report.checkedAt).toLocaleString()} · corre solo los lunes a las 05:00 ·
                {' '}leídos {report.counts.endpoints} endpoints, {report.counts.events} eventos, {report.counts.scopes} scopes y {report.counts.changelog} entradas del changelog.
            </p>

            {report.errors.length > 0 && (
                <div className="mt-4 rounded-lg border border-ds-danger p-4 text-sm">
                    <p className="font-semibold flex items-center gap-2"><AlertCircle className="w-4 h-4" />Una página de Twitch no se pudo leer bien (el vigía no puede avisar de cambios ahí):</p>
                    <ul className="list-disc ml-6 mt-2">{report.errors.map(e => <li key={e}>{e}</li>)}</ul>
                </div>
            )}

            {urgent.length > 0 && (
                <div className="mt-4 rounded-lg border border-amber-500 p-4 text-sm">
                    <p className="font-semibold">Revisar ya: {urgent.length} entradas de nuestro catálogo ya no aparecen en Twitch</p>
                    <ul className="list-disc ml-6 mt-2">{urgent.map(f => <li key={f.key}><code>{f.label}</code></li>)}</ul>
                </div>
            )}

            {report.errors.length === 0 && urgent.length === 0 && (
                <p className="mt-4 text-sm flex items-center gap-2 text-emerald-500"><CheckCircle2 className="w-4 h-4" />
                    {report.baselineRun ? 'Línea base fijada: desde ahora avisa de lo nuevo.' : `Sin problemas. ${report.newThisRun} hallazgos nuevos en la última corrida.`}
                </p>
            )}

            <label className="mt-6 flex items-center gap-2 text-sm">
                <input type="checkbox" checked={onlyMine} onChange={e => setOnlyMine(e.target.checked)} />
                Solo lo que toca algo de nuestro catálogo
            </label>

            <ul className="mt-4 divide-y divide-ds-border rounded-xl border border-ds-border">
                {list.length === 0 && <li className="p-4 text-sm text-ds-soft">Sin hallazgos.</li>}
                {list.map(f => (
                    <li key={f.type + f.key} className="p-4 text-sm">
                        <div className="flex flex-wrap items-baseline gap-x-3">
                            <span className="font-semibold">{TYPE_LABEL[f.type]}</span>
                            <span className="text-xs text-ds-soft">{f.date ?? new Date(f.seenAt).toLocaleDateString()}</span>
                        </div>
                        <p className="mt-1 break-words"><code>{f.type === 'changelog' ? '' : f.key}</code>{f.type === 'changelog' ? f.label : ''}</p>
                        {(f.affects?.length ?? 0) > 0 && <p className="mt-1 text-xs text-amber-500">Toca: {f.affects!.join(', ')}</p>}
                    </li>
                ))}
            </ul>
        </div>
    );
}

export default function IntegrationsAdmin() {
    const [tab, setTab] = useState<'requests' | 'watch'>('requests');
    return (
        <div className="p-4 sm:p-8 max-w-5xl 3xl:max-w-7xl mx-auto">
            <h1 className="text-2xl font-bold">Integraciones</h1>
            <div role="tablist" className="mt-4 flex gap-6 border-b border-ds-border">
                {([['requests', 'Pedidos'], ['watch', 'Vigía de Twitch']] as const).map(([k, label]) => (
                    <button key={k} role="tab" type="button" aria-selected={tab === k} onClick={() => setTab(k)}
                        className={`pb-3 text-sm font-semibold border-b-2 -mb-px ${tab === k ? 'border-ds-accent' : 'border-transparent text-ds-soft'}`}>{label}</button>
                ))}
            </div>
            <div className="mt-6">{tab === 'requests' ? <IntegrationRequestsAdmin /> : <WatchPanel />}</div>
        </div>
    );
}
