import { useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Upload, X } from 'lucide-react';
import api from '../../../services/api';
import { Card, Field, Select, Toggle, inputClass } from '../../../components/overlay-editor/ui';
import { ANIMATION_SPEED_OPTIONS, ANIMATION_TYPE_OPTIONS } from '../sound-alerts-extension/constants/defaults';
import type { BoardButton } from './data';
import type { ChatMessage, LiveDraft } from './live';
import { publicPath } from './LiveDesign';
import { Grid2, Notice, Waveform } from './shared';

// Apariencia, chat e imágenes de cada botón en el panel real. Reglas del servidor: SoundButtonLook.cs.

const TEXT_MAX = 200, IMAGE_MAX_MB = 10;
type Patch = (p: Partial<BoardButton>) => void;

/** Sube una imagen y devuelve su ruta. kind: alert = la que se ve en OBS; thumb = la miniatura (el servidor la achica). */
function UploadButton({ kind, label, onDone }: { kind: 'alert' | 'thumb'; label: string; onDone: (path: string) => void }) {
    const { t } = useTranslation('soundlibrary');
    const input = useRef<HTMLInputElement>(null);
    const [busy, setBusy] = useState(false);
    const [error, setError] = useState('');
    const pick = async (file?: File) => {
        if (!file) return;
        if (file.size > IMAGE_MAX_MB * 1024 * 1024) { setError(t('look.err.image_too_large')); return; }
        setBusy(true); setError('');
        try {
            const fd = new FormData();
            fd.append('file', file); fd.append('kind', kind);
            const { data } = await api.post('/sound-library/board/images', fd, { headers: { 'Content-Type': 'multipart/form-data' } });
            onDone(data.path);
        } catch (e) {
            const code = (e as { response?: { data?: { error?: string } } })?.response?.data?.error ?? 'unknown';
            setError(t(`look.err.${code}`, { defaultValue: t('look.err.unknown') }));
        } finally { setBusy(false); if (input.current) input.current.value = ''; }
    };
    return (
        <div className="space-y-2">
            <input ref={input} type="file" accept="image/png,image/jpeg,image/gif" className="hidden" aria-label={label} onChange={e => pick(e.target.files?.[0])} />
            <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={busy} onClick={() => input.current?.click()}><Upload className="w-4 h-4" />{busy ? t('look.uploading') : label}</button>
            {error && <p role="alert" className="text-xs 3xl:text-sm text-ds-danger">{error}</p>}
        </div>
    );
}

/** Imagen o GIF propio: subido o por enlace. */
export function OwnImage({ b, upd }: { b: BoardButton; upd: Patch }) {
    const { t } = useTranslation('soundlibrary');
    const byUrl = b.ownImage === 'url';
    const url = (b.imageUrl ?? '').trim();
    const badUrl = byUrl && url !== '' && !/^https?:\/\/\S+$/i.test(url);
    const src = byUrl ? (badUrl ? '' : url) : b.imagePath ? publicPath(b.imagePath) : '';
    return (
        <div className="space-y-3">
            <div className="flex gap-2">
                {(['upload', 'url'] as const).map(k => (
                    <button key={k} type="button" aria-pressed={b.ownImage === k} onClick={() => upd({ ownImage: k })}
                        className={b.ownImage === k ? 'ds-btn ds-btn--primary ds-btn--sm' : 'ds-btn ds-btn--secondary ds-btn--sm'}>{t(k === 'upload' ? 'visual.upload' : 'visual.byUrl')}</button>
                ))}
            </div>
            {byUrl ? (
                <Field label={t('look.imageUrl')} hint={t('look.imageUrlHint')}>
                    <input className={inputClass} type="url" maxLength={500} value={b.imageUrl ?? ''} placeholder="https://" onChange={e => upd({ imageUrl: e.target.value })} />
                </Field>
            ) : (
                <>
                    <UploadButton kind="alert" label={t(b.imagePath ? 'look.changeImage' : 'look.chooseImage')} onDone={path => upd({ imagePath: path })} />
                    <p className="text-xs 3xl:text-sm text-ds-soft">{t('visual.uploadHint')}</p>
                </>
            )}
            {badUrl && <Notice tone="warn">{t('look.badUrl')}</Notice>}
            {src ? <img src={src} alt={t('look.currentImage')} className="max-h-32 3xl:max-h-40 max-w-full rounded-lg border border-ds-border bg-ds-bg object-contain" />
                : !badUrl && <p className="text-xs 3xl:text-sm text-ds-soft">{t('look.noImage')}</p>}
        </div>
    );
}

