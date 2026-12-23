import { useTranslation } from 'react-i18next';
import { Card, ColorField, Field, Select, Slider, Toggle } from '../../../components/overlay-editor/ui';
import { ShowHideCard } from '../../../components/music-overlay/DesignTabs';
import { THEME_PRESETS } from '../../../components/music-overlay/presets';
import { FONT_FAMILIES, type OverlaySkin, type TextShadow } from '../../../components/sound-overlays/model';
import { Grid2 } from './shared';

/** F8 — Estilo y animaciones de entrada y salida, iguales para los overlays de la biblioteca. */
export function OverlaySkinCards({ skin: d, onChange }: { skin: OverlaySkin; onChange: (p: Partial<OverlaySkin>) => void }) {
    const { t: to } = useTranslation('overlays');
    const { t } = useTranslation('soundlibrary');
    const theme = (p: Partial<OverlaySkin['theme']>) => onChange({ theme: { ...d.theme, ...p } });
    return (
        <>
            <Card title={to('musicOverlay.theme.presetsTitle')} description={to('musicOverlay.theme.presetsDescription')}>
                <div className="grid grid-cols-2 sm:grid-cols-3 lg:grid-cols-4 gap-3">
                    {THEME_PRESETS.map(p => (
                        <button key={p.id} type="button" onClick={() => onChange({ theme: { ...d.theme, ...p.theme }, font: p.font, textColor: p.primary, secondaryColor: p.secondary, textShadow: p.shadow })}
                            className="text-left p-3 rounded-lg border border-ds-border hover:border-ds-accent transition-all">
                            <div className="flex h-8 rounded-lg overflow-hidden mb-2 border border-ds-border/10">
                                {p.swatch.map((c, i) => <span key={i} className="flex-1" style={{ background: c === '#00000000' ? 'repeating-conic-gradient(#e5e7eb 0% 25%, #fff 0% 50%) 50% / 10px 10px' : c }} />)}
                            </div>
                            <p className="text-sm 3xl:text-base font-bold text-ds-text" style={{ fontFamily: `'${p.font}', system-ui` }}>{to(`musicOverlay.theme.presets.${p.id}`)}</p>
                        </button>
                    ))}
                </div>
            </Card>
            <Card title={to('musicOverlay.theme.panelTitle')}>
                <Grid2>
                    <ColorField label={to('musicOverlay.theme.panelBackground')} value={d.theme.panelBackground} onChange={v => theme({ panelBackground: v })} />
                    <ColorField label={to('musicOverlay.theme.panelBorder')} value={d.theme.panelBorderColor} onChange={v => theme({ panelBorderColor: v })} />
                    <Field label={to('musicOverlay.theme.borderWidth')}><Slider value={d.theme.panelBorderWidth} min={0} max={8} onChange={v => theme({ panelBorderWidth: v })} suffix="px" /></Field>
                    <Field label={to('musicOverlay.theme.radius')}><Slider value={d.theme.panelRadius} min={0} max={60} onChange={v => theme({ panelRadius: v })} suffix="px" /></Field>
                    <Field label={to('musicOverlay.theme.blur')} hint={to('musicOverlay.theme.blurHint')}><Slider value={d.theme.panelBlur} min={0} max={30} onChange={v => theme({ panelBlur: v })} suffix="px" /></Field>
                    <ColorField label={to('musicOverlay.theme.accent')} value={d.theme.accent} onChange={v => theme({ accent: v })} />
                    <div className="pt-5"><Toggle checked={d.theme.panelShadow} onChange={v => theme({ panelShadow: v })} label={to('musicOverlay.theme.shadow')} /></div>
                </Grid2>
            </Card>
            <Card title={t('overlays.style.typo')}>
                <Grid2>
                    <Field label={to('musicOverlay.typography.font')}><Select value={d.font} onChange={v => onChange({ font: v })} options={FONT_FAMILIES.map(f => ({ value: f, label: f }))} /></Field>
                    <Field label={t('overlays.style.fontSize')}><Slider value={d.fontSize} min={12} max={60} onChange={v => onChange({ fontSize: v })} suffix="px" /></Field>
                    <ColorField label={t('overlays.style.textColor')} value={d.textColor} onChange={v => onChange({ textColor: v })} />
                    <ColorField label={t('overlays.style.text2Color')} value={d.secondaryColor} onChange={v => onChange({ secondaryColor: v })} />
                    <Field label={to('musicOverlay.typography.shadow')}>
                        <Select<TextShadow> value={d.textShadow} onChange={v => onChange({ textShadow: v })}
                            options={(['none', 'soft', 'strong', 'glow'] as TextShadow[]).map(x => ({ value: x, label: to(`musicOverlay.typography.shadows.${x}`) }))} />
                    </Field>
                </Grid2>
            </Card>
            <ShowHideCard title={to('musicOverlay.animations.enterTitle')} description={t('overlays.style.enterHint')} value={d.enter} onChange={v => onChange({ enter: v })} />
            <ShowHideCard title={to('musicOverlay.animations.exitTitle')} description={t('overlays.style.exitHint')} value={d.exit} onChange={v => onChange({ exit: v })} />
        </>
    );
}
