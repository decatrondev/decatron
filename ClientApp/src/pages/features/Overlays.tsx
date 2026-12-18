import { useState, useMemo, useEffect } from 'react';
import api from '../../services/api';
import { Lock, Users, Settings, Sparkles, Clock, Gift, Volume2, Bell, Music, ChevronDown, Disc3, Gamepad2, Radio, Cat, ListMusic, MessageSquare, Megaphone, TreePine, ListOrdered } from 'lucide-react';
import { useNavigate } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { usePermissions } from '../../hooks/usePermissions';
import { usePlanModules } from '../../contexts/PlanModulesContext';

// Módulo del plan que necesita cada tarjeta (las que no están aquí dependen solo de module.overlays).
const OVERLAY_MODULE: Record<string, string> = {
    chat: 'ov_chat', shoutout: 'ov_shoutout', 'sound-alerts': 'ov_sound_alerts', 'event-alerts': 'ov_event_alerts', 'now-playing': 'ov_now_playing', live: 'ov_live', promo: 'ov_promo', gacha: 'gacha',
    timer: 'timers', giveaways: 'giveaways', 'gift-tree': 'tips', 'player-queue': 'player_queue', 'song-request': 'song_request', games: 'game_overlays', pets: 'pets', wheel: 'roulette',
};

function parseJwtClaims(token: string | null): Record<string, string> {
    if (!token) return {};
    try {
        const base64Url = token.split('.')[1];
        const base64 = base64Url.replace(/-/g, '+').replace(/_/g, '/');
        return JSON.parse(window.atob(base64));
    } catch { return {}; }
}

interface Overlay {
    id: string;
    name: string;
    description: string;
    status: 'active' | 'coming-soon';
    icon: React.ReactNode;
    features: string[];
    usage?: string;
    /** true = funciona en Kick desde el día uno (no aplica el gate "Próximamente en Kick"). */
    kickReady?: boolean;
}

