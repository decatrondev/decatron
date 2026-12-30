import type { ComponentType } from 'react';
import {
    Book, HelpCircle, Rocket, Grid, MessageSquare, Plug, Zap, Code, Variable, Monitor, Dice6,
    Clock, Bell, Gift, Volume2, DollarSign, Shield, Sparkles, Music, Gamepad2, Radio, Cat,
    BarChart3, Users, Code2, Settings, Lock, ListMusic, SlidersHorizontal, Terminal, Palette, History, PlayCircle, Disc, Coins, Trophy, MessageSquareText, Crosshair, Languages, Download, Mic, Tv2, Bot, UserCircle, Globe, Clapperboard, Megaphone, AtSign, TreePine, Server,
} from 'lucide-react';

// REGISTRO ÚNICO de las páginas de documentación. De aquí salen el menú lateral, las tarjetas de
// los inicios y el buscador del centro de ayuda. Para agregar una página:
//   1. Crear el componente y su <Route> en App.tsx.
//   2. Agregar una entrada aquí.
//   3. Agregar su título y descripción en public/locales/{es,en}/docs.json → pages.<id>.
// `node .dev/tools/docs_registry_check.mjs` avisa si algo de esto quedó a medias.

export type DocScope = 'public' | 'private';
export type DocGroup = 'start' | 'commands' | 'reference' | 'modules' | 'features' | 'song-request' | 'wheel' | 'tournament' | 'moderation' | 'translation' | 'discord' | 'spirits' | 'chat' | 'speak' | 'credits' | 'plans' | 'kick' | 'accounts' | 'coach' | 'gift-tree' | 'player-queue' | 'overlays' | 'settings';
export type DocColor = 'blue' | 'green' | 'yellow' | 'purple' | 'red' | 'pink' | 'orange' | 'cyan';

export interface DocPage {
    /** Clave de i18n: docs.json → pages.<id>.title / .description */
    id: string;
    /** Dónde aparece: la web pública (/docs/…), el panel (/dashboard/docs/…) o ambos. */
    scopes: DocScope[];
    group: DocGroup;
    /** Ruta relativa a la base del scope ('' = el inicio). */
    path: string;
    icon: ComponentType<{ className?: string }>;
    color: DocColor;
}

export const DOC_BASE: Record<DocScope, string> = {
    public: '/docs',
    private: '/dashboard/docs',
};

export function docUrl(scope: DocScope, path: string): string {
    return path ? `${DOC_BASE[scope]}/${path}` : DOC_BASE[scope];
}

export const DOC_GROUP_ORDER: Record<DocScope, DocGroup[]> = {
    public: ['start', 'commands', 'modules', 'reference'],
    private: ['start', 'commands', 'reference', 'features', 'song-request', 'wheel', 'tournament', 'moderation', 'translation', 'discord', 'spirits', 'chat', 'speak', 'credits', 'plans', 'kick', 'accounts', 'coach', 'gift-tree', 'player-queue', 'overlays', 'settings'],
};

const both: DocScope[] = ['public', 'private'];
const pub: DocScope[] = ['public'];
const priv: DocScope[] = ['private'];

