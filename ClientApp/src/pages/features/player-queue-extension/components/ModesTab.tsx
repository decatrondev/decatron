import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Pencil, Plus, Trash2, X } from 'lucide-react';
import api from '../../../../services/api';
import { Card, Field, NumberInput, Toggle, inputClass } from '../../../../components/overlay-editor/ui';
import type { PlayerQueueCfg } from '../hooks';
import type { QueueMode } from '../types';
import { Notice } from './ui';

interface Props { cfg: PlayerQueueCfg; onResult: (ok: boolean, text: string) => void }

interface Draft { id: number | null; name: string; slots: number; usesRoles: boolean; roles: string[]; asksGameAccount: boolean; game: 'lol' | 'other'; template: boolean }

const MAX_SLOTS = 50;
const MAX_ROLES = 10;

function RolesEditor({ roles, onChange }: { roles: string[]; onChange: (r: string[]) => void }) {
    const { t } = useTranslation('playerqueue');
    const [text, setText] = useState('');
    const add = () => {
        const v = text.trim().toLowerCase().slice(0, 30);
        if (v && !roles.includes(v) && roles.length < MAX_ROLES) onChange([...roles, v]);
        setText('');
    };
    return (
        <div className="space-y-2">
            <div className="flex flex-wrap gap-2">
                {roles.map(r => (
                    <span key={r} className="inline-flex items-center gap-1 px-2 py-1 rounded-lg border border-ds-border bg-ds-bg text-sm 3xl:text-base text-ds-text">
                        {r}
                        <button type="button" aria-label={t('modes.removeRole', { role: r })} onClick={() => onChange(roles.filter(x => x !== r))}><X className="w-3.5 h-3.5 text-ds-soft" /></button>
                    </span>
                ))}
                {roles.length === 0 && <span className="text-sm 3xl:text-base text-ds-soft">{t('modes.noRoles')}</span>}
            </div>
            <div className="flex gap-2">
                <input className={inputClass} value={text} maxLength={30} placeholder={t('modes.rolePlaceholder')}
                    onChange={e => setText(e.target.value)} onKeyDown={e => { if (e.key === 'Enter') { e.preventDefault(); add(); } }} />
                <button type="button" className="ds-btn ds-btn--secondary" disabled={!text.trim() || roles.length >= MAX_ROLES} onClick={add}><Plus className="w-4 h-4" />{t('modes.addRole')}</button>
            </div>
        </div>
    );
}

