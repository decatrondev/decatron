import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Plus } from 'lucide-react';
import api from '../../../services/api';
import { Card, Field, NumberInput, Select, Toggle, inputClass } from '../../../components/overlay-editor/ui';
import type { BoardButton } from './data';
import type { LiveDraft, PointsRule } from './live';
import { Grid2, Notice } from './shared';

export const POINTS_RULES: PointsRule[] = ['manual', 'charge', 'played'];
type OnLimit = 'play' | 'wait' | 'block';

/** Recompensas de Twitch que Decatron puede cobrar o devolver (ids). null = no se pudo saber. */
function useManageable() {
    const [ids, setIds] = useState<string[] | null | undefined>(undefined);
    useEffect(() => {
        let on = true;
        api.get('/sound-library/board/rewards/manageable').then(r => { if (on) setIds(r.data.twitch ?? null); }).catch(() => { if (on) setIds(null); });
        return () => { on = false; };
    }, []);
    return ids;
}

/** Aviso con las recompensas de Twitch cuyos puntos no se pueden cobrar ni devolver desde Decatron. */
function CannotRefund({ titles }: { titles: string[] }) {
    const { t } = useTranslation('soundlibrary');
    return titles.length === 0 ? null : <Notice tone="warn">{t('points.cannot', { list: titles.join(', ') })}</Notice>;
}

/** Qué hacen los canjes con las esperas de cada botón y con los puntos. Ajuste general; cada botón puede tener el suyo. */
export function LiveRewardRules({ d }: { d: LiveDraft }) {
    const { t } = useTranslation('soundlibrary');
    const ids = useManageable();
    const s = d.trigger;
    const mode: OnLimit = !s.rewardsUseLimits ? 'play' : s.rewardsWait ? 'wait' : 'block';
    const [min, setMin] = useState(s.rewardsWaitMaxMin);
    useEffect(() => { setMin(s.rewardsWaitMaxMin); }, [s.rewardsWaitMaxMin]);
    useEffect(() => {
        if (min === s.rewardsWaitMaxMin) return;
        const id = window.setTimeout(() => d.setTrigger({ rewardsWaitMaxMin: min }), 700);
        return () => window.clearTimeout(id);
        // eslint-disable-next-line react-hooks/exhaustive-deps
    }, [min]);
    const buttons = d.profiles.flatMap(p => p.buttons);
    const resolves = s.rewardsPoints !== 'manual' || buttons.some(b => b.points === 'charge' || b.points === 'played');
    const linked = [...new Set(buttons.map(b => b.rewardTwitch).filter((x): x is string => !!x))];
    const cannot = !ids || !resolves ? [] : linked.filter(title => { const r = d.channelRewards.find(x => x.platform === 'twitch' && x.title === title); return !!r?.id && !ids.includes(r.id); });
    return (
        <Card title={t('points.title')} description={t('points.desc')}>
            <div className="space-y-4">
                <Grid2>
                    <Field label={t('points.onLimit')} hint={t(`points.modeHint.${mode}`)}>
                        <Select<OnLimit> value={mode} onChange={v => d.setTrigger({ rewardsUseLimits: v !== 'play', ...(v === 'play' ? {} : { rewardsWait: v === 'wait' }) })}
                            options={(['play', 'wait', 'block'] as OnLimit[]).map(v => ({ value: v, label: t(`points.mode.${v}`) }))} />
                    </Field>
                    <Field label={t('points.points')} hint={t(`points.ruleHint.${s.rewardsPoints}`)}>
                        <Select<PointsRule> value={s.rewardsPoints} onChange={v => d.setTrigger({ rewardsPoints: v })} options={POINTS_RULES.map(v => ({ value: v, label: t(`points.rule.${v}`) }))} />
                    </Field>
                    {mode === 'wait' && <Field label={t('points.waitMax')} hint={t('points.waitMaxHint')}><NumberInput value={min} min={1} max={240} onChange={v => setMin(Math.round(v))} /></Field>}
                </Grid2>
                <CannotRefund titles={cannot} />
                <Toggle checked={s.tipsUseLimits} onChange={v => d.setTrigger({ tipsUseLimits: v })} label={t('req.tipsUseLimits')} hint={t('points.tipsHint')} />
                <p className="text-xs 3xl:text-sm text-ds-soft">{t('points.note')}</p>
            </div>
        </Card>
    );
}

/** La regla propia de un botón («General» = lo de Formas de pedir). */
export function ButtonRewardRules({ b, onChange }: { b: BoardButton; onChange: (p: Partial<BoardButton>) => void }) {
    const { t } = useTranslation('soundlibrary');
    return (
        <Grid2>
            <Field label={t('points.onLimit')}>
                <Select value={b.onLimit} onChange={v => onChange({ onLimit: v })} options={(['general', 'play', 'wait', 'block'] as const).map(v => ({ value: v, label: t(`points.mode.${v}`) }))} />
            </Field>
            <Field label={t('points.points')}>
                <Select value={b.points} onChange={v => onChange({ points: v })} options={(['general', ...POINTS_RULES] as const).map(v => ({ value: v, label: t(`points.rule.${v}`) }))} />
            </Field>
        </Grid2>
    );
}

/** Crea una recompensa desde Decatron (las únicas cuyos puntos se pueden cobrar o devolver) y la deja elegida en el botón. */
export function CreateReward({ d, platform, name, onCreated, onClose }: { d: LiveDraft; platform: 'twitch' | 'kick'; name: string; onCreated: (title: string) => void; onClose: () => void }) {
    const { t } = useTranslation('soundlibrary');
    const [title, setTitle] = useState(name.slice(0, 45));
    const [cost, setCost] = useState(100);
    const [busy, setBusy] = useState(false);
    const [err, setErr] = useState<string | null>(null);
    const create = async () => {
        setBusy(true); setErr(null);
        const e = await d.createReward(platform, title.trim(), cost);
        setBusy(false);
        if (e) setErr(e); else onCreated(title.trim());
    };
    return (
        <div className="p-4 rounded-lg border border-ds-border bg-ds-bg space-y-3">
            <p className="font-bold text-sm 3xl:text-base text-ds-text">{t('points.create.title', { platform: platform === 'kick' ? 'Kick' : 'Twitch' })}</p>
            <Grid2>
                <Field label={t('points.create.name')}><input className={inputClass} maxLength={45} value={title} onChange={e => setTitle(e.target.value)} /></Field>
                <Field label={t('points.create.cost')}><NumberInput value={cost} min={1} max={1000000} onChange={v => setCost(Math.round(v))} /></Field>
            </Grid2>
            <p className="text-xs 3xl:text-sm text-ds-soft">{t('points.create.hint')}</p>
            {err && <Notice tone="danger">{t(`points.create.err.${err}`, { defaultValue: t('points.create.err.error') })}</Notice>}
            <div className="flex gap-2">
                <button type="button" className="ds-btn ds-btn--primary ds-btn--sm" disabled={busy || !title.trim()} onClick={create}><Plus className="w-4 h-4" />{busy ? t('points.create.busy') : t('points.create.go')}</button>
                <button type="button" className="ds-btn ds-btn--ghost ds-btn--sm" onClick={onClose}>{t('common.cancel')}</button>
            </div>
        </div>
    );
}
