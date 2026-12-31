// El color de la serie, ajustado para que se lea. Es la misma cuenta que hace el launcher (apps/launcher/src/accent.ts): si cambia una, cambia la otra.

type Rgb = [number, number, number];
const rgb = (hex: string): Rgb => [1, 3, 5].map(i => parseInt(hex.slice(i, i + 2), 16)) as Rgb;
const hex = (c: Rgb) => '#' + c.map(v => Math.round(v).toString(16).padStart(2, '0')).join('');
const mix = (a: Rgb, b: Rgb, t: number) => a.map((v, i) => v + (b[i] - v) * t) as Rgb;
const lum = (c: Rgb) => {
    const [r, g, b] = c.map(v => { const x = v / 255; return x <= 0.03928 ? x / 12.92 : ((x + 0.055) / 1.055) ** 2.4; });
    return 0.2126 * r + 0.7152 * g + 0.0722 * b;
};
const ratio = (a: Rgb, b: Rgb) => { const [x, y] = [lum(a), lum(b)].sort((p, q) => q - p); return (x + 0.05) / (y + 0.05); };

// Encima del color va blanco o negro puro: uno de los dos siempre llega a 4,5
const WHITE: Rgb = [255, 255, 255], BLACK: Rgb = [0, 0, 0], INK = rgb('#111214');
const THEMES = { dark: { back: rgb('#24262b'), to: WHITE }, light: { back: rgb('#eceef0'), to: INK } };

/** El color, el texto que va encima y el color para escribir, en ese tema. */
export function accentColors(accent: string, theme: 'dark' | 'light') {
    const { back, to } = THEMES[theme], base = rgb(accent);
    const until = (min: number) => { for (let t = 0; t < 1; t += 0.05) { const c = mix(base, to, t); if (ratio(c, back) >= min) return c; } return to; };
    const fill = until(3);
    return { accent: hex(fill), on: hex(ratio(WHITE, fill) >= ratio(BLACK, fill) ? WHITE : BLACK), text: hex(until(4.5)) };
}
