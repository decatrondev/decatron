import { useTranslation } from 'react-i18next';
import { Info } from 'lucide-react';

interface Props { guild: { isPrimary?: boolean; primaryChannel?: string | null } | null; }

/** Aviso de solo lectura cuando otro canal es el principal del servidor (el backend rechaza los cambios). */
export default function SecondaryNotice({ guild }: Props) {
  const { t } = useTranslation('discord');
  if (!guild || guild.isPrimary !== false) return null;
  return (
    <div className="flex items-start gap-3 px-4 py-3 mb-6 rounded-lg text-sm bg-ds-warn/10 text-ds-text border border-ds-warn/40">
      <Info className="w-4 h-4 mt-0.5 shrink-0 text-ds-warn" />
      <span>{t('secondaryNotice', { channel: guild.primaryChannel ?? '—' })}</span>
    </div>
  );
}
