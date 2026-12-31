import { useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Alert, Button, Field, Select } from '../../../../components/ds';
import { KIND } from '../ChannelsTab';
import Dialog from '../Dialog';
import { RoleDot } from '../RolesTab';
import type { Design } from './model';
import { add, build, fits, TEAMS, TEMPLATES, type TemplateId } from './templates';

/** Elegir una plantilla y ver lo que añade antes de añadirlo al borrador. */
export default function TemplateDialog({ design, onAdd, onClose }: { design: Design; onAdd: (d: Design) => void; onClose: () => void }) {
    const { t } = useTranslation('discordmanage');
    const [id, setId] = useState<TemplateId>('basic');
    const [teams, setTeams] = useState(TEAMS.start);
    const plan = useMemo(() => build(design, id, teams, (key, n) => t(`templates.names.${key}`, { n })), [design, id, teams, t]);
    const room = fits(design, plan);
    return (
        <Dialog wide title={t('templates.title')} onClose={onClose} actions={<>
            <Button variant="secondary" onClick={onClose}>{t('design.cancel')}</Button>
            <Button disabled={!room} onClick={() => onAdd(add(design, plan))}>{t('templates.add')}</Button>
        </>}>
            <div className="space-y-5">
                <p className="text-ds-soft">{t('templates.intro')}</p>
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
                {!room && <Alert tone="danger">{t('templates.full')}</Alert>}
                {id === 'streamer' && <Alert tone="info">{plan.roles.some(r => r.permissions === '0') && `${t('templates.streamer.subsNote')} `}{t('templates.streamer.note')}</Alert>}
                <div className="grid grid-cols-1 sm:grid-cols-2 gap-5 items-start text-sm" data-preview>
                    <div className="space-y-3">
                        <h4 className="font-semibold text-ds-text">{t('design.kind.channel')}</h4>
                        {plan.categories.map(c => (
                            <div key={c.key}>
                                <p className="font-semibold text-ds-text">{c.name}</p>
                                <ul className="mt-1 space-y-1 text-ds-soft">{c.channels.map(x => { const [Icon, kind] = KIND[x.type] ?? KIND[0]; return <li key={x.key} className="flex items-center gap-2"><Icon className="w-4 h-4 shrink-0" aria-label={t(`channels.kind.${kind}`)} /><span className="break-all">{x.name}</span></li>; })}</ul>
                            </div>
                        ))}
                    </div>
                    <div className="space-y-3">
                        <h4 className="font-semibold text-ds-text">{t('design.kind.role')}</h4>
                        <ul className="space-y-1 text-ds-soft">
                            {plan.roles.map(r => <li key={r.key} className="flex items-center gap-2"><RoleDot color={r.color} />{r.name}</li>)}
                            {plan.reused.map(r => <li key={r.key} className="flex items-center gap-2"><RoleDot color={r.color} />{t('templates.reused', { name: r.name })}</li>)}
                        </ul>
                    </div>
                </div>
            </div>
        </Dialog>
    );
}
