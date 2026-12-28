import type { Ref, VideoHTMLAttributes } from 'react';
import { alertAnimation } from '../animations';
import type { AlertEffect } from '../types';

interface Props {
    effect: AlertEffect;
    /** Se está yendo: porque terminó la alerta o porque el clip acabó antes. */
    exiting?: boolean;
    /** La animación de la alerta: sin animación, el efecto aparece y se va de golpe; con cualquiera, con un fundido. */
    animation: { type: string; speed: string };
    videoRef?: Ref<HTMLVideoElement>;
    videoProps?: VideoHTMLAttributes<HTMLVideoElement>;
    onImageError?: () => void;
    /** Vista previa: en silencio y en bucle. */
    preview?: boolean;
}

/**
 * Efecto de pantalla completa de un botón: un clip que ocupa toda la fuente de OBS, detrás o delante de la alerta. El mismo componente en
 * OBS y en la vista previa. No se mueve con la alerta: solo se funde.
 */
export default function EffectLayer({ effect, exiting, animation, videoRef, videoProps, onImageError, preview }: Props) {
    const media = { width: '100%', height: '100%', display: 'block', objectFit: effect.fit } as const;
    const cut = animation.type === 'none';
    // «forwards»: ya ido, no vuelve a verse mientras la alerta sigue
    const fade = cut ? 'none' : `${alertAnimation('fade', animation.speed, !exiting)}${exiting ? ' forwards' : ''}`;
    return (
        <div data-testid="effect-layer" data-layer={effect.layer}
            style={{ position: 'absolute', inset: 0, overflow: 'hidden', pointerEvents: 'none', animation: fade, opacity: cut && exiting ? 0 : undefined }}>
            {effect.fileType === 'video' ? (
                <video ref={videoRef} key={effect.fileUrl} src={effect.fileUrl} autoPlay playsInline muted={preview || effect.volume === 0} loop={preview} {...videoProps} style={media} />
            ) : (
                <img src={effect.fileUrl} alt="" onError={onImageError} style={media} />
            )}
        </div>
    );
}
