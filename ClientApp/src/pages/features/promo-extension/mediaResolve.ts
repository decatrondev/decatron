import { useMemo } from 'react';
import { useBrand } from '../../../brand/BrandContext';
import type { MediaImages } from './types';

/**
 * Resolvedor de imágenes para las plantillas del panel: las "media:<id>" salen de la galería del streamer (lo que manda el catálogo y lo que acaba de
 * elegir), el resto de la biblioteca del dueño. Una imagen borrada de la galería no aparece y el renderer no la dibuja, igual que en OBS.
 */
export function useMediaResolve(media: MediaImages) {
    const { resolve } = useBrand();
    return useMemo(() => (ref: string | null | undefined) => {
        if (ref?.startsWith('media:')) { const m = media[ref]; return m ? { url: m.url, name: m.name, width: 0, height: 0 } : null; }
        return resolve(ref);
    }, [media, resolve]);
}
