import { useState } from 'react';
import { ACTIVITY, CHANNEL_REWARDS, KICK_REWARDS, PROFILES, SOUNDS, TRENDING_WORDS, TWITCH_REWARDS, type ActivityItem, type BoardButton, type ChannelReward, type LibrarySound, type Profile, type Role } from './data';

/** Topes y espacio de la cuenta (Infinity = sin tope). */
export interface PanelPlan { active: number; profiles: number; storageUsedMb: number; storageMb: number }

/** Lo que leen y cambian las pestañas. Lo cumplen el borrador (useDraft, en memoria) y el panel real (useLiveBoard, live.ts). */
export interface Draft {
    /** true = panel real con datos de la API; false = borrador con datos de ejemplo. */
    live: boolean;
    sounds: LibrarySound[];
    profiles: Profile[];
    activeProfile: number;
    setActiveProfile: (id: number) => void;
    favs: Set<number>;
    toggleFav: (id: number) => void;
    updateSound: (id: number, patch: Partial<LibrarySound>) => void;
    addSound: (s: LibrarySound) => void;
    updateButton: (profileId: number, buttonId: number, patch: Partial<BoardButton>) => void;
    setButtons: (profileId: number, buttons: BoardButton[]) => void;
    addToProfiles: (sound: LibrarySound, profileIds: number[]) => void;
    addProfile: (name: string) => void;
    queuePaused: boolean;
    setQueuePaused: (v: boolean) => void;
    showAdult: boolean;
    setShowAdult: (v: boolean) => void;
    termsAccepted: boolean;
    setTermsAccepted: (v: boolean) => void;
    plan: PanelPlan;
    twitchRewards: string[];
    kickRewards: string[];
    channelRewards: ChannelReward[];
    activity: ActivityItem[];
    trendingWords: string[];
}

/** Botón nuevo con los valores por defecto (enfriamientos 30 s y 120 s, como en el plan). */
/** Valores de un botón nuevo (en el panel real salen de los ajustes del comando del chat). */
export interface ButtonDefaults { role: Role; cooldown: number; userCooldown: number }

export const newButton = (id: number, sound: LibrarySound, defaults: ButtonDefaults = { role: 'everyone', cooldown: 30, userCooldown: 120 }): BoardButton => ({
    id, name: sound.name, enabled: true, media: [{ soundId: sound.id, volume: 80 }], role: defaults.role,
    rewardTwitch: null, rewardKick: null, command: sound.name.toLowerCase().split(' ')[0], commandEnabled: true, extensionFree: false, bits: null,
    tipMin: null, cooldown: defaults.cooldown, userCooldown: defaults.userCooldown, perStream: null, custom: false,
    animation: 'global', animationText: '{usuario} pidió {sonido}', chat: 'global', chatText: '',
    visual: 'decatron', visualStyle: 'mascot', visualColor: '#3b82f6', ownImage: 'upload', onLimit: 'general', points: 'general',
});

/** Muestra un tope: ∞ si no tiene. */
export const fmtMax = (n: number) => (Number.isFinite(n) ? String(n) : '∞');

/** Plan de ejemplo del borrador: Gratis (30 sonidos activos, 3 perfiles). */
export const DRAFT_PLAN: PanelPlan = { active: 30, profiles: 3, storageUsedMb: 184, storageMb: 500 };

// Estado local del borrador: todo vive en memoria y se pierde al recargar (no hay backend).
export function useDraft(): Draft {
    const [sounds, setSounds] = useState<LibrarySound[]>(SOUNDS);
    const [profiles, setProfiles] = useState<Profile[]>(PROFILES);
    const [activeProfile, setActiveProfile] = useState(1);
    const [favs, setFavs] = useState<Set<number>>(new Set([1, 5, 12, 21]));
    const [queuePaused, setQueuePaused] = useState(false);
    const [showAdult, setShowAdult] = useState(false);
    const [termsAccepted, setTermsAccepted] = useState(false);

    const toggleFav = (id: number) => setFavs(prev => {
        const n = new Set(prev);
        if (n.has(id)) n.delete(id); else n.add(id);
        return n;
    });

    const updateSound = (id: number, patch: Partial<LibrarySound>) =>
        setSounds(prev => prev.map(s => (s.id === id ? { ...s, ...patch } : s)));

    const addSound = (s: LibrarySound) => setSounds(prev => [s, ...prev]);

    const updateButton = (profileId: number, buttonId: number, patch: Partial<BoardButton>) =>
        setProfiles(prev => prev.map(p => (p.id !== profileId ? p : { ...p, buttons: p.buttons.map(b => (b.id === buttonId ? { ...b, ...patch } : b)) })));

    const setButtons = (profileId: number, buttons: BoardButton[]) =>
        setProfiles(prev => prev.map(p => (p.id === profileId ? { ...p, buttons } : p)));

    /** Agrega un sonido de la biblioteca como botón nuevo en los perfiles elegidos. */
    const addToProfiles = (sound: LibrarySound, profileIds: number[]) =>
        setProfiles(prev => prev.map(p => (!profileIds.includes(p.id) ? p : { ...p, buttons: [...p.buttons, newButton(Date.now() + p.id, sound)] })));

    const addProfile = (name: string) => {
        const id = Date.now();
        setProfiles(prev => [...prev, { id, name, buttons: [] }]);
        setActiveProfile(id);
    };

    return {
        live: false, sounds, profiles, activeProfile, setActiveProfile, favs, toggleFav, updateSound, addSound,
        updateButton, setButtons, addToProfiles, addProfile, queuePaused, setQueuePaused, showAdult, setShowAdult, termsAccepted, setTermsAccepted,
        plan: DRAFT_PLAN, twitchRewards: TWITCH_REWARDS, kickRewards: KICK_REWARDS, channelRewards: CHANNEL_REWARDS, activity: ACTIVITY, trendingWords: TRENDING_WORDS,
    };
}