/** «Personalizar este botón» y el mensaje en el chat. */
export function ButtonLookCard({ d, b, upd, onGoDesign }: { d: LiveDraft; b: BoardButton; upd: Patch; onGoDesign: () => void }) {
    const { t } = useTranslation('soundlibrary');
    const { t: to } = useTranslation('overlays');
    return (
        <Card title={t('board.customTitle')} description={t('board.customDesc')}>
            <div className="space-y-4">
                <Toggle checked={b.custom} onChange={v => upd({ custom: v })} label={t('board.customToggle')} hint={t('board.customHint')} />
                {b.custom && (
                    <>
                        <Field label={t('board.animText')} hint={`${t('board.vars')}. ${t('look.textHint')}`}>
                            <input className={inputClass} maxLength={TEXT_MAX} value={b.animationText} onChange={e => upd({ animationText: e.target.value })} />
                        </Field>
                        <Grid2>
                            <Field label={t('board.animation')}>
                                <Select<BoardButton['animation']> value={b.animation} onChange={v => upd(v === 'gif' ? { animation: v, visual: 'own' } : { animation: v })}
                                    options={[{ value: 'global', label: t('board.animGlobal') }, { value: 'animation', label: t('board.animPick') }, { value: 'gif', label: t('board.animGif') }]} />
                            </Field>
                            {b.animation === 'animation' && (
                                <>
                                    <Field label={to('soundAlerts.animation.type')}>
                                        <Select value={(b.animationType ?? 'fade') as typeof ANIMATION_TYPE_OPTIONS[number]} onChange={v => upd({ animationType: v })}
                                            options={ANIMATION_TYPE_OPTIONS.map(o => ({ value: o, label: to(`soundAlerts.animation.types.${o}`) }))} />
                                    </Field>
                                    <Field label={to('soundAlerts.animation.speed')}>
                                        <Select value={(b.animationSpeed ?? 'normal') as typeof ANIMATION_SPEED_OPTIONS[number]} onChange={v => upd({ animationSpeed: v })}
                                            options={ANIMATION_SPEED_OPTIONS.map(o => ({ value: o, label: to(`soundAlerts.animation.speeds.${o}`) }))} />
                                    </Field>
                                </>
                            )}
                        </Grid2>
                        {b.animation === 'gif' && <OwnImage b={b} upd={upd} />}
                    </>
                )}
                <p className="text-sm 3xl:text-base text-ds-soft">{t(b.custom ? 'look.restGeneral' : 'board.usingGlobal')} <button type="button" className="underline font-bold text-ds-accent-text" onClick={onGoDesign}>{t('board.editGlobal')}</button></p>
                <div className="pt-3 border-t border-ds-border space-y-3">
                    <Field label={t('board.chat')} hint={b.chat === 'global' ? (d.chatMessage.enabled ? t('look.chatGeneralOn', { text: d.chatMessage.text }) : t('look.chatGeneralOff')) : undefined}>
                        <Select<BoardButton['chat']> value={b.chat} onChange={v => upd({ chat: v })}
                            options={[{ value: 'global', label: t('board.chatGlobal') }, { value: 'custom', label: t('board.chatCustom') }, { value: 'none', label: t('board.chatNone') }]} />
                    </Field>
                    {b.chat === 'custom' && (
                        <Field label={t('board.chatText')} hint={`${t('board.vars')}. ${t('look.chatTextHint')}`}>
                            <input className={inputClass} maxLength={TEXT_MAX} value={b.chatText} onChange={e => upd({ chatText: e.target.value })} />
                        </Field>
                    )}
                </div>
            </div>
        </Card>
    );
}