export const DOC_PAGES: DocPage[] = [
    // — Inicio —
    { id: 'home', scopes: pub, group: 'start', path: '', icon: Book, color: 'blue' },
    { id: 'help-center', scopes: priv, group: 'start', path: '', icon: HelpCircle, color: 'blue' },
    { id: 'about', scopes: pub, group: 'start', path: 'about', icon: HelpCircle, color: 'blue' },
    { id: 'getting-started', scopes: pub, group: 'start', path: 'getting-started', icon: Rocket, color: 'green' },
    { id: 'features', scopes: pub, group: 'start', path: 'features', icon: Grid, color: 'cyan' },
    { id: 'faq', scopes: pub, group: 'start', path: 'faq', icon: MessageSquare, color: 'purple' },

    // — Comandos —
    { id: 'commands-default', scopes: both, group: 'commands', path: 'commands/default', icon: Zap, color: 'blue' },
    { id: 'commands-custom', scopes: both, group: 'commands', path: 'commands/custom', icon: MessageSquare, color: 'green' },
    { id: 'commands-micro', scopes: both, group: 'commands', path: 'commands/microcommands', icon: Zap, color: 'yellow' },
    { id: 'commands-scripting', scopes: both, group: 'commands', path: 'commands/scripting', icon: Code, color: 'purple' },
    { id: 'commands-watchtime', scopes: priv, group: 'commands', path: 'commands/watchtime', icon: Clock, color: 'blue' },
    { id: 'commands-public', scopes: priv, group: 'commands', path: 'commands/public', icon: Globe, color: 'green' },
    { id: 'commands-clip', scopes: both, group: 'commands', path: 'commands/clip', icon: Clapperboard, color: 'orange' },
    { id: 'ruleta', scopes: priv, group: 'commands', path: 'commands/ruleta', icon: Crosshair, color: 'red' },

    // — Referencia —
    { id: 'variables', scopes: both, group: 'reference', path: 'variables', icon: Variable, color: 'blue' },
    { id: 'overlay-shoutout', scopes: both, group: 'reference', path: 'overlays/shoutout', icon: Monitor, color: 'purple' },
    { id: 'overlay-gacha', scopes: both, group: 'reference', path: 'overlays/gacha', icon: Dice6, color: 'orange' },
    { id: 'api', scopes: pub, group: 'reference', path: 'api', icon: Plug, color: 'green' },

    // — Solo con cuenta: guías de módulos —
    { id: 'timer', scopes: priv, group: 'features', path: 'features/timer', icon: Clock, color: 'blue' },
    { id: 'event-alerts', scopes: priv, group: 'features', path: 'features/event-alerts', icon: Bell, color: 'red' },
    { id: 'giveaway', scopes: priv, group: 'features', path: 'features/giveaway', icon: Gift, color: 'pink' },
    { id: 'sound-alerts', scopes: priv, group: 'features', path: 'features/sound-alerts', icon: Volume2, color: 'orange' },
    { id: 'tips', scopes: priv, group: 'features', path: 'features/tips', icon: DollarSign, color: 'green' },
    { id: 'shoutout', scopes: priv, group: 'features', path: 'features/shoutout', icon: MessageSquare, color: 'purple' },
    { id: 'promo', scopes: priv, group: 'features', path: 'features/promo', icon: Megaphone, color: 'blue' },
    { id: 'ai', scopes: priv, group: 'features', path: 'features/ai', icon: Sparkles, color: 'purple' },
    { id: 'now-playing', scopes: priv, group: 'features', path: 'features/now-playing', icon: Music, color: 'green' },
    { id: 'game-overlays', scopes: priv, group: 'features', path: 'features/game-overlays', icon: Gamepad2, color: 'blue' },
    { id: 'live-overlay', scopes: priv, group: 'features', path: 'features/live-overlay', icon: Radio, color: 'green' },
    { id: 'pets', scopes: priv, group: 'features', path: 'features/pets', icon: Cat, color: 'orange' },
    { id: 'decatron-chat', scopes: priv, group: 'features', path: 'features/decatron-chat', icon: MessageSquare, color: 'blue' },
    { id: 'analytics', scopes: priv, group: 'features', path: 'features/analytics', icon: BarChart3, color: 'blue' },
    { id: 'followers', scopes: priv, group: 'features', path: 'features/followers', icon: Users, color: 'purple' },
    { id: 'developer', scopes: priv, group: 'features', path: 'features/developer', icon: Code2, color: 'blue' },
    { id: 'gacha', scopes: priv, group: 'features', path: 'features/gacha', icon: Dice6, color: 'orange' },

    // — Módulos (visión general pública) —
    { id: 'sr-overview', scopes: pub, group: 'modules', path: 'song-request', icon: Music, color: 'blue' },

    { id: 'wheel-overview', scopes: pub, group: 'modules', path: 'wheel', icon: Disc, color: 'blue' },
    { id: 'multiview', scopes: pub, group: 'modules', path: 'multiview', icon: Tv2, color: 'blue' },
    { id: 'personal-page-overview', scopes: pub, group: 'modules', path: 'personal-page', icon: AtSign, color: 'blue' },
    { id: 'integrations-overview', scopes: pub, group: 'modules', path: 'integrations', icon: Plug, color: 'cyan' },
    { id: 'gift-tree-overview', scopes: pub, group: 'modules', path: 'gift-tree', icon: TreePine, color: 'green' },
    { id: 'player-queue-overview', scopes: pub, group: 'modules', path: 'player-queue', icon: Users, color: 'blue' },

    { id: 'tournament-overview', scopes: pub, group: 'modules', path: 'tournaments', icon: Trophy, color: 'blue' },

    { id: 'moderation-overview', scopes: pub, group: 'modules', path: 'moderation', icon: Shield, color: 'red' },

    { id: 'translation-overview', scopes: pub, group: 'modules', path: 'translation', icon: Languages, color: 'blue' },

    { id: 'discord-overview', scopes: pub, group: 'modules', path: 'discord', icon: MessageSquareText, color: 'purple' },

    { id: 'spirits-overview', scopes: pub, group: 'modules', path: 'spirits', icon: Sparkles, color: 'orange' },

    { id: 'chat-overview', scopes: pub, group: 'modules', path: 'chat', icon: MessageSquare, color: 'green' },

    { id: 'speak-overview', scopes: pub, group: 'modules', path: 'speak-chat', icon: Mic, color: 'purple' },

    { id: 'credits-overview', scopes: pub, group: 'modules', path: 'credits', icon: Coins, color: 'yellow' },

    { id: 'plans-overview', scopes: pub, group: 'modules', path: 'plans', icon: Zap, color: 'yellow' },

    { id: 'kick-overview', scopes: pub, group: 'modules', path: 'kick', icon: Radio, color: 'green' },

    { id: 'accounts-overview', scopes: pub, group: 'modules', path: 'game-accounts', icon: Gamepad2, color: 'blue' },

    { id: 'coach-overview', scopes: pub, group: 'modules', path: 'lol-coach', icon: Bot, color: 'purple' },

    { id: 'account-overview', scopes: pub, group: 'modules', path: 'account', icon: UserCircle, color: 'blue' },

    { id: 'coins-overview', scopes: pub, group: 'modules', path: 'coins', icon: Coins, color: 'yellow' },

    // — Rueda y Sorteo: manual con cuenta —
    { id: 'multiview-guide', scopes: priv, group: 'features', path: 'multiview', icon: Tv2, color: 'blue' },
    { id: 'personal-page-guide', scopes: priv, group: 'features', path: 'personal-page', icon: AtSign, color: 'blue' },
    { id: 'integrations-guide', scopes: priv, group: 'features', path: 'integrations', icon: Plug, color: 'cyan' },
    { id: 'wheel-setup', scopes: priv, group: 'wheel', path: 'wheel/setup', icon: PlayCircle, color: 'blue' },
    { id: 'wheel-prizes', scopes: priv, group: 'wheel', path: 'wheel/prizes', icon: Gift, color: 'blue' },
    { id: 'wheel-credits', scopes: priv, group: 'wheel', path: 'wheel/credits', icon: Coins, color: 'blue' },
    { id: 'wheel-raffle', scopes: priv, group: 'wheel', path: 'wheel/raffle', icon: Trophy, color: 'blue' },
    { id: 'wheel-commands', scopes: priv, group: 'wheel', path: 'wheel/commands', icon: MessageSquareText, color: 'blue' },
    { id: 'wheel-look', scopes: priv, group: 'wheel', path: 'wheel/look', icon: Palette, color: 'blue' },

    // — Árbol de regalos: manual con cuenta —
    { id: 'gift-tree-setup', scopes: priv, group: 'gift-tree', path: 'gift-tree/setup', icon: PlayCircle, color: 'green' },
    { id: 'gift-tree-look', scopes: priv, group: 'gift-tree', path: 'gift-tree/look', icon: Palette, color: 'green' },
    { id: 'gift-tree-moderation', scopes: priv, group: 'gift-tree', path: 'gift-tree/moderation', icon: Shield, color: 'green' },
    { id: 'gift-tree-overlay', scopes: priv, group: 'gift-tree', path: 'gift-tree/overlay', icon: Monitor, color: 'green' },
    { id: 'gift-tree-chat', scopes: priv, group: 'gift-tree', path: 'gift-tree/chat', icon: MessageSquareText, color: 'green' },
    { id: 'gift-tree-after', scopes: priv, group: 'gift-tree', path: 'gift-tree/after', icon: Download, color: 'green' },
    { id: 'player-queue-setup', scopes: priv, group: 'player-queue', path: 'player-queue/setup', icon: PlayCircle, color: 'blue' },
    { id: 'player-queue-modes', scopes: priv, group: 'player-queue', path: 'player-queue/modes', icon: SlidersHorizontal, color: 'blue' },
    { id: 'player-queue-entry', scopes: priv, group: 'player-queue', path: 'player-queue/entry', icon: Coins, color: 'blue' },
    { id: 'player-queue-commands', scopes: priv, group: 'player-queue', path: 'player-queue/commands', icon: MessageSquareText, color: 'blue' },
    { id: 'player-queue-overlay', scopes: priv, group: 'player-queue', path: 'player-queue/overlay', icon: Monitor, color: 'blue' },

    // — Torneos: manual con cuenta —
    { id: 'tournament-setup', scopes: priv, group: 'tournament', path: 'tournaments/setup', icon: PlayCircle, color: 'blue' },
    { id: 'tournament-registration', scopes: priv, group: 'tournament', path: 'tournaments/registration', icon: Users, color: 'blue' },
    { id: 'tournament-aram', scopes: priv, group: 'tournament', path: 'tournaments/aram', icon: Gamepad2, color: 'blue' },
    { id: 'tournament-fortnite', scopes: priv, group: 'tournament', path: 'tournaments/fortnite', icon: Crosshair, color: 'blue' },
    { id: 'tournament-punishments', scopes: priv, group: 'tournament', path: 'tournaments/punishments', icon: Shield, color: 'blue' },
    { id: 'tournament-prizes', scopes: priv, group: 'tournament', path: 'tournaments/prizes', icon: Gift, color: 'blue' },
    { id: 'tournament-look', scopes: priv, group: 'tournament', path: 'tournaments/look', icon: Palette, color: 'blue' },
    { id: 'tournament-discord', scopes: priv, group: 'tournament', path: 'tournaments/discord', icon: MessageSquareText, color: 'blue' },

    // — Moderación: manual con cuenta —
    { id: 'moderation-setup', scopes: priv, group: 'moderation', path: 'moderation/setup', icon: PlayCircle, color: 'red' },
    { id: 'moderation-words', scopes: priv, group: 'moderation', path: 'moderation/words', icon: MessageSquare, color: 'red' },
    { id: 'moderation-links', scopes: priv, group: 'moderation', path: 'moderation/links', icon: Plug, color: 'red' },
    { id: 'moderation-spam', scopes: priv, group: 'moderation', path: 'moderation/spam', icon: Zap, color: 'red' },
    { id: 'moderation-raids', scopes: priv, group: 'moderation', path: 'moderation/raids', icon: Radio, color: 'red' },
    { id: 'moderation-commands', scopes: priv, group: 'moderation', path: 'moderation/commands', icon: Terminal, color: 'red' },
    { id: 'moderation-bots', scopes: priv, group: 'moderation', path: 'moderation/bots', icon: Users, color: 'red' },

    // — Traducción en vivo, Desktop y extensión: manual con cuenta —
    { id: 'translation-setup', scopes: priv, group: 'translation', path: 'translation/setup', icon: PlayCircle, color: 'blue' },
    { id: 'translation-config', scopes: priv, group: 'translation', path: 'translation/config', icon: SlidersHorizontal, color: 'blue' },
    { id: 'translation-credits', scopes: priv, group: 'translation', path: 'translation/credits', icon: Coins, color: 'blue' },
    { id: 'translation-desktop', scopes: priv, group: 'translation', path: 'translation/desktop', icon: Download, color: 'blue' },
    { id: 'translation-extension', scopes: priv, group: 'translation', path: 'translation/extension', icon: Monitor, color: 'blue' },

    // — Discord: manual con cuenta —
    { id: 'discord-setup', scopes: priv, group: 'discord', path: 'discord/setup', icon: PlayCircle, color: 'purple' },
    { id: 'discord-server', scopes: priv, group: 'discord', path: 'discord/server', icon: Server, color: 'purple' },
    { id: 'discord-alerts', scopes: priv, group: 'discord', path: 'discord/alerts', icon: Bell, color: 'purple' },
    { id: 'discord-welcome', scopes: priv, group: 'discord', path: 'discord/welcome', icon: Users, color: 'purple' },
    { id: 'discord-levels', scopes: priv, group: 'discord', path: 'discord/levels', icon: Zap, color: 'purple' },
    { id: 'discord-rewards', scopes: priv, group: 'discord', path: 'discord/rewards', icon: Gift, color: 'purple' },
    { id: 'discord-commands', scopes: priv, group: 'discord', path: 'discord/commands', icon: Terminal, color: 'purple' },

    // — Fortnite Spirits: manual con cuenta —
    { id: 'spirits-collection', scopes: priv, group: 'spirits', path: 'spirits/collection', icon: Sparkles, color: 'orange' },
    { id: 'spirits-commands', scopes: priv, group: 'spirits', path: 'spirits/commands', icon: Terminal, color: 'orange' },
    { id: 'spirits-notices', scopes: priv, group: 'spirits', path: 'spirits/notices', icon: Bell, color: 'orange' },

    // — Chat en pantalla y emotes: manual con cuenta —
    { id: 'chat-setup', scopes: priv, group: 'chat', path: 'chat/setup', icon: PlayCircle, color: 'green' },
    { id: 'chat-look', scopes: priv, group: 'chat', path: 'chat/look', icon: Palette, color: 'green' },
    { id: 'chat-bubbles', scopes: priv, group: 'chat', path: 'chat/bubbles', icon: Sparkles, color: 'green' },
    { id: 'chat-filters', scopes: priv, group: 'chat', path: 'chat/filters', icon: SlidersHorizontal, color: 'green' },
    { id: 'chat-emotes', scopes: priv, group: 'chat', path: 'chat/emotes', icon: Grid, color: 'green' },
    { id: 'chat-own-emotes', scopes: priv, group: 'chat', path: 'chat/own-emotes', icon: Users, color: 'green' },

    // — Speak Chat: manual con cuenta —
    { id: 'speak-setup', scopes: priv, group: 'speak', path: 'speak-chat/setup', icon: PlayCircle, color: 'purple' },
    { id: 'speak-activation', scopes: priv, group: 'speak', path: 'speak-chat/activation', icon: Zap, color: 'purple' },
    { id: 'speak-voice', scopes: priv, group: 'speak', path: 'speak-chat/voice', icon: Volume2, color: 'purple' },
    { id: 'speak-filters', scopes: priv, group: 'speak', path: 'speak-chat/filters', icon: SlidersHorizontal, color: 'purple' },

    // — Créditos, compras y comprobantes: manual con cuenta —
    { id: 'credits-balance', scopes: priv, group: 'credits', path: 'credits/balance', icon: Coins, color: 'yellow' },
    { id: 'credits-buy', scopes: priv, group: 'credits', path: 'credits/buy', icon: DollarSign, color: 'yellow' },
    { id: 'credits-billing', scopes: priv, group: 'credits', path: 'credits/billing', icon: Book, color: 'yellow' },
    { id: 'coins', scopes: priv, group: 'credits', path: 'credits/coins', icon: Coins, color: 'yellow' },

    // — Planes y apoyo: manual con cuenta —
    { id: 'plans-buy', scopes: priv, group: 'plans', path: 'plans/buy', icon: DollarSign, color: 'yellow' },
    { id: 'plans-plans', scopes: priv, group: 'plans', path: 'plans/plans', icon: Sparkles, color: 'yellow' },

    // — Kick: manual con cuenta —
    { id: 'kick-connect', scopes: priv, group: 'kick', path: 'kick/connect', icon: Plug, color: 'green' },
    { id: 'kick-features', scopes: priv, group: 'kick', path: 'kick/features', icon: Grid, color: 'green' },

    // — Cuentas de juego: manual con cuenta —
    { id: 'accounts-riot', scopes: priv, group: 'accounts', path: 'game-accounts/riot', icon: Gamepad2, color: 'blue' },
    { id: 'accounts-epic', scopes: priv, group: 'accounts', path: 'game-accounts/epic', icon: Crosshair, color: 'blue' },

    // — Coach de LoL: manual con cuenta —
    { id: 'coach-setup', scopes: priv, group: 'coach', path: 'lol-coach/setup', icon: PlayCircle, color: 'purple' },
    { id: 'coach-behavior', scopes: priv, group: 'coach', path: 'lol-coach/behavior', icon: Volume2, color: 'purple' },
    { id: 'coach-commands', scopes: priv, group: 'coach', path: 'lol-coach/commands', icon: Terminal, color: 'purple' },

    // — Song Request: manual con cuenta —
    { id: 'sr-setup', scopes: priv, group: 'song-request', path: 'song-request/setup', icon: PlayCircle, color: 'blue' },
    { id: 'sr-requests', scopes: priv, group: 'song-request', path: 'song-request/requests', icon: SlidersHorizontal, color: 'blue' },
    { id: 'sr-playlists', scopes: priv, group: 'song-request', path: 'song-request/playlists', icon: ListMusic, color: 'blue' },
    { id: 'sr-commands', scopes: priv, group: 'song-request', path: 'song-request/commands', icon: Terminal, color: 'blue' },
    { id: 'sr-overlay', scopes: priv, group: 'song-request', path: 'song-request/overlay', icon: Palette, color: 'blue' },
    { id: 'sr-library', scopes: priv, group: 'song-request', path: 'song-request/library', icon: History, color: 'blue' },

    // — Overlays y configuración (solo con cuenta) —
    { id: 'overlays-guide', scopes: priv, group: 'overlays', path: 'overlays', icon: Monitor, color: 'purple' },
    { id: 'settings', scopes: priv, group: 'settings', path: 'settings', icon: Settings, color: 'blue' },
    { id: 'platforms', scopes: priv, group: 'settings', path: 'platforms', icon: UserCircle, color: 'blue' },
    { id: 'language', scopes: priv, group: 'settings', path: 'language', icon: Languages, color: 'blue' },
    { id: 'permissions', scopes: priv, group: 'settings', path: 'permissions', icon: Lock, color: 'red' },
];

export function pagesFor(scope: DocScope, group?: DocGroup): DocPage[] {
    return DOC_PAGES.filter(p => p.scopes.includes(scope) && (!group || p.group === group));
}

