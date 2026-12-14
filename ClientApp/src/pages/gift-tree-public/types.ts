import type { GiftSize, Zone } from '../../components/gift-tree/art';

// Árbol de regalos — página pública (A4b). Mismos nombres que GiftTreePublicController.

export type GiftViewKey = 'locked' | 'unlocked' | 'opened' | 'hidden' | 'pendingpayment' | 'draft' | 'refunded' | 'cancelled';

export interface PublicGift {
    id: number;
    day: number;
    zone: Zone;
    slot: number | null;
    ornament: string;
    size: GiftSize;
    view: GiftViewKey;
    anonymous: boolean;
    display: string | null;
    avatar: string | null;
    mine: boolean;
    message: string | null;
    hidden: boolean;
    amount: number | null;
    currency: string | null;
    canEdit: boolean;
    canCancel: boolean;
    status: string | null;
    holdUntil: string | null;
    zoneRequested: string | null;
    notifyEmail: string | null;
    hasDrawing: boolean;
    drawingStatus: 'pending' | 'approved' | 'rejected' | null;
    drawingVersion: number;
}

export interface RankingRow { position: number; display: string | null; avatar: string | null; anonymous: boolean; gifts: number; totalUsd: number; mine: boolean }

export interface PublicTree {
    channel: string;
    channelDisplay: string;
    channelAvatar: string | null;
    isOwner: boolean;
    /** Moderación (A5): el streamer, sus editores y los mods que deje el panel. Abrir: solo streamer y editores. */
    access: { canModerate: boolean; canOpen: boolean; openMode: 'manual' | 'auto' };
    testMode: boolean;
    event: {
        year: number; month: number; firstDay: number; lastDay: number; status: 'draft' | 'active' | 'closed'; timeZone: string; currency: string;
        starEnabled: boolean; treeVariant: string; scene: string; treeSlots: number; underSlots: number;
        minAmountUsd: number; sizeMediumUsd: number; sizeLargeUsd: number; sizeGiantUsd: number;
        minAmount: number | null; rateToUsd: number | null; currentDay: number;
    };
    settings: { allowAnonymous: boolean; allowDrawings: boolean; allowEmailNotify: boolean };
    days: { day: number; count: number; unlocked: boolean; unlockAt: string }[];
    gifts: PublicGift[];
    sack: { count: number };
    mine: PublicGift[] | null;
    occupied: { tree: number[]; under: number[] };
    star: {
        giftId: number; anonymous: boolean; display: string | null; avatar: string | null; amountUsd: number;
        /** Lo que puede salir en una imagen para compartir: igual para todos (el anónimo sin nombre ni foto). */
        shared?: { anonymous: boolean; display: string | null; avatar: string | null };
    } | null;
    goals: {
        paidGifts: number;
        list: { threshold: number; decorationKey: string; label: string | null; reached: boolean }[];
        next: { threshold: number; decorationKey: string; label: string | null; remaining: number } | null;
    };
    rankings: { byGifts: RankingRow[]; byUsd: RankingRow[] };
    /** Modo recuerdo e imagen resumen (A8b). over = evento cerrado o último día ya abierto. Opcional por si el backend es anterior. */
    summary?: { people: number; over: boolean };
    payments: { paypal: { clientId: string; currency: string; merchantId: string } | null; mercadoPago: { currency: string; rate: number } | null };
    me: { loggedIn: boolean; canGift: boolean; blocked: boolean; platform: string; display: string; avatar: string | null; email: string | null } | null;
}

/** Un regalo visto por quien modera (GiftTreeModController.Item): siempre con la cuenta real. */
export interface ModGift {
    id: number;
    day: number;
    zone: Zone;
    slot: number | null;
    ornament: string;
    size: GiftSize;
    view: GiftViewKey;
    status: string;
    anonymous: boolean;
    hidden: boolean;
    donor: { display: string; login: string; platform: 'twitch' | 'kick'; avatar: string | null };
    message: string | null;
    amount: number;
    currency: string;
    amountUsd: number;
    hasDrawing: boolean;
    drawingStatus: 'pending' | 'approved' | 'rejected' | null;
    drawingVersion: number;
    paidAt: string | null;
    openedAt: string | null;
    hiddenAt: string | null;
    unlocked: boolean;
    canOpen: boolean;
    reports: number;
}

export interface ModQueue {
    access: { canModerate: boolean; canOpen: boolean; isOwner: boolean };
    openMode: 'manual' | 'auto';
    drawings: ModGift[];
    reports: { id: number; reason: string; createdAt: string; gift: ModGift }[];
    hidden: ModGift[];
    blocked: { id: number; donorPlatform: string; donorDisplay: string; reason: string | null; createdAt: string }[];
    toOpen: ModGift[] | null;
}
