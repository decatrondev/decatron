// Cola de jugadores — tipos del panel (/features/player-queue). Espejo de PlayerQueueController / PlayerQueueSettings.

export type TabId = 'guide' | 'live' | 'modes' | 'entry' | 'points' | 'rotation' | 'commands' | 'messages' | 'history'
    | 'obsLink' | 'obsEditor' | 'obsContent' | 'obsStyle' | 'obsAnim';

export type RoleName = 'everyone' | 'subscriber' | 'vip' | 'moderator' | 'lead_moderator' | 'broadcaster';
export type CommandAction = 'join' | 'leave' | 'list' | 'ready' | 'open' | 'close' | 'next' | 'remove' | 'clear' | 'mode';
export type CommandNames = Record<CommandAction, string[]>;

export interface RewardSettings {
    title: string;
    cost: number;
    prompt: string;
    requireInput: boolean;
    color: string;
    pauseWhenClosed: boolean;
    onTwitch: boolean;
    onKick: boolean;
    globalCooldownSeconds: number;
    maxPerStream: number;
    maxPerUserPerStream: number;
}

export interface QueueSettings {
    enabled: boolean;
    commands: CommandNames;
    joinRole: RoleName;
    manageRole: RoleName;
    messages: Record<string, string>;
    listCooldownSeconds: number;
    listMaxNames: number;
    announceAllPlatforms: boolean;
    panelAnnounces: boolean;
    kickFollowersMode: 'open' | 'known';
    commandEnabled: boolean;
    pointsEnabled: boolean;
    reward: RewardSettings;
    pointsGivePriority: boolean;
    subsVipPriority: boolean;
    followersOnly: boolean;
    maxSize: number;
    roleRequired: boolean;
    roleStrict: boolean;
    clearOnStreamEnd: boolean;
    closeOnStreamEnd: boolean;
    waitAfterPlayEnabled: boolean;
    waitMatches: number;
    gamesPerTurnEnabled: boolean;
    gamesPerTurn: number;
    readyCheckEnabled: boolean;
    readyTimeoutMinutes: number;
    maxMissedCalls: number;
    autoAdvanceLol: boolean;
}

export interface QueueMode {
    id: number;
    game: 'lol' | 'other';
    templateKey: string | null;
    name: string;
    slots: number;
    usesRoles: boolean;
    roles: string[];
    asksGameAccount: boolean;
    sortOrder: number;
}

export type EntryStatus = 'waiting' | 'called' | 'playing';

export interface QueueEntry {
    id: number;
    platform: 'twitch' | 'kick';
    login: string;
    displayName: string;
    gameAccount: string | null;
    role: string | null;
    prioritized: boolean;
    source: 'command' | 'points' | 'manual';
    status: EntryStatus;
    gamesThisTurn: number;
    missedCalls: number;
    joinedAt: string;
    calledAt: string | null;
    callDeadline: string | null;
    startedAt: string | null;
    redemption: string | null;
    playedThisSession: number;
}

export interface LiveState {
    isOpen: boolean;
    openedAt: string | null;
    activeModeId: number | null;
    matchCounter: number;
    missingRoles: string[];
    maxSize: number;
    group: QueueEntry[];
    waiting: QueueEntry[];
    sessionPlays: number;
    now: string;
}

export interface QueueLimits {
    tier: string;
    maxQueueSize: number;
    maxCustomModes: number;
    maxDesigns: number;
    /** 0 = sin tope */
    historyDays: number;
    canHidePromo: boolean;
}

export interface Conflict { name: string; with: 'queue' | 'bot' | 'custom' }

/** Código por plataforma de PlayerQueueRewards.SyncAsync. */
export type RewardCode = 'ok' | 'removed' | 'off' | 'not_linked' | 'not_affiliate' | 'reauth' | 'duplicate_title' | 'limit' | 'error';
export type RewardResult = Partial<Record<'twitch' | 'kick', RewardCode>>;

export interface QueueServer {
    ownerId: number;
    channel: string | null;
    hasTwitch: boolean;
    hasKick: boolean;
    lang: 'es' | 'en';
    limits: QueueLimits;
    reward: { twitchCreated: boolean; kickCreated: boolean; defaultTitle: string; defaultPrompt: string };
    messageKeys: string[];
    defaultMessages: Record<string, string>;
    roleOrder: RoleName[];
    lolRoles: string[];
}

export interface HistoryRow {
    id: number;
    platform: 'twitch' | 'kick';
    login: string;
    displayName: string;
    modeName: string;
    matchNumber: number;
    playedAt: string;
}
