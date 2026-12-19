import { useState } from 'react';
import { PROFILES, SOUNDS, type BoardButton, type LibrarySound, type Profile } from './data';

// Estado local del borrador: todo vive en memoria y se pierde al recargar (no hay backend).

export function useDraft() {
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
        setProfiles(prev => prev.map(p => {
            if (!profileIds.includes(p.id)) return p;
            const id = Date.now() + p.id;
            const btn: BoardButton = {
                id, name: sound.name, enabled: true, media: [{ soundId: sound.id, volume: 80 }], role: 'everyone',
                rewardTwitch: null, rewardKick: null, command: sound.name.toLowerCase().split(' ')[0], commandEnabled: true,
                tipMin: null, cooldown: 30, userCooldown: 120, perStream: null, custom: false,
                animation: 'global', animationText: '{usuario} pidió {sonido}', chat: 'global', chatText: '',
                visual: 'decatron', visualStyle: 'mascot', visualColor: '#3b82f6', ownImage: 'upload',
            };
            return { ...p, buttons: [...p.buttons, btn] };
        }));

    const addProfile = (name: string) => {
        const id = Date.now();
        setProfiles(prev => [...prev, { id, name, buttons: [] }]);
        setActiveProfile(id);
    };

    return {
        sounds, profiles, activeProfile, setActiveProfile, favs, toggleFav, updateSound, addSound,
        updateButton, setButtons, addToProfiles, addProfile, queuePaused, setQueuePaused, showAdult, setShowAdult, termsAccepted, setTermsAccepted,
    };
}

export type Draft = ReturnType<typeof useDraft>;

/** Plan de ejemplo del borrador: Gratis (30 sonidos activos, 3 perfiles). */
export const DRAFT_PLAN = { name: 'free' as const, active: 30, profiles: 3, storageUsedMb: 184, storageMb: 500 };
