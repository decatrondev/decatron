import { useCallback, useEffect, useRef, useState, type ReactNode } from 'react';
import { useNavigate } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { RotateCcw, Send } from 'lucide-react';
import api from '../../../../services/api';
import { Card, Field, Select, Toggle, labelClass } from '../../../../components/overlay-editor/ui';
import { errorCode, run, type SeriesEdit } from '../hooks';
import type { NoticeGuild, NoticeKind, NoticeOptions, SeriesNotices } from '../types';
import { Grid2, Notice, area, muted, useDates } from './ui';

const MAX = 300, MINUTES = [10, 30, 60];
const VARS: Record<NoticeKind, string[]> = {
    before: ['evento', 'minutos', 'hora', 'serie', 'canal'], moved: ['evento', 'fecha', 'serie', 'canal'], canceled: ['evento', 'fecha', 'serie', 'canal'], news: ['noticia', 'serie', 'canal'], chat: ['evento', 'minutos', 'hora', 'serie', 'canal'], launcher: ['evento', 'minutos', 'hora', 'serie', 'canal'],
};
type Discord = SeriesNotices['discord'];
const FIELD = { before: 'beforeText', moved: 'movedText', canceled: 'canceledText', news: 'newsText' } as const;

/** El bot acepta cada dato en los dos idiomas, sin importar el del panel. */
const IN_ENGLISH: Record<string, string> = { evento: 'event', minutos: 'minutes', hora: 'time', fecha: 'date', noticia: 'news', serie: 'series', canal: 'channel' };

/** Un texto con sus datos y cómo queda. Vacío = el de fábrica. */
function Message({ kind, title, value, factory, sample, disabled, onChange }: { kind: NoticeKind; title?: string; value: string; factory: string; sample: Record<string, string>; disabled?: boolean; onChange: (v: string) => void }) {
    const { t } = useTranslation('series');
    const box = useRef<HTMLTextAreaElement>(null);
    const text = value || factory;
    const change = (v: string) => { const next = v.slice(0, MAX); onChange(next === factory ? '' : next); };
    const insert = (code: string) => {
        const el = box.current, at = el?.selectionStart ?? text.length;
        change(text.slice(0, at) + code + text.slice(at));
        requestAnimationFrame(() => { el?.focus(); el?.setSelectionRange(at + code.length, at + code.length); });
    };
    const label = (v: string) => `{${t(`notices.var_${v}`)}}`;
    const names = Object.fromEntries(VARS[kind].flatMap(v => [[v, sample[v]], [IN_ENGLISH[v], sample[v]]]));
    const name = title ?? t(`notices.text_${kind}`);
    const shown = text.replace(/\{(\w+)\}/g, (all, v: string) => names[v.toLowerCase()] ?? all);
    return (
        <div className="space-y-2" data-testid={`notice-${kind}`}>
            <span className={labelClass}>{name}</span>
            <textarea ref={box} className={area} rows={2} maxLength={MAX} disabled={disabled} value={text} aria-label={name} onChange={e => change(e.target.value)} />
            <div className="flex flex-wrap items-center gap-1.5">
                {VARS[kind].map(v => <button key={v} type="button" disabled={disabled} className="ds-btn ds-btn--secondary ds-btn--sm font-mono" onClick={() => insert(label(v))}>{label(v)}</button>)}
                {value && <button type="button" disabled={disabled} className="ds-btn ds-btn--ghost ds-btn--sm" onClick={() => onChange('')}><RotateCcw className="w-4 h-4" />{t('notices.restore')}</button>}
            </div>
            <p className="text-sm 3xl:text-base text-ds-text rounded-lg border border-ds-border bg-ds-bg px-3 py-2 break-words whitespace-pre-line" data-testid="preview"><span className="block text-xs 3xl:text-sm text-ds-soft">{t('notices.preview')}</span>{shown}</p>
        </div>
    );
}

