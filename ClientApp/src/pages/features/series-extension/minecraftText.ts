import type { CSSProperties } from 'react';

/** Los 16 colores del juego y su código («&a»). Son los de Minecraft, no los del panel. */
export const MC_COLORS: Record<string, string> = {
    f: '#ffffff', 7: '#aaaaaa', 8: '#555555', 0: '#000000', c: '#ff5555', 4: '#aa0000', 6: '#ffaa00', e: '#ffff55',
    a: '#55ff55', 2: '#00aa00', b: '#55ffff', 3: '#00aaaa', 9: '#5555ff', 1: '#0000aa', d: '#ff55ff', 5: '#aa00aa',
};

export interface McPiece { text: string; style: CSSProperties }

/** «&aHola &lmundo» → trozos con su estilo, por línea. El color sigue en la línea siguiente; un color nuevo quita negrita y demás. */
export function mcLines(text: string): McPiece[][] {
    let style: CSSProperties = {};
    return text.split('\n').map(line => {
        const out: McPiece[] = [];
        line.split(/(&[0-9a-fk-or])/).forEach(part => {
            const code = /^&[0-9a-fk-or]$/.test(part) ? part[1] : null;
            if (code == null) { if (part) out.push({ text: part, style }); }
            else if (code === 'r') style = {};
            else if (MC_COLORS[code]) style = { color: MC_COLORS[code] };
            else if (code === 'l') style = { ...style, fontWeight: 700 };
            else if (code === 'o') style = { ...style, fontStyle: 'italic' };
            else if (code === 'n' || code === 'm') style = { ...style, textDecoration: `${style.textDecoration ?? ''} ${code === 'n' ? 'underline' : 'line-through'}`.trim() };
        });
        return out;
    });
}
