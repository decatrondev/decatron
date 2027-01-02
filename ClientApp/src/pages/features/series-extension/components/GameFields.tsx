import { useTranslation } from 'react-i18next';
import { ArrowDown, ArrowUp, Copy, ImageUp, Plus, Trash2 } from 'lucide-react';
import { Field, NumberInput, Select, Slider, Toggle, inputClass, labelClass } from '../../../../components/overlay-editor/ui';
import { BANNER_FONTS } from '../banner';
import { ANIMS, LIVE, LOGO, MAX_ITEMS, MOVES, PARTICLES, SCENES, STYLES, isFixed, liveBind, sceneLayers, setLive, type GameBackground, type GameDesign, type GameItem, type GamePart, type GameScreen, type Live, type LiveBind, type Words } from '../game/model';
import { Grid2, Notice, area } from './ui';

export function Color({ label, value, onChange }: { label: string; value: string; onChange: (v: string) => void }) {
    return (
        <label className="block">
            <span className={labelClass}>{label}</span>
            <input type="color" aria-label={label} className="w-full h-10 3xl:h-12 p-1 border border-ds-border rounded-lg bg-ds-surface cursor-pointer" value={value} onChange={e => onChange(e.target.value)} />
        </label>
    );
}

/** Un texto en los dos idiomas: cada jugador ve el de su Minecraft. */
function TwoWords({ value, onChange, lines, max }: { value: Words | undefined; onChange: (v: Words) => void; lines?: boolean; max: number }) {
    const { t } = useTranslation('series');
    return (
        <Grid2>
            {(['es', 'en'] as const).map(l => {
                const label = t(`inside.text_${l}`), change = (v: string) => onChange({ ...value, [l]: v });
                return (
                    <Field key={l} label={label}>
                        {lines ? <textarea className={area} rows={2} maxLength={max} aria-label={label} value={value?.[l] ?? ''} onChange={e => change(e.target.value)} />
                            : <input className={inputClass} maxLength={max} aria-label={label} value={value?.[l] ?? ''} onChange={e => change(e.target.value)} />}
                    </Field>
                );
            })}
        </Grid2>
    );
}

interface PartProps {
    part: GamePart; canCopy: boolean; busy: boolean; links: GameItem[]; live: Live;
    patch: (p: Partial<GamePart>) => void; shift: (by: number) => void; remove: () => void; duplicate: () => void; changeImage: () => void;
}

