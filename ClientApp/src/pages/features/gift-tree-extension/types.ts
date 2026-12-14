import type { TtsConfig } from '../event-alerts-extension/types/index';
import type { GiftTreeOverlayAppearance } from '../../../components/gift-tree/overlay/model';

// Árbol de regalos — panel del streamer (A3). Mismos nombres que GiftTreeController.

export type TabId = 'guide' | 'event' | 'scene' | 'amounts' | 'goals' | 'opening' | 'voice' | 'reminders' | 'moderation' | 'promotion'
    | 'obsLink' | 'obsEditor' | 'obsScene' | 'obsAlerts' | 'obsOpening' | 'obsTheme' | 'obsText' | 'obsAnim' | 'obsSound';
export type EventStatus = 'draft' | 'active' | 'closed';

export interface GiftTreeEvent {
    id: number;
    year: number;
    month: number;
    firstDay: number;
    lastDay: number;
    status: EventStatus;
    timeZone: string;
    unlockMinute: number;
    currency: string;
    minAmountUsd: number;
    sizeMediumUsd: number;
    sizeLargeUsd: number;
    sizeGiantUsd: number;
    starEnabled: boolean;
    treeVariant: string;
    scene: string;
    treeSlots: number;
    underSlots: number;
}

export interface GiftTreeSettings {
    openMode: 'manual' | 'auto';
    allowAnonymous: boolean;
    allowDrawings: boolean;
    allowEmailNotify: boolean;
    useWordFilter: boolean;
    moderatorRoles: string[];
    remindersEnabled: boolean;
    reminderHours: number[];
    reminderMessage: string;
    announceOpenings: boolean;
    announceGoals: boolean;
    showQrOnOverlay: boolean;
    showBrandOnOverlay: boolean;
    voice: TtsConfig | null;
    /** Overlay de OBS (A6). */
    overlay: GiftTreeOverlayAppearance;
    /** Mensajes del bot en el chat (A7). */
    chat: GiftTreeChatSettings;
}

/** Mensajes del bot en el chat (A7). Texto vacío = el texto por defecto del idioma del canal. */
export interface GiftTreeChatSettings {
    twitch: boolean;
    kick: boolean;
    cooldownSeconds: number;
    reminderGraceMinutes: number;
    reminderOnlyWithGifts: boolean;
    startEnabled: boolean;
    startDelayMinutes: number;
    startMessage: string;
    giftEnabled: boolean;
    giftMinUsd: number;
    giftMessage: string;
    starEnabled: boolean;
    starMessage: string;
    openingMessage: string;
    openingSummaryFrom: number;
    openingSummaryMessage: string;
    goalMessage: string;
}

export type ChatKind = 'reminder' | 'start' | 'gift' | 'star' | 'opening' | 'openingSummary' | 'goal';

export interface ChatLimits {
    maxMessage: number; maxCooldownSeconds: number; maxGraceMinutes: number;
    minStartDelay: number; maxStartDelay: number; minSummaryFrom: number; maxSummaryFrom: number;
}

export interface GiftTreeGoal {
    threshold: number;
    decorationKey: string;
    label?: string | null;
}

export interface GiftTreeServer {
    available: boolean;
    channel: string;
    isOwner: boolean;
    publicUrl: string;
    /** A8d: años con árbol en el canal (del más nuevo al más viejo). */
    years: number[];
    /** A8d: año que ya se puede empezar (en la zona del streamer ya es otro año); null si todavía no. */
    nextYear: number | null;
    /** A8d: borrador recién copiado de ese año. */
    copiedFrom: number | null;
    payments: { paypal: boolean; mercadoPago: boolean; mercadoPagoAvailable: boolean };
    summary: {
        paidGifts: number;
        totalUsd: number;
        sack: number;
        openReports: number;
        pendingDrawings: number;
        hiddenGifts: number;
        blockedDonors: number;
        /** El panel deja moderar a los mods de Twitch pero el token del streamer no tiene permiso para consultarlos. */
        modCheckUnavailable: boolean;
        currentDay: number;
        nextUnlockDay: number | null;
        nextUnlockAt: string | null;
        goalsReached: number;
    };
    catalog: { trees: string[]; scenes: string[]; decorations: string[]; ornaments?: string[]; wraps?: string[] };
    limits: { platformMinUsd: number; maxGoals: number; maxReminderMessage: number; chat?: ChatLimits };
}
