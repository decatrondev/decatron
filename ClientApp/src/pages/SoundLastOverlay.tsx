import { SoundOverlayPage } from '../components/sound-overlays/OverlayPage';
import LastStage from '../components/sound-overlays/LastStage';
import { mergeLastDesign, type LastState } from '../components/sound-overlays/model';

/** Overlay de OBS «Último sonido» (F8.2): cambia cuando el sonido empieza a sonar. */
export default function SoundLastOverlay() {
    return (
        <SoundOverlayPage<LastState> kind="last" waitMs={80} canvas={s => mergeLastDesign(s.design).canvas}>
            {(s, t, at) => <LastStage state={s} receivedAt={at} design={mergeLastDesign(s.design)} t={t} />}
        </SoundOverlayPage>
    );
}
