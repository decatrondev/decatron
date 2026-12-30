import { useTranslation } from 'react-i18next';
import { X, XCircle } from 'lucide-react';

/** Motivo por el que no se pudo vincular un servidor. Se queda hasta que la persona lo cierra. */
export default function LinkErrorAlert({ code, onClose }: { code: string; onClose: () => void }) {
  const { t } = useTranslation('discord');
  return (
    <div role="alert" className="flex items-start gap-3 px-4 py-3 rounded-lg text-sm font-medium bg-ds-danger/10 text-ds-danger">
      <XCircle className="w-4 h-4 mt-0.5 shrink-0" />
      <span className="flex-1">{t(`link.errors.${code}`, { defaultValue: t('link.errors.unexpected') })}</span>
      <button onClick={onClose} aria-label={t('link.dismiss')} className="shrink-0"><X className="w-4 h-4" /></button>
    </div>
  );
}