export default function Overlays() {
    const { t } = useTranslation(['overlays', 'common']);
    const { hasMinimumLevel, loading } = usePermissions();
    const { has: planHas } = usePlanModules();
    const navigate = useNavigate();

    // Ninguno de estos overlays fue verificado todavia contra una sesion de
    // Kick (URLs de OBS, resolucion de canal, etc.) — se marcan todos como
    // "Proximamente en Kick" y se habilitan de a uno, mismo criterio que
    // Default Commands (plan seccion 8.17).
    const isKickSession = useMemo(() => {
        const claims = parseJwtClaims(localStorage.getItem('token'));
        return (claims.AuthProvider || 'twitch') === 'kick';
    }, []);

    // Árbol de regalos: lanzamiento por etapas (mismo criterio que la tarjeta de /features)
    const [giftTreeAvailable, setGiftTreeAvailable] = useState(false);
    useEffect(() => {
        api.get('/gift-tree/available').then(r => setGiftTreeAvailable(!!r.data?.available)).catch(() => setGiftTreeAvailable(false));
    }, []);

    if (loading) {
        return <div className="text-center py-8 text-ds-soft">{t('overlays:loading')}</div>;
    }

    if (!hasMinimumLevel('moderation')) {
        return (
            <div className="flex flex-col items-center justify-center py-16">
                <div className="bg-ds-danger/10 border border-ds-danger/30 rounded-lg p-8 max-w-md text-center">
                    <Lock className="w-16 h-16 text-ds-accent-text mx-auto mb-4" />
                    <h2 className="text-2xl font-black text-ds-danger mb-2">{t('overlays:accessDenied.title')}</h2>
                    <p className="text-ds-soft mb-6">
                        {t('overlays:accessDenied.message')}
                    </p>
                    <button
                        onClick={() => navigate('/dashboard')}
                        className="ds-btn ds-btn--primary ds-btn--lg"
                    >
                        {t('overlays:accessDenied.backButton')}
                    </button>
                </div>
            </div>
        );
    }

    const overlays: Overlay[] = [
        {
            id: 'chat',
            name: t('overlays:overlays.chat.name'),
            description: t('overlays:overlays.chat.description'),
            status: 'active',
            icon: <MessageSquare className="w-6 h-6 text-ds-accent-text" />,
            features: t('overlays:overlays.chat.features', { returnObjects: true } as any),
            usage: t('overlays:overlays.chat.usage'),
            kickReady: true, // Chat unificado Twitch + Kick (.dev/plans/CHAT_UNIFICADO_PLAN.md)
        },
        {
            id: 'shoutout',
            name: t('overlays:overlays.shoutout.name'),
            description: t('overlays:overlays.shoutout.description'),
            status: 'active',
            icon: <Users className="w-6 h-6 text-ds-accent-text" />,
            features: t('overlays:overlays.shoutout.features', { returnObjects: true } as any),
            usage: t('overlays:overlays.shoutout.usage'),
        },
        {
            id: 'timer',
            name: t('overlays:overlays.timer.name'),
            description: t('overlays:overlays.timer.description'),
            status: 'active',
            icon: <Clock className="w-6 h-6 text-ds-accent-text" />,
            features: t('overlays:overlays.timer.features', { returnObjects: true } as any),
            usage: t('overlays:overlays.timer.usage'),
        },
        {
            id: 'giveaways',
            name: t('overlays:overlays.giveaway.name'),
            description: t('overlays:overlays.giveaway.description'),
            status: 'active',
            icon: <Gift className="w-6 h-6 text-ds-accent-text" />,
            features: t('overlays:overlays.giveaway.features', { returnObjects: true } as any),
            usage: t('overlays:overlays.giveaway.usage'),
        },
        {
            id: 'gift-tree',
            name: t('overlays:overlays.giftTree.name'),
            description: t('overlays:overlays.giftTree.description'),
            status: 'active',
            icon: <TreePine className="w-6 h-6 text-ds-accent-text" />,
            features: t('overlays:overlays.giftTree.features', { returnObjects: true } as any) as string[],
            kickReady: true, // los regalos llegan desde la página pública, no de una plataforma
        },
        {
            id: 'player-queue',
            name: t('overlays:overlays.playerQueue.name'),
            description: t('overlays:overlays.playerQueue.description'),
            status: 'active',
            icon: <ListOrdered className="w-6 h-6 text-ds-accent-text" />,
            features: t('overlays:overlays.playerQueue.features', { returnObjects: true } as any) as string[],
            kickReady: true, // una sola cola para Twitch y Kick (.dev/plans/cola-jugadores)
        },
        {
            id: 'sound-alerts',
            name: t('overlays:overlays.soundAlerts.name'),
            description: t('overlays:overlays.soundAlerts.description'),
            status: 'active',
            icon: <Volume2 className="w-6 h-6 text-ds-accent-text" />,
            features: t('overlays:overlays.soundAlerts.features', { returnObjects: true } as any),
            usage: t('overlays:overlays.soundAlerts.usage'),
            kickReady: true, // Resuelve rewards contra la API de Kick (plan UNIFICACION, sección 8, item 3)
        },
        {
            id: 'event-alerts',
            name: 'Event Alerts',
            description: 'Alertas personalizables para follows, bits, subs, raids y más eventos de Twitch',
            status: 'active',
            icon: <Bell className="w-6 h-6 text-ds-accent-text" />,
            features: [
                'Alertas para follows, bits, subs, raids',
                'Sistema de tiers por monto/cantidad',
                'Media personalizable (video, audio, imagen)',
                'Animaciones y efectos visuales',
            ],
            usage: '/overlay/event-alerts',
            kickReady: true, // Follows, subs, subs regaladas y Kicks de Kick (.dev/plans/kick-completo/PLAN.md, fase 2)
        },
        {
            id: 'now-playing',
            name: 'Now Playing',
            description: 'Muestra la canción que estás escuchando en tu stream. Conecta Last.fm o Spotify',
            status: 'active',
            icon: <Music className="w-6 h-6 text-ds-accent-text" />,
            features: [
                'Muestra canción, artista, álbum y miniatura',
                'Barra de progreso en tiempo real',
                'Conecta Last.fm (cualquier reproductor)',
                'Totalmente personalizable (fuentes, colores, posición)',
            ],
            usage: '/overlay/now-playing?channel=tu_canal',
        },
        {
            id: 'song-request',
            name: t('overlays:overlays.songRequest.name'),
            description: t('overlays:overlays.songRequest.description'),
            status: 'active',
            icon: <ListMusic className="w-6 h-6 text-ds-accent-text" />,
            features: t('overlays:overlays.songRequest.features', { returnObjects: true } as any),
            usage: t('overlays:overlays.songRequest.usage'),
            // Kick vinculado usa la misma cola que Twitch (fase K del plan de song request)
            kickReady: true,
        },
        {
            id: 'games',
            name: 'Game Overlays',
            description: 'Tu rango, W-L de la sesión y últimas partidas en pantalla, del juego que estás jugando. LoL con datos automáticos; TFT, Valorant, Marvel Rivals, CS2, Fortnite, Rocket League y Warzone con rango manual por ahora.',
            status: 'active',
            icon: <Gamepad2 className="w-6 h-6 text-ds-accent-text" />,
            features: [
                'Cambia solo según la categoría del stream',
                'Varias cuentas por juego con rotación',
                'Editor visual: layout, fuentes, colores, posición',
                'Comandos !rango, !lp, !sesion en el chat',
            ],
            usage: '/overlay/games?channel=tu_canal',
            kickReady: true,
        },
        {
            id: 'live',
            name: 'Partida en vivo',
            description: 'Lo que pasa en tu partida ahora, leído del cliente de LoL por Decatron Desktop: lobby con tus amigos, selección de campeón con el coach, tiempo de partida con la predicción del chat y resumen al terminar. Una pantalla por fase, en una caja que no cambia de tamaño.',
            status: 'active',
            icon: <Radio className="w-6 h-6 text-ds-accent-text" />,
            features: [
                'Lobby, selección, en partida y fin en una sola fuente de OBS',
                'Coach de LoL y predicción del chat integrados',
                'Transparente cuando no estás jugando',
                'Editor visual: layout, pantallas, elementos, fuentes',
            ],
            usage: '/overlay/live?channel=tu_canal',
            kickReady: true,
        },
        {
            id: 'promo',
            name: t('overlays:overlays.promo.name'),
            description: t('overlays:overlays.promo.description'),
            status: 'active',
            icon: <Megaphone className="w-6 h-6 text-ds-accent-text" />,
            features: t('overlays:overlays.promo.features', { returnObjects: true } as any),
            usage: t('overlays:overlays.promo.usage'),
            kickReady: true,
        },
        {
            id: 'pets',
            name: t('overlays:overlays.pets.name'),
            description: t('overlays:overlays.pets.description'),
            status: 'active',
            icon: <Cat className="w-6 h-6 text-ds-accent-text" />,
            features: t('overlays:overlays.pets.features', { returnObjects: true } as any),
            usage: t('overlays:overlays.pets.usage'),
            kickReady: true,
        },
        {
            id: 'wheel',
            name: t('overlays:overlays.wheel.name'),
            description: t('overlays:overlays.wheel.description'),
            status: 'active',
            icon: <Disc3 className="w-6 h-6 text-ds-accent-text" />,
            features: t('overlays:overlays.wheel.features', { returnObjects: true } as any),
            usage: t('overlays:overlays.wheel.usage'),
        },
        {
            id: 'gacha',
            name: t('overlays:overlays.gacha.name'),
            description: t('overlays:overlays.gacha.description'),
            status: 'coming-soon',
            icon: <Sparkles className="w-6 h-6 text-ds-accent-text" />,
            features: t('overlays:overlays.gacha.features', { returnObjects: true } as any),
        }
    ];

    const handleConfigure = (overlayId: string) => {
        const routes: Record<string, string> = {
            'games': '/overlays/games',
            'live': '/overlays/live',
            'shoutout': '/overlays/shoutout',
            'timer': '/overlays/timer',
            'giveaways': '/features/giveaways',
            'gift-tree': '/features/gift-tree?tab=obsLink',
            'player-queue': '/features/player-queue?tab=obsLink',
            'sound-alerts': '/overlays/sound-alerts',
            'event-alerts': '/overlays/event-alerts',
            'now-playing': '/overlays/now-playing',
            'song-request': '/overlays/song-request',
            'wheel': '/overlays/rueda',
            'pets': '/overlays/pets',
            'gacha': '/overlays/gacha'
        };
        navigate(routes[overlayId] || `/overlays/${overlayId}`);
    };

    return (
        <div className="panel-scale space-y-6">
            {/* Header */}
            <div className="flex items-center justify-between">
                <div>
                    <h1 className="text-3xl font-black text-ds-text">{t('overlays:header.title')}</h1>
                    <p className="text-ds-soft mt-2">
                        {t('overlays:header.subtitle')}
                    </p>
                </div>
            </div>

            {/* Grid de overlays */}
            <div className="grid grid-cols-1 md:grid-cols-2 lg:grid-cols-3 xl:grid-cols-4 gap-6 max-w-7xl">
                {overlays.filter(overlay => (overlay.id !== 'gift-tree' || giftTreeAvailable) && (!OVERLAY_MODULE[overlay.id] || planHas(OVERLAY_MODULE[overlay.id]))).map((overlay) => (
                    <OverlayCard
                        key={overlay.id}
                        overlay={overlay}
                        kickUnverified={isKickSession && overlay.status === 'active' && !overlay.kickReady}
                        notIncluded={!!OVERLAY_MODULE[overlay.id] && !planHas(OVERLAY_MODULE[overlay.id])}
                        onConfigure={() => handleConfigure(overlay.id)}
                    />
                ))}
            </div>
        </div>
    );
}