/** Avisos por Discord, por el chat y en el launcher. Los ajustes se guardan con la serie; el bot los manda solo. */
export default function NoticesTab({ edit, channel, onDone }: { edit: SeriesEdit; channel: string; onDone: (code: string | null, ok?: string) => void }) {
    const { t, i18n } = useTranslation('series');
    const navigate = useNavigate();
    const date = useDates();
    const s = edit.draft!, n = s.notices, d = n.discord, c = n.chat, l = n.launcher;
    const [options, setOptions] = useState<NoticeOptions | null>(null);
    const [failed, setFailed] = useState(false);
    const [guild, setGuild] = useState<NoticeGuild | null>(null);
    const [guildError, setGuildError] = useState<string | null>(null);
    const [busy, setBusy] = useState(false);

    const load = useCallback(() => { setFailed(false); api.get(`/series/${s.id}/notices`).then(r => setOptions(r.data)).catch(() => setFailed(true)); }, [s.id]);
    useEffect(load, [load]);
    const canDiscord = options?.canDiscord ?? false, linked = options?.guilds.some(g => g.id === d.guildId) ?? false;
    const loadGuild = useCallback(async (alive: () => boolean) => {
        setGuild(null); setGuildError(null);
        if (!canDiscord || !d.guildId || !linked) return;
        try { const r = await api.get(`/series/${s.id}/notices/guilds/${d.guildId}`); if (alive()) setGuild(r.data); } catch (e) { if (alive()) setGuildError(errorCode(e)); }
    }, [s.id, d.guildId, canDiscord, linked]);
    useEffect(() => { let alive = true; loadGuild(() => alive); return () => { alive = false; }; }, [loadGuild]);

    if (failed) return <Notice tone="danger"><p>{t('errors.failed')}</p><button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={load}>{t('notices.retry')}</button></Notice>;
    if (!options) return <p className={muted}>{t('loading')}</p>;

    const setDiscord = (patch: Partial<Discord>) => edit.set({ notices: { ...n, discord: { ...d, ...patch } } });
    const setChat = (patch: Partial<SeriesNotices['chat']>) => edit.set({ notices: { ...n, chat: { ...c, ...patch } } });
    const setLauncher = (patch: Partial<SeriesNotices['launcher']>) => edit.set({ notices: { ...n, launcher: { ...l, ...patch } } });
    const test = async (target: 'discord' | 'twitch' | 'kick', kind: NoticeKind) => {
        setBusy(true);
        const code = await run(() => api.post(`/series/${s.id}/notices/test`, { target, kind, notices: n }));
        setBusy(false);
        onDone(code, target === 'discord' ? 'notices.testedDiscord' : 'notices.testedChat');
    };

    // Con el próximo evento de verdad, si hay
    const next = edit.events.flatMap(e => e.dates.filter(x => !x.canceled && new Date(x.startsAt) > new Date()).map(x => ({ title: e.title, zone: e.timeZone, at: x.startsAt }))).sort((a, b) => a.at.localeCompare(b.at))[0];
    const at = next ? new Date(next.at) : null, title = next?.title ?? t('calendar.titlePlaceholder');
    const sample = (minutes: number, chat: boolean) => ({
        evento: title, noticia: edit.news[0]?.title ?? t('news.titlePlaceholder'), serie: s.name, canal: channel, minutos: String(minutes),
        hora: !at ? '20:00' : at.toLocaleTimeString(i18n.language, { hour: '2-digit', minute: '2-digit', hourCycle: chat ? 'h23' : undefined, timeZone: chat ? next!.zone : undefined }) + (chat ? ` (${next!.zone.split('/').pop()!.replaceAll('_', ' ')})` : ''),
        fecha: (at ?? new Date(Date.now() + 864e5)).toLocaleString(i18n.language, { dateStyle: 'full', timeStyle: 'short' }),
    });
    const minutes = (value: number, onChange: (v: number) => void, disabled?: boolean) => (
        <div>
            <span className={labelClass}>{t('notices.minutes')}</span>
            <div className="flex flex-wrap gap-2" role="group" aria-label={t('notices.minutes')}>
                {MINUTES.map(m => <button key={m} type="button" disabled={disabled} aria-pressed={m === value} className={`ds-btn ds-btn--sm ${m === value ? 'ds-btn--primary' : 'ds-btn--secondary'}`} onClick={() => onChange(m)}>{t('calendar.minutes', { n: m })}</button>)}
            </div>
        </div>
    );
    const last = (target: string) => {
        const x = options.last.find(l => l.target === target);
        if (!x) return null;
        return x.error
            ? <Notice tone="warn"><p className="font-bold">{t(x.state === 'pending' ? 'notices.lastRetry' : 'notices.lastFailed', { title: x.title, when: date(x.at) })}</p><p>{t(`errors.${x.error}`, { defaultValue: t('errors.failed') })}</p></Notice>
            : <p className="text-xs 3xl:text-sm text-ds-soft">{t('notices.lastSent', { title: x.title, when: date(x.at) })}</p>;
    };
    const testButton = (kind: NoticeKind) => <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={busy || !canDiscord || !d.channelId} onClick={() => test('discord', kind)}><Send className="w-4 h-4" />{t('notices.test')}</button>;
    const block = (on: boolean, children: ReactNode) => on && <div className="sm:pl-14 space-y-4">{children}</div>;
    const text = (kind: keyof typeof FIELD) => (
        <div className="space-y-2">
            <Message kind={kind} value={d[FIELD[kind]]} factory={options.defaults[kind]} sample={sample(d.minutes, false)} disabled={!canDiscord} onChange={v => setDiscord({ [FIELD[kind]]: v })} />
            {testButton(kind)}
        </div>
    );
    const room = guild?.channels.find(x => x.id === d.channelId), role = guild?.roles.find(x => x.id === d.roleId), noChannel = !d.channelId;
    const chats = options.chats;

    return (
        <div className="space-y-6">
            {s.status !== 'open' && s.status !== 'closed' && <Notice tone="info"><p>{t('notices.inactive')}</p></Notice>}
            <Card title={t('notices.discordTitle')} description={t('notices.discordDesc')}>
                <div className="space-y-5">
                    {!canDiscord && <Notice tone="info"><p>{t('notices.noControl')}</p></Notice>}
                    {canDiscord && options.guilds.length === 0 && (
                        <Notice tone="info"><p>{t('notices.noGuild')}</p><button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => navigate('/discord')}>{t('notices.linkGuild')}</button></Notice>
                    )}
                    {canDiscord && d.guildId && !linked && <Notice tone="warn"><p>{t('notices.unlinked', { name: d.guildName })}</p></Notice>}
                    {canDiscord && options.guilds.length > 0 && (
                        <>
                            <Grid2>
                                <Field label={t('notices.guild')}><Select value={linked ? d.guildId! : ''} onChange={v => setDiscord({ guildId: v || null, guildName: options.guilds.find(g => g.id === v)?.name ?? '', channelId: null, channelName: '', roleId: null, roleName: '', ...(v ? {} : { before: false, changes: false, news: false }) })} options={[{ value: '', label: t('notices.choose') }, ...options.guilds.map(g => ({ value: g.id, label: g.name }))]} /></Field>
                                {guild && (
                                    <Field label={t('notices.channel')}>
                                        <select className={area} aria-label={t('notices.channel')} value={d.channelId ?? ''} onChange={e => setDiscord({ channelId: e.target.value || null, channelName: guild.channels.find(x => x.id === e.target.value)?.name ?? '', ...(e.target.value ? {} : { before: false, changes: false, news: false }) })}>
                                            <option value="">{t('notices.choose')}</option>
                                            {d.channelId && !room && <option value={d.channelId}>#{d.channelName}</option>}
                                            {guild.channels.map(x => <option key={x.id} value={x.id} disabled={!x.canPost}>{x.group ? `${x.group} / ` : ''}#{x.name}{x.canPost ? '' : ` (${t('notices.cannotPost')})`}</option>)}
                                        </select>
                                    </Field>
                                )}
                            </Grid2>
                            {guildError && <Notice tone="warn"><p>{t(`errors.${guildError}`, { defaultValue: t('errors.failed') })}</p><button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" onClick={() => loadGuild(() => true)}>{t('notices.retry')}</button></Notice>}
                            {guild && d.channelId && !room && <Notice tone="warn"><p>{t('errors.notice_channel_gone')}</p></Notice>}
                            {guild && (room ? !room.canPost : guild.channels.every(x => !x.canPost)) && <Notice tone="warn"><p>{t('notices.permission')}</p></Notice>}
                            {guild && room && (
                                <Field label={t('notices.role')} hint={t('notices.roleHint')}><Select value={d.roleId ?? ''} onChange={v => setDiscord({ roleId: v || null, roleName: guild.roles.find(x => x.id === v)?.name ?? '' })} options={[{ value: '', label: t('notices.noRole') }, ...(d.roleId && !role ? [{ value: d.roleId, label: `@${d.roleName}` }] : []), ...guild.roles.map(r => ({ value: r.id, label: `@${r.name}` }))]} /></Field>
                            )}
                            {role && !role.canMention && <Notice tone="warn"><p>{t('notices.roleSilent', { role: role.name })}</p></Notice>}
                        </>
                    )}
                    {(canDiscord ? options.guilds.length > 0 : d.channelId) && (
                        <>
                            {!canDiscord && <p className={muted}>{t('notices.goesTo', { guild: d.guildName, channel: d.channelName })}</p>}
                            {canDiscord && noChannel && <p className={muted}>{t('notices.channelFirst')}</p>}
                            <Toggle checked={d.before} disabled={!canDiscord || noChannel} onChange={v => setDiscord({ before: v })} label={t('notices.before')} hint={t('notices.beforeHint')} />
                            {block(d.before, <>{minutes(d.minutes, v => setDiscord({ minutes: v }), !canDiscord)}{text('before')}</>)}
                            <Toggle checked={d.changes} disabled={!canDiscord || noChannel} onChange={v => setDiscord({ changes: v })} label={t('notices.changes')} hint={t('notices.changesHint')} />
                            {block(d.changes, <>{text('moved')}{text('canceled')}</>)}
                            <Toggle checked={d.news} disabled={!canDiscord || noChannel} onChange={v => setDiscord({ news: v })} label={t('notices.news')} hint={t('notices.newsHint')} />
                            {block(d.news, text('news'))}
                            {last('discord')}
                        </>
                    )}
                </div>
            </Card>
            <Card title={t('notices.chatTitle')} description={t('notices.chatDesc')}>
                <div className="space-y-5">
                    {chats.map(x => {
                        const name = x.platform === 'kick' ? 'Kick' : 'Twitch', on = c[x.platform];
                        return (
                            <div key={x.platform} className="space-y-3">
                                <div className="flex flex-wrap items-center justify-between gap-3">
                                    <Toggle checked={on} onChange={v => setChat({ [x.platform]: v })} label={t('notices.chatOn', { name })} />
                                    {on && <button type="button" className="ds-btn ds-btn--secondary ds-btn--sm" disabled={busy || !x.botEnabled} onClick={() => test(x.platform, 'chat')}><Send className="w-4 h-4" />{t('notices.testChat', { name })}</button>}
                                </div>
                                {on && !x.botEnabled && <Notice tone="warn"><p>{t('errors.notice_bot_off')}</p></Notice>}
                                {on && last(x.platform)}
                            </div>
                        );
                    })}
                    {(c.twitch || c.kick) && (
                        <>
                            {minutes(c.minutes, v => setChat({ minutes: v }))}
                            <Message kind="chat" value={c.text} factory={options.defaults.chat} sample={sample(c.minutes, true)} onChange={v => setChat({ text: v })} />
                        </>
                    )}
                </div>
            </Card>
            <Card title={t('notices.launcherTitle')} description={t('notices.launcherDesc')}>
                <div className="space-y-5">
                    <Toggle checked={l.on} onChange={on => setLauncher({ on })} label={t('notices.launcherOn')} hint={t('notices.launcherOnHint')} />
                    {l.on && (
                        <>
                            {minutes(l.minutes, v => setLauncher({ minutes: v }))}
                            <p className={muted}>{t('notices.launcherText')}</p>
                            <Message kind="launcher" title={t('inside.text_es')} value={l.textEs} factory={options.launcher.es} sample={sample(l.minutes, false)} onChange={textEs => setLauncher({ textEs })} />
                            <Message kind="launcher" title={t('inside.text_en')} value={l.textEn} factory={options.launcher.en} sample={sample(l.minutes, false)} onChange={textEn => setLauncher({ textEn })} />
                        </>
                    )}
                </div>
            </Card>
        </div>
    );
}