export default function ModesTab({ cfg, onResult }: Props) {
    const { t } = useTranslation('playerqueue');
    const [draft, setDraft] = useState<Draft | null>(null);
    const [busy, setBusy] = useState(false);
    const [confirmDelete, setConfirmDelete] = useState<number | null>(null);
    const limits = cfg.server!.limits;
    const custom = cfg.modes.filter(m => m.templateKey == null);
    const templates = cfg.modes.filter(m => m.templateKey != null);
    const atLimit = custom.length >= limits.maxCustomModes;

    const edit = (m: QueueMode) => setDraft({ id: m.id, name: m.name, slots: m.slots, usesRoles: m.usesRoles, roles: m.roles, asksGameAccount: m.asksGameAccount, game: m.game, template: m.templateKey != null });
    const create = () => setDraft({ id: null, name: '', slots: 4, usesRoles: false, roles: [], asksGameAccount: false, game: 'other', template: false });

    const errorText = (e?: string) => t(`errors.${e ?? 'failed'}`, { defaultValue: t('errors.failed') });

    const submit = async () => {
        if (!draft) return;
        setBusy(true);
        try {
            const body = { name: draft.name, slots: draft.slots, usesRoles: draft.usesRoles, roles: draft.roles, asksGameAccount: draft.asksGameAccount, game: draft.game };
            if (draft.id == null) await api.post('/player-queue/modes', body);
            else await api.put(`/player-queue/modes/${draft.id}`, body);
            await cfg.refreshModes();
            setDraft(null);
            onResult(true, t('modes.saved'));
        } catch (e: any) {
            onResult(false, errorText(e?.response?.data?.error));
        } finally { setBusy(false); }
    };

    const remove = async (id: number) => {
        setBusy(true);
        try {
            await api.delete(`/player-queue/modes/${id}`);
            await cfg.refreshModes();
            onResult(true, t('modes.deleted'));
        } catch (e: any) {
            onResult(false, errorText(e?.response?.data?.error));
        } finally { setBusy(false); setConfirmDelete(null); }
    };

    const row = (m: QueueMode) => (
        <li key={m.id} className="py-3 flex flex-col sm:flex-row sm:items-center gap-3">
            <div className="min-w-0 flex-1">
                <div className="flex flex-wrap items-center gap-2">
                    <span className="font-bold text-ds-text">{m.name}</span>
                    {m.id === cfg.live?.activeModeId && <span className="text-xs 3xl:text-sm font-bold text-ds-ok">{t('modes.active')}</span>}
                </div>
                <p className="text-xs 3xl:text-sm text-ds-soft">
                    {t('modes.slotsShort', { count: m.slots })}
                    {m.usesRoles ? ` · ${t('modes.rolesList', { roles: m.roles.join(', ') })}` : ''}
                    {m.asksGameAccount ? ` · ${m.game === 'lol' ? t('modes.asksRiot') : t('modes.asksId')}` : ''}
                </p>
            </div>
            <div className="flex items-center gap-2 shrink-0">
                <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => edit(m)}><Pencil className="w-4 h-4" />{t('modes.edit')}</button>
                {m.templateKey == null && (confirmDelete === m.id ? (
                    <>
                        <button type="button" disabled={busy} className="ds-btn ds-btn--danger ds-btn--sm" onClick={() => remove(m.id)}>{t('modes.deleteYes')}</button>
                        <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => setConfirmDelete(null)}>{t('common.cancel')}</button>
                    </>
                ) : (
                    <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm ds-icon-btn" aria-label={t('modes.delete')} title={t('modes.delete')} onClick={() => setConfirmDelete(m.id)}><Trash2 className="w-4 h-4" /></button>
                ))}
            </div>
        </li>
    );

    return (
        <div className="space-y-6">
            {draft && (
                <Card title={draft.id == null ? t('modes.newTitle') : t('modes.editTitle', { name: draft.name })}>
                    <div className="space-y-4">
                        <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
                            <Field label={t('modes.name')}>
                                <input className={inputClass} value={draft.name} maxLength={50} onChange={e => setDraft({ ...draft, name: e.target.value })} />
                            </Field>
                            <Field label={t('modes.slots')} hint={t('modes.slotsHint')}>
                                <NumberInput value={draft.slots} min={1} max={MAX_SLOTS} onChange={v => setDraft({ ...draft, slots: Math.max(1, Math.min(MAX_SLOTS, v)) })} />
                            </Field>
                        </div>
                        {!draft.template && (
                            <Field label={t('modes.game')}>
                                <select className={inputClass} value={draft.game} onChange={e => setDraft({ ...draft, game: e.target.value as 'lol' | 'other' })}>
                                    <option value="other">{t('modes.gameOther')}</option>
                                    <option value="lol">{t('modes.gameLol')}</option>
                                </select>
                            </Field>
                        )}
                        <Toggle checked={draft.asksGameAccount} onChange={v => setDraft({ ...draft, asksGameAccount: v })}
                            label={draft.game === 'lol' ? t('modes.asksRiotLabel') : t('modes.asksIdLabel')} hint={t('modes.asksHint')} />
                        <Toggle checked={draft.usesRoles} onChange={v => setDraft({ ...draft, usesRoles: v, roles: v && draft.roles.length === 0 && draft.game === 'lol' ? [...cfg.server!.lolRoles] : draft.roles })}
                            label={t('modes.usesRoles')} hint={t('modes.usesRolesHint')} />
                        {draft.usesRoles && <RolesEditor roles={draft.roles} onChange={roles => setDraft({ ...draft, roles })} />}
                        {draft.template && <Notice tone="info">{t('modes.templateNote')}</Notice>}
                        <div className="flex flex-wrap gap-2">
                            <button type="button" className="ds-btn ds-btn--primary" disabled={busy || !draft.name.trim() || (draft.usesRoles && draft.roles.length === 0)} onClick={submit}>{t('modes.saveMode')}</button>
                            <button type="button" className="ds-btn ds-btn--secondary" onClick={() => setDraft(null)}>{t('common.cancel')}</button>
                        </div>
                    </div>
                </Card>
            )}

            <Card title={t('modes.customTitle')} description={t('modes.customDesc', { count: custom.length, max: limits.maxCustomModes })}
                actions={<button type="button" className="ds-btn ds-btn--primary ds-btn--sm" disabled={atLimit || !!draft} onClick={create}><Plus className="w-4 h-4" />{t('modes.new')}</button>}>
                {atLimit && <div className="mb-3"><Notice tone="warn">{t('modes.limitReached', { max: limits.maxCustomModes })}</Notice></div>}
                {custom.length === 0 ? <p className="text-sm 3xl:text-base text-ds-soft">{t('modes.customEmpty')}</p> : <ul className="divide-y divide-ds-border">{custom.map(row)}</ul>}
            </Card>

            <Card title={t('modes.templatesTitle')} description={t('modes.templatesDesc')}>
                <ul className="divide-y divide-ds-border">{templates.map(row)}</ul>
            </Card>
        </div>
    );
}
