import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Play, Plus, Save, Trash2, Undo2 } from 'lucide-react';
import api from '../../../../services/api';
import OverlayCanvasEditor, { type EditorElement, type Rect } from '../../../../components/overlay-editor/OverlayCanvasEditor';
import { Card, Field, Select, Toggle, inputClass, labelClass } from '../../../../components/overlay-editor/ui';
import { MORE, prepare, type GameEnv } from '../game/draw';
import { ACTS, GAME, LOGO, MAX_MB, MAX_PARTS, SCREENS, TEMPLATES, inside, isFixed, live, liveBind, lookWorks, newButton, newId, newImage, newPanel, newSocial, newText, seriesLinks, takeScreen, template, withMusic, type GameBackground, type GameDesign, type GamePart, type GameScreen, type TemplateId } from '../game/model';
import { run, type SeriesEdit } from '../hooks';
import { BackgroundFields, PartFields } from './GameFields';
import { MusicCard } from './MusicCard';
import { GameCanvas, GamePlay } from './GameCanvas';
import { ConfirmButton, Notice, muted } from './ui';

interface OwnTemplate { id: number; name: string }
type Upload = { to: 'new' } | { to: 'background' } | { to: 'part'; id: string };
const KEEP = 60;

/** «Dentro de Minecraft»: las pantallas del juego con el aspecto de la serie. Se guarda con el botón «Guardar». */
export default function GameLookTab({ edit, onDone }: { edit: SeriesEdit; onDone: (code: string | null, ok?: string) => void }) {
    const { t, i18n } = useTranslation('series');
    const s = edit.draft!, design = s.gameLook, { set } = edit;
    const [screen, setScreen] = useState<GameScreen>('menu');
    const [lang, setLang] = useState<'es' | 'en'>(i18n.language.startsWith('en') ? 'en' : 'es');
    const [selected, setSelected] = useState('');
    const [playing, setPlaying] = useState(false);
    const [busy, setBusy] = useState(false);
    const [own, setOwnList] = useState<OwnTemplate[]>([]);
    const [name, setName] = useState('');
    const [from, setFrom] = useState('cine');
    const [info, setInfo] = useState<{ mb: Record<GameScreen, number>; missing: string[] } | null>(null);
    const file = useRef<HTMLInputElement>(null);
    const target = useRef<Upload>({ to: 'new' });
    const [now, setNow] = useState(Date.now);
    useEffect(() => { const h = window.setInterval(() => setNow(Date.now()), 30000); return () => window.clearInterval(h); }, []);
    // La puerta se vuelve a pedir cada 20 segundos: si no cambió nada, no se empieza a dibujar de nuevo
    const data = JSON.stringify(live(s, edit.news, edit.gate, edit.events, now));
    const env = useMemo<GameEnv>(() => ({ live: JSON.parse(data), seriesId: s.id, name: s.name || 'Minecraft', logoUrl: s.logoUrl, version: s.mcVersion || '26.4.1', lang }), [s.id, s.name, s.logoUrl, s.mcVersion, lang, data]);

    // Se parte siempre del diseño más reciente: arrastrar cambia muchas veces por segundo y cuenta como un solo paso de «Deshacer»
    const latest = useRef(design);
    latest.current = design;
    const past = useRef<(GameDesign | null)[]>([]);
    const touched = useRef(0);
    const [steps, setSteps] = useState(0);
    const put = useCallback((d: GameDesign | null) => {
        const now = Date.now();
        if (now - touched.current > 600) { past.current = [...past.current, latest.current].slice(-KEEP); setSteps(past.current.length); }
        touched.current = now;
        latest.current = d;
        set({ gameLook: d });
    }, [set]);
    const undo = () => {
        if (!past.current.length) return;
        const d = past.current.pop()!;
        setSteps(past.current.length);
        touched.current = 0;
        latest.current = d;
        set({ gameLook: d });
    };
    /** Cambios que no se juntan con el anterior (agregar, quitar, plantilla). */
    const step = () => { touched.current = 0; };
    const parts = useCallback((fn: (p: GamePart[]) => GamePart[]) => {
        const d = latest.current;
        if (d) put({ ...d, screens: { ...d.screens, [screen]: { ...d.screens[screen], parts: fn(d.screens[screen].parts) } } });
    }, [put, screen]);
    const patch = useCallback((id: string, p: Partial<GamePart>) => parts(l => l.map(x => (x.id === id ? { ...x, ...p } : x))), [parts]);
    const onRect = useCallback((id: string, r: Partial<Rect>) => parts(l => l.map(x => (x.id === id ? inside({ ...x, x: r.x ?? x.x, y: r.y ?? x.y, w: r.width ?? x.w, h: r.height ?? x.h }) : x))), [parts]);
    const setOwnBack = (b: Partial<GameBackground>) => { const d = latest.current; if (d) put({ ...d, screens: { ...d.screens, [screen]: { ...d.screens[screen], background: { ...d.screens[screen].background, ...b } } } }); };
    const setAllBack = (b: GameBackground) => { const d = latest.current; if (d) put({ ...d, background: { color: b.color, layers: b.layers } }); };
    const add = (p: GamePart) => { step(); parts(l => [...l, p]); step(); setSelected(p.id); };

    useEffect(() => {
        if (!design) { setInfo(null); return; }
        let alive = true;
        const id = window.setTimeout(() => prepare(design, env).then(r => { if (alive) setInfo(r); }), 250);
        return () => { alive = false; window.clearTimeout(id); };
    }, [design, env]);
    useEffect(() => { api.get('/series/game-templates').then(({ data }) => setOwnList(data.templates)).catch(() => { /* sin plantillas propias se sigue pudiendo editar */ }); }, []);

    const act = async (work: () => Promise<void>, ok?: string) => {
        setBusy(true);
        const code = await run(work);
        setBusy(false);
        if (code || ok) onDone(code, ok);
    };
    const load = async (id: string): Promise<GameDesign> => {
        if ((TEMPLATES as readonly string[]).includes(id)) return template(id as TemplateId);
        const { data } = await api.post(`/series/${s.id}/game-templates/${id}/use`);
        return data.design;
    };
    const start = (id: string) => act(async () => { const d = await load(id); step(); put(withMusic({ ...d, enabled: latest.current?.enabled ?? true }, d.music ?? latest.current?.music)); step(); setSelected(''); });
    const restore = () => act(async () => { const d = await load(from); if (latest.current) { step(); put(withMusic(takeScreen(latest.current, d, screen), latest.current.music)); step(); setSelected(''); } });
    const saveTemplate = () => act(async () => {
        const { data } = await api.post(`/series/${s.id}/game-templates`, { name, design: latest.current });
        setOwnList(data.templates);
        setName('');
    }, 'inside.templateSaved');
    const removeTemplate = (id: number) => act(async () => { setOwnList((await api.delete(`/series/game-templates/${id}`)).data.templates); if (from === String(id)) setFrom('cine'); }, 'inside.templateDeleted');

    const pick = (to: Upload) => { target.current = to; file.current?.click(); };
    const upload = (f: File) => act(async () => {
        const to = target.current, form = new FormData();
        form.append('file', f);
        form.append('background', String(to.to === 'background'));
        const { data } = await api.post(`/series/${s.id}/game-look/images`, form, { headers: { 'Content-Type': 'multipart/form-data' } });
        const movie = { frames: data.frames > 1 ? data.frames : undefined, columns: data.frames > 1 ? data.columns : undefined, frameMs: data.frames > 1 ? data.frameMs : undefined };
        if (to.to === 'background') {
            // Un poco más grande que la pantalla: así también se puede mover con el ratón
            const back = { color: '#101318', layers: [{ src: data.src, x: -64, y: -36, w: 2048, h: 1152, depth: 40 }] };
            if (latest.current?.screens[screen].background.layers) setOwnBack(back); else setAllBack(back);
        } else if (to.to === 'new') add(newImage(data.src, data.width, data.height, movie));
        else parts(l => l.map(p => (p.id === to.id ? inside({ ...p, src: data.src, ...movie, h: p.w * data.height / data.width }) : p)));
    });

    const works = lookWorks(s);
    const where = <Notice tone={works ? 'info' : 'warn'}><p>{t(works ? 'inside.where' : 'inside.whereNot')}</p></Notice>;
    const templateName = (id: string) => ((TEMPLATES as readonly string[]).includes(id) ? t(`inside.template_${id}`) : own.find(o => String(o.id) === id)?.name ?? '');
    const all = [...TEMPLATES, ...own.map(o => String(o.id))];
    const templates = (
        <div className="space-y-4">
            <div className="flex flex-wrap gap-2">
                {TEMPLATES.map(id => (design
                    ? <ConfirmButton key={id} disabled={busy} label={templateName(id)} confirm={t('inside.templateConfirm')} onConfirm={() => start(id)} />
                    : <button key={id} type="button" disabled={busy} className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => start(id)}>{templateName(id)}</button>))}
            </div>
            {own.length > 0 && (
                <div>
                    <p className={labelClass}>{t('inside.ownTemplates')}</p>
                    <ul className="space-y-2">
                        {own.map(o => (
                            <li key={o.id} className="flex flex-wrap items-center gap-2" data-testid="own-template">
                                <span className="text-sm 3xl:text-base text-ds-text font-semibold break-words min-w-0 flex-1">{o.name}</span>
                                {design ? <ConfirmButton disabled={busy} label={t('inside.use')} confirm={t('inside.templateConfirm')} onConfirm={() => start(String(o.id))} />
                                    : <button type="button" disabled={busy} className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => start(String(o.id))}>{t('inside.use')}</button>}
                                <ConfirmButton disabled={busy} label={<><Trash2 className="w-4 h-4" />{t('news.delete')}</>} confirm={t('news.deleteConfirm')} onConfirm={() => removeTemplate(o.id)} />
                            </li>
                        ))}
                    </ul>
                </div>
            )}
        </div>
    );

    if (!design) {
        return (
            <Card title={t('inside.title')} description={t('inside.desc')}>
                <div className="space-y-4">
                    {where}
                    <Notice tone="info"><p>{t('inside.none')}</p></Notice>
                    <p className={labelClass}>{t('look.start')}</p>
                    {templates}
                </div>
            </Card>
        );
    }

    const page = design.screens[screen], full = page.parts.length >= MAX_PARTS;
    const label = (p: GamePart) => {
        const b = liveBind(p);
        if (b) return t(`inside.shows_${b}`);
        if (p.bind) return t(`inside.bind_${p.bind}`);
        if (p.type === 'image') return p.src === LOGO ? t('inside.logo') : t(p.frames ? 'inside.part_movie' : 'inside.part_image');
        const w = p.type === 'text' || p.type === 'button' ? (p.text?.[lang] || p.text?.en || p.text?.es || '').replaceAll('{name}', env.name).replaceAll('{NAME}', env.name.toUpperCase()).split('\n')[0].slice(0, 40) : '';
        return w || t(p.type === 'button' ? `inside.act_${p.act}` : `inside.part_${p.type}`);
    };
    const elements: EditorElement[] = page.parts.map((p, i) => ({ id: p.id, label: label(p), enabled: p.on !== false, toggleable: !isFixed(p), x: p.x, y: p.y, width: p.w, height: p.h, zIndex: p.w * p.h > 900000 ? 5 : 10 + Math.min(i, 35) }));
    const shift = (id: string, by: number) => { step(); parts(l => { const n = [...l], i = n.findIndex(p => p.id === id), j = i + by; if (i < 0 || j < 0 || j >= n.length) return l; [n[i], n[j]] = [n[j], n[i]]; return n; }); };
    const acts = ACTS[screen].filter(a => a !== 'music' && !page.parts.some(p => p.act === a));
    const extra = (id: string) => {
        const p = page.parts.find(x => x.id === id);
        return p ? <PartFields part={p} canCopy={!full} busy={busy} links={seriesLinks(s)} live={env.live} patch={v => patch(id, v)} shift={by => shift(id, by)} changeImage={() => pick({ to: 'part', id })}
            remove={() => { step(); parts(l => l.filter(x => x.id !== id)); step(); }} duplicate={() => add(inside({ ...p, id: newId(), x: p.x + 40, y: p.y + 40 }))} /> : null;
    };
    const mb = info?.mb[screen] ?? 0, heavy = SCREENS.filter(x => (info?.mb[x] ?? 0) > MAX_MB);
    const covered = (screen === 'menu' || screen === 'pause') && page.parts.some(p => p.on !== false && p.x < MORE.x + MORE.w && p.x + p.w > MORE.x && p.y < MORE.y + MORE.h && p.y + p.h > MORE.y);

    return (
        <div className="space-y-6">
            <input ref={file} type="file" accept="image/png,image/jpeg,image/webp,image/gif" className="hidden" data-testid="game-file" onChange={e => { const f = e.target.files?.[0]; e.target.value = ''; if (f) upload(f); }} />
            {where}
            <div className="bg-ds-surface rounded-lg border border-ds-border p-4 flex flex-wrap items-center justify-between gap-3">
                <div className="flex flex-wrap gap-2" role="tablist" aria-label={t('inside.screens')}>
                    {SCREENS.map(x => <button key={x} type="button" role="tab" aria-selected={x === screen} className={`ds-btn ds-btn--sm whitespace-nowrap ${x === screen ? 'ds-btn--primary' : 'ds-btn--secondary'}`} onClick={() => { setScreen(x); setSelected(''); step(); }}>{t(`inside.screen_${x}`)}</button>)}
                </div>
                <div className="flex flex-wrap gap-2">
                    <div className="w-32"><Select value={lang} onChange={v => setLang(v as 'es' | 'en')} options={[{ value: 'es', label: 'Español' }, { value: 'en', label: 'English' }]} /></div>
                    <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={!steps} onClick={undo}><Undo2 className="w-4 h-4" />{t('inside.undo')}</button>
                    <button type="button" aria-pressed={playing} className={`ds-btn ds-btn--sm ${playing ? 'ds-btn--primary' : 'ds-btn--secondary'}`} onClick={() => setPlaying(p => !p)}><Play className="w-4 h-4" />{t(playing ? 'inside.edit' : 'inside.play')}</button>
                </div>
            </div>

            {info && info.missing.length > 0 && <Notice tone="danger"><p>{t('inside.missing')}</p></Notice>}
            {heavy.length > 0 && <Notice tone="danger"><p>{t('inside.heavy', { screens: heavy.map(x => t(`inside.screen_${x}`)).join(', '), max: MAX_MB })}</p></Notice>}
            {!s.logoUrl && page.parts.some(p => p.src === LOGO && p.on !== false) && <Notice tone="info"><p>{t('inside.noLogo')}</p></Notice>}
            {covered && <Notice tone="warn"><p>{t('inside.covered')}</p></Notice>}

            {playing && <Card title={t(`inside.screen_${screen}`)}><GamePlay design={design} screen={screen} env={env} onGo={setScreen} /></Card>}
            {!playing && (
                <>
                    {/* Arrastrar con precisión pide una pantalla más ancha: en el teléfono se avisa y se ve el resultado. */}
                    <div className="md:hidden space-y-4"><Notice tone="info"><p>{t('inside.phone')}</p></Notice><Card title={t(`inside.screen_${screen}`)}><GamePlay design={design} screen={screen} env={env} onGo={setScreen} /></Card></div>
                    <div className="hidden md:block overflow-x-clip">
                        <OverlayCanvasEditor
                            key={screen} canvas={GAME} elements={elements} selectedId={selected} onRectChange={onRect} onToggle={(id, on) => { step(); patch(id, { on: on ? undefined : false }); }}
                            noRaise={page.parts.filter(p => p.w * p.h > 900000).map(p => p.id)} title={t(`inside.screen_${screen}`)} description={t(`inside.when_${screen}`)} selectedExtra={extra}
                            layersActions={(
                                <div className="flex flex-wrap gap-2 justify-end">
                                    <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={full} onClick={() => add(newText('Texto nuevo', 'New text'))}><Plus className="w-4 h-4" />{t('inside.part_text')}</button>
                                    <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={full || busy} onClick={() => pick({ to: 'new' })}><Plus className="w-4 h-4" />{t(busy ? 'general.uploading' : 'inside.addImage')}</button>
                                    {!page.parts.some(p => p.src === LOGO) && <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={full} onClick={() => add(newImage(LOGO, 512, 512))}><Plus className="w-4 h-4" />{t('inside.logo')}</button>}
                                    <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={full} onClick={() => add(newPanel('Título', 'Title'))}><Plus className="w-4 h-4" />{t('inside.part_panel')}</button>
                                    {(screen === 'menu' || screen === 'pause' || screen === 'disconnected') && !page.parts.some(p => p.type === 'social') && <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={full} onClick={() => add(newSocial())}><Plus className="w-4 h-4" />{t('inside.part_social')}</button>}
                                    {acts.map(a => <button key={a} type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={full} onClick={() => add(newButton(page, a))}><Plus className="w-4 h-4" />{t('inside.addButton', { name: t(`inside.act_${a}`) })}</button>)}
                                </div>
                            )}
                        >
                            <GameCanvas design={design} screen={screen} env={env} />
                        </OverlayCanvasEditor>
                    </div>
                </>
            )}

            <div className="grid grid-cols-1 xl:grid-cols-2 gap-6 items-start">
                <Card title={t('look.background')} description={t('inside.backDesc')}><BackgroundFields design={design} screen={screen} busy={busy} setOwn={setOwnBack} setAll={setAllBack} onUpload={() => pick({ to: 'background' })} /></Card>
                <div className="space-y-6">
                    <MusicCard design={design} seriesId={s.id} busy={busy} act={act} change={m => { const d = latest.current; if (d) put(withMusic(d, m)); }} />
                    <Card title={t('inside.weight')} description={t('inside.weightDesc', { max: MAX_MB })}>
                        <div className="h-2.5 rounded-full bg-ds-bg overflow-hidden" role="meter" aria-valuemin={0} aria-valuemax={MAX_MB} aria-valuenow={Math.round(mb)} aria-label={t('inside.weight')}><div className={`h-full ${mb > MAX_MB ? 'bg-ds-danger' : mb > MAX_MB * 0.7 ? 'bg-ds-warn' : 'bg-ds-accent'}`} style={{ width: `${Math.min(100, mb / MAX_MB * 100)}%` }} /></div>
                        <p className={`mt-2 ${muted}`}>{t('inside.weightNow', { mb: mb.toLocaleString(i18n.language, { maximumFractionDigits: mb < 10 ? 1 : 0 }), max: MAX_MB })} {t(mb > MAX_MB ? 'inside.weightOver' : mb > MAX_MB * 0.7 ? 'inside.weightNear' : 'inside.weightOk')}</p>
                    </Card>
                    <Card title={t('inside.restore')} description={t('inside.restoreDesc')}>
                        <div className="flex flex-wrap items-end gap-2">
                            <div className="w-full sm:w-64"><Select value={from} onChange={setFrom} options={all.map(id => ({ value: id, label: templateName(id) }))} /></div>
                            <ConfirmButton disabled={busy} label={t('inside.restoreDo', { screen: t(`inside.screen_${screen}`) })} confirm={t('inside.restoreConfirm')} onConfirm={restore} className="ds-btn ds-btn--secondary" />
                        </div>
                    </Card>
                </div>
            </div>

            <Card title={t('inside.title')} description={t('inside.desc')} actions={<ConfirmButton label={t('inside.remove')} confirm={t('look.removeConfirm')} onConfirm={() => { step(); put(null); step(); }} />}>
                <div className="space-y-5">
                    <Toggle checked={design.enabled} onChange={enabled => { step(); put({ ...design, enabled }); }} label={t('inside.enabled')} hint={t('inside.enabledHint')} />
                    <div><p className={labelClass}>{t('look.templates')}</p>{templates}</div>
                    <div className="flex flex-wrap items-end gap-2">
                        <div className="w-full sm:w-72"><Field label={t('inside.saveAs')}><input className={inputClass} maxLength={40} value={name} aria-label={t('inside.saveAs')} placeholder={t('inside.saveAsPlaceholder')} onChange={e => setName(e.target.value)} /></Field></div>
                        <button type="button" className="ds-btn ds-btn--secondary" disabled={busy || !name.trim()} onClick={saveTemplate}><Save className="w-4 h-4" />{t('inside.saveTemplate')}</button>
                    </div>
                </div>
            </Card>
        </div>
    );
}
