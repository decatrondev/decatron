import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Notice } from './shared';
import type { TabId } from './data';

export const WELCOME_KEY = 'sound-library-welcome';

/** Aviso de la primera vez: qué pasó con lo que ya tenía y qué quedó encendido. Se queda hasta que la persona lo cierra. */
export function Welcome({ go }: { go: (tab: TabId) => void }) {
    const { t } = useTranslation('soundlibrary');
    const [buttons, setButtons] = useState<number | null>(() => { try { const v = localStorage.getItem(WELCOME_KEY); return v === null ? null : Number(v) || 0; } catch { return null; } });
    if (buttons === null) return null;
    const close = () => { try { localStorage.removeItem(WELCOME_KEY); } catch { /* sin storage */ } setButtons(null); };
    return (
        <Notice tone="info">
            <p className="font-black text-ds-text">{t('welcome.title')}</p>
            <ul className="mt-2 list-disc pl-5 space-y-1">
                <li>{buttons > 0 ? t('welcome.moved', { count: buttons }) : t('welcome.empty')}</li>
                {buttons > 0 && <li>{t('welcome.visual')}</li>}
                <li>{t('welcome.obs')}</li>
                <li>{t('welcome.on')}</li>
            </ul>
            <div className="mt-3 flex flex-wrap gap-2">
                <button type="button" className="ds-btn ds-btn--primary ds-btn--sm" onClick={() => { close(); go('board'); }}>{t('welcome.goBoard')}</button>
                <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => go('requests')}>{t('welcome.goRequests')}</button>
                <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={close}>{t('welcome.close')}</button>
            </div>
        </Notice>
    );
}
