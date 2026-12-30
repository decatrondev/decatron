import { useEffect, useMemo, useState } from 'react';
import api from '../../services/api';
import { Clock, Gift, Bell, MessageSquare, DollarSign, Cpu, Settings, Dices, Mic, Zap, Trophy, Languages, Gamepad2, Smile, Lock, TreePine, Blocks } from 'lucide-react';
import { useNavigate } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { usePermissions } from '../../hooks/usePermissions';
import { usePlanModules } from '../../contexts/PlanModulesContext';

function parseJwtClaims(token: string | null): Record<string, string> {
    if (!token) return {};
    try {
        const base64Url = token.split('.')[1];
        const base64 = base64Url.replace(/-/g, '+').replace(/_/g, '/');
        return JSON.parse(window.atob(base64));
    } catch { return {}; }
}

interface FeatureCard {
    id: string;
    name: string;
    description: string;
    icon: React.ReactNode;
    route: string;
    requiresControlTotal?: boolean;
    buttonLabel?: string;
    // Ya verificado que funciona con una sesion de Kick (resuelve canal/API de
    // forma agnostica de plataforma) — si es false, se marca "Proximamente en
    // Kick" para esa sesion. Ver .dev/plans/UNIFICACION_MULTIPLATAFORMA_PLAN.md
    // seccion 8, item 3.
    kickVerified?: boolean;
    // Módulo del plan que necesita (module.<nombre>); sin él la tarjeta sale marcada «No incluido».
    module?: string;
}

