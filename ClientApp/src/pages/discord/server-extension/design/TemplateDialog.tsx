import { useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Alert, Button, Field, Input, Segmented, Select, Spinner } from '../../../../components/ds';
import Dialog from '../Dialog';
import api from '../../../../services/api';
import Gallery from './Gallery';
import type { Design } from './model';
import MyTemplates, { Failure } from './MyTemplates';
import ProposalPreview from './ProposalPreview';
import { add, build, fits, TEAMS, TEMPLATES, type TemplateId } from './templates';
import { linkCode, useMyTemplates, useTemplatePlan } from './useTemplates';

type From = 'decatron' | 'mine' | 'gallery' | 'link';

/** Elegir una plantilla (de Decatron, propia, de la galería o recibida por enlace) y ver lo que añade antes de añadirlo al borrador. */
export default function TemplateDialog({ design, guildId, settle, code, onAdd, onClose }: { design: Design; guildId: string; settle: () => Promise<number | null>; /** Código de un enlace recibido. */ code?: string | null; onAdd: (d: Design) => void; onClose: () => void }) {
    const { t } = useTranslation('discordmanage');
    const [from, setFrom] = useState<From>(code ? 'link' : 'decatron');
    const [id, setId] = useState<TemplateId>('basic');
    const [teams, setTeams] = useState(TEAMS.start);
    const [picked, setPicked] = useState<number | null>(null);
    const [link, setLink] = useState(code ?? '');
    const mine = useMyTemplates();
    const remote = useTemplatePlan(guildId, settle);
    const { load } = mine, { open, clear } = remote;
    useEffect(() => { load(); }, [load]);
    useEffect(() => { if (code) open({ code }); }, [code, open]);

    const own = useMemo(() => build(design, id, teams, (key, n) => t(`templates.names.${key}`, { n })), [design, id, teams, t]);
    const plan = from === 'decatron' ? own : remote.plan;
    const room = !plan || fits(design, plan);
    const problem = from !== 'decatron' && room ? remote.plan?.problem : null;
    const go = (to: From) => { setFrom(to); setPicked(null); clear(); };
    const received = linkCode(link);
    return (
        <Dialog wide title={t('templates.title')} onClose={onClose} actions={<>
            <Button variant="secondary" onClick={onClose}>{t('design.cancel')}</Button>
            <Button disabled={!plan || !room || !!problem} onClick={() => { if (!plan) return; if (from === 'gallery' && picked) api.post(`/discord/templates/gallery/${picked}/use`).catch(() => { /* solo cuenta usos */ }); onAdd(add(design, plan)); }}>{t('templates.add')}</Button>
        </>}>
            <div className="space-y-5">
                <p className="text-ds-soft">{t('templates.intro')}</p>
                <div className="max-sm:[&>.ds-seg]:grid max-sm:[&>.ds-seg]:grid-cols-2"><Segmented value={from} onChange={x => go(x as From)} items={(['decatron', 'mine', 'gallery', 'link'] as const).map(x => ({ id: x, label: t(`templates.from.${x}`) }))} /></div>
                {from === 'decatron' && <>
                    <div className="grid grid-cols-1 sm:grid-cols-3 gap-3">
                        {TEMPLATES.map(x => (
                            <button key={x} type="button" data-template={x} aria-pressed={id === x} onClick={() => setId(x)}
                                className={`flex flex-col justify-start p-3 rounded-lg border bg-ds-bg text-left ${id === x ? 'border-ds-accent' : 'border-ds-border hover:border-ds-accent'}`}>
                                <span className="block font-semibold text-ds-text">{t(`templates.${x}.name`)}</span>
                                <span className="block mt-1 text-sm text-ds-soft">{t(`templates.${x}.text`)}</span>
                            </button>
                        ))}
                    </div>
                    {id === 'teams' && <Field label={t('templates.teamCount')}><Select value={teams} onChange={e => setTeams(Number(e.target.value))}>
                        {Array.from({ length: TEAMS.max - TEAMS.min + 1 }, (_, i) => i + TEAMS.min).map(n => <option key={n} value={n}>{n}</option>)}
                    </Select></Field>}
                    {id === 'streamer' && <Alert tone="info">{own.roles.some(r => r.permissions === '0') && `${t('templates.streamer.subsNote')} `}{t('templates.streamer.note')}</Alert>}
                </>}
                {from === 'mine' && <MyTemplates mine={mine} picked={picked} onPick={x => { setPicked(x); if (x === null) clear(); else open({ id: x }); }} />}
                {from === 'gallery' && <Gallery picked={picked} onPick={x => { setPicked(x); if (x === null) clear(); else open({ gallery: x }); }} />}
                {from === 'link' && <form className="flex flex-wrap items-end gap-3" onSubmit={e => { e.preventDefault(); if (received) open({ code: received }); }}>
                    <div className="flex-1 min-w-[12rem]"><Field label={t('templates.link.paste')} error={link.trim() && !received ? t('templates.link.bad') : undefined}><Input value={link} data-paste onChange={e => { setLink(e.target.value); clear(); }} /></Field></div>
                    <Button type="submit" variant="secondary" disabled={!received || remote.busy}>{t('templates.link.see')}</Button>
                </form>}
                {from !== 'decatron' && remote.error && <Failure code={remote.error} />}
                {from !== 'decatron' && remote.busy && <div className="flex justify-center py-6"><Spinner /></div>}
                {!room && <Alert tone="danger">{t('templates.full')}</Alert>}
                {problem && <Failure code={problem} />}
                {from !== 'decatron' && remote.plan && <>
                    {from === 'link' && <div data-received><p className="font-semibold text-ds-text break-words">{remote.plan.name}</p>{remote.plan.description && <p className="mt-1 text-sm text-ds-soft break-words">{remote.plan.description}</p>}</div>}
                    {remote.plan.delicate.length > 0 && <Alert tone="warn" title={t('templates.delicate')}>
                        <ul className="list-disc pl-5 space-y-1" data-delicate>{remote.plan.delicate.map(x => <li key={x.name} className="break-words"><span className="font-semibold">{x.name}:</span> {x.permissions.map(p => t(`permissions.${p}`)).join(', ')}</li>)}</ul>
                    </Alert>}
                    {remote.plan.adminRemoved.length > 0 && <Alert tone="info">{t('templates.adminRemoved', { roles: remote.plan.adminRemoved.join(', ') })}</Alert>}
                </>}
                {plan && <ProposalPreview design={design} plan={plan} />}
            </div>
        </Dialog>
    );
}
