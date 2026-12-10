import type { Permission } from '../../../components/dashboard/PermissionPicker';

export type TimeFormat = 'minutes' | 'hours_minutes' | 'full';
export type BotLanguage = 'es' | 'en';

/** Mensaje vacío = el general del canal. */
export interface Milestone { hours: number; message: string }

/** Rango por horas de tiempo histórico. */
export interface Rank { hours: number; name: string }

export interface WatchtimeSettings {
    enabled: boolean;
    commandName: string;
    cooldownGlobal: number;
    cooldownUser: number;
    permission: Permission;
    trackLurkers: boolean;
    minMinutesToRespond: number;
    timeFormat: TimeFormat;
    showPosition: boolean;
    onlyWhenLive: boolean;
    customMessage: string;
    useFirstTimeMessage: boolean;
    firstTimeMessage: string;
    useNotEnoughTimeMessage: boolean;
    notEnoughTimeMessage: string;
    useOfflineMessage: boolean;
    offlineMessage: string;
    // Vacío = el texto de Decatron en el idioma del canal
    topMessage: string;
    topEmptyMessage: string;
    otherMessage: string;
    notFoundMessage: string;
    /** Página pública /watchtime/{canal}. */
    publicRanking: boolean;
    /** Avisos de hitos en el chat. */
    milestonesEnabled: boolean;
    milestones: Milestone[];
    /** Después del último hito, avisar cada tantas horas (0 = no). */
    milestoneEveryHours: number;
    milestoneMessage: string;
    milestoneLurkers: boolean;
    ranksEnabled: boolean;
    ranks: Rank[];
}

/** Lo que manda el servidor además de los ajustes: idioma del bot y textos que usa cuando un campo queda vacío. */
export interface WatchtimeExtras {
    language: BotLanguage;
    /** Login del canal, para el enlace de la página pública. */
    channel: string;
    defaultMessages: { top: string; topEmpty: string; other: string; notFound: string; milestone: string };
    defaultRanks: Rank[];
}

const SETTING_KEYS: (keyof WatchtimeSettings)[] = [
    'enabled', 'commandName', 'cooldownGlobal', 'cooldownUser', 'permission', 'trackLurkers', 'minMinutesToRespond', 'timeFormat', 'showPosition',
    'onlyWhenLive', 'customMessage', 'useFirstTimeMessage', 'firstTimeMessage', 'useNotEnoughTimeMessage', 'notEnoughTimeMessage', 'useOfflineMessage',
    'offlineMessage', 'topMessage', 'topEmptyMessage', 'otherMessage', 'notFoundMessage', 'publicRanking',
    'milestonesEnabled', 'milestones', 'milestoneEveryHours', 'milestoneMessage', 'milestoneLurkers', 'ranksEnabled', 'ranks',
];

export const pickSettings = (api: Record<string, unknown>) =>
    Object.fromEntries(SETTING_KEYS.map(k => [k, api[k]])) as unknown as WatchtimeSettings;

export const TIME_FORMATS: TimeFormat[] = ['minutes', 'hours_minutes', 'full'];
export const MAX_MESSAGE = 500;
// Mismos valores que WatchtimeMilestones.cs
export const MAX_MILESTONES = 50;
export const MAX_MILESTONE_HOURS = 100_000;
export const DEFAULT_MILESTONES = [10, 50, 100, 250, 500, 1000, 1500, 2000, 3000, 5000];

export function milestonesError({ milestones }: WatchtimeSettings): 'hours' | 'repeated' | null {
    if (milestones.some(m => m.hours < 1 || m.hours > MAX_MILESTONE_HOURS)) return 'hours';
    return new Set(milestones.map(m => m.hours)).size !== milestones.length ? 'repeated' : null;
}
/** Tiempo de ejemplo de las vistas previas. */
export const SAMPLE_SECONDS = 3_529_985;

// Mismos valores que WatchtimeRanks.cs
export const MAX_RANKS = 20;
export const MAX_RANK_NAME = 30;

export function ranksError({ ranks }: WatchtimeSettings): 'name' | 'repeated' | null {
    if (ranks.some(r => !r.name.trim())) return 'name';
    return new Set(ranks.map(r => r.hours)).size !== ranks.length ? 'repeated' : null;
}

/** El rango más alto alcanzado; '' sin rangos o si no llega a ninguno. */
export function rankFor(config: WatchtimeSettings, seconds: number): string {
    if (!config.ranksEnabled) return '';
    return config.ranks.filter(r => seconds >= r.hours * 3600).sort((a, b) => b.hours - a.hours)[0]?.name.trim() ?? '';
}

