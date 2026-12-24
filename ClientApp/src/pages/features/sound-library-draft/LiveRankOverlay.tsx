import { useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import api from '../../../services/api';
import { Card, Field, NumberInput, Select, Toggle, inputClass } from '../../../components/overlay-editor/ui';
import RankStage from '../../../components/sound-overlays/RankStage';
import { RANK_BLOCKS, RANK_PERIODS, RANK_SIZE, defaultRankDesign, demoRank, mergeRankDesign } from '../../../components/sound-overlays/model';
import type { RankDesign, RankPeriod } from '../../../components/sound-overlays/model';
import { LiveOverlayPanel, type OverlayCtx } from './LiveOverlayPanel';
import { Grid2, Notice } from './shared';

interface Form { period: RankPeriod; size: number; split: boolean; countOwn: boolean; countBots: boolean; design: RankDesign }

/** F8.1 — Overlay de OBS «Ranking». */
export function LiveRankOverlay() {
    const { t } = useTranslation('soundlibrary');
    const [demoEmpty, setDemoEmpty] = useState(false);
    return (
        <LiveOverlayPanel<RankDesign, Form>
            kind="rank" path="/overlay/sounds-ranking" blocks={RANK_BLOCKS} defaults={defaultRankDesign}
            parse={s => ({ period: s.period, size: s.size, split: s.split, countOwn: !!s.countOwn, countBots: !!s.countBots, design: mergeRankDesign(s.design) })}
            linkNotice={c => c.form.period === 'stream' && c.status.live === false && <Notice tone="info">{t('overlays.rank.notLive')}</Notice>}
            content={c => <Content {...c} />}
            previewNotice={() => <Toggle checked={demoEmpty} onChange={setDemoEmpty} label={t('overlays.rank.demoEmpty')} />}
            preview={c => <Preview {...c} empty={demoEmpty} />}
        />
    );
}

function Preview({ form: f, both, lang, stageT, empty }: OverlayCtx<Form> & { empty: boolean }) {
    const split = f.split && both;
    const demo = useMemo(() => demoRank({ period: f.period, size: f.size, split }, lang, empty), [f.period, f.size, split, lang, empty]);
    return <RankStage state={demo} design={f.design} t={stageT} forceVisible />;
}

function Content({ form: f, set, both, stageT }: OverlayCtx<Form>) {
    const { t } = useTranslation('soundlibrary');
    const d = f.design;
    // Pedidos del período guardado que no cuentan: explica por qué el ranking puede salir vacío
    const [skipped, setSkipped] = useState({ own: 0, bots: 0 });
    useEffect(() => { api.get('/sound-library/overlays/rank/skipped').then(r => setSkipped({ own: r.data?.own ?? 0, bots: r.data?.bots ?? 0 })).catch(() => { /* sin aviso */ }); }, []);
    const setDesign = (p: Partial<RankDesign>) => set({ design: { ...d, ...p } });
    return (
        <Card title={t('overlays.rank.title')} description={t('overlays.rank.desc')}>
            <div className="space-y-4">
                <Grid2>
                    <Field label={t('overlays.rank.period')} hint={f.period === 'stream' ? t('overlays.rank.streamHint') : undefined}>
                        <Select<RankPeriod> value={f.period} onChange={v => set({ period: v })} options={RANK_PERIODS.map(p => ({ value: p, label: t(`page.rank.p.${p}`) }))} />
                    </Field>
                    <Field label={t('overlays.rank.size')} hint={t('overlays.rank.sizeHint')}><NumberInput value={f.size} {...RANK_SIZE} onChange={v => set({ size: Math.round(v) })} /></Field>
                    <Field label={t('overlays.rank.titleText')}><input className={inputClass} maxLength={80} value={d.titles.title} placeholder={stageT('rankTitle')} onChange={e => setDesign({ titles: { ...d.titles, title: e.target.value } })} /></Field>
                    <Field label={t('overlays.rank.emptyText')}><input className={inputClass} maxLength={80} value={d.titles.empty} placeholder={stageT('rankEmpty')} onChange={e => setDesign({ titles: { ...d.titles, empty: e.target.value } })} /></Field>
                </Grid2>
                <Toggle checked={f.countOwn} onChange={v => set({ countOwn: v })} label={t('rankLive.countOwn')} hint={t('overlays.rank.countOwnHint')} />
                <Toggle checked={f.countBots} onChange={v => set({ countBots: v })} label={t('rankLive.countBots')} hint={t('overlays.rank.countBotsHint')} />
                {!f.countOwn && skipped.own > 0 && <Notice tone="info">{t('overlays.rank.skippedOwn', { count: skipped.own })}</Notice>}
                {!f.countBots && skipped.bots > 0 && <Notice tone="info">{t('overlays.rank.skippedBots', { count: skipped.bots })}</Notice>}
                {both && <Toggle checked={f.split} onChange={v => set({ split: v })} label={t('overlays.rank.split')} hint={t('overlays.rank.splitHint')} />}
                <Toggle checked={d.empty === 'hide'} onChange={v => setDesign({ empty: v ? 'hide' : 'show' })} label={t('overlays.rank.hideEmpty')} />
                {(['period', 'platform', 'count'] as const).map(k => <Toggle key={k} checked={d.show[k]} onChange={v => setDesign({ show: { ...d.show, [k]: v } })} label={t(`overlays.rank.show.${k}`)} />)}
                <Toggle checked={d.animateChanges} onChange={v => setDesign({ animateChanges: v })} label={t('overlays.rank.animate')} hint={t('overlays.rank.animateHint')} />
                <p className="text-xs 3xl:text-sm text-ds-soft">{t('overlays.rank.note')}</p>
            </div>
        </Card>
    );
}
