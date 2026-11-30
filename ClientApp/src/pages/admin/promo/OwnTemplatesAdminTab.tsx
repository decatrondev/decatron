import { useCallback, useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Eye, EyeOff, LayoutTemplate } from 'lucide-react';
import { Alert, Badge, Button, Card, Empty, Spinner } from '../../../components/ds';
import { PromoZoom } from '../../../components/promo-overlay/PromoPreview';
import { useBrand } from '../../../brand/BrandContext';
import { errorCodes, promoAdminApi } from './api';
import { errorText, sampleContent, sampleVars } from './shared';
import type { PromoOwnTemplateAdmin, PromoZone } from './types';

/**
 * Plantillas propias de todos los canales (F11b, PLAN.md §14.8). El dueño ve cada diseño con datos de ejemplo y dónde se usa, y oculta las que no cumplen
 * las reglas: mientras está oculta, sus promos y piezas salen con la plantilla del bot y el streamer ve el aviso.
 */
export function OwnTemplatesAdminTab({ zones, notify }: { zones: PromoZone[]; notify: (ok: boolean, text: string) => void }) {
    const { t, i18n } = useTranslation('promo');
    const { resolve } = useBrand();
    const [rows, setRows] = useState<PromoOwnTemplateAdmin[] | null>(null);
    const [media, setMedia] = useState<Record<string, { url: string; name: string }>>({});
    const [failed, setFailed] = useState(false);
    const [busy, setBusy] = useState<number | null>(null);
    const en = i18n.language?.startsWith('en');

    const load = useCallback(async () => {
        try { const r = await promoAdminApi.ownTemplates(); setRows(r.templates); setMedia(r.mediaImages); setFailed(false); }
        catch { setFailed(true); }
    }, []);
    useEffect(() => { load(); }, [load]);

    const resolveImage = useMemo(() => (ref: string | null | undefined) =>
        ref?.startsWith('media:') ? (media[ref] ? { url: media[ref].url } : null) : resolve(ref), [media, resolve]);
    const content = sampleContent(t);
    const vars = sampleVars(t, content.link);
    const zoneName = (key: string) => { const z = zones.find(x => x.key === key); return z ? (en ? z.nameEn : z.nameEs) || key : key; };

    const toggle = async (r: PromoOwnTemplateAdmin) => {
        setBusy(r.id);
        try {
            await promoAdminApi.setOwnTemplateHidden(r.id, !r.hiddenByAdmin);
            await load();
            notify(true, t(r.hiddenByAdmin ? 'admin.ownTemplates.toast.shown' : 'admin.ownTemplates.toast.hidden'));
        } catch (e) { notify(false, errorText(t, errorCodes(e))); }
        finally { setBusy(null); }
    };

    if (failed) return <Alert tone="danger">{t('admin.loadFailed')}</Alert>;
    if (!rows) return <div className="flex justify-center py-10"><Spinner /></div>;

    return (
        <div className="space-y-4">
            <p className="text-sm 3xl:text-base text-ds-soft max-w-3xl">{t('admin.ownTemplates.hint')}</p>
            {rows.length === 0 ? <Empty icon={<LayoutTemplate />} title={t('admin.ownTemplates.empty')} /> : (
                <div className="grid grid-cols-1 xl:grid-cols-2 3xl:grid-cols-3 gap-4">
                    {rows.map(r => (
                        <Card key={r.id}>
                            <div className="space-y-3">
                                <div className="flex items-start justify-between gap-3">
                                    <div className="min-w-0 space-y-1">
                                        <div className="flex flex-wrap items-center gap-2">
                                            <span className="font-semibold text-ds-text truncate">{r.name}</span>
                                            {r.hiddenByAdmin && <Badge tone="danger">{t('admin.ownTemplates.hiddenBadge')}</Badge>}
                                        </div>
                                        <p className="text-xs 3xl:text-sm text-ds-soft">{t('admin.ownTemplates.meta', { login: r.login || `#${r.userId}`, zone: zoneName(r.zone), cards: r.cardsUsing, pieces: r.piecesUsing })}</p>
                                    </div>
                                    <Button size="sm" variant="secondary" loading={busy === r.id} icon={r.hiddenByAdmin ? <Eye /> : <EyeOff />} onClick={() => toggle(r)}>
                                        {t(r.hiddenByAdmin ? 'admin.ownTemplates.show' : 'admin.ownTemplates.hide')}
                                    </Button>
                                </div>
                                <PromoZoom design={r.design} content={content} vars={vars} resolveImage={resolveImage} />
                            </div>
                        </Card>
                    ))}
                </div>
            )}
        </div>
    );
}
