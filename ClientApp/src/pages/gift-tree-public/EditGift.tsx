import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Palette, Trash2 } from 'lucide-react';
import api from '../../services/api';
import Ornament from '../../components/gift-tree/Ornament';
import GiftBox from '../../components/gift-tree/GiftBox';
import FormattedMessage from '../../components/gift-tree/FormattedMessage';
import DrawingEditor, { renderDrawing, type DrawOp } from '../../components/gift-tree/DrawingEditor';
import { ORNAMENTS, WRAPS } from '../../components/gift-tree/art';
import { GiftDrawing } from './Sections';
import type { PublicGift, PublicTree } from './types';

// Árbol de regalos — editar un regalo propio hasta que se desbloquea su día (A5d): mensaje, anónimo, adorno, correo y dibujo.
// El backend (PUT gifts/{id} y PUT/DELETE gifts/{id}/drawing) ya lo permitía; un dibujo nuevo vuelve a quedar por revisar.

const MAX_MESSAGE = 500;
const KNOWN = ['message_blocked', 'invalid_email', 'message_too_long', 'anonymous_disabled', 'email_disabled', 'not_editable', 'invalid_ornament',
    'drawings_disabled', 'drawing_size', 'drawing_format', 'drawing_too_big'];

export default function EditGift({ gift, data, onDone, onCancel }: { gift: PublicGift; data: PublicTree; onDone: (note: string) => void; onCancel: () => void }) {
    const { t } = useTranslation('gifttree');
    // El regalo de «Mis regalos» trae el correo; el del árbol no: se toma el de la lista si está
    const full = data.mine?.find(x => x.id === gift.id) ?? gift;
    // El adorno se valida con la zona que pidió (un regalo que terminó en el saco conserva su tipo de adorno)
    const zoneTree = (full.zoneRequested ?? gift.zone) === 'tree';
    const options: readonly string[] = zoneTree ? ORNAMENTS : WRAPS;
    const [message, setMessage] = useState(full.message ?? '');
    const [anonymous, setAnonymous] = useState(full.anonymous);
    const [ornament, setOrnament] = useState(full.ornament);
    const [email, setEmail] = useState(full.notifyEmail ?? '');
    const [preview, setPreview] = useState(false);
    const [busy, setBusy] = useState(false);
    const [error, setError] = useState<string | null>(null);
    // Dibujo: null = sin cambios; ops = nuevo dibujo (con o sin el anterior de fondo); 'remove' = quitarlo
    const [drawing, setDrawing] = useState<{ ops: DrawOp[]; keepBase: boolean } | 'remove' | null>(null);
    const [drawOpen, setDrawOpen] = useState(false);
    const [base, setBase] = useState<HTMLImageElement | null>(null);
    const [thumb, setThumb] = useState<string | null>(null);

    const emailOk = !email.trim() || /^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(email.trim());
    const tooLong = message.length > MAX_MESSAGE;
    const input = 'w-full rounded-lg border border-pub-border bg-pub-raised px-3 py-2 text-sm 3xl:text-base text-ds-text focus:outline-none focus:border-pub-accent';
    const label = 'block text-xs font-bold uppercase tracking-wide text-ds-soft mb-1.5';

    // Carga el dibujo guardado como imagen de fondo para rehacerlo encima
    const openEditor = async () => {
        if (full.hasDrawing && !base && drawing === null) {
            try {
                const blob = (await api.get(`/gift-tree/public/${data.channel}/gifts/${gift.id}/drawing`, { params: { v: full.drawingVersion }, responseType: 'blob' })).data;
                const img = new Image();
                img.src = URL.createObjectURL(blob);
                await img.decode();
                setBase(img);
            } catch { /* sin fondo: se empieza en blanco */ }
        }
        setDrawOpen(true);
    };
    useEffect(() => () => { if (base) URL.revokeObjectURL(base.src); }, [base]);

    // Miniatura del dibujo nuevo
    useEffect(() => {
        let alive = true;
        if (drawing && drawing !== 'remove') renderDrawing(drawing.ops, drawing.keepBase ? base : null).then(u => { if (alive) setThumb(u); });
        else setThumb(null);
        return () => { alive = false; };
    }, [drawing, base]);

    const errorText = (e: any) => {
        const code = e?.response?.data?.error;
        if (code === 'not_editable') return t('edit.notEditable');
        return KNOWN.includes(code) && t(`modal.errors.${code}`, { defaultValue: '' }) ? t(`modal.errors.${code}`) : t('public.errorGeneric');
    };

    const save = async () => {
        if (!emailOk || tooLong) return;
        setBusy(true); setError(null);
        try {
            await api.put(`/gift-tree/public/${data.channel}/gifts/${gift.id}`, {
                message, anonymous: data.settings.allowAnonymous ? anonymous : undefined, ornamentKey: ornament,
                email: data.settings.allowEmailNotify ? email.trim() : undefined,
            });
            let drawingNote = false;
            if (drawing === 'remove' || (drawing && !drawing.ops.length && !drawing.keepBase)) {
                await api.delete(`/gift-tree/public/${data.channel}/gifts/${gift.id}/drawing`);
            } else if (drawing) {
                await api.put(`/gift-tree/public/${data.channel}/gifts/${gift.id}/drawing`, { image: await renderDrawing(drawing.ops, drawing.keepBase ? base : null) });
                drawingNote = true;
            }
            onDone(drawingNote ? t('edit.savedDrawing') : t('edit.saved'));
        } catch (e) { setError(errorText(e)); }
        finally { setBusy(false); }
    };

    const hasCurrent = full.hasDrawing && drawing === null;
    return (
        <div className="mt-4 space-y-4 text-left">
            <div>
                <span className={label}>{zoneTree ? t('modal.ornament') : t('modal.wrap')}</span>
                <div className="flex flex-wrap gap-1.5">
                    {options.map(k => (
                        <button key={k} type="button" aria-pressed={ornament === k} onClick={() => setOrnament(k)} title={t(`modal.kinds.${k}`)} aria-label={t(`modal.kinds.${k}`)}
                            className={`w-11 h-11 3xl:w-12 3xl:h-12 p-1 rounded-lg border ${ornament === k ? 'border-pub-accent bg-pub-accent/15' : 'border-pub-border'}`}>
                            {zoneTree ? <Ornament kind={k} still className="w-full h-full" /> : <GiftBox wrap={k} still className="w-full h-full" />}
                        </button>
                    ))}
                </div>
            </div>

            <div>
                <div className="flex items-center justify-between">
                    <label className={label} htmlFor="gt-edit-msg">{t('modal.message')}</label>
                    <button type="button" className="mb-1.5 text-xs text-pub-accent-hi underline" onClick={() => setPreview(p => !p)}>{preview ? t('modal.edit') : t('modal.preview')}</button>
                </div>
                {preview
                    ? <div className="min-h-[6rem] rounded-lg border border-pub-border bg-pub-raised p-3 text-sm text-ds-text">{message.trim() ? <FormattedMessage text={message} /> : <span className="text-ds-soft">{t('public.noMessage')}</span>}</div>
                    : <textarea id="gt-edit-msg" rows={4} className={input} value={message} maxLength={MAX_MESSAGE + 50} onChange={e => setMessage(e.target.value)} />}
                <div className="mt-1 flex justify-between gap-3 text-xs text-ds-soft">
                    <span>{t('modal.formatHelp')}</span>
                    <span className={tooLong ? 'text-ds-danger' : ''}>{message.length}/{MAX_MESSAGE}</span>
                </div>
            </div>

            {data.settings.allowDrawings && (
                <div>
                    <span className={label}>{t('drawing.label')}</span>
                    {thumb ? <img src={thumb} alt={t('drawing.label')} className="w-48 rounded-lg border border-pub-border bg-white" />
                        : hasCurrent ? <div className="w-48"><GiftDrawing channel={data.channel} gift={full} captions={false} /></div>
                            : drawing === 'remove' ? <p className="text-sm text-ds-soft">{t('edit.drawingRemoved')}</p> : null}
                    <div className="mt-2 flex flex-wrap gap-2">
                        <button type="button" onClick={openEditor} className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-lg border border-pub-border text-sm text-ds-text">
                            <Palette className="w-4 h-4" />{full.hasDrawing || drawing ? t('edit.redraw') : t('drawing.add')}
                        </button>
                        {(hasCurrent || (drawing && drawing !== 'remove')) && (
                            <button type="button" onClick={() => setDrawing(full.hasDrawing ? 'remove' : null)} className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded-lg border border-pub-border text-sm text-ds-soft hover:text-ds-text">
                                <Trash2 className="w-4 h-4" />{t('drawing.remove')}
                            </button>
                        )}
                    </div>
                    <p className="mt-1 text-xs text-ds-soft">{t('edit.drawingReview')}</p>
                </div>
            )}

            {data.settings.allowAnonymous && (
                <label className="flex items-start gap-2 text-sm text-ds-text cursor-pointer">
                    <input type="checkbox" className="mt-1" checked={anonymous} onChange={e => setAnonymous(e.target.checked)} />
                    <span>{t('modal.anonymous')}<span className="block text-xs text-ds-soft">{t('modal.anonymousHint')}</span></span>
                </label>
            )}

            {data.settings.allowEmailNotify && (
                <div>
                    <label className={label} htmlFor="gt-edit-mail">{t('modal.email')}</label>
                    <input id="gt-edit-mail" type="email" className={input} value={email} placeholder={t('modal.emailPlaceholder')} onChange={e => setEmail(e.target.value)} />
                    {!emailOk && <p className="mt-1 text-xs text-ds-danger">{t('modal.badEmail')}</p>}
                </div>
            )}

            {error && <p className="text-sm text-ds-danger">{error}</p>}
            <div className="flex flex-wrap gap-2 justify-end">
                <button type="button" onClick={onCancel} className="px-3 py-2 rounded-lg border border-pub-border text-sm text-ds-soft">{t('public.cancel')}</button>
                <button type="button" disabled={busy || !emailOk || tooLong} onClick={save} className="px-4 py-2 rounded-lg bg-pub-accent hover:bg-pub-accent-hover text-white text-sm font-bold disabled:opacity-50">{t('edit.save')}</button>
            </div>

            {drawOpen && <DrawingEditor initial={drawing && drawing !== 'remove' ? drawing.ops : []} base={drawing && drawing !== 'remove' ? (drawing.keepBase ? base : null) : (full.hasDrawing ? base : null)}
                onClose={() => setDrawOpen(false)} onSave={(ops, keepBase) => { setDrawing({ ops, keepBase }); setDrawOpen(false); }} />}
        </div>
    );
}
