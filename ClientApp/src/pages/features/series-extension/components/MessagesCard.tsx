import { useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { RotateCcw } from 'lucide-react';
import { Card } from '../../../../components/overlay-editor/ui';
import type { SeriesEdit } from '../hooks';
import type { GateMessages } from '../types';
import { MC_COLORS, mcLines } from '../minecraftText';
import { Notice, area, muted } from './ui';

const KINDS: (keyof GateMessages)[] = ['noPass', 'notMember', 'removed', 'inactive'];
const MAX = 400, MAX_LINES = 8;
const STYLES = [['l', 'bold', 'font-bold'], ['o', 'italic', 'italic'], ['n', 'underline', 'underline']] as const;

/** Lo que lee en Minecraft quien no puede entrar. Se guarda con la serie y llega al servidor en segundos, sin reiniciarlo. */
export default function MessagesCard({ edit }: { edit: SeriesEdit }) {
    const { t } = useTranslation('series');
    const [kind, setKind] = useState<keyof GateMessages>('noPass');
    const box = useRef<HTMLTextAreaElement>(null);
    const s = edit.draft!, own = s.gateMessages[kind];
    const factory = t(kind === 'notMember' ? `messages.default_notMember_${s.visibility}` : `messages.default_${kind}`);
    const text = own || factory;
    const old = edit.gate?.modVersion === '0.1.0' || edit.gate?.modVersion === '0.2.0';

    const change = (v: string) => {
        const next = v.split('\n').slice(0, MAX_LINES).join('\n').slice(0, MAX);
        edit.set({ gateMessages: { ...s.gateMessages, [kind]: next === factory ? '' : next } });
    };
    /** Mete el código donde está el cursor; si hay algo marcado, delante de eso. */
    const insert = (code: string) => {
        const el = box.current, at = el?.selectionStart ?? text.length;
        change(text.slice(0, at) + code + text.slice(at));
        requestAnimationFrame(() => { el?.focus(); el?.setSelectionRange(at + code.length, at + code.length); });
    };
    const names: Record<string, string> = { serie: s.name, canal: t('messages.sampleChannel'), codigo: s.code, launcher: 'Decatron Launcher', jugador: 'Steve' };
    const vars = Object.keys(names);
    const label = (v: string) => `{${t(`messages.var_${v}`)}}`;
    const sample = vars.reduce((a, v) => a.split(label(v)).join(names[v]).split(`{${v}}`).join(names[v]), text);

    return (
        <Card title={t('messages.title')} description={t('messages.desc')}>
            <div className="space-y-4">
                {old && <Notice tone="warn"><p>{t('messages.oldMod')}</p></Notice>}
                <div className="flex flex-wrap gap-2" role="group" aria-label={t('messages.title')}>
                    {KINDS.map(k => (
                        <button key={k} type="button" aria-pressed={k === kind} className={`ds-btn ds-btn--sm ${k === kind ? 'ds-btn--primary' : 'ds-btn--secondary'}`} onClick={() => setKind(k)}>
                            {t(`messages.${k}`)}{s.gateMessages[k] && ' ·'}
                        </button>
                    ))}
                </div>
                <p className={muted}>{t(`messages.${kind}Hint`)}</p>
                <div className="grid gap-5 xl:grid-cols-2">
                    <div className="space-y-3 min-w-0">
                        <textarea ref={box} className={area} rows={6} maxLength={MAX} value={text} aria-label={t(`messages.${kind}`)} onChange={e => change(e.target.value)} />
                        <div className="flex flex-wrap gap-1.5" role="group" aria-label={t('messages.colors')}>
                            {Object.entries(MC_COLORS).map(([code, color]) => (
                                <button key={code} type="button" title={t(`messages.color_${code}`)} aria-label={t(`messages.color_${code}`)} className="w-7 h-7 3xl:w-8 3xl:h-8 rounded border border-ds-border" style={{ background: color }} onClick={() => insert(`&${code}`)} />
                            ))}
                        </div>
                        <div className="flex flex-wrap gap-1.5">
                            {STYLES.map(([code, name, cls]) => <button key={code} type="button" className={`ds-btn ds-btn--secondary ds-btn--sm ${cls}`} onClick={() => insert(`&${code}`)}>{t(`messages.${name}`)}</button>)}
                            <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => insert('&r')}>{t('messages.plain')}</button>
                        </div>
                        <div className="flex flex-wrap gap-1.5">
                            {vars.map(v => <button key={v} type="button" className="ds-btn ds-btn--secondary ds-btn--sm font-mono" onClick={() => insert(label(v))}>{label(v)}</button>)}
                        </div>
                        <p className="text-xs 3xl:text-sm text-ds-soft">{t('messages.varsHint')}</p>
                        {kind !== 'removed' && s.visibility === 'link' && (own.includes('{codigo}') || own.includes('{code}')) && <Notice tone="warn"><p>{t('messages.codeWarn')}</p></Notice>}
                    </div>
                    <div className="min-w-0">
                        <p className="text-xs 3xl:text-sm font-bold text-ds-soft uppercase mb-1">{t('messages.preview')}</p>
                        <div data-testid="gate-preview" className="rounded-lg border border-ds-border p-5 text-center text-sm 3xl:text-base leading-relaxed break-words min-h-40 flex flex-col justify-center" style={{ background: '#1c1512', color: MC_COLORS.f, textShadow: '1px 1px 0 #000' }}>
                            {mcLines(sample).map((line, i) => <p key={i} className="min-h-[1.5em]">{line.map((p, j) => <span key={j} style={p.style}>{p.text}</span>)}</p>)}
                        </div>
                        <div className="flex flex-wrap items-center justify-between gap-2 mt-2">
                            <span className="text-xs 3xl:text-sm text-ds-soft">{own ? t('messages.length', { n: own.length, max: MAX, lines: MAX_LINES }) : t('messages.isDefault')}</span>
                            {own && <button type="button" className="ds-btn ds-btn--ghost ds-btn--sm" onClick={() => change('')}><RotateCcw className="w-4 h-4" />{t('messages.restore')}</button>}
                        </div>
                    </div>
                </div>
            </div>
        </Card>
    );
}
