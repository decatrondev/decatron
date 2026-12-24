import { useContext, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { MonitorPlay, Pause, Play } from 'lucide-react';
import { soundById, type BoardButton } from './data';
import SoundVisual from './SoundVisual';
import { LiveAlertPreview, LiveDesignContext } from './LiveDesign';

/**
 * Vista previa en vivo de la alerta, como el panel derecho del Sound Alerts de hoy: muestra cómo se verá en OBS
 * (visual + texto) y tiene «Probar». En el borrador el texto y el fondo son los de los ajustes generales de ejemplo.
 */
export default function AlertPreview(props: { button: BoardButton; compact?: boolean }) {
    const design = useContext(LiveDesignContext);
    return design ? <LiveAlertPreview design={design} button={props.button} /> : <DraftAlertPreview {...props} />;
}

function DraftAlertPreview({ button, compact }: { button: BoardButton; compact?: boolean }) {
    const { t } = useTranslation('soundlibrary');
    const [playing, setPlaying] = useState(true);
    const [sent, setSent] = useState(false);
    const s = soundById(button.media[0]?.soundId ?? 0);
    const kind = s?.type ?? 'sound';
    const text = (button.custom ? button.animationText : '{usuario} pidió {sonido}').replace('{usuario}', 'mateo_juega').replace('{sonido}', button.name);

    return (
        <div className="space-y-3">
            <div className="relative w-full aspect-video rounded-lg border border-ds-border overflow-hidden"
                style={{ background: 'repeating-conic-gradient(rgb(var(--dc-border)) 0% 25%, rgb(var(--dc-bg)) 0% 50%) 50% / 18px 18px' }}>
                <div className="absolute inset-0 flex flex-col items-center justify-center gap-2 p-4">
                    <div className="w-[38%] aspect-square flex items-center justify-center" style={{ fontSize: compact ? 10 : 14 }}>
                        {kind === 'sound' && button.visual === 'decatron' && <SoundVisual style={button.visualStyle} color={button.visualColor} playing={playing} />}
                        {kind === 'sound' && button.visual === 'own' && (
                            <div className="w-full h-full rounded-lg border-2 border-dashed border-ds-faint flex items-center justify-center text-center text-xs text-ds-soft p-2">{t('visual.ownPlaceholder')}</div>
                        )}
                        {kind !== 'sound' && (
                            <div className="w-full h-full rounded-lg bg-ds-surface/80 border border-ds-border flex items-center justify-center text-xs font-bold uppercase text-ds-soft">{t(`type.${kind}`)}</div>
                        )}
                    </div>
                    {!(kind === 'sound' && button.visual === 'none') ? (
                        <p className="px-3 py-1 rounded-md bg-black/55 text-white font-black text-center" style={{ fontSize: compact ? 13 : 18 }}>{text}</p>
                    ) : (
                        <p className="px-3 py-1 rounded-md bg-black/55 text-white text-xs text-center">{t('visual.noneShown')}</p>
                    )}
                </div>
            </div>
            <div className="flex flex-wrap gap-2">
                <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => setPlaying(p => !p)}>
                    {playing ? <Pause className="w-4 h-4" /> : <Play className="w-4 h-4" />}{playing ? t('preview.pause') : t('preview.play')}
                </button>
                <button type="button" className="ds-btn ds-btn--primary ds-btn--sm" onClick={() => setSent(true)}><MonitorPlay className="w-4 h-4" />{t('preview.test')}</button>
            </div>
            {sent && <p className="text-xs 3xl:text-sm text-ds-ok">{t('board.testSent', { name: button.name })}</p>}
        </div>
    );
}