interface OverlayCardProps {
    overlay: Overlay;
    kickUnverified: boolean;
    notIncluded: boolean;
    onConfigure: () => void;
}

function OverlayCard({ overlay, kickUnverified, notIncluded, onConfigure }: OverlayCardProps) {
    const { t } = useTranslation(['overlays', 'layout']);
    const [expanded, setExpanded] = useState(false);
    const isActive = overlay.status === 'active' && !kickUnverified && !notIncluded;

    return (
        <div
            className={`bg-ds-surface rounded-lg p-5 border border-ds-border transition-all flex flex-col ${kickUnverified || notIncluded ? 'opacity-60' : ''}`}
            title={kickUnverified ? 'Todavía no verificado para Kick — se habilita de a uno, card por card.' : undefined}
        >
            {/* Header */}
            <div className="flex flex-wrap items-start justify-between gap-2 mb-2">
                <div className="flex items-center gap-2 min-w-0">
                    {overlay.icon}
                    <h3 className="text-base font-black text-ds-text leading-tight">
                        {overlay.name}
                    </h3>
                </div>
                <div className={`shrink-0 px-2 py-0.5 rounded-full text-[10px] font-bold whitespace-nowrap ${
                    isActive
                        ? 'bg-ds-ok/10 text-ds-ok '
                        : 'bg-ds-raised border border-ds-border text-ds-soft'
                }`}>
                    {isActive ? t('overlays:status.available') : notIncluded ? t('layout:planModules.badge') : kickUnverified ? 'Próximamente en Kick' : t('overlays:status.comingSoon')}
                </div>
            </div>

            <p className="text-sm text-ds-soft mb-3">
                {overlay.description}
            </p>

            <button
                onClick={() => setExpanded(prev => !prev)}
                className="flex items-center gap-1 text-xs font-semibold text-ds-accent-text hover:text-ds-accent-text mb-1 self-start"
            >
                {expanded ? t('overlays:hideDetails') : t('overlays:showDetails')}
                <ChevronDown className={`w-3.5 h-3.5 transition-transform ${expanded ? 'rotate-180' : ''}`} />
            </button>

            {expanded && (
                <div className="mb-3 pt-2 border-t border-ds-border space-y-3">
                    <div>
                        <p className="text-xs font-bold text-ds-soft mb-1.5">{t('overlays:features')}</p>
                        <div className="flex flex-wrap gap-1.5">
                            {overlay.features.map((feature, i) => (
                                <span
                                    key={i}
                                    className="text-[11px] px-2 py-0.5 rounded-full bg-ds-bg text-ds-soft"
                                >
                                    {feature}
                                </span>
                            ))}
                        </div>
                    </div>

                    {overlay.usage && (
                        <div>
                            <p className="text-xs font-bold text-ds-soft mb-1.5">{t('overlays:usage')}</p>
                            <code className="block text-xs font-mono bg-ds-bg px-3 py-2 rounded border border-ds-border text-ds-text">
                                {overlay.usage}
                            </code>
                        </div>
                    )}
                </div>
            )}

            {/* Actions */}
            <div className="flex items-center justify-end pt-3 mt-auto border-t border-ds-border">
                {isActive ? (
                    <button
                        onClick={onConfigure}
                        className="ds-btn ds-btn--primary"
                    >
                        <Settings className="w-4 h-4" />
                        {t('overlays:configureButton')}
                    </button>
                ) : (
                    <button
                        disabled
                        className="ds-btn ds-btn--secondary"
                    >
                        <Settings className="w-4 h-4" />
                        {notIncluded ? t('layout:planModules.unavailable') : t('overlays:comingSoonButton')}
                    </button>
                )}
            </div>
        </div>
    );
}
