import { useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Card, Field, NumberInput, Toggle, inputClass } from '../../../components/overlay-editor/ui';
import LastStage from '../../../components/sound-overlays/LastStage';
import { LAST_BLOCKS, LAST_HIDE, defaultLastDesign, mergeLastDesign } from '../../../components/sound-overlays/model';
import type { LastDesign, LastState } from '../../../components/sound-overlays/model';
import { LiveOverlayPanel, type OverlayCtx } from './LiveOverlayPanel';
import { Grid2 } from './shared';

interface Form { hideAfterS: number; design: LastDesign }
/** Al encender «Esconder después de un rato». */
const HIDE_START = 20;

/** F8.2 — Overlay de OBS «Último sonido». */
export function LiveLastOverlay() {
    const { t } = useTranslation('soundlibrary');
    const [n, setN] = useState(0);
    return (
        <LiveOverlayPanel<LastDesign, Form>
            kind="last" path="/overlay/sounds-last" blocks={LAST_BLOCKS} noRaise={['card']} defaults={defaultLastDesign}
            parse={s => ({ hideAfterS: s.hideAfterS, design: mergeLastDesign(s.design) })}
            content={c => <Content {...c} />}
            previewNotice={() => <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => setN(x => x + 1)}>{t('overlays.last.demoNext')}</button>}
            preview={c => <Preview {...c} n={n} />}
        />
    );
}

function Preview({ form, lang, stageT, n }: OverlayCtx<Form> & { n: number }) {
    const state = useMemo<LastState>(() => {
        const names = lang === 'en' ? ['Applause', 'Bell', 'Drum'] : ['Aplausos', 'Campana', 'Tambor'];
        return { found: true, lang, hideAfterS: 0, sound: { name: names[n % 3], viewer: ['Camila', 'Rodrigo', 'Luna'][n % 3], platform: n % 2 ? 'kick' : 'twitch', startedAt: n + 1, ageMs: 0 } };
    }, [lang, n]);
    return <LastStage state={state} receivedAt={0} design={form.design} t={stageT} forceVisible />;
}

function Content({ form: f, set, stageT }: OverlayCtx<Form>) {
    const { t } = useTranslation('soundlibrary');
    const d = f.design;
    const setDesign = (p: Partial<LastDesign>) => set({ design: { ...d, ...p } });
    return (
        <Card title={t('overlays.last.title')} description={t('overlays.last.desc')}>
            <div className="space-y-4">
                <Toggle checked={f.hideAfterS > 0} onChange={v => set({ hideAfterS: v ? HIDE_START : 0 })} label={t('overlays.last.hide')} hint={t('overlays.last.hideHint')} />
                <Grid2>
                    {f.hideAfterS > 0 && <Field label={t('overlays.last.seconds')}><NumberInput value={f.hideAfterS} min={1} max={LAST_HIDE.max} onChange={v => set({ hideAfterS: Math.round(v) })} /></Field>}
                    <Field label={t('overlays.rank.titleText')}><input className={inputClass} maxLength={80} value={d.titleText} placeholder={stageT('lastTitle')} onChange={e => setDesign({ titleText: e.target.value })} /></Field>
                </Grid2>
                <Toggle checked={d.showPlatform} onChange={v => setDesign({ showPlatform: v })} label={t('overlays.rank.show.platform')} />
                <p className="text-xs 3xl:text-sm text-ds-soft">{t('overlays.last.note')}</p>
            </div>
        </Card>
    );
}
