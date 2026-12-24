import { useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import { Card, Field, NumberInput, Toggle, inputClass } from '../../../components/overlay-editor/ui';
import BoardStage from '../../../components/sound-overlays/BoardStage';
import { BOARD_BLOCKS, BOARD_COLUMNS, BOARD_PER_PAGE, BOARD_ROTATE, defaultBoardDesign, demoBoard, mergeBoardDesign } from '../../../components/sound-overlays/model';
import type { BoardDesign } from '../../../components/sound-overlays/model';
import { LiveOverlayPanel, type OverlayCtx } from './LiveOverlayPanel';
import { Grid2 } from './shared';

interface Form { perPage: number; rotateS: number; showAdult: boolean; design: BoardDesign }

/** F8.3 — Overlay de OBS «Tablero en pantalla». */
export function LiveBoardOverlay() {
    return (
        <LiveOverlayPanel<BoardDesign, Form>
            kind="board" path="/overlay/sounds-board" blocks={BOARD_BLOCKS} defaults={defaultBoardDesign}
            parse={s => ({ perPage: s.perPage, rotateS: s.rotateS, showAdult: !!s.showAdult, design: mergeBoardDesign(s.design) })}
            content={c => <Content {...c} />}
            preview={c => <Preview {...c} />}
        />
    );
}

function Preview({ form: f, lang, stageT }: OverlayCtx<Form>) {
    const sounds = useMemo(() => demoBoard(f.perPage, lang), [f.perPage, lang]);
    return <BoardStage state={{ found: true, lang, perPage: f.perPage, rotateS: f.rotateS, currency: 'USD', sounds }} design={f.design} t={stageT} forceVisible />;
}

function Content({ form: f, set, stageT }: OverlayCtx<Form>) {
    const { t } = useTranslation('soundlibrary');
    const d = f.design;
    const setDesign = (p: Partial<BoardDesign>) => set({ design: { ...d, ...p } });
    return (
        <Card title={t('overlays.board.title')} description={t('overlays.board.desc')}>
            <div className="space-y-4">
                <Grid2>
                    <Field label={t('overlays.board.perPage')} hint={t('overlays.board.perPageHint')}><NumberInput value={f.perPage} {...BOARD_PER_PAGE} onChange={v => set({ perPage: Math.round(v) })} /></Field>
                    <Field label={t('overlays.board.rotateS')} hint={t('overlays.board.rotateHint')}><NumberInput value={f.rotateS} {...BOARD_ROTATE} onChange={v => set({ rotateS: Math.round(v) })} /></Field>
                    <Field label={t('overlays.board.columns')}><NumberInput value={d.columns} {...BOARD_COLUMNS} onChange={v => setDesign({ columns: Math.round(v) })} /></Field>
                    <Field label={t('overlays.rank.titleText')}><input className={inputClass} maxLength={80} value={d.titleText} placeholder={stageT('boardTitle')} onChange={e => setDesign({ titleText: e.target.value })} /></Field>
                </Grid2>
                <Toggle checked={f.showAdult} onChange={v => set({ showAdult: v })} label={t('overlays.board.adult')} hint={t('overlays.board.adultHint')} />
                {(['image', 'role', 'page'] as const).map(k => <Toggle key={k} checked={d.show[k]} onChange={v => setDesign({ show: { ...d.show, [k]: v } })} label={t(`overlays.board.show.${k}`)} />)}
                <p className="text-xs 3xl:text-sm text-ds-soft">{t('overlays.board.note')}</p>
            </div>
        </Card>
    );
}
