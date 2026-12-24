import { SoundOverlayPage } from '../components/sound-overlays/OverlayPage';
import RankStage from '../components/sound-overlays/RankStage';
import { mergeRankDesign, type RankState } from '../components/sound-overlays/model';

/** Overlay de OBS «Ranking» (F8.1). La espera supera la caché de 1 s del servidor. */
export default function SoundRankOverlay() {
    return (
        <SoundOverlayPage<RankState> kind="rank" waitMs={1500} canvas={s => mergeRankDesign(s.design).canvas}>
            {(s, t) => <RankStage state={s} design={mergeRankDesign(s.design)} t={t} />}
        </SoundOverlayPage>
    );
}