/** Controles de la parte elegida. */
export function PartFields({ part: p, canCopy, busy, links, live, patch, shift, remove, duplicate, changeImage }: PartProps) {
    const { t } = useTranslation('series');
    const letters = p.type === 'text' || p.type === 'button', filled = p.type === 'button' || p.type === 'panel' || p.type === 'social' || p.type === 'bar', fixed = isFixed(p), bound = liveBind(p);
    const items = p.items ?? [], setItem = (i: number, v: Partial<GameItem>) => patch({ items: items.map((x, n) => (n === i ? { ...x, ...v } : x)) });
    return (
        <div className="space-y-4">
            {fixed && <Notice tone="info"><p>{t('inside.fixed')}</p></Notice>}
            {p.type === 'mojang' && <p className="text-xs 3xl:text-sm text-ds-soft">{t('inside.mojang')}</p>}
            {LIVE[p.type] && !fixed && (
                <div className="space-y-3">
                    <Field label={t('inside.shows')}>
                        <Select value={bound ?? 'fixed'} onChange={v => patch(setLive(p, v === 'fixed' ? undefined : v as LiveBind, live))}
                            options={[{ value: 'fixed', label: t(p.type === 'social' ? 'inside.shows_fixedLinks' : 'inside.shows_fixed') }, ...LIVE[p.type]!.map(b => ({ value: b as string, label: t(`inside.shows_${b}`) }))]} />
                    </Field>
                    {bound && <p className="text-xs 3xl:text-sm text-ds-soft">{t(`inside.liveHelp_${bound}`)} {bound !== 'event' && t('inside.liveHelp')}</p>}
                    {bound && !live[bound] && <Notice tone="info"><p>{t(`inside.liveNone_${bound}`)}</p></Notice>}
                </div>
            )}
            {p.type === 'text' && p.bind && !bound && <p className="text-xs 3xl:text-sm text-ds-soft">{t(`inside.bindHelp_${p.bind}`)}</p>}
            {((p.type === 'text' && (!p.bind || bound)) || p.type === 'button') && (
                <div>
                    {bound && <p className={labelClass}>{t('inside.serverNone')}</p>}
                    <TwoWords value={p.text} onChange={text => patch({ text })} lines={p.type === 'text'} max={p.type === 'text' ? 400 : 80} />
                    <p className="text-xs 3xl:text-sm text-ds-soft mt-1">{t('inside.textHint')}</p>
                </div>
            )}
            {p.act === 'music' && <p className="text-xs 3xl:text-sm text-ds-soft">{t('inside.musicButton')}</p>}
            {p.type === 'image' && (p.src === LOGO ? <p className="text-xs 3xl:text-sm text-ds-soft">{t('inside.logoHelp')}</p> : p.frames ? <p className="text-xs 3xl:text-sm text-ds-soft">{t('inside.movie', { n: p.frames })}</p> : null)}
            {p.type === 'image' && <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={busy} onClick={changeImage}><ImageUp className="w-4 h-4" />{t(busy ? 'general.uploading' : 'inside.changeImage')}</button>}
            {letters && (
                <>
                    <Grid2>
                        <Field label={t('look.font')}><Select value={p.font ?? 'Inter'} onChange={font => patch({ font })} options={[...new Set([p.font ?? 'Inter', ...BANNER_FONTS])].map(f => ({ value: f, label: f }))} /></Field>
                        <Field label={t('look.size')} hint={t('look.sizeHint')}><NumberInput value={p.size ?? 36} min={8} max={400} onChange={v => patch({ size: Math.round(v) })} /></Field>
                        <Field label={t('look.align')}><Select value={p.align ?? 'left'} onChange={align => patch({ align })} options={(['left', 'center', 'right'] as const).map(v => ({ value: v, label: t(`look.align_${v}`) }))} /></Field>
                        <Color label={t('inside.letterColor')} value={p.color ?? '#ffffff'} onChange={color => patch({ color })} />
                    </Grid2>
                    <Toggle checked={!!p.bold} onChange={bold => patch({ bold })} label={t('look.bold')} hint={t('look.boldHint')} />
                    {p.type === 'text' && <Toggle checked={p.shadow !== false} onChange={shadow => patch({ shadow })} label={t('look.shadow')} />}
                </>
            )}
            {filled && (
                <Grid2>
                    <Color label={t('inside.fill')} value={p.fill ?? '#0d1224'} onChange={fill => patch({ fill })} />
                    {p.type === 'button' && <Field label={t('inside.style')}><Select value={p.style ?? 'fill'} onChange={style => patch({ style })} options={STYLES.map(v => ({ value: v, label: t(`inside.style_${v}`) }))} /></Field>}
                    {p.type === 'button' && p.style === 'line' && <Color label={t('inside.line')} value={p.line ?? '#ffffff'} onChange={line => patch({ line })} />}
                    {p.type !== 'bar' && (p.type !== 'button' || (p.style ?? 'fill') === 'fill') && <Field label={t('inside.radius')}><Slider value={p.radius ?? 0} min={0} max={60} onChange={radius => patch({ radius })} /></Field>}
                </Grid2>
            )}
            {p.type === 'panel' && (
                <div className="space-y-4">
                    {items.map((it, i) => (
                        <div key={i} className="border border-ds-border rounded-lg p-3 space-y-3" data-testid="panel-line">
                            {bound && <p className={labelClass}>{t(i === 0 ? 'inside.line_head' : bound === 'rules' ? 'inside.line_rules' : bound === 'event' ? (i === 1 ? 'inside.line_event' : 'inside.line_when') : i === 1 ? 'inside.line_title' : 'inside.line_body')}</p>}
                            {(!bound || i === 0) && <TwoWords value={it.text} onChange={text => setItem(i, { text })} lines max={400} />}
                            <Grid2>
                                <Field label={t('look.size')}><NumberInput value={it.size ?? 26} min={8} max={300} onChange={v => setItem(i, { size: Math.round(v) })} /></Field>
                                <Color label={t('inside.letterColor')} value={it.color ?? '#ffffff'} onChange={color => setItem(i, { color })} />
                            </Grid2>
                            <div className="flex flex-wrap items-center justify-between gap-3">
                                <Toggle checked={!!it.bold} onChange={bold => setItem(i, { bold })} label={t('look.bold')} />
                                {!bound && <button type="button" className="ds-btn ds-btn--ghost ds-btn--sm" onClick={() => patch({ items: items.filter((_, n) => n !== i) })}><Trash2 className="w-4 h-4" />{t('inside.removeLine')}</button>}
                            </div>
                        </div>
                    ))}
                    {!bound && <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={items.length >= MAX_ITEMS} onClick={() => patch({ items: [...items, { text: { es: '', en: '' }, size: 26, color: '#d5dbea', bold: false }] })}><Plus className="w-4 h-4" />{t('inside.addLine')}</button>}
                </div>
            )}
            {p.type === 'social' && !bound && (
                <div className="space-y-3">
                    {items.map((it, i) => (
                        <div key={i} className="flex gap-2 items-end" data-testid="social-link">
                            <div className="w-1/3"><Field label={t('inside.linkName')}><input className={inputClass} maxLength={40} aria-label={t('inside.linkName')} value={it.text.es ?? it.text.en ?? ''} onChange={e => setItem(i, { text: { es: e.target.value, en: e.target.value } })} /></Field></div>
                            <div className="flex-1 min-w-0"><Field label={t('inside.linkUrl')}><input className={inputClass} maxLength={200} aria-label={t('inside.linkUrl')} value={it.url ?? ''} onChange={e => setItem(i, { url: e.target.value })} /></Field></div>
                            <button type="button" className="ds-btn ds-btn--ghost ds-icon-btn" aria-label={t('look.removeLayer')} onClick={() => patch({ items: items.filter((_, n) => n !== i) })}><Trash2 className="w-4 h-4" /></button>
                        </div>
                    ))}
                    <div className="flex flex-wrap gap-2">
                        <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={items.length >= MAX_ITEMS} onClick={() => patch({ items: [...items, { text: { es: '', en: '' }, url: 'https://' }] })}><Plus className="w-4 h-4" />{t('inside.addLink')}</button>
                        {links.length > 0 && <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => patch({ items: links })}>{t('inside.useLinks')}</button>}
                    </div>
                </div>
            )}
            {p.type !== 'bar' && p.type !== 'mojang' && <Field label={t('inside.anim')}><Select value={p.anim ?? 'none'} onChange={anim => patch({ anim })} options={ANIMS.map(v => ({ value: v, label: t(`inside.anim_${v}`) }))} /></Field>}
            <div className="flex flex-wrap gap-2">
                <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => shift(1)}><ArrowUp className="w-4 h-4" />{t('look.forward')}</button>
                <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => shift(-1)}><ArrowDown className="w-4 h-4" />{t('look.backward')}</button>
                {canCopy && !fixed && p.type !== 'button' && <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={duplicate}><Copy className="w-4 h-4" />{t('inside.duplicate')}</button>}
                {!fixed && <button type="button" className="ds-btn ds-btn--ghost ds-btn--sm" onClick={remove}><Trash2 className="w-4 h-4" />{t('look.removeLayer')}</button>}
            </div>
        </div>
    );
}

