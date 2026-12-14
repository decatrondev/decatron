// Sonidos del overlay del Árbol de regalos, generados con Web Audio (sin archivos), como los de Giveaway.
// Caída de un regalo (más grave y con campanitas según el tamaño), apertura, robo de estrella y meta alcanzada.
import type { GiftSize } from '../art';

let ctx: AudioContext | null = null;

function context(): AudioContext | null {
    try {
        if (!ctx) ctx = new (window.AudioContext || (window as unknown as { webkitAudioContext: typeof AudioContext }).webkitAudioContext)();
        if (ctx.state === 'suspended') void ctx.resume();
        return ctx;
    } catch {
        return null;
    }
}

function tone(c: AudioContext, freq: number, start: number, length: number, gain: number, type: OscillatorType = 'sine', slideTo?: number) {
    const osc = c.createOscillator();
    const g = c.createGain();
    osc.type = type;
    osc.frequency.setValueAtTime(freq, start);
    if (slideTo) osc.frequency.exponentialRampToValueAtTime(slideTo, start + length);
    g.gain.setValueAtTime(0.0001, start);
    g.gain.exponentialRampToValueAtTime(Math.max(0.0002, gain), start + 0.01);
    g.gain.exponentialRampToValueAtTime(0.0001, start + length);
    osc.connect(g).connect(c.destination);
    osc.start(start);
    osc.stop(start + length + 0.02);
}

const bell = (c: AudioContext, f: number, t: number, g: number) => {
    tone(c, f, t, 0.9, g, 'sine');
    tone(c, f * 2.76, t, 0.4, g * 0.25, 'sine');
};

/** volume: 0 a 100 */
export function playDrop(volume: number, size: GiftSize) {
    const c = context();
    if (!c || volume <= 0) return;
    const g = (volume / 100) * 0.35;
    const t = c.currentTime;
    // silbido de caída y golpe suave al llegar
    tone(c, 1400, t, 0.45, g * 0.35, 'sine', 380);
    tone(c, 140, t + 0.45, 0.25, g, 'triangle', 90);
    const bells = size === 'giant' ? [1046.5, 1318.5, 1568, 2093] : size === 'large' ? [1318.5, 1568, 2093] : size === 'medium' ? [1568, 2093] : [2093];
    bells.forEach((f, i) => bell(c, f, t + 0.55 + i * 0.11, g * 0.6));
}

export function playOpen(volume: number) {
    const c = context();
    if (!c || volume <= 0) return;
    const g = (volume / 100) * 0.3;
    const t = c.currentTime;
    tone(c, 220, t, 0.18, g, 'square', 880);
    [783.99, 1046.5, 1318.5, 1568].forEach((f, i) => bell(c, f, t + 0.15 + i * 0.07, g * 0.7));
}

export function playStar(volume: number) {
    const c = context();
    if (!c || volume <= 0) return;
    const g = (volume / 100) * 0.3;
    const t = c.currentTime;
    [523.25, 783.99, 1046.5, 1567.98, 2093].forEach((f, i) => tone(c, f, t + i * 0.08, 0.5, g, 'triangle'));
    bell(c, 2637, t + 0.45, g * 0.6);
}

export function playGoal(volume: number) {
    const c = context();
    if (!c || volume <= 0) return;
    const g = (volume / 100) * 0.3;
    const t = c.currentTime;
    [659.25, 783.99, 1046.5].forEach((f, i) => tone(c, f, t + i * 0.14, 0.35, g, 'triangle'));
    tone(c, 1318.5, t + 0.45, 0.9, g, 'triangle');
}