/** Variables que tienen efecto en cada mensaje (mismo reparto que WatchtimeCommand.cs). */
export const VARS = {
    main: ['{user}', '{total}', '{rango}', '{stream}', '{position}', '{position_stream}', '{hours}', '{minutes}', '{seconds}', '{total_minutes}'],
    time: ['{user}', '{total}', '{rango}', '{stream}', '{hours}', '{minutes}', '{seconds}', '{total_minutes}'],
    user: ['{user}'],
    top: ['{user}', '{list}'],
    other: ['{user}', '{target}', '{total}', '{rango}', '{position}', '{hours}', '{minutes}', '{seconds}', '{total_minutes}'],
    notFound: ['{user}', '{target}'],
    milestone: ['{user}', '{milestone}', '{hours}', '{total}', '{rango}', '{position}'],
};

/** Igual que WatchtimeText.FormatDuration del backend. */
export function formatDuration(seconds: number, format: TimeFormat, lang: string, withSeconds = true): string {
    const en = lang.startsWith('en');
    const unit = (n: number, es: string, eng: string) => `${n} ${en ? eng : es}${n === 1 ? '' : 's'}`;
    const min = (n: number) => unit(n, 'minuto', 'minute');
    const hour = (n: number) => unit(n, 'hora', 'hour');
    const s = Math.max(0, Math.floor(seconds));
    const totalMin = Math.floor(s / 60);
    const h = Math.floor(totalMin / 60), m = totalMin % 60;
    if (format === 'minutes') return min(totalMin);
    if (format === 'hours_minutes') return h === 0 ? min(m) : m === 0 ? hour(h) : `${hour(h)} ${min(m)}`;
    // Detallado como !followage: año de 365 días y mes de 30
    const days = Math.floor(s / 86400), rest = (days % 365) % 30, months = Math.floor((days % 365) / 30);
    const parts: string[] = [];
    const add = (n: number, text: string) => { if (n > 0) parts.push(text); };
    add(Math.floor(days / 365), unit(Math.floor(days / 365), 'año', 'year'));
    add(months, `${months} ${en ? (months === 1 ? 'month' : 'months') : (months === 1 ? 'mes' : 'meses')}`);
    add(Math.floor(rest / 7), unit(Math.floor(rest / 7), 'semana', 'week'));
    add(rest % 7, unit(rest % 7, 'día', 'day'));
    add(h % 24, hour(h % 24));
    add(m, min(m));
    if (!withSeconds) { if (!parts.length) parts.push(min(0)); }
    else if (s % 60 > 0 || !parts.length) parts.push(unit(s % 60, 'segundo', 'second'));
    return parts.join(', ');
}

/** Vista previa con datos de ejemplo. Sin posición no quedan paréntesis vacíos, como en el chat. */
export function buildPreview(template: string, config: WatchtimeSettings, lang: BotLanguage, opts: { total?: number; stream?: number; position?: boolean } = {}): string {
    const total = opts.total ?? SAMPLE_SECONDS, stream = opts.stream ?? 5_040;
    const position = opts.position !== false && config.showPosition;
    const pos = (text: string, v: string, value: string) => position ? text.split(v).join(value) : text.split(`(${v})`).join('').split(v).join('');
    const values: Record<string, string> = {
        '{user}': 'ana', '{target}': 'luis',
        '{list}': `1. ana (${formatDuration(SAMPLE_SECONDS, config.timeFormat, lang, false)}) · 2. luis (${formatDuration(2_109_000, config.timeFormat, lang, false)})`,
        '{total}': formatDuration(total, config.timeFormat, lang), '{stream}': formatDuration(stream, config.timeFormat, lang),
        '{hours}': String(Math.floor(total / 3600)), '{minutes}': String(Math.floor(total / 60) % 60), '{seconds}': String(total % 60),
        '{total_minutes}': String(Math.floor(total / 60)),
    };
    let text = template;
    const rank = rankFor(config, total);
    for (const v of ['{rango}', '{rank}']) text = (rank ? text : text.split(`(${v})`).join('').split(`[${v}]`).join('')).split(v).join(rank);
    for (const [k, v] of Object.entries(values)) text = text.split(k).join(v);
    text = pos(text, '{position_stream}', '#1');
    text = pos(text, '{position}', '#2');
    return text.replace(/ {2,}/g, ' ').trim();
}

/** Vista previa de un aviso de hito. La posición sale siempre, aunque el comando no la muestre. */
export function buildMilestonePreview(template: string, hours: number, config: WatchtimeSettings, lang: BotLanguage): string {
    const text = template.split('{milestone}').join(formatDuration(hours * 3600, 'hours_minutes', lang));
    return buildPreview(text, { ...config, showPosition: true }, lang, { total: hours * 3600 });
}
