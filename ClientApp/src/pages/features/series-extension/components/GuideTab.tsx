import { useTranslation } from 'react-i18next';
import { Card } from '../../../../components/overlay-editor/ui';
import type { SeriesServer } from '../types';
import { Notice, muted } from './ui';

export default function GuideTab({ server, onStart }: { server: SeriesServer; onStart: () => void }) {
    const { t } = useTranslation('series');
    const l = server.limits;
    const list = (keys: string[]) => <ul className={`list-disc pl-5 space-y-1.5 ${muted}`}>{keys.map(k => <li key={k}>{t(`guide.${k}`)}</li>)}</ul>;
    return (
        <div className="space-y-6">
            <Notice tone="warn"><p className="font-bold">{t('guide.pilotTitle')}</p><p>{t('guide.pilotBody')}</p></Notice>
            <Card title={t('guide.title')} description={t('guide.description')}>
                <div className="space-y-6">
                    {[1, 2, 3, 4, 5].map(n => (
                        <div key={n} className="flex gap-4">
                            <span className="w-8 h-8 3xl:w-10 3xl:h-10 shrink-0 rounded-full font-black flex items-center justify-center text-sm 3xl:text-base bg-ds-accent text-ds-on-accent">{n}</span>
                            <div className="min-w-0">
                                <h4 className="font-bold text-ds-text text-sm 3xl:text-base">{t(`guide.step${n}Title`)}</h4>
                                <p className={`mt-1 ${muted}`}>{t(`guide.step${n}Body`)}</p>
                            </div>
                        </div>
                    ))}
                    <button type="button" className="ds-btn ds-btn--primary" onClick={onStart}>{t('guide.start')}</button>
                </div>
            </Card>
            <Card title={t('guide.exampleTitle')}>{list(['example1', 'example2', 'example3'])}</Card>
            <Card title={t('guide.lookTitle')}>{list(['look1', 'look2', 'look3', 'look5', 'look6', 'look7', 'look8', 'look9', 'look4'])}</Card>
            <Card title={t('guide.calendarTitle')}>{list(['calendar1', 'calendar2', 'calendar3', 'calendar4'])}</Card>
            <Card title={t('guide.noticesTitle')}>{list(['notices1', 'notices2', 'notices3', 'notices6', 'notices4', 'notices5'])}</Card>
            <Card title={t('guide.insideTitle')}>{list(['inside1', 'inside2', 'inside3', 'inside4', 'inside5', 'inside6', 'inside7', 'inside9', 'inside8'])}</Card>
            <Card title={t('guide.packTitle')}>{list(['pack1', 'pack2', 'pack3', 'pack4', 'pack5', 'pack6', 'pack7', 'pack8'])}</Card>
            <Card title={t('guide.serverTitle')}>{list(['server1', 'server2', 'server3', 'server4'])}</Card>
            <Card title={t('guide.gateTitle')}>{list(['gate1', 'gate2', 'gate3', 'gate4', 'gate5', 'gate6', 'gate7'])}</Card>
            <Card title={t('guide.entryTitle')}>{list(['entry1', 'entry2', 'entry3', ...(server.hasKick ? ['entryKick'] : [])])}</Card>
            <Card title={t('guide.privacyTitle')}>{list(['privacy1', 'privacy2', 'privacy3', 'privacy4'])}</Card>
            <Card title={t('guide.planTitle')} description={t('guide.planDesc')}>
                <ul className={`space-y-1 ${muted}`}>
                    <li>{t('guide.planPlayers', { max: l.maxPlayers })}</li>
                    <li>{t('guide.planActive', { max: l.maxActive })}</li>
                    <li>{t('guide.planSaved', { max: l.maxSaved })}</li>
                    <li>{t('guide.planSponsors', { max: l.maxSponsors })}</li>
                    <li>{t('guide.planEvents', { max: l.maxEvents })}</li>
                    <li>{t('guide.planPack', { max: l.maxPackMb })}</li>
                </ul>
            </Card>
        </div>
    );
}
