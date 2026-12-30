import { BookOpen, KeyRound, ListChecks } from 'lucide-react';
import { Link } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { Alert } from '../../../components/ds';
import { ConfigCard } from '../../../components/dashboard/config';

export default function GuideTab() {
    const { t } = useTranslation('discordmanage');
    return (
        <div className="grid grid-cols-1 lg:grid-cols-2 gap-6">
            <div className="space-y-6">
                <ConfigCard icon={<BookOpen />} title={t('guide.title')}><p className="text-sm text-ds-soft">{t('guide.intro')}</p></ConfigCard>
                <ConfigCard icon={<KeyRound />} title={t('guide.whoTitle')}>
                    <ul className="list-disc pl-5 space-y-2 text-sm text-ds-text">{[1, 2, 3].map(n => <li key={n}>{t(`guide.who${n}`)}</li>)}</ul>
                </ConfigCard>
            </div>
            <div className="space-y-6">
                <ConfigCard icon={<ListChecks />} title={t('guide.tabsTitle')}>
                    <ul className="space-y-2 text-sm">
                        {['channels', 'roles', 'members', 'design', 'access'].map(k => (
                            <li key={k}><span className="font-semibold text-ds-text">{t(`tabs.${k}`)}:</span> <span className="text-ds-soft">{t(`guide.tab_${k}`)}</span></li>
                        ))}
                    </ul>
                    <p className="text-xs mt-4"><Link to="/dashboard/docs/discord/server" className="font-bold text-ds-accent-text hover:underline">{t('guide.docs')} →</Link></p>
                </ConfigCard>
                <Alert tone="info">{t('guide.readOnly')}</Alert>
            </div>
        </div>
    );
}