/** Miniatura del botón en la página pública y en la extensión de Twitch. */
export function ThumbCard({ b, upd, summary }: { b: BoardButton; upd: Patch; summary: string }) {
    const { t } = useTranslation('soundlibrary');
    return (
        <Card title={t('board.thumbTitle')} description={t('board.thumbDesc')}>
            <div className="flex flex-wrap items-center gap-4">
                <div className="w-28 3xl:w-36 rounded-lg border border-ds-border bg-ds-bg p-2">
                    {b.thumbnail ? <img src={b.thumbnail} alt={t('look.currentThumb')} className="w-full aspect-square rounded object-cover" />
                        : <div className="h-14"><Waveform seed={b.media[0]?.soundId ?? 1} bars={14} active /></div>}
                    <p className="mt-1 text-xs 3xl:text-sm font-bold text-ds-text truncate">{b.name}</p>
                </div>
                <div className="space-y-2">
                    <div className="flex flex-wrap items-start gap-2">
                        <UploadButton kind="thumb" label={t('board.thumbUpload')} onDone={path => upd({ thumbnail: path })} />
                        {b.thumbnail && <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => upd({ thumbnail: '' })}><X className="w-4 h-4" />{t('look.removeThumb')}</button>}
                    </div>
                    <p className="text-xs 3xl:text-sm text-ds-soft">{t('visual.uploadHint')} {t('look.thumbHint')}</p>
                </div>
            </div>
            <p className="mt-4 text-xs 3xl:text-sm text-ds-soft">{summary}</p>
        </Card>
    );
}

/** Mensaje general en el chat cuando empieza un sonido. Apagado de base. */
export function LiveChatCard({ d }: { d: LiveDraft }) {
    const { t } = useTranslation('soundlibrary');
    const [f, setF] = useState<ChatMessage>(d.chatMessage);
    const [msg, setMsg] = useState<'ok' | 'fail' | null>(null);
    useEffect(() => { setF(d.chatMessage); }, [d.chatMessage]);
    const save = async (next: ChatMessage) => { setF(next); setMsg(await d.saveChatMessage(next) ? 'fail' : 'ok'); };
    const example = (f.text || '').replace(/\{(usuario|user)\}/gi, t('design.sampleUser')).replace(/\{(sonido|sound)\}/gi, t('design.sampleSound')).replace(/\{(monto|amount)\}/gi, '').replace(/\{(plataforma|platform)\}/gi, 'Twitch');
    return (
        <Card title={t('req.chatTitle')} description={t('look.chatDesc')}>
            <div className="space-y-4">
                <Toggle checked={f.enabled} onChange={v => save({ ...f, enabled: v })} label={t('look.chatOn')} hint={t('look.chatOnHint')} />
                <Field label={t('req.chatMsg')} hint={t('board.vars')}>
                    <div className="flex flex-wrap gap-2">
                        <input className={`${inputClass} flex-1 min-w-[180px]`} maxLength={TEXT_MAX} value={f.text} onChange={e => { setF({ ...f, text: e.target.value }); setMsg(null); }} />
                        <button type="button" className="ds-btn ds-btn--primary ds-btn--sm" disabled={f.text.trim() === d.chatMessage.text || !f.text.trim()} onClick={() => save({ ...f, text: f.text.trim() })}>{t('common.save')}</button>
                    </div>
                </Field>
                <p className="text-xs 3xl:text-sm text-ds-soft break-words">{t('look.chatExample')} {example}</p>
                {msg && <p role="status" className={`text-xs 3xl:text-sm ${msg === 'ok' ? 'text-ds-ok' : 'text-ds-danger'}`}>{t(msg === 'ok' ? 'look.chatSaved' : 'look.chatFailed')}</p>}
            </div>
        </Card>
    );
}
