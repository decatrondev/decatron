import { useTranslation } from 'react-i18next';
import { X } from 'lucide-react';
import MediaGallery from '../../../components/timer/MediaGallery';

/**
 * Elegir una imagen de la galería de la cuenta (la misma de Timer, Event Alerts y Sound Alerts, con la cuota del plan) para una plantilla propia.
 * Devuelve la referencia "media:<id>" y la dirección, para que la vista previa la dibuje antes de guardar.
 */
export function MediaImagePicker({ onPick, onClose }: { onPick: (ref: string, image: { url: string; name: string }) => void; onClose: () => void }) {
    const { t } = useTranslation('promo');
    return (
        <div className="fixed inset-0 z-[100] bg-black/60 flex items-center justify-center p-4" onClick={onClose}>
            <div className="w-full max-w-4xl 3xl:max-w-6xl max-h-[88vh] overflow-y-auto rounded-2xl bg-ds-surface border border-ds-border p-5" onClick={e => e.stopPropagation()} role="dialog" aria-modal="true" aria-label={t('panel.ownTpl.gallery.title')}>
                <div className="flex items-start justify-between gap-3 mb-4">
                    <div>
                        <h3 className="text-lg 3xl:text-xl font-bold text-ds-text">{t('panel.ownTpl.gallery.title')}</h3>
                        <p className="text-sm 3xl:text-base text-ds-soft">{t('panel.ownTpl.gallery.hint')}</p>
                    </div>
                    <button type="button" className="ds-btn ds-btn--ghost ds-btn--sm" aria-label={t('panel.ownTpl.gallery.close')} onClick={onClose}><X className="w-5 h-5" /></button>
                </div>
                <MediaGallery selectedFileType="image,gif" onFileSelect={f => onPick(`media:${f.id}`, { url: f.fileUrl, name: f.originalFileName })} />
            </div>
        </div>
    );
}