export default function FeaturesHub() {
    const navigate = useNavigate();
    const { hasMinimumLevel } = usePermissions();
    const { has: planHas } = usePlanModules();
    const { t } = useTranslation('layout');
    const { t: tg } = useTranslation('gifttree');
    const { t: tq } = useTranslation('playerqueue');
    const { t: ts } = useTranslation('series');
    // Árbol de regalos: lanzamiento por etapas (solo cuentas de prueba hasta abrir la página pública).
    const [giftTreeAvailable, setGiftTreeAvailable] = useState(false);
    useEffect(() => {
        api.get('/gift-tree/available').then(r => setGiftTreeAvailable(!!r.data?.available)).catch(() => setGiftTreeAvailable(false));
    }, []);

    // Series de Minecraft: solo los canales de prueba hasta que exista la puerta del servidor.
    const [seriesAvailable, setSeriesAvailable] = useState(false);
    useEffect(() => {
        api.get('/series/available').then(r => setSeriesAvailable(!!r.data?.available)).catch(() => setSeriesAvailable(false));
    }, []);

    const isKickSession = useMemo(() => {
        const claims = parseJwtClaims(localStorage.getItem('token'));
        return (claims.AuthProvider || 'twitch') === 'kick';
    }, []);

    const cards: FeatureCard[] = [
        {
            id: 'emotes',
            name: 'Emotes propios',
            description: 'Los emotes de tu comunidad: súbelos, apruébalos y decide quién puede subir los suyos. Se ven en tu overlay de chat',
            icon: <Smile className="w-6 h-6 text-ds-accent-text" />,
            route: '/features/emotes',
            module: 'emotes'
        },
        {
            id: 'timers',
            name: 'Timers',
            description: 'Mensajes automaticos que se envian en intervalos regulares',
            icon: <Clock className="w-6 h-6 text-ds-accent-text" />,
            route: '/features/timers',
            module: 'timers'
        },
        {
            id: 'giveaways',
            name: 'Giveaways',
            description: 'Crea y gestiona sorteos para tu comunidad',
            icon: <Gift className="w-6 h-6 text-ds-accent-text" />,
            route: '/features/giveaways',
            module: 'giveaways'
        },
        {
            id: 'decatron-chat',
            name: 'Decatron Chat',
            description: 'Chat integrado con funciones avanzadas de moderacion',
            icon: <MessageSquare className="w-6 h-6 text-ds-accent-text" />,
            route: '/features/decatron-chat',
            module: 'decatron_chat'
        },
        {
            id: 'tips',
            name: 'Tips',
            description: 'Recibe donaciones de tu comunidad via PayPal',
            icon: <DollarSign className="w-6 h-6 text-ds-accent-text" />,
            route: '/features/tips',
            module: 'tips',
            requiresControlTotal: true
        },
        {
            id: 'gift-tree',
            name: tg('title'),
            description: tg('subtitle'),
            icon: <TreePine className="w-6 h-6 text-ds-accent-text" />,
            route: '/features/gift-tree',
            module: 'tips'
        },
        {
            id: 'player-queue',
            name: tq('title'),
            description: tq('subtitle'),
            icon: <Gamepad2 className="w-6 h-6 text-ds-accent-text" />,
            route: '/features/player-queue',
            module: 'player_queue'
        },
        {
            id: 'series',
            name: ts('title'),
            description: ts('subtitle'),
            icon: <Blocks className="w-6 h-6 text-ds-accent-text" />,
            route: '/features/series',
            module: 'series'
        },
        {
            id: 'speak-chat',
            name: 'Speak Chat',
            description: 'Lee los mensajes del chat en voz alta con voz estándar o premium',
            icon: <Mic className="w-6 h-6 text-ds-accent-text" />,
            route: '/features/speak-chat',
            module: 'tts'
        },
        {
            id: 'gacha',
            name: 'Gacha System',
            description: 'Sistema de cartas coleccionables con donaciones y probabilidades',
            icon: <Dices className="w-6 h-6 text-ds-accent-text" />,
            route: '/features/gacha',
            module: 'gacha'
        },
        {
            id: 'torneos',
            name: 'Torneos',
            description: 'Torneo de LoL estilo SoloQ Climb con ranking en vivo (Milestone 0, en desarrollo)',
            icon: <Trophy className="w-6 h-6 text-ds-accent-text" />,
            route: '/features/torneos',
            module: 'tournaments'
        },
        {
            id: 'spirits',
            name: 'Fortnite Spirit Tracker',
            description: 'Colección visual de Fortnite Spirits. Tus viewers trackean cuáles tienen con comandos de Twitch y Discord',
            icon: <Zap className="w-6 h-6 text-ds-accent-text" />,
            route: '/me/spirits',
            module: 'spirits',
            buttonLabel: 'Ver colección',
            kickVerified: true // Es por cuenta, no por canal — ver plan seccion 8.10.
        },
        {
            id: 'live-translation',
            name: 'Traducción en vivo',
            description: 'Tus viewers te escuchan doblado a su idioma desde la extensión; cada uno elige el suyo y nadie más lo nota',
            icon: <Languages className="w-6 h-6 text-ds-accent-text" />,
            route: '/features/live-translation',
            module: 'live_translation'
        },
        {
            id: 'lol-coach',
            name: 'Decatron Coach · LoL',
            description: 'Un coach con IA que comenta tu selección de campeón, te da runas y build al lockear y opina al terminar. Con Decatron Desktop',
            icon: <Gamepad2 className="w-6 h-6 text-ds-accent-text" />,
            route: '/features/lol-coach',
            module: 'lol_coach'
        },
        {
            id: 'decatron-ai',
            name: 'Decatron AI',
            description: 'Inteligencia artificial para tu bot con respuestas contextuales',
            icon: <Cpu className="w-6 h-6 text-ds-accent-text" />,
            route: '/features/decatron-ai',
            module: 'decatron_ai',
            requiresControlTotal: true
        }
    ];

    const visibleCards = cards.filter(card =>
        (card.id !== 'gift-tree' || giftTreeAvailable) &&
        (card.id !== 'series' || seriesAvailable) &&
        (!card.requiresControlTotal || hasMinimumLevel('control_total')) && (!card.module || planHas(card.module))
    );

    return (
        <div className="panel-scale space-y-6">
            <div className="flex items-center justify-between">
                <div>
                    <h1 className="text-3xl font-black text-ds-text">Funciones</h1>
                    <p className="text-ds-soft mt-2">
                        Configura las funciones de tu bot
                    </p>
                </div>
            </div>

            <div className="grid grid-cols-1 md:grid-cols-2 lg:grid-cols-3 xl:grid-cols-4 gap-6 max-w-7xl">
                {visibleCards.map((card) => {
                    const notIncluded = !!card.module && !planHas(card.module);
                    const kickUnverified = !notIncluded && isKickSession && !card.kickVerified;

                    return (
                        <div
                            key={card.id}
                            className={`bg-ds-surface rounded-lg p-6 border border-ds-border transition-all ${kickUnverified || notIncluded ? 'opacity-60' : ''}`}
                            title={kickUnverified ? 'Todavía no verificado para Kick — se habilita de a uno, card por card.' : undefined}
                        >
                            <div className="flex items-start justify-between mb-4">
                                <div className="flex-1">
                                    <div className="flex items-center gap-3 mb-2">
                                        {card.icon}
                                        <h3 className="text-xl font-black text-ds-text">
                                            {card.name}
                                        </h3>
                                    </div>
                                    <p className="text-sm text-ds-soft">
                                        {card.description}
                                    </p>
                                </div>
                                {kickUnverified && (
                                    <div className="shrink-0 px-2 py-0.5 rounded-full text-[10px] font-bold whitespace-nowrap bg-ds-raised text-ds-accent-text">
                                        Próximamente en Kick
                                    </div>
                                )}
                            </div>

                            {notIncluded && (
                                <p className="mb-4 -mt-2 text-xs font-bold text-ds-soft flex items-center gap-1.5"><Lock className="w-3.5 h-3.5" aria-hidden />{t('planModules.badge')}</p>
                            )}
                            <div className="flex items-center justify-end pt-4 border-t border-ds-border">
                                {notIncluded ? (
                                    <button disabled className="ds-btn ds-btn--secondary">
                                        <Settings className="w-4 h-4" />
                                        {t('planModules.unavailable')}
                                    </button>
                                ) : kickUnverified ? (
                                    <button
                                        disabled
                                        className="ds-btn ds-btn--secondary"
                                    >
                                        <Settings className="w-4 h-4" />
                                        Próximamente
                                    </button>
                                ) : (
                                    <button
                                        onClick={() => navigate(card.route)}
                                        className="ds-btn ds-btn--primary"
                                    >
                                        <Settings className="w-4 h-4" />
                                        {card.buttonLabel ?? 'Configurar'}
                                    </button>
                                )}
                            </div>
                        </div>
                    );
                })}
            </div>
        </div>
    );
}
