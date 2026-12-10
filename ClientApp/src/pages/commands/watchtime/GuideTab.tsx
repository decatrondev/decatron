import { BookOpen, Info, ListChecks, Terminal } from 'lucide-react';
import { Link } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { Alert } from '../../../components/ds';
import { ConfigCard, hintCls } from '../../../components/dashboard/config';

export default function GuideTab({ commandName }: { commandName: string }) {
    const { t } = useTranslation('watchtime');
    const examples: [string, string][] = [
        [commandName, t('guide.ex1')],
        [`${commandName} top`, t('guide.ex2')],
        [`${commandName} @${t('guide.exUser')}`, t('guide.ex3')],
    ];

    return (
        <div className="grid grid-cols-1 lg:grid-cols-2 gap-6">
            <div className="space-y-6">
                <ConfigCard icon={<BookOpen />} title={t('guide.title')}>
                    <p className="text-sm text-ds-soft">{t('guide.intro')}</p>
                </ConfigCard>
                <ConfigCard icon={<ListChecks />} title={t('guide.stepsTitle')}>
                    <ol className="list-decimal pl-5 space-y-2 text-sm text-ds-text">
                        {[1, 2, 3].map(n => <li key={n}>{t(`guide.step${n}`)}</li>)}
                    </ol>
                </ConfigCard>
                <ConfigCard icon={<Terminal />} title={t('guide.usageTitle')}>
                    <ul className="space-y-2">
                        {examples.map(([cmd, text]) => (
                            <li key={cmd} className="flex flex-wrap items-center gap-3 text-sm">
                                <code className="px-2 py-0.5 bg-ds-bg border border-ds-border rounded text-ds-accent-text font-mono">{cmd}</code>
                                <span className="text-ds-soft">{text}</span>
                            </li>
                        ))}
                    </ul>
                </ConfigCard>
            </div>
            <div className="space-y-6">
                <ConfigCard icon={<Info />} title={t('guide.limitsTitle')}>
                    <div className="space-y-3">
                        <Alert tone="info">{t('guide.limitLive')}</Alert>
                        <Alert tone="warn">{t('guide.limitLurkers')}</Alert>
                        <Alert tone="info">{t('guide.limitExcluded')}</Alert>
                    </div>
                </ConfigCard>
                <ConfigCard icon={<BookOpen />} title={t('guide.tabsTitle')}>
                    <ul className="space-y-2 text-sm">
                        {(['general', 'messages', 'milestones', 'ranks', 'ranking'] as const).map(id => (
                            <li key={id}><span className="font-semibold text-ds-text">{t(`tabs.${id}`)}:</span> <span className="text-ds-soft">{t(`guide.tab.${id}`)}</span></li>
                        ))}
                    </ul>
                    <p className={`${hintCls} mt-4`}>
                        <Link to="/dashboard/docs/commands/watchtime" className="font-bold text-ds-accent-text hover:underline">{t('guide.docs')} →</Link>
                    </p>
                </ConfigCard>
            </div>
        </div>
    );
}
