import { SoundOverlayPage } from '../components/sound-overlays/OverlayPage';
import BoardStage from '../components/sound-overlays/BoardStage';
import { mergeBoardDesign, type BoardState } from '../components/sound-overlays/model';

/** Overlay de OBS «Tablero en pantalla» (F8.3): qué sonidos se pueden pedir y cómo, de a páginas. */
export default function SoundBoardOverlay() {
    return (
        <SoundOverlayPage<BoardState> kind="board" waitMs={1200} canvas={s => mergeBoardDesign(s.design).canvas}>
            {(s, t) => <BoardStage state={s} design={mergeBoardDesign(s.design)} t={t} />}
        </SoundOverlayPage>
    );
}
