import { useEffect, useMemo } from 'react';
import { Link } from 'react-router-dom';
import { Sparkles } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Alert, Button, Field, Spinner, Textarea } from '../../../../components/ds';
import Dialog from '../Dialog';
import type { Design } from './model';
import ProposalPreview from './ProposalPreview';
import { add, fits } from './templates';
import { current, type useProposal } from './useProposal';

/** Pedir a la IA qué añadir, verlo y decidir. Paga quien lo pide con sus créditos. */
export default function AiDialog({ design, ai, onAdd, onClose }: { design: Design; ai: ReturnType<typeof useProposal>; onAdd: (d: Design) => void; onClose: () => void }) {
    const { t, i18n } = useTranslation('discordmanage');
    const { info, busy, load } = ai;
    useEffect(() => { load(); }, [load]);
    const plan = useMemo(() => ai.plan && current(design, ai.plan), [design, ai.plan]);
    const room = !plan || fits(design, plan);
    const n = (v: number) => v.toLocaleString(i18n.language);
    const credits = info?.credits, empty = credits?.balance != null && credits.balance <= 0;
    const canAsk = !!info?.available && !empty && !!ai.text.trim() && !busy;
    return (
        <Dialog wide title={t('ai.title')} onClose={onClose} actions={<>
            {!plan && <Button variant="secondary" onClick={onClose}>{t('design.cancel')}</Button>}
            <Button variant={plan ? 'secondary' : 'primary'} icon={<Sparkles />} loading={busy} disabled={!canAsk} onClick={ai.ask}>{t(plan ? 'ai.again' : 'ai.ask')}</Button>
            {plan && <Button disabled={!room || busy} onClick={() => onAdd(add(design, plan))}>{t('templates.add')}</Button>}
        </>}>
            <div className="space-y-5">
                <p className="text-ds-soft">{t('ai.intro')}</p>
                {ai.error && <Alert tone="danger">{t(`ai.errors.${ai.error}`, { defaultValue: t(`design.errors.${ai.error}`, { defaultValue: t(`errors.${ai.error}`, { defaultValue: t('ai.errors.ai_failed') }) }) })}</Alert>}
                {info && !info.available && <Alert tone="warn">{t('ai.errors.ai_off')}</Alert>}
                {empty && ai.error !== 'no_credits' && <Alert tone="warn">{t('ai.errors.no_credits')}</Alert>}
                {!info && !ai.error && <div className="flex justify-center py-6"><Spinner /></div>}
                {info && <>
                    <Field label={t('ai.label')} hint={`${ai.text.length} / ${info.maxRequest}`}>
                        <Textarea rows={4} maxLength={info.maxRequest} value={ai.text} disabled={busy} placeholder={t('ai.placeholder')} onChange={e => ai.setText(e.target.value)} />
                    </Field>
                    <ul className="list-disc pl-5 space-y-1 text-sm text-ds-soft" data-ai-info>
                        <li>{t('ai.max', { categories: info.limits.categories, channels: info.limits.channels, roles: info.limits.roles })} <Link to="/supporters" target="_blank" className="text-ds-accent underline">{t('ai.plans')}</Link></li>
                        {credits && <li>{t('ai.cost', { low: n(credits.low), high: n(credits.high) })} {credits.balance === null ? t('ai.unlimited') : t('ai.balance', { n: n(credits.balance) })} <Link to="/credits" target="_blank" className="text-ds-accent underline">{t('ai.credits')}</Link></li>}
                        {credits && <li>{t('ai.payer')}</li>}
                        <li>{t('ai.privacy')}</li>
                    </ul>
                </>}
                {busy && <p role="status" className="text-sm text-ds-text">{t('ai.busy')}</p>}
                {plan && !busy && <div className="space-y-4 pt-4 border-t border-ds-border">
                    {!room && <Alert tone="danger">{t('templates.full')}</Alert>}
                    <div className="flex flex-wrap items-center justify-between gap-3">
                        <p className="text-sm text-ds-text">{t('ai.ready')}{plan.charged !== null && ` ${t('ai.charged', { n: n(plan.charged) })}`}</p>
                        <Button size="sm" variant="ghost" onClick={ai.clear}>{t('ai.discard')}</Button>
                    </div>
                    <ProposalPreview design={design} plan={plan} />
                </div>}
            </div>
        </Dialog>
    );
}