interface BackProps { design: GameDesign; screen: GameScreen; busy: boolean; setOwn: (b: Partial<GameBackground>) => void; setAll: (b: GameBackground) => void; onUpload: () => void }

/** Fondo de la pantalla: el común a todas o uno propio. */
export function BackgroundFields({ design, screen, busy, setOwn, setAll, onUpload }: BackProps) {
    const { t } = useTranslation('series');
    const b = design.screens[screen].background, own = b.layers != null, now = own ? b : design.background, first = now.layers?.[0]?.src ?? '';
    const kind = !first ? 'color' : SCENES.find(s => first.startsWith(s + '-')) ?? 'image';
    const put = (v: GameBackground) => (own ? setOwn(v) : setAll(v));
    if (screen === 'pause') return <div className="space-y-4"><Notice tone="info"><p>{t('inside.pauseBack')}</p></Notice><Field label={t('look.shade')} hint={t('look.shadeHint')}><Slider value={b.shade ?? 0} min={0} max={90} suffix="%" onChange={shade => setOwn({ shade })} /></Field></div>;
    return (
        <div className="space-y-4">
            <Toggle checked={own} onChange={v => setOwn(v ? { color: design.background.color, layers: design.background.layers ?? [] } : { color: undefined, layers: undefined })} label={t('inside.ownBack')} hint={t('inside.ownBackHint')} />
            <Grid2>
                <Field label={t('inside.scene')}>
                    <Select value={kind} onChange={v => { if (v === 'image') onUpload(); else put(v === 'color' ? { color: now.color, layers: [] } : sceneLayers(v as (typeof SCENES)[number])); }}
                        options={[...SCENES.map(s => ({ value: s as string, label: t(`inside.scene_${s}`) })), { value: 'image', label: t('inside.scene_image') }, { value: 'color', label: t('inside.scene_color') }]} />
                </Field>
                {kind === 'image' ? <div className="flex items-end"><button type="button" className="ds-btn ds-btn--secondary" disabled={busy} onClick={onUpload}><ImageUp className="w-4 h-4" />{t(busy ? 'general.uploading' : 'look.changeImage')}</button></div>
                    : <Color label={t('inside.backColor')} value={now.color ?? '#101318'} onChange={color => put({ color, layers: now.layers ?? [] })} />}
                <Field label={t('inside.move')}><Select value={b.move ?? 'none'} onChange={move => setOwn({ move })} options={MOVES.map(v => ({ value: v, label: t(`inside.move_${v}`) }))} /></Field>
                <Field label={t('inside.particles')}><Select value={b.particles ?? 'none'} onChange={particles => setOwn({ particles })} options={PARTICLES.map(v => ({ value: v, label: t(`inside.particles_${v}`) }))} /></Field>
                <Field label={t('look.shade')} hint={t('look.shadeHint')}><Slider value={b.shade ?? 0} min={0} max={90} suffix="%" onChange={shade => setOwn({ shade })} /></Field>
            </Grid2>
        </div>
    );
}
